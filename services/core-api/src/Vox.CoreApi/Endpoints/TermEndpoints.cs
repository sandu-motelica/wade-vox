using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using VDS.RDF;
using VDS.RDF.Query;
using Vox.CoreApi.Linking;
using Vox.CoreApi.Models;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Reasoning;
using Vox.CoreApi.Security;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Endpoints;

/// <summary>
/// Managing the terms of a collection: search, filter, edit, delete, and record a
/// decision about an external mapping.
///
/// Every one of these resolves the collection through <see cref="RequestUser"/>
/// first. That is not a formality: the collection id arrives in the path, so a caller
/// can name any collection they like, and the only thing standing between that and
/// another user's data is that the resolution returns null for a graph they do not
/// own. A "not yours" is reported as 404, identical to "does not exist", so the API
/// does not confirm which collections other people have.
/// </summary>
public static class TermEndpoints
{
    private static readonly string[] Statuses = ["any", "mapped", "unmapped", "confirmed", "rejected"];

    public static void MapTermEndpoints(this IEndpointRouteBuilder app)
    {
        // -- search and filter ------------------------------------------------

        app.MapGet("/api/v1/collections/{collectionId}/search", async (
            string collectionId, string? q, string? lang, string? status, int? limit, int? offset,
            IRdfStore store, VoxVocabulary vocabulary, RequestUser requestUser, CancellationToken ct) =>
        {
            var language = lang ?? "en";
            if (!LanguageTags.IsSupported(language)) return EndpointResults.UnsupportedLanguage();

            var filter = (status ?? "any").ToLowerInvariant();
            if (!Statuses.Contains(filter))
                return EndpointResults.BadRequest("Unknown filter",
                    $"status must be one of: {string.Join(", ", Statuses)}.");

            // Folded, not merely lower-cased: q13 folds the stored labels the same way,
            // so that someone typing "baza" finds "bază". The two folds must match --
            // see SearchText.
            var search = SearchText.Fold((q ?? string.Empty).Trim());
            if (search.Length > 200)
                return EndpointResults.BadRequest("Search text too long", "Limit is 200 characters.");

            var graph = await requestUser.ReadableCollectionGraphAsync(collectionId, ct);
            if (graph is null) return EndpointResults.CollectionNotVisible(collectionId);

            var parameters = SparqlParameters.Empty
                .WithUri("scheme", vocabulary.Id(collectionId))
                .WithLanguage("lang", language)
                .WithLiteral("q", search)
                .WithLiteral("status", filter);

            var results = await store.SelectAsync(
                "q13-search-terms", parameters, GraphScope.Of(graph), ct);

            // Paging is applied here rather than with SPARQL LIMIT/OFFSET so that the
            // total is known. A list that cannot say "47 matches" forces the user to
            // page to the end to find out whether their filter worked.
            var rows = results.Results.Select(ToSearchRow).ToList();
            var page = rows.Skip(Math.Max(offset ?? 0, 0)).Take(Math.Clamp(limit ?? 50, 1, 500)).ToList();

            return Results.Ok(new
            {
                collectionId,
                language,
                query = search,
                status = filter,
                total = rows.Count,
                offset = Math.Max(offset ?? 0, 0),
                terms = page,
            });
        })
        .WithName("SearchCollectionTerms")
        .WithSummary("Searches and filters a collection's terms, with the sources each term is linked in.");

        // -- edit -------------------------------------------------------------

        app.MapPatch("/api/v1/collections/{collectionId}/concepts/{conceptId}", async (
            string collectionId, string conceptId,
            [FromBody] EditConceptRequest request,
            IRdfStore store, VoxVocabulary vocabulary, ShaclValidator validator,
            RequestUser requestUser, CancellationToken ct) =>
        {
            var graph = await requestUser.ReadableCollectionGraphAsync(collectionId, ct);
            if (graph is null) return EndpointResults.CollectionNotVisible(collectionId);

            if (request.PrefLabels.Count == 0)
                return EndpointResults.BadRequest("Nothing to change",
                    "An edit must supply at least one preferred label.");

            var conceptUri = vocabulary.Id(conceptId);
            var existing = await store.DescribeAsync(conceptUri, graph, ct);
            if (existing.IsEmpty) return EndpointResults.CollectionNotVisible(collectionId);

            // Rebuild the concept from what is stored, replacing only the properties
            // this request carries. Sending the whole resource instead would make an
            // edit silently delete the term's occurrences and mappings, which live on
            // other subjects but are reached through this one.
            var updated = new Graph();
            vocabulary.ApplyPrefixes(updated);

            var prefLabel = updated.CreateUriNode(new Uri(Ns.Skos + "prefLabel"));
            var altLabel = updated.CreateUriNode(new Uri(Ns.Skos + "altLabel"));
            var definition = updated.CreateUriNode(new Uri(Ns.Skos + "definition"));
            var subject = updated.CreateUriNode(conceptUri);

            foreach (var triple in existing.Triples)
            {
                if (!triple.Subject.Equals(subject)) continue;

                var isReplaced =
                    triple.Predicate.Equals(prefLabel)
                    || (request.AltLabels is not null && triple.Predicate.Equals(altLabel))
                    || (request.Definitions is not null && triple.Predicate.Equals(definition));

                if (!isReplaced) updated.Assert(triple);
            }

            foreach (var label in request.PrefLabels)
                updated.Assert(subject, prefLabel, updated.CreateLiteralNode(label.Value, label.Language));
            foreach (var label in request.AltLabels ?? [])
                updated.Assert(subject, altLabel, updated.CreateLiteralNode(label.Value, label.Language));

            // SKOS does not allow one label to be both, and a link may have added the new
            // preferred label as an alternative one.
            foreach (var preferred in updated.GetTriplesWithPredicate(prefLabel).ToList())
                updated.Retract(new Triple(subject, altLabel, preferred.Object));

            foreach (var text in request.Definitions ?? [])
                updated.Assert(subject, definition, updated.CreateLiteralNode(text.Value, text.Language));

            // The ConceptShape checks skos:inScheme against a real scheme, so the
            // collection's description has to be present for validation.
            var collectionDescription = await store.DescribeAsync(vocabulary.Id(collectionId), graph, ct);
            var validationGraph = new Graph();
            validationGraph.Merge(updated);
            validationGraph.Merge(collectionDescription);
            await store.AddReferencedConceptsAsync(validationGraph, graph, ct);
            validator.EnsureValid(validationGraph);

            await store.ReplaceSubjectAsync(conceptUri, updated, graph, cancellationToken: ct);

            return Results.Ok(new
            {
                conceptUri = conceptUri.AbsoluteUri,
                prefLabels = request.PrefLabels,
                altLabels = request.AltLabels ?? [],
                definitions = request.Definitions ?? [],
            });
        })
        .WithName("EditConcept")
        .WithSummary("Replaces a concept's labels and definitions, keeping its occurrences and mappings.");

        // -- delete -----------------------------------------------------------

        app.MapDelete("/api/v1/collections/{collectionId}/concepts/{conceptId}", async (
            string collectionId, string conceptId,
            IRdfStore store, VoxVocabulary vocabulary, InferenceService inference,
            RequestUser requestUser, CancellationToken ct) =>
        {
            var graph = await requestUser.ReadableCollectionGraphAsync(collectionId, ct);
            if (graph is null) return EndpointResults.CollectionNotVisible(collectionId);

            var conceptUri = vocabulary.Id(conceptId);
            var existing = await store.DescribeAsync(conceptUri, graph, ct);

            // 404 rather than a silent 204 for a concept that is not there: a delete
            // that always succeeds cannot tell a user they deleted the wrong thing.
            if (existing.IsEmpty) return EndpointResults.CollectionNotVisible(collectionId);

            // Entailments are retracted first, then the concept goes. The order
            // matters: retraction finds derived triples through their reifications, and
            // the cascade deletes every triple that points at the concept -- which
            // includes the rdf:subject and rdf:object of any reification mentioning it.
            // Deleting first would therefore break the markings that retraction needs
            // to read, stranding derived triples with nothing left to identify them by.
            //
            // Every entailment in the graph goes, not only those mentioning this
            // concept: a deletion can invalidate entailments that do not name it --
            // removing the middle of a hierarchy falsifies every transitive edge
            // through it -- and identifying just those would mean tracking what each
            // derived triple was derived from. An entailment whose premise is gone is a
            // false statement rather than a stale one, so none is left standing; the
            // collection is marked for re-reasoning instead.
            var retracted = await inference.RetractAsync(graph, vocabulary.Id(collectionId), ct);

            await store.DeleteConceptAsync(conceptUri, graph, ct);

            // 200 rather than 204 now: the caller is told that deleting one concept
            // also withdrew derived triples, which is not something to discover later.
            return Results.Ok(new
            {
                deleted = conceptUri.AbsoluteUri,
                inferencesRetracted = retracted,
                reasoningStale = true,
            });
        })
        .WithName("DeleteConcept")
        .WithSummary(
            "Deletes a concept with its occurrences and mappings, and retracts the "
            + "collection's entailments, which its premises may no longer support.");

        // -- mapping decisions ------------------------------------------------

        app.MapGet("/api/v1/collections/{collectionId}/concepts/{conceptId}/candidates", async (
            string collectionId, string conceptId, string? lang, int? limit,
            IRdfStore store, VoxVocabulary vocabulary, DisambiguationService disambiguation,
            MappingService mappings, RequestUser requestUser, CancellationToken ct) =>
        {
            var language = lang ?? "en";
            if (!LanguageTags.IsSupported(language)) return EndpointResults.UnsupportedLanguage();

            var graph = await requestUser.ReadableCollectionGraphAsync(collectionId, ct);
            if (graph is null) return EndpointResults.CollectionNotVisible(collectionId);

            var conceptUri = vocabulary.Id(conceptId);
            var description = await store.DescribeAsync(conceptUri, graph, ct);
            if (description.IsEmpty) return EndpointResults.CollectionNotVisible(collectionId);

            var term = LabelFrom(description, conceptUri, language);
            if (term is null)
                return EndpointResults.BadRequest("No label", "This concept has no label to look up.");

            // The context is the rest of the collection. That is what makes the
            // ranking context-aware: "Java" in a collection that also holds "compiler"
            // and "bytecode" is not the island.
            var context = await CollectionContextAsync(store, vocabulary, collectionId, language, graph, ct);

            var decisions = await mappings.ListAsync(graph, conceptId, language, ct);

            var ranked = await disambiguation.RankAsync(
                term, language, context.Where(t => !t.Equals(term, StringComparison.OrdinalIgnoreCase)).ToList(),
                Math.Clamp(limit ?? 10, 1, 25),
                excludedUris: decisions.Where(d => !d.IsLink).Select(d => d.TargetUri).ToHashSet(),
                linkedSources: decisions.Where(d => d.IsLink).Select(d => d.Source).ToHashSet(), ct);

            return Results.Ok(new
            {
                conceptUri = conceptUri.AbsoluteUri,
                term = ranked.Term,
                language = ranked.Language,
                contextTermCount = ranked.ContextTermCount,
                weights = DisambiguationService.Weights,
                sources = ranked.Sources,
                candidates = ranked.Candidates,
            });
        })
        .WithName("GetConceptCandidates")
        .WithSummary("Ranked external candidates for one concept, scored against the collection's context.");

        app.MapGet("/api/v1/collections/{collectionId}/concepts/{conceptId}/mappings", async (
            string collectionId, string conceptId, string? lang,
            MappingService mappings, RequestUser requestUser, CancellationToken ct) =>
        {
            var language = lang ?? "en";
            if (!LanguageTags.IsSupported(language)) return EndpointResults.UnsupportedLanguage();

            var graph = await requestUser.ReadableCollectionGraphAsync(collectionId, ct);
            if (graph is null) return EndpointResults.CollectionNotVisible(collectionId);

            return Results.Ok(await mappings.ListAsync(graph, conceptId, language, ct));
        })
        .WithName("ListMappings")
        .WithSummary("The external entities a concept is linked to, and those refused for it.");

        app.MapPost("/api/v1/collections/{collectionId}/concepts/{conceptId}/mappings", async (
            string collectionId, string conceptId,
            [FromBody] MappingDecisionRequest request,
            MappingService mappings, RequestUser requestUser, CancellationToken ct) =>
        {
            var identity = await requestUser.IdentityAsync(ct);
            if (identity is null) return EndpointResults.Unauthenticated();

            var graph = await requestUser.ReadableCollectionGraphAsync(collectionId, ct);
            if (graph is null) return EndpointResults.CollectionNotVisible(collectionId);

            if (!Enum.TryParse<MappingStatus>(request.Status, ignoreCase: true, out var status)
                || status == MappingStatus.Candidate)
            {
                return EndpointResults.BadRequest("Unknown decision",
                    "status must be one of: confirmed, rejected, manual.");
            }

            var record = await mappings.DecideAsync(
                graph, conceptId,
                new MappingDecision(
                    ExternalEntity.Parse(request.TargetUri), status,
                    status == MappingStatus.Manual ? null : request.Score,
                    request.Labels, request.Definitions),
                identity.Owner, ct);

            return record is null
                ? EndpointResults.Conflict("Source already linked",
                    "The concept is linked to another entity of this source. Remove that link first.",
                    ErrorCodes.SourceAlreadyLinked)
                : Results.Ok(record);
        })
        .WithName("DecideMapping")
        .WithSummary("Confirms, rejects or manually corrects a concept's mapping to an external entity.");

        app.MapDelete("/api/v1/collections/{collectionId}/concepts/{conceptId}/mappings", async (
            string collectionId, string conceptId, string target,
            MappingService mappings, RequestUser requestUser, CancellationToken ct) =>
        {
            var graph = await requestUser.ReadableCollectionGraphAsync(collectionId, ct);
            if (graph is null) return EndpointResults.CollectionNotVisible(collectionId);

            var removed = await mappings.RemoveAsync(graph, conceptId, target, ct);
            return removed ? Results.Ok(new { removed }) : EndpointResults.MappingNotFound();
        })
        .WithName("DeleteMapping")
        .WithSummary("Undoes a decision: removes the link with what it added, or forgets the refusal.");
    }

