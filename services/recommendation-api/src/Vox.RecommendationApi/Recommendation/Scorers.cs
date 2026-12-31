using System.Globalization;
using Vox.RecommendationApi.Configuration;

namespace Vox.RecommendationApi.Recommendation;

/// <summary>
/// Content similarity: how like the things this user already engages with a candidate
/// is, measured over curated semantic features.
///
/// This is the component that follows Durao and Dolog most closely -- a cosine between
/// feature vectors, with popularity and representativeness folded into the vector
/// components. What it cannot follow is their use of Affinity as an outer multiplier
/// on the whole similarity: that would zero the content score for every user with no
/// history, and handling exactly those users is a requirement here. Affinity instead
/// drives the behaviour signal, where a zero means "no evidence" and the hybrid
/// renormalises around it.
/// </summary>
internal sealed class ContentScorer
{
    private readonly FeatureIndex _features;
    private readonly IReadOnlyDictionary<Uri, double> _interest;
    private readonly bool _hasInterest;

    public ContentScorer(FeatureIndex features, UserEvidence evidence, RankingOptions ranking)
    {
        _features = features;

        // Each engaged concept contributes its own vector, weighted by what the act
        // says and how long ago it was. A save from this morning should pull harder
        // than a view from last spring.
        var parts = evidence.Interactions
            .Select(i => (i.Target, Weight: BehaviourScorer.TypeWeight(i.Type)
                                            * BehaviourScorer.Decay(i.At, ranking.BehaviourHalfLifeDays)))
            .Where(part => part.Weight > 0.0)
            .ToList();

        _interest = features.Accumulate(parts);
        _hasInterest = _interest.Count > 0;
    }

    public bool Available => _hasInterest;

    public ScoreSignal Score(Candidate candidate, decimal weight)
    {
        if (!_hasInterest)
        {
            return new ScoreSignal("content", 0.0, weight,
                "No content signal: nothing has been saved or opened yet, so there is nothing to be similar to.",
                [Reason.Of("content_no_history")]);
        }

        var similarity = FeatureIndex.Cosine(_features.VectorFor(candidate.Concept), _interest);
        var shared = _features.FeaturesOf(candidate.Concept).Count(_interest.ContainsKey);

        var explanation = shared == 0
            ? "Shares no topic, neighbour or external identifier with anything you have engaged with."
            : $"Shares {shared} semantic feature(s) with concepts you have engaged with.";

        var reason = shared == 0
            ? Reason.Of("content_nothing_shared")
            : Reason.Of("content_shared_features", "count", shared.ToString(CultureInfo.InvariantCulture));

        return new ScoreSignal("content", similarity, weight, explanation, [reason]);
    }
}

/// <summary>
/// Profile match: what the user has declared, as opposed to what they have done.
///
/// Topic match is taken as the best-matching declared interest rather than the
/// average, so declaring a second interest never weakens the first. Language is a
/// separate, smaller part: having a label a user can read is necessary for a
/// recommendation to be useful, but it does not make the concept relevant.
/// </summary>
internal sealed class ProfileScorer
{
    private const double TopicShare = 0.75;
    private const double LanguageShare = 0.25;

    private readonly FeatureIndex _features;
    private readonly UserEvidence _evidence;

    public ProfileScorer(FeatureIndex features, UserEvidence evidence)
    {
        _features = features;
        _evidence = evidence;
    }

    public bool Available => _evidence.HasProfile;

