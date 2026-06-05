using System.Text.Json;
using Google.GenAI;
using Google.GenAI.Types;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Tool = Google.GenAI.Types.Tool;
using GenAIClient = Google.GenAI.Client;

namespace DevconWorkshop;

public class Agent
{
    public static async Task Main(string[] args)
    {
        // Connect to both MCP servers
        await using var workshopClient = await McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri("http://localhost:3000/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                Name = "devcon-agent-workshop",
            }),
            new McpClientOptions
            {
                ClientInfo = new Implementation { Name = "devcon-agent-workshop", Version = "1.0.0" }
            });

        await using var apsClient = await McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri("http://localhost:3001/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                Name = "devcon-agent-aps",
            }),
            new McpClientOptions
            {
                ClientInfo = new Implementation { Name = "devcon-agent-aps", Version = "1.0.0" }
            });

        var workshopTools = await workshopClient.ListToolsAsync();
        var apsTools = await apsClient.ListToolsAsync();
        var allTools = workshopTools.Concat(apsTools).ToList();

        var toolClientMap = new Dictionary<string, McpClient>();
        foreach (var t in workshopTools) toolClientMap[t.Name] = workshopClient;
        foreach (var t in apsTools) toolClientMap[t.Name] = apsClient;

        Console.WriteLine($"Connected. {allTools.Count} tools available:");
        foreach (var t in allTools)
        {
            Console.WriteLine($"  - {t.Name}: {t.Description}");
        }

        var geminiTools = new List<Tool>
        {
            new Tool
            {
                FunctionDeclarations = allTools.Select(t => new FunctionDeclaration
                {
                    Name = t.Name,
                    Description = t.Description,
                    Parameters = ConvertSchema(t.JsonSchema),
                }).ToList()
            }
        };

        var apiKey = System.Environment.GetEnvironmentVariable("GEMINI_API_KEY")
            ?? throw new InvalidOperationException("GEMINI_API_KEY environment variable is not set.");
        var gemini = new GenAIClient(apiKey: apiKey);

        while (true)
        {
            Console.Write("\nYou: ");
            var input = Console.ReadLine();
            if (input is null || input == "exit") break;
            await Ask(gemini, geminiTools, toolClientMap, input);
        }
    }

    private static async Task Ask(
        GenAIClient gemini,
        List<Tool> tools,
        Dictionary<string, McpClient> toolClientMap,
        string userPrompt)
    {
        Console.WriteLine();
        Console.WriteLine(new string('=', 60));
        Console.WriteLine($"User: {userPrompt}\n");

        var messages = new List<Content>
        {
            new Content { Role = "user", Parts = new List<Part> { new Part { Text = "You are a concise assistant for AEC professionals. Always include units and be factual." } } },
            new Content { Role = "model", Parts = new List<Part> { new Part { Text = "Understood." } } },
            new Content { Role = "user", Parts = new List<Part> { new Part { Text = userPrompt } } },
        };

        while (true)
        {
            var response = await gemini.Models.GenerateContentAsync(
                "gemini-2.5-flash",
                messages,
                new GenerateContentConfig { Tools = tools, Temperature = 0 });

            var candidate = response.Candidates![0].Content!;
            var parts = candidate.Parts ?? new List<Part>();
            var toolCallParts = parts.Where(p => p.FunctionCall != null).ToList();

            if (toolCallParts.Count == 0)
            {
                var finalText = string.Concat(parts.Select(p => p.Text ?? ""));
                Console.WriteLine($"Agent: {finalText}");
                return;
            }

            var toolResults = new List<Part>();
            foreach (var part in toolCallParts)
            {
                var name = part.FunctionCall!.Name!;
                var fnArgs = part.FunctionCall.Args ?? new Dictionary<string, object>();
                Console.WriteLine($"  → Calling tool: {name}({JsonSerializer.Serialize(fnArgs)})");

                var mcpArgs = fnArgs.ToDictionary(kvp => kvp.Key, kvp => (object?)kvp.Value);
                var result = await toolClientMap[name].CallToolAsync(name, mcpArgs);
                var resultText = string.Join("\n",
                    result.Content.OfType<TextContentBlock>().Select(c => c.Text ?? ""));
                Console.WriteLine($"  ← Result: {resultText[..Math.Min(120, resultText.Length)]}...");

                toolResults.Add(new Part
                {
                    FunctionResponse = new FunctionResponse
                    {
                        Name = name,
                        Response = new Dictionary<string, object> { ["output"] = resultText },
                    }
                });
            }

            messages.Add(new Content { Role = "model", Parts = parts });
            messages.Add(new Content { Role = "user", Parts = toolResults });
        }
    }

    private static Schema? ConvertSchema(JsonElement? element)
    {
        if (element == null || element.Value.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var el = element.Value;
        var schema = new Schema();

        if (el.TryGetProperty("type", out var typeProp) && typeProp.ValueKind == JsonValueKind.String)
        {
            schema.Type = typeProp.GetString() switch
            {
                "object" => Google.GenAI.Types.Type.Object,
                "string" => Google.GenAI.Types.Type.String,
                "number" => Google.GenAI.Types.Type.Number,
                "integer" => Google.GenAI.Types.Type.Integer,
                "boolean" => Google.GenAI.Types.Type.Boolean,
                "array" => Google.GenAI.Types.Type.Array,
                _ => (Google.GenAI.Types.Type?)null,
            };
        }

        if (el.TryGetProperty("description", out var descProp) && descProp.ValueKind == JsonValueKind.String)
        {
            schema.Description = descProp.GetString();
        }

        if (el.TryGetProperty("enum", out var enumProp) && enumProp.ValueKind == JsonValueKind.Array)
        {
            schema.Enum = enumProp.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()!)
                .ToList();
        }

        if (el.TryGetProperty("properties", out var propsProp) && propsProp.ValueKind == JsonValueKind.Object)
        {
            var properties = new Dictionary<string, Schema>();
            foreach (var prop in propsProp.EnumerateObject())
            {
                var childSchema = ConvertSchema(prop.Value);
                if (childSchema != null)
                {
                    properties[prop.Name] = childSchema;
                }
            }
            schema.Properties = properties;
        }

        if (el.TryGetProperty("required", out var requiredProp) && requiredProp.ValueKind == JsonValueKind.Array)
        {
            schema.Required = requiredProp.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()!)
                .ToList();
        }

        if (el.TryGetProperty("items", out var itemsProp) && itemsProp.ValueKind == JsonValueKind.Object)
        {
            schema.Items = ConvertSchema(itemsProp);
        }

        return schema;
    }
}
