using Microsoft.Extensions.Logging.Abstractions;
using Vox.CoreApi.Extraction;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// HTML parsing tests.
///
/// These are about what gets thrown away. A parser that keeps navigation and cookie
/// banners produces a vocabulary of "Accept all" and "Skip to content", so the
/// assertions are mostly negative: this text must not survive.
/// </summary>
public sealed class HtmlParsingTests
{
    private static HtmlDocumentParser Parser() => new(NullLogger<HtmlDocumentParser>.Instance);

    private const string RealisticPage = """
        <!DOCTYPE html>
        <html lang="en">
        <head>
          <title>Knowledge graph - Encyclopedia</title>
          <script>window.dataLayer = [{'event':'pageview'}];</script>
          <style>.ad { display: block; }</style>
        </head>
        <body>
          <header id="masthead"><a href="/">Encyclopedia home</a></header>
          <nav class="navbar"><ul><li>Main page</li><li>Random article</li><li>Contact us</li></ul></nav>
          <div class="cookie-consent">We use cookies. Accept all cookies to continue browsing.</div>
          <div class="adsbygoogle">Sponsored: buy cheap hosting today</div>
          <main>
            <article>
              <h1>Knowledge graph</h1>
              <p>A knowledge graph is a knowledge base that uses a graph-structured data model
                 to integrate data. It is one of the central ideas of the Semantic Web, and it
                 underpins how search engines and question-answering services represent what
                 they know about the world.</p>
              <p>Knowledge graphs are often used to store interlinked descriptions of entities
                 such as objects, events and abstract concepts, while also encoding the
                 free-form semantics and the relationships that hold between those entities.</p>
              <form action="/search"><label>Search</label><input name="q"><button>Go</button></form>
            </article>
          </main>
          <aside class="sidebar"><h3>Related articles</h3><p>Semantic Web, Linked data</p></aside>
          <div style="display:none">Hidden tracking text that should never be extracted.</div>
          <footer class="site-info">© 2026 Encyclopedia. All rights reserved. Privacy policy.</footer>
          <script>console.log('analytics');</script>
        </body>
        </html>
        """;

    [Fact]
    public async Task Scripts_styles_and_their_contents_are_removed()
    {
        var document = await Parser().ParseAsync(RealisticPage, "https://example.org/kg", null);

        Assert.DoesNotContain("dataLayer", document.Text);
        Assert.DoesNotContain("analytics", document.Text);
        Assert.DoesNotContain("display: block", document.Text);
    }

    [Fact]
    public async Task Navigation_headers_and_footers_are_removed()
    {
        var document = await Parser().ParseAsync(RealisticPage, "https://example.org/kg", null);

        Assert.DoesNotContain("Random article", document.Text);
        Assert.DoesNotContain("Encyclopedia home", document.Text);
        Assert.DoesNotContain("All rights reserved", document.Text);
    }

    [Fact]
    public async Task Advertisements_and_cookie_banners_are_removed()
    {
        var document = await Parser().ParseAsync(RealisticPage, "https://example.org/kg", null);

        Assert.DoesNotContain("Sponsored", document.Text);
        Assert.DoesNotContain("Accept all cookies", document.Text);
    }

    [Fact]
    public async Task Forms_and_their_labels_are_removed()
    {
        // A page's search box must not become vocabulary, and a password field must
        // never be read at all.
        var document = await Parser().ParseAsync(RealisticPage, "https://example.org/kg", null);

        Assert.DoesNotContain("Search", document.Text);
        Assert.DoesNotContain("Go", document.Blocks.Select(b => b.Text).ToList());
    }

    [Fact]
    public async Task Hidden_elements_are_removed()
    {
        var document = await Parser().ParseAsync(RealisticPage, "https://example.org/kg", null);
        Assert.DoesNotContain("Hidden tracking text", document.Text);
    }

    [Fact]
    public async Task The_article_text_survives()
    {
        var document = await Parser().ParseAsync(RealisticPage, "https://example.org/kg", null);

        Assert.Contains("knowledge base", document.Text);
        Assert.Contains("interlinked descriptions", document.Text);
        Assert.Equal("Knowledge graph", document.Title);
    }

    [Fact]
    public async Task The_content_root_is_the_article_not_the_body()
    {
        var document = await Parser().ParseAsync(RealisticPage, "https://example.org/kg", null);
        Assert.Equal("article", document.ContentSelector);
    }

    [Fact]
    public async Task Headings_are_distinguished_from_paragraphs()
    {
        var document = await Parser().ParseAsync(RealisticPage, "https://example.org/kg", null);

        var heading = Assert.Single(document.Blocks, b => b.Kind == BlockKind.Heading);
        Assert.Equal("Knowledge graph", heading.Text);
        Assert.Equal(1, heading.HeadingLevel);
    }

    [Fact]
    public async Task The_declared_language_is_read_from_the_html_element()
    {
        var document = await Parser().ParseAsync(RealisticPage, "https://example.org/kg", null);
        Assert.Equal("en", document.DeclaredLanguage);
    }