    public ScoreSignal Score(Candidate candidate, decimal weight)
    {
        if (!Available)
        {
            return new ScoreSignal("profile", 0.0, weight,
                "No profile signal: no topics or languages declared yet.",
                [Reason.Of("profile_not_declared")]);
        }

        var (topicScore, matchedTopic) = BestTopicMatch(candidate);
        var languageScore = LanguageMatch(candidate);
        var value = TopicShare * topicScore + LanguageShare * languageScore;

        // Each finding is recorded twice, as prose and as data, in one place so the two
        // cannot drift apart.
        var reasons = new List<string>();
        var coded = new List<Reason>();

        void Because(string prose, Reason reason)
        {
            reasons.Add(prose);
            coded.Add(reason);
        }

        if (matchedTopic is not null)
            Because($"matches your declared interest in {matchedTopic}",
                Reason.Of("profile_interest", "topic", matchedTopic));
        else if (_evidence.Preferences.Count > 0)
            Because("outside the topics you declared", Reason.Of("profile_outside_topics"));

        var languages = string.Join("/", _evidence.Languages);
        if (languageScore > 0.0 && _evidence.Languages.Count > 0)
            Because($"labelled in {languages}", Reason.Of("profile_labelled", "languages", languages));
        else if (_evidence.Languages.Count > 0)
            Because("not labelled in a language you asked for", Reason.Of("profile_not_labelled"));

        if (coded.Count == 0) coded.Add(Reason.Of("profile_nothing_applies"));

        return new ScoreSignal("profile", Math.Clamp(value, 0.0, 1.0), weight,
            reasons.Count == 0 ? "No declared topic or language applies." : Capitalise(string.Join("; ", reasons)) + ".",
            coded);
    }

    /// <summary>
    /// The strongest declared interest that touches this candidate, and its weight.
    ///
    /// A declared topic matches when it is the candidate's scheme, the candidate
    /// itself, or one of its semantic neighbours. The neighbour case is what lets a
    /// stated interest reach material that is not filed directly under it.
    /// </summary>
    private (double Score, string? Topic) BestTopicMatch(Candidate candidate)
    {
        double best = 0.0;
        Uri? bestTopic = null;

        var features = _features.FeaturesOf(candidate.Concept);

        foreach (var preference in _evidence.Preferences)
        {
            var matches = (candidate.Scheme is not null && preference.Topic == candidate.Scheme)
                          || preference.Topic == candidate.Concept
                          || features.Contains(preference.Topic);

            if (!matches) continue;

            var value = (double)Math.Clamp(preference.Weight, 0m, 1m);
            if (value > best) (best, bestTopic) = (value, preference.Topic);
        }

        if (bestTopic is null) return (0.0, null);

        // Prefer the human-readable scheme title when the match was the scheme itself.
        var label = candidate.Scheme is not null && bestTopic == candidate.Scheme && candidate.SchemeTitle is not null
            ? candidate.SchemeTitle
            : LocalName(bestTopic);

        return (best, label);
    }

    private double LanguageMatch(Candidate candidate)
    {
        if (_evidence.Languages.Count == 0) return 0.0;

        return _evidence.Languages.Any(tag => tag switch
        {
            "ro" => candidate.LabelRo is not null,
            "en" => candidate.LabelEn is not null,
            _ => false,
        }) ? 1.0 : 0.0;
    }

    private static string LocalName(Uri uri)
    {
        var text = uri.AbsoluteUri;
        var cut = text.LastIndexOf('/');
        var name = cut >= 0 && cut < text.Length - 1 ? text[(cut + 1)..] : text;
        return name.Replace('-', ' ');
    }

    private static string Capitalise(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}

/// <summary>
/// Behaviour: what the user's own history implies, through the paper's user-tag
/// affinity measure with a time decay added.
///
/// Durao and Dolog define affinity as the share of a user's tagging that involves a
/// given tag, and use it to boost resources carrying the tags that user favours. That
/// carries over almost unchanged: the share of a user's interactions whose target
/// carried a given feature. What is added is decay, because their experiment ran over
/// a fixed bookmark snapshot while this runs over a history that keeps growing, and
/// an interest from a year ago should not outvote one from this week.
/// </summary>
internal sealed class BehaviourScorer
{
    private readonly FeatureIndex _features;
    private readonly Dictionary<Uri, double> _affinity = new();
    private readonly UserEvidence _evidence;

