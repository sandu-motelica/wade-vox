using Vox.RecommendationApi.Configuration;
using Vox.RecommendationApi.Recommendation;
using Xunit;

namespace Vox.RecommendationApi.Tests;

/// <summary>
/// Unit tests for the ranking itself: no HTTP, no triple store, no network.
///
/// Each signal is pinned on its own rather than only through a hybrid score, because
/// in a weighted sum two errors in opposite directions look exactly like no errors.
/// </summary>
public class RankingUnitTests
{
    private const string Id = "https://example.org/vox/id/";
    private static Uri U(string local) => new(Id + local);
    private static Uri Wd(string qid) => new("http://www.wikidata.org/entity/" + qid);

    private static RankingOptions Options() => new();

    private static FeatureIndex IndexOf(params (string Concept, string[] Features)[] entries) =>
        new(entries.ToDictionary(
            e => U(e.Concept),
            e => (IReadOnlyCollection<Uri>)e.Features
                .Select(f => f.StartsWith("wd:") ? Wd(f[3..]) : U(f))
                .ToList()));

    private static Candidate Concept(string local, string? scheme = null, string labelEn = "Label") =>
        new(U(local), scheme is null ? null : U(scheme), scheme, labelEn, null, null, null);

    // --- the paper's three factors ------------------------------------------------

    [Fact]
    public void Popularity_is_the_share_of_concepts_carrying_the_feature()
    {
        var index = IndexOf(
            ("a", ["topic-x"]),
            ("b", ["topic-x"]),
            ("c", ["topic-y"]),
            ("d", ["topic-y"]));

        Assert.Equal(0.5, index.Popularity(U("topic-x")), 6);
        Assert.Equal(0.0, index.Popularity(U("topic-unused")), 6);
    }

    [Fact]
    public void Representativeness_divides_a_concept_among_its_own_features()
    {
        var index = IndexOf(("sparse", ["f1", "f2"]), ("dense", ["f1", "f2", "f3", "f4"]));

        // A feature carries half of a two-feature concept and a quarter of a four-
        // feature one. This is the paper's term-frequency substitute, and the test
        // exists so the substitution cannot be changed without noticing.
        Assert.Equal(0.5, index.Representativeness(U("sparse"), U("f1")), 6);
        Assert.Equal(0.25, index.Representativeness(U("dense"), U("f1")), 6);
    }

    [Fact]
    public void Representativeness_sums_to_one_over_a_concepts_features()
    {
        var index = IndexOf(("c", ["f1", "f2", "f3"]));
        var total = index.FeaturesOf(U("c")).Sum(f => index.Representativeness(U("c"), f));

        // Relied upon by the behaviour signal, which is a weighted average using these
        // as weights and would leave [0,1] if they did not sum to one.
        Assert.Equal(1.0, total, 6);
    }

    [Fact]
    public void A_feature_nothing_else_carries_still_counts_for_half()
    {
        var index = IndexOf(("c", ["unique"]), ("other", ["common"]), ("third", ["common"]));
        var vector = index.VectorFor(U("c"));

        // The popularity floor. Without it a wholly distinctive concept scores zero
        // against everything, which is backwards.
        Assert.True(vector[U("unique")] > 0.0);
    }

    // --- cosine ---------------------------------------------------------------

    [Fact]
    public void Cosine_of_a_vector_with_itself_is_one()
    {
        var index = IndexOf(("c", ["f1", "f2"]));
        var vector = index.VectorFor(U("c"));

        Assert.Equal(1.0, FeatureIndex.Cosine(vector, vector), 6);
    }

    [Fact]
    public void Cosine_with_nothing_in_common_is_zero()
    {
        var index = IndexOf(("left", ["f1"]), ("right", ["f2"]));

        Assert.Equal(0.0, FeatureIndex.Cosine(index.VectorFor(U("left")), index.VectorFor(U("right"))), 6);
    }

