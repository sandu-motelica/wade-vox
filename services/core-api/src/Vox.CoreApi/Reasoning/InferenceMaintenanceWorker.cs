using Microsoft.Extensions.Options;
using Vox.CoreApi.Configuration;

namespace Vox.CoreApi.Reasoning;

/// <summary>
/// Runs <see cref="InferenceMaintenance.RefreshStaleAsync"/> on a timer.
///
/// <para>Deliberately thin: everything that decides anything lives in the service, so
/// the behaviour can be tested by calling a method instead of waiting for a tick. All
/// this adds is when.</para>
///
/// <para>The store and everything the sweeper needs are registered as singletons in this
/// service, so the maintenance service is injected directly. If any of them ever becomes
/// request-scoped, this has to take an <c>IServiceScopeFactory</c> and open a scope per
/// sweep instead, because a hosted service outlives every request.</para>
/// </summary>
public sealed class InferenceMaintenanceWorker : BackgroundService
{
    private readonly InferenceMaintenance _maintenance;
    private readonly ReasoningOptions _options;
    private readonly ILogger<InferenceMaintenanceWorker> _logger;

    public InferenceMaintenanceWorker(
        InferenceMaintenance maintenance,
        IOptions<VoxOptions> options,
        ILogger<InferenceMaintenanceWorker> logger)
    {
        _maintenance = maintenance;
        _options = options.Value.Reasoning;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.AutoRefresh)
        {
            _logger.LogInformation(
                "Automatic inference refresh is off; collections stay stale until refreshed by request");
            return;
        }

        var period = TimeSpan.FromSeconds(_options.PollSeconds);
        var quietPeriod = TimeSpan.FromSeconds(_options.QuietPeriodSeconds);

        _logger.LogInformation(
            "Automatic inference refresh on: sweeping every {Period}s for collections quiet " +
            "for {Quiet}s, at most {Batch} per sweep",
            _options.PollSeconds, _options.QuietPeriodSeconds, _options.MaxCollectionsPerSweep);

        using var timer = new PeriodicTimer(period);

        // The first sweep waits a full period rather than running at startup. A restart
        // is exactly when the store is busiest with health checks and reconnections, and
        // a collection that has been stale for hours can wait another half minute.
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await _maintenance.RefreshStaleAsync(
                    quietPeriod, _options.MaxCollectionsPerSweep, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // The sweep already handles a failure on one collection. Reaching here
                // means the sweep itself could not run -- the store is down, most
                // likely -- which the next tick may well find fixed.
                _logger.LogError(ex, "Inference sweep failed; retrying at the next tick");
            }
        }
    }
}