    public BehaviourScorer(FeatureIndex features, UserEvidence evidence, RankingOptions ranking)
    {
        _features = features;
        _evidence = evidence;

        double total = 0.0;
        var weighted = new Dictionary<Uri, double>();

        foreach (var interaction in evidence.Interactions)
        {
            var weight = TypeWeight(interaction.Type) * Decay(interaction.At, ranking.BehaviourHalfLifeDays);
            if (weight <= 0.0) continue;

            total += weight;
            foreach (var feature in features.FeaturesOf(interaction.Target))
                weighted[feature] = weighted.GetValueOrDefault(feature) + weight;
        }

        if (total > 0.0)
        {
            foreach (var (feature, value) in weighted)
                _affinity[feature] = Math.Clamp(value / total, 0.0, 1.0);
        }
    }

    public bool Available => _affinity.Count > 0;

    /// <summary>
    /// How much of this candidate is made of features the user keeps engaging with.
    ///
    /// Representativeness is the weight, and it sums to 1 over a concept's features,
    /// so the result is a weighted average of affinities and stays within [0,1]
    /// without clamping.
    /// </summary>
    public ScoreSignal Score(Candidate candidate, decimal weight)
    {
        if (!Available)
        {
            return new ScoreSignal("behaviour", 0.0, weight,
                "No behaviour signal: no interactions recorded yet.",
                [Reason.Of("behaviour_no_history")]);
        }

        double value = 0.0;
        Uri? strongest = null;
        double strongestAffinity = 0.0;

        foreach (var feature in _features.FeaturesOf(candidate.Concept))
        {
            var affinity = _affinity.GetValueOrDefault(feature);
            value += affinity * _features.Representativeness(candidate.Concept, feature);

            if (affinity > strongestAffinity) (strongest, strongestAffinity) = (feature, affinity);
        }

        var explanation = strongest is null
            ? "None of its features appear in your history."
            // The percent sign is appended rather than left to "P0". Every culture
            // formats a percentage its own way, and the invariant culture is no
            // exception -- its pattern is "n %", with a space, which reads as a typo
            // in an English sentence. Only the number is culture-formatted.
            : string.Format(CultureInfo.InvariantCulture,
                "{0:F0}% of your recorded activity involves one of its features.",
                strongestAffinity * 100);

        var reason = strongest is null
            ? Reason.Of("behaviour_nothing_shared")
            : Reason.Of("behaviour_activity_share", "percent",
                (strongestAffinity * 100).ToString("F0", CultureInfo.InvariantCulture));

        return new ScoreSignal("behaviour", Math.Clamp(value, 0.0, 1.0), weight, explanation, [reason]);
    }

    /// <summary>
    /// What each kind of act is taken to be worth.
    ///
    /// Saving is the strongest positive because it costs the user something. A view is
    /// weak: opening a detail page may mean interest or may mean a mis-click.
    /// Dismissals and rejections contribute nothing here -- they are not negative
    /// weights, because a negative would merely lower the concept while still leaving
    /// it in the list. Suppression happens in the ranker instead, which is what a
    /// person who said "no" actually expects.
    /// </summary>
    public static double TypeWeight(string type) => type switch
    {
        "Saved" => 1.0,
        "AcceptedMapping" => 0.8,
        "LikedRecommendation" => 0.9,
        "Viewed" => 0.3,
        "DismissedRecommendation" => 0.0,
        "RejectedMapping" => 0.0,
        _ => 0.0,
    };

    /// <summary>
    /// Exponential decay by half-life. An act loses half its weight every
    /// <paramref name="halfLifeDays"/> days; one in the future (clock skew between
    /// writer and reader) is treated as fresh rather than given a weight above 1.
    /// </summary>
    public static double Decay(DateTimeOffset at, double halfLifeDays)
    {
        var ageDays = (DateTimeOffset.UtcNow - at).TotalDays;
        if (ageDays <= 0) return 1.0;
        return Math.Pow(0.5, ageDays / halfLifeDays);
    }
}
