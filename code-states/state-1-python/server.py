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


if __name__ == "__main__":
    print("MCP server running at http://localhost:3000/mcp")
    mcp.run(transport="streamable-http")