    // -- helpers -------------------------------------------------------------

    private static SearchTermRow ToSearchRow(ISparqlResult row) => new(
        ConceptUri: row["concept"].ToString(),
        Label: Literal(row, "label"),
        LabelLanguage: row["label"] is ILiteralNode literal ? literal.Language : "",
        UsedFallback: Literal(row, "fallback") is "true",
        Mentions: int.TryParse(Literal(row, "mentions"), out var mentions) ? mentions : 0,
        LinkedSources: ExternalEntity.Sources
            .Where(Literal(row, "linkedSources").Split(' ').Contains).ToList());

    private static string Literal(ISparqlResult row, string name) =>
        row.HasValue(name) && row[name] is ILiteralNode literal ? literal.Value : string.Empty;

    private static string? LabelFrom(IGraph description, Uri concept, string language)
    {
        var prefLabel = description.CreateUriNode(new Uri(Ns.Skos + "prefLabel"));
        var subject = description.CreateUriNode(concept);

        var labels = description.GetTriplesWithSubjectPredicate(subject, prefLabel)
            .Select(t => t.Object)
            .OfType<ILiteralNode>()
            .ToList();

        // The requested language if it exists, otherwise any label: looking up the
        // English name of a term the user is reading in Romanian is still better than
        // refusing to look anything up.
        return labels.FirstOrDefault(l => l.Language.StartsWith(language, StringComparison.OrdinalIgnoreCase))?.Value
               ?? labels.FirstOrDefault()?.Value;
    }

