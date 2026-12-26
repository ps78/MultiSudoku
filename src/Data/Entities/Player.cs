namespace SudokuLib.Data.Entities;

/// <summary>
/// Somebody who plays.
/// <para>
/// A row rather than a browser: clearing site data should not lose a year of solves, and the same
/// person on a phone and a laptop is one person. That now goes for the boards they are part-way
/// through as well (<see cref="SavedGame"/>), which are kept here but read by nobody but them — a
/// half-finished grid is still nobody else's business. Their solves are another matter, and who
/// may see those is decided by <see cref="Friendship"/>.
/// </para>
/// <para>
/// This and <see cref="PlayerResult"/> are the whole of <see cref="UserDbContext"/>, in their own
/// file. Everything else in the store is shipped from the development machine and replaced
/// wholesale when it is; a record of solves is the one thing here that no amount of computing can
/// reproduce, so it is not kept in the file that gets overwritten.
/// </para>
/// <para>
/// This is the first half of multiplayer. Nothing here assumes a single player: results are keyed
/// by player and puzzle, so two people racing the same puzzle is a query rather than a schema
/// change.
/// </para>
/// <para>
/// <b>Authentication was added by columns, exactly as predicted.</b> <see cref="Email"/> is the
/// login key and <see cref="Id"/> is still the identity: nothing that refers to a player had to
/// move, because an address is what somebody types to prove they are here and a slug is what a
/// leaderboard shows. A player with no address is one nobody has claimed — a household player,
/// which works the way it always did on a machine that is not published.
/// </para>
/// </summary>
public class Player
{
    /// <summary>Stable id used in urls, e.g. <c>player-1</c>. Derived from the name when created.</summary>
    public required string Id { get; set; }

    public required string Name { get; set; }

    /// <summary>Order to offer players in. Ties are broken by <see cref="Name"/>.</summary>
    public int SortOrder { get; set; }

    /// <summary>
    /// The address this player signs in with, normalised by <see cref="EmailAddresses.Normalise"/>,
    /// or null for a player nobody has claimed.
    /// <para>
    /// Unique where it is set. Null is not a value here and several players may have none, which is
    /// what lets the seeded rows survive a migration that nobody has adopted them through — in SQL,
    /// two nulls are not equal, so a unique index constrains the addresses and ignores their
    /// absence. The normal form is what is unique: storing what somebody typed would let the same
    /// mailbox in twice under two spellings.
    /// </para>
    /// </summary>
    public string? Email { get; set; }

    /// <summary>
    /// Whether this player may also use the endpoints that write the corpus.
    /// <para>
    /// Necessary and not sufficient. The admin surface is gated at the edge as well, and the host
    /// checks both: a column on its own would make the whole corpus one wrong update away, and an
    /// edge check on its own would trust a header that anything on the local network can set.
    /// </para>
    /// </summary>
    public bool IsAdmin { get; set; }

    /// <summary>
    /// Whether this player may sign in at all.
    /// <para>
    /// <b>This is the switch.</b> Together with having an <see cref="Email"/> it is the whole of the
    /// allowlist: a one-time code is sent only to an address whose row is enabled, and turning this
    /// off revokes every session that row has — so somebody is out within a request rather than
    /// within a year.
    /// </para>
    /// <para>
    /// A flag rather than a deletion, because a player's solves are theirs and outlast their access.
    /// Somebody who leaves stops being able to sign in; what they did stays on the leaderboards, and
    /// letting them back in is one click rather than a row that has to be built again.
    /// </para>
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// When this player was first given an address to sign in with, or null for one who never has.
    /// <para>
    /// A record rather than a gate — <see cref="Enabled"/> is the gate. Kept because "since when"
    /// is the question asked of a row nobody recognises, and suspending somebody should not erase
    /// the date they joined.
    /// </para>
    /// </summary>
    public DateTimeOffset? InvitedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public List<PlayerResult> Results { get; } = [];

    /// <summary>Where this player is currently signed in. One per device; see <see cref="PlayerSession"/>.</summary>
    public List<PlayerSession> Sessions { get; } = [];

    public override string ToString() => Id;
}
