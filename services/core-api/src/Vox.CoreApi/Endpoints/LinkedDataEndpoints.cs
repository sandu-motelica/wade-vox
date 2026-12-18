using Microsoft.AspNetCore.Mvc;
using VDS.RDF;
using Vox.CoreApi.LinkedData;
using Vox.CoreApi.Reasoning;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Security;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Endpoints;

/// <summary>
/// Dereferenceable resources, sharing, and the reasoning report.
///
/// <para>The <c>/id/</c> routes are the only anonymous read surface in the API, and
/// the only ones outside <c>/api/v1</c>. Both facts are deliberate: these URLs are
/// identifiers that appear inside published RDF and are meant to stay valid for as
/// long as the data does, so they carry no API version — a versioned identifier is one
/// that stops resolving when the version changes.</para>
/// </summary>
public static class LinkedDataEndpoints
{
    private static readonly string[] SupportedLanguages = ["en", "ro"];

    public static void MapLinkedDataEndpoints(this WebApplication app)
    {
        // -- dereferenceable resources ---------------------------------------------

        app.MapGet("/id/concept/{id}", async (
            string id, string? format, string? lang, HttpContext http,
            PublicResourceService resources, VoxVocabulary vocabulary,
            CancellationToken ct) =>
        {
            var language = (lang ?? PreferredLanguage(http.Request)).ToLowerInvariant();
            if (!SupportedLanguages.Contains(language))
                return Results.Json(new
                {
                    title = "Unsupported language",
                    detail = $"Supported languages: {string.Join(", ", SupportedLanguages)}.",
                    errors = Array.Empty<object>(),
                }, statusCode: StatusCodes.Status400BadRequest);

            var concept = vocabulary.Id(id);
            var graph = await resources.DescribeAsync(concept, ct);

            // Not published and does not exist give the same answer, so the endpoint
            // cannot be used to enumerate which identifiers are real.
            if (graph is null) return NotPublished();

            // HTML is the default for a browser; an RDF client asks for RDF and gets
            // it at the same URL.
            if (WantsHtml(http.Request, format))
            {
                var resource = resources.ToResource(graph, concept, language);
                if (resource is null) return NotPublished();

                return Results.Text(
                    ResourcePageRenderer.Concept(resource, vocabulary), "text/html", System.Text.Encoding.UTF8);
            }

            return RdfResults.Negotiated(graph, format, http.Request);
        })
        .AllowAnonymous()
        .WithTags("Linked Data")
        .WithSummary("Dereferences a published concept as HTML+RDFa, Turtle, JSON-LD or RDF/XML.");

        // -- sharing ---------------------------------------------------------------

        app.MapGet("/api/v1/collections/{collectionId}/visibility", async (
            string collectionId, RequestUser user, SharingService sharing, CancellationToken ct) =>
        {
            var identity = await user.IdentityAsync(ct);
            if (identity is null) return Results.Unauthorized();

            var state = await sharing.GetAsync(identity.Owner, collectionId, ct);
            return state is null ? Results.NotFound() : Results.Ok(state);
        })
        .WithTags("Linked Data")
        .WithSummary("Whether a collection the caller owns is published.");

        app.MapPut("/api/v1/collections/{collectionId}/visibility", async (
            string collectionId, [FromBody] VisibilityRequest request,
            RequestUser user, SharingService sharing, VoxVocabulary vocabulary, CancellationToken ct) =>
        {
            var identity = await user.IdentityAsync(ct);
            if (identity is null) return Results.Unauthorized();

            if (request.Visibility is not ("public" or "private"))
                return Results.Json(new
                {
                    title = "Invalid visibility",
                    detail = "Visibility must be \"public\" or \"private\".",
                    errors = Array.Empty<object>(),
                }, statusCode: StatusCodes.Status400BadRequest);

            var state = await sharing.SetVisibilityAsync(
                identity.Owner, collectionId, request.Visibility == "public", ct);

            // Null means the caller does not own it, which is reported as 404 rather
            // than 403 for the same reason as above.
            if (state is null) return Results.NotFound();

            return Results.Ok(new PublishedCollection(
                state.Uri,
                state.IsPublic,
                state.PublishedAt,
                // The links are given back so the owner can copy one. They resolve only
                // while the collection is public.
                state.IsPublic ? $"{vocabulary.IdNamespace}{collectionId}" : null));
        })
        .WithTags("Linked Data")
        .WithSummary("Publishes or withdraws a collection the caller owns.");

        // -- reasoning -------------------------------------------------------------

        app.MapGet("/api/v1/collections/{collectionId}/inferences", async (
            string collectionId, RequestUser user, CollectionCatalog catalog,
            InferenceService inference, CancellationToken ct) =>
        {
            var identity = await user.IdentityAsync(ct);
            if (identity is null) return Results.Unauthorized();

            var graph = await catalog.ResolveReadableGraphAsync(identity.Owner, collectionId, ct);
            if (graph is null) return Results.NotFound();

            // A preview rather than a run: this endpoint answers "what would reasoning
            // add", which is the before half of a before/after. Running it is a side
            // effect and belongs on a POST.
            var pending = await inference.PreviewAsync(graph, ct);

            return Results.Ok(new InferenceStatus(
                collectionId,
                inference.Rules.Select(r => new RuleDescription(r.Name, r.Uri.AbsoluteUri,
                    pending.GetValueOrDefault(r.Name))).ToList(),
                pending.Values.Sum()));
        })
        .WithTags("Reasoning")
        .WithSummary("What each inference rule would add to a collection, without writing anything.");

        app.MapPost("/api/v1/collections/{collectionId}/inferences", async (
            string collectionId, RequestUser user, CollectionCatalog catalog,
            InferenceService inference, CancellationToken ct) =>
        {
            var identity = await user.IdentityAsync(ct);
            if (identity is null) return Results.Unauthorized();

            var graph = await catalog.ResolveReadableGraphAsync(identity.Owner, collectionId, ct);
            if (graph is null) return Results.NotFound();

            var report = await inference.MaterializeAsync(graph, ct);

            return Results.Ok(new InferenceResult(
                collectionId, report.TriplesAdded, report.Rounds,
                report.ByRule.Select(kv => new RuleDescription(kv.Key, null, kv.Value)).ToList(),
                report.ElapsedMilliseconds));
        })
        .WithTags("Reasoning")
        .WithSummary("Materializes SKOS entailments into a collection the caller owns.");

        // -- knowledge graph -------------------------------------------------------

        app.MapGet("/api/v1/collections/{collectionId}/graph", async (
            string collectionId, string? concept, string? lang,
            RequestUser user, CollectionCatalog catalog, IRdfStore store,
            VoxVocabulary vocabulary, CancellationToken ct) =>
        {
            var identity = await user.IdentityAsync(ct);
            if (identity is null) return Results.Unauthorized();

            var language = (lang ?? "en").ToLowerInvariant();
            if (!SupportedLanguages.Contains(language))
                return Results.Json(new
                {
                    title = "Unsupported language",
                    detail = $"Supported languages: {string.Join(", ", SupportedLanguages)}.",
                    errors = Array.Empty<object>(),
                }, statusCode: StatusCodes.Status400BadRequest);

            if (string.IsNullOrWhiteSpace(concept))
                return Results.Json(new
                {
                    title = "Missing concept",
                    detail = "Pass ?concept with the IRI of the concept to centre the view on.",
                    errors = Array.Empty<object>(),
                }, statusCode: StatusCodes.Status400BadRequest);

            var graph = await catalog.ResolveReadableGraphAsync(identity.Owner, collectionId, ct);
            if (graph is null) return Results.NotFound();

            var parameters = SparqlParameters.Empty
                .WithUri("concept", new Uri(concept))
                .WithLanguage("lang", language);

            var results = await store.SelectAsync(
                "q20-concept-graph", parameters, GraphScope.Of(graph), ct);

            var edges = results.Results.Select(row => new GraphEdge(
                Source: Text(row, "source"),
                Edge: Text(row, "edge"),
                Target: Text(row, "target"),
                TargetLabel: Text(row, "targetLabel"),
                TargetKind: Text(row, "targetKind"),
                // The view draws an inferred edge differently from an asserted one. A
                // derived link that looks identical to one the user drew is a link
                // nobody can audit.
                Inferred: Text(row, "inferred") is "true")).ToList();

            return Results.Ok(new ConceptGraph(concept, language, edges));
        })
        .WithTags("Knowledge graph")
        .WithSummary("One concept's neighbourhood as nodes and edges, for the graph view.");

        // -- topic catalogue -------------------------------------------------------

        app.MapGet("/api/v1/topics", async (
            string? lang, RequestUser user, CollectionCatalog catalog, IRdfStore store,
            VoxVocabulary vocabulary, CancellationToken ct) =>
        {
            var identity = await user.IdentityAsync(ct);
            if (identity is null) return Results.Unauthorized();

            var language = (lang ?? "en").ToLowerInvariant();
            if (!SupportedLanguages.Contains(language))
                return Results.Json(new
                {
                    title = "Unsupported language",
                    detail = $"Supported languages: {string.Join(", ", SupportedLanguages)}.",
                    errors = Array.Empty<object>(),
                }, statusCode: StatusCodes.Status400BadRequest);

            // The caller's own collections plus the public taxonomy, so a user can
            // declare an interest in their own vocabulary as well as the shared one.
            var owned = await catalog.ScopeForAsync(identity.Owner, ct);
            var scope = GraphScope.Of(owned.Graphs
                .Append(new Uri($"{vocabulary.GraphNamespace}public/taxonomy")));

            var results = await store.SelectAsync(
                "q21-topic-catalogue", SparqlParameters.Empty.WithLanguage("lang", language),
                scope, ct);

            return Results.Ok(results.Results.Select(row => new Topic(
                Uri: Text(row, "topic"),
                Title: Text(row, "label"),
                Description: Text(row, "description"),
                Concepts: int.TryParse(Text(row, "conceptCount"), out var n) ? n : 0)).ToList());
        })
        .WithTags("Knowledge graph")
        .WithSummary("The topics a user can declare an interest in, read from the store.");
    }

