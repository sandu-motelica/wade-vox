using System.Net;
using System.Text.Json;
using Xunit;

namespace Vox.RecommendationApi.Tests;

/// <summary>
/// Integration tests: the real application over real HTTP, against the real triple
/// store when one is reachable.
///
/// The scoping tests here matter more than the ranking ones. A wrong score is a poor
/// recommendation; a wrong scope is one user reading another's vocabulary, and this
/// phase shipped that defect once already.
/// </summary>
public class RecommendationHttpTests : IClassFixture<RecommendationApiFactory>
{
    private readonly RecommendationApiFactory _api;

    public RecommendationHttpTests(RecommendationApiFactory api) => _api = api;

    private const string Graph = "https://example.org/vox/graph/";
    private const string Id = "https://example.org/vox/id/";

    private static Uri Owner(string suffix) => new($"{Id}user-test-{suffix}");

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    // --- authentication -------------------------------------------------------

    [Fact]
    public async Task Without_a_token_recommendations_are_refused()
    {
        var response = await _api.CreateClient().GetAsync("/api/v1/recommendations");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_token_signed_with_another_key_is_refused()
    {
        var response = await _api.ClientWithForgedToken(Owner("forged"))
            .GetAsync("/api/v1/recommendations");

        // The signature is the only thing standing between this service and anyone who
        // can write a JSON object.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_expired_token_is_refused()
    {
        var expired = RecommendationApiFactory.TokenFor(
            Owner("expired"), "expired-user", RecommendationApiFactory.SigningKey, lifetimeMinutes: -5);

        var client = _api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", expired);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/v1/recommendations")).StatusCode);
    }

    [Fact]
    public async Task The_method_endpoint_is_public_so_a_score_can_be_checked()
    {
        var response = await _api.CreateClient().GetAsync("/api/v1/recommendations/method");
        response.EnsureSuccessStatusCode();

        using var body = await ReadAsync(response);
        var weights = body.RootElement.GetProperty("weights");

        Assert.Equal(0.50m, weights.GetProperty("content").GetDecimal());
        Assert.Contains("1203.0332", body.RootElement.GetProperty("basis").GetString());
    }

    // --- request validation ---------------------------------------------------

    [SkippableFact]
    public async Task An_unsupported_language_is_refused_with_a_reason()
    {
        Skip.IfNot(await RecommendationApiFactory.FusekiReachableAsync(), "Fuseki is not reachable.");

        var response = await _api.ClientFor(Owner("lang")).GetAsync("/api/v1/recommendations?lang=fr");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await ReadAsync(response);
        // Silently falling back to English would make a missing translation look like
        // a supported one.
        Assert.Contains("Unsupported language", body.RootElement.GetProperty("title").GetString());
    }

    [SkippableFact]
    public async Task The_limit_is_clamped_rather_than_honoured_blindly()
    {
        Skip.IfNot(await RecommendationApiFactory.FusekiReachableAsync(), "Fuseki is not reachable.");

        var response = await _api.ClientFor(Owner("limit")).GetAsync("/api/v1/recommendations?limit=9999");
        response.EnsureSuccessStatusCode();

        using var body = await ReadAsync(response);
        Assert.True(body.RootElement.GetProperty("recommendations").GetArrayLength() <= 50);
    }

    // --- scope ----------------------------------------------------------------

    [SkippableFact]
    public async Task One_users_collection_never_appears_in_another_users_candidates()
    {
        Skip.IfNot(await RecommendationApiFactory.FusekiReachableAsync(), "Fuseki is not reachable.");

        var run = Guid.NewGuid().ToString("N")[..8];
        var alice = Owner($"alice-{run}");
        var bob = Owner($"bob-{run}");

        var aliceCollection = $"{Id}collection-private-{run}";
        var aliceGraph = $"{Graph}collection/private-{run}";
        var secretConcept = $"{Id}concept-secret-{run}";

        // Alice owns a collection holding one distinctively named concept.
        Skip.IfNot(await RecommendationApiFactory.TryWriteAsync(
            $"{Graph}catalog",
            $"<{aliceCollection}> <{Id.Replace("id/", "vocab#")}inGraph> <{aliceGraph}> ; " +
            $"<http://purl.org/dc/terms/creator> <{alice.AbsoluteUri}> ."),
            "Could not write the catalogue fixture.");

        Skip.IfNot(await RecommendationApiFactory.TryWriteAsync(
            aliceGraph,
            $"<{secretConcept}> a <http://www.w3.org/2004/02/skos/core#Concept> ; " +
            $"<http://www.w3.org/2004/02/skos/core#prefLabel> \"Secret {run}\"@en ; " +
            $"<http://www.w3.org/2004/02/skos/core#inScheme> <{aliceCollection}> ."),
            "Could not write the collection fixture.");

        using var aliceBody = await ReadAsync(await _api.ClientFor(alice)
            .GetAsync("/api/v1/recommendations?lang=en&limit=50"));
        using var bobBody = await ReadAsync(await _api.ClientFor(bob)
            .GetAsync("/api/v1/recommendations?lang=en&limit=50"));

        var aliceConsidered = aliceBody.RootElement.GetProperty("candidatesConsidered").GetInt32();
        var bobConsidered = bobBody.RootElement.GetProperty("candidatesConsidered").GetInt32();

        // Alice's pool is Bob's plus exactly the one concept she owns. Asserted on the
        // considered count rather than on the returned list: the public taxonomy has
        // outgrown the maximum page size, so whether one particular concept appears in
        // a top-50 now depends on ranking, and a test that silently started measuring
        // rank instead of visibility would still pass while checking nothing.
        Assert.Equal(bobConsidered + 1, aliceConsidered);

        // The isolation assertion proper. The count check above is what makes it
        // meaningful: without it, two empty answers would also pass.
        Assert.DoesNotContain(secretConcept, bobBody.RootElement.GetRawText());
    }

    [SkippableFact]
    public async Task A_users_candidate_pool_is_their_collections_plus_the_public_taxonomy_only()
    {
        Skip.IfNot(await RecommendationApiFactory.FusekiReachableAsync(), "Fuseki is not reachable.");

        var response = await _api.ClientFor(Owner($"pool-{Guid.NewGuid():N}"))
            .GetAsync("/api/v1/recommendations?lang=en&limit=50");
        response.EnsureSuccessStatusCode();

        using var body = await ReadAsync(response);
        var considered = body.RootElement.GetProperty("candidatesConsidered").GetInt32();

        // Compared against what the service itself reports as the public pool, not
        // against a literal. The literal was 20 until P5 expanded the taxonomy to 54,
        // and a test pinned to the size of the data has to be edited every time the
        // data grows -- which trains whoever edits it to update the number without
        // asking why it changed.
        var publicConcepts = await RecommendationApiFactory.PublicConceptCountAsync();

        Assert.True(publicConcepts > 0, "The public taxonomy is not loaded; this test would pass vacuously.");

        // An owner with no collections sees exactly the public taxonomy and nothing
        // else. This number was 289 while the owner parameter was being bound with
        // SetUri instead of SetVariable, which left ?owner free and matched every row
        // in the catalogue.
        Assert.Equal(publicConcepts, considered);
    }

    [SkippableFact]
    public async Task Another_users_profile_is_not_readable_even_with_a_valid_token()
    {
        Skip.IfNot(await RecommendationApiFactory.FusekiReachableAsync(), "Fuseki is not reachable.");

        var run = Guid.NewGuid().ToString("N")[..8];
        var victim = Owner($"victim-{run}");
        var attacker = Owner($"attacker-{run}");
        var vocab = Id.Replace("id/", "vocab#");

        // The victim declares a strong, distinctive interest.
        Skip.IfNot(await RecommendationApiFactory.TryWriteAsync(
            $"{Graph}profile/{victim.AbsoluteUri.Split('/')[^1]}",
            $"<{victim.AbsoluteUri}> <{vocab}hasPreference> <{Id}pref-{run}> ; " +
            $"<{vocab}preferredLanguage> \"ro\" . " +
            $"<{Id}pref-{run}> a <{vocab}TopicPreference> ; " +
            $"<{vocab}preferredTopic> <{Id}topic-trust-and-access> ; " +
            $"<{vocab}preferenceWeight> \"0.95\"^^<http://www.w3.org/2001/XMLSchema#decimal> ."),
            "Could not write the profile fixture.");

        var victimBody = await ReadAsync(await _api.ClientFor(victim)
            .GetAsync("/api/v1/recommendations?lang=en&limit=5"));
        var attackerBody = await ReadAsync(await _api.ClientFor(attacker)
            .GetAsync("/api/v1/recommendations?lang=en&limit=5"));

        // The victim's profile is in effect; the attacker's request is a cold start.
        Assert.False(victimBody.RootElement.GetProperty("coldStart").GetBoolean());
        Assert.True(attackerBody.RootElement.GetProperty("coldStart").GetBoolean());
    }

    // --- ranking over real data -----------------------------------------------

    [SkippableFact]
    public async Task A_user_with_no_history_gets_the_cold_start_strategy_and_still_gets_results()
    {
        Skip.IfNot(await RecommendationApiFactory.FusekiReachableAsync(), "Fuseki is not reachable.");

        var response = await _api.ClientFor(Owner($"cold-{Guid.NewGuid():N}"))
            .GetAsync("/api/v1/recommendations?lang=en&limit=5");
        response.EnsureSuccessStatusCode();

        using var body = await ReadAsync(response);

        Assert.True(body.RootElement.GetProperty("coldStart").GetBoolean());
        Assert.Contains("cold-start", body.RootElement.GetProperty("strategy").GetString());
        // An empty list would also be "honest", and useless. A new user gets the
        // widely-attested concepts, labelled as such.
        Assert.True(body.RootElement.GetProperty("recommendations").GetArrayLength() > 0);
    }

    [SkippableFact]
    public async Task Two_different_declared_profiles_receive_different_recommendations()
    {
        Skip.IfNot(await RecommendationApiFactory.FusekiReachableAsync(), "Fuseki is not reachable.");

        var run = Guid.NewGuid().ToString("N")[..8];
        var vocab = Id.Replace("id/", "vocab#");

        async Task<bool> Declare(Uri owner, string topic, string suffix) =>
            await RecommendationApiFactory.TryWriteAsync(
                $"{Graph}profile/{owner.AbsoluteUri.Split('/')[^1]}",
                $"<{owner.AbsoluteUri}> <{vocab}hasPreference> <{Id}pref-{suffix}> ; " +
                $"<{vocab}preferredLanguage> \"en\" . " +
                $"<{Id}pref-{suffix}> a <{vocab}TopicPreference> ; " +
                $"<{vocab}preferredTopic> <{Id}{topic}> ; " +
                $"<{vocab}preferenceWeight> \"0.9\"^^<http://www.w3.org/2001/XMLSchema#decimal> .");

        var dataPerson = Owner($"data-{run}");
        var languagePerson = Owner($"lang-{run}");

        Skip.IfNot(await Declare(dataPerson, "topic-data-systems", $"d-{run}"), "fixture write failed");
        Skip.IfNot(await Declare(languagePerson, "topic-language-technology", $"l-{run}"), "fixture write failed");

        static async Task<List<string>> TopLabels(HttpResponseMessage response)
        {
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return body.RootElement.GetProperty("recommendations").EnumerateArray()
                .Take(3).Select(r => r.GetProperty("label").GetString()!).ToList();
        }

        var dataTop = await TopLabels(await _api.ClientFor(dataPerson)
            .GetAsync("/api/v1/recommendations?lang=en&limit=3"));
        var languageTop = await TopLabels(await _api.ClientFor(languagePerson)
            .GetAsync("/api/v1/recommendations?lang=en&limit=3"));

        // The personalization gate the plan asks for: same candidates, two profiles,
        // different answers.
        Assert.NotEmpty(dataTop);
        Assert.NotEmpty(languageTop);
        Assert.Empty(dataTop.Intersect(languageTop));
    }

    [SkippableFact]
    public async Task Changing_a_declared_preference_changes_the_ranking()
    {
        Skip.IfNot(await RecommendationApiFactory.FusekiReachableAsync(), "Fuseki is not reachable.");

        var run = Guid.NewGuid().ToString("N")[..8];
        var owner = Owner($"switch-{run}");
        var profileGraph = $"{Graph}profile/{owner.AbsoluteUri.Split('/')[^1]}";
        var vocab = Id.Replace("id/", "vocab#");
        var client = _api.ClientFor(owner);

        async Task<string?> TopLabel()
        {
            using var body = JsonDocument.Parse(await (await client
                .GetAsync("/api/v1/recommendations?lang=en&limit=1")).Content.ReadAsStringAsync());
            var items = body.RootElement.GetProperty("recommendations");
            return items.GetArrayLength() == 0 ? null : items[0].GetProperty("label").GetString();
        }

        Skip.IfNot(await RecommendationApiFactory.TryWriteAsync(profileGraph,
            $"<{owner.AbsoluteUri}> <{vocab}hasPreference> <{Id}pref-a-{run}> . " +
            $"<{Id}pref-a-{run}> a <{vocab}TopicPreference> ; " +
            $"<{vocab}preferredTopic> <{Id}topic-data-systems> ; " +
            $"<{vocab}preferenceWeight> \"0.9\"^^<http://www.w3.org/2001/XMLSchema#decimal> ."),
            "fixture write failed");

        var before = await TopLabel();

        // A second, stronger interest in a different scheme.
        Skip.IfNot(await RecommendationApiFactory.TryWriteAsync(profileGraph,
            $"<{owner.AbsoluteUri}> <{vocab}hasPreference> <{Id}pref-b-{run}> . " +
            $"<{Id}pref-b-{run}> a <{vocab}TopicPreference> ; " +
            $"<{vocab}preferredTopic> <{Id}topic-trust-and-access> ; " +
            $"<{vocab}preferenceWeight> \"1.0\"^^<http://www.w3.org/2001/XMLSchema#decimal> ."),
            "fixture write failed");

        var after = await TopLabel();

        Assert.NotNull(before);
        Assert.NotNull(after);
        Assert.NotEqual(before, after);
    }

    [SkippableFact]
    public async Task A_dismissal_removes_a_concept_from_later_recommendations()
    {
        Skip.IfNot(await RecommendationApiFactory.FusekiReachableAsync(), "Fuseki is not reachable.");

        var run = Guid.NewGuid().ToString("N")[..8];
        var owner = Owner($"dismiss-{run}");
        var profileGraph = $"{Graph}profile/{owner.AbsoluteUri.Split('/')[^1]}";
        var vocab = Id.Replace("id/", "vocab#");
        var client = _api.ClientFor(owner);

        async Task<List<string>> Uris()
        {
            using var body = JsonDocument.Parse(await (await client
                .GetAsync("/api/v1/recommendations?lang=en&limit=50")).Content.ReadAsStringAsync());
            return body.RootElement.GetProperty("recommendations").EnumerateArray()
                .Select(r => r.GetProperty("conceptUri").GetString()!).ToList();
        }

        var before = await Uris();
        Skip.If(before.Count == 0, "No recommendations to dismiss; is the public taxonomy loaded?");
        var target = before[0];

        Skip.IfNot(await RecommendationApiFactory.TryWriteAsync(profileGraph,
            $"<{Id}interaction-{run}> a <{vocab}Interaction> ; " +
            $"<{vocab}interactionActor> <{owner.AbsoluteUri}> ; " +
            $"<{vocab}interactionTarget> <{target}> ; " +
            $"<{vocab}interactionType> <{vocab}DismissedRecommendation> ; " +
            $"<http://www.w3.org/ns/prov#generatedAtTime> " +
            $"\"{DateTime.UtcNow:yyyy-MM-dd'T'HH:mm:ss'Z'}\"^^<http://www.w3.org/2001/XMLSchema#dateTime> ."),
            "fixture write failed");

        var after = await Uris();

        Assert.Contains(target, before);
        Assert.DoesNotContain(target, after);
    }

    [SkippableFact]
    public async Task Every_recommendation_carries_a_score_its_signals_add_up_to()
    {
        Skip.IfNot(await RecommendationApiFactory.FusekiReachableAsync(), "Fuseki is not reachable.");

        var response = await _api.ClientFor(Owner($"explain-{Guid.NewGuid():N}"))
            .GetAsync("/api/v1/recommendations?lang=en&limit=5");
        response.EnsureSuccessStatusCode();

        using var body = await ReadAsync(response);

        foreach (var item in body.RootElement.GetProperty("recommendations").EnumerateArray())
        {
            Assert.InRange(item.GetProperty("score").GetDouble(), 0.0, 1.0);
            Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("why").GetString()));
            Assert.True(item.GetProperty("signals").GetArrayLength() >= 3);
        }
    }

    [SkippableFact]
    public async Task Health_reports_the_store_it_actually_queried()
    {
        Skip.IfNot(await RecommendationApiFactory.FusekiReachableAsync(), "Fuseki is not reachable.");

        var response = await _api.CreateClient().GetAsync("/health");
        response.EnsureSuccessStatusCode();

        using var body = await ReadAsync(response);

        // Reported from a real query, not a ping: a reachable Fuseki with an unloaded
        // dataset would pass a ping and fail every request.
        Assert.Equal("healthy", body.RootElement.GetProperty("status").GetString());
        Assert.True(body.RootElement.GetProperty("tripleStore").GetProperty("publicConcepts").GetInt32() > 0);
    }
}
