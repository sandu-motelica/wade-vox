using System.Diagnostics;
using VDS.RDF;
using VDS.RDF.Query;
using VDS.RDF.Storage;
using VDS.RDF.Update;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.Security;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Rdf;

/// <summary>
/// Apache Jena Fuseki implementation of <see cref="IRdfStore"/>, over dotNetRDF's
/// SPARQL protocol clients.
///
/// Reads go to the query endpoint, writes to the update endpoint. Both are configured
/// separately so that a misconfiguration cannot silently turn a read-only deployment
/// into a writable one.
/// </summary>
public sealed class FusekiRdfStore : IRdfStore
{
    private readonly SparqlQueryLibrary _queries;
    private readonly VoxVocabulary _vocabulary;
    private readonly FusekiOptions _options;
    private readonly ILogger<FusekiRdfStore> _logger;

    public FusekiRdfStore(
        SparqlQueryLibrary queries,
        VoxVocabulary vocabulary,
        FusekiOptions options,
        ILogger<FusekiRdfStore> logger)
    {
        _queries = queries;
        _vocabulary = vocabulary;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// A query client whose dataset is exactly the scope's graphs.
    ///
    /// dotNetRDF turns <see cref="SparqlQueryClient.DefaultGraphs"/> into
    /// `default-graph-uri` parameters, so the endpoint builds the dataset from those
    /// graphs alone. Verified against the running store: the same COUNT query returns
    /// 387 unscoped, 206 scoped to one collection and 0 scoped to a graph the caller
    /// does not own.
    /// </summary>
    private SparqlQueryClient QueryClient(GraphScope scope)
    {
        var client = new SparqlQueryClient(CreateHttpClient(), new Uri(_options.QueryUrl));
        foreach (var graph in scope.Graphs)
            client.DefaultGraphs.Add(graph.AbsoluteUri);
        return client;
    }

    private SparqlUpdateClient UpdateClient() =>
        new(CreateHttpClient(), new Uri(_options.UpdateUrl));

    private HttpClient CreateHttpClient() =>
        new() { Timeout = TimeSpan.FromSeconds(_options.TimeoutSeconds) };

    public async Task<SparqlResultSet> SelectAsync(
        string queryName, SparqlParameters parameters, GraphScope scope,
        CancellationToken cancellationToken = default)
    {
        // A user who owns nothing gets no rows, without a request reaching the store.
        // Sending an empty default-graph-uri set would let the endpoint fall back to
        // its own default graph, which here is the union of everything.
        if (scope.IsEmpty)
        {
            _logger.LogInformation(
                "SPARQL SELECT {QueryName} skipped: empty graph scope", queryName);
            return new SparqlResultSet(new List<ISparqlResult>());
        }

        var command = parameters.Apply(_queries.Get(queryName));
        var stopwatch = Stopwatch.StartNew();

        var results = await QueryClient(scope).QueryWithResultSetAsync(command.ToString(), cancellationToken);

        _logger.LogInformation(
            "SPARQL SELECT {QueryName} over {GraphCount} graph(s) returned {RowCount} rows in {ElapsedMs} ms",
            queryName, scope.Graphs.Count, results.Count, stopwatch.ElapsedMilliseconds);

        return results;
    }

    public async Task<IGraph> ConstructAsync(
        string queryName, SparqlParameters parameters, GraphScope scope,
        CancellationToken cancellationToken = default)
    {
        if (scope.IsEmpty)
        {
            _logger.LogInformation(
                "SPARQL CONSTRUCT {QueryName} skipped: empty graph scope", queryName);
            var empty = new Graph { BaseUri = new Uri(_vocabulary.IdNamespace) };
            _vocabulary.ApplyPrefixes(empty);
            return empty;
        }

        var command = parameters.Apply(_queries.Get(queryName));
        var stopwatch = Stopwatch.StartNew();

        var graph = await QueryClient(scope).QueryWithResultGraphAsync(command.ToString(), cancellationToken);
        _vocabulary.ApplyPrefixes(graph);

        // dotNetRDF sets the result graph's base to the endpoint it queried, which
        // would publish the internal Fuseki URL in every exported file and make
        // relative IRIs resolve against infrastructure instead of against VoX. The
        // base is the public identity of the data, so it is set to the configured
        // base URI.
        graph.BaseUri = new Uri(_vocabulary.IdNamespace);

        _logger.LogInformation(
            "SPARQL CONSTRUCT {QueryName} returned {TripleCount} triples in {ElapsedMs} ms",
            queryName, graph.Triples.Count, stopwatch.ElapsedMilliseconds);

        return graph;
    }

    public async Task InsertAsync(
        IGraph graph, Uri? namedGraph = null, CancellationToken cancellationToken = default)
    {
        if (graph.Triples.Count == 0)
        {
            _logger.LogWarning("InsertAsync called with an empty graph; nothing to do.");
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        await UpdateClient().UpdateAsync(InsertData(graph, namedGraph), cancellationToken);

        _logger.LogInformation(
            "Inserted {TripleCount} triples into {Graph} in {ElapsedMs} ms",
            graph.Triples.Count, namedGraph?.AbsoluteUri ?? "the default graph", stopwatch.ElapsedMilliseconds);
    }

    /// <summary>
    /// Built from serialized triples rather than string formatting of user values: the
    /// N-Triples writer escapes literals, so a label containing a quote or a newline cannot
    /// break out of the payload.
    /// </summary>
    private static string InsertData(IGraph graph, Uri? namedGraph)
    {
        var body = VDS.RDF.Writing.StringWriter.Write(graph, new VDS.RDF.Writing.NTriplesWriter());
        return namedGraph is null
            ? $"INSERT DATA {{\n{body}\n}}"
            : $"INSERT DATA {{ GRAPH <{namedGraph.AbsoluteUri}> {{\n{body}\n}} }}";
    }

    public async Task<bool> AskAsync(
        string sparqlAsk, SparqlParameters parameters, GraphScope scope,
        CancellationToken cancellationToken = default)
    {
        if (scope.IsEmpty) return false;

        var command = parameters.Apply(_vocabulary.SparqlPrefixes + sparqlAsk);
        var results = await QueryClient(scope).QueryWithResultSetAsync(command.ToString(), cancellationToken);
        return results.Result;
    }

    public async Task<IGraph> DescribeAsync(
        Uri subject, Uri namedGraph, CancellationToken cancellationToken = default)
    {
        // CONSTRUCT rather than DESCRIBE: DESCRIBE's result is implementation defined,
        // and the write path needs exactly the subject's own outgoing triples.
        // No GRAPH clause. The scope below already restricts the dataset to this one
        // graph by making it the request's default graph -- and a graph named through
        // `default-graph-uri` is *not* also a named graph in that dataset, so a
        // `GRAPH <g>` pattern would match nothing at all. The two ways of addressing a
        // graph are mutually exclusive, and using both silently returned zero triples.
        var command = new SparqlParameterizedString("CONSTRUCT { @subject ?p ?o } WHERE { @subject ?p ?o }");
        command.SetUri("subject", subject);

        var graph = await QueryClient(GraphScope.Of(namedGraph))
            .QueryWithResultGraphAsync(command.ToString(), cancellationToken);
        _vocabulary.ApplyPrefixes(graph);
        return graph;
    }

    public async Task DeleteOccurrencesFromPageAsync(
        Uri page, Uri namedGraph, CancellationToken cancellationToken = default)
    {
        // Scoped three ways: to the graph, to occurrences, and to this page. It cannot
        // reach another collection's graph, another page's occurrences, or the page
        // resource itself — which other occurrences still point at.
        var command = new SparqlParameterizedString("""
            WITH @graph
            DELETE { ?occurrence ?p ?o }
            WHERE {
              ?occurrence a @occurrenceType ;
                          @occursIn @page ;
                          ?p ?o .
            }
            """);
        command.SetUri("graph", namedGraph);
        command.SetUri("page", page);
        command.SetUri("occurrenceType", _vocabulary.TermOccurrence);
        command.SetUri("occursIn", _vocabulary.OccursIn);

        await UpdateClient().UpdateAsync(command.ToString(), cancellationToken);

        _logger.LogInformation(
            "Removed prior occurrences derived from {Page} in {Graph}", page, namedGraph);
    }

    public async Task DeleteSubjectAsync(
        Uri subject, Uri namedGraph, CancellationToken cancellationToken = default)
    {
        var command = new SparqlParameterizedString("""
            WITH @graph
            DELETE { @subject ?p ?o }
            WHERE  { @subject ?p ?o }
            """);
        command.SetUri("graph", namedGraph);
        command.SetUri("subject", subject);

        await UpdateClient().UpdateAsync(command.ToString(), cancellationToken);
    }

    public async Task DeletePropertyAsync(
        Uri subject, Uri predicate, Uri namedGraph, CancellationToken cancellationToken = default)
    {
        var command = new SparqlParameterizedString("""
            WITH @graph
            DELETE { @subject @predicate ?o }
            WHERE  { @subject @predicate ?o }
            """);
        command.SetUri("graph", namedGraph);
        command.SetUri("subject", subject);
        command.SetUri("predicate", predicate);

        await UpdateClient().UpdateAsync(command.ToString(), cancellationToken);

        _logger.LogInformation(
            "Removed {Predicate} from {Subject} in {Graph}", predicate, subject, namedGraph);
    }

    public async Task DeleteRelationAsync(
        Uri subject, Uri predicate, Uri target, Uri namedGraph, CancellationToken cancellationToken = default)
    {
        var command = new SparqlParameterizedString("""
            WITH @graph
            DELETE { @subject @predicate @target . ?statement ?p ?o }
            WHERE {
              { @subject @predicate @target }
              UNION
              { ?statement @subjectOf @subject ; @predicateOf @predicate ; @objectOf @target ; ?p ?o }
            }
            """);
        command.SetUri("graph", namedGraph);
        command.SetUri("subject", subject);
        command.SetUri("predicate", predicate);
        command.SetUri("target", target);
        command.SetUri("subjectOf", new Uri(Ns.Rdf + "subject"));
        command.SetUri("predicateOf", new Uri(Ns.Rdf + "predicate"));
        command.SetUri("objectOf", new Uri(Ns.Rdf + "object"));

        await UpdateClient().UpdateAsync(command.ToString(), cancellationToken);
    }

    public async Task DeleteConceptAsync(
        Uri concept, Uri namedGraph, CancellationToken cancellationToken = default)
    {
        // One update, so a crash between steps cannot leave a concept gone and its
        // occurrences behind. The five DELETE patterns are matched independently --
        // a concept with no mappings still has its occurrences removed -- which is why
        // each WHERE block is its own OPTIONAL-free sub-select rather than one join.
        //
        // The last pattern, every triple with the concept as object, is what makes
        // this a cascade rather than a subject delete with extra steps. Without it a
        // sibling's skos:related and a child's skos:broader went on pointing at a
        // concept that no longer existed: SHACL does not catch a dangling reference,
        // because the shapes constrain a concept's own properties and the referrer's
        // property still pointed at an IRI. Worse, the symmetric and inverse rules then
        // read those references and derived fresh statements about the deleted concept,
        // so a delete followed by re-reasoning put part of it back.
        var command = new SparqlParameterizedString("""
            WITH @graph
            DELETE {
              @concept ?cp ?co .
              ?occurrence ?op ?oo .
              ?mapping ?mp ?mo .
              ?statement ?sp ?so .
              ?referrer ?rp @concept .
            }
            WHERE {
              { @concept ?cp ?co }
              UNION
              { ?occurrence a @occurrenceType ; @denotes @concept ; ?op ?oo }
              UNION
              { ?mapping a @mappingType ; @mappingSubject @concept ; ?mp ?mo }
              UNION
              { ?statement @subjectOf|@objectOf @concept ; ?sp ?so }
              UNION
              { ?referrer ?rp @concept }
            }
            """);
        command.SetUri("graph", namedGraph);
        command.SetUri("concept", concept);
        command.SetUri("occurrenceType", _vocabulary.TermOccurrence);
        command.SetUri("denotes", _vocabulary.Denotes);
        command.SetUri("mappingType", _vocabulary.ConceptMapping);
        command.SetUri("mappingSubject", _vocabulary.MappingSubject);
        command.SetUri("subjectOf", new Uri(Ns.Rdf + "subject"));
        command.SetUri("objectOf", new Uri(Ns.Rdf + "object"));

        await UpdateClient().UpdateAsync(command.ToString(), cancellationToken);

        _logger.LogInformation(
            "Deleted concept {Concept} with its occurrences and mappings from {Graph}",
            concept, namedGraph);
    }

    public async Task DeleteCollectionAsync(
        Uri collection, Uri collectionGraph, Uri catalogGraph, CancellationToken cancellationToken = default)
    {
        // One update request is one transaction, so there is no state in which the
        // collection is still listed but empty, or gone from the list but still stored.
        var command = new SparqlParameterizedString("""
            DELETE WHERE { GRAPH @catalog { @collection ?p ?o } };
            DROP SILENT GRAPH @graph
            """);
        command.SetUri("catalog", catalogGraph);
        command.SetUri("collection", collection);
        command.SetUri("graph", collectionGraph);

        await UpdateClient().UpdateAsync(command.ToString(), cancellationToken);

        _logger.LogInformation("Deleted collection {Collection} and {Graph}", collection, collectionGraph);
    }

    public async Task ReplaceSubjectAsync(
        Uri subject, IGraph replacement, Uri namedGraph, CancellationToken cancellationToken = default)
    {
        // DELETE then INSERT in one update, so the subject is never briefly absent.
        var delete = new SparqlParameterizedString(
            "WITH @graph DELETE { @subject ?p ?o } WHERE { @subject ?p ?o }");
        delete.SetUri("graph", namedGraph);
        delete.SetUri("subject", subject);

        await UpdateClient().UpdateAsync($"{delete};\n{InsertData(replacement, namedGraph)}", cancellationToken);

        _logger.LogInformation(
            "Replaced {TripleCount} triples for {Subject} in {Graph}",
            replacement.Triples.Count, subject, namedGraph);
    }

    public async Task ReplaceMappingAsync(
        Uri concept, Uri target, IGraph? decision, Uri namedGraph, CancellationToken cancellationToken = default)
    {
        // Found by what it is about, not by its IRI: the demo data names its mappings by hand.
        var delete = new SparqlParameterizedString(_vocabulary.SparqlPrefixes + """
            WITH @graph
            DELETE { ?mapping ?property ?value . @concept ?given ?object }
            WHERE {
              ?mapping vox:mappingSubject @concept ; vox:mappingTarget @target .
              { ?mapping ?property ?value }
              UNION
              { VALUES ?given { skos:exactMatch skos:closeMatch } BIND(@target AS ?object) }
              UNION
              {
                VALUES ?given { skos:altLabel skos:definition }
                ?mapping vox:mappingSubject @concept ; ?given ?object .
                FILTER NOT EXISTS {
                  ?other vox:mappingSubject @concept ; ?given ?object .
                  FILTER(?other != ?mapping)
                }
              }
            }
            """);
        delete.SetUri("graph", namedGraph);
        delete.SetUri("concept", concept);
        delete.SetUri("target", target);

        await UpdateClient().UpdateAsync(
            decision is null ? delete.ToString() : $"{delete};\n{InsertData(decision, namedGraph)}",
            cancellationToken);
    }

    public async Task<int> DeleteInferredAsync(
        Uri namedGraph, CancellationToken cancellationToken = default)
    {
        // Counted before the delete, because SPARQL Update reports nothing about what
        // it changed and a retraction that cannot say what it removed is not evidence.
        // Scoped the same way as every other read: default-graph-uri, not a GRAPH
        // clause. One row per marking, counted distinctly, so a statement that somehow
        // carried two rule attributions is still one retracted triple.
        var count = new SparqlParameterizedString("""
            SELECT (COUNT(DISTINCT ?statement) AS ?removed)
            WHERE {
              ?statement @inferredBy ?rule ;
                         @subjectOf  ?s ;
                         @predicateOf ?p ;
                         @objectOf   ?o .
            }
            """);
        count.SetUri("inferredBy", _vocabulary.InferredBy);
        count.SetUri("subjectOf", new Uri(Ns.Rdf + "subject"));
        count.SetUri("predicateOf", new Uri(Ns.Rdf + "predicate"));
        count.SetUri("objectOf", new Uri(Ns.Rdf + "object"));

        var results = await QueryClient(GraphScope.Of(namedGraph))
            .QueryWithResultSetAsync(count.ToString(), cancellationToken);
        var removed = results.Results.Count == 1 &&
                      results.Results[0].TryGetBoundValue("removed", out var node) &&
                      node is ILiteralNode literal &&
                      int.TryParse(literal.Value, out var parsed)
            ? parsed
            : 0;

        // Two operations in one request, and the order is load-bearing: the triple is
        // removed first, while the markings that say which triples were derived still
        // exist to find them by. Deleting the markings first would leave the derived
        // triples behind with nothing left to identify them.
        //
        // The first delete spares a triple that a person also asserted. A curator can
        // assert a relation a rule would derive -- asserting skos:related in both
        // directions reaches that state in two ordinary steps -- and before the guard
        // the curator's assertion was deleted along with the rule's and then
        // re-derived, so the fact survived and the attribution did not. With it, what
        // goes is the rule's claim on the statement, and what stays is the person's.
        var command = new SparqlParameterizedString("""
            WITH @graph
            DELETE {
              ?s ?p ?o .
            }
            WHERE {
              ?statement @inferredBy ?rule ;
                         @subjectOf  ?s ;
                         @predicateOf ?p ;
                         @objectOf   ?o .
              FILTER NOT EXISTS {
                ?assertion @subjectOf   ?s ;
                           @predicateOf ?p ;
                           @objectOf    ?o ;
                           @assertedAt  ?when .
              }
            } ;
            WITH @graph
            DELETE {
              ?statement ?sp ?so .
            }
            WHERE {
              ?statement @inferredBy ?rule ;
                         ?sp ?so .
            }
            """);
        command.SetUri("graph", namedGraph);
        command.SetUri("inferredBy", _vocabulary.InferredBy);
        command.SetUri("assertedAt", _vocabulary.AssertedAt);
        command.SetUri("subjectOf", new Uri(Ns.Rdf + "subject"));
        command.SetUri("predicateOf", new Uri(Ns.Rdf + "predicate"));
        command.SetUri("objectOf", new Uri(Ns.Rdf + "object"));

        await UpdateClient().UpdateAsync(command.ToString(), cancellationToken);

        _logger.LogInformation(
            "Retracted {Count} inferred triple(s) from {Graph}", removed, namedGraph);

        return removed;
    }

    public async Task<StoreHealth> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            // Health is a property of the store, not of any user's data, so this one
            // query is deliberately unscoped. It returns a count, never any content.
            var client = new SparqlQueryClient(CreateHttpClient(), new Uri(_options.QueryUrl));
            var results = await client.QueryWithResultSetAsync(
                "SELECT (COUNT(*) AS ?count) WHERE { ?s ?p ?o }", cancellationToken);

            var count = results.Results.FirstOrDefault()?["count"] is ILiteralNode literal
                        && long.TryParse(literal.Value, out var parsed)
                ? parsed
                : (long?)null;

            return new StoreHealth(true, count, null);
        }
        catch (Exception ex)
        {
            // Health reporting must not throw: an unreachable store is a reported
            // state, not a crash.
            _logger.LogError(ex, "Triple store health check failed");
            return new StoreHealth(false, null, ex.Message);
        }
    }
}
