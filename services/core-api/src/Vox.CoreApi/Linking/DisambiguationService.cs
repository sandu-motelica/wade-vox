using System.Globalization;
using System.Text;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.External;
using Vox.CoreApi.Models;

namespace Vox.CoreApi.Linking;

/// <summary>
/// Ranks candidate entities for a term using the context the term appeared in.
///
/// Why context is needed at all: the per-source score compares a term string to a
/// label. On that evidence "Java" matches the island and the programming language
/// equally well -- both are exact label matches -- and the ranking is decided by
/// whichever source happened to answer first. The surrounding terms are what settle
/// it: on a page that also mentions "compiler", "bytecode" and "virtual machine",
/// one candidate's description overlaps that vocabulary and the other's does not.
///
/// Every component of the final score is returned alongside it. A ranking a user
/// cannot interrogate is one they can only accept or ignore, and the point of the
/// confirm/reject workflow is that they decide.
/// </summary>
public sealed class DisambiguationService
{
    private readonly WikidataAdapter _wikidata;
    private readonly DBpediaAdapter _dbpedia;
    private readonly TimeSpan _budget;

    public DisambiguationService(WikidataAdapter wikidata, DBpediaAdapter dbpedia, ExternalSourceOptions options)
    {
        _wikidata = wikidata;
        _dbpedia = dbpedia;
        _budget = TimeSpan.FromSeconds(Math.Max(options.RankingBudgetSeconds, 1));
    }

    /// <summary>
    /// How the final score divides. Source agreement is weighted highest after the
    /// source's own lexical judgement because two independent knowledge bases naming
    /// the same entity is the strongest signal available here that the entity is the
    /// commonly understood one.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, decimal> Weights =
        new Dictionary<string, decimal>
        {
            ["sourceScore"] = 0.50m,       // the adapter's own lexical and match-type judgement
            ["contextOverlap"] = 0.30m,    // agreement with the terms around it on the page
            ["sourceAgreement"] = 0.12m,   // both knowledge bases proposed the same entity
            ["descriptionPresent"] = 0.08m,// a described entity is a real one, not a stub
        };

    /// <summary>
    /// How many results each source is asked for: the most both adapters support.
    ///
    /// More than the list shows, so that others can take the place of excluded entities.
    /// Fixed rather than grown with the number of exclusions, because the size is part
    /// of the adapters' cache key and of the evidence for source agreement: otherwise
    /// each rejection would repeat a slow lookup and could change the other scores.
    /// </summary>
    private const int SourceLimit = 50;

    /// <param name="excludedUris">Entities already rejected for this term, never proposed again.</param>
    /// <param name="linkedSources">
    /// Sources the term already has a link in. They propose nothing more, but still count as
    /// evidence for what the other source proposes.
    /// </param>
    public async Task<DisambiguationResult> RankAsync(
        string term,
        string language,
        IReadOnlyList<string> context,
        int limit,
        IReadOnlySet<string> excludedUris,
        IReadOnlySet<string> linkedSources,
        CancellationToken cancellationToken = default)
    {
        // Both sources concurrently, under one deadline. One being down must reduce
        // the evidence, not the answer: a ranking is still returned, marked with which
        // source was missing and why.
        //
        // The budget exists because "down" is not the only failure. DBpedia's public
        // endpoint is frequently up but slow -- measured at 22 s for a trivial query
        // while this was written -- and an adapter that retries a slow endpoint three
        // times turns a 10 s timeout into a 30 s wait for a user who is sitting in
        // front of a list of terms. Waiting longer does not make the answer better; it
        // makes the feature unusable. So the deadline is on the whole lookup, and
        // whatever has not arrived by then is reported as unavailable.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_budget);

        IKnowledgeSourceAdapter[] adapters = [_wikidata, _dbpedia];
        if (adapters.All(a => linkedSources.Contains(a.SourceName))) adapters = [];

        var lookups = await Task.WhenAll(adapters.Select(adapter =>
            WithBudgetAsync(adapter, term, language, SourceLimit, deadline.Token, cancellationToken)));
        var contextWords = ContextWords(context);

        // An entity proposed by both sources is recognised by its label, since the two
        // use different IRI schemes and the same thing has a Q-number in one and a
        // DBpedia resource path in the other. Excluded entities still count here:
        // refusing one must not change the score of another.
        var labelCounts = lookups
            .SelectMany(l => l.Candidates)
            .GroupBy(c => Fold(c.Label))
            .ToDictionary(g => g.Key, g => g.Select(c => c.Source).Distinct().Count());

        var ranked = lookups
            .SelectMany(l => l.Candidates)
            .Where(candidate => !excludedUris.Contains(candidate.Uri) && !linkedSources.Contains(candidate.Source))
            .Select(candidate => Rank(candidate, contextWords, labelCounts))
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Label, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();

        return new DisambiguationResult(
            Term: term,
            Language: language,
            ContextTermCount: contextWords.Count,
            Sources: lookups.Select(l => new SourceStatus(
                l.SourceName, l.SourceAvailable, l.Error, l.FromCache,
                l.ElapsedMilliseconds, l.Candidates.Count)).ToList(),
            Candidates: ranked);
    }

