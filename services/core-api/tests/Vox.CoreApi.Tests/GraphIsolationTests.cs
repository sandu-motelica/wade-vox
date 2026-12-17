using VDS.RDF;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Security;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Named-graph isolation between users, verified against a real triple store.
///
/// The threat these guard against is specific: the store is configured with
/// `tdb2:unionDefaultGraph`, so an unscoped query sees *every user's data merged
/// together*. Isolation therefore cannot rest on queries being written carefully —
/// one forgotten FILTER would be a cross-user leak. It rests on the dataset the
/// endpoint is told to assemble.
/// </summary>
[Collection("fuseki")]
public sealed class GraphIsolationTests
{
    private readonly FusekiFixture _fuseki;

    public GraphIsolationTests(FusekiFixture fuseki) => _fuseki = fuseki;

    /// <summary>Writes one distinctive triple into a graph and returns the graph IRI.</summary>
    private async Task<Uri> SeedGraphAsync(string suffix, string marker)
    {
        var graphUri = new Uri($"https://example.org/vox/graph/test/isolation-{suffix}");

        var graph = new Graph();
        graph.Assert(
            graph.CreateUriNode(new Uri($"https://example.org/vox/id/concept-{suffix}")),
            graph.CreateUriNode(new Uri("http://www.w3.org/2004/02/skos/core#prefLabel")),
            graph.CreateLiteralNode(marker, "en"));

        await _fuseki.Store.InsertAsync(graph, graphUri);
        return graphUri;
    }

    [SkippableFact]
    public async Task A_query_scoped_to_one_graph_cannot_see_another()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        var alice = await SeedGraphAsync("alice", "Alice private marker");
        var bob = await SeedGraphAsync("bob", "Bob private marker");

        Assert.True(await IsVisibleAsync("Alice private marker", GraphScope.Of(alice)));
        Assert.False(await IsVisibleAsync("Bob private marker", GraphScope.Of(alice)));

        Assert.True(await IsVisibleAsync("Bob private marker", GraphScope.Of(bob)));
        Assert.False(await IsVisibleAsync("Alice private marker", GraphScope.Of(bob)));
    }

    [SkippableFact]
    public async Task An_unscoped_query_would_see_both_which_is_why_scoping_is_mandatory()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        await SeedGraphAsync("alice", "Alice private marker");
        await SeedGraphAsync("bob", "Bob private marker");

        // Demonstrates the hazard directly: the union default graph merges everything.
        // This is what the application would expose if it ever queried unscoped, and
        // it is why IRdfStore has no overload that omits a scope.
        Assert.True(await IsVisibleUnscopedAsync("Alice private marker"));
        Assert.True(await IsVisibleUnscopedAsync("Bob private marker"));
    }

    [SkippableFact]
    public async Task An_empty_scope_returns_nothing_and_never_falls_back_to_the_union()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        await SeedGraphAsync("alice", "Alice private marker");

        // A user who owns nothing. If an empty scope were sent to the endpoint as zero
        // default-graph-uri parameters, Fuseki would fall back to its own default
        // graph — the union — and this user would see everyone's data.
        Assert.False(await IsVisibleAsync("Alice private marker", GraphScope.Empty));
    }

    [SkippableFact]
    public async Task A_scope_naming_a_graph_that_does_not_exist_returns_nothing()
    {
        Skip.IfNot(_fuseki.Available, _fuseki.SkipReason);

        await SeedGraphAsync("alice", "Alice private marker");

        Assert.False(await IsVisibleAsync("Alice private marker",
            GraphScope.Of(new Uri("https://example.org/vox/graph/test/never-created"))));
    }

    [Fact]
    public void Restrict_returns_an_empty_scope_when_the_graph_is_not_in_it()
    {
        var mine = new Uri("https://example.org/vox/graph/collection/mine");
        var theirs = new Uri("https://example.org/vox/graph/collection/theirs");

        var scope = GraphScope.Of(mine);

        Assert.True(scope.Restrict(mine).Includes(mine));
        Assert.True(scope.Restrict(theirs).IsEmpty);
    }

    [Fact]
    public void An_empty_scope_is_empty_and_includes_nothing()
    {
        Assert.True(GraphScope.Empty.IsEmpty);
        Assert.False(GraphScope.Empty.Includes(new Uri("https://example.org/vox/graph/anything")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("user@example.com")]   // personal data: refused, not hashed
    public void Unusable_identifiers_are_refused(string? raw)
        => Assert.False(VoxUser.TryParse(raw, out _));

    [Fact]
    public void An_over_long_identifier_is_refused()
        => Assert.False(VoxUser.TryParse(new string('a', 101), out _));

    [Fact]
    public void A_plausible_identifier_is_accepted_and_trimmed()
    {
        Assert.True(VoxUser.TryParse("  student-01  ", out var user));
        Assert.Equal("student-01", user.Identifier);
    }

    /// <summary>
    /// Whether a label is visible within a scope, asked through the ordinary scoped
    /// read path -- the same code every endpoint uses, not a test-only shortcut.
    /// </summary>
    private Task<bool> IsVisibleAsync(string marker, GraphScope scope) =>
        _fuseki.Store.AskAsync(
            // ?marker, not @marker: WithLiteral binds a SPARQL variable. The two
            // token styles are not interchangeable, and @marker simply never binds.
            "ASK { ?s <http://www.w3.org/2004/02/skos/core#prefLabel> ?label " +
            "FILTER(STR(?label) = STR(?marker)) }",
            SparqlParameters.Empty.WithLiteral("marker", marker),
            scope);

    /// <summary>The same question asked with no scope at all, straight at the endpoint.</summary>
    private async Task<bool> IsVisibleUnscopedAsync(string marker)
    {
        var client = new VDS.RDF.Query.SparqlQueryClient(new HttpClient(), new Uri(_fuseki.QueryUrl));
        var results = await client.QueryWithResultSetAsync(
            "ASK { ?s <http://www.w3.org/2004/02/skos/core#prefLabel> " +
            $"\"{marker}\"@en }}");
        return results.Result;
    }
}
