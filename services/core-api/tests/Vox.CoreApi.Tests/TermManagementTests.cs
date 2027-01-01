using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Vox.CoreApi.External;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Security;
using Vox.CoreApi.Semantic;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Search, filter, edit, delete, and the confirm/reject/correct workflow.
///
/// Two things are checked throughout and are easy to lose: that an edit does not
/// quietly destroy the term's occurrences or its mapping, and that every one of these
/// new endpoints is as closed to another user as the others are. A new endpoint is
/// a new way to leak, and inheriting the isolation is not automatic -- each one
/// resolves the collection itself.
/// </summary>
[Collection(VoxApiCollection.Name)]
public sealed class TermManagementTests
{
    private readonly VoxApiFactory _api;

    public TermManagementTests(VoxApiFactory api) => _api = api;

    private const string Owner = "terms-owner";
    private const string Stranger = "terms-stranger";
    private const string Wikidata = "http://www.wikidata.org/entity/";
    private const string DBpedia = "http://dbpedia.org/resource/";

    /// <summary>A collection holding two concepts, created through the API.</summary>
    private async Task<(HttpClient Client, string CollectionId, string FirstConcept, string SecondConcept)>
        SeedAsync()
    {
        var client = await _api.ClientForAsync(Owner);

        var created = await client.PostAsJsonAsync("/api/v1/collections", new
        {
            titleEn = "Term management fixture",
            titleRo = "Fixtura pentru gestionarea termenilor",
            description = "Created by the term-management tests.",
        });
        created.EnsureSuccessStatusCode();
        var collectionId = (await created.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetString()!;

        var first = await CreateConceptAsync(client, collectionId, "Knowledge graph", "Graf de cunostinte");
        var second = await CreateConceptAsync(client, collectionId, "Query language", "Limbaj de interogare");

        return (client, collectionId, first, second);
    }

    private static async Task<string> CreateConceptAsync(
        HttpClient client, string collectionId, string english, string romanian)
    {
        var response = await client.PostAsJsonAsync($"/api/v1/collections/{collectionId}/concepts", new
        {
            prefLabels = new[]
            {
                new { value = english, language = "en" },
                new { value = romanian, language = "ro" },
            },
        });
        response.EnsureSuccessStatusCode();

        var uri = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("uri").GetString()!;
        return uri[(uri.LastIndexOf('/') + 1)..];
    }

    // -- adding a recommended concept ----------------------------------------

    [SkippableFact]
    public async Task A_public_concept_is_copied_with_both_languages_and_its_link()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, _, _) = await SeedAsync();
        var path = $"/api/v1/collections/{collection}/public-concepts";

