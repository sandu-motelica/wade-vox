using System.Security.Cryptography;

namespace Vox.CoreApi.Security;

/// <summary>
/// Derives and verifies password hashes with PBKDF2-HMAC-SHA256.
///
/// PBKDF2 rather than a plain hash because a password must be expensive to guess:
/// SHA-256 of a password can be tried billions of times a second on commodity
/// hardware, which makes an unsalted digest of a human-chosen password equivalent to
/// storing it. Argon2id would be the better choice and is not in the base library;
/// PBKDF2 with a high iteration count is the strongest option available here without
/// taking a dependency, and the iteration count is stored per account so it can be
/// raised later without invalidating anyone.
///
/// The password itself is never stored, never logged and never returned.
/// </summary>
public sealed class PasswordHasher
{
    /// <summary>OWASP's floor for PBKDF2-HMAC-SHA256 at the time of writing.</summary>
    public const int DefaultIterations = 600_000;

    private const int SaltBytes = 16;
    private const int KeyBytes = 32;

    public (string Hash, string Salt, int Iterations) Hash(string password, int? iterations = null)
    {
        var rounds = iterations ?? DefaultIterations;
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, rounds, HashAlgorithmName.SHA256, KeyBytes);

        return (Convert.ToBase64String(key), Convert.ToBase64String(salt), rounds);
    }

    /// <summary>
    /// Verifies a password in constant time with respect to the stored hash.
    ///
    /// <see cref="CryptographicOperations.FixedTimeEquals"/> rather than SequenceEqual:
    /// an ordinary comparison returns as soon as two bytes differ, and the time it
    /// takes leaks how much of the hash was guessed correctly.
    /// </summary>
    public bool Verify(string password, string storedHash, string storedSalt, int iterations)
    {
        byte[] salt, expected;
        try
        {
            salt = Convert.FromBase64String(storedSalt);
            expected = Convert.FromBase64String(storedHash);
        }
        catch (FormatException)
        {
            // A malformed record cannot authenticate anyone. It is not an exception
            // the caller should have to handle, and it must not look like success.
            return false;
        }

        if (iterations < 1 || expected.Length == 0) return false;

        var actual = Rfc2898DeriveBytes.Pbkdf2(
            password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);

        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>
    /// Burns the same work as a real verification, for an identifier that does not
    /// exist.
    ///
    /// Without this, "no such user" returns immediately while a wrong password takes
    /// the full PBKDF2 cost, and the difference tells an attacker which identifiers
    /// are registered.
    /// </summary>
    public void BurnEquivalentWork(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        _ = Rfc2898DeriveBytes.Pbkdf2(password, salt, DefaultIterations, HashAlgorithmName.SHA256, KeyBytes);
    }
}
