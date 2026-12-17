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

    /// <summary>Largest HTML payload accepted for extraction, in bytes.</summary>
    public int MaxHtmlBytes { get; set; } = 1_048_576;

    public FusekiOptions Fuseki { get; set; } = new();

    public ExternalSourceOptions External { get; set; } = new();

    public IEnumerable<string> Validate()
    {
        if (!Uri.TryCreate(BaseUri, UriKind.Absolute, out var baseUri))
            yield return $"Vox:BaseUri '{BaseUri}' is not an absolute URI.";
        else if (!BaseUri.EndsWith('/'))
            yield return "Vox:BaseUri must end with '/'.";
        else if (baseUri.Scheme is not ("http" or "https"))
            yield return "Vox:BaseUri must use http or https.";

        if (MaxHtmlBytes <= 0)
            yield return "Vox:MaxHtmlBytes must be positive.";

        foreach (var error in Fuseki.Validate()) yield return error;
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

    public IEnumerable<string> Validate()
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
    public string WikidataSparqlUrl { get; set; } = "https://query.wikidata.org/sparql";
    public string DBpediaSparqlUrl { get; set; } = "https://dbpedia.org/sparql";

    /// <summary>
    /// Descriptive agent string sent to public endpoints. Must not contain personal
    /// data: these are third-party services and the string ends up in their logs.
    /// </summary>
    public string UserAgent { get; set; } = "VoX-WADe-StudentProject/0.1";

    public int TimeoutSeconds { get; set; } = 10;

    public int CacheTtlMinutes { get; set; } = 1440;
}
