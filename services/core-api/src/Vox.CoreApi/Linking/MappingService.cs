using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using VDS.RDF;
using VDS.RDF.Query;
using Vox.CoreApi.Models;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Security;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Linking;

/// <summary>
/// Records a user's decision about a candidate mapping: confirm it, reject it, or
/// correct it to an IRI they supply.
///
/// A rejection is written, not deleted. Deleting the mapping would lose the fact that
/// a person looked at this candidate and said no, so the same wrong candidate would be
/// proposed again on the next run and the user would review it again forever. The
/// status is part of the provenance, which is the point of modelling mappings as
/// resources rather than as a bare skos:exactMatch triple. Only undoing a decision
/// deletes it, together with everything it gave the concept.
///
/// Every decision is attributed and timestamped. A mapping with no record of who
/// made it and when is not provenance, it is an assertion.
/// </summary>
public sealed class MappingService
{
    private readonly IRdfStore _store;
    private readonly VoxVocabulary _vocabulary;
    private readonly ShaclValidator _validator;
    private readonly CollectionCatalog _catalog;
    private readonly ILogger<MappingService> _logger;

    public MappingService(
        IRdfStore store, VoxVocabulary vocabulary, ShaclValidator validator,
        CollectionCatalog catalog, ILogger<MappingService> logger)
    {
        _store = store;
        _vocabulary = vocabulary;
        _validator = validator;
        _catalog = catalog;
        _logger = logger;
    }

    /// <summary>Every decision made about one concept, in the order the sources are shown.</summary>
    public async Task<IReadOnlyList<MappingRecord>> ListAsync(
        Uri namedGraph, string conceptLocalName, string language, CancellationToken cancellationToken = default)
    {
        var conceptUri = _vocabulary.Id(conceptLocalName);
        var results = await _store.SelectAsync(
            "q29-mapping-decisions",
            SparqlParameters.Empty.WithUri("concept", conceptUri).WithLanguage("lang", language),
            GraphScope.Of(namedGraph), cancellationToken);

        return results.Results
            .Select(row => new MappingRecord(
                Iri(row, "mapping").AbsoluteUri, conceptUri.AbsoluteUri, Iri(row, "target").AbsoluteUri,
                Enum.Parse<MappingStatus>(LocalName(Iri(row, "status"))), LocalName(Iri(row, "source")),
                decimal.TryParse(Text(row, "score"), CultureInfo.InvariantCulture, out var score) ? score : null,
                Text(row, "decidedAt")!, Text(row, "label"), Text(row, "description")))
            .OrderBy(decision => ExternalEntity.Sources.IndexOf(decision.Source))
            .ToList();
    }

