using System.Security.Claims;

namespace Vox.RecommendationApi.Security;

/// <summary>
/// The owner IRI of the authenticated caller, read from the validated token.
///
/// Returns null when there is no authenticated caller or when the token carries no
/// usable owner claim. Endpoints turn null into 401: there is no fallback identity,
/// because a default one would read somebody's history or, worse, everybody's.
/// </summary>
public sealed class RequestOwner
{
    private readonly IHttpContextAccessor _accessor;

    public RequestOwner(IHttpContextAccessor accessor) => _accessor = accessor;

    public Uri? Current
    {
        get
        {
            var principal = _accessor.HttpContext?.User;
            if (principal?.Identity?.IsAuthenticated != true) return null;

            var claim = principal.FindFirst(VoxClaims.OwnerUri)?.Value;
            if (claim is null) return null;

            // Still checked, even though this service signed nothing: a token minted by
            // a future version of the Core API could carry something unexpected, and an
            // IRI that is not absolute http(s) would become a malformed graph name.
            if (!Uri.TryCreate(claim, UriKind.Absolute, out var owner)) return null;
            if (owner.Scheme != Uri.UriSchemeHttp && owner.Scheme != Uri.UriSchemeHttps) return null;

            return owner;
        }
    }

    /// <summary>The pseudonym the caller signed in as. For logs and the health echo only.</summary>
    public string? Subject =>
        _accessor.HttpContext?.User is { Identity.IsAuthenticated: true } principal
            ? principal.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? principal.FindFirst("sub")?.Value
            : null;
}

public static class VoxClaims
{
    /// <summary>Must match the Core API's claim name exactly, or every request is a 401.</summary>
    public const string OwnerUri = "vox:owner";
}
