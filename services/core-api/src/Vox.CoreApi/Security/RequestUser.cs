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
    private readonly AccountStore _accounts;
    private GraphScope? _cachedScope;
    private VoxIdentity? _cachedIdentity;
    private bool _identityResolved;

    public RequestUser(IHttpContextAccessor accessor, CollectionCatalog catalog, AccountStore accounts)
    {
        _accessor = accessor;
        _catalog = catalog;
        _accounts = accounts;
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

    /// <summary>
    /// The caller together with the owner IRI their data is filed under, or null.
    ///
    /// The owner IRI is read from the account record, not derived from the identifier
    /// and not taken from the token's own `vox:owner` claim. Deriving it was the P3
    /// defect that let a freshly registered name inherit whatever a P2 header had
    /// stored under it; trusting the claim would let anyone holding a valid token
    /// name another owner and read their graphs. Looking it up means the subject --
    /// the one thing the signature actually attests -- stays the root of every
    /// ownership decision.
    /// </summary>
    public async Task<VoxIdentity?> IdentityAsync(CancellationToken cancellationToken = default)
    {
        if (_identityResolved) return _cachedIdentity;
        _identityResolved = true;

        var user = Current;
        if (user is null) return _cachedIdentity = null;

        var account = await _accounts.FindAsync(user.Identifier, cancellationToken);
        return _cachedIdentity = account is null ? null : new VoxIdentity(user, account.Owner);
    }

    public async Task<GraphScope> ScopeAsync(CancellationToken cancellationToken = default)
    {
        if (_cachedScope is not null) return _cachedScope;

        var identity = await IdentityAsync(cancellationToken);
        _cachedScope = identity is null
            ? GraphScope.Empty
            : await _catalog.ScopeForAsync(identity.Owner, cancellationToken);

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
        var identity = await IdentityAsync(cancellationToken);
        if (identity is null) return null;
        return await _catalog.ResolveReadableGraphAsync(identity.Owner, collectionLocalName, cancellationToken);
    }
}

/// <summary>
/// An authenticated caller: the pseudonym they signed in as, and the opaque IRI that
/// everything they own is filed under. The two are deliberately separate, so that a
/// pseudonym can be freed and reused without carrying data to its next holder.
/// </summary>
public sealed record VoxIdentity(VoxUser User, Uri Owner);
