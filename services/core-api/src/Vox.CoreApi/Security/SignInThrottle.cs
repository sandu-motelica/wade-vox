using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Vox.CoreApi.Configuration;

namespace Vox.CoreApi.Security;

/// <summary>
/// Throttles repeated failed sign-in attempts for one identifier.
///
/// <para><b>Why this is not the ASP.NET rate limiter.</b> That middleware partitions on
/// something available before the endpoint runs -- in practice the remote address -- and
/// the address is the wrong key for this. A password-guessing run is cheap to spread
/// across addresses and expensive to spread across accounts, so limiting by address
/// throttles the wrong axis: it would lock out a university NAT or a CI runner while
/// barely slowing an attacker with a handful of hosts. The identifier is the thing being
/// attacked, so the identifier is what is counted. The per-address limiter is still in
/// place for crude flooding; the two are not substitutes.</para>
///
/// <para><b>Why only failures count.</b> A user signing in normally never meets this,
/// and a correct password clears the count immediately. The limit therefore costs a
/// legitimate caller nothing, which is what lets it be set low enough to matter.</para>
///
/// <para><b>What it does not survive.</b> The counts are in memory, so a restart clears
/// them, and a second instance would count separately. Both are acceptable here and
/// neither is hidden: VoX runs as one instance, and a restart is not something an
/// unauthenticated caller can cause. A deployment that scales out needs a shared store
/// for this, and that is recorded as a limitation rather than pretended away.</para>
/// </summary>
public sealed class SignInThrottle
{
    private sealed record Attempts(int Count, DateTimeOffset WindowStart);

    private readonly ConcurrentDictionary<string, Attempts> _failures = new(StringComparer.Ordinal);
    private readonly RateLimitOptions _options;
    private readonly ILogger<SignInThrottle> _logger;
    private readonly TimeProvider _time;

    public SignInThrottle(
        IOptions<VoxOptions> options, ILogger<SignInThrottle> logger, TimeProvider? time = null)
    {
        _options = options.Value.RateLimits;
        _logger = logger;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// How long the caller must wait, or null when the attempt may proceed.
    ///
    /// Checked before the password is verified, so a throttled identifier costs no
    /// hashing work: PBKDF2 at 600,000 iterations is deliberately expensive, which makes
    /// an unthrottled sign-in endpoint a denial-of-service lever as well as a guessing
    /// one.
    /// </summary>
    public TimeSpan? RetryAfter(string identifier)
    {
        if (!_options.Enabled) return null;

        var key = Normalize(identifier);
        if (!_failures.TryGetValue(key, out var attempts)) return null;

        var window = TimeSpan.FromSeconds(_options.SignInWindowSeconds);
        var elapsed = _time.GetUtcNow() - attempts.WindowStart;

        if (elapsed >= window)
        {
            _failures.TryRemove(key, out _);
            return null;
        }

        return attempts.Count >= _options.FailedSignInsPerWindow ? window - elapsed : null;
    }

    /// <summary>Records a failure and returns the number in the current window.</summary>
    public int RecordFailure(string identifier)
    {
        if (!_options.Enabled) return 0;

        var key = Normalize(identifier);
        var window = TimeSpan.FromSeconds(_options.SignInWindowSeconds);
        var now = _time.GetUtcNow();

        var updated = _failures.AddOrUpdate(
            key,
            _ => new Attempts(1, now),
            (_, existing) => now - existing.WindowStart >= window
                ? new Attempts(1, now)
                : existing with { Count = existing.Count + 1 });

        if (updated.Count == _options.FailedSignInsPerWindow)
        {
            // Logged once, at the point the limit is reached, and without the
            // identifier: the log would otherwise become a list of the account names
            // somebody is guessing, which is exactly the list not to write down.
            _logger.LogWarning(
                "Sign-in throttle engaged for an identifier after {Count} failed attempts "
                + "within {Seconds}s", updated.Count, _options.SignInWindowSeconds);
        }

        return updated.Count;
    }

    /// <summary>Clears the count after a successful sign-in.</summary>
    public void RecordSuccess(string identifier) => _failures.TryRemove(Normalize(identifier), out _);

    /// <summary>
    /// Identifiers are compared case-insensitively here even though they are stored as
    /// typed, so that varying the case cannot buy a fresh set of attempts.
    /// </summary>
    private static string Normalize(string identifier) => identifier.Trim().ToLowerInvariant();
}
