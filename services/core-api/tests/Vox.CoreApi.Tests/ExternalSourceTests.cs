using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.External;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// The Wikidata and DBpedia adapters.
///
/// No test here calls a live endpoint: what a public service answers is outside this
/// repository's control. The answers are stubbed, and the tests check that they are read
/// correctly and that an outage is always reported as an outage, never as "no candidates".
/// </summary>
public class ExternalSourceTests
{
    private static ExternalSourceOptions Options => new()
    {
        TimeoutSeconds = 20,
        CacheTtlMinutes = 5,
        UserAgent = "VoX-WADe-StudentProject/0.1",
    };

    private static HttpClient CreateClient(ExternalSourceOptions options)
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
        return client;
    }

    [Fact]
    public async Task An_unreachable_source_is_reported_as_unavailable_not_as_empty()
    {
        // Points the adapter at a port nothing listens on, so the failure path runs
        // without depending on a public service being down.
        var options = new ExternalSourceOptions
        {
            WikidataApiUrl = "http://127.0.0.1:9/api.php",
            TimeoutSeconds = 2,
            CacheTtlMinutes = 1,
        };

        var adapter = new WikidataAdapter(CreateClient(options), new MemoryCache(new MemoryCacheOptions()),
            options, NullLogger<WikidataAdapter>.Instance);

        var result = await adapter.FindCandidatesAsync("anything", "en", 5);

        Assert.False(result.SourceAvailable);
        Assert.NotNull(result.Error);
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public async Task An_unreachable_DBpedia_is_reported_as_unavailable_after_retrying()
    {
        var options = new ExternalSourceOptions
        {
            DBpediaSparqlUrl = "http://127.0.0.1:9/sparql",
            TimeoutSeconds = 2,
            CacheTtlMinutes = 1,
        };

        var adapter = new DBpediaAdapter(CreateClient(options), new MemoryCache(new MemoryCacheOptions()),
            options, NullLogger<DBpediaAdapter>.Instance);

        var result = await adapter.FindCandidatesAsync("anything", "en", 5);

        Assert.False(result.SourceAvailable);
        Assert.Contains("unavailable after", result.Error);
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public async Task A_Wikidata_error_sent_with_status_200_is_an_outage_not_an_empty_result()
    {
        var result = await LookupAsync("""{"error":{"code":"ratelimited","info":"Too many requests."}}""");

        Assert.False(result.SourceAvailable);
        Assert.Contains("ratelimited", result.Error);
    }

    [Fact]
    public async Task A_Wikidata_answer_with_no_matches_is_an_available_source()
    {
        var result = await LookupAsync("""{"search":[],"success":1}""");

        Assert.True(result.SourceAvailable);
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public async Task DBpedia_is_asked_for_JSON_results()
    {
        // DBpedia's XML results put both xml:lang and a datatype on a literal, which the
        // SPARQL XML parser refuses, so every lookup that found something would fail.
        var handler = new StubHandler(
            """
            {"head":{"vars":["resource","label"]},"results":{"bindings":[{
              "resource":{"type":"uri","value":"http://dbpedia.org/resource/Graph"},
              "label":{"type":"literal","xml:lang":"en","value":"Graph"}}]}}
            """, "application/sparql-results+json");

        var result = await DBpedia(handler).FindCandidatesAsync("graph", "en", 5);

        Assert.True(result.SourceAvailable, result.Error);
        Assert.Equal("http://dbpedia.org/resource/Graph", Assert.Single(result.Candidates).Uri);
        Assert.Equal("application/sparql-results+json", handler.Accept);
    }

    [Theory]
    [InlineData("<html>Service under maintenance</html>", "text/html")]
    [InlineData("""{"head":{"vars":["resource"]},"results":{"bindi""", "application/sparql-results+json")]
    public async Task An_unreadable_DBpedia_answer_is_an_outage_not_a_crash(string body, string mediaType)
    {
        var result = await DBpedia(new StubHandler(body, mediaType)).FindCandidatesAsync("graph", "en", 5);

        Assert.False(result.SourceAvailable);
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public async Task An_unreadable_Wikidata_answer_is_an_outage_not_a_crash()
    {
        var result = await LookupAsync("<html>Service under maintenance</html>");

        Assert.False(result.SourceAvailable);
    }

    private static DBpediaAdapter DBpedia(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new MemoryCache(new MemoryCacheOptions()), Options,
            NullLogger<DBpediaAdapter>.Instance);

    private static Task<CandidateLookupResult> LookupAsync(string json)
    {
        var adapter = new WikidataAdapter(new HttpClient(new StubHandler(json)),
            new MemoryCache(new MemoryCacheOptions()), Options, NullLogger<WikidataAdapter>.Instance);
        return adapter.FindCandidatesAsync("anything", "en", 5);
    }

    /// <summary>Answers every request with status 200 and the given body.</summary>
    private sealed class StubHandler(string body, string mediaType = "application/json") : HttpMessageHandler
    {
        public string? Accept { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Accept = request.Headers.Accept.ToString();
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, mediaType),
            });
        }
    }
}
