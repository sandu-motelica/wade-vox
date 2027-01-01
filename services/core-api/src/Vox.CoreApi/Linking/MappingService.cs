using Microsoft.Extensions.Logging;
using VDS.RDF;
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
/// resources rather than as a bare skos:exactMatch triple.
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

    /// <summary>
    /// Writes one decision.
    ///
    /// The mapping IRI is derived from the concept and the target rather than minted
    /// fresh, so deciding twice about the same pair updates one resource instead of
    /// accumulating a history of contradictory mappings that no query can resolve.
    /// </summary>
    /// <param name="namedGraph">
    /// The graph the caller was already authorized to read, passed in rather than
    /// re-derived here. Deriving it twice is how the two copies drift apart, and the
    /// copy that matters is the one authorization checked.
    /// </param>
    public async Task<MappingRecord> DecideAsync(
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

        var target = RequireAbsolute(decision.TargetUri, nameof(decision.TargetUri));

        var graph = new Graph();
        _vocabulary.ApplyPrefixes(graph);
        var mappingUri = Describe(graph, conceptUri, target, decision, ownerUri);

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

        // A rejection also withdraws the SKOS link an earlier confirmation wrote, or the
        // concept would go on being published as that entity. Links to other targets
        // stay, and so do labels and definitions: nothing records whether they came from
        // the source or from the user.
        var withdrawn = new Graph();
        if (decision.Status == MappingStatus.Rejected)
        {
            withdrawn.Assert(withdrawn.CreateUriNode(conceptUri),
                withdrawn.CreateUriNode(new Uri(Ns.Skos + "exactMatch")),
                withdrawn.CreateUriNode(target));
        }

        // Replace rather than add: deciding again about the same pair supersedes the
        // earlier decision instead of sitting beside it.
        await _store.ReplaceSubjectAsync(mappingUri, graph, namedGraph, withdrawn, cancellationToken);

        _logger.LogInformation(
            "Recorded a {Status} mapping for {Concept} in {Graph}",
            decision.Status, conceptUri, namedGraph);

        return new MappingRecord(
            mappingUri.AbsoluteUri, conceptUri.AbsoluteUri, target.AbsoluteUri,
            decision.Status.ToString(), decision.Source, decision.Score,
            DateTimeOffset.UtcNow.ToString("O"));
    }

    /// <summary>
    /// Adds one decision to a graph: the mapping with its provenance and, when it is
    /// positive, the SKOS link. Returns the mapping's IRI. Nothing is stored here.
    /// </summary>
    public Uri Describe(IGraph graph, Uri conceptUri, Uri target, MappingDecision decision, Uri ownerUri)
    {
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
            graph.CreateUriNode(SourceUri(decision.Source)));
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
        if (decision.Status is MappingStatus.Confirmed or MappingStatus.Manual)
        {
            graph.Assert(graph.CreateUriNode(conceptUri),
                graph.CreateUriNode(new Uri(Ns.Skos + "exactMatch")),
                graph.CreateUriNode(target));

            // Labels and a definition from the knowledge source, in whatever languages
            // it gave them. This is what makes the mapping useful rather than decorative:
            // a Romanian user gets the Romanian label the source knows.
            foreach (var label in decision.Labels ?? [])
            {
                if (string.IsNullOrWhiteSpace(label.Value)) continue;
                graph.Assert(graph.CreateUriNode(conceptUri),
                    graph.CreateUriNode(new Uri(Ns.Skos + "altLabel")),
                    graph.CreateLiteralNode(label.Value, label.Language));
            }

            foreach (var definition in decision.Definitions ?? [])
            {
                if (string.IsNullOrWhiteSpace(definition.Value)) continue;
                graph.Assert(graph.CreateUriNode(conceptUri),
                    graph.CreateUriNode(new Uri(Ns.Skos + "definition")),
                    graph.CreateLiteralNode(definition.Value, definition.Language));
            }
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

    private Uri SourceUri(string source) => source.ToLowerInvariant() switch
    {
        "wikidata" => _vocabulary.SourceWikidata,
        "dbpedia" => _vocabulary.SourceDBpedia,
        "schemaorg" or "schema.org" => _vocabulary.SourceSchemaOrg,
        _ => _vocabulary.SourceLocal,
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

    private static Uri RequireAbsolute(string value, string parameterName)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException(
                $"'{value}' is not an absolute http(s) IRI.", parameterName);
        }
        return uri;
    }
}

public enum MappingStatus { Candidate, Confirmed, Rejected, Manual }

public sealed record MappingDecision(
    string TargetUri,
    MappingStatus Status,
    string Source,
    decimal? Score,
    IReadOnlyList<Models.LabelInput>? Labels = null,
    IReadOnlyList<Models.LabelInput>? Definitions = null);

public sealed record MappingRecord(
    string Uri, string ConceptUri, string TargetUri,
    string Status, string Source, decimal? Score, string DecidedAt);
