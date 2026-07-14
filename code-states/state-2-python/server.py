from typing import Annotated, Literal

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
# Tool 3: estimate_cost
# ---------------------------------------------------------------------------
@mcp.tool(
    description="Estimates the cost of a building material based on volume. Returns a formatted cost breakdown."
)
def estimate_cost(
    material: Annotated[
        Literal["concrete", "steel", "timber", "glass"],
        Field(description="Building material"),
    ],
    volume: Annotated[float, Field(description="Volume in cubic metres")],
) -> str:
    rates = {"concrete": 150, "steel": 950, "timber": 400, "glass": 1200}
    rate = rates[material]
    total = rate * volume
    return f"Cost estimate: {volume:g} m³ of {material} at ${rate}/m³ = ${total:,.0f}"


if __name__ == "__main__":
    print("MCP server running at http://localhost:3000/mcp")
    mcp.run(transport="streamable-http")
