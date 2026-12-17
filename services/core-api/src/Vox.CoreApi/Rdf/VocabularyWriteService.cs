using VDS.RDF;
using Vox.CoreApi.Models;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Rdf;

/// <summary>
/// Builds and persists the RDF for collections and concepts.
///
/// Every write follows the same three steps: build an in-memory graph, validate it
/// against the SHACL shapes, then insert it. Nothing is written if validation fails,
/// so the store never contains a graph that violates the model.
///
/// Each collection lives in its own named graph. That is the authorization boundary:
/// a query is scoped to the graphs the caller may read, rather than filtering rows
/// after the fact.
/// </summary>
public sealed class VocabularyWriteService
{
    private readonly IRdfStore _store;
    private readonly ShaclValidator _validator;
    private readonly VoxVocabulary _vocabulary;
    private readonly ILogger<VocabularyWriteService> _logger;

    public VocabularyWriteService(
        IRdfStore store,
        ShaclValidator validator,
        VoxVocabulary vocabulary,
        ILogger<VocabularyWriteService> logger)
    {
        _store = store;
        _validator = validator;
        _vocabulary = vocabulary;
        _logger = logger;
    }

    /// <summary>The named graph that holds one collection and everything in it.</summary>
    public Uri GraphForCollection(string collectionLocalName) =>
        new($"{_vocabulary.IdNamespace.Replace("/id/", "/graph/")}collection/{collectionLocalName}");

    public async Task<CollectionResponse> CreateCollectionAsync(
        CreateCollectionRequest request, CancellationToken cancellationToken = default)
    {
        var localName = VoxUri.Mint(VoxUri.CollectionPrefix);
        var collectionUri = _vocabulary.Id(localName);
        var ownerUri = _vocabulary.Id(VoxUri.Deterministic(VoxUri.UserPrefix, request.OwnerIdentifier));
        var created = DateTimeOffset.UtcNow;

        var graph = new Graph();
        _vocabulary.ApplyPrefixes(graph);
        var f = graph;

        var collection = f.CreateUriNode(collectionUri);
        var owner = f.CreateUriNode(ownerUri);

        graph.Assert(collection, f.CreateUriNode(new Uri(Ns.Rdf + "type")),
            f.CreateUriNode(new Uri(Ns.Skos + "ConceptScheme")));
        graph.Assert(collection, f.CreateUriNode(new Uri(Ns.Dcterms + "title")),
            f.CreateLiteralNode(request.TitleEn, "en"));

        if (!string.IsNullOrWhiteSpace(request.TitleRo))
            graph.Assert(collection, f.CreateUriNode(new Uri(Ns.Dcterms + "title")),
                f.CreateLiteralNode(request.TitleRo, "ro"));

        if (!string.IsNullOrWhiteSpace(request.Description))
            graph.Assert(collection, f.CreateUriNode(new Uri(Ns.Dcterms + "description")),
                f.CreateLiteralNode(request.Description, "en"));

        graph.Assert(collection, f.CreateUriNode(new Uri(Ns.Dcterms + "created")),
            f.CreateLiteralNode(created.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                new Uri(Ns.Xsd + "dateTime")));
        graph.Assert(collection, f.CreateUriNode(new Uri(Ns.Dcterms + "creator")), owner);
        graph.Assert(collection, f.CreateUriNode(new Uri(Ns.Dcterms + "license")),
            f.CreateUriNode(new Uri("https://creativecommons.org/licenses/by/4.0/")));

        // The owner resource must exist and satisfy the Person shape, which forbids
        // personal data: only a pseudonymous identifier is stored.
        graph.Assert(owner, f.CreateUriNode(new Uri(Ns.Rdf + "type")),
            f.CreateUriNode(new Uri(Ns.Schema + "Person")));
        graph.Assert(owner, f.CreateUriNode(new Uri(Ns.Schema + "identifier")),
            f.CreateLiteralNode(request.OwnerIdentifier));

        _validator.EnsureValid(graph);
        await _store.InsertAsync(graph, GraphForCollection(localName), cancellationToken);

        _logger.LogInformation("Created collection {CollectionUri}", collectionUri);

        var titles = new Dictionary<string, string> { ["en"] = request.TitleEn };
        if (!string.IsNullOrWhiteSpace(request.TitleRo)) titles["ro"] = request.TitleRo!;

        return new CollectionResponse(localName, collectionUri.AbsoluteUri, titles,
            request.Description, created, 0);
    }

