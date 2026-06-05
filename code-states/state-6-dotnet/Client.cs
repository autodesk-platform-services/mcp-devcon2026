using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace DevconWorkshop;

public class Client
{
    public static async Task Main(string[] args)
    {
        // Connect to the workshop server
        await using var workshopClient = await McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri("http://localhost:3000/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                Name = "devcon-workshop-client",
            }),
            new McpClientOptions
            {
                ClientInfo = new Implementation { Name = "devcon-workshop-client", Version = "1.0.0" }
            });
        Console.WriteLine("Connected to workshop MCP server.");

        // Connect to the APS server
        await using var apsClient = await McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri("http://localhost:3001/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                Name = "devcon-aps-client",
            }),
            new McpClientOptions
            {
                ClientInfo = new Implementation { Name = "devcon-aps-client", Version = "1.0.0" }
            });
        Console.WriteLine("Connected to APS MCP server.");

        var workshopTools = await workshopClient.ListToolsAsync();
        var apsTools = await apsClient.ListToolsAsync();
        var allTools = workshopTools.Concat(apsTools).ToList();

        Console.WriteLine("\nAvailable tools:");
        foreach (var tool in allTools)
        {
            Console.WriteLine($"  - {tool.Name}: {tool.Description}");
        }

        // Chapter 01: add
        var addResult = await workshopClient.CallToolAsync(
            "add",
            new Dictionary<string, object?> { ["a"] = 12, ["b"] = 30 });
        Console.WriteLine($"\nadd(12, 30): {addResult.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text}");

        // Chapter 01: greet
        var greetResult = await workshopClient.CallToolAsync(
            "greet",
            new Dictionary<string, object?> { ["name"] = "Nabil", ["language"] = "spanish" });
        Console.WriteLine($"greet(): {greetResult.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text}");

        // Chapter 02: get_weather
        var weatherResult = await workshopClient.CallToolAsync(
            "get_weather",
            new Dictionary<string, object?> { ["city"] = "Amsterdam" });
        Console.WriteLine($"get_weather(): {weatherResult.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text}");

        // Chapter 03: create_bucket then list_buckets (directly on APS server)
        var createResult = await apsClient.CallToolAsync(
            "create_bucket",
            new Dictionary<string, object?>
            {
                ["bucket_key"] = "devcon-test-us",
                ["policy"] = "persistent",
                ["region"] = "US",
            });
        Console.WriteLine($"\ncreate_bucket():\n{createResult.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text}");

        var bucketsResult = await apsClient.CallToolAsync(
            "list_buckets",
            new Dictionary<string, object?> { ["region"] = "US" });
        Console.WriteLine($"\nlist_buckets():\n{bucketsResult.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text}");
    }
}
