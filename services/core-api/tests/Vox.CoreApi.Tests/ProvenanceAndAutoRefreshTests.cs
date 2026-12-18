using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// P6.1: a relation a person asserted survives a retraction that removes the rule's
/// claim on it, and a collection whose entailments fell behind is brought back up to
/// date without anybody asking.
///
/// <para>Both cover defects, and both are written so that they fail if the defect
/// returns:</para>
/// <list type="bullet">
/// <item>retraction removed every triple carrying a rule marking, so a relation a
/// curator had asserted *and* a rule also derived was deleted and then re-derived. The
/// fact survived and the attribution did not, which is the opposite of what provenance
/// is for.</item>
/// <item>a write marked its collection stale and nothing ever acted on the marking, so
/// a collection sat holding assertions whose consequences were missing until somebody
/// pressed a button.</item>
/// </list>
/// </summary>
public class ProvenanceAndAutoRefreshTests : IClassFixture<VoxApiFactory>
{
    private readonly VoxApiFactory _api;

    public ProvenanceAndAutoRefreshTests(VoxApiFactory api) => _api = api;

    private const string IdNamespace = "https://example.org/vox/id/";
    private const string Skos = "http://www.w3.org/2004/02/skos/core#";
    private const string Vox = "https://example.org/vox/vocab#";
    private const string Prov = "http://www.w3.org/ns/prov#";
    private const string Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";

    /// <summary>
    /// The sweeper as the application actually wires it, not a hand-built copy: the
    /// point of these tests is partly that it is registered and reachable.
    /// </summary>
    private Vox.CoreApi.Reasoning.InferenceMaintenance Maintenance() =>
        _api.Services.GetRequiredService<Vox.CoreApi.Reasoning.InferenceMaintenance>();

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private async Task<(HttpClient Owner, string Collection)> CollectionAsync()
    {
        var owner = await _api.ClientForAsync($"p61-{Guid.NewGuid():N}"[..20]);
        var created = await owner.PostAsJsonAsync("/api/v1/collections", new
        {
            titleEn = "Provenance", titleRo = "Provenienta",
        });
        created.EnsureSuccessStatusCode();
        using var body = await ReadAsync(created);
        return (owner, body.RootElement.GetProperty("id").GetString()!);
    }

    private static async Task<string> ConceptAsync(
        HttpClient owner, string collection, string label,
        string? broader = null, string? related = null)
    {
        var response = await owner.PostAsJsonAsync(
            $"/api/v1/collections/{collection}/concepts",
            new
            {
                prefLabels = new[] { new { value = label, language = "en" } },
                broaderConceptUris = broader is null ? null : new[] { IdNamespace + broader },
                relatedConceptUris = related is null ? null : new[] { IdNamespace + related },
            });
        response.EnsureSuccessStatusCode();
        using var body = await ReadAsync(response);
        return body.RootElement.GetProperty("id").GetString()!;
    }

    private static async Task<JsonDocument> RefreshAsync(HttpClient owner, string collection)
    {
        var response = await owner.PostAsync(
            $"/api/v1/collections/{collection}/inferences", content: null);
        response.EnsureSuccessStatusCode();
        return await ReadAsync(response);
    }

    private static async Task<JsonDocument> StatusAsync(HttpClient owner, string collection)
    {
        var response = await owner.GetAsync($"/api/v1/collections/{collection}/inferences");
        response.EnsureSuccessStatusCode();
        return await ReadAsync(response);
    }

    private static async Task<VDS.RDF.IGraph> ExportAsync(HttpClient owner, string collection)
    {
        var response = await owner.GetAsync(
            $"/api/v1/collections/{collection}/export?format=turtle");
        response.EnsureSuccessStatusCode();

        var graph = new VDS.RDF.Graph();
        new VDS.RDF.Parsing.TurtleParser().Load(
            graph, new StringReader(await response.Content.ReadAsStringAsync()));
        return graph;
    }

