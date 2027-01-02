using System.Text;
using VDS.RDF;
using Vox.CoreApi.Models;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Reasoning;
using Vox.CoreApi.Security;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Extraction;

/// <summary>
/// Runs a capture through parsing and NLP, and -- when the user confirms -- writes
/// the terms they kept into their collection's named graph as RDF.
///
/// Analysis and persistence are separate on purpose. Extraction proposes; the user
/// disposes. Nothing a page contains becomes vocabulary without someone choosing it,
/// which is the same principle that keeps entity mappings as candidates until
/// confirmed.
/// </summary>
public sealed class ExtractionService
{
    private readonly HtmlDocumentParser _parser;
    private readonly NlpClient _nlp;
    private readonly IRdfStore _store;
    private readonly ShaclValidator _validator;
    private readonly VoxVocabulary _vocabulary;
    private readonly InferenceService _inference;
    private readonly ILogger<ExtractionService> _logger;

    public ExtractionService(
        HtmlDocumentParser parser, NlpClient nlp, IRdfStore store,
        ShaclValidator validator, VoxVocabulary vocabulary, InferenceService inference,
        ILogger<ExtractionService> logger)
    {
        _parser = parser;
        _nlp = nlp;
        _store = store;
        _validator = validator;
        _vocabulary = vocabulary;
        _inference = inference;
        _logger = logger;
    }

    /// <summary>
    /// Parses and analyses a capture without storing anything.
    ///
    /// This is what the extension calls. The result is a proposal: the user reviews
    /// the terms, their scores and the sentences they came from, and only then saves.
    /// </summary>
    public async Task<ExtractionPreview> AnalyseAsync(
        ExtractionRequest request, CancellationToken cancellationToken = default)
    {
        var document = await _parser.ParseAsync(
            request.Html, request.Url, request.Language, cancellationToken);

        if (document.Blocks.Count == 0)
        {
            // An empty result with a reason beats a 500. Pages that are entirely
            // canvas, or behind a paywall, legitimately have no extractable text.
            return new ExtractionPreview(
                Url: request.Url,
                Title: document.Title,
                Language: request.Language ?? document.DeclaredLanguage ?? "en",
                LanguageDetection: null,
                Terms: Array.Empty<ExtractedTerm>(),
                Parsing: ParsingReport.From(document),
                Statistics: null,
                Note: "No readable text was found in this page after removing navigation, "
                      + "scripts, forms and advertisements.");
        }

        var result = await _nlp.ExtractAsync(
            document, request.Language, request.Limit, request.MinScore, cancellationToken);

        var terms = result.Terms.Select(t => new ExtractedTerm(
            Label: t.Label,
            Lemma: t.Lemma,
            Normalized: t.Normalized,
            Language: t.Language,
            Score: t.Score,
            ScoreParts: t.ScoreParts,
            Explanation: t.Explanation,
            Frequency: t.Frequency,
            WordCount: t.WordCount,
            InTitle: t.InTitle,
            InHeading: t.InHeading,
            SurfaceForms: t.SurfaceForms,
            Contexts: t.Occurrences.Select(o => new TermContext(
                o.SurfaceForm, o.Context, o.BlockKind)).ToList()))
            .ToList();

        return new ExtractionPreview(
            Url: request.Url,
            Title: document.Title,
            Language: result.Language,
            LanguageDetection: result.LanguageDetection is null ? null : new LanguageVerdict(
                result.LanguageDetection.Language,
                result.LanguageDetection.Score,
                result.LanguageDetection.Confident,
                result.LanguageDetection.Reason),
            Terms: terms,
            Parsing: ParsingReport.From(document),
            Statistics: result.Statistics is null ? null : new ExtractionStatistics(
                result.Statistics.CharactersAnalysed,
                result.Statistics.Truncated,
                result.Statistics.Blocks,
                result.Statistics.Sentences,
                result.Statistics.CandidatesBeforeDeduplication,
                result.Statistics.TermsAfterDeduplication,
                result.Statistics.TermsReturned,
                result.Statistics.TotalMilliseconds),
            Note: null);
    }

