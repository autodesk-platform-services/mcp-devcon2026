using Autodesk.Authentication;
using Autodesk.Authentication.Model;
using Autodesk.Oss;
using Autodesk.Oss.Model;
using Autodesk.SDKManager;
using ModelContextProtocol.Server;
using System.ComponentModel;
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

        builder.Services.AddSingleton<ApsTokenProvider>();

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

        Console.WriteLine("APS MCP server running at http://localhost:3001/mcp");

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
// MCP tools: list_buckets, create_bucket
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
}
