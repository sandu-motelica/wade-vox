using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Vox.CoreApi.Profiles;
using Vox.CoreApi.Security;

namespace Vox.CoreApi.Endpoints;

/// <summary>
/// Stated preferences and recorded behaviour: everything the recommender learns from.
///
/// These are writes, so they live here rather than in the recommendation service.
/// The Core API stays the only writer to the triple store, which means the service
/// that *uses* this evidence cannot also produce it.
/// </summary>
public static class ProfileEndpoints
{
    public static void MapProfileEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/profile", async (
            ProfileStore profiles, RequestUser requestUser, CancellationToken ct) =>
        {
            var identity = await requestUser.IdentityAsync(ct);
            if (identity is null) return EndpointResults.Unauthenticated();

            return Results.Ok(await profiles.ReadAsync(identity.Owner, ct));
        })
        .WithName("GetProfile")
        .WithSummary("The caller's stated preferences. Empty is a normal answer, not an error.");

        app.MapPut("/api/v1/profile/preferences", async (
            [FromBody] PreferencesRequest request,
            ProfileStore profiles, RequestUser requestUser, CancellationToken ct) =>
        {
            var identity = await requestUser.IdentityAsync(ct);
            if (identity is null) return EndpointResults.Unauthenticated();

            // At most one, because the shape allows one. Rejecting a second here gives
            // a clear 400 instead of a SHACL violation the caller has to decode.
            var languages = request.Languages ?? [];
            if (languages.Count > 1)
            {
                return EndpointResults.BadRequest(
                    "Too many languages",
                    "A profile carries one preferred language: it selects which labels are shown.");
            }

            var unsupported = languages
                .Where(tag => !Rdf.LanguageTags.IsSupported(tag))
                .ToList();

            if (unsupported.Count > 0)
            {
                return EndpointResults.BadRequest(
                    "Unsupported language",
                    $"VoX holds labels in {string.Join(" and ", Rdf.LanguageTags.Supported)}. " +
                    $"Not supported: {string.Join(", ", unsupported)}.");
            }

            try
            {
                var topics = (request.Topics ?? [])
                    .Select(t => new TopicPreference(t.Topic, t.Weight ?? 1.0m))
                    .ToList();

                var saved = await profiles.SavePreferencesAsync(
                    identity.Owner, new ProfileRecord(topics, languages), ct);

                return Results.Ok(saved);
            }
            catch (ArgumentException error)
            {
                return EndpointResults.BadRequest("Unusable topic", error.Message);
            }
        })
        .WithName("SavePreferences")
        .WithSummary("Replaces the caller's preferences. A replace, so removing a topic removes it.");

        app.MapPost("/api/v1/interactions", async (
            [FromBody] InteractionRequest request,
            ProfileStore profiles, RequestUser requestUser, CancellationToken ct) =>
        {
            var identity = await requestUser.IdentityAsync(ct);
            if (identity is null) return EndpointResults.Unauthenticated();

            if (!Enum.TryParse<InteractionKind>(request.Kind, ignoreCase: true, out var kind))
            {
                return EndpointResults.BadRequest(
                    "Unknown interaction",
                    "kind must be one of: viewed, saved, acceptedMapping, rejectedMapping, " +
                    "likedRecommendation, dismissedRecommendation.");
            }

            if (!Uri.TryCreate(request.ConceptUri, UriKind.Absolute, out var concept)
                || (concept.Scheme != Uri.UriSchemeHttp && concept.Scheme != Uri.UriSchemeHttps))
            {
                return EndpointResults.BadRequest(
                    "Unusable concept", "conceptUri must be an absolute http(s) IRI.");
            }

            var recorded = await profiles.RecordAsync(identity.Owner, concept, kind, ct);
            return Results.Created($"/api/v1/interactions/{Uri.EscapeDataString(recorded.Id)}", recorded);
        })
        .WithName("RecordInteraction")
        .WithSummary("Appends one interaction. Append-only: a dismissal is kept, not deleted.");
    }
}

/// <summary>
/// A preference carries a weight, so "very interested" and "mildly curious" do not
/// rank alike. Omitting it means full strength, which is what a plain checkbox means.
/// </summary>
public sealed record TopicPreferenceRequest(string Topic, decimal? Weight);

public sealed record PreferencesRequest(
    IReadOnlyList<TopicPreferenceRequest>? Topics,
    IReadOnlyList<string>? Languages);

public sealed record InteractionRequest(string ConceptUri, string Kind);
