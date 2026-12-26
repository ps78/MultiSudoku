namespace SudokuLib.Data.Entities;

/// <summary>
/// A live race between two friends on one puzzle: each solves it on a board of their own, both see
/// how far the other has got, and whoever fills it in correctly first wins a duel point.
/// <para>
/// <b>Only a puzzle neither of them has touched.</b> A race on a grid one of them has solved, or is
/// part-way through, is decided before it starts, so a duel is refused when it is asked for — and
/// called off when it is accepted — if either has a solve or a game in progress of that puzzle.
/// </para>
/// <para>
/// <b>The boards are the players'; the verdict is this row's.</b> Each player reports their own
/// values as they go, and what is kept of them is how many cells are filled — which is all the other
/// player is shown, so a progress bar gives away nothing about where anything goes. The answer is
/// worked out once when the duel is made and never sent anywhere; the first report that equals it
/// wins.
/// </para>
/// <para>
/// <b>Kept once it is over</b>, unlike a game together: the rows a player has won are their duel
/// points, so deleting them would be deleting the score.
/// </para>
/// </summary>
public class Duel
{
    /// <summary>A short random id, which is what the duel is addressed by in urls.</summary>
    public required string Id { get; set; }

    /// <summary>Which puzzle, by <c>Puzzle.PublicId</c> — the content hash, as every row in this file uses.</summary>
    public required string PuzzleId { get; set; }

    /// <summary>The shape the puzzle is laid out on, copied from the corpus when the duel was made.</summary>
    public required string GeometryId { get; set; }

    /// <summary>The puzzle's clues, one character per cell, copied for the same reason.</summary>
    public required string Givens { get; set; }

    /// <summary>The answer, worked out once when the duel was made. Never sent anywhere.</summary>
    public required string Solution { get; set; }

    /// <summary>What the player app called the puzzle when the duel was made.</summary>
    public string Name { get; set; } = "";

    /// <summary>Who asked.</summary>
    public required string ChallengerId { get; set; }

    /// <summary>Who was asked.</summary>
    public required string OpponentId { get; set; }

    /// <summary>How many cells the clues leave empty: what a full progress bar is.</summary>
    public int Blanks { get; set; }

    /// <summary>How many of the empty cells the challenger has filled, right or wrong.</summary>
    public int ChallengerFilled { get; set; }

    /// <summary>How many the opponent has filled.</summary>
    public int OpponentFilled { get; set; }

    /// <summary>When the challenger asked.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the opponent said yes, or null while they have not.</summary>
    public DateTimeOffset? AcceptedAt { get; set; }

    /// <summary>
    /// When the race begins: a few seconds after it is accepted, so that both players have the
    /// board in front of them on the same count rather than whoever's phone was quicker.
    /// </summary>
    public DateTimeOffset? StartsAt { get; set; }

    /// <summary>When it was decided, or called off. Null while it is still on.</summary>
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>How it ended: one of the <see cref="DuelOutcome"/> words, or null while it is still on.</summary>
    public string? Outcome { get; set; }

    /// <summary>Who won — and so has a duel point for it — or null for a duel nobody won.</summary>
    public string? WinnerId { get; set; }

    /// <summary>
    /// Who ended it by going: the one who forfeited, declined or withdrew. Null when the board
    /// decided it, or when it was called off.
    /// </summary>
    public string? LeftBy { get; set; }

    /// <summary>Why a duel was called off, in a sentence the players are shown.</summary>
    public string? Note { get; set; }

    /// <summary>How long the winner took from the start, when the board decided it.</summary>
    public long? WinnerMs { get; set; }

    /// <summary>How many changes the duel has been through, so a client can tell an old event from a new one.</summary>
    public long Version { get; set; }

    /// <summary>The one of the two who is not <paramref name="playerId"/>.</summary>
    public string Other(string playerId) => ChallengerId == playerId ? OpponentId : ChallengerId;

    /// <summary>Whether <paramref name="playerId"/> is one of the two.</summary>
    public bool Involves(string playerId) => ChallengerId == playerId || OpponentId == playerId;

    public override string ToString() => $"{Id}: {ChallengerId} against {OpponentId} on {PuzzleId}";
}

/// <summary>The ways a duel can end.</summary>
public static class DuelOutcome
{
    /// <summary>Somebody filled the board in correctly first.</summary>
    public const string Solved = "solved";

    /// <summary>Somebody left a duel that had begun; the other wins.</summary>
    public const string Forfeit = "forfeit";

    /// <summary>The one asked said no.</summary>
    public const string Declined = "declined";

    /// <summary>The one asking took it back before it was answered.</summary>
    public const string Withdrawn = "withdrawn";

    /// <summary>Called off because one of them had already solved or started the puzzle.</summary>
    public const string Aborted = "aborted";
}