    /// <summary>
    /// Writes the terms the user kept into their collection, as SKOS concepts with
    /// term occurrences and PROV-O provenance back to the page.
    ///
    /// The whole save is validated against SHACL before anything is written, so a
    /// payload that would produce invalid RDF stores nothing at all rather than
    /// leaving a half-saved collection behind.
    /// </summary>
    public async Task<SaveResult> SaveAsync(
        Uri collectionUri, Uri collectionGraph, SaveTermsRequest request,
        CancellationToken cancellationToken = default)
    {
        var graph = new Graph();
        _vocabulary.ApplyPrefixes(graph);

        var now = DateTimeOffset.UtcNow;
        var pageUri = _vocabulary.Id(VoxUri.Deterministic(VoxUri.PagePrefix, request.Url));
        var page = graph.CreateUriNode(pageUri);

        var a = graph.CreateUriNode(new Uri(Ns.Rdf + "type"));
        var schemaWebPage = graph.CreateUriNode(new Uri(Ns.Schema + "WebPage"));
        var schemaUrl = graph.CreateUriNode(new Uri(Ns.Schema + "url"));
        var schemaName = graph.CreateUriNode(new Uri(Ns.Schema + "name"));
        // The WebPage shape names these two properties specifically: dcterms:language
        // carrying a BCP 47 tag, and prov:generatedAtTime carrying an xsd:dateTime.
        // schema:inLanguage and dcterms:date are reasonable guesses and both wrong --
        // the shapes rejected the whole save until this matched them.
        var dctermsLanguage = graph.CreateUriNode(new Uri(Ns.Dcterms + "language"));
        var provGeneratedAt = graph.CreateUriNode(new Uri(Ns.Prov + "generatedAtTime"));

        graph.Assert(page, a, schemaWebPage);
        graph.Assert(page, schemaUrl, graph.CreateUriNode(new Uri(request.Url)));
        graph.Assert(page, dctermsLanguage, graph.CreateLiteralNode(request.Language));
        graph.Assert(page, provGeneratedAt, Timestamp(graph, now));

        if (!string.IsNullOrWhiteSpace(request.Title))
            graph.Assert(page, schemaName, graph.CreateLiteralNode(request.Title, request.Language));

        var scheme = graph.CreateUriNode(collectionUri);
        var concepts = new List<SavedConcept>();

        foreach (var term in request.Terms)
        {
            var conceptUri = _vocabulary.Id(VoxUri.Deterministic(
                VoxUri.ConceptPrefix, $"{collectionUri.AbsoluteUri}|{term.Normalized}"));
            var concept = graph.CreateUriNode(conceptUri);

            graph.Assert(concept, a, graph.CreateUriNode(new Uri(Ns.Skos + "Concept")));
            graph.Assert(concept, graph.CreateUriNode(new Uri(Ns.Skos + "prefLabel")),
                graph.CreateLiteralNode(term.Label, term.Language));
            graph.Assert(concept, graph.CreateUriNode(new Uri(Ns.Skos + "inScheme")), scheme);
            graph.Assert(scheme, graph.CreateUriNode(new Uri(Ns.Skos + "hasTopConcept")), concept);

            // Alternative labels record the other spellings the page used, which is
            // what makes a later search for "stiinta" find "știință".
            foreach (var form in term.SurfaceForms.Distinct()
                         .Where(f => !string.Equals(f, term.Label, StringComparison.Ordinal))
                         .Take(5))
            {
                graph.Assert(concept, graph.CreateUriNode(new Uri(Ns.Skos + "altLabel")),
                    graph.CreateLiteralNode(form, term.Language));
            }

            foreach (var context in term.Contexts.Take(3))
            {
                // Derived from what the occurrence *is*, not minted fresh, so saving
                // the same extraction twice writes the same resource instead of a
                // duplicate. The context is part of the key because one term legitimately
                // occurs in several sentences of one page, and the surface form because one
                // sentence can spell it in two ways ("Fortran" and "FORTRAN"). Encoded, because
                // VoxUri.Deterministic ignores case and would merge exactly those two.
                var textKey = Convert.ToHexString(
                    Encoding.UTF8.GetBytes($"{context.SurfaceForm}|{context.Context}"));
                var occurrenceUri = _vocabulary.Id(VoxUri.Deterministic(
                    VoxUri.OccurrencePrefix,
                    $"{conceptUri.AbsoluteUri}|{pageUri.AbsoluteUri}|{textKey}"));
                var occurrence = graph.CreateUriNode(occurrenceUri);

                graph.Assert(occurrence, a, graph.CreateUriNode(_vocabulary.TermOccurrence));
                graph.Assert(occurrence, graph.CreateUriNode(_vocabulary.Denotes), concept);
                graph.Assert(occurrence, graph.CreateUriNode(_vocabulary.SurfaceForm),
                    graph.CreateLiteralNode(context.SurfaceForm, term.Language));
                graph.Assert(occurrence, graph.CreateUriNode(_vocabulary.NormalizedForm),
                    graph.CreateLiteralNode(term.Normalized, term.Language));
                graph.Assert(occurrence, graph.CreateUriNode(_vocabulary.OccursIn), page);
                graph.Assert(occurrence, graph.CreateUriNode(_vocabulary.ExtractionScore),
                    graph.CreateLiteralNode(
                        term.Score.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture),
                        new Uri(Ns.Xsd + "decimal")));

                // The context is a short quotation from a page VoX does not own. The
                // 500-character ceiling is enforced by SHACL as well as here.
                var trimmed = context.Context.Length > 500
                    ? context.Context[..497] + "…"
                    : context.Context;
                graph.Assert(occurrence, graph.CreateUriNode(_vocabulary.Context),
                    graph.CreateLiteralNode(trimmed, term.Language));

                // PROV-O: this occurrence was derived from that page, at that time.
                graph.Assert(occurrence, graph.CreateUriNode(new Uri(Ns.Prov + "wasDerivedFrom")), page);
                graph.Assert(occurrence, graph.CreateUriNode(new Uri(Ns.Prov + "generatedAtTime")),
                    Timestamp(graph, now));
            }

            concepts.Add(new SavedConcept(conceptUri.AbsoluteUri, term.Label, term.Language));
        }

