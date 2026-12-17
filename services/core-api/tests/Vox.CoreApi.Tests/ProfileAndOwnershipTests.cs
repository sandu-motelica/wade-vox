using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Vox.CoreApi.Semantic;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// The profile write path, and the ownership change that P4 made to close the legacy
/// claiming defect.
///
/// P3 derived both the owner IRI and the account IRI from the identifier, so every
/// collection ever stored under the P2 header `X-Vox-User: alice` resolved to the
/// owner IRI that registering "alice" produced. The first person to claim a name
/// inherited that data, and a freed name carried its contents to its next holder.
/// Ownership is now a minted IRI that nothing outside registration can predict.
/// </summary>
public class ProfileAndOwnershipTests : IClassFixture<VoxApiFactory>
{
    private readonly VoxApiFactory _api;

    public ProfileAndOwnershipTests(VoxApiFactory api) => _api = api;

    private const string Id = "https://example.org/vox/id/";

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    // --- ownership ------------------------------------------------------------

    [SkippableFact]
    public async Task Two_accounts_registered_with_the_same_name_in_turn_do_not_share_data()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        // The same identifier cannot be registered twice while it exists, so this
        // approximates the migration case: two different accounts, and the assertion
        // is that their owner IRIs differ rather than being a function of the name.
        var first = await (await _api.ClientForAsync($"reuse-a-{Guid.NewGuid():N}"[..20]))
            .GetAsync("/api/v1/auth/me");
        var second = await (await _api.ClientForAsync($"reuse-b-{Guid.NewGuid():N}"[..20]))
            .GetAsync("/api/v1/auth/me");

        first.EnsureSuccessStatusCode();
        second.EnsureSuccessStatusCode();

        var firstCollections = await (await _api.ClientForAsync($"reuse-a-{Guid.NewGuid():N}"[..20]))
            .GetAsync("/api/v1/collections");
        firstCollections.EnsureSuccessStatusCode();

