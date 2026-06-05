using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<JsonSerializerOptions>(o =>
    o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)));

builder.Services
    .AddMcpServer(o =>
    {
        o.ServerInfo = new() { Name = "devcon-workshop-server", Version = "1.0.0" };
    })
    .WithHttpTransport(options => options.Stateless = true)
    .WithTools<MathTools>()
    .WithTools<GreetingTools>()
    .WithTools<CostTools>();

var app = builder.Build();
app.Urls.Add("http://localhost:3000");
app.MapMcp("/mcp");

Console.WriteLine("MCP server running at http://localhost:3000/mcp");

app.Run();

// ---------------------------------------------------------------------------
// Tool 1: add
// ---------------------------------------------------------------------------

public class MathTools
{
    [McpServerTool(Name = "add"), Description("Adds two numbers together")]
    public static string Add(
        [Description("First number")] double a,
        [Description("Second number")] double b)
        => $"Result: {a + b}";
}


public enum Language
{
    English,
    French,
    Spanish,
}

// ---------------------------------------------------------------------------
// Tool 2: greet
// ---------------------------------------------------------------------------
[McpServerToolType]
public class GreetingTools
{
    [McpServerTool(Name = "greet"), Description("Returns a greeting in the chosen language")]
    public static string Greet(
        [Description("Name of the person to greet")] string name,
        [Description("Language")] Language language)

        => language switch
        {
            Language.English => $"Hello, {name}! Welcome to the DevCon MCP Workshop.",
            Language.French => $"Bonjour, {name} ! Bienvenue au Workshop MCP DevCon.",
            Language.Spanish => $"¡Hola, {name}! Bienvenido al Workshop MCP de DevCon.",
            _ => throw new ArgumentOutOfRangeException(nameof(language)),
        };
}

public enum Material
{
    Concrete,
    Steel,
    Timber,
    Glass,
}

// ---------------------------------------------------------------------------
// Tool 3: estimate_cost
// ---------------------------------------------------------------------------
[McpServerToolType]
public class CostTools
{
    [McpServerTool(Name = "estimate_cost"),
     Description("Estimates the cost of a building material based on volume. Returns a formatted cost breakdown.")]
    public static string EstimateCost(
        [Description("Building material")] Material material,
        [Description("Volume in cubic metres")] double volume)
    {
        var rate = material switch
        {
            Material.Concrete => 150,
            Material.Steel => 950,
            Material.Timber => 400,
            Material.Glass => 1200,
            _ => throw new ArgumentOutOfRangeException(nameof(material)),
        };
        var total = rate * volume;
        return $"Cost estimate: {volume} m³ of {material.ToString().ToLowerInvariant()} at ${rate}/m³ = ${total:N0}";
    }
}