        var added = await client.PostAsJsonAsync(path,
            new { conceptUri = "https://cso.kmi.open.ac.uk/topics/semantic_web" });
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);

        var turtle = await client.GetStringAsync($"/api/v1/collections/{collection}/export?format=turtle");
        Assert.Contains("\"Semantic Web\"@en", turtle);
        Assert.Contains("\"web semantic\"@ro", turtle, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Q54837", turtle);

        // Only the taxonomy can be copied from, and only into the caller's own collection.
        var unknown = await client.PostAsJsonAsync(path, new { conceptUri = "https://example.org/vox/id/semantic-web" });
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        var stranger = await _api.ClientForAsync(Stranger);
        var refused = await stranger.PostAsJsonAsync(path,
            new { conceptUri = "https://cso.kmi.open.ac.uk/topics/semantic_web" });
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
    }

    // -- search and filter ---------------------------------------------------

    [SkippableFact]
    public async Task Search_matches_a_label_in_either_language()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, _, _) = await SeedAsync();

        var english = await Search(client, collection, q: "knowledge");
        var romanian = await Search(client, collection, q: "interogare");

        // Searching in Romanian finds a concept whose displayed label is English,
        // because the filter looks at every label the concept carries.
        Assert.Equal(1, english.GetProperty("total").GetInt32());
        Assert.Equal(1, romanian.GetProperty("total").GetInt32());
    }

    [SkippableFact]
    public async Task Search_without_a_query_returns_everything()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, _, _) = await SeedAsync();

        var all = await Search(client, collection);

        Assert.Equal(2, all.GetProperty("total").GetInt32());
    }

    [SkippableFact]
    public async Task An_unknown_status_filter_is_a_400_rather_than_being_ignored()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, _, _) = await SeedAsync();

        // Ignoring it would silently return everything, so a user filtering for
        // "unmaped" would conclude every term is unmapped.
        var response = await client.GetAsync(
            $"/api/v1/collections/{collection}/search?status=unmaped");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [SkippableFact]
    public async Task The_status_filter_reflects_the_decisions_that_were_recorded()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, first, second) = await SeedAsync();

        await Decide(client, collection, first, "confirmed",
            "http://www.wikidata.org/entity/Q33002955", score: 0.9m);
        await Decide(client, collection, second, "rejected",
            "http://www.wikidata.org/entity/Q00000000", score: 0.2m);

        var mapped = await Search(client, collection, status: "mapped");
        var unmapped = await Search(client, collection, status: "unmapped");
        var rejected = await Search(client, collection, status: "rejected");

        Assert.Equal(1, mapped.GetProperty("total").GetInt32());
        // A rejected term is not a mapped term: the record exists so the candidate is
        // not proposed again, not because the term was linked.
        Assert.Equal(1, unmapped.GetProperty("total").GetInt32());
        Assert.Equal(1, rejected.GetProperty("total").GetInt32());
    }

    [SkippableFact]
    public async Task The_list_names_every_source_a_term_is_linked_in()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, concept, refused) = await SeedAsync();

        await Decide(client, collection, concept, "rejected", Wikidata + "Q11348", score: 0.3m);
        await Decide(client, collection, concept, "confirmed", DBpedia + "Knowledge_graph", score: 0.8m);
        await Decide(client, collection, concept, "manual", Wikidata + "Q33002955");
        await Decide(client, collection, refused, "rejected", Wikidata + "Q11348", score: 0.3m);

        Assert.Equal(["Wikidata", "DBpedia"], await LinkedSourcesAsync(client, collection, concept));
        // A term with nothing but refusals is not linked.
        Assert.Empty(await LinkedSourcesAsync(client, collection, refused));
    }

    // -- editing -------------------------------------------------------------

    [SkippableFact]
    public async Task An_edit_replaces_labels_without_destroying_the_mapping()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, concept, _) = await SeedAsync();

        await Decide(client, collection, concept, "confirmed",
            Wikidata + "Q33002955", score: 0.9m, label: "Knowledge graphs");

        var edited = await client.PatchAsJsonAsync(
            $"/api/v1/collections/{collection}/concepts/{concept}", new
            {
                prefLabels = new[] { new { value = "Knowledge graphs", language = "en" } },
            });

        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);

        // The mapping lives on a different subject and must survive. An edit that
        // rewrote the whole resource would take it with it, and the user would lose a
        // decision they had made by renaming a term.
        var row = await FindRow(client, collection, concept);
        Assert.Equal("Knowledge graphs", row.GetProperty("label").GetString());
        Assert.Equal(["Wikidata"], await LinkedSourcesAsync(client, collection, concept));

        // The new name was an alternative one until now. SKOS does not allow it to be both.
        Assert.DoesNotContain("altLabel", await ExportAsync(client, collection));
    }

    [SkippableFact]
    public async Task An_edit_with_no_labels_is_refused()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, concept, _) = await SeedAsync();

        // Accepting it would leave a concept with no label at all, which SHACL refuses
        // anyway -- but a 422 about a shape is a worse answer than a 400 that says
        // what the caller should have sent.
        var response = await client.PatchAsJsonAsync(
            $"/api/v1/collections/{collection}/concepts/{concept}",
            new { prefLabels = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // -- deletion ------------------------------------------------------------

    [SkippableFact]
    public async Task Deleting_a_concept_removes_it_and_then_reports_it_gone()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, concept, _) = await SeedAsync();

        var deleted = await client.DeleteAsync($"/api/v1/collections/{collection}/concepts/{concept}");
        var again = await client.DeleteAsync($"/api/v1/collections/{collection}/concepts/{concept}");

        // 200 rather than 204: the response reports how many entailments the
        // delete retracted, which a 204 has no body to say.
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var body = JsonDocument.Parse(await deleted.Content.ReadAsStringAsync()).RootElement;
        Assert.True(body.GetProperty("reasoningStale").GetBoolean());
        Assert.True(body.GetProperty("inferencesRetracted").GetInt32() >= 0);

        // Not 200 again: a delete that always succeeds cannot tell a user they removed
        // the wrong thing, or that their id was a typo.
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        var remaining = await Search(client, collection);
        Assert.Equal(1, remaining.GetProperty("total").GetInt32());
    }

    [SkippableFact]
    public async Task Deleting_a_concept_takes_its_mapping_with_it()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, concept, _) = await SeedAsync();

        await Decide(client, collection, concept, "confirmed",
            "http://www.wikidata.org/entity/Q33002955", score: 0.9m);
        await client.DeleteAsync($"/api/v1/collections/{collection}/concepts/{concept}");

        // An orphaned mapping violates no shape, so nothing else would catch it; it
        // would simply surface in exports as a mapping whose subject does not exist.
        var export = await client.GetAsync($"/api/v1/collections/{collection}/export?format=turtle");
        var turtle = await export.Content.ReadAsStringAsync();

        Assert.DoesNotContain("Q33002955", turtle);
    }

    [SkippableFact]
    public async Task Deleting_a_collection_removes_all_of_it_and_only_for_its_owner()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, concept, _) = await SeedAsync();
        var (_, kept, _, _) = await SeedAsync();
        var path = $"/api/v1/collections/{collection}";
        (await client.PutAsJsonAsync($"{path}/visibility", new { visibility = "public" }))
            .EnsureSuccessStatusCode();

        // Looked up in the store itself: its own graph, and the catalog entry that
        // records who owns it and that it is published.
        var store = _api.Services.GetRequiredService<IRdfStore>();
        var vocabulary = _api.Services.GetRequiredService<VoxVocabulary>();
        var catalog = _api.Services.GetRequiredService<CollectionCatalog>();
        async Task<(bool Graph, bool Catalog)> StoredAsync() => (
            await store.AskAsync("ASK { ?s ?p ?o }", SparqlParameters.Empty,
                GraphScope.Of(vocabulary.GraphForCollection(collection))),
            await store.AskAsync("ASK { ?collection ?p ?o }",
                SparqlParameters.Empty.WithUri("collection", vocabulary.Id(collection)), catalog.CatalogScope));

        var stranger = await _api.ClientForAsync(Stranger);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync(path)).StatusCode);
        Assert.Equal((true, true), await StoredAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(path)).StatusCode);
        Assert.Equal((false, false), await StoredAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _api.CreateClient().GetAsync($"/id/concept/{concept}")).StatusCode);

        // The owner's other collection is untouched.
        Assert.Equal(2, (await Search(client, kept)).GetProperty("total").GetInt32());
    }

    // -- mapping decisions ---------------------------------------------------

    [SkippableFact]
    public async Task A_confirmed_mapping_is_exported_and_a_rejected_one_is_not()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, first, second) = await SeedAsync();

        await Decide(client, collection, first, "confirmed",
            "http://www.wikidata.org/entity/Q33002955", score: 0.9m);
        await Decide(client, collection, second, "rejected",
            "http://www.wikidata.org/entity/Q11348", score: 0.3m);

        var export = await client.GetAsync($"/api/v1/collections/{collection}/export?format=turtle");
        var turtle = await export.Content.ReadAsStringAsync();

        Assert.Contains("Q33002955", turtle);
        // Publishing a refused candidate would put the system's wrong guess into a
        // vocabulary that reads as though a person agreed with it.
        Assert.DoesNotContain("Q11348", turtle);
    }

    [SkippableFact]
    public async Task A_manual_mapping_is_exported_with_its_provenance()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, concept, _) = await SeedAsync();

        await Decide(client, collection, concept, "manual",
            "https://dbpedia.org/resource/Knowledge_graph");

        var export = await client.GetAsync($"/api/v1/collections/{collection}/export?format=turtle");
        var turtle = await export.Content.ReadAsStringAsync();

        Assert.Contains("Knowledge_graph", turtle);
        // A hand-entered mapping is the most deliberate one in the collection. It was
        // previously dropped from every export because only Confirmed was published.
        Assert.Contains("manual", turtle);
        Assert.Contains("wasAttributedTo", turtle);
    }

    [SkippableFact]
    public async Task Deciding_twice_about_the_same_pair_supersedes_the_first_decision()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, concept, _) = await SeedAsync();
        const string target = "http://www.wikidata.org/entity/Q33002955";
        const string other = "http://dbpedia.org/resource/Knowledge_graph";

        await Decide(client, collection, concept, "confirmed", target, score: 0.9m);
        await Decide(client, collection, concept, "rejected", target, score: 0.9m);

        // Otherwise the store would hold a confirmation and a rejection of the same
        // pair, and no query could say which one the user meant.
        var only = Assert.Single(await DecisionsAsync(client, collection, concept));
        Assert.Equal("Rejected", only.GetProperty("status").GetString());

        // The public page reads skos:exactMatch, so the rejection has to withdraw that
        // link too, and only that one.
        await Decide(client, collection, concept, "confirmed", target, score: 0.9m);
        await Decide(client, collection, concept, "confirmed", other, score: 0.8m);
        await Decide(client, collection, concept, "rejected", target, score: 0.9m);

        var shared = await client.PutAsJsonAsync(
            $"/api/v1/collections/{collection}/visibility", new { visibility = "public" });
        shared.EnsureSuccessStatusCode();
        var published = await _api.CreateClient().GetStringAsync($"/id/concept/{concept}?format=turtle");

        Assert.DoesNotContain("Q33002955", published);
        Assert.Contains("Knowledge_graph", published);
    }

    [SkippableFact]
    public async Task A_term_has_at_most_one_link_in_each_known_source()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, concept, _) = await SeedAsync();

        await Decide(client, collection, concept, "confirmed", Wikidata + "Q1", score: 0.9m);

        // skos:exactMatch is transitive, so a second Wikidata entity would be declared the
        // same as the first. The page address of the linked entity is not a second one.
        var second = await PostDecisionAsync(client, collection, concept, "manual", Wikidata + "Q2");
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("source_already_linked",
            (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        await Decide(client, collection, concept, "manual", "https://www.wikidata.org/wiki/Q1");

        // Refusing another entity is not a link, and other vocabularies have no limit.
        await Decide(client, collection, concept, "rejected", Wikidata + "Q3", score: 0.2m);
        await Decide(client, collection, concept, "manual", "http://eurovoc.europa.eu/1");
        await Decide(client, collection, concept, "manual", "http://eurovoc.europa.eu/2");
        Assert.Equal(["Wikidata", "LocalTaxonomy"], await LinkedSourcesAsync(client, collection, concept));

        Assert.Equal(HttpStatusCode.OK, (await UndoAsync(client, collection, concept, Wikidata + "Q1")).StatusCode);
        await Decide(client, collection, concept, "manual", Wikidata + "Q2");
    }

    [SkippableFact]
    public async Task Undoing_a_link_removes_what_it_added_and_nothing_else()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, _, _) = await SeedAsync();
        var created = await client.PostAsJsonAsync($"/api/v1/collections/{collection}/concepts", new
        {
            prefLabels = new[] { new { value = "RDF", language = "en" } },
            altLabels = new[] { new { value = "Own name", language = "en" } },
        });
        var concept = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        var before = await ExportAsync(client, collection, "nt");

        // The two sources share a description; one also repeats a name the term had before.
        await Decide(client, collection, concept, "confirmed", Wikidata + "Q1", score: 0.9m,
            label: "Resource Description Framework", description: "Shared description");
        await Decide(client, collection, concept, "confirmed", DBpedia + "RDF_(é)", score: 0.8m,
            label: "Own name", description: "Shared description");

        var decisions = await DecisionsAsync(client, collection, concept);
        var linked = decisions[0];
        var other = decisions[1].GetProperty("targetUri").GetString()!;
        Assert.Equal(Wikidata + "Q1", linked.GetProperty("targetUri").GetString());
        Assert.Equal("Resource Description Framework", linked.GetProperty("label").GetString());
        Assert.Equal("Shared description", linked.GetProperty("description").GetString());

        await UndoAsync(client, collection, concept, Wikidata + "Q1");
        var half = await ExportAsync(client, collection);
        Assert.DoesNotContain("Resource Description Framework", half);
        Assert.Contains("Shared description", half);

        await UndoAsync(client, collection, concept, other);
        Assert.Equal(before, await ExportAsync(client, collection, "nt"));
        Assert.Empty(await DecisionsAsync(client, collection, concept));

        var again = await UndoAsync(client, collection, concept, other);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    [SkippableFact]
    public async Task The_name_of_an_entity_is_not_repeated_as_an_alternative_label()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, concept, _) = await SeedAsync();

        await Decide(client, collection, concept, "confirmed", Wikidata + "Q33002955", score: 0.9m,
            label: "knowledge graph");

        Assert.DoesNotContain("altLabel", await ExportAsync(client, collection));
        var link = Assert.Single(await DecisionsAsync(client, collection, concept));
        Assert.Equal("knowledge graph", link.GetProperty("label").GetString());
    }

    [SkippableFact]
    public async Task Decided_entities_are_not_proposed_again_until_the_decision_is_undone()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (_, collection, concept, other) = await SeedAsync();

        await using var stubbed = _api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddHttpClient<WikidataAdapter>()
                .ConfigurePrimaryHttpMessageHandler(() => new StubKnowledgeSources());
            services.AddHttpClient<DBpediaAdapter>()
                .ConfigurePrimaryHttpMessageHandler(() => new StubKnowledgeSources());
        }));
        var client = stubbed.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", await _api.TokenForAsync(Owner));

        const string graph = StubKnowledgeSources.WikidataGraph;
        const string theory = StubKnowledgeSources.WikidataGraphTheory;
        const string dbpedia = StubKnowledgeSources.DBpediaGraph;
        await Decide(client, collection, concept, "rejected", graph, score: 0.7m);

        var offered = await CandidatesAsync(client, collection, concept);
        Assert.DoesNotContain(graph, offered);
        Assert.Contains(theory, offered);
        Assert.Contains(graph, await CandidatesAsync(client, collection, other));

        // A linked source proposes nothing more; the other one still does.
        await Decide(client, collection, concept, "confirmed", theory, score: 0.6m);
        Assert.Equal([dbpedia], await CandidatesAsync(client, collection, concept));
        await Decide(client, collection, concept, "confirmed", dbpedia, score: 0.6m);
        Assert.Empty(await CandidatesAsync(client, collection, concept));

        await UndoAsync(client, collection, concept, theory);
        await UndoAsync(client, collection, concept, graph);
        offered = await CandidatesAsync(client, collection, concept);
        Assert.Contains(graph, offered);
        Assert.Contains(theory, offered);
    }

    [SkippableTheory]
    [InlineData("not-an-iri")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///etc/passwd")]
    public async Task A_target_that_is_not_an_http_iri_is_refused(string target)
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, concept, _) = await SeedAsync();

        var response = await client.PostAsJsonAsync(
            $"/api/v1/collections/{collection}/concepts/{concept}/mappings",
            new { targetUri = target, status = "manual" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [SkippableFact]
    public async Task An_unknown_decision_is_refused()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (client, collection, concept, _) = await SeedAsync();

        // "candidate" is excluded on purpose: a user decision is never "I have not
        // decided", and allowing it would let a client overwrite a real decision with
        // a non-decision.
        foreach (var status in new[] { "maybe", "candidate", "" })
        {
            var response = await client.PostAsJsonAsync(
                $"/api/v1/collections/{collection}/concepts/{concept}/mappings",
                new { targetUri = "http://www.wikidata.org/entity/Q1", status });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    // -- isolation on every new endpoint -------------------------------------

    [SkippableFact]
    public async Task None_of_the_new_endpoints_are_open_to_another_user()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var (owner, collection, concept, _) = await SeedAsync();
        await Decide(owner, collection, concept, "manual", Wikidata + "Q33002955");
        var stranger = await _api.ClientForAsync(Stranger);

        var responses = new Dictionary<string, HttpResponseMessage>
        {
            ["search"] = await stranger.GetAsync($"/api/v1/collections/{collection}/search"),
            ["candidates"] = await stranger.GetAsync(
                $"/api/v1/collections/{collection}/concepts/{concept}/candidates"),
            ["edit"] = await stranger.PatchAsJsonAsync(
                $"/api/v1/collections/{collection}/concepts/{concept}",
                new { prefLabels = new[] { new { value = "Hijacked", language = "en" } } }),
            ["delete"] = await stranger.DeleteAsync(
                $"/api/v1/collections/{collection}/concepts/{concept}"),
            ["mapping"] = await stranger.PostAsJsonAsync(
                $"/api/v1/collections/{collection}/concepts/{concept}/mappings",
                new { targetUri = "http://www.wikidata.org/entity/Q1", status = "manual" }),
            ["decisions"] = await stranger.GetAsync(
                $"/api/v1/collections/{collection}/concepts/{concept}/mappings"),
            ["undo"] = await UndoAsync(stranger, collection, concept, Wikidata + "Q33002955"),
        };

        foreach (var (name, response) in responses)
        {
            // 404, not 403: "not yours" and "does not exist" must be the same answer,
            // or the API confirms which collections other people have.
            Assert.True(response.StatusCode == HttpStatusCode.NotFound,
                $"{name} answered {(int)response.StatusCode}, expected 404.");
        }

        // And the refusals changed nothing.
        var row = await FindRow(owner, collection, concept);
        Assert.Equal("Knowledge graph", row.GetProperty("label").GetString());
        Assert.Equal(["Wikidata"], await LinkedSourcesAsync(owner, collection, concept));
    }

    // -- helpers -------------------------------------------------------------

    private static async Task<JsonElement> Search(
        HttpClient client, string collection, string? q = null, string? status = null, string lang = "en")
    {
        var response = await client.GetAsync(
            $"/api/v1/collections/{collection}/search?lang={lang}&q={Uri.EscapeDataString(q ?? "")}" +
            $"&status={status ?? "any"}");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<List<string?>> CandidatesAsync(HttpClient client, string collection, string concept)
    {
        var ranking = await client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/collections/{collection}/concepts/{concept}/candidates");

        return ranking.GetProperty("candidates").EnumerateArray()
            .Select(c => c.GetProperty("uri").GetString()).ToList();
    }

    private static async Task<List<JsonElement>> DecisionsAsync(
        HttpClient client, string collection, string concept) =>
        (await client.GetFromJsonAsync<List<JsonElement>>(
            $"/api/v1/collections/{collection}/concepts/{concept}/mappings"))!;

    private static async Task<List<string?>> LinkedSourcesAsync(
        HttpClient client, string collection, string concept) =>
        (await FindRow(client, collection, concept)).GetProperty("linkedSources").EnumerateArray()
            .Select(s => s.GetString()).ToList();

    /// <summary>The export, with sorted lines when the format has one statement on each.</summary>
    private static async Task<string> ExportAsync(HttpClient client, string collection, string format = "turtle")
    {
        var rdf = await client.GetStringAsync($"/api/v1/collections/{collection}/export?format={format}");
        return format == "nt" ? string.Join('\n', rdf.Split('\n').Order(StringComparer.Ordinal)) : rdf;
    }

    private static async Task<JsonElement> FindRow(HttpClient client, string collection, string concept)
    {
        var all = await Search(client, collection);
        return all.GetProperty("terms").EnumerateArray()
            .Single(t => t.GetProperty("conceptUri").GetString()!.EndsWith(concept));
    }

    private static async Task Decide(
        HttpClient client, string collection, string concept, string status, string target,
        decimal? score = null, string? label = null, string? description = null) =>
        (await PostDecisionAsync(client, collection, concept, status, target, score, label, description))
            .EnsureSuccessStatusCode();

    private static Task<HttpResponseMessage> PostDecisionAsync(
        HttpClient client, string collection, string concept, string status, string target,
        decimal? score = null, string? label = null, string? description = null)
    {
        static object[] Texts(string? text) => text is null ? [] : [new { value = text, language = "en" }];
        return client.PostAsJsonAsync(
            $"/api/v1/collections/{collection}/concepts/{concept}/mappings",
            new { targetUri = target, status, score, labels = Texts(label), definitions = Texts(description) });
    }

    private static Task<HttpResponseMessage> UndoAsync(
        HttpClient client, string collection, string concept, string target) =>
        client.DeleteAsync(
            $"/api/v1/collections/{collection}/concepts/{concept}/mappings?target={Uri.EscapeDataString(target)}");
}
