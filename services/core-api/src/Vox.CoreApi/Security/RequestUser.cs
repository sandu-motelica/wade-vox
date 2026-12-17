using Microsoft.AspNetCore.Http;

namespace Vox.CoreApi.Security;

/// <summary>
/// Resolves the caller and their readable graphs for one request.
///
/// Registered as scoped, so the ownership lookup happens at most once per request even
/// when several endpoints or helpers ask for the scope.
/// </summary>
public sealed class RequestUser
{
    private readonly IHttpContextAccessor _accessor;
    private readonly CollectionCatalog _catalog;
    private GraphScope? _cachedScope;

    public RequestUser(IHttpContextAccessor accessor, CollectionCatalog catalog)
    {
        _accessor = accessor;
        _catalog = catalog;
    }

    /// <summary>
    /// The authenticated caller, or null when no valid token was presented.
    ///
    /// Read from the claims the authentication middleware produced, never from a
    /// request header. Through P2 this came from <c>X-Vox-User</c>, which the server
    /// believed on sight; the identity is now one this server signed, so a caller
    /// cannot assume another user's identifier -- and because ownership drives read
    /// scope, that is what makes the isolation an access control rather than a
    /// convention.
    ///
    /// Endpoints turn null into 401. There is no fallback user: a default identity
    /// would silently own, or read, somebody else's vocabulary.
    /// </summary>
    public VoxUser? Current
    {
        get
        {
            var principal = _accessor.HttpContext?.User;
            if (principal?.Identity?.IsAuthenticated != true) return null;

            var subject = principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                          ?? principal.FindFirst("sub")?.Value
                          ?? principal.Identity.Name;

            // The claim still has to be a usable identifier. A token this server
            // signed should always carry one, but validating it here means a change
            // to how tokens are minted cannot quietly widen what counts as a user.
            return VoxUser.TryParse(subject, out var user) ? user : null;
        }
    }

    public async Task<GraphScope> ScopeAsync(CancellationToken cancellationToken = default)
    {
        if (_cachedScope is not null) return _cachedScope;

        var user = Current;
        _cachedScope = user is null
            ? GraphScope.Empty
            : await _catalog.ScopeForAsync(user, cancellationToken);

        return _cachedScope;
    }

    /// <summary>
    /// The graph of one collection if the caller may read it, otherwise null.
    ///
    /// "Not yours" and "does not exist" deliberately produce the same answer. Telling
    /// the two apart would let a caller enumerate which collection identifiers exist.
    /// </summary>
    public async Task<Uri?> ReadableCollectionGraphAsync(
        string collectionLocalName, CancellationToken cancellationToken = default)
    {
        var user = Current;
        if (user is null) return null;
        return await _catalog.ResolveReadableGraphAsync(user, collectionLocalName, cancellationToken);
    }
}