    [Fact]
    public void Cosine_against_an_empty_vector_is_zero_not_an_error()
    {
        var index = IndexOf(("c", ["f1"]));

        // The cold-start path depends on this being an answer rather than a divide by
        // zero or a NaN that silently sorts first.
        Assert.Equal(0.0, FeatureIndex.Cosine(index.VectorFor(U("c")), new Dictionary<Uri, double>()), 6);
    }

    // --- decay ----------------------------------------------------------------

    [Fact]
    public void An_interaction_loses_half_its_weight_after_one_half_life()
    {
        var thirtyDaysAgo = DateTimeOffset.UtcNow.AddDays(-30);

        Assert.Equal(0.5, BehaviourScorer.Decay(thirtyDaysAgo, 30.0), 2);
    }

    [Fact]
    public void A_future_timestamp_is_treated_as_fresh_not_amplified()
    {
        var skewed = DateTimeOffset.UtcNow.AddDays(5);

        // Clock skew between the writer and this reader must not produce a weight
        // above 1, which would let a bad clock outrank every honest interaction.
        Assert.Equal(1.0, BehaviourScorer.Decay(skewed, 30.0), 6);
    }

    [Fact]
    public void Saving_counts_for_more_than_viewing_and_dismissing_counts_for_nothing()
    {
        Assert.True(BehaviourScorer.TypeWeight("Saved") > BehaviourScorer.TypeWeight("Viewed"));
        Assert.Equal(0.0, BehaviourScorer.TypeWeight("DismissedRecommendation"));
        Assert.Equal(0.0, BehaviourScorer.TypeWeight("not-a-type"));
    }

    // --- hybrid behaviour -----------------------------------------------------

    [Fact]
    public void Weights_sum_to_one()
    {
        var ranking = Options();

        Assert.Equal(1.00m, ranking.ContentWeight + ranking.ProfileWeight + ranking.BehaviourWeight);
    }

    [Fact]
    public void Configuration_refuses_weights_that_do_not_sum_to_one()
    {
        var ranking = new RankingOptions { ContentWeight = 0.9m, ProfileWeight = 0.9m, BehaviourWeight = 0.9m };

        var error = Assert.Throws<InvalidOperationException>(ranking.Validate);
        Assert.Contains("sum to 1.00", error.Message);
    }

    [Fact]
    public void With_no_evidence_at_all_the_strategy_is_cold_start()
    {
        var index = IndexOf(("a", ["topic-x"]), ("b", ["topic-x"]));
        var outcome = new HybridRanker(Options()).Rank(
            [Concept("a", "topic-x"), Concept("b", "topic-x")],
            index, UserEvidence.Empty, "en", 10);

        Assert.True(outcome.ColdStart);
        Assert.Contains("cold-start", outcome.Strategy);
        // The point of the fallback: a new user still gets something, with an honest
        // label on how it was chosen.
        Assert.Equal(2, outcome.Recommendations.Count);
    }

    [Fact]
    public void A_missing_signal_does_not_cap_the_score_it_is_renormalised_away()
    {
        var index = IndexOf(("a", ["topic-x"]));
        var evidence = new UserEvidence([new Preference(U("topic-x"), 1.0m)], ["en"], []);

        var outcome = new HybridRanker(Options()).Rank([Concept("a", "topic-x")], index, evidence, "en", 10);

        // Profile is the only signal with evidence, so it carries the whole weight.
        // Were content's 0.50 left in the denominator, a perfect profile match would
        // cap at 0.30 and a new user would be permanently penalised for being new.
        Assert.Equal(1.0m, outcome.Weights["profile"]);
        Assert.Equal(0m, outcome.Weights["content"]);
        Assert.True(outcome.Recommendations[0].Score > 0.9);
    }