    /// <summary>
    /// Writes one decision. Returns null when the concept already has a link to another
    /// entity of a source that allows only one.
    ///
    /// Deciding twice about the same pair replaces the first decision instead of
    /// accumulating a history of contradictory mappings that no query can resolve.
    /// </summary>
    /// <param name="namedGraph">
    /// The graph the caller was already authorized to read, passed in rather than
    /// re-derived here. Deriving it twice is how the two copies drift apart, and the
    /// copy that matters is the one authorization checked.
    /// </param>
    public async Task<MappingRecord?> DecideAsync(
        Uri namedGraph,
        string conceptLocalName,
        MappingDecision decision,
        Uri ownerUri,
        CancellationToken cancellationToken = default)
    {
        var conceptUri = _vocabulary.Id(conceptLocalName);

        var concept = await _store.DescribeAsync(conceptUri, namedGraph, cancellationToken);
        if (concept.IsEmpty)
            throw new CollectionNotFoundException(conceptUri);

        var graph = new Graph();
        _vocabulary.ApplyPrefixes(graph);
        var mappingUri = Describe(graph, conceptUri, decision, ownerUri);

        // What the concept's links gave it, so that its own texts can be told apart.
        var fromLinks = new Graph();
        if (decision.IsLink)
        {
            var decisions = await ListAsync(namedGraph, conceptLocalName, "en", cancellationToken);
            foreach (var link in decisions.Where(d => d.IsLink))
            {
                if (decision.Entity.IsOnlyOneInSource && link.Source == decision.Entity.Source
                    && link.TargetUri != decision.Entity.Uri.AbsoluteUri)
                {
                    return null;
                }
                fromLinks.Merge(await _store.DescribeAsync(new Uri(link.Uri), namedGraph, cancellationToken));
            }
        }

        AddTexts(decision.Labels, given: Ns.Skos + "altLabel", noted: Ns.Rdfs + "label");
        AddTexts(decision.Definitions, given: Ns.Skos + "definition", noted: Ns.Dcterms + "description");

        // SHACL judges a data graph, not a payload. The mapping's subject must be a
        // skos:Concept, and the ConceptShape in turn checks that the concept's
        // skos:inScheme resolves to a real skos:ConceptScheme -- so the scheme's own
        // triples have to be present too, or validation fails on a class constraint
        // about a resource this payload never claimed to describe. Only the payload is
        // written; the merged context exists solely to be validated against.
        var validationGraph = new Graph();
        validationGraph.Merge(graph);
        validationGraph.Merge(concept);

        foreach (var scheme in SchemesOf(concept, conceptUri))
            validationGraph.Merge(await _store.DescribeAsync(scheme, namedGraph, cancellationToken));
        await _store.AddReferencedConceptsAsync(validationGraph, namedGraph, cancellationToken);

        _validator.EnsureValid(validationGraph);

        await _store.ReplaceMappingAsync(conceptUri, decision.Entity.Uri, graph, namedGraph, cancellationToken);

        _logger.LogInformation(
            "Recorded a {Status} mapping for {Concept} in {Graph}",
            decision.Status, conceptUri, namedGraph);

        return new MappingRecord(
            mappingUri.AbsoluteUri, conceptUri.AbsoluteUri, decision.Entity.Uri.AbsoluteUri,
            decision.Status, decision.Entity.Source, decision.Score, DateTimeOffset.UtcNow.ToString("O"),
            decision.Labels?.FirstOrDefault()?.Value, decision.Definitions?.FirstOrDefault()?.Value);

        // The mapping always names its entity. A text that is new to the concept is given to
        // it as well, and then the mapping repeats it under the same property: that is the
        // record of what undoing the link has to remove.
        void AddTexts(IReadOnlyList<LabelInput>? texts, string given, string noted)
        {
            var subject = graph.CreateUriNode(conceptUri);
            var property = graph.CreateUriNode(new Uri(given));

            foreach (var text in texts ?? [])
            {
                if (string.IsNullOrWhiteSpace(text.Value)) continue;

                var literal = graph.CreateLiteralNode(text.Value, text.Language);
                var isNew = decision.IsLink
                    && !IsPreferredLabel(concept, literal)
                    && (!concept.ContainsTriple(new Triple(subject, property, literal))
                        || fromLinks.GetTriplesWithPredicateObject(property, literal).Any());

                graph.Assert(graph.CreateUriNode(mappingUri),
                    isNew ? property : graph.CreateUriNode(new Uri(noted)), literal);
                if (isNew) graph.Assert(subject, property, literal);
            }
        }
    }

    /// <summary>
    /// Undoes one decision, leaving the concept as it was before it. Returns false when
    /// there is none about this entity.
    /// </summary>
    public async Task<bool> RemoveAsync(
        Uri namedGraph, string conceptLocalName, string targetUri, CancellationToken cancellationToken = default)
    {
        var decisions = await ListAsync(namedGraph, conceptLocalName, "en", cancellationToken);
        var decision = decisions.FirstOrDefault(d => d.TargetUri == targetUri);
        if (decision is null) return false;

        await _store.ReplaceMappingAsync(
            new Uri(decision.ConceptUri), new Uri(targetUri), decision: null, namedGraph, cancellationToken);

        _logger.LogInformation(
            "Removed a {Status} mapping of {Concept} in {Graph}",
            decision.Status, decision.ConceptUri, namedGraph);
        return true;
    }

