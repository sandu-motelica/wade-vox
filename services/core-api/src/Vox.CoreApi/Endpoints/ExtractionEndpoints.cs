using Microsoft.AspNetCore.Mvc;
using Vox.CoreApi.Extraction;
using Vox.CoreApi.Security;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Endpoints;

/// <summary>
/// Extraction endpoints: the path a captured page takes from the extension to RDF.
///
/// Two steps, deliberately: <c>/extract</c> analyses and returns a proposal without
/// storing anything, and <c>/collections/{id}/terms</c> stores the subset the user
/// kept. Nothing a page contains enters the vocabulary without a person choosing it.
/// </summary>
public static class ExtractionEndpoints
{
    public static void MapExtractionEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/extract", async (
            [FromBody] ExtractionRequest request,
            ExtractionService extraction,
            RequestUser requestUser,
            CancellationToken ct) =>
        {
            if (requestUser.Current is null) return EndpointResults.Unauthenticated();

            if (request.Validate() is { } problem)
                return EndpointResults.BadRequest("Invalid capture", problem);

            try
            {
                return Results.Ok(await extraction.AnalyseAsync(request, ct));
            }
            catch (NlpUnavailableException exception)
            {
                // The NLP service being down is reported as such. Returning an empty
                // term list would look like "this page has no terms", which is a
                // different and much more misleading statement.
                return Results.Json(new Models.ValidationProblem(
                    "Analysis unavailable", exception.Message, Array.Empty<object>(),
                    Models.ErrorCodes.AnalysisUnavailable),
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        })
        .WithName("ExtractTerms")
        .WithSummary("Analyses captured HTML and proposes terms. Stores nothing.");

        app.MapPost("/api/v1/collections/{collectionId}/terms", async (
            string collectionId,
            [FromBody] SaveTermsRequest request,
            ExtractionService extraction,
            VoxVocabulary vocabulary,
            RequestUser requestUser,
            CancellationToken ct) =>
        {
            if (requestUser.Current is null) return EndpointResults.Unauthenticated();

            var graph = await requestUser.ReadableCollectionGraphAsync(collectionId, ct);
            if (graph is null) return EndpointResults.CollectionNotVisible(collectionId);

            if (request.Validate() is { } problem)
                return EndpointResults.BadRequest("Invalid save request", problem);

            var result = await extraction.SaveAsync(
                vocabulary.Id(collectionId), graph, request, ct);

            return Results.Created($"/api/v1/collections/{collectionId}/terms", result);
        })
        .WithName("SaveExtractedTerms")
        .WithSummary("Writes the terms the user kept into their collection, with provenance.");
    }
}
