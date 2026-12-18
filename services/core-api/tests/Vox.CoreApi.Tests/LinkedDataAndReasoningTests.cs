using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// P5: publication, content negotiation, reasoning, and the privacy boundary between
/// what a collection holds and what its public pages disclose.
///
/// The ordering of the privacy assertions matters. Each one first establishes that the
/// owner really can see the thing, then that an anonymous reader cannot. Without the
/// first half, a service that had simply lost the data would pass every one of them.
/// </summary>
public class LinkedDataAndReasoningTests : IClassFixture<VoxApiFactory>
{
    private readonly VoxApiFactory _api;

    public LinkedDataAndReasoningTests(VoxApiFactory api) => _api = api;

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    /// <summary>
    /// A collection with one concept, owned by a fresh account. Returns the owner's
    /// client, the collection's local name and the concept's local name.
    /// </summary>
    private async Task<(HttpClient Owner, string Collection, string Concept)> FixtureAsync(
        string label = "Database", string? broaderOf = null)
    {
        var owner = await _api.ClientForAsync($"p5-{Guid.NewGuid():N}"[..20]);

        var created = await owner.PostAsJsonAsync("/api/v1/collections", new
        {
            titleEn = $"P5 fixture {Guid.NewGuid():N}"[..24],
            titleRo = "Fixtura P5",
        });
        created.EnsureSuccessStatusCode();

        using var collectionBody = await ReadAsync(created);
        var collection = collectionBody.RootElement.GetProperty("id").GetString()!;

        var concept = await owner.PostAsJsonAsync($"/api/v1/collections/{collection}/concepts", new
        {
            prefLabels = new[]
            {
                new { value = label, language = "en" },
                new { value = "Baza de date", language = "ro" },
            },
            definitions = new[]
            {
                new { value = "An organized collection of structured data.", language = "en" },
            },
        });
        concept.EnsureSuccessStatusCode();

        using var conceptBody = await ReadAsync(concept);

        _ = broaderOf;
        return (owner, collection, conceptBody.RootElement.GetProperty("id").GetString()!);
    }

    private HttpClient Anonymous() => _api.CreateClient();

