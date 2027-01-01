using VDS.RDF;
using VDS.RDF.Query;
using Vox.CoreApi.Security;

namespace Vox.CoreApi.Rdf;

/// <summary>
/// The triple store seam. Narrow on purpose: everything the application does to RDF
/// goes through these operations, which makes it possible to state and test the rule
/// that the Core API is the only writer.
///
/// Every read takes a <see cref="GraphScope"/>. There is no overload without one, so
/// a caller cannot forget to apply authorization: the compiler asks for the scope.
/// The scope is applied as SPARQL protocol `default-graph-uri` parameters, which means
/// the endpoint assembles a dataset from exactly those graphs and the store's union
/// default graph is never consulted.
/// </summary>
public interface IRdfStore
{
    Task<SparqlResultSet> SelectAsync(
        string queryName, SparqlParameters parameters, GraphScope scope,
        CancellationToken cancellationToken = default);

    Task<IGraph> ConstructAsync(
        string queryName, SparqlParameters parameters, GraphScope scope,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts a validated graph. Implementations must reject a graph that has not
    /// passed SHACL validation; the validation itself happens in the write path, not
    /// here, so that the error can be reported with the offending triples.
    /// </summary>
    Task InsertAsync(IGraph graph, Uri? namedGraph = null, CancellationToken cancellationToken = default);

    Task<bool> AskAsync(string sparqlAsk, SparqlParameters parameters, GraphScope scope,
        CancellationToken cancellationToken = default);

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

    /// <summary>
    /// Replaces all triples about a subject inside one named graph. Used to correct a
    /// resource without rewriting the whole collection.
    /// </summary>
    /// <summary>
    /// Removes every term occurrence derived from one page inside one named graph.
    ///
    /// Re-extracting a page must replace what that page contributed, not add a second
    /// copy of it. Without this, extracting the same article twice doubles every
    /// term's mention count — the concepts stay single because their IRIs are derived
    /// from the term, but the occurrences would accumulate.
    /// </summary>
    Task DeleteOccurrencesFromPageAsync(Uri page, Uri namedGraph,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces everything stated about one subject, in a single update.
    /// </summary>
    Task ReplaceSubjectAsync(Uri subject, IGraph replacement, Uri namedGraph,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the decision about one concept and one external entity, or removes it when
    /// there is no new one, in a single update.
    ///
    /// What the earlier decision gave the concept goes with it: the SKOS link, and the names
    /// and definitions the mapping repeats, unless another mapping of the concept repeats
    /// them too.
    /// </summary>
    Task ReplaceMappingAsync(Uri concept, Uri target, IGraph? decision, Uri namedGraph,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes every triple with this subject inside one named graph.
    ///
    /// Scoped to the graph, so it cannot reach another collection even if a caller
    /// supplies a subject IRI from one. Triples that merely *point at* the subject are
    /// left alone: a caller that wants those gone has to say so, because silently
    /// removing inbound references would delete parts of resources the caller did not
    /// name.
    /// </summary>
    Task DeleteSubjectAsync(Uri subject, Uri namedGraph, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes every value of one property on one subject, leaving the subject's
    /// other statements untouched.
    ///
    /// Needed because withdrawing a published collection must delete exactly its
    /// visibility statement. DeleteSubjectAsync would also take the ownership edge
    /// with it, so un-publishing would orphan the collection from its owner -- the
    /// data would survive and become unreachable, which is a worse outcome than the
    /// one being prevented.
    /// </summary>
    Task DeletePropertyAsync(Uri subject, Uri predicate, Uri namedGraph,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes one relation between two concepts together with every reified statement
    /// about it, whether it records an assertion, a rejection or a rule.
    /// </summary>
    Task DeleteRelationAsync(Uri subject, Uri predicate, Uri target, Uri namedGraph,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a concept and everything that exists only to describe it: its
    /// occurrences, its mappings and the statements about its relations.
    ///
    /// A plain subject delete would leave orphans -- occurrence and mapping resources
    /// whose subject no longer exists -- which SHACL would not catch, because an
    /// orphan violates no shape, and which would then surface in exports as dangling
    /// references. Deleting a concept means deleting what was said about it.
    /// </summary>
    Task DeleteConceptAsync(Uri concept, Uri namedGraph, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a collection completely: its named graph, and everything the catalog
    /// states about it, in a single update.
    /// </summary>
    Task DeleteCollectionAsync(Uri collection, Uri collectionGraph, Uri catalogGraph,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes every triple in a graph that a rule produced, together with the
    /// reifications that marked it, and reports how many plain triples went.
    ///
    /// This is the counterpart of materialization: it is what makes entailments
    /// recomputable rather than permanent. It is reachable only because every
    /// inferred triple was marked when it was written -- an unmarked derived triple
    /// is indistinguishable from a curator's own statement and could not be retracted
    /// without guessing.
    ///
    /// <para>One case is deliberately lossy. If a curator has since asserted by hand
    /// the very triple a rule had already derived, the store holds one triple, not
    /// two, and this removes it. The fact survives, because the rule that derived it
    /// still fires on the next materialization; what is lost is the record that a
    /// person also claimed it. Keeping the assertion instead would mean writing
    /// inferred triples into a separate graph, which this project rejects for the
    /// reason given on <c>InferenceService</c>.</para>
    /// </summary>
    Task<int> DeleteInferredAsync(Uri namedGraph, CancellationToken cancellationToken = default);

    Task<StoreHealth> CheckHealthAsync(CancellationToken cancellationToken = default);
}

public sealed record StoreHealth(bool Reachable, long? TripleCount, string? Error);
