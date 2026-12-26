using System.Security.Cryptography;
using System.Text;

namespace SudokuLib.Api.Services;

/// <summary>
/// The two secrets sign-in is made of, and how they are stored.
/// <para>
/// Apart from <see cref="AuthService"/> because it is worth being able to test on its own. Nothing
/// here makes a decision; it makes the values the decisions are made about, and every one of them
/// comes from <see cref="RandomNumberGenerator"/> rather than <see cref="Random"/> — a login token
/// from a seeded pseudo-random generator is a login token somebody else can generate.
/// </para>
/// </summary>
public static class Secrets
{
    #region Fields

    /// <summary>
    /// How many digits a one-time code has. Six, because it is typed by a person reading it off a
    /// phone, and everything that makes six digits safe is in <see cref="Entities.LoginCode"/>.
    /// </summary>
    public const int CodeDigits = 6;

    /// <summary>Bytes of randomness in a session token. 256 bits: not guessable, and never will be.</summary>
    private const int _tokenBytes = 32;

    /// <summary>Bytes of randomness in a code's salt.</summary>
    private const int _saltBytes = 16;

    #endregion
    #region Public properties and methods

    /// <summary>
    /// A new session token: 256 random bits, base64url so that it survives being a cookie value and
    /// an <c>Authorization</c> header without being escaped.
    /// </summary>
    public static string NewToken() =>
        Base64Url(RandomNumberGenerator.GetBytes(_tokenBytes));

    /// <summary>
    /// A new one-time code, as <see cref="CodeDigits"/> digits with any leading zeros kept.
    /// <para>
    /// <see cref="RandomNumberGenerator.GetInt32(int, int)"/> rather than a random number reduced
    /// into range: taking a remainder makes the low codes fractionally likelier than the high ones,
    /// which is a small enough bias to be invisible and a real enough one to be worth not having.
    /// </para>
    /// </summary>
    public static string NewCode() =>
        RandomNumberGenerator.GetInt32(0, 1_000_000).ToString($"D{CodeDigits}");

    /// <summary>A new per-code salt, base64.</summary>
    public static string NewSalt() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(_saltBytes));

    /// <summary>
    /// How a session token is stored: SHA-256, lowercase hex.
    /// <para>
    /// Unsalted and unstretched, deliberately. A password hash is slow because a password is short,
    /// guessable and reused; this is 256 bits of randomness used in one place, so there is nothing
    /// to guess and nothing to be reused — and it is hashed on every single authenticated request,
    /// which is exactly where a deliberately slow function would be felt.
    /// </para>
    /// </summary>
    public static string HashToken(string token) => Hash(token);

    /// <summary>
    /// How a one-time code is stored: SHA-256 of the salt and the digits, lowercase hex.
    /// <para>
    /// Salted, unlike a token, because six digits is a space small enough to precompute: without a
    /// salt, a stolen store plus a table of a million hashes is every code in flight. The salt is
    /// per row, so the table would have to be built again for each one.
    /// </para>
    /// </summary>
    public static string HashCode(string salt, string code) => Hash($"{salt}:{code}");

    /// <summary>
    /// Whether two stored hashes are the same, in time that does not depend on how much of them
    /// matches. Comparing with <c>==</c> would stop at the first differing character and let the
    /// time taken say how close a guess was.
    /// </summary>
    public static bool Same(string left, string right) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(left ?? ""),
            Encoding.UTF8.GetBytes(right ?? ""));

    #endregion
    #region Private and protected members

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    /// <summary>base64 with the two characters that need escaping in a url swapped out, and the padding dropped.</summary>
    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    #endregion
}
