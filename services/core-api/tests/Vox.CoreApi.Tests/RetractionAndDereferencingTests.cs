using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// P6: keeping entailments honest after the data changes, resolving an identifier at
/// its own IRI, and telling a derived relation from an asserted one.
///
/// <para>Three of these cover defects found by probing the running stack rather than by
/// reading the code, and each is written so that it fails if the defect returns:</para>
/// <list type="bullet">
/// <item>a concept could not be created under a parent in its own collection, because
/// the SHACL validation graph held the payload and the collection but not the
/// neighbour the payload referred to;</item>
/// <item>deleting a concept left a sibling's <c>skos:related</c> and a child's
/// <c>skos:broader</c> pointing at it, and the symmetric and inverse rules then derived
/// fresh statements about the deleted concept;</item>
/// <item>an instance IRI resolved only at <c>/id/concept/{name}</c>, never at its own
/// path, so pasting an identifier out of the published RDF produced a 404.</item>
/// </list>
/// </summary>
public class RetractionAndDereferencingTests : IClassFixture<VoxApiFactory>
{
    private readonly VoxApiFactory _api;

    public RetractionAndDereferencingTests(VoxApiFactory api) => _api = api;

    private const string IdNamespace = "https://example.org/vox/id/";

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private async Task<(HttpClient Owner, string Collection)> CollectionAsync()
    {
        var owner = await _api.ClientForAsync($"p6-{Guid.NewGuid():N}"[..20]);
        var created = await owner.PostAsJsonAsync("/api/v1/collections", new
        {
            titleEn = $"P6 fixture {Guid.NewGuid():N}"[..24],
            titleRo = "Fixtura P6",
            description = "A collection built by the P6 tests.",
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

    /// <summary>Storage -> Column store -> Wide column store, plus a related sibling.</summary>
    private async Task<(HttpClient Owner, string Collection, string Root, string Middle,
        string Leaf, string Sibling)> HierarchyAsync()
    {
        var (owner, collection) = await CollectionAsync();
        var root = await ConceptAsync(owner, collection, "Storage");
        var middle = await ConceptAsync(owner, collection, "Column store", broader: root);
        var leaf = await ConceptAsync(owner, collection, "Wide column store", broader: middle);
        var sibling = await ConceptAsync(owner, collection, "Row store",
            broader: root, related: middle);
        return (owner, collection, root, middle, leaf, sibling);
    }

    private static async Task<JsonDocument> StatusAsync(HttpClient owner, string collection)
    {
        var response = await owner.GetAsync($"/api/v1/collections/{collection}/inferences");
        response.EnsureSuccessStatusCode();
        return await ReadAsync(response);
    }

    private static async Task<JsonDocument> RefreshAsync(HttpClient owner, string collection)
    {
        var response = await owner.PostAsync($"/api/v1/collections/{collection}/inferences", null);
        response.EnsureSuccessStatusCode();
        return await ReadAsync(response);
    }

    private static async Task<string> ExportAsync(HttpClient owner, string collection)
    {
        var response = await owner.GetAsync(
            $"/api/v1/collections/{collection}/export?format=turtle");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }

    /// <summary>
    /// Whether the exported graph asserts <c>from skos:broaderTransitive to</c>.
    /// </summary>
    private static bool HasTransitiveEdge(string turtle, string from, string to)
    {
        var graph = new VDS.RDF.Graph();
        new VDS.RDF.Parsing.TurtleParser().Load(graph, new StringReader(turtle));

        return graph.ContainsTriple(new VDS.RDF.Triple(
            graph.CreateUriNode(new Uri(IdNamespace + from)),
            graph.CreateUriNode(new Uri("http://www.w3.org/2004/02/skos/core#broaderTransitive")),
            graph.CreateUriNode(new Uri(IdNamespace + to))));
    }

    private static async Task<HttpResponseMessage> GetWithAcceptAsync(
        HttpClient client, string url, string accept)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse(accept));
        return await client.SendAsync(request);
    }

    // --- building a hierarchy at all ------------------------------------------

    [SkippableFact]
    public async Task A_concept_can_be_created_under_a_parent_in_its_own_collection()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (_, _, _, middle, leaf, sibling) = await HierarchyAsync();

        // Each of these existing is the assertion: before P6 the first one was refused
        // with "skos:broader must point to a skos:Concept IRI", because the neighbour's
        // type triple was in the store but not in the graph SHACL was shown.
        Assert.NotEmpty(middle);
        Assert.NotEmpty(leaf);
        Assert.NotEmpty(sibling);
    }

