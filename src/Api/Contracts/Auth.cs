namespace SudokuLib.Api.Contracts;

/// <summary>Asking for a one-time code.</summary>
public record SignInRequestDto(string Email);

/// <summary>Offering the digits back.</summary>
/// <param name="Device">
/// What to call this device in the list the player can revoke from — "iPhone, Safari". The client
/// says what it likes and nothing is decided on it; it is a label for a person choosing which row
/// to sign out.
/// </param>
public record VerifyRequestDto(string Email, string Code, string? Device = null);

/// <summary>
/// A session, handed back once.
/// </summary>
/// <param name="Token">
/// The session token, in the only response that will ever contain it: the store keeps a hash, so
/// nothing can hand it out again. A client that loses it signs in again.
/// </param>
public record SessionDto(string Token, DateTimeOffset ExpiresAt, PlayerDto Player);

/// <summary>
/// One device a player is signed in on, as it appears in their own list.
/// </summary>
/// <param name="Current">Whether this is the device asking. The one nobody means to revoke.</param>
public record DeviceDto(
    int Id,
    string? Label,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset ExpiresAt,
    bool Current);

/// <summary>
/// What became of a request for a code.
/// <para>
/// Told to the log and never to the caller. Every one of these is answered identically over the
/// wire, because an endpoint that distinguishes them is a membership oracle: anybody could learn
/// who plays here by typing addresses at it.
/// </para>
/// </summary>
public enum CodeRequest
{
    /// <summary>A code was made and the mail went out.</summary>
    Sent,

    /// <summary>Nothing that shape could be an address, so nothing was sent.</summary>
    NotAnAddress,

    /// <summary>
    /// Nobody here signs in with that address: no such account, or one that is disabled. The two
    /// are one value on purpose, because telling them apart tells a stranger who used to play here.
    /// </summary>
    NotInvited,

    /// <summary>That address has asked too often in the last hour.</summary>
    TooMany,

    /// <summary>
    /// A code was made and the provider would not take it.
    /// <para>
    /// Its own value rather than an exception, because the one thing this must not do is change the
    /// answer. A send that threw would come back as a 500 for an address that plays here and a 204
    /// for one that does not, which is a way to learn who plays here by watching which addresses
    /// break — the exact question every other value in this enum exists to refuse. So it is logged
    /// as an error, answered as a success, and the code stays valid: whoever is administering this
    /// installation can read it out of the store and hand it over.
    /// </para>
    /// </summary>
    NotSent
}
