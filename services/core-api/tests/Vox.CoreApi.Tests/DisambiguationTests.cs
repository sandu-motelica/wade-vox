using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.External;
using Vox.CoreApi.Linking;
using Vox.CoreApi.Models;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// The context-aware part of the ranking, tested without the network.
///
/// The adapters are covered separately against the live endpoints. What is pinned
/// here is the thing that decides between two candidates the sources rate equally:
/// on label alone, "Java" the island and "Java" the language are indistinguishable,
/// and the ranking has to be decided by the page's own vocabulary or it is decided by
/// whichever source answered first.
/// </summary>
public sealed class DisambiguationTests
{
    private static CandidateRow Candidate(string label, string? description, decimal score = 1.0m,
        string source = "Wikidata") =>
        new($"http://example.org/{label.Replace(' ', '_')}", label, description, source, score, "test");

    [Fact]
    public void The_weights_sum_to_one()
    {
        // Otherwise a score is not comparable to another score, and the 0..1 range the
        // SHACL shape enforces on a stored mapping would be a coincidence.
        Assert.Equal(1.0m, DisambiguationService.Weights.Values.Sum());
    }

    [Fact]
    public void Context_separates_two_candidates_the_source_rates_equally()
    {
        var context = new HashSet<string>
        {
            "compiler", "bytecode", "virtual", "machine", "programming", "runtime",
        };

        var language = DisambiguationService.ContextOverlap(
            Candidate("Java", "object-oriented programming language running on a virtual machine"), context);
        var island = DisambiguationService.ContextOverlap(
            Candidate("Java", "island of Indonesia, the world's most populous island"), context);

        Assert.True(language > island,
            $"the programming language scored {language} and the island {island}.");
    }

    [Fact]
    public void A_candidate_with_no_description_cannot_earn_context_credit()
    {
        var context = new HashSet<string> { "compiler", "bytecode" };

        // It is not punished elsewhere for being undescribed -- descriptionPresent is
        // its own signal -- but it cannot be credited for agreement it never expressed.
        Assert.Equal(0m, DisambiguationService.ContextOverlap(Candidate("Java", null), context));
    }

    [Fact]
    public void An_empty_context_gives_every_candidate_the_same_zero()
    {
        var empty = new HashSet<string>();

        // A term looked up on its own has no context to be aware of. Inventing a score
        // here would make the first collection a user creates rank differently from
        // the same term in a full one, for no reason they could see.
        Assert.Equal(0m, DisambiguationService.ContextOverlap(
            Candidate("Java", "programming language"), empty));
    }

    [Fact]
    public void Matching_folds_case_and_romanian_diacritics()
    {
        // The store holds "bază de date" and a page may well write "baza de date".
        // Treating those as different words would make context awareness useless in
        // Romanian, which is half the point of the feature.
        var context = new HashSet<string> { "baza", "date", "interogare" };

        var overlap = DisambiguationService.ContextOverlap(
            Candidate("SQL", "limbaj pentru interogarea unei baze de date"), context);

        Assert.True(overlap > 0m, "diacritic-folded Romanian context did not match.");
    }

    [Fact]
    public void A_short_word_is_not_a_context_match()
    {
        // "de", "a", "the", "of" occur in every description in both languages. Letting
        // them count would give every candidate the same overlap.
        var context = new HashSet<string> { "the", "of", "de", "la" };

        Assert.Equal(0m, DisambiguationService.ContextOverlap(
            Candidate("Java", "the island of Java"), context));
    }

    [Fact]
    public async Task An_excluded_candidate_gives_its_place_to_the_next_one_and_changes_no_score()
    {
        var before = await RankAsync(10, []);
        var after = await RankAsync(3,
            [StubKnowledgeSources.WikidataGraph, StubKnowledgeSources.WikidataGraphTheory]);

        // Three places, filled from the four remaining entities.
        Assert.Equal(3, after.Candidates.Count);
        Assert.DoesNotContain(after.Candidates, c =>
            c.Uri is StubKnowledgeSources.WikidataGraph or StubKnowledgeSources.WikidataGraphTheory);

        // DBpedia's "Graph" is still backed by the excluded Wikidata entity: refusing one
        // identifier does not make the two sources disagree.
        var scores = before.Candidates.ToDictionary(c => c.Uri, c => c.Score);
        Assert.All(after.Candidates, c => Assert.Equal(scores[c.Uri], c.Score));
        Assert.Equal(1m, after.Candidates.Single(c => c.Uri == StubKnowledgeSources.DBpediaGraph)
            .ScoreParts["sourceAgreement"]);
    }

    [Fact]
    public async Task A_linked_source_proposes_nothing_but_still_counts_as_evidence()
    {
        var ranking = await RankAsync(10, [], WikidataAdapter.Name);

        var only = Assert.Single(ranking.Candidates);
        Assert.Equal(StubKnowledgeSources.DBpediaGraph, only.Uri);
        Assert.Equal(1m, only.ScoreParts["sourceAgreement"]);

        // With a link in both there is nothing to ask for.
        Assert.Empty((await RankAsync(10, [], WikidataAdapter.Name, DBpediaAdapter.Name)).Sources);
    }

    private static Task<DisambiguationResult> RankAsync(
        int limit, string[] excluded, params string[] linkedSources)
    {
        var options = new ExternalSourceOptions();
        var cache = new MemoryCache(new MemoryCacheOptions());
        var http = new HttpClient(new StubKnowledgeSources());

        return new DisambiguationService(
                new WikidataAdapter(http, cache, options, NullLogger<WikidataAdapter>.Instance),
                new DBpediaAdapter(http, cache, options, NullLogger<DBpediaAdapter>.Instance),
                options)
            .RankAsync("Graph", "en", [], limit, excluded.ToHashSet(), linkedSources.ToHashSet());
    }
}