    private static string Text(VDS.RDF.Query.ISparqlResult row, string variable) =>
        row.TryGetBoundValue(variable, out var node)
            ? (node is ILiteralNode literal ? literal.Value : node.ToString())
            : string.Empty;

    /// <summary>
    /// Whether this request wants HTML.
    ///
    /// An explicit <c>?format=</c> always wins, because a person debugging a URL has
    /// said what they want. Otherwise HTML is chosen only when the client actually
    /// asked for it — a bare <c>Accept: *&#47;*</c>, which is what curl sends, gets RDF,
    /// since a client that expresses no preference at this URL is far more likely to
    /// be a data client than a browser.
    /// </summary>
    private static bool WantsHtml(HttpRequest request, string? format)
    {
        if (!string.IsNullOrWhiteSpace(format))
            return format.Equals("html", StringComparison.OrdinalIgnoreCase);

        var accept = request.GetTypedHeaders().Accept;
        if (accept is null || accept.Count == 0) return false;

        foreach (var entry in accept.Where(a => a.Quality is null or > 0)
                     .OrderByDescending(a => a.Quality ?? 1.0))
        {
            var value = entry.MediaType.Value;
            if (value is null) continue;
            if (value.Equals("text/html", StringComparison.OrdinalIgnoreCase)) return true;
            if (value.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase)) return true;

            // An RDF type ranked above HTML means an RDF client; stop looking.
            if (value.Contains("turtle", StringComparison.OrdinalIgnoreCase) ||
                value.Contains("ld+json", StringComparison.OrdinalIgnoreCase) ||
                value.Contains("rdf+xml", StringComparison.OrdinalIgnoreCase) ||
                value.Contains("n-triples", StringComparison.OrdinalIgnoreCase)) return false;
        }

