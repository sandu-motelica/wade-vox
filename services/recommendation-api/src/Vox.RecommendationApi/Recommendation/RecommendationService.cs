using System.Diagnostics;
using VDS.RDF;
using Vox.RecommendationApi.Configuration;
using Vox.RecommendationApi.Rdf;

namespace Vox.RecommendationApi.Recommendation;

/// <summary>
/// Reads the evidence out of the triple store and hands it to the ranker.
///
/// Every number in a recommendation traces to a row this class read from RDF. There
/// is no fallback list, no seeded "interesting concepts", and nothing random: when
/// the store has nothing to say the answer is an empty list with a reason, which is
/// why the cold-start path exists rather than a default.
/// </summary>
public sealed class RecommendationService
{
    private readonly ReadOnlyRdfStore _store;
    private readonly ScopeResolver _scopes;
    private readonly RecommendationOptions _options;
    private readonly ILogger<RecommendationService> _logger;

    public RecommendationService(
        ReadOnlyRdfStore store, ScopeResolver scopes,
        RecommendationOptions options, ILogger<RecommendationService> logger)
    {
        _store = store;
        _scopes = scopes;
        _options = options;
        _logger = logger;
    }

    public async Task<RecommendationResult> RecommendAsync(
        Uri owner, string language, int? requestedLimit, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.StartNew();
        var limit = Math.Clamp(
            requestedLimit ?? _options.Ranking.DefaultLimit, 1, _options.Ranking.MaximumLimit);

        var readScope = await _scopes.ReadScopeForAsync(owner, cancellationToken);
        var profileScope = _scopes.ProfileScopeFor(owner);

        // Candidates and features come from the caller's readable graphs plus the
        // public taxonomy; preferences and history come from the caller's profile
        // graph alone. Two scopes rather than one because they answer different
        // questions, and widening either would be a different bug.
        var candidates = await LoadCandidatesAsync(readScope, cancellationToken);
        var features = await LoadFeaturesAsync(readScope, cancellationToken);
        var evidence = await LoadEvidenceAsync(owner, profileScope, cancellationToken);

        var ranker = new HybridRanker(_options.Ranking);
        var outcome = ranker.Rank(candidates, features, evidence, language, limit);

        _logger.LogInformation(
            "Ranked {Considered} candidate(s) to {Returned} recommendation(s) using {Strategy} in {Elapsed}ms",
            outcome.CandidatesConsidered, outcome.Recommendations.Count, outcome.Strategy,
            started.ElapsedMilliseconds);

        return new RecommendationResult(
            Language: language,
            CandidatesConsidered: outcome.CandidatesConsidered,
            CandidatesSuppressed: outcome.CandidatesSuppressed,
            ColdStart: outcome.ColdStart,
            Strategy: outcome.Strategy,
            Weights: outcome.Weights,
            Recommendations: outcome.Recommendations,
            ElapsedMilliseconds: started.ElapsedMilliseconds);
    }

    private async Task<IReadOnlyList<Candidate>> LoadCandidatesAsync(
        GraphScope scope, CancellationToken cancellationToken)
    {
        var results = await _store.SelectAsync("q14-candidate-concepts", scope, null, cancellationToken);

        // One row per concept is the usual case, but a concept in two schemes produces
        // two rows. The first is kept and the rest ignored rather than merged: a
        // concept's primary scheme is the one it sorts first under, and inventing a
        // combined topic label would name a scheme that does not exist.
        var byConcept = new Dictionary<Uri, Candidate>();

        foreach (var row in results)
        {
            if (Uri(row, "concept") is not { } concept) continue;
            if (byConcept.ContainsKey(concept)) continue;

            byConcept[concept] = new Candidate(
                Concept: concept,
                Scheme: Uri(row, "scheme"),
                SchemeTitle: Text(row, "schemeTitle"),
                LabelEn: Text(row, "labelEn"),
                LabelRo: Text(row, "labelRo"),
                DefinitionEn: Text(row, "definitionEn"),
                DefinitionRo: Text(row, "definitionRo"));
        }

        return byConcept.Values.ToList();
    }

    private async Task<FeatureIndex> LoadFeaturesAsync(
        GraphScope scope, CancellationToken cancellationToken)
    {
        var results = await _store.SelectAsync("q15-concept-features", scope, null, cancellationToken);

        var byConcept = new Dictionary<Uri, List<Uri>>();
        foreach (var row in results)
        {
            if (Uri(row, "concept") is not { } concept) continue;
            if (Uri(row, "feature") is not { } feature) continue;

            if (!byConcept.TryGetValue(concept, out var list))
                byConcept[concept] = list = [];

            list.Add(feature);
        }

        return new FeatureIndex(
            byConcept.ToDictionary(p => p.Key, p => (IReadOnlyCollection<Uri>)p.Value));
    }

    private async Task<UserEvidence> LoadEvidenceAsync(
        Uri owner, GraphScope profileScope, CancellationToken cancellationToken)
    {
        var parameters = SparqlParameters.Empty.WithUri("person", owner);

        var preferenceRows = await _store.SelectAsync(
            "q16-user-preferences", profileScope, parameters, cancellationToken);
        var interactionRows = await _store.SelectAsync(
            "q17-user-interactions", profileScope, parameters, cancellationToken);

        var preferences = new List<Preference>();
        var languages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in preferenceRows)
        {
            if (Uri(row, "topic") is { } topic
                && decimal.TryParse(Text(row, "weight"), System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var weight))
            {
                preferences.Add(new Preference(topic, weight));
            }

            if (Text(row, "language") is { } language && language.Length > 0) languages.Add(language);
        }

        var interactions = new List<Interaction>();
        foreach (var row in interactionRows)
        {
            if (Uri(row, "target") is not { } target) continue;
            if (Uri(row, "type") is not { } type) continue;
            if (!DateTimeOffset.TryParse(Text(row, "at"),
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AdjustToUniversal
                    | System.Globalization.DateTimeStyles.AssumeUniversal, out var at)) continue;

            interactions.Add(new Interaction(target, LocalName(type), at));
        }

        return new UserEvidence(
            preferences.DistinctBy(p => p.Topic).ToList(),
            languages.OrderBy(l => l, StringComparer.Ordinal).ToList(),
            interactions);
    }

    private static Uri? Uri(VDS.RDF.Query.ISparqlResult row, string variable) =>
        row.TryGetBoundValue(variable, out var node) && node is IUriNode uriNode ? uriNode.Uri : null;

    private static string? Text(VDS.RDF.Query.ISparqlResult row, string variable)
    {
        if (!row.TryGetBoundValue(variable, out var node) || node is null) return null;
        return node is ILiteralNode literal ? literal.Value : node.ToString();
    }

    /// <summary>"…/vocab#Saved" becomes "Saved".</summary>
    private static string LocalName(Uri uri) =>
        uri.Fragment.Length > 1 ? uri.Fragment[1..] : uri.Segments[^1];
}
