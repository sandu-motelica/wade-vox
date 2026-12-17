namespace Vox.RecommendationApi.Configuration;

/// <summary>
/// Configuration for the recommendation service, bound from the Recommendation:
/// section. Validated at startup, because a service that boots with a broken
/// configuration and fails on the first request is harder to diagnose than one that
/// refuses to boot.
/// </summary>
public sealed class RecommendationOptions
{
    public string BaseUri { get; set; } = "https://example.org/vox/";
    public string QueriesPath { get; set; } = "semantic/queries";

    public FusekiReadOptions Fuseki { get; set; } = new();
    public AuthOptions Auth { get; set; } = new();
    public RankingOptions Ranking { get; set; } = new();

    public void Validate()
    {
        if (!Uri.TryCreate(BaseUri, UriKind.Absolute, out _))
            throw new InvalidOperationException($"Recommendation:BaseUri '{BaseUri}' is not an absolute URI.");

        if (!Uri.TryCreate(Fuseki.QueryEndpoint, UriKind.Absolute, out _))
            throw new InvalidOperationException(
                $"Recommendation:Fuseki:QueryEndpoint '{Fuseki.QueryEndpoint}' is not an absolute URI.");

        Auth.Validate();
        Ranking.Validate();
    }
}

/// <summary>
/// The read endpoint only. There is deliberately no UpdateEndpoint property: this
/// service does not write, and the way to guarantee that is to give it nowhere to
/// write to.
/// </summary>
public sealed class FusekiReadOptions
{
    public string QueryEndpoint { get; set; } = "http://127.0.0.1:3030/vox/query";
    public int TimeoutSeconds { get; set; } = 30;
}

public sealed class AuthOptions
{
    /// <summary>
    /// Shared with the Core API, because this service validates the tokens that
    /// service issues. It has no default: a signing key committed to a repository
    /// lets anyone who has read it mint a token for any account.
    /// </summary>
    public string SigningKey { get; set; } = string.Empty;
    public string Issuer { get; set; } = "vox-core-api";
    public string Audience { get; set; } = "vox-clients";

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(SigningKey))
            throw new InvalidOperationException(
                "Recommendation:Auth:SigningKey is not set. Generate one with " +
                "'openssl rand -base64 48' and set VOX_AUTH_SIGNING_KEY -- the same value " +
                "the Core API uses, since this service verifies the tokens that one issues.");

        if (System.Text.Encoding.UTF8.GetByteCount(SigningKey) < 32)
            throw new InvalidOperationException(
                "Recommendation:Auth:SigningKey must be at least 32 bytes for HMAC-SHA256.");
    }
}

/// <summary>
/// The hybrid weights and the behavioural decay, in configuration rather than as
/// constants, so the personalization test can vary them without a rebuild.
/// </summary>
public sealed class RankingOptions
{
    public decimal ContentWeight { get; set; } = 0.50m;
    public decimal ProfileWeight { get; set; } = 0.30m;
    public decimal BehaviourWeight { get; set; } = 0.20m;

    /// <summary>
    /// Days after which a single interaction counts for half of what it did when
    /// fresh. Thirty days is a guess, not a measurement, and is recorded as such in
    /// docs/architecture/recommendation-method.md.
    /// </summary>
    public double BehaviourHalfLifeDays { get; set; } = 30.0;

    public int DefaultLimit { get; set; } = 10;
    public int MaximumLimit { get; set; } = 50;

    public void Validate()
    {
        var total = ContentWeight + ProfileWeight + BehaviourWeight;
        if (Math.Abs(total - 1.0m) > 0.001m)
            throw new InvalidOperationException(
                $"Recommendation:Ranking weights must sum to 1.00; they sum to {total}.");

        if (BehaviourHalfLifeDays <= 0)
            throw new InvalidOperationException("Recommendation:Ranking:BehaviourHalfLifeDays must be positive.");
    }
}