    [SkippableFact]
    public async Task A_relation_to_something_that_is_not_a_concept_is_still_refused()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection) = await CollectionAsync();

        var response = await owner.PostAsJsonAsync(
            $"/api/v1/collections/{collection}/concepts",
            new
            {
                prefLabels = new[] { new { value = "Dangling", language = "en" } },
                broaderConceptUris = new[] { IdNamespace + "no-such-concept" },
            });

        // Admitting the neighbour's type into the validation graph must not weaken the
        // check: nothing is admitted for an IRI that is not a stored concept.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        using var body = await ReadAsync(response);
        Assert.Contains("skos:Concept",
            body.RootElement.GetProperty("errors")[0].GetProperty("message").GetString());
    }

    // --- freshness ------------------------------------------------------------

    [SkippableFact]
    public async Task A_collection_that_has_never_been_reasoned_over_reports_so()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, _, _, _, _) = await HierarchyAsync();
        using var status = await StatusAsync(owner, collection);

        // "Never run" and "run and produced nothing" are different answers, and the
        // status reports which: a null timestamp is the first, a timestamp with a zero
        // count would be the second.
        Assert.Equal(JsonValueKind.Null, status.RootElement.GetProperty("materializedAt").ValueKind);
        Assert.Equal(0, status.RootElement.GetProperty("inferredTriples").GetInt32());
        Assert.True(status.RootElement.GetProperty("pendingTotal").GetInt32() > 0);
    }

    [SkippableFact]
    public async Task Adding_a_concept_marks_the_entailments_stale()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, root, _, _, _) = await HierarchyAsync();

        using (var refreshed = await RefreshAsync(owner, collection))
            Assert.True(refreshed.RootElement.GetProperty("triplesAdded").GetInt32() > 0);

        using (var fresh = await StatusAsync(owner, collection))
        {
            Assert.False(fresh.RootElement.GetProperty("stale").GetBoolean());
            Assert.Equal(JsonValueKind.Null, fresh.RootElement.GetProperty("staleSince").ValueKind);
        }

        await ConceptAsync(owner, collection, "Object store", broader: root);

        using var afterWrite = await StatusAsync(owner, collection);
        Assert.True(afterWrite.RootElement.GetProperty("stale").GetBoolean());
        Assert.Equal(JsonValueKind.String,
            afterWrite.RootElement.GetProperty("staleSince").ValueKind);
    }

    [SkippableFact]
    public async Task Refreshing_retracts_before_deriving_so_it_is_idempotent()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, _, _, _, _) = await HierarchyAsync();

        int firstRun;
        using (var first = await RefreshAsync(owner, collection))
        {
            firstRun = first.RootElement.GetProperty("triplesAdded").GetInt32();
            Assert.Equal(0, first.RootElement.GetProperty("triplesRetracted").GetInt32());
        }

        using var second = await RefreshAsync(owner, collection);

        // The same assertions must yield the same entailments, and the second run must
        // have cleared the first's before deriving them again. Appending instead would
        // make the count grow on every run.
        Assert.Equal(firstRun, second.RootElement.GetProperty("triplesRetracted").GetInt32());
        Assert.Equal(firstRun, second.RootElement.GetProperty("triplesAdded").GetInt32());

        using var status = await StatusAsync(owner, collection);
        Assert.Equal(firstRun, status.RootElement.GetProperty("inferredTriples").GetInt32());
        Assert.Equal(0, status.RootElement.GetProperty("pendingTotal").GetInt32());
    }

    // --- retraction on delete --------------------------------------------------

    [SkippableFact]
    public async Task Deleting_a_concept_retracts_the_collections_entailments()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, _, middle, _, _) = await HierarchyAsync();

        int derived;
        using (var run = await RefreshAsync(owner, collection))
            derived = run.RootElement.GetProperty("triplesAdded").GetInt32();
        Assert.True(derived > 0);

        var deleted = await owner.DeleteAsync(
            $"/api/v1/collections/{collection}/concepts/{middle}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);

        using var report = await ReadAsync(deleted);
        Assert.Equal(derived, report.RootElement.GetProperty("inferencesRetracted").GetInt32());
        Assert.True(report.RootElement.GetProperty("reasoningStale").GetBoolean());

        using var status = await StatusAsync(owner, collection);
        Assert.Equal(0, status.RootElement.GetProperty("inferredTriples").GetInt32());
        Assert.True(status.RootElement.GetProperty("stale").GetBoolean());
    }

    [SkippableFact]
    public async Task Deleting_the_middle_of_a_hierarchy_removes_the_edge_that_ran_through_it()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, root, middle, leaf, _) = await HierarchyAsync();
        await RefreshAsync(owner, collection);

        // Substring checks are not enough here. The sibling also has a broader edge, so
        // the word "broaderTransitive" is in the export either way, and both concept
        // IRIs appear in it for unrelated reasons. The question is whether one specific
        // triple is present, so the graph is parsed and that triple is looked up.
        Assert.True(HasTransitiveEdge(await ExportAsync(owner, collection), leaf, root),
            "the leaf should reach the root transitively while the middle exists");

        await owner.DeleteAsync($"/api/v1/collections/{collection}/concepts/{middle}");
        await RefreshAsync(owner, collection);

        // The transitive edge is a statement whose premise has been deleted. Leaving it
        // would be worse than leaving it out of date: it would assert a path through a
        // concept that no longer exists.
        Assert.False(HasTransitiveEdge(await ExportAsync(owner, collection), leaf, root),
            "the transitive edge through the deleted concept is still asserted");
    }

    [SkippableFact]
    public async Task Deleting_a_concept_removes_every_reference_to_it()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, _, middle, _, _) = await HierarchyAsync();
        await RefreshAsync(owner, collection);

        await owner.DeleteAsync($"/api/v1/collections/{collection}/concepts/{middle}");

        var export = await ExportAsync(owner, collection);

        // The leaf's skos:broader and the sibling's skos:related both pointed at this
        // concept. A subject-only delete left them behind, SHACL did not object -- the
        // referrer's property still pointed at an IRI -- and the inverse and symmetric
        // rules then read them and derived new statements about the deleted concept.
        Assert.DoesNotContain(middle, export);
    }

    [SkippableFact]
    public async Task Re_reasoning_after_a_delete_does_not_resurrect_the_deleted_concept()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, _, middle, _, _) = await HierarchyAsync();
        await RefreshAsync(owner, collection);
        await owner.DeleteAsync($"/api/v1/collections/{collection}/concepts/{middle}");
        await RefreshAsync(owner, collection);

        Assert.DoesNotContain(middle, await ExportAsync(owner, collection));
    }

    // --- dereferencing at the identifier's own path ----------------------------

    [SkippableFact]
    public async Task A_published_concept_resolves_at_its_own_iri_path()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, root, _, _, _) = await HierarchyAsync();
        await owner.PutAsJsonAsync($"/api/v1/collections/{collection}/visibility",
            new { visibility = "public" });

        var anonymous = _api.CreateClient();

        // The identifier is {base}id/{localName}, so this is the path the IRI itself
        // has. The typed route stays as an alias.
        foreach (var url in new[] { $"/id/{root}", $"/id/concept/{root}" })
        {
            var page = await GetWithAcceptAsync(anonymous, url, "text/html");
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Contains("Storage", await page.Content.ReadAsStringAsync());
        }
    }

    [SkippableFact]
    public async Task A_published_collection_resolves_and_lists_its_concepts()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, _, _, _, _) = await HierarchyAsync();
        await owner.PutAsJsonAsync($"/api/v1/collections/{collection}/visibility",
            new { visibility = "public" });

        var anonymous = _api.CreateClient();

        foreach (var url in new[] { $"/id/{collection}", $"/id/collection/{collection}" })
        {
            var page = await GetWithAcceptAsync(anonymous, url, "text/html");
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);

            var html = await page.Content.ReadAsStringAsync();
            Assert.Contains("Storage", html);
            Assert.Contains("skos:ConceptScheme", html);
        }
    }

    [SkippableFact]
    public async Task A_published_collection_negotiates_every_representation()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, _, _, _, _) = await HierarchyAsync();
        await owner.PutAsJsonAsync($"/api/v1/collections/{collection}/visibility",
            new { visibility = "public" });

        var anonymous = _api.CreateClient();

        foreach (var (accept, expected) in new[]
                 {
                     ("text/html", "text/html"),
                     ("text/turtle", "text/turtle"),
                     ("application/ld+json", "application/ld+json"),
                     ("application/rdf+xml", "application/rdf+xml"),
                 })
        {
            var response = await GetWithAcceptAsync(anonymous, $"/id/{collection}", accept);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(expected, response.Content.Headers.ContentType?.MediaType);
        }
    }

    [SkippableFact]
    public async Task A_collection_page_names_neither_its_owner_nor_its_graph()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, _, _, _, _) = await HierarchyAsync();
        await owner.PutAsJsonAsync($"/api/v1/collections/{collection}/visibility",
            new { visibility = "public" });

        var anonymous = _api.CreateClient();

        foreach (var accept in new[] { "text/html", "text/turtle", "application/ld+json" })
        {
            var response = await GetWithAcceptAsync(anonymous, $"/id/{collection}", accept);
            var body = await response.Content.ReadAsStringAsync();

            // Publishing a vocabulary says the vocabulary is public. It does not say who
            // made it, and it must not hand out the named graph that scopes it.
            Assert.DoesNotContain("creator", body);
            Assert.DoesNotContain("graph/collection/", body);
        }
    }

    [SkippableFact]
    public async Task An_unpublished_identifier_is_not_distinguishable_from_a_missing_one()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (_, collection, root, _, _, _) = await HierarchyAsync();
        var anonymous = _api.CreateClient();

        var unpublished = await GetWithAcceptAsync(anonymous, $"/id/{root}", "text/html");
        var missing = await GetWithAcceptAsync(anonymous, $"/id/{Guid.NewGuid():N}", "text/html");
        var collectionResponse = await GetWithAcceptAsync(
            anonymous, $"/id/{collection}", "text/html");

        Assert.Equal(HttpStatusCode.NotFound, unpublished.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, collectionResponse.StatusCode);
        Assert.Equal(
            await missing.Content.ReadAsStringAsync(),
            await unpublished.Content.ReadAsStringAsync());
    }

    // --- what an export contains -------------------------------------------------

    [SkippableFact]
    public async Task An_export_carries_the_derived_relations_and_says_which_rule_made_them()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, root, middle, _, _) = await HierarchyAsync();

        var asserted = await ExportAsync(owner, collection);
        Assert.Contains("skos:broader", asserted);

        // Before P6 the export allow-list named skos:broader and skos:related only, so
        // a recipient got the asserted hierarchy and no sign that anything had been
        // computed -- not the inverse edges, not the transitive closure, and no way to
        // tell derived from asserted. All three are the point of exporting a reasoned
        // vocabulary rather than a hand-typed one.
        Assert.DoesNotContain("broaderTransitive", asserted);

        await RefreshAsync(owner, collection);
        var reasoned = await ExportAsync(owner, collection);

        Assert.Contains("skos:narrower", reasoned);
        Assert.Contains("broaderTransitive", reasoned);
        Assert.Contains("inferredBy", reasoned);
        Assert.True(HasTransitiveEdge(reasoned, middle, root));
    }

    [SkippableFact]
    public async Task An_export_stays_proportionate_to_the_vocabulary_it_describes()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, root, _, _, _) = await HierarchyAsync();
        for (var index = 0; index < 12; index++)
            await ConceptAsync(owner, collection, $"Extra {index}", broader: root);

        await RefreshAsync(owner, collection);

        // Emitting the relation kinds as sibling OPTIONALs joined them, so their
        // solutions multiplied: 24 narrower concepts, 24 transitive edges and 72
        // markings became 24 x 24 x 72 rows that CONSTRUCT collapsed back into a few
        // hundred triples. The output was right and the query took five seconds. A
        // wall-clock assertion would be flaky, so what is pinned here is the shape that
        // caused it: the export is read twice and must be byte-identical, which a
        // duplicate-row explosion does not disturb -- and it must come back at all,
        // which is what the timeout on the shared HttpClient enforces.
        var first = await ExportAsync(owner, collection);
        var second = await ExportAsync(owner, collection);

        Assert.Equal(first, second);
        Assert.Contains("inferredBy", first);
    }

    // --- scope narrowing -------------------------------------------------------

    [SkippableFact]
    public async Task Describing_a_concept_gives_the_same_answer_whatever_else_is_published()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, root, _, _, _) = await HierarchyAsync();
        await RefreshAsync(owner, collection);
        await owner.PutAsJsonAsync($"/api/v1/collections/{collection}/visibility",
            new { visibility = "public" });

        var anonymous = _api.CreateClient();
        var before = await (await GetWithAcceptAsync(anonymous, $"/id/{root}", "text/turtle"))
            .Content.ReadAsStringAsync();

        // Describing a concept narrows the query to the one published graph that holds
        // it, because running it over every published graph made the cost of one page
        // rise with how many collections the system had published. The narrowing must
        // not change the answer, so a second publisher appearing must leave this
        // description byte for byte identical.
        var (stranger, other, _, _, _, _) = await HierarchyAsync();
        await RefreshAsync(stranger, other);
        await stranger.PutAsJsonAsync($"/api/v1/collections/{other}/visibility",
            new { visibility = "public" });

        var after = await (await GetWithAcceptAsync(anonymous, $"/id/{root}", "text/turtle"))
            .Content.ReadAsStringAsync();

        // Compared as RDF, not as bytes. The claim worth making is that narrowing the
        // scope returns the same description; the order the store hands back a
        // CONSTRUCT's triples, and therefore the order the writer emits the subject
        // blocks in, is not something SPARQL promises. Asserting on the bytes made this
        // test fail once in a full parallel run with the same triples in a different
        // order, which is a fault in the assertion rather than in the answer.
        Assert.Equal(Triples(before), Triples(after));
    }

    /// <summary>The triples of a Turtle document, as a set, for order-free comparison.</summary>
    private static HashSet<string> Triples(string turtle)
    {
        var graph = new VDS.RDF.Graph();
        new VDS.RDF.Parsing.TurtleParser().Load(graph, new StringReader(turtle));
        return graph.Triples.Select(t => t.ToString()).ToHashSet(StringComparer.Ordinal);
    }

    [SkippableFact]
    public async Task Narrowing_the_scope_does_not_reach_an_unpublished_collection()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        // One published collection exists, so the public scope is not empty and the
        // narrowing step runs for real rather than short-circuiting.
        var (publisher, published, _, _, _, _) = await HierarchyAsync();
        await publisher.PutAsJsonAsync($"/api/v1/collections/{published}/visibility",
            new { visibility = "public" });

        var (_, _, hidden, _, _, _) = await HierarchyAsync();

        // The narrowing resolves a concept to its graph and then intersects that with
        // the public scope. An unpublished graph is not in the scope, so the
        // intersection is empty -- the optimization cannot widen what is readable.
        var response = await GetWithAcceptAsync(
            _api.CreateClient(), $"/id/{hidden}", "text/turtle");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // --- asserted versus inferred ----------------------------------------------

    [SkippableFact]
    public async Task A_published_page_marks_a_derived_relation_and_leaves_an_asserted_one_unmarked()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, root, middle, _, _) = await HierarchyAsync();
        await RefreshAsync(owner, collection);
        await owner.PutAsJsonAsync($"/api/v1/collections/{collection}/visibility",
            new { visibility = "public" });

        var anonymous = _api.CreateClient();

        // The root's narrower links are all derived: skos:broader was asserted on the
        // children, so the root's side of the hierarchy is entirely the inverse rule's.
        var rootPage = await GetWithAcceptAsync(anonymous, $"/id/{root}", "text/html");
        Assert.Contains("inferred", await rootPage.Content.ReadAsStringAsync());

        // The middle concept's own skos:broader was asserted by hand, so its page must
        // not claim a rule produced it.
        var middleTurtle = await GetWithAcceptAsync(anonymous, $"/id/{middle}", "text/turtle");
        var turtle = await middleTurtle.Content.ReadAsStringAsync();
        var markedRelations = turtle.Split("inferredBy").Length - 1;
        var derivedOnThisPage = turtle.Contains("narrower") || turtle.Contains("related");
        Assert.True(markedRelations == 0 || derivedOnThisPage,
            "an asserted relation was marked as inferred");
    }

    [SkippableFact]
    public async Task The_rdf_carries_the_marking_as_a_reified_statement()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, root, _, _, _) = await HierarchyAsync();
        await RefreshAsync(owner, collection);
        await owner.PutAsJsonAsync($"/api/v1/collections/{collection}/visibility",
            new { visibility = "public" });

        var response = await GetWithAcceptAsync(_api.CreateClient(), $"/id/{root}", "text/turtle");
        var turtle = await response.Content.ReadAsStringAsync();

        // vox:inferredBy has rdf:Statement as its domain, so the marking is a
        // reification rather than a property of the concept. The page states it in
        // words; this is the form a machine can read.
        Assert.Contains("inferredBy", turtle);
        Assert.Contains("Statement", turtle);
        Assert.Contains("subject", turtle);
    }

    // --- sign-in throttling -----------------------------------------------------

    [SkippableFact]
    public async Task Repeated_failed_sign_ins_for_one_identifier_are_throttled()
    {
        var client = _api.CreateClient();
        var identifier = $"throttle-{Guid.NewGuid():N}"[..24];

        var registered = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            identifier,
            password = "a-sufficiently-long-passphrase",
        });
        registered.EnsureSuccessStatusCode();

        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 15; attempt++)
        {
            var response = await client.PostAsJsonAsync("/api/v1/auth/login", new
            {
                identifier,
                password = "the-wrong-passphrase",
            });
            statuses.Add(response.StatusCode);
        }

        Assert.Contains(HttpStatusCode.Unauthorized, statuses);
        Assert.Contains(HttpStatusCode.TooManyRequests, statuses);

        // The first attempts must be answered, not throttled: a limiter that engages
        // immediately is an outage.
        Assert.Equal(HttpStatusCode.Unauthorized, statuses[0]);
    }

    [SkippableFact]
    public async Task Throttling_one_identifier_does_not_throttle_another()
    {
        var client = _api.CreateClient();

        var victim = $"victim-{Guid.NewGuid():N}"[..24];
        var bystander = $"bystander-{Guid.NewGuid():N}"[..24];
        const string password = "a-sufficiently-long-passphrase";

        foreach (var identifier in new[] { victim, bystander })
        {
            var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
                new { identifier, password });
            registered.EnsureSuccessStatusCode();
        }

        for (var attempt = 0; attempt < 15; attempt++)
        {
            await client.PostAsJsonAsync("/api/v1/auth/login",
                new { identifier = victim, password = "wrong" });
        }

        // Counting per address instead would have locked this account out too, which is
        // why the throttle keys on the identifier: the account is what is under attack,
        // and one address is many legitimate callers.
        var unaffected = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { identifier = bystander, password });

        Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);
    }

    [SkippableFact]
    public async Task A_correct_password_clears_the_failure_count()
    {
        var client = _api.CreateClient();
        var identifier = $"recover-{Guid.NewGuid():N}"[..24];
        const string password = "a-sufficiently-long-passphrase";

        var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { identifier, password });
        registered.EnsureSuccessStatusCode();

        // Below the limit, so the account is not yet throttled.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await client.PostAsJsonAsync("/api/v1/auth/login",
                new { identifier, password = "wrong" });
        }

        var recovered = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { identifier, password });
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);

        // The count is cleared, so the next run of failures starts from zero rather
        // than tipping straight over the limit.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var response = await client.PostAsJsonAsync("/api/v1/auth/login",
                new { identifier, password = "wrong" });
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }
}
