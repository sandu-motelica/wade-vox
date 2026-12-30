using System.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using VDS.RDF;
using VDS.RDF.Query;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.Models;

namespace Vox.CoreApi.External;

/// <summary>
/// Candidate lookup against the public DBpedia SPARQL endpoint.
///
/// Measured behaviour of that endpoint on 2026-12-17: roughly half
/// of the requests timed out at about 21 seconds, and the separate DBpedia Lookup
/// service was unavailable throughout. See docs/architecture/design-decisions.md. This
/// adapter is therefore built around that reality rather than the happy path:
///   * a short timeout, so a slow endpoint does not hold a user request open,
///   * a bounded number of retries with backoff,
///   * a cache, so a term that resolved once keeps working while the endpoint is down,
///   * an explicit "source unavailable" result that the UI shows as an error.
/// DBpedia Lookup is deliberately not used; the SPARQL endpoint is the documented and
/// more reliable of the two.
/// </summary>
public sealed class DBpediaAdapter : IKnowledgeSourceAdapter
{
    public const string Name = "DBpedia";

    // Three attempts, not two: in those measurements the endpoint answered on the
    // second or third try often enough that two attempts reported a false outage.
    // Measurements are in docs/architecture/design-decisions.md.
    private const int MaxAttempts = 3;

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ExternalSourceOptions _options;
    private readonly ILogger<DBpediaAdapter> _logger;

    public DBpediaAdapter(
        HttpClient httpClient,
        IMemoryCache cache,
        ExternalSourceOptions options,
        ILogger<DBpediaAdapter> logger)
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
        var cacheKey = $"dbpedia:{languageTag}:{limit}:{term.Trim().ToLowerInvariant()}";
        var stopwatch = Stopwatch.StartNew();

        if (_cache.TryGetValue(cacheKey, out IReadOnlyList<CandidateRow>? cached) && cached is not null)
            return CandidateLookupResult.Found(Name, cached, true, stopwatch.ElapsedMilliseconds);

        // Query shape matters more than endpoint availability here: see
        // BuildCandidateQuery for why.
        var queryText = BuildCandidateQuery(term, languageTag, limit);
        if (queryText is null)
            return CandidateLookupResult.Found(Name, Array.Empty<CandidateRow>(), false, stopwatch.ElapsedMilliseconds);

        string? lastError = null;

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                var client = new SparqlQueryClient(_httpClient, new Uri(_options.DBpediaSparqlUrl))
                {
                    // JSON only: DBpedia's XML puts both xml:lang and a datatype on a
                    // literal, which the SPARQL XML parser rejects.
                    ResultsAcceptHeader = "application/sparql-results+json",
                };
                var results = await client.QueryWithResultSetAsync(queryText, cancellationToken);

                var candidates = new List<CandidateRow>();
                foreach (var row in results.Results)
                {
                    if (row["resource"] is not IUriNode resource) continue;
                    var label = row["label"] is ILiteralNode labelNode ? labelNode.Value : resource.Uri.Segments[^1];
                    var abstractText = row.TryGetBoundValue("abstract", out var abstractNode)
                                       && abstractNode is ILiteralNode abstractLiteral
                        ? Shorten(abstractLiteral.Value)
                        : null;

                    candidates.Add(new CandidateRow(
                        Uri: resource.Uri.AbsoluteUri,
                        Label: label,
                        Description: abstractText,
                        Source: Name,
                        Score: WikidataAdapter.ScoreCandidate(term, label, "label", abstractText),
                        Explanation: abstractText is null
                            ? $"exact English label match on the DBpedia resource \"{label}\"; no abstract available in {languageTag}"
                            : $"exact label match on the DBpedia resource \"{label}\"; abstract (CC BY-SA, source: {resource.Uri.AbsoluteUri}): \"{abstractText}\""));
                }

                var ordered = candidates.OrderByDescending(c => c.Score).ToList();
                _cache.Set(cacheKey, (IReadOnlyList<CandidateRow>)ordered,
                    TimeSpan.FromMinutes(_options.CacheTtlMinutes));

