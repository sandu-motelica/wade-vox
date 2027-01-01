using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Relations between the terms of a collection: added by hand, suggested from the public
/// taxonomy, or brought along by a concept copied from it.
///
/// The taxonomy facts used here: RDF is under Semantic Web, and Semantic Web is under
/// World Wide Web.
/// </summary>
[Collection(VoxApiCollection.Name)]
public sealed class RelationTests(VoxApiFactory api)
{
    private const string Id = "https://example.org/vox/id/";
    private const string Topics = "https://cso.kmi.open.ac.uk/topics/";
    private const string Wikidata = "http://www.wikidata.org/entity/";

    private async Task<(HttpClient Client, string Path)> CollectionAsync(string owner = "relations-owner")
    {
        var client = await api.ClientForAsync(owner);
        var created = await client.PostAsJsonAsync("/api/v1/collections",
            new { titleEn = "Relations", titleRo = "Relatii" });
        created.EnsureSuccessStatusCode();
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        return (client, $"/api/v1/collections/{id}");
    }

    private static async Task<string> TermAsync(
        HttpClient client, string path, string label, string? broader = null, string language = "en")
    {
        var response = await client.PostAsJsonAsync($"{path}/concepts", new
        {
            prefLabels = new[] { new { value = label, language } },
            broaderConceptUris = broader is null ? null : new[] { broader },
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("uri").GetString()!;
    }

    private static async Task<string> CopyAsync(HttpClient client, string path, string topic)
    {
        var response = await client.PostAsJsonAsync($"{path}/public-concepts", new { conceptUri = Topics + topic });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("uri").GetString()!;
    }

    private static Task<HttpResponseMessage> LinkAsync(
        HttpClient client, string path, string concept, string entity) =>
        client.PostAsJsonAsync($"{path}/concepts/{concept[Id.Length..]}/mappings",
            new { targetUri = Wikidata + entity, status = "manual", source = "Wikidata" });

    private static Task<HttpResponseMessage> DecideAsync(
        HttpClient client, string path, string status, string subject, string relation, string @object) =>
        client.PostAsJsonAsync($"{path}/relations", new
        {
            status,
            relations = new[] { new { subjectUri = subject, relation, objectUri = @object } },
        });

    /// <summary>The suggestions, as "subject > object" labels.</summary>
    private static async Task<List<string>> SuggestionsAsync(HttpClient client, string path)
    {
        var body = await client.GetFromJsonAsync<JsonElement>($"{path}/relation-suggestions?lang=en");
        return body.GetProperty("suggestions").EnumerateArray()
            .Select(s => $"{s.GetProperty("subjectLabel").GetString()} > {s.GetProperty("objectLabel").GetString()}")
            .Order().ToList();
    }

    /// <summary>The edges of a term's graph, as "relation label kind inferred".</summary>
    private static async Task<List<string>> EdgesAsync(
        HttpClient client, string path, string concept, string language = "en")
    {
        var body = await client.GetFromJsonAsync<JsonElement>(
            $"{path}/graph?concept={Uri.EscapeDataString(concept)}&lang={language}");
        return body.GetProperty("edges").EnumerateArray()
            .Select(e => $"{e.GetProperty("edge").GetString()!.Split('#')[^1]} "
                         + $"{e.GetProperty("targetLabel").GetString()} {e.GetProperty("targetKind").GetString()} "
                         + (e.GetProperty("inferred").GetBoolean() ? "inferred" : "asserted"))
            .Order().ToList();
    }

    [SkippableFact]
    public async Task A_term_with_a_parent_can_still_be_edited_and_linked()
    {
        Skip.IfNot(api.Available, api.SkipReason);
        var (client, path) = await CollectionAsync();
        var child = await TermAsync(client, path, "Column store", await TermAsync(client, path, "Storage"));

        var edited = await client.PatchAsJsonAsync($"{path}/concepts/{child[Id.Length..]}",
            new { prefLabels = new[] { new { value = "Columnar store", language = "en" } } });
        var linked = await LinkAsync(client, path, child, "Q1");

        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        Assert.Equal(HttpStatusCode.OK, linked.StatusCode);
        Assert.Equal(["broader Storage concept asserted"], await EdgesAsync(client, path, child));
    }

    [SkippableFact]
    public async Task The_graph_shows_source_pages_and_neighbours_that_lack_the_language()
    {
        Skip.IfNot(api.Available, api.SkipReason);
        var (client, path) = await CollectionAsync();

        var saved = await client.PostAsJsonAsync($"{path}/terms", new
        {
            url = "https://example.org/articles/graphs", title = "About graphs", language = "en",
            terms = new[]
            {
                new
                {
                    label = "graph", lemma = "graph", normalized = "graph", language = "en", score = 0.8,
                    explanation = "", frequency = 1, wordCount = 1, inTitle = true, inHeading = false,
                    surfaceForms = new[] { "graph" },
                    contexts = new[] { new { surfaceForm = "graph", context = "A graph has nodes.", blockKind = "Paragraph" } },
                },
            },
        });
        Assert.Equal(HttpStatusCode.Created, saved.StatusCode);

        var terms = await client.GetFromJsonAsync<JsonElement>($"{path}/terms?lang=en");
        var graph = terms[0].GetProperty("conceptUri").GetString()!;
        await TermAsync(client, path, "Triple store", graph);
        var child = await TermAsync(client, path, "Graph database", graph);

        Assert.Equal(["occursIn About graphs page asserted"], await EdgesAsync(client, path, graph));
        // No Romanian label exists, so the English one is shown instead of no neighbour.
        Assert.Equal(["broader graph concept asserted"], await EdgesAsync(client, path, child, "ro"));
    }

    [SkippableFact]
    public async Task Taxonomy_relations_between_existing_terms_wait_for_a_decision()
    {
        Skip.IfNot(api.Available, api.SkipReason);
        var (client, path) = await CollectionAsync();
        var rdf = await TermAsync(client, path, "RDF");
        var semanticWeb = await TermAsync(client, path, "Semantic Web");
        var web = await TermAsync(client, path, "the web");
        (await LinkAsync(client, path, web, "Q466")).EnsureSuccessStatusCode();
        // Named like a taxonomy concept, but linked to another entity: the link wins.
        var other = await TermAsync(client, path, "SPARQL");
        (await LinkAsync(client, path, other, "Q1")).EnsureSuccessStatusCode();

        Assert.Equal(["RDF > Semantic Web", "Semantic Web > the web"], await SuggestionsAsync(client, path));
        Assert.Empty(await EdgesAsync(client, path, rdf));

        (await DecideAsync(client, path, "accepted", rdf, "broader", semanticWeb)).EnsureSuccessStatusCode();
        (await DecideAsync(client, path, "rejected", semanticWeb, "broader", web)).EnsureSuccessStatusCode();

        Assert.Empty(await SuggestionsAsync(client, path));
        Assert.Equal(["broader Semantic Web concept asserted"], await EdgesAsync(client, path, rdf));
        // Reasoning has already run, so the parent shows its child.
        Assert.Equal(["narrower RDF concept inferred"], await EdgesAsync(client, path, semanticWeb));

        var turtle = await client.GetStringAsync($"{path}/export?format=turtle");
        Assert.Contains("wasDerivedFrom <https://example.org/vox/graph/public/taxonomy>", turtle);
        Assert.DoesNotContain("rejectedAt", turtle);
    }

    [SkippableFact]
    public async Task A_copied_concept_brings_its_relations_only_to_linked_terms()
    {
        Skip.IfNot(api.Available, api.SkipReason);
        var (client, path) = await CollectionAsync();
        await TermAsync(client, path, "RDF");
        var web = await CopyAsync(client, path, "world_wide_web");

        var semanticWeb = await CopyAsync(client, path, "semantic_web");

        Assert.Equal(["broader World Wide Web concept asserted"], await EdgesAsync(client, path, semanticWeb));
        Assert.Equal(["narrower Semantic Web concept inferred"], await EdgesAsync(client, path, web));
        // RDF matches the taxonomy by name only, so a person decides.
        Assert.Equal(["RDF > Semantic Web"], await SuggestionsAsync(client, path));
    }

    [SkippableFact]
    public async Task A_relation_added_by_hand_can_be_removed_from_either_side()
    {
        Skip.IfNot(api.Available, api.SkipReason);
        var (client, path) = await CollectionAsync();
        var parent = await TermAsync(client, path, "Database");
        var child = await TermAsync(client, path, "Graph database");

        (await DecideAsync(client, path, "accepted", parent, "narrower", child)).EnsureSuccessStatusCode();
        Assert.Equal(["broader Database concept asserted"], await EdgesAsync(client, path, child));

        string Remove(string from, string relation, string to) =>
            $"{path}/relations?subject={Uri.EscapeDataString(from)}&relation={relation}&object={Uri.EscapeDataString(to)}";

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync(Remove(parent, "narrower", child))).StatusCode);
        Assert.Empty(await EdgesAsync(client, path, child));
        Assert.Empty(await EdgesAsync(client, path, parent));
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(Remove(parent, "narrower", child))).StatusCode);

        // Deleting a term leaves nothing behind about its relations.
        (await DecideAsync(client, path, "accepted", parent, "related", child)).EnsureSuccessStatusCode();
        (await client.DeleteAsync($"{path}/concepts/{child[Id.Length..]}")).EnsureSuccessStatusCode();
        Assert.Empty(await EdgesAsync(client, path, parent));
    }

    [SkippableFact]
    public async Task A_relation_that_breaks_the_hierarchy_or_leaves_the_collection_is_refused()
    {
        Skip.IfNot(api.Available, api.SkipReason);
        var (client, path) = await CollectionAsync();
        var top = await TermAsync(client, path, "Science");
        var middle = await TermAsync(client, path, "Computing", top);
        var bottom = await TermAsync(client, path, "Databases", middle);

        async Task<HttpStatusCode> Status(string subject, string relation, string @object) =>
            (await DecideAsync(client, path, "accepted", subject, relation, @object)).StatusCode;

        Assert.Equal(HttpStatusCode.Conflict, await Status(top, "broader", bottom));
        // SKOS does not allow two terms to be both related and hierarchical.
        Assert.Equal(HttpStatusCode.Conflict, await Status(top, "related", bottom));
        Assert.Equal(HttpStatusCode.BadRequest, await Status(top, "broader", top));
        Assert.Equal(HttpStatusCode.BadRequest, await Status(top, "sameAs", bottom));

        var (_, otherPath) = await CollectionAsync();
        var outside = await TermAsync(client, otherPath, "Elsewhere");
        Assert.Equal(HttpStatusCode.NotFound, await Status(top, "broader", outside));

        var stranger = await api.ClientForAsync("relations-stranger");
        Assert.Equal(HttpStatusCode.NotFound,
            (await DecideAsync(stranger, path, "accepted", bottom, "related", top)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await stranger.GetAsync($"{path}/relation-suggestions")).StatusCode);
    }
}
