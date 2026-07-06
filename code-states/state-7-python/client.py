import asyncio
from contextlib import AsyncExitStack

from mcp import ClientSession
from mcp.client.streamable_http import streamable_http_client
from mcp.types import CallToolResult, TextContent


def first_text(result: CallToolResult) -> str:
    """Return the text of the first content block, if it is text."""
    block = result.content[0]
    return block.text if isinstance(block, TextContent) else str(block)


async def main() -> None:
    async with AsyncExitStack() as stack:
        # Connect to the workshop server
        workshop_read, workshop_write, *_ = await stack.enter_async_context(
            streamable_http_client("http://localhost:3000/mcp")
        )
        workshop = await stack.enter_async_context(
            ClientSession(workshop_read, workshop_write)
        )
        await workshop.initialize()
        print("Connected to workshop MCP server.")

        # Connect to the APS server
        aps_read, aps_write, *_ = await stack.enter_async_context(
            streamable_http_client("http://localhost:3001/mcp")
        )
        aps = await stack.enter_async_context(ClientSession(aps_read, aps_write))
        await aps.initialize()
        print("Connected to APS MCP server.")

        workshop_tools = (await workshop.list_tools()).tools
        aps_tools = (await aps.list_tools()).tools
        all_tools = [*workshop_tools, *aps_tools]

        print("\nAvailable tools:")
        for tool in all_tools:
            print(f"  - {tool.name}: {tool.description}")

        # Chapter 01: add
        add_result = await workshop.call_tool("add", arguments={"a": 12, "b": 30})
        print(f"\nadd(12, 30): {first_text(add_result)}")

        # Chapter 01: greet
        greet_result = await workshop.call_tool(
            "greet", arguments={"name": "Nabil", "language": "spanish"}
        )
        print(f"greet(): {first_text(greet_result)}")

        # Chapter 02: get_weather
        weather_result = await workshop.call_tool(
            "get_weather", arguments={"city": "Amsterdam"}
        )
        print(f"get_weather(): {first_text(weather_result)}")

        # Chapter 03: create_bucket then list_buckets (directly on APS server)
        create_result = await aps.call_tool(
            "create_bucket",
            arguments={
                "bucket_key": "devcon-test-us",
                "policy": "persistent",
                "region": "US",
            },
        )
        print(f"\ncreate_bucket():\n{first_text(create_result)}")

        buckets_result = await aps.call_tool("list_buckets", arguments={"region": "US"})
        print(f"\nlist_buckets():\n{first_text(buckets_result)}")


if __name__ == "__main__":
    asyncio.run(main())