                _logger.LogInformation(
                    "DBpedia lookup for '{Term}' returned {Count} candidates in {ElapsedMs} ms (attempt {Attempt})",
                    term, ordered.Count, stopwatch.ElapsedMilliseconds, attempt);

                return CandidateLookupResult.Found(Name, ordered, false, stopwatch.ElapsedMilliseconds);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or RdfException
                                           or Newtonsoft.Json.JsonException
                                       && !cancellationToken.IsCancellationRequested)
            {
                lastError = ex.Message;
                _logger.LogWarning(
                    "DBpedia lookup for '{Term}' failed on attempt {Attempt}/{MaxAttempts}: {Error}",
                    term, attempt, MaxAttempts, ex.Message);

                if (attempt < MaxAttempts)
                    await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt), cancellationToken);
            }
        }

        return CandidateLookupResult.Unavailable(
            Name,
            $"DBpedia SPARQL endpoint unavailable after {MaxAttempts} attempts: {lastError}",
            stopwatch.ElapsedMilliseconds);
    }

    /// <summary>
    /// Builds the candidate query for a term.
    ///
    /// An earlier version filtered with FILTER(LCASE(STR(?label)) = ...) over an
    /// unbound ?label, which asks DBpedia to scan every rdfs:label in the dataset; it
    /// never completed within the timeout. Binding ?label through VALUES lets the
    /// endpoint use its literal index, and the same lookup then returns in seconds.
    ///
    /// DBpedia labels keep their natural case ("Linked data", not "Linked Data"), so a
    /// small bounded set of case variants is offered instead of a case-insensitive
    /// scan. Every variant is bound as a language-tagged literal node through
    /// dotNetRDF, never concatenated, so a term containing a quote or a brace cannot
    /// alter the query structure.
    ///
    /// Returns null when the term is blank.
    /// </summary>
    internal static string? BuildCandidateQuery(string term, string languageTag, int limit)
    {
        var caseVariants = CaseVariants(term);
        if (caseVariants.Count == 0) return null;

        var valuesClause = string.Join(" ", caseVariants.Select((_, i) => $"?variant{i}"));

        var command = new SparqlParameterizedString(
            $$"""
              PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
              PREFIX dbo:  <http://dbpedia.org/ontology/>
              SELECT DISTINCT ?resource ?label ?abstract WHERE {
                VALUES ?label { {{valuesClause}} }
                ?resource rdfs:label ?label .
                OPTIONAL {
                  ?resource dbo:abstract ?abstract .
                  FILTER(LANGMATCHES(LANG(?abstract), ?lang))
                }
                FILTER(!STRSTARTS(STR(?resource), "http://dbpedia.org/resource/Category:"))
              }
              LIMIT {{Math.Clamp(limit, 1, 50)}}
              """);

        var nodeFactory = new NodeFactory();
        foreach (var (variant, index) in caseVariants.Select((v, i) => (v, i)))
            command.SetVariable($"variant{index}", nodeFactory.CreateLiteralNode(variant, languageTag));

        command.SetVariable("lang", nodeFactory.CreateLiteralNode(languageTag));

        return command.ToString();
    }

    /// <summary>
    /// The distinct case variants of a term to look up, in a fixed order and capped in
    /// number. DBpedia stores labels in their natural case, so "linked data" typed by a
    /// user must still find the resource labelled "Linked data".
    /// </summary>
    internal static IReadOnlyList<string> CaseVariants(string term)
    {
        var trimmed = term.Trim();
        if (trimmed.Length == 0) return Array.Empty<string>();

        var lower = trimmed.ToLowerInvariant();
        var sentence = char.ToUpperInvariant(lower[0]) + lower[1..];
        var title = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(lower);

        // Distinct and ordered, so the generated query is stable and cacheable.
        return new[] { trimmed, sentence, title, lower }
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Trims a DBpedia abstract to a short, attributed quotation. DBpedia abstracts are
    /// CC BY-SA; VoX quotes them next to their source URI and does not redistribute
    /// them as its own content. See DATA-LICENSE.md.
    /// </summary>
    private static string Shorten(string abstractText)
    {
        const int maxLength = 280;
        var trimmed = abstractText.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength].TrimEnd() + "…";
    }
}
