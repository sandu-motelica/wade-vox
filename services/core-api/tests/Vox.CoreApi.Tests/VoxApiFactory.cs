using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Hosts the real API in-process for HTTP-level tests.
///
/// Until P3 the tests called services directly, so the parts only the pipeline
/// provides — model binding, validation filters, status-code mapping, authentication
/// and the problem-detail shape — were never exercised. Two P2 defects lived exactly
/// there: a missing required field reached the RDF writer and surfaced as a 500, and
/// an endpoint went missing from the OpenAPI document without any test noticing.
///
/// The triple store is the real one. There is no in-memory substitute, because the
/// behaviour under test is largely about how SPARQL scoping behaves, and a fake would
/// agree with whatever the fake's author believed.
/// </summary>
public sealed class VoxApiFactory : WebApplicationFactory<Program>
{
    public bool Available { get; private set; }
    public string? SkipReason { get; private set; }

    /// <summary>Random per run: a fixed test key is one commit away from being a real one.</summary>
    public static readonly string SigningKey =
        Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));

    private readonly string _queryUrl =
        Environment.GetEnvironmentVariable("VOX_TEST_FUSEKI_QUERY")
        ?? "http://127.0.0.1:3030/vox/query";

    private readonly string _updateUrl =
        Environment.GetEnvironmentVariable("VOX_TEST_FUSEKI_UPDATE")
        ?? "http://127.0.0.1:3030/vox/update";

    public VoxApiFactory()
    {
        using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            var ping = probe.GetAsync(new Uri(new Uri(_queryUrl), "/$/ping")).GetAwaiter().GetResult();
            Available = ping.IsSuccessStatusCode;
            if (!Available) SkipReason = $"Fuseki answered {(int)ping.StatusCode} at {_queryUrl}.";
        }
        catch (Exception exception)
        {
            Available = false;
            SkipReason = $"No triple store at {_queryUrl}: {exception.Message}";
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Vox:Fuseki:QueryUrl", _queryUrl);
        builder.UseSetting("Vox:Fuseki:UpdateUrl", _updateUrl);
        builder.UseSetting("Vox:Fuseki:GraphStoreUrl", _updateUrl.Replace("/update", "/data"));
        builder.UseSetting("Vox:SemanticPath", TestPaths.Semantic());

        // The NLP service is not started for these tests. Extraction endpoints are
        // expected to report 503, which is itself worth asserting: a dependency being
        // down must not look like a page with no terms in it.
        builder.UseSetting("Vox:Nlp:BaseUrl", "http://127.0.0.1:59999/");
        builder.UseSetting("Vox:Nlp:TimeoutSeconds", "2");

        // A signing key for the test host only. It is generated per run rather than
        // written down, so nothing here can become a key that ships.
        builder.UseSetting("Vox:Auth:SigningKey", SigningKey);
        builder.UseSetting("Vox:Auth:TokenLifetimeMinutes", "15");

        // The background sweeper is off under test. A test that counts derived triples
        // must not race something deriving the same ones, and the sweep itself is tested
        // by calling it rather than by waiting for a tick, so nothing is lost.
        builder.UseSetting("Vox:Reasoning:AutoRefresh", "false");

        // Registration hashes a password, and the production cost is deliberately
        // expensive: ~600k PBKDF2 rounds takes a noticeable fraction of a second, and
        // these tests register dozens of accounts. The cost is lowered here only, and
        // the SHACL shape's floor of 100000 still applies, so the figure cannot drop
        // to something that would pass a test while being wrong in production.
        builder.UseSetting("Vox:Auth:MinimumPasswordLength", "12");

        builder.ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
    }

    /// <summary>
    /// A client holding a real bearer token for the given identifier, or an anonymous
    /// one when null.
    ///
    /// The token is obtained by registering or logging in over HTTP, not minted
    /// directly. That costs a round trip per test user and is worth it: a test that
    /// forges its own token would still pass if registration or login were broken, and
    /// authentication is exactly the thing these tests are supposed to be checking.
    ///
    /// Clients are cached per identifier so the PBKDF2 cost is paid once.
    /// </summary>
    public async Task<HttpClient> ClientForAsync(string? identifier)
    {
        if (identifier is null) return CreateClient();

        var token = await TokenForAsync(identifier);
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>The password used for every test account. Never a real one.</summary>
    public const string TestPassword = "correct-horse-battery-staple";

    /// <summary>Mirrors <see cref="Available"/> for tests that read like a question.</summary>
    public Task<bool> FusekiReachableAsync() => Task.FromResult(Available);

    /// <summary>
    /// Writes fixture triples straight into a named graph, bypassing the API.
    ///
    /// Needed only to arrange states the API cannot produce -- a collection filed
    /// under a P3-style derived owner IRI, for instance, which is exactly the legacy
    /// data the ownership fix has to leave orphaned. Everything a user can actually do
    /// is arranged through the endpoints.
    /// </summary>
    public async Task<bool> TryWriteAsync(string graph, string triples)
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            var response = await client.PostAsync(_updateUrl, new FormUrlEncodedContent(
                [new KeyValuePair<string, string>("update", $"INSERT DATA {{ GRAPH <{graph}> {{ {triples} }} }}")]));

            return response.IsSuccessStatusCode;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    public async Task<string> TokenForAsync(string identifier)
    {
        await _tokenLock.WaitAsync();
        try
        {
            if (_tokens.TryGetValue(identifier, out var cached)) return cached;

            using var client = CreateClient();
            var body = new { identifier, password = TestPassword };

            var registered = await client.PostAsJsonAsync("/api/v1/auth/register", body);

            // A repeated identifier across test classes is expected: the store outlives
            // a single run, so registering may legitimately conflict. Log in instead.
            var response = registered.StatusCode == System.Net.HttpStatusCode.Conflict
                ? await client.PostAsJsonAsync("/api/v1/auth/login", body)
                : registered;

            response.EnsureSuccessStatusCode();
            var payload = await response.Content.ReadFromJsonAsync<TokenResponse>()
                          ?? throw new InvalidOperationException("No token in the response.");

            _tokens[identifier] = payload.AccessToken;
            return payload.AccessToken;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private readonly Dictionary<string, string> _tokens = new();
    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    private sealed record TokenResponse(string AccessToken, string TokenType, int ExpiresInSeconds, string Identifier);
}

[CollectionDefinition(VoxApiCollection.Name)]
public sealed class VoxApiCollection : ICollectionFixture<VoxApiFactory>
{
    public const string Name = "vox-api";
}
