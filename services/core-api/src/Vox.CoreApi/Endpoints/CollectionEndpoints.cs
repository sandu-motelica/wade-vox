using Microsoft.AspNetCore.Mvc;
using VDS.RDF;
using VDS.RDF.Writing;
using Vox.CoreApi.Models;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Security;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Endpoints;

/// <summary>
/// Collection endpoints.
///
/// Every read here follows the same three steps: identify the caller, resolve the one
/// graph they are allowed to read for this collection, and run the query scoped to
/// it. A caller who is not the owner gets 404 -- the same answer as for a collection
/// that does not exist.
/// </summary>
public static class CollectionEndpoints
{
    public static void MapCollectionEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/collections", async (
            [FromBody] CreateCollectionRequest request,
            VocabularyWriteService writer,
            RequestUser requestUser,
            CancellationToken ct) =>
        {
            var identity = await requestUser.IdentityAsync(ct);
            if (identity is null) return EndpointResults.Unauthenticated();

            var created = await writer.CreateCollectionAsync(request, identity.Owner, ct);
            return Results.Created($"/api/v1/collections/{created.Id}", created);
        })
        .WithName("CreateCollection")
        .WithSummary("Creates a collection as a SKOS concept scheme in its own named graph.");

        app.MapGet("/api/v1/collections", async (
            RequestUser requestUser, CollectionCatalog catalog, CancellationToken ct) =>
        {
            var identity = await requestUser.IdentityAsync(ct);
            if (identity is null) return EndpointResults.Unauthenticated();

            return Results.Ok(await catalog.ListForAsync(identity.Owner, ct));
        })
        .WithName("ListCollections")
        .WithSummary("The collections the caller owns. Resolved from the catalog graph alone.");

        app.MapPost("/api/v1/collections/{collectionId}/concepts", async (
            string collectionId,
            [FromBody] CreateConceptRequest request,
            VocabularyWriteService writer,
            RequestUser requestUser,
            CancellationToken ct) =>
        {
            if (requestUser.Current is null) return EndpointResults.Unauthenticated();

            // Writing requires the same visibility as reading: a caller who cannot
            // see a collection cannot add to it.
            if (await requestUser.ReadableCollectionGraphAsync(collectionId, ct) is null)
                return EndpointResults.CollectionNotVisible(collectionId);

            if (request.PrefLabels.Count == 0)
                return EndpointResults.BadRequest("Invalid request", "At least one prefLabel is required.");

            var created = await writer.CreateConceptAsync(collectionId, request, ct);
            return Results.Created($"/api/v1/terms/{created.Id}", created);
        })
        .WithName("CreateConcept")
        .WithSummary("Adds a SKOS concept to a collection, after SHACL validation.");

        app.MapGet("/api/v1/collections/{collectionId}/terms", async (
            string collectionId, string? lang,
            IRdfStore store, VoxVocabulary vocabulary, RequestUser requestUser, CancellationToken ct) =>
        {
            var language = lang ?? "en";
            if (!LanguageTags.IsSupported(language)) return EndpointResults.UnsupportedLanguage();

            var scope = await ScopeFor(requestUser, collectionId, ct);
            if (scope is null) return EndpointResults.CollectionNotVisible(collectionId);

            var parameters = SparqlParameters.Empty
                .WithUri("scheme", vocabulary.Id(collectionId))
                .WithLanguage("lang", language);

            var results = await store.SelectAsync("q01-collection-terms", parameters, scope, ct);

            return Results.Ok(results.Results.Select(row => new TermRow(
                ConceptUri: row["concept"].ToString(),
                Label: Literal(row, "label"),
                LabelLanguage: row["label"] is ILiteralNode literal ? literal.Language : "",
                UsedFallback: Literal(row, "fallback") is "true",
                Mentions: int.TryParse(Literal(row, "mentions"), out var mentions) ? mentions : 0)).ToList());
        })
        .WithName("GetCollectionTerms")
        .WithSummary("Terms of a collection, labelled in the requested language with explicit fallback.");

        app.MapGet("/api/v1/collections/{collectionId}/unmapped", async (
            string collectionId, string? lang,
            IRdfStore store, VoxVocabulary vocabulary, RequestUser requestUser, CancellationToken ct) =>
        {
            var language = lang ?? "en";
            if (!LanguageTags.IsSupported(language)) return EndpointResults.UnsupportedLanguage();

            var scope = await ScopeFor(requestUser, collectionId, ct);
            if (scope is null) return EndpointResults.CollectionNotVisible(collectionId);

            var parameters = SparqlParameters.Empty
                .WithUri("scheme", vocabulary.Id(collectionId))
                .WithLanguage("lang", language);

            var results = await store.SelectAsync("q03-unmapped-concepts", parameters, scope, ct);

            return Results.Ok(results.Results.Select(row => new UnmappedConceptRow(
                row["concept"].ToString(),
                Literal(row, "label"),
                int.TryParse(Literal(row, "pendingCandidates"), out var n) ? n : 0)).ToList());
        })
        .WithName("GetUnmappedConcepts")
        .WithSummary("Concepts with no confirmed or manual mapping: the review queue.");

        app.MapGet("/api/v1/collections/{collectionId}/translation-gaps", async (
            string collectionId, IRdfStore store, VoxVocabulary vocabulary,
            RequestUser requestUser, CancellationToken ct) =>
        {
            var scope = await ScopeFor(requestUser, collectionId, ct);
            if (scope is null) return EndpointResults.CollectionNotVisible(collectionId);

            var parameters = SparqlParameters.Empty.WithUri("scheme", vocabulary.Id(collectionId));
            var results = await store.SelectAsync("q08-translation-gaps", parameters, scope, ct);

            return Results.Ok(results.Results.Select(row => new TranslationGapRow(
                row["concept"].ToString(),
                row.TryGetBoundValue("enLabel", out var en) ? Value(en) : null,
                row.TryGetBoundValue("roLabel", out var ro) ? Value(ro) : null,
                Literal(row, "hasEn") is "true",
                Literal(row, "hasRo") is "true",
                Literal(row, "missingLanguage"))).ToList());
        })
        .WithName("GetTranslationGaps")
        .WithSummary("Multilingual coverage of a collection, including concepts missing a label.");

        app.MapGet("/api/v1/collections/{collectionId}/provenance", async (
            string collectionId, IRdfStore store, VoxVocabulary vocabulary,
            RequestUser requestUser, CancellationToken ct) =>
        {
            var scope = await ScopeFor(requestUser, collectionId, ct);
            if (scope is null) return EndpointResults.CollectionNotVisible(collectionId);

            var parameters = SparqlParameters.Empty.WithUri("scheme", vocabulary.Id(collectionId));
            var results = await store.SelectAsync("q09-external-provenance", parameters, scope, ct);

            return Results.Ok(results.Results.Select(row => new ProvenanceRow(
                row["concept"].ToString(),
                Literal(row, "conceptLabel"),
                row["target"].ToString(),
                row.TryGetBoundValue("sourceLabel", out var sl) ? Value(sl) : null,
                row.TryGetBoundValue("sourceLicense", out var lic) ? lic.ToString() : null,
                row["status"].ToString(),
                row.TryGetBoundValue("score", out var sc) && decimal.TryParse(Value(sc),
                    System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var score) ? score : null,
                Literal(row, "method"),
                row.TryGetBoundValue("explanation", out var ex) ? Value(ex) : null,
                DateTimeOffset.TryParse(Literal(row, "generatedAt"), out var at) ? at : default,
                row.TryGetBoundValue("skosRelation", out var rel) ? rel.ToString() : null)).ToList());
        })
        .WithName("GetProvenance")
        .WithSummary("External mappings of a collection with their full provenance trail.");

        app.MapGet("/api/v1/collections/{collectionId}/export", async (
            string collectionId, string? format, HttpContext http, IRdfStore store,
            VoxVocabulary vocabulary, RequestUser requestUser, CancellationToken ct) =>
        {
            var scope = await ScopeFor(requestUser, collectionId, ct);
            if (scope is null) return EndpointResults.CollectionNotVisible(collectionId);

            var parameters = SparqlParameters.Empty.WithUri("scheme", vocabulary.Id(collectionId));
            var graph = await store.ConstructAsync("q10-export-collection", parameters, scope, ct);

            return RdfResults.Negotiated(graph, format, http.Request);
        })
        .WithName("ExportCollection")
        .WithSummary("CONSTRUCT export of a collection as Turtle, JSON-LD, N-Triples or RDF/XML.");
    }

    /// <summary>
    /// The scope for one collection, or null when the caller may not read it.
    /// Returning null rather than an empty scope keeps "forbidden" distinct from
    /// "empty result" inside the code, while both look the same from outside.
    /// </summary>
    private static async Task<GraphScope?> ScopeFor(
        RequestUser requestUser, string collectionId, CancellationToken ct)
    {
        if (requestUser.Current is null) return null;
        var graph = await requestUser.ReadableCollectionGraphAsync(collectionId, ct);
        return graph is null ? null : GraphScope.Of(graph);
    }

    internal static string Literal(VDS.RDF.Query.ISparqlResult row, string variable) =>
        row.TryGetBoundValue(variable, out var node) ? Value(node) : string.Empty;

    internal static string Value(INode node) =>
        node is ILiteralNode literal ? literal.Value : node.ToString();
}
