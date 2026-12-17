using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Vox.CoreApi.Configuration;
using Vox.CoreApi.Security;

namespace Vox.CoreApi.Endpoints;

/// <summary>
/// Registration and login.
///
/// These are the only endpoints that may be reached without a token, and the only
/// ones that ever see a password. A password is read from the body, used, and
/// dropped: it is not logged, not echoed, not stored, and not included in any error.
/// </summary>
public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/auth/register", async (
            [FromBody] RegisterRequest request,
            AccountStore accounts, TokenService tokens, AuthOptions options,
            CancellationToken ct) =>
        {
            if (!VoxUser.TryParse(request.Identifier, out var user))
                return EndpointResults.BadRequest(
                    "Unusable identifier",
                    "Choose an identifier of 1-100 characters that is not an email address. " +
                    "It is a pseudonym, and VoX stores no personal data.");

            if (request.Password.Length < options.MinimumPasswordLength)
                return EndpointResults.BadRequest(
                    "Password too short",
                    $"The password must be at least {options.MinimumPasswordLength} characters.");

            var result = await accounts.RegisterAsync(user.Identifier, request.Password, ct);
            if (!result.Success)
                return EndpointResults.Conflict("Identifier unavailable", result.Error!);

            // Registering logs you in. The alternative -- register then log in -- adds
            // a round trip and a second chance to mistype the password for no gain.
            return Results.Ok(tokens.Issue(result.User!, result.Owner!));
        })
        .AllowAnonymous()
        .WithName("Register")
        .WithSummary("Creates an account and returns a bearer token.");

        app.MapPost("/api/v1/auth/login", async (
            [FromBody] LoginRequest request,
            AccountStore accounts, TokenService tokens, CancellationToken ct) =>
        {
            if (!VoxUser.TryParse(request.Identifier, out var user))
                return Unauthorized();

            var account = await accounts.VerifyAsync(user.Identifier, request.Password, ct);

            // One answer for "no such identifier" and "wrong password". Distinguishing
            // them would turn this endpoint into a way to find out who has an account.
            return account is null ? Unauthorized() : Results.Ok(tokens.Issue(user, account.Owner));
        })
        .AllowAnonymous()
        .WithName("Login")
        .WithSummary("Exchanges an identifier and password for a bearer token.");

        app.MapGet("/api/v1/auth/me", (RequestUser requestUser) =>
        {
            var user = requestUser.Current;
            return user is null
                ? EndpointResults.Unauthenticated()
                : Results.Ok(new { identifier = user.Identifier });
        })
        .WithName("CurrentUser")
        .WithSummary("The identifier the presented token authenticates as.");
    }

    private static IResult Unauthorized() =>
        Results.Json(new Models.ValidationProblem(
            "Sign-in failed",
            "That identifier and password combination was not recognised.",
            Array.Empty<object>()),
            statusCode: StatusCodes.Status401Unauthorized);
}

public sealed record RegisterRequest(
    [property: Required, MinLength(1), MaxLength(100)] string Identifier,
    [property: Required, MinLength(8), MaxLength(200)] string Password);

public sealed record LoginRequest(
    [property: Required, MaxLength(100)] string Identifier,
    [property: Required, MaxLength(200)] string Password);