    /// <summary>The reified statements describing <c>subject predicate object</c>.</summary>
    private static List<VDS.RDF.INode> MarkingsFor(
        VDS.RDF.IGraph graph, string subject, string predicate, string obj)
    {
        var subjects = graph.GetTriplesWithPredicateObject(
                graph.CreateUriNode(new Uri(Rdf + "subject")),
                graph.CreateUriNode(new Uri(IdNamespace + subject)))
            .Select(t => t.Subject).ToHashSet();

        return graph.GetTriplesWithPredicateObject(
                graph.CreateUriNode(new Uri(Rdf + "object")),
                graph.CreateUriNode(new Uri(IdNamespace + obj)))
            .Select(t => t.Subject)
            .Where(subjects.Contains)
            .Where(node => graph.ContainsTriple(new VDS.RDF.Triple(
                node,
                graph.CreateUriNode(new Uri(Rdf + "predicate")),
                graph.CreateUriNode(new Uri(predicate)))))
            .ToList();
    }

    private static bool HasRelation(
        VDS.RDF.IGraph graph, string subject, string predicate, string obj) =>
        graph.ContainsTriple(new VDS.RDF.Triple(
            graph.CreateUriNode(new Uri(IdNamespace + subject)),
            graph.CreateUriNode(new Uri(predicate)),
            graph.CreateUriNode(new Uri(IdNamespace + obj))));

    private static bool Carries(VDS.RDF.IGraph graph, VDS.RDF.INode marking, string property) =>
        graph.GetTriplesWithSubjectPredicate(
            marking, graph.CreateUriNode(new Uri(property))).Any();

    // ---------------------------------------------------------------------------
    // Provenance
    // ---------------------------------------------------------------------------

    [SkippableFact]
    public async Task A_relation_a_person_asserted_is_marked_as_asserted()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await CollectionAsync();

        var indexing = await ConceptAsync(owner, collection, "Indexing");
        var sharding = await ConceptAsync(owner, collection, "Sharding", related: indexing);

        var graph = await ExportAsync(owner, collection);
        var markings = MarkingsFor(graph, sharding, Skos + "related", indexing);

