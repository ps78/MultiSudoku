namespace SudokuLib.Data;

/// <summary>
/// The one form an email address is stored and compared in.
/// <para>
/// An address is the login key, so two spellings of the same mailbox have to be the same row.
/// Without a normal form <c>You@Example.com</c> and <c>you@example.com</c> are two players
/// with two sets of solves, and which one somebody gets depends on how they typed it that morning.
/// </para>
/// </summary>
public static class EmailAddresses
{
    #region Fields

    /// <summary>
    /// Longest address the store keeps, which is the longest an address may be: 64 for the local
    /// part, 1 for the <c>@</c>, 255 for the domain, less the 66 that the path there cannot use.
    /// Sized so that something absurd is a failed insert rather than a silently truncated login.
    /// </summary>
    public const int MaxLength = 254;

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Puts an address into the form the store keeps: trimmed and lowercased.
    /// <para>
    /// Lowercasing the <i>whole</i> address is a deliberate simplification. Only the domain is
    /// case-insensitive by the standard; the local part is the mailbox's own business and
    /// <c>You@</c> may in principle be a different person from <c>you@</c>. No mail provider
    /// anybody here uses works that way, and treating the two as different accounts would be a
    /// confusing way to lose a year of solves, so the store treats an address as the thing a person
    /// says out loud rather than as the thing the standard permits.
    /// </para>
    /// <para>
    /// Invariant rather than current-culture, because the culture of the machine must not decide
    /// who somebody is: a Turkish locale lowercases <c>I</c> to a dotless <c>ı</c>, which would make
    /// the same address fail to match itself on a differently configured host.
    /// </para>
    /// </summary>
    public static string Normalise(string email) =>
        (email ?? throw new ArgumentNullException(nameof(email))).Trim().ToLowerInvariant();

    /// <summary>
    /// Whether this could be an address at all — one <c>@</c>, something either side of it, a dot
    /// in the domain, no whitespace, and short enough to store.
    /// <para>
    /// A typo check and not validation. Whether an address exists is answered by sending a code to
    /// it and seeing whether anybody types the code back, which is the entire point of doing it that
    /// way; this only catches the cases where sending is pointless, so that the mail bill and the
    /// rate limit are not spent on a name with no <c>@</c> in it.
    /// </para>
    /// </summary>
    public static bool IsPlausible(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return false;

        string normalised = Normalise(email);

        if (normalised.Length > MaxLength || normalised.Any(char.IsWhiteSpace))
            return false;

        string[] parts = normalised.Split('@');

        return parts.Length == 2
            && parts[0].Length > 0
            && parts[1].Length > 2
            && parts[1].Contains('.')
            && !parts[1].StartsWith('.')
            && !parts[1].EndsWith('.');
    }

    #endregion
}
