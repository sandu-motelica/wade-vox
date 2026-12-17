using System.Security.Cryptography;
using System.Text;

namespace Vox.CoreApi.Semantic;

/// <summary>
/// Mints the local names of VoX resource identifiers.
///
/// Policy, documented in docs/architecture/uri-policy.md:
///   * Identifiers are opaque and stable. They never encode a label, so renaming a
///     concept never changes its identity.
///   * Identifiers are minted from a type prefix plus a random 128-bit value, except
///     where an identifier must be reproducible from its inputs (see <see cref="Deterministic"/>).
///   * A local name is restricted to characters that are safe in an IRI path segment,
///     so no identifier ever needs escaping.
/// </summary>
public static class VoxUri
{
    public const string CollectionPrefix = "collection";
    public const string ConceptPrefix    = "concept";
    public const string OccurrencePrefix = "occurrence";
    public const string MappingPrefix    = "mapping";
    public const string PagePrefix       = "page";
    public const string AccountPrefix    = "account";
    public const string UserPrefix       = "user";
    public const string InteractionPrefix = "interaction";
    public const string PreferencePrefix = "preference";

    /// <summary>A fresh opaque local name, e.g. "concept-9f2c...".</summary>
    public static string Mint(string typePrefix)
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        return $"{typePrefix}-{Convert.ToHexStringLower(bytes)}";
    }

    /// <summary>
    /// A local name derived deterministically from a natural key, used where the same
    /// input must always map to the same resource: a captured page is identified by
    /// its URL, so capturing the same page twice does not create two page resources.
    /// SHA-256 truncated to 128 bits; collision risk at this scale is negligible and
    /// the value is opaque either way.
    /// </summary>
    public static string Deterministic(string typePrefix, string naturalKey)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(naturalKey.Trim().ToLowerInvariant()));
        return $"{typePrefix}-{Convert.ToHexStringLower(hash.AsSpan(0, 16))}";
    }
}
