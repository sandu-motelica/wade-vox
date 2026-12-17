using Vox.RecommendationApi.Configuration;
using Vox.RecommendationApi.Recommendation;
using Vox.RecommendationApi.Security;

namespace Vox.RecommendationApi.Endpoints;

public static class RecommendationEndpoints
{
    private static readonly HashSet<string> SupportedLanguages =
        new(StringComparer.OrdinalIgnoreCase) { "en", "ro" };

    public static void MapRecommendationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/recommendations", async (
            string? lang, int? limit,
            RecommendationService service, RequestOwner requestOwner, CancellationToken ct) =>
        {
            var owner = requestOwner.Current;
            if (owner is null) return Unauthenticated();

            var language = lang ?? "en";
            if (!SupportedLanguages.Contains(language))
            {
                return Results.Problem(
                    title: "Unsupported language",
                    detail: $"Labels are held in {string.Join(" and ", SupportedLanguages.Order())}. Asked for '{language}'.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            try
            {
                var result = await service.RecommendAsync(owner, language.ToLowerInvariant(), limit, ct);
                return Results.Ok(result);
            }
            catch (HttpRequestException error)
            {
                // The triple store is unreachable. 503 and not 500: nothing is wrong
                // with the request, and a client that retries later is doing the right
                // thing. Returning an empty list instead would be a lie -- "no
                // recommendations" and "cannot tell" are different answers.
                return Results.Problem(
                    title: "Triple store unavailable",
                    detail: $"Could not reach the RDF store: {error.Message}",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return Results.Problem(
                    title: "Triple store timed out",
                    detail: "The RDF store did not answer within the configured timeout.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        })
        .WithName("GetRecommendations")
        .WithSummary("Ranked, explained recommendations for the authenticated caller.");

        app.MapGet("/api/v1/recommendations/method", (RecommendationOptions options) =>
            Results.Ok(new
            {
                weights = new
                {
                    content = options.Ranking.ContentWeight,
                    profile = options.Ranking.ProfileWeight,
                    behaviour = options.Ranking.BehaviourWeight,
                },
                behaviourHalfLifeDays = options.Ranking.BehaviourHalfLifeDays,
                interactionWeights = new
                {
                    saved = BehaviourWeights.Saved,
                    likedRecommendation = BehaviourWeights.Liked,
                    acceptedMapping = BehaviourWeights.Accepted,
                    viewed = BehaviourWeights.Viewed,
                    dismissedRecommendation = BehaviourWeights.Dismissed,
                },
                basis = "Durao & Dolog (2012), A Personalized Tag-Based Recommendation in Social Web Systems, arXiv:1203.0332",
                adaptation = "docs/architecture/recommendation-method.md",
            }))
        .WithName("GetRecommendationMethod")
        .WithSummary("The weights and the paper this ranking adapts. Public, so a score can be checked.")
        .AllowAnonymous();
    }

    /// <summary>
    /// Mirrors <see cref="BehaviourScorer.TypeWeight"/> for the method endpoint.
    /// Pinned to those values by a test, so the published figures cannot drift away
    /// from the ones the ranking actually uses.
    /// </summary>
    internal static class BehaviourWeights
    {
        public const double Saved = 1.0;
        public const double Liked = 0.9;
        public const double Accepted = 0.8;
        public const double Viewed = 0.3;
        public const double Dismissed = 0.0;
    }

    private static IResult Unauthenticated() => Results.Problem(
        title: "Not authenticated",
        detail: "Send a bearer token issued by the Core API: POST /api/v1/auth/login.",
        statusCode: StatusCodes.Status401Unauthorized);
}
