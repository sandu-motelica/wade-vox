namespace Vox.CoreApi.Configuration;

/// <summary>
/// Strongly typed configuration for VoX. Bound from the "Vox" configuration section,
/// which in deployment is populated from environment variables only — no secret is
/// ever read from a file committed to the repository.
/// </summary>
public sealed class VoxOptions
{
    public const string SectionName = "Vox";

    /// <summary>
    /// Origin under which VoX mints its own resource IRIs. Must end with '/'.
    /// Changing it changes every identifier the application creates from then on, so
    /// it is fixed once per deployment and documented in docs/architecture/uri-policy.md.
    /// </summary>
    public string BaseUri { get; set; } = "https://example.org/vox/";

    /// <summary>
    /// The address of the reverse proxy in front of the API. Only requests from it may say
    /// which client they come from. Empty means there is no proxy.
    /// </summary>
    public string TrustedProxy { get; set; } = string.Empty;

    public FusekiOptions Fuseki { get; set; } = new();

    public ExternalSourceOptions External { get; set; } = new();

    public NlpOptions Nlp { get; set; } = new();

    public AuthOptions Auth { get; set; } = new();

    public RateLimitOptions RateLimits { get; set; } = new();

    public ReasoningOptions Reasoning { get; set; } = new();

    public IEnumerable<string> Validate(bool isDevelopment = false)
    {
        if (!Uri.TryCreate(BaseUri, UriKind.Absolute, out var baseUri))
            yield return $"Vox:BaseUri '{BaseUri}' is not an absolute URI.";
        else if (!BaseUri.EndsWith('/'))
            yield return "Vox:BaseUri must end with '/'.";
        else if (baseUri.Scheme is not ("http" or "https"))
            yield return "Vox:BaseUri must use http or https.";

        else if (!isDevelopment && IsReservedForDocumentation(baseUri))
        {
            // example.org, .com and .net are reserved by IANA for documentation
            // and resolve for nobody. Minting permanent identifiers under them is not a
            // configuration smell but a broken promise: a published collection would
            // carry IRIs that can never be dereferenced, which is the one thing Linked
            // Data asks of an identifier.
            yield return
                $"Vox:BaseUri '{BaseUri}' is a documentation domain reserved by IANA. " +
                "Set VOX_DOMAIN to the domain this deployment serves.";
        }

        // /id/ and /vocab are served at the root of the origin, so an identifier minted
        // under a path, or from a mistyped domain, could never be opened.
        else if (!isDevelopment && BaseUri != $"https://{baseUri.Authority}/")
            yield return
                $"Vox:BaseUri '{BaseUri}' must be the root of an https origin, such as " +
                "'https://vox.example.org/'. Set VOX_DOMAIN to the domain name alone, in lower case.";

        if (TrustedProxy.Length > 0 && !System.Net.IPAddress.TryParse(TrustedProxy, out _))
            yield return $"Vox:TrustedProxy '{TrustedProxy}' is not an IP address.";

        foreach (var error in Fuseki.Validate()) yield return error;

        // NlpOptions throws rather than yielding, so its failure is reported in the
        // same list as the others instead of escaping as an unhandled exception.
        var nlpError = TryValidateNlp();
        if (nlpError is not null) yield return nlpError;

        foreach (var error in Auth.Validate(isDevelopment)) yield return error;
        foreach (var error in RateLimits.Validate()) yield return error;
        foreach (var error in Reasoning.Validate()) yield return error;
    }

    private static bool IsReservedForDocumentation(Uri uri) =>
        uri.Host is "example.org" or "example.com" or "example.net" ||
        uri.Host.EndsWith(".example.org", StringComparison.OrdinalIgnoreCase) ||
        uri.Host.EndsWith(".example.com", StringComparison.OrdinalIgnoreCase) ||
        uri.Host.EndsWith(".example.net", StringComparison.OrdinalIgnoreCase);

    private string? TryValidateNlp()
    {
        try { Nlp.Validate(); return null; }
        catch (InvalidOperationException exception) { return exception.Message; }
    }
}

public sealed class FusekiOptions
{
    public string QueryUrl { get; set; } = "http://localhost:3030/vox/query";

    /// <summary>
    /// SPARQL Update endpoint. Only the Core API holds this; no other service is
    /// configured with it, which is how "Core API is the only writer" is enforced
    /// structurally rather than by convention.
    /// </summary>
    public string UpdateUrl { get; set; } = "http://localhost:3030/vox/update";

    public string GraphStoreUrl { get; set; } = "http://localhost:3030/vox/data";

    public int TimeoutSeconds { get; set; } = 30;

