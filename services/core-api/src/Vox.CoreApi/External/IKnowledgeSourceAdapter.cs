using Vox.CoreApi.Models;

namespace Vox.CoreApi.External;

/// <summary>
/// A source of candidate entities for a term.
///
/// Every adapter must distinguish three outcomes, because conflating them is what
/// makes entity linking dishonest:
///   * candidates found,
///   * the source answered and has nothing (<see cref="CandidateLookupResult.Candidates"/> empty,
///     <see cref="CandidateLookupResult.SourceAvailable"/> true),
///   * the source could not be reached (<see cref="CandidateLookupResult.SourceAvailable"/> false).
/// The UI must show the third case as an error rather than as "no match".
/// </summary>
public interface IKnowledgeSourceAdapter
{
    string SourceName { get; }

    Task<CandidateLookupResult> FindCandidatesAsync(
        string term, string languageTag, int limit, CancellationToken cancellationToken = default);
}

public sealed record CandidateLookupResult(
    string SourceName,
    bool SourceAvailable,
    IReadOnlyList<CandidateRow> Candidates,
    string? Error,
    bool FromCache,
    long ElapsedMilliseconds)
{
    public static CandidateLookupResult Unavailable(string source, string error, long elapsedMs) =>
        new(source, false, Array.Empty<CandidateRow>(), error, false, elapsedMs);

    public static CandidateLookupResult Found(
        string source, IReadOnlyList<CandidateRow> candidates, bool fromCache, long elapsedMs) =>
        new(source, true, candidates, null, fromCache, elapsedMs);
}
