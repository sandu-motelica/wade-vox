using VDS.RDF.Query;

namespace Vox.RecommendationApi.Rdf;

/// <summary>
/// The recommendation service's only route to the triple store, and it is read-only.
///
/// Deliberately not a copy of the Core API's store. That one inserts, deletes,
/// replaces, validates against SHACL and describes resources; this one runs SELECT
/// and nothing else, against the SPARQL *query* endpoint. The update endpoint is not
/// configured here, is not read from configuration, and has no field to hold it --
/// so "the Core API is the only writer" is enforced by there being no code here that
/// could write, rather than by a convention someone has to keep.
///
/// Sharing a library with the Core API was the alternative. It would have dragged the
/// whole write path, the validator and the HTML parser into a service that needs none
/// of them, to save roughly a hundred lines. The duplication is the smaller cost and
/// the stronger boundary.
/// </summary>
public sealed class ReadOnlyRdfStore
{
    private readonly SparqlQueryLibrary _queries;
    private readonly Uri _queryEndpoint;
    private readonly TimeSpan _timeout;
    private readonly ILogger<ReadOnlyRdfStore> _logger;

    public ReadOnlyRdfStore(
        SparqlQueryLibrary queries, Configuration.RecommendationOptions options,
        ILogger<ReadOnlyRdfStore> logger)
    {
        _queries = queries;
        _queryEndpoint = new Uri(options.Fuseki.QueryEndpoint);
        _timeout = TimeSpan.FromSeconds(options.Fuseki.TimeoutSeconds);
        _logger = logger;
    }

    /// <summary>
    /// Runs a stored SELECT against exactly the graphs in <paramref name="scope"/>.
    ///
    /// The scope becomes the request's `default-graph-uri` set, so the dataset the
    /// query sees *is* what the caller is allowed to read. An empty scope returns no
    /// rows rather than querying everything: a user who owns nothing must not fall
    /// back to the union of every graph in the store.
    /// </summary>
    public async Task<SparqlResultSet> SelectAsync(
        string queryName, GraphScope scope, SparqlParameters? parameters = null,
        CancellationToken cancellationToken = default)
    {
        if (scope.IsEmpty)
        {
            _logger.LogInformation("Empty scope for {Query}; returning no rows", queryName);
            return new SparqlResultSet();
        }

        var query = _queries.Get(queryName);
        var text = (parameters ?? SparqlParameters.Empty).Apply(query);

        using var client = new HttpClient { Timeout = _timeout };
        var endpoint = new SparqlQueryClient(client, _queryEndpoint);

        foreach (var graph in scope.Graphs) endpoint.DefaultGraphs.Add(graph.AbsoluteUri);

        var started = System.Diagnostics.Stopwatch.StartNew();
        var results = await endpoint.QueryWithResultSetAsync(text, cancellationToken);

        _logger.LogInformation(
            "{Query} over {Graphs} graph(s) returned {Rows} row(s) in {Elapsed}ms",
            queryName, scope.Graphs.Count, results.Count, started.ElapsedMilliseconds);

        return results;
    }
}

/// <summary>
/// The set of named graphs one request may read. Value type on purpose: a scope is
/// computed once per request and passed down, never mutated by the code using it.
/// </summary>
public sealed class GraphScope
{
    private GraphScope(IReadOnlyList<Uri> graphs) => Graphs = graphs;

    public IReadOnlyList<Uri> Graphs { get; }
    public bool IsEmpty => Graphs.Count == 0;

    public static GraphScope Empty { get; } = new([]);

    public static GraphScope Of(IEnumerable<Uri> graphs) =>
        new(graphs.Distinct().OrderBy(g => g.AbsoluteUri, StringComparer.Ordinal).ToList());

    public bool Includes(Uri graph) => Graphs.Contains(graph);
}