    public async Task<ConceptResponse> CreateConceptAsync(
        string collectionLocalName,
        CreateConceptRequest request,
        CancellationToken cancellationToken = default)
    {
        var collectionUri = _vocabulary.Id(collectionLocalName);
        var localName = VoxUri.Mint(VoxUri.ConceptPrefix);
        var conceptUri = _vocabulary.Id(localName);

        var graph = new Graph();
        _vocabulary.ApplyPrefixes(graph);
        var f = graph;

        var concept = f.CreateUriNode(conceptUri);
        graph.Assert(concept, f.CreateUriNode(new Uri(Ns.Rdf + "type")),
            f.CreateUriNode(new Uri(Ns.Skos + "Concept")));
        graph.Assert(concept, f.CreateUriNode(new Uri(Ns.Skos + "inScheme")),
            f.CreateUriNode(collectionUri));

        foreach (var label in request.PrefLabels)
            graph.Assert(concept, f.CreateUriNode(new Uri(Ns.Skos + "prefLabel")),
                f.CreateLiteralNode(label.Value, label.Language));

        foreach (var label in request.AltLabels ?? [])
            graph.Assert(concept, f.CreateUriNode(new Uri(Ns.Skos + "altLabel")),
                f.CreateLiteralNode(label.Value, label.Language));

        foreach (var definition in request.Definitions ?? [])
            graph.Assert(concept, f.CreateUriNode(new Uri(Ns.Skos + "definition")),
                f.CreateLiteralNode(definition.Value, definition.Language));

        foreach (var broader in request.BroaderConceptUris ?? [])
            graph.Assert(concept, f.CreateUriNode(new Uri(Ns.Skos + "broader")),
                f.CreateUriNode(RequireAbsolute(broader, nameof(request.BroaderConceptUris))));

        foreach (var related in request.RelatedConceptUris ?? [])
            graph.Assert(concept, f.CreateUriNode(new Uri(Ns.Skos + "related")),
                f.CreateUriNode(RequireAbsolute(related, nameof(request.RelatedConceptUris))));

        // SHACL validates a data graph, not a payload. The ConceptShape requires
        // skos:inScheme to resolve to a skos:ConceptScheme, and the ConceptSchemeShape
        // then judges that scheme on its title, creation date and owner. Validating the
        // payload alone would either fail the sh:class check (scheme type absent) or,
        // if the type were restated, fail the scheme shape on triples this payload was
        // never responsible for. So the collection's stored description is merged in
        // for validation, and only the payload is written.
        var namedGraph = GraphForCollection(collectionLocalName);
        var collectionDescription = await _store.DescribeAsync(collectionUri, namedGraph, cancellationToken);

        if (collectionDescription.IsEmpty)
            throw new CollectionNotFoundException(collectionUri);

        var validationGraph = new Graph();
        validationGraph.Merge(graph);
        validationGraph.Merge(collectionDescription);

        _validator.EnsureValid(validationGraph);
        await _store.InsertAsync(graph, namedGraph, cancellationToken);

        _logger.LogInformation(
            "Created concept {ConceptUri} in collection {CollectionUri}", conceptUri, collectionUri);

        return new ConceptResponse(localName, conceptUri.AbsoluteUri,
            request.PrefLabels, request.AltLabels ?? [], collectionUri.AbsoluteUri);
    }

    private static Uri RequireAbsolute(string value, string parameterName)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            throw new ArgumentException($"'{value}' is not an absolute IRI.", parameterName);
        return uri;
    }
}

/// <summary>Raised when a write references a collection that does not exist.</summary>
public sealed class CollectionNotFoundException : Exception
{
    public CollectionNotFoundException(Uri collectionUri)
        : base($"Collection '{collectionUri}' does not exist.")
    {
        CollectionUri = collectionUri;
    }

    public Uri CollectionUri { get; }
}
