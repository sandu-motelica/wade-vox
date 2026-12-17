using System.Diagnostics;
using System.Text;
using AngleSharp;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace Vox.CoreApi.Extraction;

/// <summary>
/// Turns captured HTML into the readable text of the document, discarding the parts of
/// a page that are not its content.
///
/// The HTML is untrusted. AngleSharp parses it **inert**: no script execution, no
/// resource loading, no network requests of any kind. That is a deliberate
/// configuration choice (<see cref="Configuration.Default"/> with nothing added), not
/// a default we are relying on, and it is why a captured page cannot attack the server
/// or be used to make the server fetch other URLs.
/// </summary>
public sealed partial class HtmlDocumentParser
{
    private readonly ILogger<HtmlDocumentParser> _logger;
    private readonly IBrowsingContext _context;

    /// <summary>
    /// Elements removed outright: they are never document content. Note `form`,
    /// `input`, `select` and `textarea` — a page's search box and login fields must
    /// never become vocabulary, and a password field must never be read at all.
    /// </summary>
    private static readonly string[] RemovedElements =
    [
        "script", "style", "noscript", "template", "svg", "canvas", "iframe", "object",
        "embed", "nav", "header", "footer", "aside", "form", "input", "select",
        "textarea", "button", "label", "fieldset", "legend", "datalist", "output",
        "progress", "meter", "dialog", "menu", "audio", "video", "track", "map", "area",
    ];

    /// <summary>
    /// Substrings of class and id attributes that mark page furniture rather than
    /// content. Matched case-insensitively against `class`, `id` and `role`.
    ///
    /// This list is a heuristic and will never be complete. It is applied only to
    /// containers, and an element is kept when removing it would discard most of the
    /// document, so a page that labels its article `class="ad-free-content"` does not
    /// lose its text.
    /// </summary>
    private static readonly string[] BoilerplateMarkers =
    [
        "advert", "advertisement", "ads-", "-ads", "adsbygoogle", "banner", "sponsor",
        "promo", "popup", "modal", "overlay", "cookie", "consent", "gdpr", "paywall",
        "newsletter", "subscribe", "signup", "sign-up", "login", "navbar", "navigation",
        "menu", "breadcrumb", "sidebar", "side-bar", "widget", "toolbar", "topbar",
        "footer", "header", "masthead", "social", "share", "sharing", "comment",
        "comments", "disqus", "related-posts", "recommend", "trending", "pagination",
        "pager", "skip-link", "screen-reader", "sr-only", "visually-hidden", "hidden",
        "cookie-notice", "site-info", "metadata-bar", "infobox", "navbox", "mw-jump",
        "mw-editsection", "catlinks", "printfooter", "vector-", "mw-portlet",
    ];

    /// <summary>
    /// Citation markers. On encyclopedia articles these sit inside the sentence, so
    /// the reference number ends up glued to the word before it and becomes part of a
    /// term: "limbajul D[4" and "acțiuni ș.a.m.d.[5" were both extracted from the
    /// Romanian Wikipedia article before this was removed.
    /// </summary>
    private static readonly string[] CitationSelectors =
    [
        "sup.reference", "sup.Template-Fact", ".reference", ".mw-cite-backlink",
        ".citation-needed", "sup[id^=cite_ref]", "span.mw-reflink-text",
    ];

    /// <summary>Selectors tried in order to find the document's main content.</summary>
    private static readonly string[] ContentSelectors =
    [
        "article",
        "main",
        "[role=main]",
        "#mw-content-text",      // MediaWiki, including Romanian Wikipedia
        ".mw-parser-output",
        "#content",
        ".post-content",
        ".entry-content",
        ".article-body",
        ".content",
    ];

    public HtmlDocumentParser(ILogger<HtmlDocumentParser> logger)
    {
        _logger = logger;

        // Default configuration only: no IRequester is registered, so AngleSharp
        // cannot perform any network request while parsing. Nothing is downloaded,
        // which also rules out server-side request forgery through a captured page.
        _context = BrowsingContext.New(AngleSharp.Configuration.Default);
    }