    public IEnumerable<string> Validate(bool isDevelopment = false)
    {
        foreach (var (name, value) in new[]
                 {
                     (nameof(QueryUrl), QueryUrl),
                     (nameof(UpdateUrl), UpdateUrl),
                     (nameof(GraphStoreUrl), GraphStoreUrl),
                 })
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out _))
                yield return $"Vox:Fuseki:{name} '{value}' is not an absolute URI.";
        }

        if (TimeoutSeconds is <= 0 or > 120)
            yield return "Vox:Fuseki:TimeoutSeconds must be between 1 and 120.";
    }
}

public sealed class ExternalSourceOptions
{
    public string WikidataApiUrl { get; set; } = "https://www.wikidata.org/w/api.php";
    public string WikidataSparqlUrl { get; set; } = "https://query-next.wikidata.org/sparql";

    /// <summary>The DBpedia dataset on the QLever service, asked first because it is faster.</summary>
    public string DBpediaQLeverUrl { get; set; } = "https://qlever.dev/api/dbpedia";

    /// <summary>The official DBpedia endpoint, asked when QLever does not answer.</summary>
    public string DBpediaSparqlUrl { get; set; } = "https://dbpedia.org/sparql";

    /// <summary>
    /// Descriptive agent string sent to public endpoints. Must not contain personal
    /// data: these are third-party services and the string ends up in their logs.
    /// </summary>
    public string UserAgent { get; set; } = "VoX-WADe-StudentProject/0.1";

    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>
    /// Total time the candidate ranking will wait for all external sources together.
    ///
    /// Separate from <see cref="TimeoutSeconds"/>, which bounds one HTTP call. An
    /// adapter that retries three times turns a 10-second timeout into a 30-second
    /// wait, which is fine for a background job and unusable for a person looking at a
    /// list. Past this deadline the ranking is returned with the slow source marked
    /// unavailable, because a partial answer now is worth more than a complete one
    /// after half a minute.
    /// </summary>
    public int RankingBudgetSeconds { get; set; } = 8;

    public int CacheTtlMinutes { get; set; } = 1440;
}

/// <summary>
/// Where the NLP service lives.
///
/// Note what is absent: no credentials, and no store URL. The NLP service is given
/// text and returns terms; it has no identity and nothing to write to.
/// </summary>
public sealed class NlpOptions
{
    public string BaseUrl { get; set; } = "http://nlp:8000";
    public int TimeoutSeconds { get; set; } = 60;

    public void Validate()
    {
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out _))
            throw new InvalidOperationException(
                $"Vox:Nlp:BaseUrl is not a valid absolute URL: '{BaseUrl}'.");

        if (TimeoutSeconds is < 1 or > 600)
            throw new InvalidOperationException(
                $"Vox:Nlp:TimeoutSeconds must be between 1 and 600; got {TimeoutSeconds}.");
    }
}

/// <summary>
/// Authentication settings.
///
/// The signing key is a secret. It is read from configuration -- in deployment, from
/// the environment -- and there is no usable default: a shipped default signing key
/// would let anyone who has read the repository mint tokens for any account, which is
/// worse than having no authentication at all, because it looks like security.
/// </summary>
/// <summary>
/// Request limits. Two of them, because they answer different questions.
///
/// <para><b>The per-address limit</b> bounds crude flooding of the whole API. It is
/// generous by design: a shared address -- a university NAT, a lab, a CI runner -- is
/// one address for many legitimate callers, so a tight limit here would lock out real
/// users before it inconvenienced anyone.</para>
///
/// <para><b>The failed-sign-in limit</b> is the one that protects an account. It is
/// counted per identifier rather than per address, which is what makes it both
/// effective and safe: guessing one account's password is throttled no matter how many
/// addresses the attempts come from, and a hundred people signing in from one address
/// do not throttle each other. Only failures count, so somebody using VoX normally
/// never meets it.</para>
/// </summary>
/// <summary>
/// When entailments that fell behind their assertions are brought back up to date.
/// </summary>
public sealed class ReasoningOptions
{
    /// <summary>
    /// Whether a background sweep refreshes stale collections. Off leaves the existing
    /// behaviour: a collection stays marked stale until someone asks for a refresh.
    /// Tests turn it off so that a test which counts derived triples is not racing a
    /// sweeper that derives the same ones.
    /// </summary>
    public bool AutoRefresh { get; set; } = true;

    /// <summary>How often to look for stale collections.</summary>
    public int PollSeconds { get; set; } = 30;

    /// <summary>
    /// How long a collection must have been quiet before it is refreshed. Saving an
    /// extraction marks a collection stale once per concept, so without this a single
    /// capture would provoke a refresh per concept over a growing graph.
    /// </summary>
    public int QuietPeriodSeconds { get; set; } = 60;

