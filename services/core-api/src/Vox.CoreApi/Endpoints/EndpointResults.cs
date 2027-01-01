using Vox.CoreApi.Models;

namespace Vox.CoreApi.Endpoints;

/// <summary>Shared error shapes, so every endpoint fails the same way.</summary>
public static class EndpointResults
{
    public static IResult Unauthenticated() => Results.Json(new ValidationProblem(
        "Not authenticated",
        "Send a bearer token in the Authorization header. Obtain one from " +
        "POST /api/v1/auth/login, or create an account with POST /api/v1/auth/register.",
        Array.Empty<object>(), ErrorCodes.NotAuthenticated),
        statusCode: StatusCodes.Status401Unauthorized);

    public static IResult Conflict(string title, string detail, string code) =>
        Results.Json(new ValidationProblem(title, detail, Array.Empty<object>(), code),
            statusCode: StatusCodes.Status409Conflict);

    /// <summary>
    /// Used both for a collection that does not exist and for one the caller may not
    /// read. The two must be indistinguishable, or the API becomes an oracle for which
    /// identifiers exist.
    /// </summary>
    public static IResult CollectionNotVisible(string collectionId) => Results.Json(new ValidationProblem(
        "Collection not found",
        $"No collection '{collectionId}' is visible to you.",
        Array.Empty<object>(), ErrorCodes.CollectionNotFound),
        statusCode: StatusCodes.Status404NotFound);

    public static IResult PublicConceptNotFound(string conceptUri) =>
        ConceptNotFound($"The public taxonomy has no concept '{conceptUri}'.");

    public static IResult ConceptNotFound(string detail) => Results.Json(new ValidationProblem(
        "Concept not found", detail, Array.Empty<object>(), ErrorCodes.ConceptNotFound),
        statusCode: StatusCodes.Status404NotFound);

    public static IResult RelationNotFound() => Results.Json(new ValidationProblem(
        "Relation not found", "These two concepts do not have this relation.",
        Array.Empty<object>(), ErrorCodes.RelationNotFound),
        statusCode: StatusCodes.Status404NotFound);

    public static IResult MappingNotFound() => Results.Json(new ValidationProblem(
        "Mapping not found", "Nothing was decided about this concept and this entity.",
        Array.Empty<object>(), ErrorCodes.MappingNotFound),
        statusCode: StatusCodes.Status404NotFound);

    /// <summary>
    /// <paramref name="code"/> defaults to the generic one so that the seventeen call
    /// sites that have no better answer stay readable; the ones that do pass theirs.
    /// </summary>
    public static IResult BadRequest(
        string title, string detail, string code = ErrorCodes.InvalidRequest) =>
        Results.Json(new ValidationProblem(title, detail, Array.Empty<object>(), code),
            statusCode: StatusCodes.Status400BadRequest);

    public static IResult UnsupportedLanguage() => BadRequest(
        "Unsupported language",
        $"Supported languages are: {string.Join(", ", Rdf.LanguageTags.Supported.Order())}.",
        ErrorCodes.UnsupportedLanguage);
}
