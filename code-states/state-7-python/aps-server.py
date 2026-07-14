import asyncio
import os
import time
from datetime import datetime
from typing import Annotated, Literal, cast
from urllib.parse import urlencode

import httpx
from dotenv import load_dotenv
from mcp.server.fastmcp import FastMCP
from pydantic import Field
from starlette.requests import Request
from starlette.responses import HTMLResponse, RedirectResponse, Response

load_dotenv()

APS_CLIENT_ID = os.getenv("APS_CLIENT_ID")
APS_CLIENT_SECRET = os.getenv("APS_CLIENT_SECRET")
if not APS_CLIENT_ID or not APS_CLIENT_SECRET:
    raise RuntimeError("Missing APS_CLIENT_ID or APS_CLIENT_SECRET in environment.")

mcp = FastMCP("devcon-aps-server", stateless_http=True)
mcp.settings.port = 3001
mcp.settings.streamable_http_path = "/mcp"

REDIRECT_URI = "http://localhost:3001/auth/callback"

_user_access_token: str | None = None

Region = Literal["US", "EMEA", "AUS", "CAN", "DEU", "IND", "JPN", "GBR"]

# ---------------------------------------------------------------------------
# Auth: 2-legged token with auto-refresh
# ---------------------------------------------------------------------------
_cached_token: str | None = None
_token_expires_at: float = 0.0
_token_lock = asyncio.Lock()


async def get_token() -> str:
    global _cached_token, _token_expires_at
    async with _token_lock:
        if _cached_token and time.monotonic() < _token_expires_at - 60:
            return _cached_token
        async with httpx.AsyncClient(timeout=10.0) as client:
            resp = await client.post(
                "https://developer.api.autodesk.com/authentication/v2/token",
                data={
                    "grant_type": "client_credentials",
                    "client_id": APS_CLIENT_ID,
                    "client_secret": APS_CLIENT_SECRET,
                    "scope": "bucket:read bucket:create data:read data:write",
                },
            )
            resp.raise_for_status()
            data = resp.json()
        _cached_token = data["access_token"]
        _token_expires_at = time.monotonic() + data["expires_in"]
        print("APS token refreshed.")
        assert _cached_token is not None
        return _cached_token


# ---------------------------------------------------------------------------
# Tool 1: list_buckets
# ---------------------------------------------------------------------------
@mcp.tool(description="Lists all OSS storage buckets belonging to this APS application")
async def list_buckets(
    region: Annotated[
        Region,
        Field(description="Data center region to list buckets from"),
    ],
) -> str:
    token = await get_token()
    try:
        async with httpx.AsyncClient(timeout=10.0) as client:
            resp = await client.get(
                "https://developer.api.autodesk.com/oss/v2/buckets",
                params={"region": region},
                headers={"Authorization": f"Bearer {token}"},
            )
            resp.raise_for_status()
            items: list[dict[str, object]] = resp.json().get("items") or []
    except httpx.HTTPStatusError as e:
        return f"Error: {e.response.text}"
    if not items:
        return "No buckets found. Create one first."
    lines = [
        f"{b['bucketKey']} ({b['policyKey']}, created: {datetime.fromtimestamp(cast(int, b['createdDate']) / 1000).date()})"
        for b in items
    ]
    return "\n".join(lines)


# ---------------------------------------------------------------------------
# Tool 2: create_bucket
# ---------------------------------------------------------------------------
@mcp.tool(description="Creates a new OSS storage bucket")
async def create_bucket(
    bucket_key: Annotated[
        str,
        Field(
            description="Unique key for the bucket. Lowercase letters, numbers, and dashes only.",
        ),
    ],
    policy: Annotated[
        Literal["transient", "temporary", "persistent"],
        Field(
            description="Retention policy: transient (24h), temporary (30 days), persistent (indefinite)",
        ),
    ],
    region: Annotated[
        Region,
        Field(description="Data center region for the bucket"),
    ],
) -> str:
    token = await get_token()
    try:
        async with httpx.AsyncClient(timeout=10.0) as client:
            resp = await client.post(
                "https://developer.api.autodesk.com/oss/v2/buckets",
                json={"bucketKey": bucket_key, "policyKey": policy},
                headers={
                    "Authorization": f"Bearer {token}",
                    "Content-Type": "application/json",
                    "x-ads-region": region,
                },
            )
            resp.raise_for_status()
        return f"Bucket '{bucket_key}' created with policy '{policy}'."
    except httpx.HTTPStatusError as e:
        return f"Error: {e.response.text}"


# ---------------------------------------------------------------------------
# Tool 3: get_user_info
# ---------------------------------------------------------------------------
@mcp.tool(
    description="Returns the Autodesk profile of the currently logged-in user. The user must first authenticate by visiting http://localhost:3001/auth/login in their browser."
)
async def get_user_info() -> str:
    if _user_access_token is None:
        return "Not authenticated. Ask the user to open http://localhost:3001/auth/login in their browser to log in with Autodesk."
    try:
        async with httpx.AsyncClient(timeout=10.0) as client:
            resp = await client.get(
                "https://developer.api.autodesk.com/userinfo",
                headers={"Authorization": f"Bearer {_user_access_token}"},
            )
            resp.raise_for_status()
            user = resp.json()
    except httpx.HTTPStatusError as e:
        return f"Error: {e.response.text}"
    return f"Name: {user['name']}\nEmail: {user['email']}\nAutodesk ID: {user['sub']}"


# ---------------------------------------------------------------------------
# Route: /auth/login
# ---------------------------------------------------------------------------
@mcp.custom_route("/auth/login", methods=["GET"])
async def auth_login(request: Request) -> RedirectResponse:
    params = urlencode(
        {
            "response_type": "code",
            "client_id": APS_CLIENT_ID,
            "redirect_uri": REDIRECT_URI,
            "scope": "data:read",
        }
    )
    return RedirectResponse(
        f"https://developer.api.autodesk.com/authentication/v2/authorize?{params}",
        status_code=302,
    )


# ---------------------------------------------------------------------------
# Route: /auth/callback
# ---------------------------------------------------------------------------
@mcp.custom_route("/auth/callback", methods=["GET"])
async def auth_callback(request: Request) -> Response:
    global _user_access_token
    code = request.query_params.get("code")
    if not code:
        return Response("Missing authorization code.", status_code=400)
    try:
        async with httpx.AsyncClient(timeout=10.0) as client:
            resp = await client.post(
                "https://developer.api.autodesk.com/authentication/v2/token",
                data={
                    "grant_type": "authorization_code",
                    "code": code,
                    "redirect_uri": REDIRECT_URI,
                },
                auth=(cast(str, APS_CLIENT_ID), cast(str, APS_CLIENT_SECRET)),
            )
            resp.raise_for_status()
    except httpx.HTTPStatusError as e:
        return Response(f"Token exchange failed: {e.response.text}", status_code=500)
    _user_access_token = resp.json()["access_token"]
    print("User authenticated via 3-legged OAuth.")
    return HTMLResponse(
        "<h1>Login successful!</h1><p>Close this tab and return to VS Code.</p>"
    )


if __name__ == "__main__":
    print("APS MCP server running at http://localhost:3001/mcp")
    print("Login at http://localhost:3001/auth/login")
    try:
        mcp.run(transport="streamable-http")
    except KeyboardInterrupt:
        print("\nServer stopped.")
