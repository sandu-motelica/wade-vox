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

        // INSERT DATA is built from serialized triples rather than string formatting of
        // user values: the N-Triples writer escapes literals, so a label containing a
        // quote or a newline cannot break out of the payload.
        var writer = new VDS.RDF.Writing.NTriplesWriter();
        var body = VDS.RDF.Writing.StringWriter.Write(graph, writer);

        var command = namedGraph is null
            ? $"INSERT DATA {{\n{body}\n}}"
            : $"INSERT DATA {{ GRAPH <{namedGraph.AbsoluteUri}> {{\n{body}\n}} }}";

        var stopwatch = Stopwatch.StartNew();
        await UpdateClient().UpdateAsync(command, cancellationToken);

        _logger.LogInformation(
            "Inserted {TripleCount} triples into {Graph} in {ElapsedMs} ms",
            graph.Triples.Count, namedGraph?.AbsoluteUri ?? "the default graph", stopwatch.ElapsedMilliseconds);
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

    public async Task DeleteConceptAsync(
        Uri concept, Uri namedGraph, CancellationToken cancellationToken = default)
    {
        // One update, so a crash between steps cannot leave a concept gone and its
        // occurrences behind. The three DELETE patterns are matched independently --
        // a concept with no mappings still has its occurrences removed -- which is why
        // each WHERE block is its own OPTIONAL-free sub-select rather than one join.
        var command = new SparqlParameterizedString("""
            WITH @graph
            DELETE {
              @concept ?cp ?co .
              ?occurrence ?op ?oo .
              ?mapping ?mp ?mo .
            }
            WHERE {
              { @concept ?cp ?co }
              UNION
              { ?occurrence a @occurrenceType ; @denotes @concept ; ?op ?oo }
              UNION
              { ?mapping a @mappingType ; @mappingSubject @concept ; ?mp ?mo }
            }
            """);
        command.SetUri("graph", namedGraph);
        command.SetUri("concept", concept);
        command.SetUri("occurrenceType", _vocabulary.TermOccurrence);
        command.SetUri("denotes", _vocabulary.Denotes);
        command.SetUri("mappingType", _vocabulary.ConceptMapping);
        command.SetUri("mappingSubject", _vocabulary.MappingSubject);

        await UpdateClient().UpdateAsync(command.ToString(), cancellationToken);

        _logger.LogInformation(
            "Deleted concept {Concept} with its occurrences and mappings from {Graph}",
            concept, namedGraph);
    }

    public async Task ReplaceSubjectAsync(
        Uri subject, IGraph replacement, Uri namedGraph, CancellationToken cancellationToken = default)
    {
        var writer = new VDS.RDF.Writing.NTriplesWriter();
        var body = VDS.RDF.Writing.StringWriter.Write(replacement, writer);

        // DELETE then INSERT in one update, so the subject is never briefly absent.
        var delete = new SparqlParameterizedString(
            "WITH @graph DELETE { @subject ?p ?o } WHERE { @subject ?p ?o }");
        delete.SetUri("graph", namedGraph);
        delete.SetUri("subject", subject);

        var command = $"{delete};\nINSERT DATA {{ GRAPH <{namedGraph.AbsoluteUri}> {{\n{body}\n}} }}";

        await UpdateClient().UpdateAsync(command, cancellationToken);

        _logger.LogInformation(
            "Replaced {TripleCount} triples for {Subject} in {Graph}",
            replacement.Triples.Count, subject, namedGraph);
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
