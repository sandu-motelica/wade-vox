using VDS.RDF;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Security;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.LinkedData;

/// <summary>
/// Publishing and withdrawing collections.
///
/// <para>Visibility is written into the <b>catalog</b> graph, beside the ownership
/// edge, and never into the collection's own graph. The reasoning is the same one that
/// put <c>vox:inGraph</c> there: a collection must not be able to state that it is
/// public, because that is the fact publication is decided on. If the statement lived
/// inside the collection graph, then anything able to write a triple into a collection
/// — an import, a malformed extraction payload, a future bulk endpoint — could publish
/// it. Keeping it in the catalog means publication is only ever the result of a call
/// to this service by an authenticated owner.</para>
///
/// <para>Private is the default and is represented by the <i>absence</i> of a
/// statement, so no code path can publish something by failing to set a field.</para>
/// </summary>
public sealed class SharingService
{
    private readonly IRdfStore _store;
    private readonly CollectionCatalog _catalog;
    private readonly VoxVocabulary _vocabulary;
    private readonly ILogger<SharingService> _logger;

    public SharingService(
        IRdfStore store, CollectionCatalog catalog, VoxVocabulary vocabulary,
        ILogger<SharingService> logger)
    {
        _store = store;
        _catalog = catalog;
        _vocabulary = vocabulary;
        _logger = logger;
    }

    /// <summary>
    /// Publishes or withdraws a collection the caller owns.
    ///
    /// Ownership is re-checked here against the catalog rather than taken from the
    /// request, so a caller cannot publish a collection by naming someone else's.
    /// Returns null when the caller does not own it — the same answer as for a
    /// collection that does not exist.
    /// </summary>
    public async Task<ShareState?> SetVisibilityAsync(
        Uri ownerUri, string collectionLocalName, bool makePublic,
        CancellationToken cancellationToken = default)
    {
        var graph = await _catalog.ResolveReadableGraphAsync(ownerUri, collectionLocalName, cancellationToken);
        if (graph is null) return null;

        var collection = _vocabulary.Id(collectionLocalName);

        // Remove any previous statement first, so that publishing twice does not leave
        // two visibility values, and so withdrawing leaves no stale publishedAt behind.
        await _store.DeletePropertyAsync(collection, _vocabulary.Visibility, _catalog.CatalogGraph, cancellationToken);
        await _store.DeletePropertyAsync(collection, _vocabulary.PublishedAt, _catalog.CatalogGraph, cancellationToken);

        if (!makePublic)
        {
            _logger.LogInformation("Withdrew {Collection} from publication", collection);
            return new ShareState(collection.AbsoluteUri, false, null);
        }

        var now = DateTimeOffset.UtcNow;
        var payload = new Graph();
        _vocabulary.ApplyPrefixes(payload);

        var subject = payload.CreateUriNode(collection);
        payload.Assert(subject, payload.CreateUriNode(_vocabulary.Visibility),
            payload.CreateUriNode(_vocabulary.VisibilityPublic));
        payload.Assert(subject, payload.CreateUriNode(_vocabulary.PublishedAt),
            payload.CreateLiteralNode(now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                new Uri(Ns.Xsd + "dateTime")));

        await _store.InsertAsync(payload, _catalog.CatalogGraph, cancellationToken);

        _logger.LogInformation("Published {Collection}", collection);
        return new ShareState(collection.AbsoluteUri, true, now);
    }

    /// <summary>
    /// Whether one collection is published, read from the catalog.
    ///
    /// Used by the public endpoints before any content is fetched. It runs against the
    /// catalog scope alone, so answering "is this public" never touches the data it
    /// guards.
    /// </summary>
    public async Task<bool> IsPublicAsync(string collectionLocalName, CancellationToken cancellationToken = default)
    {
        var published = await PublicGraphsAsync(cancellationToken);
        return published.ContainsKey(_vocabulary.GraphForCollection(collectionLocalName).AbsoluteUri);
    }

    /// <summary>
    /// Every published collection, as graph IRI to collection IRI.
    ///
    /// This is the public read scope, and the exact counterpart of
    /// <see cref="CollectionCatalog.ScopeForAsync"/>: both derive the set of readable
    /// graphs from the catalog, one from ownership and one from publication.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> PublicGraphsAsync(
        CancellationToken cancellationToken = default)
    {
        var results = await _store.SelectAsync(
            "q18-public-collections", SparqlParameters.Empty, _catalog.CatalogScope, cancellationToken);

        var published = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in results.Results)
        {
            if (row.TryGetBoundValue("graph", out var g) && g is IUriNode graphNode &&
                row.TryGetBoundValue("collection", out var c) && c is IUriNode collectionNode)
            {
                published[graphNode.Uri.AbsoluteUri] = collectionNode.Uri.AbsoluteUri;
            }
        }

        return published;
    }

    /// <summary>
    /// The scope a request with no credentials may read: the published graphs, and
    /// nothing else.
    ///
    /// Returns <see cref="GraphScope.Empty"/> when nothing is published, which makes
    /// every public query return no rows. That is the correct failure direction: with
    /// an empty graph list the store is asked for nothing rather than for everything.
    /// </summary>
    public async Task<GraphScope> PublicScopeAsync(CancellationToken cancellationToken = default)
    {
        var published = await PublicGraphsAsync(cancellationToken);
        return published.Count == 0
            ? GraphScope.Empty
            : GraphScope.Of(published.Keys.Select(uri => new Uri(uri)).ToList());
    }

    /// <summary>The visibility of one collection the caller owns, for the dashboard.</summary>
    public async Task<ShareState?> GetAsync(
        Uri ownerUri, string collectionLocalName, CancellationToken cancellationToken = default)
    {
        var graph = await _catalog.ResolveReadableGraphAsync(ownerUri, collectionLocalName, cancellationToken);
        if (graph is null) return null;

        var collection = _vocabulary.Id(collectionLocalName);
        var results = await _store.SelectAsync(
            "q18-public-collections", SparqlParameters.Empty, _catalog.CatalogScope, cancellationToken);

        foreach (var row in results.Results)
        {
            if (row.TryGetBoundValue("collection", out var c) && c is IUriNode node &&
                node.Uri.AbsoluteUri == collection.AbsoluteUri)
            {
                DateTimeOffset? published = row.TryGetBoundValue("published", out var p) &&
                                            p is ILiteralNode literal &&
                                            DateTimeOffset.TryParse(literal.Value, out var parsed)
                    ? parsed
                    : null;
                return new ShareState(collection.AbsoluteUri, true, published);
            }
        }

        return new ShareState(collection.AbsoluteUri, false, null);
    }
}

/// <summary>Whether a resource is published, and since when.</summary>
public sealed record ShareState(string Uri, bool IsPublic, DateTimeOffset? PublishedAt);
