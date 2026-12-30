using VDS.RDF;
using VDS.RDF.Query;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Security;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Tests that hostile input cannot change the structure of a query.
///
/// The plan requires that queries and authorization be tested with malicious input.
/// These inputs are the realistic attacks against a system that takes a term and a
/// language from a browser extension and puts them into SPARQL.
/// </summary>
[Collection(FusekiCollection.Name)]
public class SparqlInjectionTests
{
    private readonly FusekiFixture _fuseki;

    public SparqlInjectionTests(FusekiFixture fuseki) => _fuseki = fuseki;

    /// <summary>
    /// A non-empty scope, so these tests exercise the real query path. An empty scope
    /// short-circuits before the store is contacted, which would make an injection
    /// test pass for the wrong reason.
    /// </summary>
    private GraphScope SeedScope =>
        GraphScope.Of(_fuseki.Vocabulary.GraphForCollection("web-knowledge"));

    /// <summary>
    /// The triples in the seed collection. Only that graph is counted: the store as a
    /// whole changes while tests running in parallel write to their own collections.
    /// </summary>
    private async Task<long> CountSeedTriplesAsync()
    {
        var client = new SparqlQueryClient(new HttpClient(), new Uri(_fuseki.QueryUrl));
        client.DefaultGraphs.Add(SeedScope.Graphs.Single().AbsoluteUri);

        var results = await client.QueryWithResultSetAsync(
            "SELECT (COUNT(*) AS ?n) WHERE { ?s ?p ?o }");

        return long.Parse(((ILiteralNode)results.Results.Single()["n"]).Value);
    }

    [Theory]
    [InlineData("en\" } INSERT DATA { <https://example.org/evil> <https://example.org/p> \"owned\" } #")]
    [InlineData("ro' } DROP ALL #")]
    [InlineData("en\"} } DELETE WHERE { ?s ?p ?o } #")]
    public void An_injected_language_tag_is_refused_before_it_reaches_the_query(string hostileLanguage)
    {
        // The language is checked against a closed list, so a payload disguised as a
        // language tag never becomes query text at all.
        Assert.Throws<ArgumentException>(() =>
            SparqlParameters.Empty.WithLanguage("lang", hostileLanguage));
    }

    [Theory]
    [InlineData("not-a-uri")]
    [InlineData("")]
    [InlineData("   ")]
    public void A_scheme_parameter_that_is_not_an_absolute_IRI_is_refused(string hostileUri)
    {
        Assert.Throws<ArgumentException>(() => SparqlParameters.Empty.WithUri("scheme", hostileUri));
    }

    [Theory]
    [InlineData("https://example.org/x> } DROP ALL #")]
    [InlineData("https://example.org/y> } ; DELETE WHERE { ?s ?p ?o } #")]
    public void An_IRI_carrying_a_payload_is_percent_escaped_and_cannot_close_the_angle_bracket(
        string hostileUri)
    {
        // Such a string does parse as an absolute URI, so rejecting it is not the
        // control that protects us. The control is that dotNetRDF percent-escapes the
        // characters that would otherwise terminate the IRI and start new query text.
        // Verified here against the emitted query string rather than assumed.
        var parameters = SparqlParameters.Empty.WithUri("scheme", hostileUri);
        var emitted = parameters.Apply("SELECT * WHERE { ?scheme ?p ?o }").ToString();

        Assert.DoesNotContain("DROP ALL", emitted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DELETE WHERE", emitted, StringComparison.OrdinalIgnoreCase);
        // The '>' that would have closed the IRI is escaped.
        Assert.Contains("%3E", emitted);
    }

    [Fact]
    public void A_parameter_placeholder_that_is_never_bound_is_a_defect_the_tests_must_catch()
    {
        // dotNetRDF binds ?name SPARQL variables through SetVariable and @name tokens
        // through SetUri/SetLiteral. Mixing the two leaves the placeholder in the
        // query text, which fails as a syntax error at the endpoint rather than
        // silently — but only if something checks. This pins the convention the
        // query library relies on: VoX queries use ?name variables.
        var emitted = SparqlParameters.Empty
            .WithLiteral("term", "knowledge graph")
            .Apply("SELECT * WHERE { ?s ?p ?term }")
            .ToString();

        Assert.Contains("knowledge graph", emitted);
        Assert.DoesNotContain("?term", emitted);
    }

    [SkippableFact]
    public async Task A_hostile_term_is_bound_as_a_literal_and_changes_nothing()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        var before = await CountSeedTriplesAsync();
        Assert.True(before > 0, "the seed collection is empty; run scripts/load-semantic-assets.sh");

        // A scheme IRI that is syntactically valid but contains a payload after it.
        // Bound as one IRI node, it simply matches nothing.
        var hostile = new Uri("https://example.org/vox/id/x%3E%20%7D%20DROP%20ALL%20%23");

        var results = await _fuseki.Store.SelectAsync("q01-collection-terms",
            SparqlParameters.Empty.WithUri("scheme", hostile).WithLanguage("lang", "en"),
            SeedScope);

        Assert.Empty(results.Results);

        // The seed collection still holds everything it held before: nothing was dropped.
        Assert.Equal(before, await CountSeedTriplesAsync());
    }

    [SkippableFact]
    public async Task The_query_endpoint_refuses_an_update_operation()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        // Defence in depth: even if a query name were somehow replaced by update text,
        // the read endpoint must not execute it. This is why query and update are
        // configured as separate endpoints rather than one read-write service.
        var before = await CountSeedTriplesAsync();
        Assert.True(before > 0, "the seed collection is empty; run scripts/load-semantic-assets.sh");

        await Assert.ThrowsAnyAsync<Exception>(() =>
            _fuseki.Store.AskAsync("} DROP ALL; ASK {", SparqlParameters.Empty, SeedScope));

        Assert.Equal(before, await CountSeedTriplesAsync());
    }
}
