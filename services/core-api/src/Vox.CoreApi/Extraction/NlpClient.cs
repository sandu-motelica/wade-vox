using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Vox.CoreApi.Configuration;

namespace Vox.CoreApi.Extraction;

/// <summary>
/// Client for the NLP microservice.
///
/// The service is given text blocks, never a URL: it must not be able to fetch
/// anything, and keeping the fetch on this side means there is exactly one place
/// where captured content enters the system.
/// </summary>
public sealed class NlpClient
{
    private readonly HttpClient _http;
    private readonly NlpOptions _options;
    private readonly ILogger<NlpClient> _logger;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public NlpClient(HttpClient http, NlpOptions options, ILogger<NlpClient> logger)
    {
        _http = http;
        _options = options;
        _logger = logger;
    }

    public async Task<NlpExtractionResult> ExtractAsync(
        ParsedDocument document, string? requestedLanguage, int limit, double minScore,
        CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            blocks = document.Blocks.Select(b => new
            {
                text = b.Text,
                kind = b.Kind.ToString(),
                index = b.Index,
                headingLevel = b.HeadingLevel,
            }),
            title = document.Title,
            declaredLanguage = document.DeclaredLanguage,
            language = requestedLanguage,
            limit,
            minScore,
        };

        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsJsonAsync(
                $"{_options.BaseUrl.TrimEnd('/')}/api/v1/extract", payload, Json, cancellationToken);
        }
        catch (Exception exception)
            when (exception is HttpRequestException
                  || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // The service being unreachable is the common failure, and it used to
            // escape as a 500. It is the same condition as the service answering with
            // an error -- analysis is unavailable -- and deserves the same 503.
            _logger.LogError(exception, "The NLP service at {BaseUrl} could not be reached", _options.BaseUrl);

            throw new NlpUnavailableException(
                "The NLP service could not be reached. Extraction cannot proceed; " +
                "nothing was stored. If the stack has just started, its language " +
                "models take around 40 seconds to load.");
        }

        using var _ = response;

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger.LogError("NLP service returned {StatusCode}: {Body}", (int)response.StatusCode, body);

            throw new NlpUnavailableException(
                $"The NLP service returned {(int)response.StatusCode}. " +
                "Extraction cannot proceed; no partial result is stored.");
        }

        var result = await response.Content.ReadFromJsonAsync<NlpExtractionResult>(Json, cancellationToken)
                     ?? throw new NlpUnavailableException("The NLP service returned an empty body.");

        _logger.LogInformation(
            "NLP returned {TermCount} term(s) in {Language} ({Milliseconds} ms service-side)",
            result.Terms.Count, result.Language, result.Statistics?.TotalMilliseconds);

        return result;
    }

    public async Task<NlpHealth> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _http.GetAsync(
                $"{_options.BaseUrl.TrimEnd('/')}/health", cancellationToken);

            if (!response.IsSuccessStatusCode)
                return new NlpHealth(false, null, $"HTTP {(int)response.StatusCode}");

            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, cancellationToken);
            var status = body.TryGetProperty("status", out var s) ? s.GetString() : null;

            var languages = body.TryGetProperty("models", out var models)
                ? models.EnumerateObject()
                    .Where(p => p.Value.TryGetProperty("loaded", out var l) && l.GetBoolean())
                    .Select(p => p.Name).ToArray()
                : Array.Empty<string>();

            return new NlpHealth(true, languages, status == "healthy" ? null : $"status: {status}");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            // Never throws: a health endpoint that fails when a dependency is down
            // cannot tell you which dependency is down.
            return new NlpHealth(false, null, exception.Message);
        }
    }
}

public sealed class NlpUnavailableException(string message) : Exception(message);

public sealed record NlpHealth(bool Reachable, IReadOnlyList<string>? LoadedLanguages, string? Error);

public sealed record NlpExtractionResult(
    [property: JsonPropertyName("language")] string Language,
    [property: JsonPropertyName("languageDetection")] NlpLanguageDetection? LanguageDetection,
    [property: JsonPropertyName("terms")] IReadOnlyList<NlpTerm> Terms,
    [property: JsonPropertyName("statistics")] NlpStatistics? Statistics);

public sealed record NlpLanguageDetection(
    string Language, double Score, bool Confident, string Reason);

public sealed record NlpStatistics(
    int CharactersAnalysed, bool Truncated, int Blocks, int Sentences,
    int CandidatesBeforeDeduplication, int TermsAfterDeduplication, int TermsReturned,
    double ParseMilliseconds, double TotalMilliseconds);

public sealed record NlpTerm(
    string Label, string Lemma, string Normalized, string Language, double Score,
    IReadOnlyDictionary<string, double>? ScoreParts, string Explanation, int Frequency,
    int WordCount, bool InTitle, bool InHeading,
    IReadOnlyList<string> SurfaceForms, IReadOnlyList<NlpOccurrence> Occurrences);

public sealed record NlpOccurrence(
    string SurfaceForm, string Context, int BlockIndex, string BlockKind);
