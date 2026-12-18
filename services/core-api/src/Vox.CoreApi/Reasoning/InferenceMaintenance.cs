using Vox.CoreApi.Rdf;
using Vox.CoreApi.Security;

namespace Vox.CoreApi.Reasoning;

/// <summary>
/// Brings collections whose entailments fell behind their assertions back up to date.
///
/// <para>A write that adds concepts or relations marks its collection stale and returns,
/// because making a save wait for a reasoner would charge every writer for a cost that
/// only readers of the derived relations benefit from. The marking without anything that
/// acts on it only moves the problem: the collection then holds assertions whose
/// consequences are missing, and the only thing that fixed it was somebody pressing a
/// button. This is the thing that acts on it.</para>
///
/// <para>The sweep is a plain method rather than something buried in a timer, so a test
/// can run exactly one sweep and assert on the result instead of waiting for a tick.
/// <see cref="InferenceMaintenanceWorker"/> is the timer, and it does nothing else.</para>
///
/// <para>The quiet period is what makes this cheap in the case that matters. Saving an
/// extraction adds concepts one request at a time, so a single capture can mark a
/// collection stale a dozen times in a few seconds; refreshing on each would reason a
/// dozen times over a growing graph to reach the state the last one would have reached
/// alone. Waiting until a collection has been quiet collapses that to one refresh.</para>
/// </summary>
public sealed class InferenceMaintenance
{
    private readonly CollectionCatalog _catalog;
    private readonly InferenceService _inference;
    private readonly IRdfStore _store;
    private readonly ILogger<InferenceMaintenance> _logger;

    public InferenceMaintenance(
        CollectionCatalog catalog,
        InferenceService inference,
        IRdfStore store,
        ILogger<InferenceMaintenance> logger)
    {
        _catalog = catalog;
        _inference = inference;
        _store = store;
        _logger = logger;
    }

    /// <summary>
    /// Refreshes every collection that has been marked stale for longer than
    /// <paramref name="quietPeriod"/>, and reports how many it refreshed.
    ///
    /// <para>A failure on one collection is logged and the sweep continues. One
    /// collection whose graph is in a state the reasoner cannot handle must not stop
    /// every other collection from being maintained, and the stale marker survives the
    /// failure, so the next sweep tries again rather than losing the work.</para>
    ///
    /// <para><paramref name="maxCollections"/> bounds the work one sweep does. The
    /// store serializes writers, so an unbounded sweep working through a backlog holds
    /// the writer for as long as the backlog takes and user writes queue behind it --
    /// measured at twelve seconds for a refresh that takes one when the store is quiet.
    /// q28 orders by how long each has waited, so the backlog still clears, over
    /// several ticks, oldest first.</para>
    /// </summary>
    public async Task<int> RefreshStaleAsync(
        TimeSpan quietPeriod, int maxCollections = int.MaxValue,
        CancellationToken cancellationToken = default)
    {
        var collections = await _catalog.AllAsync(cancellationToken);
        if (collections.Count == 0) return 0;

        var graphOf = new Dictionary<string, Uri>(StringComparer.Ordinal);
        foreach (var entry in collections)
        {
            if (Uri.TryCreate(entry.Graph, UriKind.Absolute, out var graph))
                graphOf[entry.Uri] = graph;
        }

        if (graphOf.Count == 0) return 0;

        // One query across every collection graph, rather than one per collection: the
        // marker is a single triple and the sweeper would otherwise make a round trip
        // per collection to find the few that need work.
        var stale = await _store.SelectAsync(
            "q28-stale-collections",
            SparqlParameters.Empty,
            GraphScope.Of(graphOf.Values.ToList()),
            cancellationToken);

        var cutoff = DateTimeOffset.UtcNow - quietPeriod;
        var refreshed = 0;
        var attempted = 0;

        foreach (var row in stale.Results)
        {
            if (!row.TryGetBoundValue("collection", out var node) ||
                node is not VDS.RDF.IUriNode collection ||
                !graphOf.TryGetValue(collection.Uri.AbsoluteUri, out var graph))
            {
                continue;
            }

            // A marker that cannot be read is treated as due rather than skipped: the
            // collection is certainly stale -- that is what the marker says -- and the
            // timestamp only decides when, so an unparseable one should not mean never.
            if (row.TryGetBoundValue("staleSince", out var since) &&
                since is VDS.RDF.ILiteralNode literal &&
                DateTimeOffset.TryParse(literal.Value, out var staleSince) &&
                staleSince > cutoff)
            {
                continue;
            }

            attempted++;

            try
            {
                var report = await _inference.RefreshAsync(
                    graph, collection.Uri, cancellationToken);
                refreshed++;

                _logger.LogInformation(
                    "Automatically refreshed {Collection}: retracted {Retracted}, derived {Added}",
                    collection.Uri, report.TriplesRetracted, report.TriplesAdded);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Automatic refresh of {Collection} failed; the stale marker stands " +
                    "and the next sweep will try again", collection.Uri);
            }

            // Attempts, not successes. The bound exists to cap how long the sweep
            // holds the writer, and a failed attempt costs time too; counting only
            // successes would let a graph that fails every time carry the sweep past
            // its bound looking for ten good ones.
            if (attempted >= maxCollections) break;
        }

        return refreshed;
    }
}