    public async Task<ParsedDocument> ParseAsync(
        string html, string? sourceUrl, string? languageHint, CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();

        var parser = _context.GetService<IHtmlParser>()
                     ?? throw new InvalidOperationException("AngleSharp HTML parser unavailable.");
        var document = await parser.ParseDocumentAsync(html, cancellationToken);

        var title = ExtractTitle(document);
        var declaredLanguage = ExtractDeclaredLanguage(document);

        var root = SelectContentRoot(document, out var selectorUsed);
        var removed = StripNonContent(root);

        var blocks = CollectBlocks(root);
        var text = string.Join("\n\n", blocks.Select(b => b.Text));

        stopwatch.Stop();

        _logger.LogInformation(
            "Parsed {HtmlBytes} bytes of HTML via '{Selector}': {BlockCount} blocks, " +
            "{TextLength} chars, {RemovedCount} elements removed, in {ElapsedMs} ms",
            html.Length, selectorUsed, blocks.Count, text.Length, removed, stopwatch.ElapsedMilliseconds);

        return new ParsedDocument(
            Title: title,
            Text: text,
            Blocks: blocks,
            DeclaredLanguage: declaredLanguage,
            LanguageHint: languageHint,
            SourceUrl: sourceUrl,
            ContentSelector: selectorUsed,
            RemovedElementCount: removed,
            OriginalLength: html.Length,
            ExtractedLength: text.Length,
            ParseMilliseconds: stopwatch.ElapsedMilliseconds);
    }

    private static string? ExtractTitle(IDocument document)
    {
        // An <h1> inside the content is usually the article's own title; <title> often
        // carries the site name as well ("Semantic Web - Wikipedia").
        var h1 = document.QuerySelector("article h1, main h1, h1")?.TextContent?.Trim();
        if (!string.IsNullOrWhiteSpace(h1)) return Collapse(h1);

        var title = document.Title?.Trim();
        return string.IsNullOrWhiteSpace(title) ? null : Collapse(title);
    }

    /// <summary>
    /// The language the document declares, which is a hint and not the truth: pages are
    /// frequently mislabelled, and a Romanian page served by an English CMS often says
    /// `lang="en"`. The NLP service detects the language from the text and the two are
    /// reconciled there.
    /// </summary>
    private static string? ExtractDeclaredLanguage(IDocument document)
    {
        var html = document.DocumentElement?.GetAttribute("lang");
        if (!string.IsNullOrWhiteSpace(html)) return Normalize(html);

        var meta = document.QuerySelector("meta[http-equiv=content-language]")?.GetAttribute("content")
                   ?? document.QuerySelector("meta[name=language]")?.GetAttribute("content")
                   ?? document.QuerySelector("meta[property='og:locale']")?.GetAttribute("content");

        return string.IsNullOrWhiteSpace(meta) ? null : Normalize(meta);

        static string Normalize(string value) =>
            value.Trim().Split(',', '_', '-')[0].ToLowerInvariant();
    }

    private static IElement SelectContentRoot(IDocument document, out string selectorUsed)
    {
        foreach (var selector in ContentSelectors)
        {
            var candidate = document.QuerySelector(selector);
            // A matching element that holds almost no text is page furniture wearing
            // the right name; keep looking rather than returning an empty document.
            if (candidate is not null && candidate.TextContent.Trim().Length > 200)
            {
                selectorUsed = selector;
                return candidate;
            }
        }

        selectorUsed = "body";
        return document.Body ?? document.DocumentElement;
    }

    /// <summary>Removes non-content elements from the subtree. Returns how many went.</summary>
    private int StripNonContent(IElement root)
    {
        var removed = 0;

        foreach (var element in root.QuerySelectorAll(string.Join(",", RemovedElements)).ToList())
        {
            element.Remove();
            removed++;
        }

        // Elements hidden from sighted users are usually not content either. This also
        // catches the "display:none" blocks that carry tracking or alternative markup.
        foreach (var element in root.QuerySelectorAll("[hidden], [aria-hidden=true], [style]").ToList())
        {
            var style = element.GetAttribute("style") ?? string.Empty;
            var isHidden = element.HasAttribute("hidden")
                           || element.GetAttribute("aria-hidden") == "true"
                           || style.Replace(" ", "").Contains("display:none", StringComparison.OrdinalIgnoreCase)
                           || style.Replace(" ", "").Contains("visibility:hidden", StringComparison.OrdinalIgnoreCase);

            if (isHidden) { element.Remove(); removed++; }
        }

        foreach (var element in root.QuerySelectorAll(string.Join(",", CitationSelectors)).ToList())
        {
            element.Remove();
            removed++;
        }

        var totalLength = root.TextContent.Length;

        foreach (var element in root.QuerySelectorAll("div, section, span, ul, ol, li, table, figure, p").ToList())
        {
            if (element.Parent is null) continue;   // already removed with an ancestor

            var marker = $"{element.ClassName} {element.Id} {element.GetAttribute("role")}".ToLowerInvariant();
            if (!BoilerplateMarkers.Any(m => marker.Contains(m, StringComparison.Ordinal))) continue;

            // Refuse to delete the document. If a "sidebar"-looking element holds most
            // of the text, the class name is lying and the text is what matters.
            if (totalLength > 0 && element.TextContent.Length > totalLength * 0.5) continue;

            element.Remove();
            removed++;
        }

        return removed;
    }

