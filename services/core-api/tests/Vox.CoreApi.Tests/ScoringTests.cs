using Vox.CoreApi.External;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// Unit tests for candidate scoring. These run without any network or container, and
/// they pin the behaviour the plan commits to: signals that are absent are excluded
/// and the remaining weights renormalised, rather than counted as zero.
/// </summary>
public class ScoringTests
{
    [Theory]
    [InlineData("Semantic Web", "Semantic Web", 1.0)]
    [InlineData("semantic web", "Semantic Web", 1.0)]   // case-folded
    [InlineData("Semantic Web", "Sematic Web", 0.9167)] // one deletion out of 12
    [InlineData("RDF", "Resource Description Framework", 0.1)]
    public void LexicalSimilarity_is_normalized_edit_distance(string a, string b, decimal expected)
    {
        var actual = WikidataAdapter.LexicalSimilarity(a, b);
        Assert.Equal(expected, actual, precision: 3);
    }

    [Fact]
    public void LexicalSimilarity_of_empty_input_is_zero_not_one()
    {
        Assert.Equal(0m, WikidataAdapter.LexicalSimilarity("", "anything"));
        Assert.Equal(0m, WikidataAdapter.LexicalSimilarity("anything", ""));
    }

    [Fact]
    public void A_label_match_outscores_an_alias_match_for_the_same_label()
    {
        const string term = "knowledge graph";
        const string label = "knowledge graph";

        var onLabel = WikidataAdapter.ScoreCandidate(term, label, "label", "a graph of entities");
        var onAlias = WikidataAdapter.ScoreCandidate(term, label, "alias", "a graph of entities");

        Assert.True(onLabel > onAlias,
            $"expected a label match ({onLabel}) to outscore an alias match ({onAlias})");
    }

    [Fact]
    public void A_missing_description_does_not_penalize_a_candidate()
    {
        // The weights are renormalised over the signals that exist. A candidate with
        // no description must not be scored as if its description disagreed.
        const string term = "ontology";

        var withoutDescription = WikidataAdapter.ScoreCandidate(term, "ontology", "label", null);
        var withDisagreeing = WikidataAdapter.ScoreCandidate(term, "ontology", "label", "unrelated text");

        Assert.True(withoutDescription > withDisagreeing,
            $"a candidate with no description ({withoutDescription}) must outscore one whose " +
            $"description does not mention the term ({withDisagreeing})");
    }

    [Fact]
    public void Every_score_stays_within_the_unit_interval_required_by_SHACL()
    {
        // The SHACL shape constrains vox:mappingScore to [0,1]. If scoring could leave
        // that range, every write of a candidate would be rejected at validation time.
        string?[] descriptions = [null, "", "a knowledge graph of linked entities", "totally unrelated"];
        string[] matchTypes = ["label", "alias", "description", "unknown", "something-new"];
        string[] labels = ["knowledge graph", "Google Knowledge Graph", "x", new string('y', 200)];

        foreach (var description in descriptions)
        foreach (var matchType in matchTypes)
        foreach (var label in labels)
        {
            var score = WikidataAdapter.ScoreCandidate("knowledge graph", label, matchType, description);
            Assert.InRange(score, 0m, 1m);
        }
    }

    [Fact]
    public void DescriptionOverlap_ignores_short_words()
    {
        // "of" and "a" must not count as evidence of agreement.
        Assert.Equal(0m, WikidataAdapter.DescriptionOverlap("a of", "a description of something"));
        Assert.Equal(1m, WikidataAdapter.DescriptionOverlap("knowledge graph", "a knowledge graph"));
    }
}