    /// <summary>
    /// Adds one decision to a graph: the mapping with its provenance and, when it is
    /// positive, the SKOS link. Returns the mapping's IRI. Nothing is stored here.
    /// </summary>
    public Uri Describe(IGraph graph, Uri conceptUri, MappingDecision decision, Uri ownerUri)
    {
        var target = decision.Entity.Uri;
        var mappingUri = _vocabulary.Id(VoxUri.Deterministic(
            VoxUri.MappingPrefix, $"{conceptUri.AbsoluteUri}|{target.AbsoluteUri}"));
        var mapping = graph.CreateUriNode(mappingUri);

        graph.Assert(mapping, graph.CreateUriNode(new Uri(Ns.Rdf + "type")),
            graph.CreateUriNode(_vocabulary.ConceptMapping));
        graph.Assert(mapping, graph.CreateUriNode(_vocabulary.MappingSubject),
            graph.CreateUriNode(conceptUri));
        graph.Assert(mapping, graph.CreateUriNode(_vocabulary.MappingTarget),
            graph.CreateUriNode(target));
        graph.Assert(mapping, graph.CreateUriNode(_vocabulary.MappingStatus),
            graph.CreateUriNode(StatusUri(decision.Status)));
        graph.Assert(mapping, graph.CreateUriNode(_vocabulary.MappingSource),
            graph.CreateUriNode(_vocabulary.Vocab(decision.Entity.Source)));
        graph.Assert(mapping, graph.CreateUriNode(_vocabulary.MappingMethod),
            graph.CreateLiteralNode(MethodFor(decision.Status)));
        graph.Assert(mapping, graph.CreateUriNode(new Uri(Ns.Prov + "generatedAtTime")),
            graph.CreateLiteralNode(
                DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                new Uri(Ns.Xsd + "dateTime")));

        // Attribution. The owner IRI is an opaque pseudonym, so "who decided this" is
        // answerable without storing anything personal. It arrives already resolved,
        // for the same reason the named graph does: the copy that matters is the one
        // authorization checked.
        graph.Assert(mapping, graph.CreateUriNode(new Uri(Ns.Prov + "wasAttributedTo")),
            graph.CreateUriNode(ownerUri));

        // A manual correction has no model confidence to report, and the shape refuses
        // a score on one. Everything else must carry the score it was ranked with.
        if (decision.Status != MappingStatus.Manual)
        {
            var score = Math.Clamp(decision.Score ?? 0m, 0m, 1m);
            graph.Assert(mapping, graph.CreateUriNode(_vocabulary.MappingScore),
                graph.CreateLiteralNode(
                    score.ToString("0.0###", System.Globalization.CultureInfo.InvariantCulture),
                    new Uri(Ns.Xsd + "decimal")));
        }

        // A confirmed or corrected mapping also gets the SKOS link, so that a plain
        // SKOS consumer that knows nothing about the vox vocabulary still sees the
        // alignment. A rejection does not: the whole point is that this concept is not
        // that entity.
        if (decision.IsLink)
        {
            graph.Assert(graph.CreateUriNode(conceptUri),
                graph.CreateUriNode(new Uri(Ns.Skos + "exactMatch")),
                graph.CreateUriNode(target));
        }

        return mappingUri;
    }

    /// <summary>The concept schemes a concept declares itself to be in.</summary>
    private static IEnumerable<Uri> SchemesOf(IGraph description, Uri concept)
    {
        var subject = description.CreateUriNode(concept);
        var inScheme = description.CreateUriNode(new Uri(Ns.Skos + "inScheme"));

        return description.GetTriplesWithSubjectPredicate(subject, inScheme)
            .Select(t => t.Object)
            .OfType<IUriNode>()
            .Select(n => n.Uri)
            .Distinct();
    }

    private Uri StatusUri(MappingStatus status) => status switch
    {
        MappingStatus.Confirmed => _vocabulary.StatusConfirmed,
        MappingStatus.Rejected => _vocabulary.StatusRejected,
        MappingStatus.Manual => _vocabulary.StatusManual,
        _ => _vocabulary.StatusCandidate,
    };

    /// <summary>
    /// How the mapping was produced. The shape requires "manual" exactly for a manual
    /// mapping, so provenance cannot claim a model produced something a person typed.
    /// </summary>
    private static string MethodFor(MappingStatus status) => status switch
    {
        MappingStatus.Manual => "manual",
        MappingStatus.Confirmed => "ranked-candidate-confirmed-by-user",
        MappingStatus.Rejected => "ranked-candidate-rejected-by-user",
        _ => "context-aware-candidate-ranking",
    };

    private static bool IsPreferredLabel(IGraph concept, ILiteralNode text) =>
        concept.GetTriplesWithPredicate(concept.CreateUriNode(new Uri(Ns.Skos + "prefLabel")))
            .Select(t => t.Object).OfType<ILiteralNode>()
            .Any(label => label.Language == text.Language
                && label.Value.Equals(text.Value, StringComparison.OrdinalIgnoreCase));

    private static Uri Iri(ISparqlResult row, string name) => ((IUriNode)row[name]).Uri;

    private static string LocalName(Uri term) => term.Fragment.TrimStart('#');

    private static string? Text(ISparqlResult row, string name) =>
        row.HasValue(name) && row[name] is ILiteralNode literal ? literal.Value : null;
}

[JsonConverter(typeof(JsonStringEnumConverter<MappingStatus>))]
public enum MappingStatus { Candidate, Confirmed, Rejected, Manual }

public sealed record MappingDecision(
    ExternalEntity Entity,
    MappingStatus Status,
    decimal? Score,
    IReadOnlyList<LabelInput>? Labels = null,
    IReadOnlyList<LabelInput>? Definitions = null)
{
    public bool IsLink => Status is MappingStatus.Confirmed or MappingStatus.Manual;
}

/// <param name="Label">The entity's own name, when the decision recorded it.</param>
public sealed record MappingRecord(
    string Uri, string ConceptUri, string TargetUri,
    MappingStatus Status, string Source, decimal? Score, string DecidedAt,
    string? Label, string? Description)
{
    [JsonIgnore]
    public bool IsLink => Status is MappingStatus.Confirmed or MappingStatus.Manual;
}