        // Merge the collection's own description, or the shapes judge the scheme on
        // triples this payload never claimed to carry.
        var existing = await _store.DescribeAsync(collectionUri, collectionGraph, cancellationToken);
        var validationGraph = new Graph();
        validationGraph.Merge(graph);
        validationGraph.Merge(existing);

        _validator.EnsureValid(validationGraph);

        // What this page contributed before is replaced, not added to. Re-extracting an
        // article after the parser improved should correct the collection, not double it.
        // Only after validation: a rejected save must leave the earlier occurrences in place.
        await _store.DeleteOccurrencesFromPageAsync(pageUri, collectionGraph, cancellationToken);

        await _store.InsertAsync(graph, collectionGraph, cancellationToken);

        // Saved terms become concepts, so the same reasoning applies as for a concept
        // added by hand: entailments may now be incomplete. See VocabularyWriteService.
        await _inference.MarkStaleAsync(collectionGraph, collectionUri, cancellationToken);

        _logger.LogInformation(
            "Saved {ConceptCount} concept(s) and {TripleCount} triple(s) from {Url} into {Graph}",
            concepts.Count, graph.Triples.Count, request.Url, collectionGraph);

        return new SaveResult(pageUri.AbsoluteUri, concepts, graph.Triples.Count);
    }

    private static ILiteralNode Timestamp(IGraph graph, DateTimeOffset moment) =>
        graph.CreateLiteralNode(
            moment.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
            new Uri(Ns.Xsd + "dateTime"));
}
