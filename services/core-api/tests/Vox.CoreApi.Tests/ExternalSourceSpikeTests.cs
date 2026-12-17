using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.External;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Live checks against Wikidata and DBpedia.
///
/// These are the evidence for requirement V04: the lookup is real, not mocked. They
/// are tagged as network tests and skip when the endpoint is unreachable, because a
/// public endpoint being down is not a defect in this repository — but the skip is
/// reported rather than hidden, and the adapters are required to report unavailability
/// correctly, which the local tests above verify without a network.
/// </summary>
[Trait("Category", "Network")]
public class ExternalSourceSpikeTests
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

    [SkippableFact]
    public async Task Wikidata_returns_real_candidates_for_an_English_term()
    {
        var options = Options;
        var adapter = new WikidataAdapter(CreateClient(options), new MemoryCache(new MemoryCacheOptions()),
            options, NullLogger<WikidataAdapter>.Instance);

        var result = await adapter.FindCandidatesAsync("knowledge graph", "en", 5);

        Skip.IfNot(result.SourceAvailable, $"Wikidata unavailable: {result.Error}");

        Assert.NotEmpty(result.Candidates);
        Assert.All(result.Candidates, c =>
        {
            Assert.StartsWith("http://www.wikidata.org/entity/Q", c.Uri);
            Assert.InRange(c.Score, 0m, 1m);
            Assert.False(string.IsNullOrWhiteSpace(c.Explanation));
        });

        // Q33002955 is the general notion of a knowledge graph. Verified against the
        // live endpoint on 2026-12-17; see docs/spike/P1-external-sources.md.
        Assert.Contains(result.Candidates, c => c.Uri.EndsWith("/Q33002955"));
    }

    [SkippableFact]
    public async Task Wikidata_candidates_for_an_ambiguous_term_require_disambiguation()
    {
        var options = Options;
        var adapter = new WikidataAdapter(CreateClient(options), new MemoryCache(new MemoryCacheOptions()),
            options, NullLogger<WikidataAdapter>.Instance);

        var result = await adapter.FindCandidatesAsync("knowledge graph", "en", 5);
        Skip.IfNot(result.SourceAvailable, $"Wikidata unavailable: {result.Error}");

        // "knowledge graph" returns both the general notion (Q33002955) and Google's
        // product (Q648625). The system must surface both rather than silently pick
        // one: this is the concrete case behind the "no automatic acceptance of
        // ambiguous candidates" rule.
        var uris = result.Candidates.Select(c => c.Uri).ToList();
        Skip.If(!uris.Any(u => u.EndsWith("/Q648625")),
            "Wikidata no longer returns Q648625 for this term; the ambiguity example needs revisiting.");

        Assert.True(result.Candidates.Count > 1,
            "an ambiguous term must yield more than one candidate for the user to choose from");
    }

    [SkippableFact]
    public async Task Wikidata_searches_in_Romanian()
    {
        var options = Options;
        var adapter = new WikidataAdapter(CreateClient(options), new MemoryCache(new MemoryCacheOptions()),
            options, NullLogger<WikidataAdapter>.Instance);

        var result = await adapter.FindCandidatesAsync("web semantic", "ro", 5);
        Skip.IfNot(result.SourceAvailable, $"Wikidata unavailable: {result.Error}");

        Assert.NotEmpty(result.Candidates);
    }

    [SkippableFact]
    public async Task DBpedia_returns_a_real_resource_or_reports_itself_unavailable()
    {
        var options = Options;
        var adapter = new DBpediaAdapter(CreateClient(options), new MemoryCache(new MemoryCacheOptions()),
            options, NullLogger<DBpediaAdapter>.Instance);

        var result = await adapter.FindCandidatesAsync("Semantic Web", "en", 5);

        // The public DBpedia endpoint was intermittent during the P1 spike. Either
        // outcome is acceptable; what is not acceptable is reporting an outage as
        // "no candidates found".
        if (!result.SourceAvailable)
        {
            Assert.NotNull(result.Error);
            Assert.Empty(result.Candidates);
            Skip.If(true, $"DBpedia unavailable, which the adapter reported correctly: {result.Error}");
            return;
        }

        Assert.All(result.Candidates, c =>
        {
            Assert.StartsWith("http://dbpedia.org/resource/", c.Uri);
            Assert.InRange(c.Score, 0m, 1m);
        });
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
}
