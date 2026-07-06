# Connecting Autodesk APS (2-Legged)

_Giving Your MCP System Access to Real Design Data_

## Context: What Autodesk Has Built

Autodesk has been actively investing in MCP. Here is the landscape as of 2026:

| What                                      | Where                                                                                                                              | Status                 |
| ----------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------- | ---------------------- |
| Sample APS MCP server (Node.js)           | [github.com/autodesk-platform-services/aps-mcp-server-nodejs](https://github.com/autodesk-platform-services/aps-mcp-server-nodejs) | Public, experimental   |
| Official AEC Data Model MCP server (.NET) | [github.com/autodesk-platform-services/aps-aecdm-mcp-dotnet](https://github.com/autodesk-platform-services/aps-aecdm-mcp-dotnet)   | Public, experimental   |
| Autodesk-hosted MCP servers (enterprise)  | [autodesk.com/solutions/autodesk-ai/autodesk-mcp-servers](https://www.autodesk.com/solutions/autodesk-ai/autodesk-mcp-servers)     | Announced, coming soon |

The official Node.js server exposes tools for navigating **Autodesk Forma (ex Autodesk Construction Cloud)**: listing projects, browsing issues, accessing documents. It uses **Secure Service Accounts (SSA)** and is designed as a **stdio subprocess** for tools like Claude Desktop and Cursor.

That architecture doesn't fit what we've been building. Our system is HTTP-first. More importantly, Forma data (projects, issues, folders) requires **3-legged authentication**. The user must log in, because Forma resources are user-scoped, not app-scoped. We cover that in [Chapter 4](./4-three-legged-aps.md).

**In this chapter** we focus on what **2-legged (app-to-service) tokens can do**: **OSS (Object Storage Service)**, the file storage layer of APS. With a 2-legged token you can create buckets, list them, and manage objects. No user login needed, and it works on the free tier.

We build a standalone APS MCP server, run it on port 3001, and connect VS Code Copilot directly to it, alongside your existing workshop server. This demonstrates MCP's **one-to-many** architecture: a single client (VS Code Copilot) connects to multiple independent MCP servers and sees all their tools as one unified set.

```
VS Code Copilot → server.js / Server.cs / server.py            :3000 → Open-Meteo API
               → aps-server.js / ApsServer.cs / aps-server.py  :3001 → APS API (OSS)
```

## Set Up Credentials

### Store your credentials

Your project folder should look like this before adding credentials:

::: code-group

```text [Node.js]
devcon-workshop/
├── node_modules/
├── server.js
├── package.json
└── package-lock.json
```

```text [.NET]
devcon-workshop/
├── DevconWorkshop.csproj
└── Server.cs
```

```text [Python]
devcon-workshop/
├── .venv/
├── requirements.txt
└── server.py
```

:::

Store your APS client ID and secret. The three stacks use different mechanisms — `.env` for Node.js and Python, **user-secrets** for .NET — but all keep credentials outside source control.

::: code-group

```bash [Node.js — .env (new file in devcon-workshop)]
APS_CLIENT_ID="your-client-id-here"
APS_CLIENT_SECRET="your-client-secret-here"
```

```bash [.NET — dotnet user-secrets (run in devcon-workshop)]
dotnet user-secrets init
dotnet user-secrets set "APS_CLIENT_ID" "your-client-id-here"
dotnet user-secrets set "APS_CLIENT_SECRET" "your-client-secret-here"
```

```bash [Python — .env (new file in devcon-workshop)]
APS_CLIENT_ID="your-client-id-here"
APS_CLIENT_SECRET="your-client-secret-here"
```

:::

These credentials were generated in [Prerequisites](./prerequisites#aps-account-credentials-setup) when you created your APS application credentials.

> **Node.js — Never commit `.env` to git.** Add it to `.gitignore`.
>
> **.NET — `dotnet user-secrets`** stores values under your user profile (outside the project folder), so they are never accidentally checked in. They are read by `IConfiguration` automatically when running in Development.
>
> **Python — Never commit `.env` to git.** Add it to `.gitignore`. The `python-dotenv` package loads it into environment variables via `load_dotenv()`.

Install the credential loader (Node.js and Python) and — for Node.js and .NET — the APS SDK packages. The Python track calls the APS REST API directly with `httpx` (already installed in Chapter 2):

::: code-group

```bash [Node.js]
npm install dotenv
npm install @aps_sdk/autodesk-sdkmanager @aps_sdk/authentication @aps_sdk/oss
```

```bash [.NET]
dotnet add package Autodesk.SDKManager --version 1.1.2
dotnet add package Autodesk.Authentication --version 2.0.1
dotnet add package Autodesk.Oss --version 2.3.3
```

```bash [Python]
pip install python-dotenv
# httpx was already installed in Chapter 2; 
```

:::

| Package                                                                                      | Stack   | What it covers                                 |
| -------------------------------------------------------------------------------------------- | ------- | ---------------------------------------------- |
| [`dotenv`](https://www.npmjs.com/package/dotenv)                                             | Node.js | Loads `.env` into `process.env`                |
| [`@aps_sdk/autodesk-sdkmanager`](https://www.npmjs.com/package/@aps_sdk/autodesk-sdkmanager) | Node.js | Shared SDK manager and auth provider utilities |
| [`@aps_sdk/authentication`](https://www.npmjs.com/package/@aps_sdk/authentication)           | Node.js | 2-legged and 3-legged OAuth tokens             |
| [`@aps_sdk/oss`](https://www.npmjs.com/package/@aps_sdk/oss)                                 | Node.js | Object Storage Service (buckets and objects)   |
| [`Autodesk.SDKManager`](https://www.nuget.org/packages/Autodesk.SDKManager)                  | .NET    | Shared SDK manager and DI plumbing             |
| [`Autodesk.Authentication`](https://www.nuget.org/packages/Autodesk.Authentication)          | .NET    | 2-legged and 3-legged OAuth tokens             |
| [`Autodesk.Oss`](https://www.nuget.org/packages/Autodesk.Oss)                                | .NET    | Object Storage Service (buckets and objects)   |
| [`python-dotenv`](https://pypi.org/project/python-dotenv/)                                   | Python  | Loads `.env` into environment variables        |
| [`httpx`](https://pypi.org/project/httpx/)                                                   | Python  | Async HTTP client — calls the APS REST API directly |

## Build the APS MCP Server

In Node.js, create a new file called `aps-server.js`. In .NET, add a new file called `ApsServer.cs` alongside the existing `Server.cs`. In Python, create a new file called `aps-server.py`.

The APS server handles authentication automatically — it fetches a 2-legged access token on demand and refreshes it when expired. It then exposes APS capabilities as MCP tools.

::: code-group

```text [Node.js]
devcon-workshop/
├── node_modules/
├── .env
├── aps-server.js     ← new
├── package.json
├── package-lock.json
└── server.js
```

```text [.NET]
devcon-workshop/
├── ApsServer.cs       ← new
├── DevconWorkshop.csproj
└── Server.cs
```

```text [Python]
devcon-workshop/
├── .venv/
├── .env
├── aps-server.py      ← new
├── requirements.txt
└── server.py
```

:::

> **.NET — Set `<StartupObject>` in your csproj.** Adding a second `Main` method (in `ApsServer.cs`) makes the compiler ambiguous about which one to run. Inside the `<PropertyGroup>` of `DevconWorkshop.csproj`, add `<StartupObject>DevconWorkshop.ApsServer</StartupObject>`. The default `dotnet run` will then start the APS server; later we'll override this flag to run the workshop server instead.

### The Imports / Usings - What Each One Does

::: code-group

```javascript [Node.js — aps-server.js]
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { StreamableHTTPServerTransport } from "@modelcontextprotocol/sdk/server/streamableHttp.js";
import { z } from "zod";
import http from "node:http";
import "dotenv/config";
import { AuthenticationClient, Scopes } from "@aps_sdk/authentication";
import { StaticAuthenticationProvider } from "@aps_sdk/autodesk-sdkmanager";
import { OssClient } from "@aps_sdk/oss";
```

```csharp [.NET — ApsServer.cs]
using Autodesk.Authentication;
using Autodesk.Authentication.Model;
using Autodesk.Oss;
using Autodesk.Oss.Model;
using Autodesk.SDKManager;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
```

```python [Python — aps-server.py]
import asyncio
import os
import time
from datetime import datetime
from typing import Annotated, Literal, cast

import httpx
from dotenv import load_dotenv
from mcp.server.fastmcp import FastMCP
from pydantic import Field
```

:::

**Node.js — what each import does**

| Import                          | What it does                                                               |
| ------------------------------- | -------------------------------------------------------------------------- |
| `McpServer`                     | Creates the APS MCP server instance                                        |
| `StreamableHTTPServerTransport` | Exposes it over HTTP - same pattern as every other server in this workshop |
| `z`                             | Validates tool inputs                                                      |
| `http`                          | Node.js built-in HTTP server on port 3001                                  |
| `dotenv/config`                 | Loads `APS_CLIENT_ID` and `APS_CLIENT_SECRET` from your `.env` file        |
| `AuthenticationClient, Scopes`  | SDK client for OAuth tokens; `Scopes` is the enum of permission scopes     |
| `StaticAuthenticationProvider`  | Wraps a token string so SDK clients can use it                             |
| `OssClient`                     | SDK client for Object Storage Service, no manual URLs needed               |

**.NET — what each using does**

| Using                                                       | What it does                                                                                                          |
| ----------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------- |
| `Autodesk.Authentication` + `Autodesk.Authentication.Model` | `AuthenticationClient` for OAuth tokens and the `Scopes` enum for OSS permissions.                                    |
| `Autodesk.Oss` + `Autodesk.Oss.Model`                       | `OssClient` plus the `Region`, `PolicyKey`, `CreateBucketsPayload`, and `BucketsItems` types used by the tools below. |
| `Autodesk.SDKManager`                                       | `SDKManager` / `SdkManagerBuilder` — the shared HTTP and configuration layer both clients sit on top of.              |
| `ModelContextProtocol.Server`                               | The MCP SDK surface — `AddMcpServer`, `WithHttpTransport`, `[McpServerTool]`, `[McpServerToolType]`.                  |
| `System.ComponentModel`                                     | Provides `[Description]` so tools and parameters can carry metadata for the LLM.                                      |
| `System.Text.Json` + `Serialization`                        | Serialises enums as `snake_case` strings on the wire (`Region.US` → `"us"`).                                          |

**Python — what each import does**

| Import                       | What it does                                                                                                       |
| ---------------------------- | ------------------------------------------------------------------------------------------------------------------ |
| `asyncio`                    | Provides `asyncio.Lock` to guard the token cache against concurrent refreshes.                                     |
| `os`                         | Reads `APS_CLIENT_ID` / `APS_CLIENT_SECRET` from the environment.                                                  |
| `time`                       | `time.monotonic()` drives the token expiry check.                                                                  |
| `datetime`                   | Formats the bucket creation timestamp returned by OSS.                                                             |
| `Annotated`, `Literal`, `cast` | Typing helpers — `Literal` constrains `region`/`policy`; `cast` narrows JSON values for the type checker.        |
| `httpx`                      | Async HTTP client. Calls the APS token and OSS REST endpoints directly — no APS SDK in the Python track.           |
| `load_dotenv` (python-dotenv) | Loads `APS_CLIENT_ID` and `APS_CLIENT_SECRET` from your `.env` file into the environment.                         |
| `FastMCP`                    | Creates the APS MCP server instance and exposes it over Streamable HTTP — same pattern as the workshop server.     |
| `Field` (Pydantic)           | Supplies the description metadata for each tool parameter.                                                          |

### Section 1 - Authentication: getting a 2-legged token

APS uses OAuth 2.0. For server-to-server access, you request a token using your client ID and secret. The token expires after 1 hour, so we cache it and refresh automatically.

::: code-group

```javascript [Node.js — aps-server.js]
const { APS_CLIENT_ID, APS_CLIENT_SECRET } = process.env;

if (!APS_CLIENT_ID || !APS_CLIENT_SECRET) {
  throw new Error("Missing APS_CLIENT_ID or APS_CLIENT_SECRET in environment.");
}

const authClient = new AuthenticationClient();
let cachedToken = null;
let tokenExpiresAt = 0;

async function getToken() {
  // Return cached token if still valid (with 60s buffer)
  if (cachedToken && Date.now() < tokenExpiresAt - 60_000) {
    return cachedToken;
  }

  const token = await authClient.getTwoLeggedToken(
    APS_CLIENT_ID,
    APS_CLIENT_SECRET,
    [Scopes.DataRead, Scopes.DataWrite, Scopes.BucketRead, Scopes.BucketCreate],
  );

  cachedToken = token.access_token;
  tokenExpiresAt = token.expires_at; // already in milliseconds, no * 1000 needed
  console.log("APS token refreshed.");
  return cachedToken;
}
```

```csharp [.NET — ApsServer.cs]
public sealed class ApsTokenProvider
{
    private readonly AuthenticationClient _authClient;
    private readonly string _clientId;
    private readonly string _clientSecret;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _cachedToken;
    private DateTimeOffset _expiresAt = DateTimeOffset.MinValue;

    public ApsTokenProvider(AuthenticationClient authClient, IConfiguration config)
    {
        _authClient = authClient;
        _clientId = config["APS_CLIENT_ID"]
            ?? throw new InvalidOperationException("Missing APS_CLIENT_ID in environment.");
        _clientSecret = config["APS_CLIENT_SECRET"]
            ?? throw new InvalidOperationException("Missing APS_CLIENT_SECRET in environment.");
    }

    public async Task<string> GetTokenAsync(CancellationToken cancellationToken = default)
    {
        if (_cachedToken is not null && DateTimeOffset.UtcNow < _expiresAt.AddSeconds(-60))
            return _cachedToken;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_cachedToken is not null && DateTimeOffset.UtcNow < _expiresAt.AddSeconds(-60))
                return _cachedToken;

            var token = await _authClient.GetTwoLeggedTokenAsync(
                _clientId,
                _clientSecret,
                new List<Scopes> { Scopes.DataRead, Scopes.DataWrite, Scopes.BucketRead, Scopes.BucketCreate });

            _cachedToken = token.AccessToken;
            _expiresAt = DateTimeOffset.UtcNow.AddSeconds((double)(token.ExpiresIn ?? 3600));
            Console.WriteLine("APS token refreshed.");
            return _cachedToken!;
        }
        finally
        {
            _gate.Release();
        }
    }
}
```

```python [Python — aps-server.py]
load_dotenv()

APS_CLIENT_ID = os.getenv("APS_CLIENT_ID")
APS_CLIENT_SECRET = os.getenv("APS_CLIENT_SECRET")
if not APS_CLIENT_ID or not APS_CLIENT_SECRET:
    raise RuntimeError("Missing APS_CLIENT_ID or APS_CLIENT_SECRET in environment.")

mcp = FastMCP("devcon-aps-server", stateless_http=True)
mcp.settings.port = 3001
mcp.settings.streamable_http_path = "/mcp"

Region = Literal["US", "EMEA", "AUS", "CAN", "DEU", "IND", "JPN", "GBR"]

# Auth: 2-legged token with auto-refresh
_cached_token: str | None = None
_token_expires_at: float = 0.0
_token_lock = asyncio.Lock()


async def get_token() -> str:
    global _cached_token, _token_expires_at
    async with _token_lock:
        # Return cached token if still valid (with 60s buffer)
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
```

:::

Every tool handler calls the token helper before making an API request. If the token is still valid it is returned from cache; if it has expired a new one is fetched transparently.

- **Node.js** — `getToken()` is a module-level function with the cache held in two closure variables.
- **.NET** — `ApsTokenProvider` is registered as a DI singleton so every tool gets the same cached token. The `SemaphoreSlim` guards the cache against concurrent refreshes when multiple tool calls land at the same time. `IConfiguration` is populated automatically from User Secrets when running in Development.
- **Python** — `get_token()` is a module-level async function with the cache held in two module globals. The `asyncio.Lock` is the equivalent of .NET's `SemaphoreSlim` — it serialises concurrent refreshes. Without an APS SDK, the token is fetched with a direct `POST` to the APS authentication endpoint and the scopes are passed as a space-separated string.

To expose the SDK clients to your tools:

::: code-group

```javascript [Node.js — aps-server.js]
// Helper factory: creates a fresh OSS client with the current token
async function getOssClient() {
  return new OssClient({
    authenticationProvider: new StaticAuthenticationProvider(await getToken()),
  });
}
```

```csharp [.NET — ApsServer.cs]
builder.Services.AddSingleton<SDKManager>(_ =>
    SdkManagerBuilder.Create()
        .Add(new ApsConfiguration())
        .Add(ResiliencyConfiguration.CreateDefault())
        .Build());

builder.Services.AddSingleton<AuthenticationClient>(sp =>
    new AuthenticationClient(sp.GetRequiredService<SDKManager>()));

builder.Services.AddSingleton<OssClient>(sp =>
    new OssClient(sp.GetRequiredService<SDKManager>()));

builder.Services.AddSingleton<ApsTokenProvider>();
```

```python [Python — aps-server.py]
# No SDK client to wire up — each tool opens its own httpx.AsyncClient and calls
# the APS REST API directly, passing the token from get_token() as a Bearer header.
```

:::

- **Node.js** — A fresh `OssClient` is created per tool call because `StaticAuthenticationProvider` binds to a snapshot of the token; building a new client picks up the latest one transparently.
- **.NET** — The `OssClient` is registered as a singleton because the .NET SDK accepts the token at the call site (e.g. `oss.GetBucketsAsync(accessToken: ...)`) rather than baking it into the client.
- **Python** — There is no SDK client. Each tool opens an `httpx.AsyncClient`, calls `get_token()`, and sets the `Authorization: Bearer <token>` header on the request itself.

### Section 2 - Tool: list your OSS buckets

OSS (Object Storage Service) is where applications store raw design files. Translation results are stored by the Model Derivative service. This tool lists all buckets belonging to your application. Using the OSS SDK there are no manual URLs or `Authorization` headers.

We'll register one tool here:

- **`list_buckets`**: takes a `region` and returns all OSS buckets belonging to your APS application in that region, showing each bucket's key, retention policy, and creation date.

::: code-group

```javascript [Node.js — aps-server.js]
function createServer() {
  const server = new McpServer({ name: "devcon-aps-server", version: "1.0.0" });

  server.registerTool(
    "list_buckets",
    {
      description:
        "Lists all OSS storage buckets belonging to this APS application",
      inputSchema: {
        region: z
          .enum(["US", "EMEA", "AUS", "CAN", "DEU", "IND", "JPN", "GBR"])
          .describe("Data center region to list buckets from"),
      },
    },
    async ({ region }) => {
      const oss = await getOssClient();
      const data = await oss.getBuckets({ region });
      const items = data.items ?? [];

      if (items.length === 0) {
        return {
          content: [
            { type: "text", text: "No buckets found. Create one first." },
          ],
        };
      }

      const lines = items.map(
        (b) =>
          `${b.bucketKey} (${b.policyKey}, created: ${new Date(b.createdDate).toLocaleDateString()})`,
      );
      return { content: [{ type: "text", text: lines.join("\n") }] };
    },
  );

  // see Section 3

  return server;
}
```

```csharp [.NET — ApsServer.cs]
[McpServerToolType]
public class ApsTools
{
    [McpServerTool(Name = "list_buckets"),
     Description("Lists all OSS storage buckets belonging to this APS application")]
    public static async Task<string> ListBuckets(
        ApsTokenProvider tokens,
        OssClient oss,
        [Description("Data center region to list buckets from")] Region region)
    {
        var accessToken = await tokens.GetTokenAsync();
        var data = await oss.GetBucketsAsync(accessToken: accessToken, region: region);
        var items = data.Items ?? new List<BucketsItems>();
        if (items.Count == 0)
            return "No buckets found. Create one first.";

        var lines = items.Select(b =>
            $"{b.BucketKey} ({b.PolicyKey}, created: {DateTimeOffset.FromUnixTimeMilliseconds(b.CreatedDate ?? 0L):yyyy-MM-dd})");
        return string.Join("\n", lines);
    }

    // see Section 3
}
```

```python [Python — aps-server.py]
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

# see Section 3
```

:::

- **Node.js** — `region` is a Zod enum, validated before the handler runs.
- **.NET** — `Region` is an SDK-provided enum; the MCP SDK turns it into a JSON schema `enum` automatically. `ApsTokenProvider` and `OssClient` are resolved from the DI container as method parameters — anything not marked with `[Description]` is treated as an injected service.
- **Python** — `region` is the `Region` type alias (`Literal[...]` of the eight data-center codes); FastMCP turns it into a JSON schema `enum` automatically. The bucket list comes straight from the OSS REST endpoint, and `raise_for_status()` routes any HTTP error into the friendly `Error: ...` response.

### Section 3 - Tool: create a bucket

With `list_buckets` in place (probably returning empty on a fresh account), the next piece is creating a bucket to store objects in.

We'll register one more tool:

- **`create_bucket`**: takes a `bucket_key`, a `policy` (`transient` / `temporary` / `persistent`), and a `region`, and creates a new OSS bucket under your APS application.

The `policyKey` controls retention:

| Policy       | Retention  |
| ------------ | ---------- |
| `transient`  | 24 hours   |
| `temporary`  | 30 days    |
| `persistent` | Indefinite |

Add this **next to the `list_buckets` tool** — inside `createServer()` for Node.js, inside `ApsTools` for .NET (replace the `// see Section 3` comment):

::: code-group

```javascript [Node.js — aps-server.js]
server.registerTool(
  "create_bucket",
  {
    description: "Creates a new OSS storage bucket",
    inputSchema: {
      bucket_key: z
        .string()
        .describe(
          "Unique key for the bucket. Lowercase letters, numbers, and dashes only.",
        ),
      policy: z
        .enum(["transient", "temporary", "persistent"])
        .describe(
          "Retention policy: transient (24h), temporary (30 days), persistent (indefinite)",
        ),
      region: z
        .enum(["US", "EMEA", "AUS", "CAN", "DEU", "IND", "JPN", "GBR"])
        .describe("Data center region for the bucket"),
    },
  },
  async ({ bucket_key, policy, region }) => {
    const oss = await getOssClient();
    try {
      await oss.createBucket(region, {
        bucketKey: bucket_key,
        policyKey: policy,
      });
      return {
        content: [
          {
            type: "text",
            text: `Bucket '${bucket_key}' created with policy '${policy}'.`,
          },
        ],
      };
    } catch (err) {
      const msg = err?.message ?? String(err);
      return { content: [{ type: "text", text: `Error: ${msg}` }] };
    }
  },
);
```

```csharp [.NET — ApsServer.cs]
[McpServerTool(Name = "create_bucket"), Description("Creates a new OSS storage bucket")]
public static async Task<string> CreateBucket(
    ApsTokenProvider tokens,
    OssClient oss,
    [Description("Unique key for the bucket. Lowercase letters, numbers, and dashes only.")] string bucket_key,
    [Description("Retention policy: transient (24h), temporary (30 days), persistent (indefinite)")] PolicyKey policy,
    [Description("Data center region for the bucket")] Region region)
{
    try
    {
        var accessToken = await tokens.GetTokenAsync();
        await oss.CreateBucketAsync(
            accessToken: accessToken,
            xAdsRegion: region,
            bucketsPayload: new CreateBucketsPayload
            {
                BucketKey = bucket_key,
                PolicyKey = policy,
            });
        return $"Bucket '{bucket_key}' created with policy '{policy.ToString().ToLowerInvariant()}'.";
    }
    catch (Exception ex)
    {
        return $"Error: {ex.Message}";
    }
}
```

```python [Python — aps-server.py]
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
```

:::

### Section 4 - Create the HTTP server and start on port 3001

::: code-group

```javascript [Node.js — aps-server.js]
const httpServer = http.createServer(async (req, res) => {
  if (req.url !== "/mcp") {
    res.writeHead(404).end("Not found");
    return;
  }

  const transport = new StreamableHTTPServerTransport({
    sessionIdGenerator: undefined,
  });
  res.on("close", () => transport.close());

  const server = createServer(); // fresh McpServer per request
  await server.connect(transport);
  await transport.handleRequest(req, res);
});

httpServer.listen(3001, () => {
  console.log("APS MCP server running at http://localhost:3001/mcp");
});
```

```csharp [.NET — ApsServer.cs]
public class ApsServer
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.Configure<JsonSerializerOptions>(o =>
            o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)));

        // DI registrations from Section 1 go here (SDKManager, AuthenticationClient,
        // OssClient, ApsTokenProvider)

        builder.Services
            .AddMcpServer(o =>
            {
                o.ServerInfo = new() { Name = "devcon-aps-server", Version = "1.0.0" };
            })
            .WithHttpTransport(options => options.Stateless = true)
            .WithTools<ApsTools>();

        var app = builder.Build();
        app.Urls.Add("http://localhost:3001");
        app.MapMcp("/mcp");

        Console.WriteLine("APS MCP server running at http://localhost:3001/mcp");

        await app.RunAsync();
    }
}
```

```python [Python — aps-server.py]
if __name__ == "__main__":
    print("APS MCP server running at http://localhost:3001/mcp")
    try:
        mcp.run(transport="streamable-http")
    except KeyboardInterrupt:
        print("\nServer stopped.")
```

:::

- **Node.js** — Because each `McpServer` instance can only handle one active transport, we use the `createServer()` factory pattern, a fresh server (and transport) per HTTP request.
- **.NET** — `WithHttpTransport(options => options.Stateless = true)` gives each request its own session; no factory needed. The `JsonStringEnumConverter` lowercases enum names so the schema sent to clients matches the `Region`/`PolicyKey` values.
- **Python** — `stateless_http=True` (set in Section 1) gives each request its own session; no factory needed. The port (`3001`) and `/mcp` path were set on `mcp.settings`, and the `KeyboardInterrupt` guard prints a clean message on `Ctrl+C`.

[View complete `aps-server.js` in Source Code →](/code-states#state-4:aps-server.js) · [View complete `ApsServer.cs` in Source Code →](/code-states#state-4-dotnet:ApsServer.cs) · [View complete `aps-server.py` in Source Code →](/code-states#state-4-python:aps-server.py)

## Connect VS Code Copilot to the APS Server

Instead of routing APS calls through the workshop server, you connect VS Code Copilot **directly** to the APS server as a second MCP server. This is MCP's one-to-many model: one client, multiple servers, all tools available in one place.

Open `.vscode/mcp.json` and add the APS server alongside the existing workshop server. The configuration is **identical for all three stacks** — the client only sees URLs.

```json
{
  "servers": {
    "devcon-workshop": {
      "type": "http",
      "url": "http://localhost:3000/mcp"
    },
    "devcon-aps": {
      "type": "http",
      "url": "http://localhost:3001/mcp"
    }
  }
}
```

That's it. VS Code Copilot now connects to both servers on startup and merges their tools into a single unified set. No delegating tools, no proxy layer, each server owns its own tools.

[View complete `server.js` in Source Code →](/code-states#state-4:server.js) · [View complete `Server.cs` in Source Code →](/code-states#state-4-dotnet:Server.cs) · [View complete `server.py` in Source Code →](/code-states#state-4-python:server.py)

## Run Everything

Start each server in its own terminal:

::: code-group

```bash [Node.js]
# Terminal 1 - APS server (requires .env with your credentials)
node aps-server.js

# Terminal 2 - workshop server
node server.js
```

```bash [.NET]
# Terminal 1 - APS server (uses the StartupObject set in DevconWorkshop.csproj)
dotnet run

# Terminal 2 - workshop server (override StartupObject to run Server.cs)
dotnet run -p:StartupObject=DevconWorkshop.Server
```

```bash [Python]
# Terminal 1 - APS server (requires .env with your credentials)
python aps-server.py

# Terminal 2 - workshop server
python server.py
```

:::

Run **MCP: List Servers → Start** in the Command Palette for both servers.

With both servers running, open Copilot Chat in **Agent** mode and ask:

```
What OSS buckets do I have in the US region of my APS account?
```

```
Create a new OSS bucket called `devcon-workshop-test` with a persistent policy in the EMEA region.
```

```
List my buckets in the EMEA region again to confirm it was created.
```

> **Bucket names must be globally unique** and contain only lowercase letters, numbers, and dashes. If `devcon-workshop-test` is already taken, use a different name (e.g. append your initials: `devcon-workshop-test-abc`).

On the last two prompts, watch Copilot call `create_bucket` then `list_buckets` automatically. You wrote zero orchestration code. Copilot figured out which server to call and how to combine the results.

## Further Reading

The **2-legged token** used here is limited to app-owned resources, OSS is one of them. Forma projects, issues, and user data are user-scoped and require a **3-legged token** where the actual user logs in. That is covered in [Chapter 4](./4-three-legged-aps.md).

Autodesk's sample `aps-mcp-server-nodejs` uses **Secure Service Accounts (SSA)** for fine-grained per-user Forma access. It is built on stdio and designed for Claude Desktop, VS Code or Cursor rather than the HTTP-first system we built here. Explore it at [github.com/autodesk-platform-services/aps-mcp-server-nodejs](https://github.com/autodesk-platform-services/aps-mcp-server-nodejs) after the workshop.

## The Full Architecture

```
              You (natural language)
                       ↓
                VS Code Copilot
              ┌────────┴────────┐
              ↓                 ↓
        Workshop server     APS server
            :3000              :3001
      (server.js,        (aps-server.js,
       Server.cs, or      ApsServer.cs, or
       server.py)         aps-server.py)
              ↓                 ↓
         Open-Meteo        APS API (OSS)
          (HTTPS)        ├── list_buckets
                         └── create_bucket
```

VS Code Copilot connects to both servers directly. Each server is independent. Copilot sees one unified set of tools and decides how to combine them, that's the **one-to-many** model.

> **Tip:** MCP tool responses can also include `structuredContent` alongside the `content` array. This is useful for returning richer, machine-readable data (e.g., JSON objects) that clients can display differently from the plain text in `content`. We keep things simple with text-only responses in this workshop, but it's good to know the option exists.
