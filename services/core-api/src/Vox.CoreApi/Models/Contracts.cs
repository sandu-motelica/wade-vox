using System.ComponentModel.DataAnnotations;

namespace Vox.CoreApi.Models;

// Request and response shapes for the endpoints. Validation attributes are the
// first gate; SHACL is the second. Both exist on purpose: the attributes reject a
// malformed request with a clear 400, SHACL guarantees the graph stays well-formed
// even if a future code path forgets to validate the request.

/// <summary>
/// A new collection. The owner is deliberately absent: it is taken from the
/// identity the request arrived with, never from the body. A body-supplied owner
/// would let any caller create a collection in someone else's name and then read it
/// back by claiming that name, because ownership is what the read scope is built
/// from.
///
/// One title is enough, in either language: it is a name, not a term of the
/// vocabulary. The endpoint refuses a request with neither.
/// </summary>
public sealed record CreateCollectionRequest(
    [property: MaxLength(200)] string? TitleEn,
    [property: MaxLength(200)] string? TitleRo,
    [property: MaxLength(1000)] string? Description);

public sealed record CollectionResponse(
    string Id,
    string Uri,
    IReadOnlyDictionary<string, string> Titles,
    string? Description,
    DateTimeOffset Created,
    int ConceptCount);

public sealed record CreateConceptRequest(
    [property: Required] IReadOnlyList<LabelInput> PrefLabels,
    IReadOnlyList<LabelInput>? AltLabels,
    IReadOnlyList<LabelInput>? Definitions,
    IReadOnlyList<string>? BroaderConceptUris,
    IReadOnlyList<string>? RelatedConceptUris);

public sealed record AddPublicConceptRequest([property: Required] string ConceptUri);

public sealed record LabelInput(
    [property: Required, MinLength(1), MaxLength(500)] string Value,
    [property: Required, RegularExpression("^(en|ro)$", ErrorMessage = "Language must be 'en' or 'ro'.")] string Language);

public sealed record ConceptResponse(
    string Id,
    string Uri,
    IReadOnlyList<LabelInput> PrefLabels,
    IReadOnlyList<LabelInput> AltLabels,
    string CollectionUri);

public sealed record TermRow(
    string ConceptUri,
    string Label,
    string LabelLanguage,
    bool UsedFallback,
    int Mentions);

public sealed record UnmappedConceptRow(string ConceptUri, string Label, int PendingCandidates);

public sealed record TranslationGapRow(
    string ConceptUri,
    string? EnglishLabel,
    string? RomanianLabel,
    bool HasEnglish,
    bool HasRomanian,
    string MissingLanguage);

public sealed record ProvenanceRow(
    string ConceptUri,
    string ConceptLabel,
    string TargetUri,
    string? SourceLabel,
    string? SourceLicense,
    string Status,
    decimal? Score,
    string Method,
    string? Explanation,
    DateTimeOffset GeneratedAt,
    string? SkosRelation);

public sealed record CandidateRow(
    string Uri,
    string Label,
    string? Description,
    string Source,
    decimal Score,
    string Explanation);

/// <summary>
/// RFC 9457 style error body, so every failure has the same shape.
///
/// <para><see cref="Code"/> is the part a client should branch on: see
/// <see cref="ErrorCodes"/> for why the prose is not. It is last and optional so that
/// an error raised somewhere this has not reached yet still compiles and still carries
/// a usable message, rather than the whole thing failing to build.</para>
/// </summary>
public sealed record ValidationProblem(
    string Title,
    string Detail,
    IReadOnlyList<object> Errors,
    string? Code = null);
