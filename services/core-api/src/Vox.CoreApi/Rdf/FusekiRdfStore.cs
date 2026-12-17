using System.Diagnostics;
using VDS.RDF;
using VDS.RDF.Query;
using VDS.RDF.Storage;
using VDS.RDF.Update;
using Vox.CoreApi.Configuration;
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

    private SparqlQueryClient QueryClient() =>
        new(CreateHttpClient(), new Uri(_options.QueryUrl));

    private SparqlUpdateClient UpdateClient() =>
        new(CreateHttpClient(), new Uri(_options.UpdateUrl));

    private HttpClient CreateHttpClient() =>
        new() { Timeout = TimeSpan.FromSeconds(_options.TimeoutSeconds) };

    public async Task<SparqlResultSet> SelectAsync(
        string queryName, SparqlParameters parameters, CancellationToken cancellationToken = default)
    {
        var command = parameters.Apply(_queries.Get(queryName));
        var stopwatch = Stopwatch.StartNew();

        var results = await QueryClient().QueryWithResultSetAsync(command.ToString(), cancellationToken);

        _logger.LogInformation(
            "SPARQL SELECT {QueryName} returned {RowCount} rows in {ElapsedMs} ms",
            queryName, results.Count, stopwatch.ElapsedMilliseconds);

        return results;
    }

    public async Task<IGraph> ConstructAsync(
        string queryName, SparqlParameters parameters, CancellationToken cancellationToken = default)
    {
        var command = parameters.Apply(_queries.Get(queryName));
        var stopwatch = Stopwatch.StartNew();

        var graph = await QueryClient().QueryWithResultGraphAsync(command.ToString(), cancellationToken);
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
        string sparqlAsk, SparqlParameters parameters, CancellationToken cancellationToken = default)
    {
        var command = parameters.Apply(_vocabulary.SparqlPrefixes + sparqlAsk);
        var results = await QueryClient().QueryWithResultSetAsync(command.ToString(), cancellationToken);
        return results.Result;
    }

    public async Task<IGraph> DescribeAsync(
        Uri subject, Uri namedGraph, CancellationToken cancellationToken = default)
    {
        // CONSTRUCT rather than DESCRIBE: DESCRIBE's result is implementation defined,
        // and the write path needs exactly the subject's own outgoing triples.
        var command = new SparqlParameterizedString(
            "CONSTRUCT { @subject ?p ?o } WHERE { GRAPH @graph { @subject ?p ?o } }");
        command.SetUri("subject", subject);
        command.SetUri("graph", namedGraph);

        var graph = await QueryClient().QueryWithResultGraphAsync(command.ToString(), cancellationToken);
        _vocabulary.ApplyPrefixes(graph);
        return graph;
    }

    public async Task<StoreHealth> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var results = await QueryClient().QueryWithResultSetAsync(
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