    /// <summary>
    /// Collects the document's text as blocks, preserving which heading each came from.
    ///
    /// Blocks rather than one string, because a term appearing in a heading is stronger
    /// evidence than the same term in a footnote, and because a page can mix languages
    /// section by section.
    /// </summary>
    private static List<TextBlock> CollectBlocks(IElement root)
    {
        var blocks = new List<TextBlock>();
        var selector = "h1, h2, h3, h4, h5, h6, p, li, dd, dt, blockquote, figcaption, td, th, pre";

        foreach (var element in root.QuerySelectorAll(selector))
        {
            // Skip a container whose text is entirely supplied by nested blocks, or the
            // same sentence is collected twice and every term in it counted twice.
            if (element.QuerySelector(selector) is not null) continue;

            var text = StripCitationMarkers(Collapse(element.TextContent));
            if (text.Length < 2) continue;

            var kind = element.TagName.ToLowerInvariant() switch
            {
                "h1" or "h2" or "h3" or "h4" or "h5" or "h6" => BlockKind.Heading,
                "li" or "dd" or "dt" => BlockKind.ListItem,
                "td" or "th" => BlockKind.TableCell,
                "pre" => BlockKind.Code,
                "blockquote" or "figcaption" => BlockKind.Quote,
                _ => BlockKind.Paragraph,
            };

            var headingLevel = kind == BlockKind.Heading
                ? int.Parse(element.TagName[1..])
                : (int?)null;

            blocks.Add(new TextBlock(text, kind, headingLevel, blocks.Count));
        }

        return blocks;
    }

    /// <summary>
    /// Collapses runs of whitespace while preserving every other character.
    ///
    /// Written by hand rather than with a regex replace of `\s+` so that non-breaking
    /// spaces and zero-width characters are handled explicitly: Romanian text copied
    /// from the web is full of U+00A0, and treating it as an ordinary space is what
    /// keeps "ş i" from becoming a term.
    /// </summary>
    /// <summary>
    /// Removes bracketed reference numbers that survive element removal.
    ///
    /// Markup is not the only way a citation reaches the text: plain-text copies and
    /// some templates write "[4]" directly. Only short runs of digits are removed, so
    /// genuine bracketed content such as "[see below]" or an array index is kept.
    /// </summary>
    internal static string StripCitationMarkers(string value) =>
        CitationMarker().Replace(value, string.Empty).Replace("  ", " ").Trim();

    [System.Text.RegularExpressions.GeneratedRegex(@"\[\d{1,3}\]")]
    private static partial System.Text.RegularExpressions.Regex CitationMarker();

    internal static string Collapse(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;

        var builder = new StringBuilder(value.Length);
        var lastWasSpace = false;

        foreach (var ch in value)
        {
            // Zero-width and soft-hyphen characters are dropped entirely: they are
            // invisible, and leaving them in splits a word into two different terms.
            if (ch is '​' or '‌' or '‍' or '﻿' or '­') continue;

            var isSpace = char.IsWhiteSpace(ch) || ch == ' ';
            if (isSpace)
            {
                if (!lastWasSpace && builder.Length > 0) builder.Append(' ');
                lastWasSpace = true;
                continue;
            }

            builder.Append(ch);
            lastWasSpace = false;
        }

        return builder.ToString().Trim();
    }
}

public enum BlockKind { Paragraph, Heading, ListItem, TableCell, Quote, Code }

public sealed record TextBlock(string Text, BlockKind Kind, int? HeadingLevel, int Index);

public sealed record ParsedDocument(
    string? Title,
    string Text,
    IReadOnlyList<TextBlock> Blocks,
    string? DeclaredLanguage,
    string? LanguageHint,
    string? SourceUrl,
    string ContentSelector,
    int RemovedElementCount,
    int OriginalLength,
    int ExtractedLength,
    long ParseMilliseconds);