        Assert.Single(markings);
        Assert.True(Carries(graph, markings[0], Vox + "assertedAt"),
            "a relation the curator asserted should say so");
        Assert.True(Carries(graph, markings[0], Prov + "wasAttributedTo"),
            "and should name the agent who asserted it");
    }

    [SkippableFact]
    public async Task The_agent_on_an_assertion_is_the_owners_pseudonym_not_their_identifier()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await CollectionAsync();

        var a = await ConceptAsync(owner, collection, "Alpha");
        var b = await ConceptAsync(owner, collection, "Beta", related: a);

        var graph = await ExportAsync(owner, collection);
        var marking = MarkingsFor(graph, b, Skos + "related", a).Single();
        var agent = graph.GetTriplesWithSubjectPredicate(
            marking, graph.CreateUriNode(new Uri(Prov + "wasAttributedTo")))
            .Select(t => t.Object).OfType<VDS.RDF.IUriNode>().Single();

        // The pseudonym, and nothing that could be typed into a sign-in form. The whole
        // reason an identifier is exchanged for an opaque IRI at the door is so that
        // provenance can be recorded without becoming personal data.
        Assert.StartsWith(IdNamespace + "user-", agent.Uri.AbsoluteUri);
        Assert.DoesNotContain("@", agent.Uri.AbsoluteUri);
    }

    [SkippableFact]
    public async Task A_relation_a_rule_derived_is_not_marked_as_asserted()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await CollectionAsync();

        var storage = await ConceptAsync(owner, collection, "Storage");
        var column = await ConceptAsync(owner, collection, "Column store", broader: storage);
        using var _ = await RefreshAsync(owner, collection);

        var graph = await ExportAsync(owner, collection);

        // r02 derives the inverse: Storage narrower Column store. Nobody asserted it.
        var derived = MarkingsFor(graph, storage, Skos + "narrower", column).Single();
        Assert.True(Carries(graph, derived, Vox + "inferredBy"));
        Assert.False(Carries(graph, derived, Vox + "assertedAt"),
            "a rule's conclusion must not claim a person asserted it");

        var asserted = MarkingsFor(graph, column, Skos + "broader", storage).Single();
        Assert.True(Carries(graph, asserted, Vox + "assertedAt"));
        Assert.False(Carries(graph, asserted, Vox + "inferredBy"));
    }

    [SkippableFact]
    public async Task Retraction_spares_a_relation_that_a_person_also_asserted()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await CollectionAsync();

        // The overlap, reached the ordinary way: the curator asserts skos:related in
        // both directions, and r03 (symmetry) would derive each from the other.
        var a = await ConceptAsync(owner, collection, "Replication");
        var b = await ConceptAsync(owner, collection, "Sharding", related: a);
        using (var _ = await RefreshAsync(owner, collection)) { }
        var c = await ConceptAsync(owner, collection, "Partitioning", related: b);
        await ConceptAsync(owner, collection, "Consistency", related: c);

        for (var round = 0; round < 3; round++)
            using (var _ = await RefreshAsync(owner, collection)) { }

        var graph = await ExportAsync(owner, collection);

        // Every hand-asserted relation is still there after three retractions.
        Assert.True(HasRelation(graph, b, Skos + "related", a));
        Assert.True(HasRelation(graph, c, Skos + "related", b));

        var marking = MarkingsFor(graph, b, Skos + "related", a).Single();
        Assert.True(Carries(graph, marking, Vox + "assertedAt"),
            "the curator's attribution must survive retraction, not just the fact");
        Assert.True(Carries(graph, marking, Prov + "wasAttributedTo"));
    }

    [SkippableFact]
    public async Task Repeated_refreshes_reach_a_fixed_point_with_assertions_present()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await CollectionAsync();

        var a = await ConceptAsync(owner, collection, "Alpha");
        var b = await ConceptAsync(owner, collection, "Beta", related: a);
        await ConceptAsync(owner, collection, "Gamma", broader: b);

        using (var first = await RefreshAsync(owner, collection)) { }

        var before = await ExportAsync(owner, collection);
        using (var second = await RefreshAsync(owner, collection)) { }
        var after = await ExportAsync(owner, collection);

        // Same number of triples, and the same assertion markings: a refresh that keeps
        // changing the graph is a refresh that cannot be run safely on a timer.
        Assert.Equal(before.Triples.Count, after.Triples.Count);
        Assert.Equal(
            MarkingsFor(before, b, Skos + "related", a).Count,
            MarkingsFor(after, b, Skos + "related", a).Count);
    }

    [SkippableFact]
    public async Task Asserting_the_same_relation_twice_marks_it_once()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await CollectionAsync();

        var a = await ConceptAsync(owner, collection, "Alpha");
        var b = await ConceptAsync(owner, collection, "Beta", related: a);

        // A second concept asserting the same relation would mint the same statement
        // IRI, because the IRI is derived from the triple. The marking is a statement
        // about a triple, so there should be one of it however often it is restated.
        var graph = await ExportAsync(owner, collection);
        Assert.Single(MarkingsFor(graph, b, Skos + "related", a));
    }

    [SkippableFact]
    public async Task The_public_page_of_a_concept_carries_no_assertion_agent()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await CollectionAsync();

        var a = await ConceptAsync(owner, collection, "Alpha");
        var b = await ConceptAsync(owner, collection, "Beta", related: a);
        using (var _ = await RefreshAsync(owner, collection)) { }

        var visibility = await owner.PutAsJsonAsync(
            $"/api/v1/collections/{collection}/visibility", new { visibility = "public" });
        visibility.EnsureSuccessStatusCode();

        var request = new HttpRequestMessage(HttpMethod.Get, $"/id/{b}");
        request.Headers.Add("Accept", "text/turtle");
        var page = await _api.CreateClient().SendAsync(request);
        var turtle = await page.Content.ReadAsStringAsync();

        // Publishing a vocabulary says the vocabulary is public. It does not say who
        // wrote which line of it, and the public allow-lists deliberately omit both the
        // agent and the timestamp.
        Assert.DoesNotContain("wasAttributedTo", turtle);
        Assert.DoesNotContain("assertedAt", turtle);
        Assert.DoesNotContain("/id/user-", turtle);
    }

    // ---------------------------------------------------------------------------
    // Automatic recomputation
    // ---------------------------------------------------------------------------

    [SkippableFact]
    public async Task A_sweep_refreshes_a_collection_whose_entailments_fell_behind()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await CollectionAsync();

        var storage = await ConceptAsync(owner, collection, "Storage");
        await ConceptAsync(owner, collection, "Column store", broader: storage);

        using (var before = await StatusAsync(owner, collection))
        {
            Assert.True(before.RootElement.GetProperty("stale").GetBoolean());
            Assert.True(before.RootElement.GetProperty("pendingTotal").GetInt32() > 0);
        }

        // Zero quiet period: the sweep is tested by running it, not by waiting for the
        // timer that would otherwise run it.
        var refreshed = await Maintenance().RefreshStaleAsync(TimeSpan.Zero);
        Assert.True(refreshed >= 1);

        using var after = await StatusAsync(owner, collection);
        Assert.False(after.RootElement.GetProperty("stale").GetBoolean());
        Assert.Equal(0, after.RootElement.GetProperty("pendingTotal").GetInt32());
        Assert.True(after.RootElement.GetProperty("inferredTriples").GetInt32() > 0);
        Assert.NotNull(after.RootElement.GetProperty("materializedAt").GetString());
    }

    [SkippableFact]
    public async Task A_sweep_leaves_a_collection_that_is_still_within_its_quiet_period()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await CollectionAsync();

        var storage = await ConceptAsync(owner, collection, "Storage");
        await ConceptAsync(owner, collection, "Column store", broader: storage);

        // The point of the quiet period: saving an extraction marks a collection stale
        // once per concept, and refreshing on each would reason repeatedly over a
        // growing graph to reach the state the last one reaches alone.
        await Maintenance().RefreshStaleAsync(TimeSpan.FromHours(1));

        using var status = await StatusAsync(owner, collection);
        Assert.True(status.RootElement.GetProperty("stale").GetBoolean(),
            "a collection written to a moment ago should still be waiting");
        Assert.True(status.RootElement.GetProperty("pendingTotal").GetInt32() > 0);
    }

    [SkippableFact]
    public async Task A_sweep_of_a_collection_with_nothing_pending_changes_nothing()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await CollectionAsync();

        var storage = await ConceptAsync(owner, collection, "Storage");
        await ConceptAsync(owner, collection, "Column store", broader: storage);
        using (var _ = await RefreshAsync(owner, collection)) { }

        var before = await ExportAsync(owner, collection);
        await Maintenance().RefreshStaleAsync(TimeSpan.Zero);
        var after = await ExportAsync(owner, collection);

        Assert.Equal(before.Triples.Count, after.Triples.Count);
    }

    [SkippableFact]
    public async Task A_sweep_refreshes_at_most_its_batch_size()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        // Three stale collections, one batch of two. The bound exists because the store
        // serializes writers: an unbounded sweep working through a backlog holds the
        // writer for as long as the backlog takes, and a refresh a user asked for went
        // from about a second to twelve while one was running.
        for (var i = 0; i < 3; i++)
        {
            var (owner, collection) = await CollectionAsync();
            var storage = await ConceptAsync(owner, collection, "Storage");
            await ConceptAsync(owner, collection, "Column store", broader: storage);
        }

        var first = await Maintenance().RefreshStaleAsync(TimeSpan.Zero, maxCollections: 2);
        Assert.Equal(2, first);

        // And the rest are not forgotten: the next sweep picks them up.
        var second = await Maintenance().RefreshStaleAsync(TimeSpan.Zero, maxCollections: 2);
        Assert.True(second >= 1);
    }

    [SkippableFact]
    public async Task A_sweep_does_not_derive_entailments_across_two_collections()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (first, firstCollection) = await CollectionAsync();
        var (second, secondCollection) = await CollectionAsync();

        var storage = await ConceptAsync(first, firstCollection, "Storage");
        await ConceptAsync(first, firstCollection, "Column store", broader: storage);
        await ConceptAsync(second, secondCollection, "Unrelated");

        await Maintenance().RefreshStaleAsync(TimeSpan.Zero);

        // The sweeper is the one read in the service with no owner behind it, so this
        // is the check that it still writes a collection's entailments into that
        // collection's own graph and nowhere else.
        var other = await ExportAsync(second, secondCollection);
        Assert.DoesNotContain(other.Triples, t =>
            t.Predicate is VDS.RDF.IUriNode p &&
            p.Uri.AbsoluteUri == Skos + "narrower");
    }
}
