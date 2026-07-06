import asyncio
import os
import time
from datetime import datetime
from typing import Annotated, Literal, cast

import httpx
from dotenv import load_dotenv
from mcp.server.fastmcp import FastMCP
from pydantic import Field

load_dotenv()

APS_CLIENT_ID = os.getenv("APS_CLIENT_ID")
APS_CLIENT_SECRET = os.getenv("APS_CLIENT_SECRET")
if not APS_CLIENT_ID or not APS_CLIENT_SECRET:
    raise RuntimeError("Missing APS_CLIENT_ID or APS_CLIENT_SECRET in environment.")

mcp = FastMCP("devcon-aps-server", stateless_http=True)
mcp.settings.port = 3001
mcp.settings.streamable_http_path = "/mcp"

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


if __name__ == "__main__":
    print("APS MCP server running at http://localhost:3001/mcp")
    try:
        mcp.run(transport="streamable-http")
    except KeyboardInterrupt:
        print("\nServer stopped.")
