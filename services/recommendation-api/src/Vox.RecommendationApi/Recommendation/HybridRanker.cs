using Vox.RecommendationApi.Configuration;

namespace Vox.RecommendationApi.Recommendation;

/// <summary>
/// Combines the three signals into one ranking, and is the only place that decides
/// what a user finally sees.
///
/// Two things happen here that no individual scorer can do:
///
///   * **Renormalisation.** A signal with no evidence behind it scores zero. Leaving
///     its weight in the denominator would quietly penalise new users for being new --
///     every score would be capped at the share of the weights they happen to have
///     evidence for. Only the available signals are weighted, and their weights are
///     scaled back up to sum to one, so a score means the same thing to everybody.
///
///   * **Suppression.** A dismissal removes a concept rather than lowering it. A
///     negative weight would leave it in the list, further down, to be offered again
///     next week -- which reads as not listening.
/// </summary>
internal sealed class HybridRanker
{
    private readonly RankingOptions _ranking;

    public HybridRanker(RankingOptions ranking) => _ranking = ranking;

    public RankingOutcome Rank(
        IReadOnlyList<Candidate> candidates,
        FeatureIndex features,
        UserEvidence evidence,
        string language,
        int limit)
    {
        var content = new ContentScorer(features, evidence, _ranking);
        var profile = new ProfileScorer(features, evidence);
        var behaviour = new BehaviourScorer(features, evidence, _ranking);

        // Anything the user has already acted on. It all stays as evidence -- the
        // content and behaviour signals are built from exactly these -- but none of it
        // is offered back. Recommending what somebody has already judged is noise at
        // best, and in the case of a dismissal it reads as not listening.
        var suppressed = new HashSet<Uri>(evidence.EngagedConcepts);

        var coldStart = !content.Available && !profile.Available && !behaviour.Available;
        var mostFeatures = candidates.Select(c => features.FeaturesOf(c.Concept).Count).DefaultIfEmpty().Max();

        // Which signals count, and the divisor that scales them back to summing to 1.
        var active = new List<(string Name, decimal Weight)>();
        if (content.Available) active.Add(("content", _ranking.ContentWeight));
        if (profile.Available) active.Add(("profile", _ranking.ProfileWeight));
        if (behaviour.Available) active.Add(("behaviour", _ranking.BehaviourWeight));

        var activeTotal = active.Sum(a => a.Weight);
        decimal Scale(decimal weight) => activeTotal == 0m ? 0m : weight / activeTotal;

        var effective = new Dictionary<string, decimal>
        {
            ["content"] = content.Available ? Scale(_ranking.ContentWeight) : 0m,
            ["profile"] = profile.Available ? Scale(_ranking.ProfileWeight) : 0m,
            ["behaviour"] = behaviour.Available ? Scale(_ranking.BehaviourWeight) : 0m,
        };

        var scored = new List<(Candidate Candidate, double Score, List<ScoreSignal> Signals)>();

        foreach (var candidate in candidates)
        {
            if (suppressed.Contains(candidate.Concept)) continue;

            var signals = new List<ScoreSignal>
            {
                content.Score(candidate, effective["content"]),
                profile.Score(candidate, effective["profile"]),
                behaviour.Score(candidate, effective["behaviour"]),
            };

            double score;
            if (coldStart)
            {
                // Nothing is known about this user, so the best connected concepts come
                // first. `strategy` says so, and the client does not present the list as
                // personalised.
                score = mostFeatures == 0
                    ? 0.0
                    : features.FeaturesOf(candidate.Concept).Count / (double)mostFeatures;
                signals.Add(new ScoreSignal("coldStart", score, 1.0m,
                    "Ranked by how many concepts it connects to, because nothing is known about you yet.",
                    [Reason.Of("cold_start")]));
            }
            else
            {
                score = signals.Sum(s => s.Contribution);
            }

            scored.Add((candidate, Math.Clamp(score, 0.0, 1.0), signals));
        }

        var recommendations = scored
            .OrderByDescending(entry => entry.Score)
            // Concepts of one declared topic can tie; the better connected come first.
            .ThenByDescending(entry => features.FeaturesOf(entry.Candidate.Concept).Count)
            .ThenBy(entry => entry.Candidate.Label(language), StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .Select(entry => new Recommendation(
                ConceptUri: entry.Candidate.Concept.AbsoluteUri,
                Label: entry.Candidate.Label(language),
                LabelIsFallback: entry.Candidate.IsLabelFallback(language),
                Definition: entry.Candidate.Definition(language),
                Topic: entry.Candidate.SchemeTitle,
                TopicUri: entry.Candidate.Scheme?.AbsoluteUri,
                Score: Math.Round(entry.Score, 4),
                Signals: entry.Signals
                    .Select(s => s with { Value = Math.Round(s.Value, 4) })
                    .ToList(),
                Why: Summarise(entry.Signals, coldStart).Text,
                WhyReasons: Summarise(entry.Signals, coldStart).Reasons))
            .ToList();

        return new RankingOutcome(
            recommendations,
            CandidatesConsidered: candidates.Count,
            CandidatesSuppressed: candidates.Count(c => suppressed.Contains(c.Concept)),
            ColdStart: coldStart,
            Strategy: coldStart
                ? "cold-start: ranked by how many concepts each one connects to"
                : $"hybrid over {string.Join(" + ", active.Select(a => a.Name))}",
            Weights: effective);
    }

    private static (string Text, IReadOnlyList<Reason> Reasons) Summarise(
        IReadOnlyList<ScoreSignal> signals, bool coldStart)
    {
        if (coldStart)
        {
            var only = signals.First(s => s.Name == "coldStart");
            return (only.Explanation, only.Reasons);
        }

        // Lead with whichever signal actually carried this recommendation, so the
        // reason given is the reason it ranked, not a list of everything considered.
        var leading = signals
            .Where(s => s.Weight > 0m)
            .OrderByDescending(s => s.Contribution)
            .FirstOrDefault();

        if (leading is null || leading.Contribution <= 0.0)
            return ("Ranked low: none of the available signals support this concept strongly.",
                [Reason.Of("ranked_low")]);

        var supporting = signals
            .Where(s => s != leading && s.Weight > 0m && s.Contribution > 0.0)
            .OrderByDescending(s => s.Contribution);

        var told = supporting.Prepend(leading).ToList();

        return (string.Join(" ", told.Select(s => s.Explanation)), told.SelectMany(s => s.Reasons).ToList());
    }
}

internal sealed record RankingOutcome(
    IReadOnlyList<Recommendation> Recommendations,
    int CandidatesConsidered,
    int CandidatesSuppressed,
    bool ColdStart,
    string Strategy,
    IReadOnlyDictionary<string, decimal> Weights);
