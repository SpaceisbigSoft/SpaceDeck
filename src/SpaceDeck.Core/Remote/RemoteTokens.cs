using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace SpaceDeck.Core.Remote;

/// <summary>
/// The network dashboard's device tokens. A paired browser keeps its token and sends it with every request; SpaceDeck
/// keeps only the token's SHA-256 (<see cref="Hash"/>) and compares hashes, so settings.json (copied with the profile,
/// synced, backed up) holds nothing that would let anyone use the dashboard. The token is 256 random bits, so a plain
/// hash is enough: there is nothing to guess and no salt is needed.
/// </summary>
public static class RemoteTokens
{
    /// <summary>A new token: 32 random bytes, base64url without padding (43 characters).</summary>
    public static string New() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>The stored form of <paramref name="token"/>: its UTF-8 SHA-256 as 64 lower-case hex digits.</summary>
    public static string Hash(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }

    /// <summary>True for a value <see cref="Hash"/> could have made (64 lower-case hex digits).</summary>
    public static bool IsHash([NotNullWhen(true)] string? value) =>
        value is { Length: 64 } && value.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>
    /// What a device record keeps: <paramref name="storedHash"/> when it is a hash, otherwise the hash of
    /// <paramref name="plainToken"/> (a record from before tokens were hashed: the browser still sends that token, so it
    /// stays paired); null when there is neither (the record can't match any request and is dropped).
    /// </summary>
    public static string? StoredHash(string? storedHash, string? plainToken) =>
        IsHash(storedHash) ? storedHash
        : string.IsNullOrEmpty(plainToken) ? null
        : Hash(plainToken);

    /// <summary>
    /// Whether two hashes are the same, in constant time (no early exit that would tell how much of a guess matched).
    /// </summary>
    public static bool HashesEqual(string givenHash, string storedHash)
    {
        ArgumentNullException.ThrowIfNull(givenHash);
        ArgumentNullException.ThrowIfNull(storedHash);
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(givenHash), Encoding.ASCII.GetBytes(storedHash));
    }
}
