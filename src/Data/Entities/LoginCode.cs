namespace SudokuLib.Data.Entities;

/// <summary>
/// A one-time code in flight: sent to an address, waiting to be typed back.
/// <para>
/// The whole of the credential. There is no password to store, to reset, or to have been reused on
/// a site that has since been breached — receiving mail at the address <i>is</i> the proof, which is
/// the only thing the address is being used to claim.
/// </para>
/// <para>
/// Every column here except the hash exists to make six digits safe. Six digits is a million
/// possibilities, which is nothing: what makes guessing hopeless is that a code dies after ten
/// minutes (<see cref="ExpiresAt"/>), after five wrong tries (<see cref="Attempts"/>), and after one
/// right one (<see cref="ConsumedAt"/>) — and, above all, that the endpoint which mints them is rate
/// limited, so an attacker cannot ask for codes until one of them is easy. That limit is load
/// bearing rather than a nicety; this table is only as strong as it.
/// </para>
/// <para>
/// Not a foreign key to <see cref="Player"/>, and deliberately: a code is requested by somebody who
/// has typed an address, before anything knows whether it belongs to a player at all. Looking it up
/// by address is the point, and making it a relationship would mean the table could not hold a
/// request for an address that has no row — which is exactly the request that must be answered
/// indistinguishably from a real one.
/// </para>
/// </summary>
public class LoginCode
{
    /// <summary>Surrogate key. Nothing outside the store ever names one of these.</summary>
    public int Id { get; set; }

    /// <summary>The address the code was sent to, normalised by <see cref="EmailAddresses.Normalise"/>.</summary>
    public required string Email { get; set; }

    /// <summary>
    /// SHA-256 of <see cref="Salt"/> and the six digits, lowercase hex.
    /// <para>
    /// Salted, unlike a session token, because six digits is a space small enough to enumerate: an
    /// unsalted hash of every possible code is a table of a million rows that anybody could build
    /// once and then read the store with. The salt is per row, so it has to be built a million times
    /// per code instead, which is worth nothing to anybody.
    /// </para>
    /// </summary>
    public required string CodeHash { get; set; }

    /// <summary>Random per-row salt, base64. See <see cref="CodeHash"/>.</summary>
    public required string Salt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the code stops being accepted. Ten minutes after it was made.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>
    /// How many times the wrong digits have been offered for this code. At the ceiling the row is
    /// spent whatever is typed next, so a code cannot be worn down.
    /// </summary>
    public int Attempts { get; set; }

    /// <summary>
    /// When the right digits were typed, or null while the code is still good for one use.
    /// <para>
    /// Set rather than deleted, for the same reason a session is revoked rather than removed: a code
    /// offered twice is a person pressing a button twice, and the store should be able to say so.
    /// The row outlives its usefulness on purpose — the rate limit is a count of rows in the last
    /// hour, so a spent code has to keep counting, or asking again would be a way to clear the limit
    /// that stops somebody asking again. It is swept once it is older than that window.
    /// </para>
    /// </summary>
    public DateTimeOffset? ConsumedAt { get; set; }

    /// <summary>
    /// Whether this code may still be offered digits, as at <paramref name="now"/>.
    /// The ceiling itself lives with the service that enforces it, not here.
    /// </summary>
    public bool IsOpen(DateTimeOffset now, int maxAttempts) =>
        ConsumedAt is null && ExpiresAt > now && Attempts < maxAttempts;

    public override string ToString() => $"code for {Email}, expires {ExpiresAt:u}";
}
