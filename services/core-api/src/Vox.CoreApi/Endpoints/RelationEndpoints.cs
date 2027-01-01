using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Vox.CoreApi.Linking;
using Vox.CoreApi.Models;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Security;

namespace Vox.CoreApi.Endpoints;

/// <summary>Relations between the terms of a collection, and the suggestions for them.</summary>
public static class RelationEndpoints
{
    public static void MapRelationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/collections/{collectionId}/relation-suggestions", async (
            string collectionId, string? lang, string? source,
            RelationService relations, RequestUser requestUser, CancellationToken ct) =>
        {
            var language = lang ?? "en";
            if (!LanguageTags.IsSupported(language)) return EndpointResults.UnsupportedLanguage();
            if (source is not (null or RelationService.TaxonomySource or RelationService.WikidataSource))
                return EndpointResults.BadRequest("Unknown source",
                    "source must be one of: taxonomy, wikidata.", ErrorCodes.UnknownSource);

            var graph = await requestUser.ReadableCollectionGraphAsync(collectionId, ct);
            if (graph is null) return EndpointResults.CollectionNotVisible(collectionId);

            // One source per request: Wikidata is an outside service, and a slow answer from it
            // must not hold back the suggestions that are already here.
            var suggestions = source == RelationService.WikidataSource
                ? await relations.SuggestFromWikidataAsync(collectionId, graph, language, ct)
                : await relations.SuggestAsync(collectionId, graph, language, ct);
            return Results.Ok(new { available = suggestions is not null, suggestions = suggestions ?? [] });
        })
        .WithName("GetRelationSuggestions")
        .WithSummary("Relations the public taxonomy or Wikidata states between terms already in the collection.");

        app.MapPost("/api/v1/collections/{collectionId}/relations", async (
            string collectionId, [FromBody] RelationDecisionRequest request,
            RelationService relations, RequestUser requestUser, CancellationToken ct) =>
        {
            var identity = await requestUser.IdentityAsync(ct);
            if (identity is null) return EndpointResults.Unauthenticated();

            var graph = await requestUser.ReadableCollectionGraphAsync(collectionId, ct);
            if (graph is null) return EndpointResults.CollectionNotVisible(collectionId);

            switch (request.Status)
            {
                case "accepted":
                    var outcome = await relations.AcceptAsync(
                        collectionId, graph, request.Relations, identity.Owner, ct);
                    return outcome is { Stored: 0, Conflicts: > 0 }
                        ? EndpointResults.Conflict("Relation conflict",
                            "The relation contradicts the collection's existing hierarchy.",
                            ErrorCodes.RelationConflict)
                        : Results.Ok(outcome);

                case "rejected":
                    await relations.RejectAsync(collectionId, graph, request.Relations, identity.Owner, ct);
                    return Results.Ok(new RelationOutcome(0, 0));

                default:
                    return EndpointResults.BadRequest("Unknown decision",
                        "status must be one of: accepted, rejected.", ErrorCodes.UnknownDecision);
            }
        })
        .WithName("DecideRelations")
        .WithSummary("Adds relations between terms of the collection, or refuses suggested ones.");

        app.MapDelete("/api/v1/collections/{collectionId}/relations", async (
            string collectionId, string subject, string relation, [FromQuery(Name = "object")] string target,
            RelationService relations, RequestUser requestUser, CancellationToken ct) =>
        {
            var graph = await requestUser.ReadableCollectionGraphAsync(collectionId, ct);
            if (graph is null) return EndpointResults.CollectionNotVisible(collectionId);

            var removed = await relations.RemoveAsync(
                collectionId, graph, new RelationInput(subject, relation, target), ct);
            return removed ? Results.Ok(new { removed }) : EndpointResults.RelationNotFound();
        })
        .WithName("DeleteRelation")
        .WithSummary("Removes a relation, given from either side.");
    }
}

public sealed record RelationDecisionRequest(
    [property: Required] string Status,
    [property: Required, MinLength(1), MaxLength(200)] IReadOnlyList<RelationInput> Relations);
