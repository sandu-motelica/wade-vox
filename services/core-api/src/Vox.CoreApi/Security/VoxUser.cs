namespace Vox.CoreApi.Security;

/// <summary>
/// The pseudonymous identity of a caller.
///
/// P2 uses a demo authentication scheme: the caller presents <c>X-Vox-User</c> with a
/// pseudonymous identifier. This is **not** authentication — it is identification with
/// no proof — and it is labelled as such everywhere it appears, including in the
/// OpenAPI description. It exists so that authorization can be built, tested and
/// demonstrated now, and so that swapping in real tokens later changes one middleware
/// rather than every endpoint.
///
/// The identifier never enters the RDF graph as itself: it is hashed into an opaque
/// resource IRI by <see cref="Semantic.VoxUri.Deterministic"/>, and the SHACL
/// PersonShape refuses personal data outright.
/// </summary>
public sealed record VoxUser(string Identifier)
{
    /// <summary>Rejects identifiers that are empty or implausibly long.</summary>
    public static bool TryParse(string? raw, out VoxUser user)
    {
        user = default!;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var trimmed = raw.Trim();
        if (trimmed.Length is < 1 or > 100) return false;

        // An email address is a common thing to put in such a header by accident. It is
        // personal data, so it is refused rather than hashed and quietly stored.
        if (trimmed.Contains('@')) return false;

        user = new VoxUser(trimmed);
        return true;
    }
}
