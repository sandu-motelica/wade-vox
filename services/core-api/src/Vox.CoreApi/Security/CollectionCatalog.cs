using VDS.RDF;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Security;

/// <summary>
/// Resolves which named graphs a user may read.
///
/// The ownership index lives in one dedicated graph, the **catalog**, separate from the
/// collection graphs it describes. This solves an otherwise circular problem: to know
/// which graphs a user owns we must query something, and querying the union of all
/// graphs to find out is exactly the thing authorization must not do.
///
/// The catalog holds only ownership edges — collection IRI, owner IRI, creation time.
/// It holds no labels, no terms and no contexts, so reading it reveals nothing about
/// anyone's vocabulary beyond the existence of a collection.
/// </summary>
public sealed class CollectionCatalog
{
    private readonly IRdfStore _store;
    private readonly VoxVocabulary _vocabulary;
    private readonly ILogger<CollectionCatalog> _logger;

    public CollectionCatalog(IRdfStore store, VoxVocabulary vocabulary, ILogger<CollectionCatalog> logger)
    {
        _store = store;
        _vocabulary = vocabulary;
        _logger = logger;
    }

    /// <summary>The single graph that holds the ownership index.</summary>
    public Uri CatalogGraph => new($"{_vocabulary.GraphNamespace}catalog");

    /// <summary>The scope containing only the catalog, used to query ownership itself.</summary>
    public GraphScope CatalogScope => GraphScope.Of(CatalogGraph);

    /// <summary>
    /// The graphs this user may read: the graphs of the collections they own.
    ///
    /// Returns <see cref="GraphScope.Empty"/> for a user who owns nothing, which is a
    /// normal state and not an error. Sharing a collection with another user is a P5
    /// concern; when it arrives it adds rows to the catalog, and nothing else changes.
    /// </summary>
    public async Task<GraphScope> ScopeForAsync(Uri ownerUri, CancellationToken cancellationToken = default)
    {
        var results = await _store.SelectAsync(
            "q11-owned-collections",
            SparqlParameters.Empty.WithUri("owner", ownerUri),
            CatalogScope,
            cancellationToken);

        var graphs = results.Results
            .Select(row => row.TryGetBoundValue("graph", out var node) && node is IUriNode graphNode
                ? graphNode.Uri
                : null)
            .Where(uri => uri is not null)
            .Select(uri => uri!)
            .ToList();

        // The owner's own profile graph is always in scope. It is derived from the
        // owner IRI rather than catalogued, which is as safe as the catalogue lookup
        // and for the same reason: both start from the IRI on a token this server
        // signed, so neither can be pointed at anyone else's data.
        graphs.Add(ProfileGraphFor(ownerUri));

        _logger.LogInformation(
            "Resolved scope for owner {OwnerUri}: {GraphCount} graph(s)", ownerUri, graphs.Count);

        return GraphScope.Of(graphs);
    }

    /// <summary>
    /// The collections a user owns, with the graph and creation time of each.
    ///
    /// Shares the one query with <see cref="ScopeForAsync"/>: the listing a user sees
    /// and the graphs they may read are the same fact, and deriving them separately
    /// is how the two drift apart.
    /// </summary>
    public async Task<IReadOnlyList<CatalogEntry>> ListForAsync(
        Uri ownerUri, CancellationToken cancellationToken = default)
    {
        var results = await _store.SelectAsync(
            "q11-owned-collections",
            SparqlParameters.Empty.WithUri("owner", ownerUri),
            CatalogScope,
            cancellationToken);

        return results.Results.Select(row => new CatalogEntry(
            Uri: row["collection"].ToString(),
            Graph: row["graph"].ToString(),
            Created: row.TryGetBoundValue("created", out var c) && c is ILiteralNode literal
                ? literal.Value
                : null)).ToList();
    }

