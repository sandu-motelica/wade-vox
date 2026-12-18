using System.Net.Http.Json;
using System.Text.Json;
using Vox.CoreApi.Semantic;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// P6.1: diacritic-insensitive search, and the guard against the two halves of it
/// drifting apart.
///
/// <para>The fold happens in two places that cannot share code -- C# for the text the
/// user typed, a REPLACE chain in q13 for the labels in the store -- because SPARQL 1.1
/// has no normalization function. If the lists stop matching, the search does not fail;
/// it silently stops finding rows. That is what the last test here is for.</para>
/// </summary>
public class SearchTextTests
{
    [Theory]
    // What the Romanian speaker actually types, and what is stored.
    [InlineData("baza", "baza")]
    [InlineData("bază", "baza")]
    [InlineData("BAZĂ", "baza")]
    [InlineData("știință", "stiinta")]
    [InlineData("ştiinţă", "stiinta")]  // the cedilla encoding of the same word
    [InlineData("întrebare", "intrebare")]
    [InlineData("Învățare automată", "invatare automata")]
    [InlineData("TÂRG", "targ")]
    // English is untouched beyond case.
    [InlineData("Knowledge Graph", "knowledge graph")]
    [InlineData("", "")]
    public void Folding_removes_case_and_Romanian_diacritics(string input, string expected) =>
        Assert.Equal(expected, SearchText.Fold(input));

    [Fact]
    public void Folding_is_idempotent()
    {
        foreach (var word in new[] { "bază", "ştiinţă", "Învățare", "plain" })
            Assert.Equal(SearchText.Fold(word), SearchText.Fold(SearchText.Fold(word)));
    }

    [Fact]
    public void Both_encodings_of_s_and_t_comma_fold_to_the_same_text()
    {
        // U+0219/U+021B (comma below, correct) and U+015F/U+0163 (cedilla, older but
        // still common in stored text and on some keyboards).
        Assert.Equal(SearchText.Fold("\u0219i \u021Bara"), SearchText.Fold("\u015Fi \u0163ara"));
    }

    [Fact]
    public void Folding_does_not_touch_other_languages_accents()
    {
        // Deliberately narrow. Folding every combining mark would also fold diacritics
        // that distinguish words rather than decorate them, and it cannot be expressed
        // in SPARQL -- so the store side would do something different from this side.
        Assert.Equal("café", SearchText.Fold("Café"));
        Assert.Equal("müller", SearchText.Fold("Müller"));
    }

    [Fact]
    public void The_query_file_folds_exactly_what_the_code_folds()
    {
        var query = File.ReadAllText(
            Path.Combine(TestPaths.Semantic("queries"), "q13-search-terms.rq"));

        var expected = SearchText.SparqlFold("STR(?searchable)");

        // Whitespace-insensitive: the file wraps the chain across lines for readability.
        static string Squash(string text) =>
            new(text.Where(c => !char.IsWhiteSpace(c)).ToArray());

        Assert.Contains(Squash(expected), Squash(query));
    }

    [Fact]
    public void Every_folded_character_appears_in_the_query_file()
    {
        var query = File.ReadAllText(
            Path.Combine(TestPaths.Semantic("queries"), "q13-search-terms.rq"));

        // The containment check above would still pass if a character were dropped from
        // both sides at once, which is exactly how a fold quietly gets narrower.
        Assert.Equal(7, SearchText.Replacements.Count);
        foreach (var (from, _) in SearchText.Replacements)
            Assert.Contains(from, query);
    }
}

/// <summary>
/// P6.1: the fold reaching the store, through the API, against a real triple store.
///
/// <para><see cref="SearchTextTests"/> proves the two folds agree on paper. This proves
/// the search actually finds the row, which is the thing that was broken.</para>
/// </summary>
public class DiacriticSearchTests : IClassFixture<VoxApiFactory>
{
    private readonly VoxApiFactory _api;

    public DiacriticSearchTests(VoxApiFactory api) => _api = api;

    private async Task<(HttpClient Owner, string Collection)> VocabularyAsync()
    {
        var owner = await _api.ClientForAsync($"dia-{Guid.NewGuid():N}"[..20]);

        var created = await owner.PostAsJsonAsync("/api/v1/collections", new
        {
            titleEn = "Diacritics", titleRo = "Diacritice",
        });
        created.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var collection = body.RootElement.GetProperty("id").GetString()!;

        (string En, string Ro)[] terms =
        [
            ("Database", "Baz\u0103 de date"),
            ("Knowledge", "Cunoa\u0219tere"),
            ("Machine learning", "\u00cenv\u0103\u021bare automat\u0103"),
            ("Science", "\u0218tiin\u021b\u0103"),
        ];

        foreach (var (en, ro) in terms)
        {
            var response = await owner.PostAsJsonAsync(
                $"/api/v1/collections/{collection}/concepts",
                new
                {
                    prefLabels = new[]
                    {
                        new { value = en, language = "en" },
                        new { value = ro, language = "ro" },
                    },
                });
            response.EnsureSuccessStatusCode();
        }

        return (owner, collection);
    }

    private static async Task<int> MatchesAsync(
        HttpClient owner, string collection, string query)
    {
        var response = await owner.GetAsync(
            $"/api/v1/collections/{collection}/search?lang=ro&q={Uri.EscapeDataString(query)}");
        response.EnsureSuccessStatusCode();

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("total").GetInt32();
    }

    [SkippableTheory]
    [InlineData("baza")]                       // typed without diacritics
    [InlineData("baz\u0103")]                  // typed with them
    [InlineData("BAZA")]                       // and in capitals
    public async Task A_romanian_term_is_found_however_its_diacritics_are_typed(string query)
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await VocabularyAsync();

        Assert.Equal(1, await MatchesAsync(owner, collection, query));
    }

    [SkippableFact]
    public async Task Both_encodings_of_s_comma_find_the_same_term()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await VocabularyAsync();

        Assert.Equal(1, await MatchesAsync(owner, collection, "stiinta"));
        Assert.Equal(1, await MatchesAsync(owner, collection, "\u0219tiin\u021b\u0103"));
        Assert.Equal(1, await MatchesAsync(owner, collection, "\u015ftiin\u0163\u0103"));
    }

    [SkippableFact]
    public async Task A_term_with_several_diacritics_is_found_with_none_of_them()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await VocabularyAsync();

        Assert.Equal(1, await MatchesAsync(owner, collection, "invatare automata"));
    }

    [SkippableFact]
    public async Task Folding_does_not_make_the_search_match_everything()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await VocabularyAsync();

        // The failure mode a fold invites: a REPLACE chain with a wrong argument order
        // collapses labels to something that matches any query. An empty query still
        // means "everything", which is how the dashboard lists a collection.
        Assert.Equal(0, await MatchesAsync(owner, collection, "xyz"));
        Assert.Equal(4, await MatchesAsync(owner, collection, ""));
    }

    [SkippableFact]
    public async Task An_english_label_is_still_searchable_in_a_romanian_listing()
    {
        Skip.IfNot(await _api.FusekiReachableAsync(), "Fuseki is not reachable.");
        var (owner, collection) = await VocabularyAsync();

        // Search spans every label a concept carries; the language only decides which
        // one is displayed. Folding must not have narrowed that.
        Assert.Equal(1, await MatchesAsync(owner, collection, "database"));
    }
}
