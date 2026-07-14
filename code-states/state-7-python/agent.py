import asyncio
import os
from contextlib import AsyncExitStack

from dotenv import load_dotenv
from google import genai
from google.genai import types
from mcp import ClientSession
from mcp.client.streamable_http import streamable_http_client

load_dotenv()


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

        # Connect to the APS server
        aps_read, aps_write, *_ = await stack.enter_async_context(
            streamable_http_client("http://localhost:3001/mcp")
        )
        aps = await stack.enter_async_context(ClientSession(aps_read, aps_write))
        await aps.initialize()

        workshop_tools = (await workshop.list_tools()).tools
        aps_tools = (await aps.list_tools()).tools
        all_tools = [*workshop_tools, *aps_tools]

        # Build a lookup map: tool name → MCP client session
        tool_client_map: dict[str, ClientSession] = {}
        for t in workshop_tools:
            tool_client_map[t.name] = workshop
        for t in aps_tools:
            tool_client_map[t.name] = aps

        print(f"Connected. {len(all_tools)} tools available:")
        for t in all_tools:
            print(f"  - {t.name}: {t.description}")

        # Convert MCP tools to Gemini function declarations
        gemini_tools: types.ToolListUnion = [
            types.Tool(
                function_declarations=[
                    types.FunctionDeclaration(
                        name=t.name,
                        description=t.description,
                        parameters_json_schema=t.inputSchema,
                    )
                    for t in all_tools
                ]
            )
        ]

        gemini_client = genai.Client(api_key=os.environ["GEMINI_API_KEY"])
        config = types.GenerateContentConfig(tools=gemini_tools, temperature=0)

        async def ask(user_prompt: str) -> None:
            print()
            print("=" * 60)
            print(f"User: {user_prompt}\n")

            messages: list[types.Content] = [
                types.Content(
                    role="user",
                    parts=[types.Part.from_text(
                        text="You are a concise assistant for AEC professionals. Always include units and be factual."
                    )],
                ),
                types.Content(role="model", parts=[types.Part.from_text(text="Understood.")]),
                types.Content(role="user", parts=[types.Part.from_text(text=user_prompt)]),
            ]

            while True:
                response = await gemini_client.aio.models.generate_content( # pyright: ignore[reportUnknownMemberType]
                    model="gemini-2.5-flash",
                    contents=messages,
                    config=config,
                )

                content = response.candidates[0].content if response.candidates else None
                parts = content.parts if content and content.parts else []
                calls = [p.function_call for p in parts if p.function_call]

                if not calls or content is None:
                    final_text = "".join(p.text or "" for p in parts)
                    print(f"Agent: {final_text}")
                    return

                messages.append(content)

                tool_result_parts: list[types.Part] = []
                for fc in calls:
                    if not fc.name:
                        continue
                    args = dict(fc.args or {})
                    print(f"  → Calling tool: {fc.name}({args})")

                    result = await tool_client_map[fc.name].call_tool(
                        fc.name, arguments=args
                    )
                    result_text = "\n".join(
                        getattr(c, "text", "") or "" for c in result.content
                    )
                    preview = result_text[:120]
                    print(f"  ← Result: {preview}...")

                    tool_result_parts.append(
                        types.Part.from_function_response(
                            name=fc.name,
                            response={"output": result_text},
                        )
                    )

                messages.append(types.Content(role="user", parts=tool_result_parts))

        while True:
            user_input = await asyncio.to_thread(input, "\nYou: ")
            if user_input.strip() == "exit":
                break
            await ask(user_input)


if __name__ == "__main__":
    asyncio.run(main())
