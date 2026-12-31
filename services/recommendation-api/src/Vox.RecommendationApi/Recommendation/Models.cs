namespace Vox.RecommendationApi.Recommendation;

/// <summary>One concept that could be recommended, as read from the store.</summary>
public sealed record Candidate(
    Uri Concept,
    Uri? Scheme,
    string? SchemeTitle,
    string? LabelEn,
    string? LabelRo,
    string? DefinitionEn,
    string? DefinitionRo)
{
    /// <summary>The label in the caller's preferred language, falling back explicitly.</summary>
    public string Label(string language) => language switch
    {
        "ro" => LabelRo ?? LabelEn ?? Concept.AbsoluteUri,
        _ => LabelEn ?? LabelRo ?? Concept.AbsoluteUri,
    };

    public string? Definition(string language) => language switch
    {
        "ro" => DefinitionRo ?? DefinitionEn,
        _ => DefinitionEn ?? DefinitionRo,
    };

    /// <summary>
    /// True when the requested language is not the one the label came back in, so the
    /// client can mark a fallback instead of implying a translation exists.
    /// </summary>
    public bool IsLabelFallback(string language) => language switch
    {
        "ro" => LabelRo is null,
        _ => LabelEn is null,
    };
}

/// <summary>A declared interest, with the strength the user gave it.</summary>
public sealed record Preference(Uri Topic, decimal Weight);

/// <summary>One recorded act, with the time it happened, for decay.</summary>
public sealed record Interaction(Uri Target, string Type, DateTimeOffset At);

/// <summary>
/// What the user has told and shown the service. Assembled once per request and
/// passed to every scorer, so each signal sees exactly the same evidence.
/// </summary>
public sealed record UserEvidence(
    IReadOnlyList<Preference> Preferences,
    IReadOnlyList<string> Languages,
    IReadOnlyList<Interaction> Interactions)
{
    public static UserEvidence Empty => new([], [], []);

    public IReadOnlyList<Uri> SavedConcepts => Interactions
        .Where(i => i.Type is "Saved" or "AcceptedMapping")
        .Select(i => i.Target)
        .Distinct()
        .ToList();

    public IReadOnlyList<Uri> DismissedConcepts => Interactions
        .Where(i => i.Type is "DismissedRecommendation" or "RejectedMapping")
        .Select(i => i.Target)
        .Distinct()
        .ToList();

    /// <summary>
    /// Everything the user has already acted on, in any way.
    ///
    /// All of it stays as evidence and none of it is recommended. The plan's wording
    /// is that the recommender suggests concepts that are *new* to the user, and a
    /// concept they have already saved, liked, dismissed or even opened is not new.
    /// Liking is the case that makes this necessary: a liked concept is maximally
    /// similar to itself, so without this it returns to the top of its own
    /// recommendation list and crowds out the material the like was asking for.
    /// </summary>
    public IReadOnlyList<Uri> EngagedConcepts => Interactions
        .Select(i => i.Target)
        .Distinct()
        .ToList();

    public bool HasProfile => Preferences.Count > 0 || Languages.Count > 0;
    public bool HasBehaviour => Interactions.Count > 0;
}

/// <summary>
/// One part of an explanation as data: a stable code and the values that go into it.
/// Clients build the sentence in the reader's language; the English prose beside it is
/// for logs and for consumers that only want to show something.
/// </summary>
public sealed record Reason(string Code, IReadOnlyDictionary<string, string> Values)
{
    public static Reason Of(string code) => new(code, new Dictionary<string, string>());

    public static Reason Of(string code, string name, string value) =>
        new(code, new Dictionary<string, string> { [name] = value });
}

/// <summary>
/// One signal's contribution, kept separate so a recommendation can be explained in
/// the terms it was actually computed from rather than with a narrative written
/// afterwards.
/// </summary>
public sealed record ScoreSignal(
    string Name, double Value, decimal Weight, string Explanation, IReadOnlyList<Reason> Reasons)
{
    /// <summary>What this signal added to the final score, after renormalisation.</summary>
    public double Contribution => Value * (double)Weight;
}

public sealed record Recommendation(
    string ConceptUri,
    string Label,
    bool LabelIsFallback,
    string? Definition,
    string? Topic,
    string? TopicUri,
    double Score,
    IReadOnlyList<ScoreSignal> Signals,
    string Why,
    IReadOnlyList<Reason> WhyReasons);

public sealed record RecommendationResult(
    string Language,
    int CandidatesConsidered,
    int CandidatesSuppressed,
    bool ColdStart,
    string Strategy,
    IReadOnlyDictionary<string, decimal> Weights,
    IReadOnlyList<Recommendation> Recommendations,
    long ElapsedMilliseconds);
