namespace SudokuLib.Api.Contracts;

/// <summary>
/// Where two players stand with each other, from the point of view of the one asking.
/// <para>
/// Strings rather than an enum on the wire, the way a rating's level is: the client switches on the
/// word, and a word reads the same in a log, a test and a screen.
/// </para>
/// </summary>
public static class FriendRelation
{
    /// <summary>Nothing between them. Either could ask.</summary>
    public const string None = "none";

    /// <summary>Asked and accepted: each can see the other's solves.</summary>
    public const string Friend = "friend";

    /// <summary>The other one has asked, and is waiting for an answer from the one asking.</summary>
    public const string Incoming = "incoming";

    /// <summary>The one asking has asked, and is waiting for the other.</summary>
    public const string Outgoing = "outgoing";
}

/// <summary>
/// Somebody another player could ask to be friends with, or already has: a search result, and what
/// asking or answering comes back with.
/// </summary>
/// <param name="Relation">One of the <see cref="FriendRelation"/> words.</param>
public record PlayerRelationDto(string Id, string Name, string Relation);

/// <summary>A friend, and how many puzzles they have solved — the one number a friend's row needs.</summary>
/// <param name="Since">When the friendship was accepted.</param>
public record FriendDto(string Id, string Name, int Solved, DateTimeOffset Since);

/// <summary>A request one way or the other that nobody has answered yet.</summary>
public record PendingFriendDto(string Id, string Name, DateTimeOffset RequestedAt);

/// <summary>
/// Everybody a player is connected to, split by where each of them stands.
/// </summary>
/// <param name="Friends">Accepted, in name order.</param>
/// <param name="Incoming">Asked by somebody else and waiting for this player's answer, newest first.</param>
/// <param name="Outgoing">Asked by this player and waiting for the other's, newest first.</param>
public record FriendsDto(
    IReadOnlyList<FriendDto> Friends,
    IReadOnlyList<PendingFriendDto> Incoming,
    IReadOnlyList<PendingFriendDto> Outgoing);
