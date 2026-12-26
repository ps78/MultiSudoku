namespace SudokuLib.Data.Entities;

/// <summary>
/// One device a player is signed in on.
/// <para>
/// A row rather than a signed token, because the requirement is to be remembered for a year and the
/// requirement after that one is to be able to stop being remembered. A self-contained token that
/// carries its own claims needs no storage and cannot be withdrawn: a phone left on a train stays
/// signed in until the token expires, whenever that is. A row can be deleted, counted, listed back
/// to the person it belongs to, and told apart from the other three devices they use.
/// </para>
/// <para>
/// <b>The token itself is not here.</b> <see cref="TokenHash"/> is, which is the difference between
/// a leaked store being an embarrassment and a leaked store being a set of working logins. The
/// token is a large random number, so the hash needs no salt and no work factor — there is nothing
/// to guess and no password to be reused elsewhere, which is not true of the six digits in
/// <see cref="LoginCode"/>.
/// </para>
/// </summary>
public class PlayerSession
{
    /// <summary>
    /// Surrogate key, and what a client names when it revokes one of its devices.
    /// <para>
    /// Guessable, deliberately: a revocation is always looked up by id <i>and</i> player, so naming
    /// somebody else's session finds nothing. Identity is <see cref="TokenHash"/>, which is unique.
    /// </para>
    /// </summary>
    public int Id { get; set; }

    public required string PlayerId { get; set; }

    public Player? Player { get; set; }

    /// <summary>
    /// SHA-256 of the session token, lowercase hex. Unique — two sessions cannot share a token, and
    /// an insert is the check.
    /// </summary>
    public required string TokenHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// When this device was last seen, to the day.
    /// <para>
    /// Written at most once a day rather than on every request. The question it answers is "which of
    /// these is the tablet I have not used since spring", and answering it to the second would mean
    /// a write on every read the app makes — which on a Pi, for a fact nobody needs that precisely,
    /// is the wrong trade.
    /// </para>
    /// </summary>
    public DateTimeOffset LastSeenAt { get; set; }

    /// <summary>
    /// When this session stops working. Pushed a year out as it is used, so somebody who plays never
    /// signs in again and a device that was put in a drawer lets itself out.
    /// </summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>
    /// What this device looks like — "iPhone, Safari" — taken from the user agent when the session
    /// was made. Only so that revoking the right one is possible; nothing reads it to make a
    /// decision, and it is not evidence of anything, because a client says what it likes.
    /// </summary>
    public string? Label { get; set; }

    /// <summary>
    /// When this session was signed out, or null while it works.
    /// <para>
    /// Set rather than deleted so that a token which turns up afterwards is distinguishable from one
    /// that never existed. The first is somebody using a device they signed out of, which is
    /// ordinary; the second is somebody presenting a token nobody was ever issued, which is not, and
    /// a store that deleted the row would have to report both as the same shrug.
    /// </para>
    /// </summary>
    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>Whether this session may still be used, as at <paramref name="now"/>.</summary>
    public bool IsUsable(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    public override string ToString() => $"{PlayerId} on {Label ?? "an unnamed device"}";
}
