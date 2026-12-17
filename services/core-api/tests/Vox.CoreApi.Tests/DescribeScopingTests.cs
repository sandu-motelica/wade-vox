using VDS.RDF;
using Vox.CoreApi.Security;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Regression tests for a bug that graph scoping introduced into the write path.
///
/// A graph named through the SPARQL protocol's `default-graph-uri` becomes the
/// request's *default* graph, and is **not** also a named graph in that dataset. A
/// query that both scopes this way and matches `GRAPH &lt;g&gt; { ... }` therefore
/// matches nothing — silently, with no error. DescribeAsync did both, returned zero
/// triples, and every save failed SHACL validation because the concept scheme's type
/// triple was missing from the graph being validated.
/// </summary>
[Collection("fuseki")]
public sealed class DescribeScopingTests
{
    private readonly FusekiFixture _fuseki;

    public DescribeScopingTests(FusekiFixture fuseki) => _fuseki = fuseki;

    [SkippableFact]
    public async Task Describe_returns_the_subject_triples_from_the_named_graph()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        var graphUri = new Uri("https://example.org/vox/graph/test/describe");
        var subject = new Uri("https://example.org/vox/id/describe-subject");

        var payload = new Graph();
        payload.Assert(
            payload.CreateUriNode(subject),
            payload.CreateUriNode(new Uri("http://www.w3.org/1999/02/22-rdf-syntax-ns#type")),
            payload.CreateUriNode(new Uri("http://www.w3.org/2004/02/skos/core#ConceptScheme")));
        payload.Assert(
            payload.CreateUriNode(subject),
            payload.CreateUriNode(new Uri("http://purl.org/dc/terms/title")),
            payload.CreateLiteralNode("Describe test", "en"));

        await _fuseki.Store.InsertAsync(payload, graphUri);

        var described = await _fuseki.Store.DescribeAsync(subject, graphUri);

        // The failure this guards against returned an empty graph, not a wrong one.
        Assert.False(described.IsEmpty, "DescribeAsync returned nothing; scoping and GRAPH clash again.");
        Assert.Equal(2, described.Triples.Count);
        Assert.Contains(described.Triples, t =>
            t.Object is IUriNode type &&
            type.Uri.AbsoluteUri == "http://www.w3.org/2004/02/skos/core#ConceptScheme");
    }

    [SkippableFact]
    public async Task Describe_does_not_see_the_same_subject_in_a_different_graph()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        var subject = new Uri("https://example.org/vox/id/describe-shared-subject");
        var mine = new Uri("https://example.org/vox/graph/test/describe-mine");
        var theirs = new Uri("https://example.org/vox/graph/test/describe-theirs");

        foreach (var (graphUri, title) in new[] { (mine, "Mine"), (theirs, "Theirs") })
        {
            var payload = new Graph();
            payload.Assert(
                payload.CreateUriNode(subject),
                payload.CreateUriNode(new Uri("http://purl.org/dc/terms/title")),
                payload.CreateLiteralNode(title, "en"));
            await _fuseki.Store.InsertAsync(payload, graphUri);
        }

        var described = await _fuseki.Store.DescribeAsync(subject, mine);

        var titles = described.Triples
            .Select(t => (t.Object as ILiteralNode)?.Value)
            .Where(v => v is not null)
            .ToList();

        Assert.Contains("Mine", titles);
        Assert.DoesNotContain("Theirs", titles);
    }

    [SkippableFact]
    public async Task A_saved_page_satisfies_the_WebPage_shape()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        // The shape requires dcterms:language with a BCP 47 tag and prov:generatedAtTime
        // with an xsd:dateTime. schema:inLanguage and dcterms:date were used at first;
        // both are plausible and both were rejected, taking the whole save with them.
        var graph = new Graph();
        var page = graph.CreateUriNode(new Uri("https://example.org/vox/id/page-shape-test"));

        graph.Assert(page,
            graph.CreateUriNode(new Uri("http://www.w3.org/1999/02/22-rdf-syntax-ns#type")),
            graph.CreateUriNode(new Uri("https://schema.org/WebPage")));
        graph.Assert(page,
            graph.CreateUriNode(new Uri("https://schema.org/url")),
            graph.CreateUriNode(new Uri("https://example.org/an-article")));
        graph.Assert(page,
            graph.CreateUriNode(new Uri("http://purl.org/dc/terms/language")),
            graph.CreateLiteralNode("ro"));
        graph.Assert(page,
            graph.CreateUriNode(new Uri("http://www.w3.org/ns/prov#generatedAtTime")),
            graph.CreateLiteralNode("2026-12-17T10:00:00Z",
                new Uri("http://www.w3.org/2001/XMLSchema#dateTime")));

        var result = _fuseki.Validator.Validate(graph);

        Assert.True(result.Conforms,
            "WebPage shape rejected a page: " + string.Join(" | ", result.Violations.Select(v => v.ToString())));
    }
}
