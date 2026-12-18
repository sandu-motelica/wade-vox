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
            SignInThrottle throttle, CancellationToken ct) =>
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

            // Registration is throttled on the same counter as sign-in. Without it,
            // "is this identifier taken?" is an unlimited oracle: the 409 tells a caller
            // that an account exists, which is the fact the login endpoint goes to
            // some trouble not to reveal.
            if (throttle.RetryAfter(user.Identifier) is { } wait)
                return TooManyAttempts(wait);

            var result = await accounts.RegisterAsync(user.Identifier, request.Password, ct);
            if (!result.Success)
            {
                throttle.RecordFailure(user.Identifier);
                return EndpointResults.Conflict(
                    "Identifier unavailable", result.Error!, Models.ErrorCodes.IdentifierUnavailable);
            }

            // Registering logs you in. The alternative -- register then log in -- adds
            // a round trip and a second chance to mistype the password for no gain.
            return Results.Ok(tokens.Issue(result.User!, result.Owner!));
        })
        .AllowAnonymous()
        .WithName("Register")
        .WithSummary("Creates an account and returns a bearer token.");

        app.MapPost("/api/v1/auth/login", async (
            [FromBody] LoginRequest request,
            AccountStore accounts, TokenService tokens, SignInThrottle throttle,
            CancellationToken ct) =>
        {
            if (!VoxUser.TryParse(request.Identifier, out var user))
                return Unauthorized();

            // Checked before the password is verified. Verification is PBKDF2 at
            // 600,000 iterations and is meant to be slow, so an unthrottled endpoint
            // hands an attacker a denial-of-service lever as well as a guessing one.
            if (throttle.RetryAfter(user.Identifier) is { } wait)
                return TooManyAttempts(wait);

            var account = await accounts.VerifyAsync(user.Identifier, request.Password, ct);

            if (account is null)
            {
                throttle.RecordFailure(user.Identifier);

                // One answer for "no such identifier" and "wrong password".
                // Distinguishing them would turn this endpoint into a way to find out
                // who has an account. The throttle counts both for the same reason: an
                // identifier that is not throttled is an identifier that exists.
                return Unauthorized();
            }

            throttle.RecordSuccess(user.Identifier);
            return Results.Ok(tokens.Issue(user, account.Owner));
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

    /// <summary>
    /// The answer to a throttled attempt. The wait is stated rather than left to the
    /// caller to guess: an honest 429 that says when to come back is the difference
    /// between a limit and an outage.
    /// </summary>
    private static IResult TooManyAttempts(TimeSpan wait)
    {
        var seconds = (int)Math.Ceiling(wait.TotalSeconds);

        // The wait goes in the body for a person and in Retry-After for a client. The
        // body alone left an automated caller to parse English prose or guess, which
        // is how a limit turns into a retry storm.
        var problem = Results.Json(new
        {
            title = "Too many attempts",
            detail = $"Too many failed attempts for this identifier. Try again in {seconds} seconds.",
            errors = Array.Empty<object>(),
            code = Models.ErrorCodes.TooManyAttempts,
            // The number on its own as well as in the sentence. A client that shows
            // this in another language needs the figure, not an English sentence with
            // the figure inside it.
            retryAfterSeconds = seconds,
        }, statusCode: StatusCodes.Status429TooManyRequests);

        return new RetryAfterResult(problem, seconds);
    }

    /// <summary>Wraps a result so it carries a <c>Retry-After</c> header.</summary>
    private sealed class RetryAfterResult(IResult inner, int seconds) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.Headers.RetryAfter = seconds.ToString();
            return inner.ExecuteAsync(httpContext);
        }
    }

    private static IResult Unauthorized() =>
        Results.Json(new Models.ValidationProblem(
            "Sign-in failed",
            "That identifier and password combination was not recognised.",
            Array.Empty<object>(), Models.ErrorCodes.InvalidCredentials),
            statusCode: StatusCodes.Status401Unauthorized);
}

public sealed record RegisterRequest(
    [property: Required, MinLength(1), MaxLength(100)] string Identifier,
    [property: Required, MinLength(8), MaxLength(200)] string Password);

public sealed record LoginRequest(
    [property: Required, MaxLength(100)] string Identifier,
    [property: Required, MaxLength(200)] string Password);
