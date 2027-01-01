using System.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using VDS.RDF;
using VDS.RDF.Query;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.Models;

namespace Vox.CoreApi.External;

/// <summary>
/// Candidate lookup in DBpedia, over SPARQL.
///
/// Two public endpoints serve DBpedia under the same identifiers. QLever answers in a
/// fraction of a second but guarantees nothing; the official endpoint is often slow or
/// down. See docs/architecture/design-decisions.md for the measurements. So:
///   * QLever is asked first, with a short timeout that leaves time for the other one,
///   * the official endpoint is the fallback, with one retry,
///   * answers are cached, so a term that resolved once keeps working during an outage,
///   * if both fail, the result says "source unavailable" and the UI shows an error.
/// </summary>
public sealed class DBpediaAdapter : IKnowledgeSourceAdapter
{
    public const string Name = "DBpedia";

    private static readonly TimeSpan QLeverTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(500);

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

        var queryText = BuildCandidateQuery(term, languageTag, limit);
        if (queryText is null)
            return CandidateLookupResult.Found(Name, Array.Empty<CandidateRow>(), false, stopwatch.ElapsedMilliseconds);

        // The formats differ because dotNetRDF can read only one from each endpoint: QLever
        // adds a member to its JSON that the parser rejects, and DBpedia's XML puts both
        // xml:lang and a datatype on a literal.
        var official = (Url: _options.DBpediaSparqlUrl, Accept: "application/sparql-results+json");
        var attempts = new[] { (Url: _options.DBpediaQLeverUrl, Accept: "application/sparql-results+xml"), official, official };
        string? lastError = null;

        for (var i = 0; i < attempts.Length; i++)
        {
            // Only a retry waits: the other endpoint can be asked at once.
            if (i > 1) await Task.Delay(RetryDelay, cancellationToken);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (i == 0) timeout.CancelAfter(QLeverTimeout);

            try
            {
                var client = new SparqlQueryClient(_httpClient, new Uri(attempts[i].Url))
                {
                    ResultsAcceptHeader = attempts[i].Accept,
                };
                var results = await client.QueryWithResultSetAsync(queryText, timeout.Token);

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
                    "DBpedia lookup for '{Term}' returned {Count} candidates in {ElapsedMs} ms from {Endpoint}",
                    term, ordered.Count, stopwatch.ElapsedMilliseconds, attempts[i].Url);

                return CandidateLookupResult.Found(Name, ordered, false, stopwatch.ElapsedMilliseconds);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or RdfException
                                           or System.Xml.XmlException or Newtonsoft.Json.JsonException
                                       && !cancellationToken.IsCancellationRequested)
            {
                lastError = ex.Message;
                _logger.LogWarning(
                    "DBpedia lookup for '{Term}' failed on {Endpoint}: {Error}", term, attempts[i].Url, ex.Message);
            }
        }

        return CandidateLookupResult.Unavailable(
            Name,
            $"DBpedia unavailable after {attempts.Length} attempts: {lastError}",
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
    /// The abstract's language is compared with "=": with LANGMATCHES, QLever times out.
    /// Redirects ("Linked_Data" to "Linked_data") are left out: they are the same entity.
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
                  FILTER(LANG(?abstract) = ?lang)
                }
                FILTER(!STRSTARTS(STR(?resource), "http://dbpedia.org/resource/Category:"))
                FILTER NOT EXISTS { ?resource dbo:wikiPageRedirects ?target }
              }
              LIMIT {{Math.Clamp(limit, 1, 50)}}
              """);

        var nodeFactory = new NodeFactory();
        foreach (var (variant, index) in caseVariants.Select((v, i) => (v, i)))
            command.SetVariable($"variant{index}", nodeFactory.CreateLiteralNode(variant, languageTag));

        command.SetVariable("lang", nodeFactory.CreateLiteralNode(languageTag.ToLowerInvariant()));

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
