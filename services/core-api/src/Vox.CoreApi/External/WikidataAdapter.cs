using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.Models;

namespace Vox.CoreApi.External;

/// <summary>
/// Candidate lookup against the Wikidata search API (wbsearchentities).
///
/// The search API is used rather than the SPARQL endpoint for candidate generation
/// because it matches aliases and is far cheaper; the SPARQL endpoint is used
/// separately to enrich a confirmed mapping with types and multilingual labels.
///
/// Nothing here invents an identifier: a QID, a label and a description are only ever
/// copied from the response. If the response has no candidates, the result says so.
/// </summary>
public sealed class WikidataAdapter : IKnowledgeSourceAdapter
{
    public const string Name = "Wikidata";

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ExternalSourceOptions _options;
    private readonly ILogger<WikidataAdapter> _logger;

    public WikidataAdapter(
        HttpClient httpClient,
        IMemoryCache cache,
        ExternalSourceOptions options,
        ILogger<WikidataAdapter> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _options = options;
        _logger = logger;
    }

    public string SourceName => Name;

    public async Task<CandidateLookupResult> FindCandidatesAsync(
        string term, string languageTag, int limit, CancellationToken cancellationToken = default)
    {
        var cacheKey = $"wikidata:{languageTag}:{limit}:{term.Trim().ToLowerInvariant()}";
        var stopwatch = Stopwatch.StartNew();

        if (_cache.TryGetValue(cacheKey, out IReadOnlyList<CandidateRow>? cached) && cached is not null)
            return CandidateLookupResult.Found(Name, cached, true, stopwatch.ElapsedMilliseconds);

        var url = $"{_options.WikidataApiUrl}?action=wbsearchentities" +
                  $"&search={Uri.EscapeDataString(term)}" +
                  $"&language={Uri.EscapeDataString(languageTag)}" +
                  $"&uselang={Uri.EscapeDataString(languageTag)}" +
                  $"&type=item&format=json&limit={limit}";

        try
        {
            using var response = await _httpClient.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return CandidateLookupResult.Unavailable(
                    Name, $"Wikidata returned HTTP {(int)response.StatusCode}.", stopwatch.ElapsedMilliseconds);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            // MediaWiki reports its own failures (rate limiting, read-only mode) as HTTP 200
            // with an "error" object and no "search" array. That is an outage, not an answer
            // of "no candidates", so it is reported as one and never cached.
            if (!document.RootElement.TryGetProperty("search", out var searchResults))
            {
                var code = document.RootElement.TryGetProperty("error", out var error)
                           && error.TryGetProperty("code", out var codeElement)
                    ? codeElement.GetString()
                    : null;
                return CandidateLookupResult.Unavailable(
                    Name, $"Wikidata returned an error: {code ?? "unexpected response"}.",
                    stopwatch.ElapsedMilliseconds);
            }

            var candidates = new List<CandidateRow>();
            foreach (var item in searchResults.EnumerateArray())
            {
                var id = item.TryGetProperty("id", out var idElement) ? idElement.GetString() : null;
                if (string.IsNullOrWhiteSpace(id)) continue;

                var label = item.TryGetProperty("label", out var labelElement)
                    ? labelElement.GetString() ?? id
                    : id;
                var description = item.TryGetProperty("description", out var descElement)
                    ? descElement.GetString()
                    : null;

                // The match block says whether the hit was on the label or on an alias.
                // That distinction is reported to the user, because an alias match is
                // weaker evidence than a label match.
                var matchType = item.TryGetProperty("match", out var matchElement)
                                && matchElement.TryGetProperty("type", out var typeElement)
                    ? typeElement.GetString() ?? "unknown"
                    : "unknown";

                var score = ScoreCandidate(term, label, matchType, description);

                candidates.Add(new CandidateRow(
                    Uri: $"http://www.wikidata.org/entity/{id}",
                    Label: label,
                    Description: description,
                    Source: Name,
                    Score: score,
                    Explanation: BuildExplanation(term, label, matchType, description)));
            }

            var ordered = candidates.OrderByDescending(c => c.Score).ToList();

            _cache.Set(cacheKey, (IReadOnlyList<CandidateRow>)ordered,
                TimeSpan.FromMinutes(_options.CacheTtlMinutes));

            _logger.LogInformation(
                "Wikidata lookup for '{Term}' ({Language}) returned {Count} candidates in {ElapsedMs} ms",
                term, languageTag, ordered.Count, stopwatch.ElapsedMilliseconds);

            return CandidateLookupResult.Found(Name, ordered, false, stopwatch.ElapsedMilliseconds);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // A timeout is a source outage, never "no results".
            _logger.LogWarning("Wikidata lookup for '{Term}' timed out after {Timeout}s",
                term, _options.TimeoutSeconds);
            return CandidateLookupResult.Unavailable(
                Name, $"Wikidata did not respond within {_options.TimeoutSeconds}s.", stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            _logger.LogWarning(ex, "Wikidata lookup for '{Term}' failed", term);
            return CandidateLookupResult.Unavailable(Name, ex.Message, stopwatch.ElapsedMilliseconds);
        }
    }

    /// <summary>
    /// Scores a candidate from signals actually present in the response.
    ///
    /// Weights follow the plan: lexical similarity dominates, context/description
    /// agreement next, then the strength of the match type. A signal that is absent
    /// is not silently treated as zero — the weights are renormalised over the signals
    /// that exist, so a candidate with no description is not punished for it.
    /// </summary>
    internal static decimal ScoreCandidate(string term, string label, string matchType, string? description)
    {
        var signals = new List<(decimal Weight, decimal Value)>
        {
            (0.55m, LexicalSimilarity(term, label)),
            (0.25m, matchType switch
            {
                "label" => 1.0m,
                "alias" => 0.6m,
                "description" => 0.3m,
                _ => 0.2m,
            }),
        };

        if (!string.IsNullOrWhiteSpace(description))
            signals.Add((0.20m, DescriptionOverlap(term, description)));

        var totalWeight = signals.Sum(s => s.Weight);
        var weighted = signals.Sum(s => s.Weight * s.Value);

        return Math.Round(weighted / totalWeight, 4);
    }

    /// <summary>Normalised Levenshtein similarity over case-folded strings.</summary>
    internal static decimal LexicalSimilarity(string a, string b)
    {
        a = a.Trim().ToLowerInvariant();
        b = b.Trim().ToLowerInvariant();

        if (a.Length == 0 || b.Length == 0) return 0m;
        if (a == b) return 1m;

        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) previous[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }
            (previous, current) = (current, previous);
        }

