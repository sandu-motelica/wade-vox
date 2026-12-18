using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.Tokens;

namespace Vox.RecommendationApi.Tests;

/// <summary>
/// Runs the real recommendation application in-process, against the real Fuseki when
/// one is reachable.
///
/// The tests mint their own tokens with the same key the host is configured with.
/// That is not a shortcut around authentication: the point of these tests is the
/// ranking and the scoping, and minting a token here is exactly what the Core API
/// would do. Whether a *forged* token is refused is tested separately, by signing
/// with a different key.
/// </summary>
public sealed class RecommendationApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Random per run: a fixed test key in a repository becomes a real key somewhere.</summary>
    public static readonly string SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    public const string Issuer = "vox-core-api";
    public const string Audience = "vox-clients";
    public const string BaseUri = "https://example.org/vox/";

    public static string QueryEndpoint =>
        Environment.GetEnvironmentVariable("VOX_TEST_FUSEKI_QUERY") ?? "http://127.0.0.1:3030/vox/query";

    public static string UpdateEndpoint =>
        Environment.GetEnvironmentVariable("VOX_TEST_FUSEKI_UPDATE") ?? "http://127.0.0.1:3030/vox/update";

    /// <summary>
    /// Configuration is applied as environment variables, not through
    /// ConfigureAppConfiguration.
    ///
    /// The application reads and validates its options at the top of Program.cs, which
    /// runs while the factory is building the host -- before an IWebHostBuilder
    /// configuration callback gets a chance to contribute. Setting them here, in a
    /// static constructor that runs before any host exists, is what actually reaches
    /// the application. The symptom otherwise is every test failing on "SigningKey is
    /// not set", which is the startup guard doing its job.
    /// </summary>
    static RecommendationApiFactory()
    {
        Environment.SetEnvironmentVariable("Recommendation__BaseUri", BaseUri);
        Environment.SetEnvironmentVariable("Recommendation__QueriesPath", TestPaths.QueriesDirectory);
        Environment.SetEnvironmentVariable("Recommendation__Fuseki__QueryEndpoint", QueryEndpoint);
        Environment.SetEnvironmentVariable("Recommendation__Fuseki__TimeoutSeconds", "30");
        Environment.SetEnvironmentVariable("Recommendation__Auth__SigningKey", SigningKey);
        Environment.SetEnvironmentVariable("Recommendation__Auth__Issuer", Issuer);
        Environment.SetEnvironmentVariable("Recommendation__Auth__Audience", Audience);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseEnvironment("Development");

    /// <summary>A client carrying a valid token for the given owner IRI.</summary>
    public HttpClient ClientFor(Uri owner, string identifier = "test-user")
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TokenFor(owner, identifier, SigningKey));
        return client;
    }

    /// <summary>A client whose token is signed with the wrong key.</summary>
    public HttpClient ClientWithForgedToken(Uri owner)
    {
        var otherKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TokenFor(owner, "forger", otherKey));
        return client;
    }

    public static string TokenFor(Uri owner, string identifier, string key, int lifetimeMinutes = 30)
    {
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);

        var expiresAt = DateTime.UtcNow.AddMinutes(lifetimeMinutes);

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, identifier),
                new Claim("vox:owner", owner.AbsoluteUri),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            ],
            // The earlier of "a minute ago" and "a minute before expiry". A negative
            // lifetime must still mint a well-formed token that is merely expired,
            // while a normal lifetime must not push notBefore into the future -- the
            // first attempt at this got the second case wrong and refused every valid
            // token with "not valid before".
            notBefore: Earlier(DateTime.UtcNow.AddMinutes(-1), expiresAt.AddMinutes(-1)),
            expires: expiresAt,
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static DateTime Earlier(DateTime left, DateTime right) => left < right ? left : right;

    /// <summary>
    /// Writes fixture triples straight into a named graph, standing in for the Core
    /// API. The recommendation service cannot write, which is the property under
    /// test everywhere else, so its tests have to arrange data some other way.
    /// </summary>
    public static async Task<bool> TryWriteAsync(string graph, string triples)
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            var update = $"INSERT DATA {{ GRAPH <{graph}> {{ {triples} }} }}";
            var response = await client.PostAsync(
                UpdateEndpoint,
                new FormUrlEncodedContent([new KeyValuePair<string, string>("update", update)]));

            return response.IsSuccessStatusCode;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// Counts the concepts in the public taxonomy graph, so a test can compare the
    /// candidate pool against the data instead of against a literal that has to be
    /// edited every time the taxonomy grows.
    /// </summary>
    public static async Task<int> PublicConceptCountAsync()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        const string query = """
            PREFIX skos: <http://www.w3.org/2004/02/skos/core#>
            SELECT (COUNT(DISTINCT ?c) AS ?n) WHERE {
              GRAPH <https://example.org/vox/graph/public/taxonomy> { ?c a skos:Concept }
            }
            """;

        var response = await client.GetAsync(
            $"{QueryEndpoint}?query={Uri.EscapeDataString(query)}&format=csv");
        response.EnsureSuccessStatusCode();

        var csv = await response.Content.ReadAsStringAsync();
        var lastLine = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries)[^1].Trim();
        return int.Parse(lastLine, CultureInfo.InvariantCulture);
    }

    public static async Task<bool> FusekiReachableAsync()
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var response = await client.GetAsync($"{QueryEndpoint}?query={Uri.EscapeDataString("ASK {}")}");
            return response.IsSuccessStatusCode;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }
}

internal static class TestPaths
{
    /// <summary>
    /// Walks up from the test binary to the repository root, found by the marker file
    /// rather than by a fixed number of "../", which breaks whenever the build layout
    /// changes.
    /// </summary>
    public static string RepositoryRoot
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CLAUDE.md")))
                directory = directory.Parent;

            return directory?.FullName
                   ?? throw new DirectoryNotFoundException("Could not locate the repository root.");
        }
    }

    public static string QueriesDirectory => Path.Combine(RepositoryRoot, "semantic", "queries");
}