    [Fact]
    public async Task Romanian_diacritics_survive_parsing_unchanged()
    {
        const string html = """
            <html lang="ro"><body><article>
              <h1>Graf de cunoștințe</h1>
              <p>Un graf de cunoștințe stochează informații despre entități și relațiile dintre ele.</p>
            </article></body></html>
            """;

        var document = await Parser().ParseAsync(html, "https://example.ro/graf", null);

        Assert.Contains("cunoștințe", document.Text);
        Assert.Contains("ș", document.Text);
        Assert.Contains("ț", document.Text);
        Assert.Equal("ro", document.DeclaredLanguage);
    }

    [Fact]
    public async Task Non_breaking_spaces_and_zero_width_characters_are_normalised()
    {
        // Romanian text copied from the web is full of U+00A0; left alone it splits
        // words into separate terms.
        const string html = "<html><body><article><p>date legate​ și web semantic</p>"
                            + "<p>padding text to make the article long enough to be chosen as content root, "
                            + "because a very short article element is treated as page furniture.</p></article></body></html>";

        var document = await Parser().ParseAsync(html, "https://example.ro/x", null);

        Assert.DoesNotContain(' ', document.Text);
        Assert.DoesNotContain('​', document.Text);
        Assert.Contains("date legate", document.Text);
    }

    [Fact]
    public async Task A_container_whose_text_comes_from_nested_blocks_is_not_collected_twice()
    {
        const string html = """
            <html><body><article>
              <div><p>A sentence that appears exactly once in the document.</p></div>
              <p>Padding so that the article element is long enough to be selected as the content root.</p>
            </article></body></html>
            """;

        var document = await Parser().ParseAsync(html, "https://example.org/x", null);

        var matching = document.Blocks.Count(b => b.Text.Contains("appears exactly once"));
        Assert.Equal(1, matching);
    }

    [Fact]
    public async Task A_page_that_labels_its_content_with_a_boilerplate_word_is_not_emptied()
    {
        // "content" matches no marker, but "widget" does: a page whose article lives
        // in <div class="widget-content"> must not lose its text.
        var html = "<html><body><div class=\"widget-content\"><p>"
                   + string.Join(" ", Enumerable.Repeat("Substantial article text about knowledge graphs.", 10))
                   + "</p></div></body></html>";

        var document = await Parser().ParseAsync(html, "https://example.org/x", null);

        Assert.Contains("knowledge graphs", document.Text);
    }

    [Fact]
    public async Task Malformed_html_does_not_throw()
    {
        const string html = "<html><body><article><p>Unclosed paragraph<div><span>nested";
        var document = await Parser().ParseAsync(html, "https://example.org/x", null);
        Assert.NotNull(document.Text);
    }

    [Fact]
    public async Task A_page_with_no_text_yields_no_blocks_rather_than_throwing()
    {
        var document = await Parser().ParseAsync(
            "<html><body><canvas id=\"app\"></canvas></body></html>", "https://example.org/x", null);

        Assert.Empty(document.Blocks);
    }

    [Fact]
    public async Task Script_content_is_never_executed_and_no_request_is_made()
    {
        // AngleSharp is configured without a requester, so a page referencing a remote
        // resource cannot cause the server to fetch it. This is what stops a captured
        // page being used for server-side request forgery.
        const string html = """
            <html><body>
              <img src="http://127.0.0.1:1/should-not-be-fetched.png">
              <script src="http://127.0.0.1:1/should-not-be-fetched.js"></script>
              <article><p>Ordinary text that should be extracted without incident, with
              enough length to be selected as the content root of this document.</p></article>
            </body></html>
            """;

        var document = await Parser().ParseAsync(html, "https://example.org/x", null);

        Assert.Contains("Ordinary text", document.Text);
        Assert.DoesNotContain("should-not-be-fetched", document.Text);
    }

    [Fact]
    public async Task Citation_markers_are_removed_from_the_text()
    {
        // Encyclopedia references sit inside the sentence, so the number is glued to
        // the preceding word and becomes part of a term. "limbajul D[4" and
        // "acțiuni ș.a.m.d.[5" both reached the vocabulary before this was fixed.
        const string html = """
            <html lang="ro"><body><article>
              <p>Un limbaj de programare<sup class="reference" id="cite_ref-4">[4]</sup> este
              un limbaj formal. Alte acțiuni ș.a.m.d.[5] sunt descrise mai jos, cu destul
              text pentru ca articolul să fie ales drept rădăcină de conținut a paginii.</p>
            </article></body></html>
            """;

        var document = await Parser().ParseAsync(html, "https://ro.example.org/x", null);

        Assert.DoesNotContain("[4]", document.Text);
        Assert.DoesNotContain("[5]", document.Text);
        Assert.Contains("limbaj de programare", document.Text);
    }

    [Theory]
    [InlineData("Un termen[12] simplu", "Un termen simplu")]
    [InlineData("fără referințe", "fără referințe")]
    [InlineData("vezi [see below] pentru detalii", "vezi [see below] pentru detalii")]
    public void Only_short_numeric_brackets_are_stripped(string input, string expected)
        => Assert.Equal(expected, HtmlDocumentParser.StripCitationMarkers(input));

    [Theory]
    [InlineData("", "")]
    [InlineData("  spaced   out  ", "spaced out")]
    [InlineData("tabs\tand\nnewlines", "tabs and newlines")]
    public void Whitespace_collapsing_preserves_every_other_character(string input, string expected)
        => Assert.Equal(expected, HtmlDocumentParser.Collapse(input));
}
