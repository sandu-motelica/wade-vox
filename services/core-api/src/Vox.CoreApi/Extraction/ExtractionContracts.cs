using System.ComponentModel.DataAnnotations;

namespace Vox.CoreApi.Extraction;

/// <summary>
/// A capture sent by the extension: the HTML of a page, or of a selection within it.
///
/// The HTML is untrusted input. It is size-capped here rather than only at the proxy,
/// because the cap is a property of what this service will agree to parse.
/// </summary>
public sealed record ExtractionRequest
{
    /// <summary>Hard ceiling on a capture, in characters. Roughly 4 MB of UTF-16.</summary>
    public const int MaxHtmlLength = 2_000_000;

    [Required]
    public string Html { get; init; } = string.Empty;

    /// <summary>The page the capture came from. Required: provenance is not optional.</summary>
    [Required]
    public string Url { get; init; } = string.Empty;

    /// <summary>Forces a language instead of detecting one. 'en' or 'ro'.</summary>
    public string? Language { get; init; }

    public int Limit { get; init; } = 40;

    public double MinScore { get; init; } = 0.15;

    /// <summary>True when the user selected part of the page rather than the whole.</summary>
    public bool IsSelection { get; init; }

    /// <summary>
    /// Validates the capture. Returns null when it is acceptable, otherwise the
    /// reason, which goes back to the extension verbatim so a user can act on it.
    /// </summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Html))
            return "The capture contained no HTML.";

        if (Html.Length > MaxHtmlLength)
            return $"The capture is {Html.Length:N0} characters, over the " +
                   $"{MaxHtmlLength:N0} limit. Select a smaller part of the page.";

        if (string.IsNullOrWhiteSpace(Url))
            return "A source URL is required: every extracted term records where it came from.";

        if (!Uri.TryCreate(Url, UriKind.Absolute, out var parsed))
            return $"'{Url}' is not an absolute URL.";

        // Only web pages. This blocks file:// and other schemes that would let a
        // capture claim a provenance the system cannot interpret.
        if (parsed.Scheme is not ("http" or "https"))
            return $"Only http and https pages can be captured; got '{parsed.Scheme}'.";

        if (Limit is < 1 or > 200)
            return "Limit must be between 1 and 200.";

        if (MinScore is < 0 or > 1)
            return "MinScore must be between 0 and 1.";

        return null;
    }
}

public sealed record ExtractionPreview(
    string Url,
    string? Title,
    string Language,
    LanguageVerdict? LanguageDetection,
    IReadOnlyList<ExtractedTerm> Terms,
    ParsingReport Parsing,
    ExtractionStatistics? Statistics,
    string? Note);

public sealed record LanguageVerdict(string Language, double Score, bool Confident, string Reason);

public sealed record ExtractedTerm(
    string Label,
    string Lemma,
    string Normalized,
    string Language,
    double Score,
    IReadOnlyDictionary<string, double>? ScoreParts,
    string Explanation,
    int Frequency,
    int WordCount,
    bool InTitle,
    bool InHeading,
    IReadOnlyList<string> SurfaceForms,
    IReadOnlyList<TermContext> Contexts);

public sealed record TermContext(string SurfaceForm, string Context, string BlockKind);

/// <summary>What the HTML parser discarded, so extraction quality can be judged.</summary>
public sealed record ParsingReport(
    string ContentSelector,
    int RemovedElements,
    int OriginalLength,
    int ExtractedLength,
    double KeptPercentage,
    int Blocks,
    long ParseMilliseconds)
{
    public static ParsingReport From(ParsedDocument document) => new(
        document.ContentSelector,
        document.RemovedElementCount,
        document.OriginalLength,
        document.ExtractedLength,
        document.OriginalLength == 0
            ? 0
            : Math.Round(document.ExtractedLength * 100.0 / document.OriginalLength, 2),
        document.Blocks.Count,
        document.ParseMilliseconds);
}

public sealed record ExtractionStatistics(
    int CharactersAnalysed, bool Truncated, int Blocks, int Sentences,
    int CandidatesBeforeDeduplication, int TermsAfterDeduplication,
    int TermsReturned, double TotalMilliseconds);

/// <summary>The terms a user chose to keep, sent back to be written.</summary>
public sealed record SaveTermsRequest
{
    [Required] public string Url { get; init; } = string.Empty;
    public string? Title { get; init; }
    [Required] public string Language { get; init; } = "en";
    [Required] public IReadOnlyList<ExtractedTerm> Terms { get; init; } = Array.Empty<ExtractedTerm>();

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Url) || !Uri.TryCreate(Url, UriKind.Absolute, out var parsed))
            return "A valid absolute source URL is required.";
        if (parsed.Scheme is not ("http" or "https"))
            return "Only http and https pages can be saved.";
        if (Terms.Count == 0)
            return "No terms were selected.";
        if (Terms.Count > 200)
            return $"Too many terms in one save: {Terms.Count} (limit 200).";
        if (!Rdf.LanguageTags.Supported.Contains(Language))
            return $"Unsupported language '{Language}'.";

        foreach (var term in Terms)
        {
            if (string.IsNullOrWhiteSpace(term.Label))
                return "A term has an empty label.";
            if (term.Label.Length > 200)
                return $"Term label too long: '{term.Label[..40]}…'";
            if (term.Score is < 0 or > 1)
                return $"Term '{term.Label}' has a score outside [0,1].";
            if (!Rdf.LanguageTags.Supported.Contains(term.Language))
                return $"Term '{term.Label}' has unsupported language '{term.Language}'.";
        }

        return null;
    }
}

public sealed record SaveResult(string PageUri, IReadOnlyList<SavedConcept> Concepts, int TriplesWritten);

public sealed record SavedConcept(string Uri, string Label, string Language);