        return false;
    }

    /// <summary>
    /// The first supported language from Accept-Language, or English.
    ///
    /// Parsed leniently on purpose: a header this endpoint cannot understand should
    /// produce an English page, not a 400. The explicit <c>?lang=</c> parameter is the
    /// one that validates strictly, because there the caller named a language.
    /// </summary>
    private static string PreferredLanguage(HttpRequest request)
    {
        var header = request.Headers.AcceptLanguage.ToString();
        if (string.IsNullOrWhiteSpace(header)) return "en";

        foreach (var part in header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var tag = part.Split(';')[0].Trim();
            var primary = tag.Split('-')[0].ToLowerInvariant();
            if (SupportedLanguages.Contains(primary)) return primary;
        }

        return "en";
    }

    private static IResult NotPublished() => Results.Json(new
    {
        title = "Not found",
        detail = "No published resource with this identifier.",
        errors = Array.Empty<object>(),
    }, statusCode: StatusCodes.Status404NotFound);
}

/// <summary>Request to publish or withdraw.</summary>
public sealed record VisibilityRequest(string Visibility);

/// <summary>One edge of the knowledge-graph view.</summary>
public sealed record GraphEdge(
    string Source, string Edge, string Target, string TargetLabel, string TargetKind, bool Inferred);

public sealed record ConceptGraph(string Concept, string Language, IReadOnlyList<GraphEdge> Edges);

/// <summary>A declarable topic, read from the store rather than hard-coded in the client.</summary>
public sealed record Topic(string Uri, string Title, string Description, int Concepts);

/// <summary>The state of a collection's publication, with its public link.</summary>
public sealed record PublishedCollection(
    string Uri, bool IsPublic, DateTimeOffset? PublishedAt, string? PublicUrl);

/// <summary>One rule and how many triples it would add, or did.</summary>
public sealed record RuleDescription(string Name, string? Uri, int Triples);

/// <summary>What reasoning would do to a collection.</summary>
public sealed record InferenceStatus(string Collection, IReadOnlyList<RuleDescription> Rules, int PendingTotal);

/// <summary>What reasoning did to a collection.</summary>
public sealed record InferenceResult(
    string Collection, int TriplesAdded, int Rounds,
    IReadOnlyList<RuleDescription> ByRule, int ElapsedMilliseconds);