    [Fact]
    public void A_dismissed_concept_is_removed_rather_than_ranked_low()
    {
        var index = IndexOf(("keep", ["topic-x"]), ("dropped", ["topic-x"]));
        var evidence = new UserEvidence(
            [new Preference(U("topic-x"), 1.0m)], ["en"],
            [new Interaction(U("dropped"), "DismissedRecommendation", DateTimeOffset.UtcNow)]);

        var outcome = new HybridRanker(Options()).Rank(
            [Concept("keep", "topic-x"), Concept("dropped", "topic-x")], index, evidence, "en", 10);

        Assert.DoesNotContain(outcome.Recommendations, r => r.ConceptUri == U("dropped").AbsoluteUri);
        Assert.Equal(1, outcome.CandidatesSuppressed);
    }

    [Fact]
    public void A_liked_concept_is_not_recommended_back_to_the_user()
    {
        var index = IndexOf(("liked", ["topic-x"]), ("neighbour", ["topic-x"]));
        var evidence = new UserEvidence([], [],
            [new Interaction(U("liked"), "LikedRecommendation", DateTimeOffset.UtcNow)]);

        var outcome = new HybridRanker(Options()).Rank(
            [Concept("liked", "topic-x"), Concept("neighbour", "topic-x")], index, evidence, "en", 10);

        // A liked concept is maximally similar to itself. Before this was fixed it
        // returned to the top of its own recommendation list.
        Assert.DoesNotContain(outcome.Recommendations, r => r.ConceptUri == U("liked").AbsoluteUri);
        Assert.Contains(outcome.Recommendations, r => r.ConceptUri == U("neighbour").AbsoluteUri);
    }

    [Fact]
    public void Two_concepts_mapped_to_the_same_external_entity_are_not_both_recommended()
    {
        var index = IndexOf(
            ("mine", ["topic-x", "wd:Q54871"]),
            ("public", ["topic-y", "wd:Q54871"]),
            ("other", ["topic-z"]));

        var outcome = new HybridRanker(Options()).Rank(
            [Concept("mine", "topic-x"), Concept("public", "topic-y"), Concept("other", "topic-z")],
            index, UserEvidence.Empty, "en", 10);

        var returned = outcome.Recommendations.Select(r => r.ConceptUri).ToList();
        Assert.Contains(U("other").AbsoluteUri, returned);
        // A confirmed mapping to the same Wikidata entity is a statement that two
        // concepts are the same thing; offering both is offering one thing twice.
        Assert.Single(returned.Where(uri => uri == U("mine").AbsoluteUri || uri == U("public").AbsoluteUri));
    }

    [Fact]
    public void Concepts_sharing_only_a_scheme_are_never_merged_as_duplicates()
    {
        var index = IndexOf(("a", ["topic-x"]), ("b", ["topic-x"]));

        var outcome = new HybridRanker(Options()).Rank(
            [Concept("a", "topic-x"), Concept("b", "topic-x")], index, UserEvidence.Empty, "en", 10);

        // Sharing a topic is not identity. Treating it as identity would collapse a
        // whole scheme into one recommendation.
        Assert.Equal(2, outcome.Recommendations.Count);
    }

    [Fact]
    public void A_stronger_declared_interest_outranks_a_weaker_one()
    {
        var index = IndexOf(("strong", ["topic-loved"]), ("weak", ["topic-mild"]));
        var evidence = new UserEvidence(
            [new Preference(U("topic-loved"), 0.9m), new Preference(U("topic-mild"), 0.2m)],
            ["en"], []);

        var outcome = new HybridRanker(Options()).Rank(
            [Concept("strong", "topic-loved"), Concept("weak", "topic-mild")], index, evidence, "en", 10);

        Assert.Equal(U("strong").AbsoluteUri, outcome.Recommendations[0].ConceptUri);
    }