    /// <summary>
    /// The most collections one sweep refreshes before waiting for the next tick.
    ///
    /// <para>Added after measuring. The triple store serializes writers, so an
    /// unbounded sweep working through a backlog holds the writer for as long as the
    /// backlog takes, and user writes queue behind it: with a few hundred stale
    /// collections, a refresh a user asked for went from about one second to twelve.
    /// Bounding the batch caps that interference at roughly one collection's reasoning
    /// time, whatever the backlog.</para>
    ///
    /// <para>The backlog still clears, just over several ticks, oldest first.</para>
    /// </summary>
    public int MaxCollectionsPerSweep { get; set; } = 10;

    public IEnumerable<string> Validate()
    {
        if (PollSeconds <= 0)
            yield return "Vox:Reasoning:PollSeconds must be positive.";
        if (QuietPeriodSeconds < 0)
            yield return "Vox:Reasoning:QuietPeriodSeconds cannot be negative.";
        if (MaxCollectionsPerSweep <= 0)
            yield return "Vox:Reasoning:MaxCollectionsPerSweep must be positive.";
    }
}

public sealed class RateLimitOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Requests per minute per remote address, across the whole API.</summary>
    public int RequestsPerMinutePerAddress { get; set; } = 600;

    /// <summary>Failed sign-in attempts per window for one identifier.</summary>
    public int FailedSignInsPerWindow { get; set; } = 10;

    /// <summary>How long the failed sign-in window lasts.</summary>
    public int SignInWindowSeconds { get; set; } = 300;

    public IEnumerable<string> Validate()
    {
        if (RequestsPerMinutePerAddress <= 0)
            yield return "Vox:RateLimits:RequestsPerMinutePerAddress must be positive.";
        if (FailedSignInsPerWindow <= 0)
            yield return "Vox:RateLimits:FailedSignInsPerWindow must be positive.";
        if (SignInWindowSeconds <= 0)
            yield return "Vox:RateLimits:SignInWindowSeconds must be positive.";
    }
}

public sealed class AuthOptions
{
    /// <summary>HMAC-SHA256 key. At least 32 bytes.</summary>
    public string SigningKey { get; set; } = string.Empty;

    public string Issuer { get; set; } = "vox-core-api";

    public string Audience { get; set; } = "vox-clients";

    public int TokenLifetimeMinutes { get; set; } = 720;

    /// <summary>Minimum password length accepted at registration.</summary>
    public int MinimumPasswordLength { get; set; } = 12;

    public IEnumerable<string> Validate(bool isDevelopment)
    {
        if (string.IsNullOrWhiteSpace(SigningKey))
        {
            yield return isDevelopment
                ? "Vox:Auth:SigningKey is not set. Set VOX_AUTH_SIGNING_KEY (see .env.example)."
                : "Vox:Auth:SigningKey is not set. Refusing to start without it.";
            yield break;
        }

        // 32 bytes is the HMAC-SHA256 block requirement; a shorter key is silently
        // padded by some libraries, which hides a weak secret behind a working system.
        if (System.Text.Encoding.UTF8.GetByteCount(SigningKey) < 32)
            yield return "Vox:Auth:SigningKey must be at least 32 bytes.";

        // The length check alone is not enough. The placeholder in .env.example
        // is 56 bytes, so a deployment that copied the file and filled in everything
        // except this would start, pass validation, and sign tokens with a key that is
        // published in the repository -- which is worse than no authentication, because
        // it looks like security. Development is exempt: a shared throwaway key is the
        // point of a template.
        if (!isDevelopment && LooksLikeAPlaceholder(SigningKey))
        {
            yield return
                "Vox:Auth:SigningKey still holds a template placeholder. Generate one " +
                "with 'openssl rand -base64 48'. Refusing to start with a key from the " +
                "repository.";
        }

        if (TokenLifetimeMinutes is < 1 or > 10_080)
            yield return "Vox:Auth:TokenLifetimeMinutes must be between 1 and 10080 (one week).";

        if (MinimumPasswordLength < 8)
            yield return "Vox:Auth:MinimumPasswordLength must be at least 8.";
    }

    /// <summary>
    /// Whether a secret is one of the stand-ins this repository ships.
    ///
    /// <para>Substring matching on the words the templates use, rather than an exact
    /// comparison with today's placeholder: someone who edits .env.example to say
    /// "replace-me-properly" has still not set a secret, and an exact match would let
    /// that through.</para>
    /// </summary>
    private static bool LooksLikeAPlaceholder(string secret)
    {
        string[] markers = ["replace-me", "change-me", "changeme", "your-secret", "placeholder"];
        return markers.Any(marker =>
            secret.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }
}