        var distance = previous[b.Length];
        var longest = Math.Max(a.Length, b.Length);
        return Math.Round(1m - (decimal)distance / longest, 4);
    }

    /// <summary>Share of the term's words that also occur in the description.</summary>
    internal static decimal DescriptionOverlap(string term, string description)
    {
        var termWords = term.ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => w.Length > 2)
            .ToHashSet();

        if (termWords.Count == 0) return 0m;

        var descriptionWords = description.ToLowerInvariant()
            .Split([' ', ',', '.', ';', ':', '(', ')'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet();

        var matched = termWords.Count(descriptionWords.Contains);
        return Math.Round((decimal)matched / termWords.Count, 4);
    }

    private static string BuildExplanation(string term, string label, string matchType, string? description)
    {
        var parts = new List<string>
        {
            matchType switch
            {
                "label" => $"matched the entity label \"{label}\"",
                "alias" => $"matched an alias of \"{label}\"",
                "description" => $"matched text in the description of \"{label}\"",
                _ => $"matched \"{label}\"",
            },
            $"lexical similarity {LexicalSimilarity(term, label).ToString("0.00", CultureInfo.InvariantCulture)}",
        };

        if (!string.IsNullOrWhiteSpace(description))
            parts.Add($"description: \"{description}\"");
        else
            parts.Add("no description available, so the description signal was excluded from the score");

        return string.Join("; ", parts);
    }
}