    /// <summary>
    /// Runs one adapter under the deadline and turns a timeout into a reported
    /// unavailability rather than an exception.
    ///
    /// The caller's own cancellation is kept distinct: if the user abandoned the
    /// request there is nobody to report to, so that one propagates.
    /// </summary>
    private async Task<CandidateLookupResult> WithBudgetAsync(
        IKnowledgeSourceAdapter adapter, string term, string language, int limit,
        CancellationToken deadline, CancellationToken callerToken)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            return await adapter.FindCandidatesAsync(term, language, limit, deadline);
        }
        catch (OperationCanceledException) when (!callerToken.IsCancellationRequested)
        {
            return CandidateLookupResult.Unavailable(
                adapter.SourceName,
                $"{adapter.SourceName} did not answer within the {_budget.TotalSeconds:0}s ranking budget.",
                started.ElapsedMilliseconds);
        }
    }

    private static RankedCandidate Rank(
        CandidateRow candidate, IReadOnlySet<string> contextWords, IReadOnlyDictionary<string, int> labelCounts)
    {
        var contextOverlap = ContextOverlap(candidate, contextWords);
        var agreement = labelCounts.GetValueOrDefault(Fold(candidate.Label), 1) > 1 ? 1m : 0m;
        var described = string.IsNullOrWhiteSpace(candidate.Description) ? 0m : 1m;

        var parts = new Dictionary<string, decimal>
        {
            ["sourceScore"] = candidate.Score,
            ["contextOverlap"] = contextOverlap,
            ["sourceAgreement"] = agreement,
            ["descriptionPresent"] = described,
        };

        var score = Math.Round(parts.Sum(p => Weights[p.Key] * p.Value), 4);

        return new RankedCandidate(
            Uri: candidate.Uri,
            Label: candidate.Label,
            Description: candidate.Description,
            Source: candidate.Source,
            Score: score,
            ScoreParts: parts,
            Explanation: Explain(parts, candidate),
            SourceExplanation: candidate.Explanation);
    }

    /// <summary>
    /// How much of the page's vocabulary the candidate's description uses.
    ///
    /// Deliberately a share of the *description's* content words rather than of the
    /// context, because a description is a sentence and the context can be dozens of
    /// terms: scoring against the context would make a long page score every candidate
    /// the same.
    /// </summary>
    internal static decimal ContextOverlap(CandidateRow candidate, IReadOnlySet<string> contextWords)
    {
        if (contextWords.Count == 0) return 0m;

        var text = $"{candidate.Label} {candidate.Description}";
        var words = ContentWords(text);
        if (words.Count == 0) return 0m;

        var shared = words.Count(contextWords.Contains);
        return Math.Round(Math.Min((decimal)shared / Math.Min(words.Count, 8), 1m), 4);
    }

    private static IReadOnlySet<string> ContextWords(IReadOnlyList<string> context) =>
        context.SelectMany(ContentWords).ToHashSet();

    /// <summary>
    /// Words that occur in almost every description in their language and so match
    /// everything.
    ///
    /// A length threshold cannot do this job: "the", "and", "for", "din" and "care"
    /// are three or more characters, while "web", "sql", "api" and "rdf" are exactly
    /// the short words that must survive. Only a list distinguishes them.
    /// </summary>
    private static readonly HashSet<string> FunctionWords =
    [
        // English
        "the", "and", "for", "that", "this", "with", "from", "are", "was", "were",
        "its", "his", "her", "their", "which", "who", "has", "have", "had", "into",
        "also", "such", "other", "than", "then", "used", "use", "using", "one",
        // Romanian, diacritic-folded to match how everything else is folded.
        "care", "este", "sunt", "pentru", "prin", "din", "dintr", "unei", "unui",
        "este", "fost", "sau", "dar", "mai", "fie", "ale", "lui", "său", "sau",
        "acest", "aceasta", "aceste", "acestei", "poate", "pot", "fiind", "asupra",
    ];

    private static List<string> ContentWords(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];

        return text
            .Split([' ', ',', '.', ';', ':', '(', ')', '-', '/', '"', '\''],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Fold)
            // Two characters and under are articles and prepositions in both supported
            // languages; longer function words are listed, because length alone keeps
            // "the" and would drop "web".
            .Where(w => w.Length > 2 && !FunctionWords.Contains(w))
            .Distinct()
            .ToList();
    }

    /// <summary>Case- and diacritic-folded, so "bază" and "baza" are the same word.</summary>
    private static string Fold(string value)
    {
        var normalized = value.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        return string.Concat(normalized.Where(c =>
            CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
    }

    /// <summary>A sentence a reviewer can check, naming the signals that actually fired.</summary>
    private static string Explain(IReadOnlyDictionary<string, decimal> parts, CandidateRow candidate)
    {
        var reasons = new List<string>();

        if (parts["sourceScore"] >= 0.8m) reasons.Add($"{candidate.Source} matched the label closely");
        else if (parts["sourceScore"] >= 0.5m) reasons.Add($"{candidate.Source} matched the label partially");
        else reasons.Add($"{candidate.Source} matched the label weakly");

        if (parts["contextOverlap"] >= 0.5m) reasons.Add("its description uses the vocabulary of this page");
        else if (parts["contextOverlap"] > 0m) reasons.Add("its description shares some vocabulary with this page");
        else reasons.Add("its description shares no vocabulary with this page");

        if (parts["sourceAgreement"] == 1m) reasons.Add("Wikidata and DBpedia both propose it");
        if (parts["descriptionPresent"] == 0m) reasons.Add("the source gives no description");

        return string.Join("; ", reasons) + ".";
    }
}

public sealed record RankedCandidate(
    string Uri,
    string Label,
    string? Description,
    string Source,
    decimal Score,
    IReadOnlyDictionary<string, decimal> ScoreParts,
    string Explanation,
    string SourceExplanation);

public sealed record SourceStatus(
    string Name, bool Available, string? Error, bool FromCache, long ElapsedMs, int CandidateCount);

public sealed record DisambiguationResult(
    string Term,
    string Language,
    int ContextTermCount,
    IReadOnlyList<SourceStatus> Sources,
    IReadOnlyList<RankedCandidate> Candidates);
