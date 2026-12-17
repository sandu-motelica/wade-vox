namespace Vox.CoreApi.Security;

/// <summary>
/// The exact set of named graphs a request is allowed to read.
///
/// This is the authorization boundary, and it is enforced at the SPARQL protocol
/// level: the scope becomes the <c>default-graph-uri</c> parameters of the request, so
/// the query's dataset *is* the allowed set. A query cannot reach outside its scope
/// even if the query text is wrong, because the triples it could match are not in the
/// dataset the endpoint assembled.
///
/// This deliberately does not use the store's union default graph. That union contains
/// every user's data; filtering it after the fact would mean one forgotten FILTER is a
/// cross-user data leak. Measured on the running store: an unscoped query sees 387
/// triples, the same query scoped to one collection sees 206, and scoped to a graph the
/// caller does not own, 0.
///
/// <see cref="Empty"/> is a real, meaningful value: a user who owns nothing. A query
/// with an empty scope is never sent to the store at all; it returns no results.
/// </summary>
public sealed class GraphScope
{
    private readonly HashSet<Uri> _graphs;

    private GraphScope(IEnumerable<Uri> graphs) =>
        _graphs = new HashSet<Uri>(graphs);

    public static GraphScope Empty { get; } = new(Array.Empty<Uri>());

    public static GraphScope Of(params Uri[] graphs) => new(graphs);

    public static GraphScope Of(IEnumerable<Uri> graphs) => new(graphs);

    public IReadOnlyCollection<Uri> Graphs => _graphs;

    public bool IsEmpty => _graphs.Count == 0;

    public bool Includes(Uri graph) => _graphs.Contains(graph);

    /// <summary>
    /// Narrows the scope to a single graph, or returns <see cref="Empty"/> when the
    /// caller may not read it. Used when a request names a specific collection: the
    /// result is the intersection of "what was asked for" and "what is allowed", never
    /// just "what was asked for".
    /// </summary>
    public GraphScope Restrict(Uri graph) =>
        Includes(graph) ? Of(graph) : Empty;

    public override string ToString() =>
        IsEmpty ? "(no graphs)" : string.Join(", ", _graphs.Select(g => g.AbsoluteUri));
}
