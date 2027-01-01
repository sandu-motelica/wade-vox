using VDS.RDF;
using Vox.CoreApi.Models;
using Vox.CoreApi.Reasoning;
using Vox.CoreApi.Security;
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
    private readonly CollectionCatalog _catalog;
    private readonly InferenceService _inference;
    private readonly ILogger<VocabularyWriteService> _logger;

    public VocabularyWriteService(
        IRdfStore store,
        ShaclValidator validator,
        VoxVocabulary vocabulary,
        CollectionCatalog catalog,
        InferenceService inference,
        ILogger<VocabularyWriteService> logger)
    {
        _store = store;
        _validator = validator;
        _vocabulary = vocabulary;
        _catalog = catalog;
        _inference = inference;
        _logger = logger;
    }

    /// <summary>
    /// The named graph that holds one collection and everything in it.
    ///
    /// Delegates to the vocabulary so there is one definition of a collection's graph
    /// IRI. Two definitions that agree today are two that can disagree tomorrow, and
    /// here a disagreement means data written where authorization will not look.
    /// </summary>
    public Uri GraphForCollection(string collectionLocalName) =>
        _vocabulary.GraphForCollection(collectionLocalName);

    /// <summary>
    /// Creates a collection owned by the authenticated caller.
    ///
    /// The owner is taken from <paramref name="owner"/> -- the identity the request
    /// arrived with -- and never from the request body. A body-supplied owner would
    /// let any caller create a collection in someone else's name, and, because
    /// ownership is what the authorization scope is built from, read it back by
    /// claiming that name afterwards.
    /// </summary>
    public async Task<CollectionResponse> CreateCollectionAsync(
        CreateCollectionRequest request, Uri ownerUri, CancellationToken cancellationToken = default)
    {
        var localName = VoxUri.Mint(VoxUri.CollectionPrefix);
        var collectionUri = _vocabulary.Id(localName);
        var created = DateTimeOffset.UtcNow;

        var titles = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(request.TitleEn)) titles["en"] = request.TitleEn;
        if (!string.IsNullOrWhiteSpace(request.TitleRo)) titles["ro"] = request.TitleRo;

        var graph = new Graph();
        _vocabulary.ApplyPrefixes(graph);
        var f = graph;

        var collection = f.CreateUriNode(collectionUri);
        var ownerNode = f.CreateUriNode(ownerUri);

        graph.Assert(collection, f.CreateUriNode(new Uri(Ns.Rdf + "type")),
            f.CreateUriNode(new Uri(Ns.Skos + "ConceptScheme")));
        foreach (var (language, title) in titles)
            graph.Assert(collection, f.CreateUriNode(new Uri(Ns.Dcterms + "title")),
                f.CreateLiteralNode(title, language));

        // In the language of the title; English when there are two.
        if (!string.IsNullOrWhiteSpace(request.Description))
            graph.Assert(collection, f.CreateUriNode(new Uri(Ns.Dcterms + "description")),
                f.CreateLiteralNode(request.Description, titles.ContainsKey("en") ? "en" : "ro"));

        graph.Assert(collection, f.CreateUriNode(new Uri(Ns.Dcterms + "created")),
            f.CreateLiteralNode(created.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                new Uri(Ns.Xsd + "dateTime")));
        graph.Assert(collection, f.CreateUriNode(new Uri(Ns.Dcterms + "creator")), ownerNode);
        graph.Assert(collection, f.CreateUriNode(new Uri(Ns.Dcterms + "license")),
            f.CreateUriNode(new Uri("https://creativecommons.org/licenses/by/4.0/")));

        // The owner resource must exist and satisfy the Person shape, which forbids
        // personal data: only a pseudonymous identifier is stored.
        graph.Assert(ownerNode, f.CreateUriNode(new Uri(Ns.Rdf + "type")),
            f.CreateUriNode(new Uri(Ns.Schema + "Person")));
        // The opaque local name of the owner IRI, not the name they log in with.
        // The shape requires an identifier; it does not require a *recognisable* one,
        // and a collection export is a file people pass around.
        graph.Assert(ownerNode, f.CreateUriNode(new Uri(Ns.Schema + "identifier")),
            f.CreateLiteralNode(CollectionCatalog.LocalNameOf(ownerUri)));

        _validator.EnsureValid(graph);

        var collectionGraph = GraphForCollection(localName);
        await _store.InsertAsync(graph, collectionGraph, cancellationToken);

        // Only now is the collection reachable: until the catalog records ownership,
        // the owner's scope does not include this graph and they cannot read it. That
        // ordering is deliberate -- a failure here leaves a collection nobody can
        // read, which is far safer than one everybody can.
        await _catalog.RegisterAsync(collectionUri, collectionGraph, ownerUri, created, cancellationToken);

        _logger.LogInformation(
            "Created collection {CollectionUri} in {Graph} for {OwnerUri}",
            collectionUri, collectionGraph, ownerUri);

        return new CollectionResponse(localName, collectionUri.AbsoluteUri, titles,
            request.Description, created, 0);
    }

    /// <param name="describe">Adds more triples about the new concept to the same write.</param>
    public async Task<ConceptResponse> CreateConceptAsync(
        string collectionLocalName,
        CreateConceptRequest request,
        Uri? assertedBy = null,
        CancellationToken cancellationToken = default,
        Action<IGraph, Uri>? describe = null)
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
        // When the term was added, so recommendations can tell a new interest from an old one.
        graph.Assert(concept, f.CreateUriNode(new Uri(Ns.Dcterms + "created")),
            f.CreateLiteralNode(DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                new Uri(Ns.Xsd + "dateTime")));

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
        {
            var target = f.CreateUriNode(
                RequireAbsolute(broader, nameof(request.BroaderConceptUris)));
            var predicate = f.CreateUriNode(new Uri(Ns.Skos + "broader"));
            graph.Assert(concept, predicate, target);
            _vocabulary.MarkAsserted(graph, conceptUri, predicate.Uri, target.Uri, assertedBy);
        }

        foreach (var related in request.RelatedConceptUris ?? [])
        {
            var target = f.CreateUriNode(
                RequireAbsolute(related, nameof(request.RelatedConceptUris)));
            var predicate = f.CreateUriNode(new Uri(Ns.Skos + "related"));
            graph.Assert(concept, predicate, target);
            _vocabulary.MarkAsserted(graph, conceptUri, predicate.Uri, target.Uri, assertedBy);
        }

        describe?.Invoke(graph, conceptUri);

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

        await _store.AddReferencedConceptsAsync(validationGraph, namedGraph, cancellationToken);

        _validator.EnsureValid(validationGraph);
        await _store.InsertAsync(graph, namedGraph, cancellationToken);

        // A new concept can carry skos:broader and skos:related, so entailments that
        // were complete a moment ago may now be missing. Marked rather than
        // recomputed: marking is one triple, recomputing is a few hundred
        // milliseconds, and a write should not pay for a reasoner.
        await _inference.MarkStaleAsync(namedGraph, collectionUri, cancellationToken);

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
