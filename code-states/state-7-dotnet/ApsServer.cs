using Autodesk.Authentication;
using Autodesk.Authentication.Model;
using Autodesk.Oss;
using Autodesk.Oss.Model;
using Autodesk.SDKManager;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevconWorkshop;

public class ApsServer
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.Configure<JsonSerializerOptions>(o =>
            o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)));

        builder.Services.AddSingleton<SDKManager>(_ =>
            SdkManagerBuilder.Create()
                .Add(new ApsConfiguration())
                .Add(ResiliencyConfiguration.CreateDefault())
                .Build());

        builder.Services.AddSingleton<AuthenticationClient>(sp =>
            new AuthenticationClient(sp.GetRequiredService<SDKManager>()));

        builder.Services.AddSingleton<OssClient>(sp =>
            new OssClient(sp.GetRequiredService<SDKManager>()));

        builder.Services.AddHttpClient();

        builder.Services.AddSingleton<ApsTokenProvider>();
        builder.Services.AddSingleton<UserTokenProvider>();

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

        app.MapGet("/auth/login", (IConfiguration cfg) =>
        {
            var clientId = cfg["APS_CLIENT_ID"]
                ?? throw new InvalidOperationException("Missing APS_CLIENT_ID in environment.");
            var query = new Dictionary<string, string?>
            {
                ["response_type"] = "code",
                ["client_id"] = clientId,
                ["redirect_uri"] = "http://localhost:3001/auth/callback",
                ["scope"] = "data:read",
            };
            var url = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(
                "https://developer.api.autodesk.com/authentication/v2/authorize", query);
            return Results.Redirect(url);
        });

        app.MapGet("/auth/callback", async (string? code, UserTokenProvider users) =>
        {
            if (code is null)
                return Results.BadRequest("Missing authorization code.");

            try
            {
                await users.ExchangeCodeAsync(code, default);
                return Results.Content(
                    "<h1>Login successful!</h1><p>Close this tab and return to VS Code.</p>",
                    "text/html");
            }
            catch (Exception ex)
            {
                return Results.Content($"Token exchange failed: {ex.Message}", "text/plain", null, 500);
            }
        });

        Console.WriteLine("APS MCP server running at http://localhost:3001/mcp");
        Console.WriteLine("Login at http://localhost:3001/auth/login");

        await app.RunAsync();
    }
}

// ---------------------------------------------------------------------------
// APS token provider: cached 2-legged token with auto-refresh
// ---------------------------------------------------------------------------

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

// ---------------------------------------------------------------------------
// User token provider: 3-legged OAuth, set when /auth/callback exchanges code
// ---------------------------------------------------------------------------

public sealed class UserTokenProvider
{
    private const string RedirectUri = "http://localhost:3001/auth/callback";

    private readonly AuthenticationClient _authClient;
    private readonly string _clientId;
    private readonly string _clientSecret;
    private string? _userAccessToken;

    public UserTokenProvider(AuthenticationClient authClient, IConfiguration config)
    {
        _authClient = authClient;
        _clientId = config["APS_CLIENT_ID"]
            ?? throw new InvalidOperationException("Missing APS_CLIENT_ID in environment.");
        _clientSecret = config["APS_CLIENT_SECRET"]
            ?? throw new InvalidOperationException("Missing APS_CLIENT_SECRET in environment.");
    }

    public string? CurrentToken => _userAccessToken;

    public async Task ExchangeCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var token = await _authClient.GetThreeLeggedTokenAsync(
            _clientId,           
            code,            
            RedirectUri, 
            clientSecret: _clientSecret);

        _userAccessToken = token.AccessToken;
        Console.WriteLine("User authenticated via 3-legged OAuth.");
    }
}

// ---------------------------------------------------------------------------
// MCP tools: list_buckets, create_bucket, get_user_info
// ---------------------------------------------------------------------------

[McpServerToolType]
public class ApsTools
{
    [McpServerTool(Name = "list_buckets"), Description("Lists all OSS storage buckets belonging to this APS application")]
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

    [McpServerTool(Name = "get_user_info"), Description("Returns the Autodesk profile of the currently logged-in user. The user must first authenticate by visiting http://localhost:3001/auth/login in their browser.")]
    public static async Task<string> GetUserInfo(UserTokenProvider users, HttpClient http)
    {
        if (users.CurrentToken is null)
            return "Not authenticated. Ask the user to open http://localhost:3001/auth/login in their browser to log in with Autodesk.";

        using var request = new HttpRequestMessage(HttpMethod.Get, "https://developer.api.autodesk.com/userinfo");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", users.CurrentToken);

        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
            return $"Error: {(int)response.StatusCode}";

        await using var stream = await response.Content.ReadAsStreamAsync();
        using var doc = await JsonDocument.ParseAsync(stream);
        var root = doc.RootElement;
        var name = root.TryGetProperty("name", out var n) ? n.GetString() : null;
        var email = root.TryGetProperty("email", out var e) ? e.GetString() : null;
        var sub = root.TryGetProperty("sub", out var s) ? s.GetString() : null;
        return $"Name: {name}\nEmail: {email}\nAutodesk ID: {sub}";
    }
}
