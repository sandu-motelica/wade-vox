using VDS.RDF;
using VDS.RDF.Query;

namespace Vox.CoreApi.Rdf;

/// <summary>
/// The triple store seam. Narrow on purpose: everything the application does to RDF
/// goes through these four operations, which makes it possible to state and test the
/// rule that the Core API is the only writer.
/// </summary>
public interface IRdfStore
{
    Task<SparqlResultSet> SelectAsync(
        string queryName, SparqlParameters parameters, CancellationToken cancellationToken = default);

    Task<IGraph> ConstructAsync(
        string queryName, SparqlParameters parameters, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts a validated graph. Implementations must reject a graph that has not
    /// passed SHACL validation; the validation itself happens in the write path, not
    /// here, so that the error can be reported with the offending triples.
    /// </summary>
    Task InsertAsync(IGraph graph, Uri? namedGraph = null, CancellationToken cancellationToken = default);

    Task<bool> AskAsync(string sparqlAsk, SparqlParameters parameters, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the triples that describe one resource inside one named graph.
    ///
    /// Needed by the write path: SHACL validates a data graph, and a payload graph on
    /// its own is not the data graph. A concept's payload references its collection,
    /// so the collection's existing description has to be merged in before validating,
    /// or the shapes would judge the collection on triples the payload never claimed
    /// to carry.
    /// </summary>
    Task<IGraph> DescribeAsync(Uri subject, Uri namedGraph, CancellationToken cancellationToken = default);

    Task<StoreHealth> CheckHealthAsync(CancellationToken cancellationToken = default);
}

public sealed record StoreHealth(bool Reachable, long? TripleCount, string? Error);
