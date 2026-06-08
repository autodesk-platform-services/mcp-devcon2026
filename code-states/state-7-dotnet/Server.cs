using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevconWorkshop;

public class Server
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.Configure<JsonSerializerOptions>(o =>
            o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)));

        builder.Services.AddHttpClient();

        builder.Services
            .AddMcpServer(o =>
            {
                o.ServerInfo = new() { Name = "devcon-workshop-server", Version = "1.0.0" };
            })
            .WithHttpTransport(options => options.Stateless = true)
            .WithTools<MathTools>()
            .WithTools<GreetingTools>()
            .WithTools<WeatherTools>();

        var app = builder.Build();
        app.Urls.Add("http://localhost:3000");
        app.MapMcp("/mcp");

        Console.WriteLine("MCP server running at http://localhost:3000/mcp");

        await app.RunAsync();
    }
}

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

// ---------------------------------------------------------------------------
// Tool 3: get_weather
// ---------------------------------------------------------------------------
[McpServerToolType]
public class WeatherTools
{
    [McpServerTool(Name = "get_weather"), Description("Returns the current temperature for a given city by name")]
    public static async Task<string> GetWeather(
        HttpClient http,
        [Description("Name of the city")] string city)
    {
        var geoData = await http.GetFromJsonAsync<JsonElement>(
            $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city)}&count=1");

        if (!geoData.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
            return $"City not found: {city}";

        var lat = results[0].GetProperty("latitude").GetDouble();
        var lon = results[0].GetProperty("longitude").GetDouble();

        var data = await http.GetFromJsonAsync<JsonElement>(
            $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current_weather=true");

        var current = data.GetProperty("current_weather");
        var temp = current.GetProperty("temperature").GetDouble();
        var wind = current.GetProperty("windspeed").GetDouble();

        return $"Weather in {city}: {temp}°C, wind {wind} km/h";
    }
}
