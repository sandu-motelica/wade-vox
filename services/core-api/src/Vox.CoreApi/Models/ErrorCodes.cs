namespace Vox.CoreApi.Models;

/// <summary>
/// The stable identifier on every error body, so a client can say what went wrong in
/// its own language.
///
/// <para>Before this, a failure was a sentence of English prose and nothing else. The
/// dashboard had no choice but to show it, so a Romanian user signing in with the wrong
/// password got "Invalid credentials" inside an otherwise Romanian page -- and any other
/// client would have had to match on the prose, which changes whenever the wording is
/// improved.</para>
///
/// <para>The code is the contract; the prose is a diagnostic. The API's own
/// <c>title</c> and <c>detail</c> stay in English on purpose: they carry dynamic
/// content (which identifier, which SHACL shape, how many seconds) that a translation
/// table cannot hold, and they are what shows up in a log. The language the user reads
/// is decided where the language is known, which is the client.</para>
///
/// <para>Every code here must have an <c>error.&lt;code&gt;</c> entry in both languages
/// of <c>apps/web/src/i18n.tsx</c>. <c>tests/integration/check_error_codes.py</c> checks
/// that, because a code with no translation falls back to English prose and so looks
/// exactly like the defect this replaced.</para>
/// </summary>
public static class ErrorCodes
{
    public const string NotAuthenticated = "not_authenticated";
    public const string SessionExpired = "session_expired";
    public const string InvalidCredentials = "invalid_credentials";
    public const string IdentifierUnavailable = "identifier_unavailable";
    public const string TooManyAttempts = "too_many_attempts";

    public const string CollectionNotFound = "collection_not_found";
    public const string ConceptNotFound = "concept_not_found";
    public const string RelationNotFound = "relation_not_found";
    public const string RelationConflict = "relation_conflict";
    public const string MappingNotFound = "mapping_not_found";
    public const string SourceAlreadyLinked = "source_already_linked";

    public const string InvalidRequest = "invalid_request";
    public const string MalformedRequest = "malformed_request";
    public const string UnsupportedLanguage = "unsupported_language";
    public const string SearchTextTooLong = "search_text_too_long";
    public const string UnknownFilter = "unknown_filter";
    public const string UnknownDecision = "unknown_decision";
    public const string UnknownSource = "unknown_source";
    public const string NothingToChange = "nothing_to_change";
    public const string NoLabel = "no_label";
    public const string InvalidCapture = "invalid_capture";
    public const string InvalidSaveRequest = "invalid_save_request";
    public const string UnusableTopic = "unusable_topic";

    public const string ShaclViolation = "shacl_violation";
    public const string AnalysisUnavailable = "analysis_unavailable";
    public const string KnowledgeSourceUnavailable = "knowledge_source_unavailable";
    public const string UnexpectedError = "unexpected_error";

    /// <summary>
    /// Every code, for the cross-check against the client dictionaries. Reflection over
    /// the constants rather than a second hand-written list, so adding a code cannot
    /// leave this behind.
    /// </summary>
    public static IReadOnlyList<string> All { get; } =
        typeof(ErrorCodes)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(field => field is { IsLiteral: true, IsInitOnly: false })
            .Select(field => (string)field.GetRawConstantValue()!)
            .OrderBy(code => code, StringComparer.Ordinal)
            .ToList();
}
