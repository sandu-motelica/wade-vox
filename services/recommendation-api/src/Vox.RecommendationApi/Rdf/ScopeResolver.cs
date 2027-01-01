using VDS.RDF;

namespace Vox.RecommendationApi.Rdf;

/// <summary>
/// Works out which named graphs one caller may read.
///
/// This service resolves scope itself rather than asking the Core API or trusting a
/// forwarded header. A header can be written by anyone who reaches the service, so it
/// proves nothing about the caller, even between two of our own services.
///
/// The owner IRI comes from the token's signed `vox:owner` claim. This differs from
/// the Core API, which ignores that claim and looks the owner up in the account
/// record, and the difference is deliberate: the account record lives in the accounts
/// graph alongside password hashes, and a read-only recommender has no business
/// reading that graph for any reason. The claim is sound here because it was written
/// by the Core API and sealed with a key only these two services hold -- a caller
/// cannot alter it without producing a signature that fails validation. Trusting a
/// signed claim is not the same as trusting a header; the header had no signature.
/// </summary>
public sealed class ScopeResolver
{
    private readonly ReadOnlyRdfStore _store;
    private readonly string _graphNamespace;
    private readonly ILogger<ScopeResolver> _logger;

    public ScopeResolver(
        ReadOnlyRdfStore store, Configuration.RecommendationOptions options,
        ILogger<ScopeResolver> logger)
    {
        _store = store;
        var root = options.BaseUri.EndsWith('/') ? options.BaseUri : options.BaseUri + "/";
        _graphNamespace = $"{root}graph/";
        PublicTaxonomyScope = GraphScope.Of([new Uri($"{_graphNamespace}public/taxonomy")]);
        _logger = logger;
    }

    public Uri CatalogGraph => new($"{_graphNamespace}catalog");

    /// <summary>
    /// The shared taxonomy every recommendation comes from. Readable by everyone and
    /// changed only when an operator loads the seed.
    /// </summary>
    public GraphScope PublicTaxonomyScope { get; }

    public Uri ProfileGraphFor(Uri owner) => new($"{_graphNamespace}profile/{LocalNameOf(owner)}");

    public GraphScope ProfileScopeFor(Uri owner) => GraphScope.Of([ProfileGraphFor(owner)]);

    /// <summary>
    /// The collections a caller owns, plus the public taxonomy. Used only to find which
    /// public concepts the caller already has; candidates come from the taxonomy alone.
    /// </summary>
    public async Task<GraphScope> OwnedScopeForAsync(Uri owner, CancellationToken cancellationToken = default)
    {
        var results = await _store.SelectAsync(
            "q11-owned-collections",
            GraphScope.Of([CatalogGraph]),
            SparqlParameters.Empty.WithUri("owner", owner),
            cancellationToken);

        var graphs = new List<Uri>(PublicTaxonomyScope.Graphs);

        foreach (var row in results)
        {
            if (row.TryGetBoundValue("graph", out var node) && node is IUriNode graph)
                graphs.Add(graph.Uri);
        }

        _logger.LogInformation("Read scope: {Count} graph(s) including the public taxonomy", graphs.Count);
        return GraphScope.Of(graphs);
    }

    internal static string LocalNameOf(Uri uri)
    {
        var text = uri.AbsoluteUri;
        var cut = text.LastIndexOf('/');
        return cut >= 0 && cut < text.Length - 1 ? text[(cut + 1)..] : text;
    }
}
