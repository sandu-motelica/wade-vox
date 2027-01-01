using Microsoft.AspNetCore.Mvc;
using VDS.RDF;
using VDS.RDF.Writing;
using Vox.CoreApi.Linking;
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

            if (string.IsNullOrWhiteSpace(request.TitleEn) && string.IsNullOrWhiteSpace(request.TitleRo))
                return EndpointResults.BadRequest("Invalid request", "titleEn or titleRo is required.");

            var created = await writer.CreateCollectionAsync(request, identity.Owner, ct);
            return Results.Created($"/api/v1/collections/{created.Id}", created);
        })
        .WithName("CreateCollection")
        .WithSummary("Creates a collection as a SKOS concept scheme in its own named graph.");

        app.MapGet("/api/v1/collections", async (
            RequestUser requestUser, CollectionCatalog catalog, IRdfStore store,
            CancellationToken ct) =>
        {
            var identity = await requestUser.IdentityAsync(ct);
            if (identity is null) return EndpointResults.Unauthenticated();

            var owned = await catalog.ListForAsync(identity.Owner, ct);
            if (owned.Count == 0) return Results.Ok(Array.Empty<CollectionListItem>());

            // The catalog knows ownership, not content, so the titles come from the
            // collections' own graphs in a second scoped query. Without it the list
            // showed each collection as its opaque local name, which is the one thing
            // about a collection its owner never chose.
            var titles = await TitlesAsync(store, catalog, identity.Owner, ct);

            return Results.Ok(owned.Select(entry => new CollectionListItem(
                entry.Uri,
                entry.Graph,
                entry.Created,
                titles.TryGetValue(entry.Uri, out var found) ? found.English : null,
                titles.TryGetValue(entry.Uri, out var same) ? same.Romanian : null)).ToList());
        })
        .WithName("ListCollections")
        .WithSummary("The collections the caller owns, with their titles.");

        app.MapDelete("/api/v1/collections/{collectionId}", async (
            string collectionId, IRdfStore store, VoxVocabulary vocabulary, CollectionCatalog catalog,
            RequestUser requestUser, CancellationToken ct) =>
        {
            var graph = await requestUser.ReadableCollectionGraphAsync(collectionId, ct);
            if (graph is null) return EndpointResults.CollectionNotVisible(collectionId);

            await store.DeleteCollectionAsync(vocabulary.Id(collectionId), graph, catalog.CatalogGraph, ct);
            return Results.NoContent();
        })
        .WithName("DeleteCollection")
        .WithSummary("Deletes a collection with its terms and withdraws its public page.");

        app.MapPost("/api/v1/collections/{collectionId}/concepts", async (
            string collectionId,
            [FromBody] CreateConceptRequest request,
            VocabularyWriteService writer,
            RequestUser requestUser,
            CancellationToken ct) =>
        {
            var identity = await requestUser.IdentityAsync(ct);
            if (identity is null) return EndpointResults.Unauthenticated();

            // Writing requires the same visibility as reading: a caller who cannot
            // see a collection cannot add to it.
            if (await requestUser.ReadableCollectionGraphAsync(collectionId, ct) is null)
                return EndpointResults.CollectionNotVisible(collectionId);

            if (request.PrefLabels.Count == 0)
                return EndpointResults.BadRequest("Invalid request", "At least one prefLabel is required.");

            // The owner IRI travels with the write so a hand-asserted relation can be
            // attributed, which is what lets retraction tell it from a derived one.
            var created = await writer.CreateConceptAsync(
                collectionId, request, identity.Owner, ct);
            return Results.Created($"/api/v1/terms/{created.Id}", created);
        })
        .WithName("CreateConcept")
        .WithSummary("Adds a SKOS concept to a collection, after SHACL validation.");

        app.MapPost("/api/v1/collections/{collectionId}/public-concepts", async (
            string collectionId,
            [FromBody] AddPublicConceptRequest request,
            PublicConceptService publicConcepts,
            RequestUser requestUser,
            CancellationToken ct) =>
        {
            var identity = await requestUser.IdentityAsync(ct);
            if (identity is null) return EndpointResults.Unauthenticated();

            if (await requestUser.ReadableCollectionGraphAsync(collectionId, ct) is null)
                return EndpointResults.CollectionNotVisible(collectionId);

            if (!Uri.TryCreate(request.ConceptUri, UriKind.Absolute, out var concept))
                return EndpointResults.BadRequest("Invalid request", "conceptUri must be an absolute IRI.");

            var created = await publicConcepts.AddToCollectionAsync(collectionId, concept, identity.Owner, ct);
            return created is null
                ? EndpointResults.PublicConceptNotFound(request.ConceptUri)
                : Results.Created($"/api/v1/terms/{created.Id}", created);
        })
        .WithName("AddPublicConcept")
        .WithSummary("Copies a concept of the public taxonomy into a collection.");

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
    /// <summary>
    /// The English and Romanian titles of every collection in the caller's scope,
    /// keyed by collection IRI.
    ///
    /// One query for the whole list rather than one per collection: the scope already
    /// names exactly the graphs the caller may read, so asking all of them at once
    /// costs one round trip and reaches no further than asking them one at a time.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, (string? English, string? Romanian)>>
        TitlesAsync(IRdfStore store, CollectionCatalog catalog, Uri owner, CancellationToken ct)
    {
        var scope = await catalog.ScopeForAsync(owner, ct);
        if (scope.IsEmpty)
            return new Dictionary<string, (string?, string?)>(StringComparer.Ordinal);

        var results = await store.SelectAsync(
            "q26-owned-collection-titles", SparqlParameters.Empty, scope, ct);

        var titles = new Dictionary<string, (string? English, string? Romanian)>(
            StringComparer.Ordinal);

        foreach (var row in results.Results)
        {
            if (!row.TryGetBoundValue("collection", out var c) || c is not IUriNode collection ||
                !row.TryGetBoundValue("title", out var t) || t is not ILiteralNode title)
            {
                continue;
            }

            var key = collection.Uri.AbsoluteUri;
            titles.TryGetValue(key, out var current);

            titles[key] = title.Language switch
            {
                "ro" => (current.English, title.Value),
                // An untagged title is treated as the English one rather than dropped.
                // The model asks for both languages and SHACL enforces it, but a graph
                // loaded from a seed file by hand need not have obeyed.
                _ => (title.Value, current.Romanian),
            };
        }

        return titles;
    }

}

/// <summary>
/// One row of the collection list: what the catalog knows about a collection, plus
/// the titles its owner gave it.
/// </summary>
public sealed record CollectionListItem(
    string Uri, string Graph, string? Created, string? TitleEn, string? TitleRo);
