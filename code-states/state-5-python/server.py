import httpx
from typing import Annotated, Any, Literal

from mcp.server.fastmcp import FastMCP
from pydantic import Field

mcp = FastMCP("devcon-workshop-server", stateless_http=True)
mcp.settings.port = 3000
mcp.settings.streamable_http_path = "/mcp"


# ---------------------------------------------------------------------------
# Tool 1: add
# ---------------------------------------------------------------------------
@mcp.tool(description="Adds two numbers together")
def add(
    a: Annotated[float, Field(description="First number")],
    b: Annotated[float, Field(description="Second number")],
) -> str:
    return f"Result: {a + b:g}"


# ---------------------------------------------------------------------------
# Tool 2: greet
# ---------------------------------------------------------------------------
@mcp.tool(description="Returns a greeting in the chosen language")
def greet(
    name: Annotated[str, Field(description="Name of the person to greet")],
    language: Annotated[
        Literal["english", "french", "spanish"],
        Field(description="Language"),
    ],
) -> str:
    greetings = {
        "english": f"Hello, {name}! Welcome to the DevCon MCP Workshop.",
        "french": f"Bonjour, {name} ! Bienvenue au Workshop MCP DevCon.",
        "spanish": f"¡Hola, {name}! Bienvenido al Workshop MCP de DevCon.",
    }
    return greetings[language]


# ---------------------------------------------------------------------------
# Tool 3: get_weather
# ---------------------------------------------------------------------------
@mcp.tool(description="Returns the current temperature for a given city by name")
async def get_weather(
    city: Annotated[str, Field(description="Name of the city")],
) -> str:
    async with httpx.AsyncClient(timeout=10.0) as client:
        geo = await client.get(
            "https://geocoding-api.open-meteo.com/v1/search",
            params={"name": city, "count": 1},
        )
        geo.raise_for_status()
        results: list[dict[str, Any]] = geo.json().get("results") or []
        if not results:
            return f"City not found: {city}"

        latitude = results[0]["latitude"]
        longitude = results[0]["longitude"]

        forecast = await client.get(
            "https://api.open-meteo.com/v1/forecast",
            params={
                "latitude": latitude,
                "longitude": longitude,
                "current_weather": "true",
            },
        )
        forecast.raise_for_status()
        current = forecast.json()["current_weather"]

    return f"Weather in {city}: {current['temperature']}°C, wind {current['windspeed']} km/h"


if __name__ == "__main__":
    print("MCP server running at http://localhost:3000/mcp")
    mcp.run(transport="streamable-http")