    private static async Task<HttpResponseMessage> GetWithAcceptAsync(
        HttpClient client, string url, string accept)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse(accept));
        return await client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> PublishAsync(HttpClient owner, string collection) =>
        owner.PutAsJsonAsync($"/api/v1/collections/{collection}/visibility", new { visibility = "public" });

    private static Task<HttpResponseMessage> WithdrawAsync(HttpClient owner, string collection) =>
        owner.PutAsJsonAsync($"/api/v1/collections/{collection}/visibility", new { visibility = "private" });

    // --- publication ----------------------------------------------------------

    [SkippableFact]
    public async Task A_concept_does_not_resolve_until_its_collection_is_published()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, concept) = await FixtureAsync();

        // The owner can see it through the authenticated API from the moment it exists.
        var mine = await owner.GetAsync($"/api/v1/collections/{collection}/export");
        mine.EnsureSuccessStatusCode();
        Assert.Contains(concept, await mine.Content.ReadAsStringAsync());

        // Nobody else can, because nothing has been published.
        var before = await Anonymous().GetAsync($"/id/concept/{concept}");
        Assert.Equal(HttpStatusCode.NotFound, before.StatusCode);

        (await PublishAsync(owner, collection)).EnsureSuccessStatusCode();

        var after = await Anonymous().GetAsync($"/id/concept/{concept}");
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    [SkippableFact]
    public async Task Withdrawing_publication_makes_the_url_stop_resolving_without_destroying_data()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, concept) = await FixtureAsync();
        (await PublishAsync(owner, collection)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await Anonymous().GetAsync($"/id/concept/{concept}")).StatusCode);

        (await WithdrawAsync(owner, collection)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NotFound,
            (await Anonymous().GetAsync($"/id/concept/{concept}")).StatusCode);

        // Withdrawing is a change to one statement in the catalogue, not a delete. The
        // owner's own view must be untouched -- otherwise "make this private again"
        // would be a data-loss button. Checked through the export, which reads the
        // whole collection graph rather than one concept.
        var exported = await owner.GetAsync($"/api/v1/collections/{collection}/export");
        exported.EnsureSuccessStatusCode();
        Assert.Contains(concept, await exported.Content.ReadAsStringAsync());
    }

    [SkippableFact]
    public async Task One_owner_cannot_publish_another_owners_collection()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (_, collection, concept) = await FixtureAsync();
        var stranger = await _api.ClientForAsync($"p5-x-{Guid.NewGuid():N}"[..20]);

        var attempt = await PublishAsync(stranger, collection);
        Assert.Equal(HttpStatusCode.NotFound, attempt.StatusCode);

        // And the attempt did not publish it as a side effect.
        Assert.Equal(HttpStatusCode.NotFound,
            (await Anonymous().GetAsync($"/id/concept/{concept}")).StatusCode);
    }

    [SkippableFact]
    public async Task Publishing_requires_a_token()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (_, collection, _) = await FixtureAsync();

        var attempt = await Anonymous().PutAsJsonAsync(
            $"/api/v1/collections/{collection}/visibility", new { visibility = "public" });

        Assert.Equal(HttpStatusCode.Unauthorized, attempt.StatusCode);
    }

    [SkippableFact]
    public async Task An_unrecognised_visibility_value_is_refused_rather_than_guessed()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, _) = await FixtureAsync();

        var attempt = await owner.PutAsJsonAsync(
            $"/api/v1/collections/{collection}/visibility", new { visibility = "unlisted" });

        // Refused, not quietly treated as either of the two words it is not. A
        // visibility value that falls through to a default is how data gets published
        // by a typo.
        Assert.Equal(HttpStatusCode.BadRequest, attempt.StatusCode);
    }

    [SkippableFact]
    public async Task A_concept_that_does_not_exist_is_indistinguishable_from_one_not_published()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (_, _, unpublished) = await FixtureAsync();
        var nonexistent = $"concept-{Guid.NewGuid():N}";

        var a = await Anonymous().GetAsync($"/id/concept/{unpublished}");
        var b = await Anonymous().GetAsync($"/id/concept/{nonexistent}");

        // Both 404. Were the unpublished case a 403, anyone could enumerate private
        // collections by probing identifiers and reading the status codes.
        Assert.Equal(HttpStatusCode.NotFound, a.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, b.StatusCode);
    }

    // --- content negotiation ----------------------------------------------------

    [SkippableTheory]
    [InlineData("text/html", "text/html")]
    [InlineData("text/turtle", "text/turtle")]
    [InlineData("application/ld+json", "application/ld+json")]
    [InlineData("application/rdf+xml", "application/rdf+xml")]
    public async Task The_same_uri_serves_the_representation_that_was_asked_for(
        string accept, string expected)
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, concept) = await FixtureAsync();
        (await PublishAsync(owner, collection)).EnsureSuccessStatusCode();

        var response = await GetWithAcceptAsync(Anonymous(), $"/id/concept/{concept}", accept);

        response.EnsureSuccessStatusCode();
        Assert.Equal(expected, response.Content.Headers.ContentType?.MediaType);
    }

    [SkippableFact]
    public async Task A_client_expressing_no_preference_is_given_data_rather_than_a_page()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, concept) = await FixtureAsync();
        (await PublishAsync(owner, collection)).EnsureSuccessStatusCode();

        // */* is what curl sends. Treating it as a vote for HTML would mean every
        // scripted client had to opt out of a web page it cannot use.
        var response = await GetWithAcceptAsync(Anonymous(), $"/id/concept/{concept}", "*/*");

        response.EnsureSuccessStatusCode();
        Assert.Equal("text/turtle", response.Content.Headers.ContentType?.MediaType);
    }

    [SkippableFact]
    public async Task The_format_parameter_overrides_the_accept_header()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, concept) = await FixtureAsync();
        (await PublishAsync(owner, collection)).EnsureSuccessStatusCode();

        var response = await GetWithAcceptAsync(
            Anonymous(), $"/id/concept/{concept}?format=jsonld", "text/html");

        response.EnsureSuccessStatusCode();
        Assert.Equal("application/ld+json", response.Content.Headers.ContentType?.MediaType);
    }

    [SkippableFact]
    public async Task The_html_representation_carries_rdfa_and_schema_org_annotations()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, concept) = await FixtureAsync();
        (await PublishAsync(owner, collection)).EnsureSuccessStatusCode();

        var response = await GetWithAcceptAsync(Anonymous(), $"/id/concept/{concept}", "text/html");
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync();

        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains("typeof=\"schema:DefinedTerm skos:Concept\"", html);
        Assert.Contains("property=\"schema:name skos:prefLabel\"", html);

        // schema: is declared explicitly rather than left to RDFa's initial context,
        // which binds it to http://schema.org/ while vocab= here is https. Without the
        // declaration one page emits both, which is two predicates for one statement.
        Assert.Contains("schema: https://schema.org/", html);
        Assert.Contains("vocab=\"https://schema.org/\"", html);

        // Alternates, so a reader arriving at the page can find the data.
        Assert.Contains("rel=\"alternate\"", html);
        Assert.Contains("text/turtle", html);

        // Captured page content is parsed inert and never executed. A resource page
        // that can carry a script is a stored-XSS sink for whatever a crawler ate.
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
    }

    // --- privacy ----------------------------------------------------------------

    [SkippableFact]
    public async Task Publishing_a_collection_does_not_disclose_its_owner()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, concept) = await FixtureAsync();

        // The owner edge exists and the owner can see it.
        using var mine = await ReadAsync(await owner.GetAsync("/api/v1/collections"));
        Assert.Contains(collection, mine.RootElement.GetRawText());

        (await PublishAsync(owner, collection)).EnsureSuccessStatusCode();

        foreach (var format in new[] { "turtle", "jsonld", "rdfxml", "html" })
        {
            var body = await (await Anonymous()
                .GetAsync($"/id/concept/{concept}?format={format}")).Content.ReadAsStringAsync();

            Assert.DoesNotContain("dcterms:creator", body);
            Assert.DoesNotContain("purl.org/dc/terms/creator", body);
            Assert.DoesNotContain("vox:owner", body);
        }
    }

    [SkippableFact]
    public async Task Interaction_history_is_never_part_of_a_public_representation()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, concept) = await FixtureAsync();

        // The owner records an interaction with their own concept. The API has no read
        // route for interaction history -- it is written for the recommender, not for
        // display -- so the stored record is evidenced by what the write returns.
        var recorded = await owner.PostAsJsonAsync("/api/v1/interactions", new
        {
            conceptUri = $"https://example.org/vox/id/{concept}",
            kind = "Viewed",
        });
        recorded.EnsureSuccessStatusCode();
        Assert.Contains(concept, await recorded.Content.ReadAsStringAsync());

        (await PublishAsync(owner, collection)).EnsureSuccessStatusCode();

        foreach (var format in new[] { "turtle", "jsonld", "html" })
        {
            var body = await (await Anonymous()
                .GetAsync($"/id/concept/{concept}?format={format}")).Content.ReadAsStringAsync();

            Assert.DoesNotContain("Interaction", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("interactionActor", body);
        }
    }

    [SkippableFact]
    public async Task Publishing_one_collection_does_not_publish_another()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, published, publishedConcept) = await FixtureAsync("Published term");

        // The same owner's second collection, left private.
        var second = await owner.PostAsJsonAsync("/api/v1/collections", new
        {
            titleEn = $"P5 private {Guid.NewGuid():N}"[..24],
        });
        second.EnsureSuccessStatusCode();
        using var secondBody = await ReadAsync(second);
        var privateCollection = secondBody.RootElement.GetProperty("id").GetString()!;

        var hidden = await owner.PostAsJsonAsync($"/api/v1/collections/{privateCollection}/concepts", new
        {
            prefLabels = new[] { new { value = "Private term", language = "en" } },
        });
        hidden.EnsureSuccessStatusCode();
        using var hiddenBody = await ReadAsync(hidden);
        var hiddenConcept = hiddenBody.RootElement.GetProperty("id").GetString()!;

        (await PublishAsync(owner, published)).EnsureSuccessStatusCode();

        // Publication is per collection, not per account.
        Assert.Equal(HttpStatusCode.OK,
            (await Anonymous().GetAsync($"/id/concept/{publishedConcept}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Anonymous().GetAsync($"/id/concept/{hiddenConcept}")).StatusCode);
    }

    // --- reasoning ---------------------------------------------------------------

    [SkippableFact]
    public async Task Materializing_entailments_is_idempotent()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, _) = await FixtureAsync();

        var first = await owner.PostAsync($"/api/v1/collections/{collection}/inferences", null);
        first.EnsureSuccessStatusCode();

        var second = await owner.PostAsync($"/api/v1/collections/{collection}/inferences", null);
        second.EnsureSuccessStatusCode();

        using var secondBody = await ReadAsync(second);

        // Every rule excludes what is already present, so a second run on unchanged
        // data must add nothing. A reasoner that re-asserts its own output grows the
        // graph without end.
        Assert.Equal(0, secondBody.RootElement.GetProperty("triplesAdded").GetInt32());
    }

    [SkippableFact]
    public async Task The_preview_reports_what_a_run_then_actually_adds()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, _) = await FixtureAsync();

        using var preview = await ReadAsync(
            await owner.GetAsync($"/api/v1/collections/{collection}/inferences"));
        var pending = preview.RootElement.GetProperty("pendingTotal").GetInt32();

        using var run = await ReadAsync(
            await owner.PostAsync($"/api/v1/collections/{collection}/inferences", null));
        var added = run.RootElement.GetProperty("triplesAdded").GetInt32();

        // The preview is the "before" half of the before-and-after, so it has to agree
        // with the run. It reported six where the run added three until each rule's
        // UNION branches were made to bind distinct variables -- the templates were
        // emitting both directions of a pair even when one already existed.
        //
        // Greater-or-equal, not equality: the preview is a single pass, while the run
        // iterates to a fixed point and a later round can find work the first cannot see.
        Assert.True(added >= pending,
            $"The run added {added} triple(s) but the preview promised {pending}.");
    }

    [SkippableFact]
    public async Task Every_rule_the_preview_lists_names_a_rule_resource()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (owner, collection, _) = await FixtureAsync();

        using var preview = await ReadAsync(
            await owner.GetAsync($"/api/v1/collections/{collection}/inferences"));

        var rules = preview.RootElement.GetProperty("rules").EnumerateArray().ToList();
        Assert.NotEmpty(rules);

        foreach (var rule in rules)
        {
            var uri = rule.GetProperty("uri").GetString();
            Assert.False(string.IsNullOrWhiteSpace(uri),
                $"Rule {rule.GetProperty("name")} has no vox:Rule resource, so the triples it " +
                "adds could not be attributed to it.");
            Assert.StartsWith("https://example.org/vox/vocab#", uri);
        }
    }

    [SkippableFact]
    public async Task Reasoning_requires_ownership()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var (_, collection, _) = await FixtureAsync();
        var stranger = await _api.ClientForAsync($"p5-r-{Guid.NewGuid():N}"[..20]);

        Assert.Equal(HttpStatusCode.NotFound,
            (await stranger.GetAsync($"/api/v1/collections/{collection}/inferences")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await stranger.PostAsync($"/api/v1/collections/{collection}/inferences", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Anonymous().PostAsync($"/api/v1/collections/{collection}/inferences", null)).StatusCode);
    }
}