    private static async Task<IReadOnlyList<string>> CollectionContextAsync(
        IRdfStore store, VoxVocabulary vocabulary, string collectionId,
        string language, Uri graph, CancellationToken ct)
    {
        var parameters = SparqlParameters.Empty
            .WithUri("scheme", vocabulary.Id(collectionId))
            .WithLanguage("lang", language);

        var results = await store.SelectAsync(
            "q01-collection-terms", parameters, GraphScope.Of(graph), ct);

        // The most-mentioned terms only. q01 orders by mentions, and a long tail of
        // one-off terms describes the page less well than its recurring vocabulary.
        return results.Results
            .Select(r => r["label"] is ILiteralNode l ? l.Value : string.Empty)
            .Where(v => v.Length > 0)
            .Take(30)
            .ToList();
    }
}

public sealed record SearchTermRow(
    string ConceptUri, string Label, string LabelLanguage, bool UsedFallback,
    int Mentions, IReadOnlyList<string> LinkedSources);

public sealed record EditConceptRequest(
    [property: Required, MinLength(1)] IReadOnlyList<LabelInput> PrefLabels,
    IReadOnlyList<LabelInput>? AltLabels = null,
    IReadOnlyList<LabelInput>? Definitions = null);

public sealed record MappingDecisionRequest(
    [property: Required, MaxLength(2000)] string TargetUri,
    [property: Required] string Status,
    decimal? Score = null,
    IReadOnlyList<LabelInput>? Labels = null,
    IReadOnlyList<LabelInput>? Definitions = null);
