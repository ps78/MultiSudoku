namespace SudokuLib.Data.Entities;

/// <summary>
/// Two players who have agreed to see each other's solves, or one who has asked the other and is
/// waiting for an answer.
/// <para>
/// <b>One row per pair, whoever asked.</b> The pair is stored in a fixed order — the ordinally
/// smaller id in <see cref="PlayerA"/> — and is the key, so "A asked B" and "B asked A" cannot both
/// exist: the second request finds the first and accepts it instead of adding a mirror image of it.
/// Who asked is a fact about the row (<see cref="RequestedBy"/>) rather than about the column order,
/// which is what lets the key be the unordered pair.
/// </para>
/// <para>
/// <b>Pending until <see cref="AcceptedAt"/> is set.</b> There is no rejected state: saying no
/// deletes the row, the same as withdrawing a request or ending a friendship, and leaves both people
/// where they were before anybody asked. A refusal kept on file would be a record of something that
/// did not happen.
/// </para>
/// <para>
/// This is what decides who may see whose solves — <c>FriendLibrary.CanSeeAsync</c> — so a row is
/// only ever written by one of the two people it names.
/// </para>
/// </summary>
public class Friendship
{
    /// <summary>The ordinally smaller of the two player ids. See <see cref="Pair"/>.</summary>
    public required string PlayerA { get; set; }

    /// <summary>The ordinally larger of the two player ids.</summary>
    public required string PlayerB { get; set; }

    /// <summary>Which of the two asked. Always one of <see cref="PlayerA"/> and <see cref="PlayerB"/>.</summary>
    public required string RequestedBy { get; set; }

    public DateTimeOffset RequestedAt { get; set; }

    /// <summary>When the other one said yes, or null while they have not.</summary>
    public DateTimeOffset? AcceptedAt { get; set; }

    /// <summary>
    /// The two ids in the order a row stores them: ordinal, so that the same two people are the
    /// same key whichever of them is asking.
    /// </summary>
    public static (string A, string B) Pair(string one, string other) =>
        string.CompareOrdinal(one, other) < 0 ? (one, other) : (other, one);

    /// <summary>The one of the two who is not <paramref name="playerId"/>.</summary>
    public string Other(string playerId) => PlayerA == playerId ? PlayerB : PlayerA;

    public override string ToString() =>
        $"{PlayerA}–{PlayerB} ({(AcceptedAt is null ? $"asked by {RequestedBy}" : "friends")})";
}