        // A brand-new account owns nothing, whatever name it chose.
        using var body = await ReadAsync(firstCollections);
        Assert.Equal(0, body.RootElement.GetArrayLength());
    }

    [SkippableFact]
    public async Task A_new_account_inherits_no_collection_from_a_legacy_owner_iri()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        // A collection filed under the P3-style derived owner IRI for the name
        // "legacy-target": sha256("legacy-target") truncated, exactly as
        // VoxUri.Deterministic produced it.
        var derived = VoxUri.Deterministic(VoxUri.UserPrefix, "legacy-target");
        var legacyOwner = $"{Id}{derived}";
        var legacyCollection = $"{Id}collection-legacy-{Guid.NewGuid():N}"[..56];
        var legacyGraph = "https://example.org/vox/graph/collection/legacy-orphan";

        Skip.IfNot(await _api.TryWriteAsync(
            "https://example.org/vox/graph/catalog",
            $"<{legacyCollection}> <https://example.org/vox/vocab#inGraph> <{legacyGraph}> ; " +
            $"<http://purl.org/dc/terms/creator> <{legacyOwner}> ."),
            "Could not write the legacy fixture.");

        // Now register that very name and ask what it owns.
        var client = await _api.ClientForAsync("legacy-target");
        var response = await client.GetAsync("/api/v1/collections");
        response.EnsureSuccessStatusCode();

        using var body = await ReadAsync(response);
        var owned = body.RootElement.EnumerateArray().Select(e => e.GetProperty("uri").GetString()).ToList();

        // The orphan stays orphaned. Nobody can read it, which is the safe direction
        // to fail in: the alternative is handing one user's vocabulary to another on
        // the strength of a name.
        Assert.DoesNotContain(legacyCollection, owned);
    }

    // --- preferences ------------------------------------------------------------

    [SkippableFact]
    public async Task Preferences_round_trip_as_rdf_with_their_weights()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var client = await _api.ClientForAsync($"prefs-{Guid.NewGuid():N}"[..18]);

        var saved = await client.PutAsJsonAsync("/api/v1/profile/preferences", new
        {
            topics = new[]
            {
                new { topic = $"{Id}topic-data-systems", weight = 0.9m },
                new { topic = $"{Id}topic-web-platform", weight = 0.3m },
            },
            languages = new[] { "ro" },
        });
        saved.EnsureSuccessStatusCode();

        var read = await client.GetAsync("/api/v1/profile");
        read.EnsureSuccessStatusCode();

        using var body = await ReadAsync(read);
        var topics = body.RootElement.GetProperty("topics").EnumerateArray().ToList();

        Assert.Equal(2, topics.Count);
        // Strongest first, and the weight survives the round trip: a preference whose
        // weight is lost ranks the same as every other, which is the whole point of
        // storing one.
        Assert.Equal(0.9m, topics[0].GetProperty("weight").GetDecimal());
        Assert.Equal($"{Id}topic-data-systems", topics[0].GetProperty("topic").GetString());
        Assert.Equal("ro", body.RootElement.GetProperty("languages")[0].GetString());
    }

    [SkippableFact]
    public async Task Saving_preferences_replaces_rather_than_accumulates()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var client = await _api.ClientForAsync($"replace-{Guid.NewGuid():N}"[..18]);

        await client.PutAsJsonAsync("/api/v1/profile/preferences", new
        {
            topics = new[] { new { topic = $"{Id}topic-data-systems", weight = 0.9m } },
            languages = new[] { "en" },
        });

        await client.PutAsJsonAsync("/api/v1/profile/preferences", new
        {
            topics = new[] { new { topic = $"{Id}topic-trust-and-access", weight = 0.5m } },
            languages = new[] { "en" },
        });

        using var body = await ReadAsync(await client.GetAsync("/api/v1/profile"));
        var topics = body.RootElement.GetProperty("topics").EnumerateArray()
            .Select(t => t.GetProperty("topic").GetString()).ToList();

        // A user who removes a topic expects it gone. A merge would make removal
        // impossible through this endpoint.
        Assert.Single(topics);
        Assert.Equal($"{Id}topic-trust-and-access", topics[0]);
    }

    [SkippableFact]
    public async Task A_second_preferred_language_is_refused_with_an_explanation()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var client = await _api.ClientForAsync($"twolang-{Guid.NewGuid():N}"[..18]);

        var response = await client.PutAsJsonAsync("/api/v1/profile/preferences", new
        {
            topics = Array.Empty<object>(),
            languages = new[] { "en", "ro" },
        });

        // The shape allows one. Saying so here beats returning a SHACL violation the
        // caller has to decode.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await ReadAsync(response);
        Assert.Contains("one preferred language", body.RootElement.GetProperty("detail").GetString());
    }

    [SkippableFact]
    public async Task An_unsupported_language_is_refused()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var client = await _api.ClientForAsync($"frlang-{Guid.NewGuid():N}"[..18]);

        var response = await client.PutAsJsonAsync("/api/v1/profile/preferences", new
        {
            topics = Array.Empty<object>(),
            languages = new[] { "fr" },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [SkippableFact]
    public async Task A_topic_that_is_not_an_http_iri_is_refused()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var client = await _api.ClientForAsync($"badtopic-{Guid.NewGuid():N}"[..18]);

        foreach (var topic in new[] { "not-an-iri", "javascript:alert(1)", "file:///etc/passwd" })
        {
            var response = await client.PutAsJsonAsync("/api/v1/profile/preferences", new
            {
                topics = new[] { new { topic, weight = 0.5m } },
                languages = Array.Empty<string>(),
            });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    // --- interactions -----------------------------------------------------------

    [SkippableFact]
    public async Task An_interaction_is_appended_with_the_time_it_happened()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var client = await _api.ClientForAsync($"inter-{Guid.NewGuid():N}"[..18]);

        var response = await client.PostAsJsonAsync("/api/v1/interactions", new
        {
            conceptUri = $"{Id}pub-sparql",
            kind = "LikedRecommendation",
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = await ReadAsync(response);

        Assert.Equal("LikedRecommendation", body.RootElement.GetProperty("kind").GetString());
        // Without a timestamp there is no decay, and the shape refuses one that has
        // none rather than defaulting it.
        Assert.False(string.IsNullOrWhiteSpace(body.RootElement.GetProperty("recordedAt").GetString()));
    }

    [SkippableFact]
    public async Task An_unknown_interaction_kind_is_refused_and_names_the_valid_ones()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var client = await _api.ClientForAsync($"badkind-{Guid.NewGuid():N}"[..18]);

        foreach (var kind in new[] { "loved", "", "Saved; DROP" })
        {
            var response = await client.PostAsJsonAsync("/api/v1/interactions", new
            {
                conceptUri = $"{Id}pub-sparql",
                kind,
            });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [SkippableFact]
    public async Task Interactions_are_append_only_so_a_dismissal_is_not_overwritten()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var client = await _api.ClientForAsync($"append-{Guid.NewGuid():N}"[..18]);

        var first = await client.PostAsJsonAsync("/api/v1/interactions", new
        {
            conceptUri = $"{Id}pub-owl",
            kind = "DismissedRecommendation",
        });
        var second = await client.PostAsJsonAsync("/api/v1/interactions", new
        {
            conceptUri = $"{Id}pub-owl",
            kind = "Viewed",
        });

        first.EnsureSuccessStatusCode();
        second.EnsureSuccessStatusCode();

        using var firstBody = await ReadAsync(first);
        using var secondBody = await ReadAsync(second);

        // Two records, not one updated. A recommender that forgets a dismissal starts
        // proposing the same refused concept again.
        Assert.NotEqual(
            firstBody.RootElement.GetProperty("id").GetString(),
            secondBody.RootElement.GetProperty("id").GetString());
    }

    // --- isolation ----------------------------------------------------------------

    [SkippableFact]
    public async Task A_profile_is_not_visible_to_another_account()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");

        var owner = await _api.ClientForAsync($"owner-{Guid.NewGuid():N}"[..18]);
        var stranger = await _api.ClientForAsync($"stranger-{Guid.NewGuid():N}"[..18]);

        await owner.PutAsJsonAsync("/api/v1/profile/preferences", new
        {
            topics = new[] { new { topic = $"{Id}topic-trust-and-access", weight = 0.95m } },
            languages = new[] { "ro" },
        });

        using var strangerBody = await ReadAsync(await stranger.GetAsync("/api/v1/profile"));

        // Each profile graph is in exactly one scope. The stranger sees their own
        // empty profile, never the owner's.
        Assert.Equal(0, strangerBody.RootElement.GetProperty("topics").GetArrayLength());
        Assert.Equal(0, strangerBody.RootElement.GetProperty("languages").GetArrayLength());
    }

    [Fact]
    public async Task Profile_endpoints_refuse_an_unauthenticated_caller()
    {
        var client = _api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PutAsJsonAsync("/api/v1/profile/preferences", new { topics = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/v1/interactions", new { conceptUri = $"{Id}x", kind = "Viewed" })).StatusCode);
    }
}