    [Fact]
    public void Every_recommendation_explains_itself_in_terms_of_the_signals_scored()
    {
        var index = IndexOf(("a", ["topic-x"]));
        var evidence = new UserEvidence([new Preference(U("topic-x"), 1.0m)], ["en"], []);

        var outcome = new HybridRanker(Options()).Rank([Concept("a", "topic-x")], index, evidence, "en", 10);
        var recommendation = outcome.Recommendations[0];

        Assert.NotEmpty(recommendation.Why);
        // Every signal is reported, including the ones with no evidence, so a reader
        // can see what was considered and not only what won.
        Assert.Contains(recommendation.Signals, s => s.Name == "content");
        Assert.Contains(recommendation.Signals, s => s.Name == "profile");
        Assert.Contains(recommendation.Signals, s => s.Name == "behaviour");
        Assert.All(recommendation.Signals, s => Assert.False(string.IsNullOrWhiteSpace(s.Explanation)));
    }

    [Fact]
    public void A_score_never_leaves_the_zero_to_one_range()
    {
        var index = IndexOf(("a", ["topic-x", "topic-y"]));
        var evidence = new UserEvidence(
            [new Preference(U("topic-x"), 1.0m), new Preference(U("topic-y"), 1.0m)],
            ["en", "ro"],
            [new Interaction(U("a"), "Saved", DateTimeOffset.UtcNow)]);

        // Every signal at maximum, which is where an unclamped weighted sum would
        // overshoot if any component were out of range.
        var outcome = new HybridRanker(Options()).Rank(
            [Concept("a", "topic-x"), Concept("b", "topic-y")], index, evidence, "en", 10);

        Assert.All(outcome.Recommendations, r => Assert.InRange(r.Score, 0.0, 1.0));
    }

    [Fact]
    public void The_published_interaction_weights_match_the_ones_used_for_ranking()
    {
        // The /method endpoint publishes these so a score can be checked by hand.
        // Two copies of a number drift apart; this is what stops them.
        Assert.Equal(Endpoints.RecommendationEndpoints.BehaviourWeights.Saved,
            BehaviourScorer.TypeWeight("Saved"));
        Assert.Equal(Endpoints.RecommendationEndpoints.BehaviourWeights.Liked,
            BehaviourScorer.TypeWeight("LikedRecommendation"));
        Assert.Equal(Endpoints.RecommendationEndpoints.BehaviourWeights.Accepted,
            BehaviourScorer.TypeWeight("AcceptedMapping"));
        Assert.Equal(Endpoints.RecommendationEndpoints.BehaviourWeights.Viewed,
            BehaviourScorer.TypeWeight("Viewed"));
        Assert.Equal(Endpoints.RecommendationEndpoints.BehaviourWeights.Dismissed,
            BehaviourScorer.TypeWeight("DismissedRecommendation"));
    }

    [Fact]
    public void A_romanian_request_falls_back_to_english_and_says_so()
    {
        var index = IndexOf(("a", ["topic-x"]));
        var englishOnly = new Candidate(U("a"), U("topic-x"), "Topic", "English only", null, null, null);

        var outcome = new HybridRanker(Options()).Rank([englishOnly], index, UserEvidence.Empty, "ro", 10);

        Assert.Equal("English only", outcome.Recommendations[0].Label);
        // Marked, not silently substituted: showing an English label under a Romanian
        // request without saying so implies a translation that does not exist.
        Assert.True(outcome.Recommendations[0].LabelIsFallback);
    }

    [Fact]
    public void A_percentage_in_an_explanation_reads_as_English_prose()
    {
        var index = IndexOf(("saved", ["topic-x"]), ("candidate", ["topic-x"]));
        var evidence = new UserEvidence([], [],
            [new Interaction(U("saved"), "Saved", DateTimeOffset.UtcNow)]);

        var outcome = new HybridRanker(Options()).Rank(
            [Concept("candidate", "topic-x")], index, evidence, "en", 10);

        var behaviour = outcome.Recommendations[0].Signals.Single(s => s.Name == "behaviour");

        // "100 %" with a space is what .NET's "P0" produces -- in every culture, the
        // invariant one included, because its percent pattern is literally "n %". In
        // an English sentence that reads as a typo, and this text is shown verbatim.
        Assert.Contains("100%", behaviour.Explanation);
        Assert.DoesNotContain("100 %", behaviour.Explanation);
    }

}
