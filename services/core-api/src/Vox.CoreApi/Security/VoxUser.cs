namespace Vox.CoreApi.Security;

/// <summary>
/// The pseudonymous identity of a caller.
///
/// The identifier is the subject of a signed token. It never names a resource in a
/// collection: ownership uses an opaque IRI minted at registration, and the SHACL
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

        // An email address is a common thing to choose as an identifier. It is
        // personal data, so it is refused rather than hashed and quietly stored.
        if (trimmed.Contains('@')) return false;

        user = new VoxUser(trimmed);
        return true;
    }
}