    /// <summary>
    /// Every collection and its graph, for background maintenance only.
    ///
    /// <para>This is the one read in the service that deliberately has no owner, so it
    /// is deliberately not a <see cref="GraphScope"/>: it is a work list for the
    /// inference sweeper, which acts for no user and writes only a collection's own
    /// entailments back into that collection's own graph. Returning it as a list rather
    /// than a scope is what stops it from being handed to a request by accident.</para>
    ///
    /// <para>Scoped to the catalog graph, which holds ownership edges and no content.</para>
    /// </summary>
    public async Task<IReadOnlyList<CatalogEntry>> AllAsync(
        CancellationToken cancellationToken = default)
    {
        var results = await _store.SelectAsync(
            "q27-all-collections", SparqlParameters.Empty, CatalogScope, cancellationToken);

        return results.Results.Select(row => new CatalogEntry(
            Uri: row["collection"].ToString(),
            Graph: row["graph"].ToString(),
            Created: null)).ToList();
    }

    /// <summary>
    /// The graph holding one owner's profile: their stated preferences and the
    /// interactions the recommender learns from.
    ///
    /// Separate from the collection graphs so that deleting a collection never takes
    /// a profile with it, and so that a reader granted one collection in a later
    /// phase does not thereby see what its owner likes.
    /// </summary>
    public Uri ProfileGraphFor(Uri ownerUri) =>
        new($"{_vocabulary.GraphNamespace}profile/{LocalNameOf(ownerUri)}");

    /// <summary>The last path segment of an IRI: "…/id/user-9f2c" becomes "user-9f2c".</summary>
    public static string LocalNameOf(Uri uri)
    {
        var text = uri.AbsoluteUri;
        var cut = text.LastIndexOf('/');
        return cut >= 0 && cut < text.Length - 1 ? text[(cut + 1)..] : text;
    }

    /// <summary>
    /// Records that a user owns a collection. Called by the write path immediately
    /// after a collection graph is created; until this row exists the owner cannot
    /// read their own collection, which is the safe direction to fail in.
    /// </summary>
    public async Task RegisterAsync(
        Uri collectionUri, Uri collectionGraph, Uri ownerUri, DateTimeOffset created,
        CancellationToken cancellationToken = default)
    {
        var graph = new Graph();
        _vocabulary.ApplyPrefixes(graph);

        var collection = graph.CreateUriNode(collectionUri);

        graph.Assert(collection, graph.CreateUriNode(_vocabulary.InGraph), graph.CreateUriNode(collectionGraph));
        graph.Assert(collection, graph.CreateUriNode(new Uri(Ns.Dcterms + "creator")), graph.CreateUriNode(ownerUri));
        graph.Assert(collection, graph.CreateUriNode(new Uri(Ns.Dcterms + "created")),
            graph.CreateLiteralNode(created.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                new Uri(Ns.Xsd + "dateTime")));

        // The catalog is deliberately not SHACL-validated against the domain shapes:
        // it is an index, not domain data, and the domain shapes would (correctly)
        // complain that a bare collection IRI here has no title.
        await _store.InsertAsync(graph, CatalogGraph, cancellationToken);

        _logger.LogInformation(
            "Catalogued collection {CollectionUri} in {Graph} for owner {OwnerUri}",
            collectionUri, collectionGraph, ownerUri);
    }

    /// <summary>
    /// The graph of one collection, if this user may read it. Returns null otherwise,
    /// so a caller asking for someone else's collection gets the same answer as one
    /// asking for a collection that does not exist.
    /// </summary>
    public async Task<Uri?> ResolveReadableGraphAsync(
        Uri ownerUri, string collectionLocalName, CancellationToken cancellationToken = default)
    {
        var scope = await ScopeForAsync(ownerUri, cancellationToken);
        var graph = _vocabulary.GraphForCollection(collectionLocalName);
        return scope.Includes(graph) ? graph : null;
    }
}

/// <summary>One row of the ownership index.</summary>
public sealed record CatalogEntry(string Uri, string Graph, string? Created);
