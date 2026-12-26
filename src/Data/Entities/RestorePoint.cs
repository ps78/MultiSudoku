namespace SudokuLib.Data.Entities;

/// <summary>
/// A board a player put aside on purpose, to come back to if the line they are about to try goes
/// nowhere — the values and every pencil mark, exactly as they stood.
/// <para>
/// <b>Not the game in progress.</b> That is a <see cref="SavedGame"/>, written on every change
/// without anybody asking. This is different in kind: the player pressed a button to keep this
/// board, and pressing Restore goes back to it however far the game has moved on since. Both are
/// first-person on read as well as write, which a result is not.
/// </para>
/// <para>
/// <b>One per player per puzzle</b>, and the pair is the key rather than a unique index beside a
/// surrogate, because there is nothing else to refer to one by: saving again replaces it. Two
/// players on the same puzzle keep one each.
/// </para>
/// <para>
/// Only the board. The clock, the hints and whether the marks were filled in are not kept, because
/// going back to a board does not give back the time or the help spent since it was saved.
/// </para>
/// <para>
/// Gone once the puzzle is solved: <c>PlayerLibrary.RecordSolveAsync</c> deletes it with the same
/// write that files the result, so this table holds puzzles somebody is still in the middle of
/// rather than every puzzle anybody ever saved a point on.
/// </para>
/// </summary>
public class RestorePoint
{
    public required string PlayerId { get; set; }

    public Player? Player { get; set; }

    /// <summary>
    /// Which puzzle, by <c>Puzzle.PublicId</c> — the content hash, for the reason
    /// <see cref="PlayerResult.PuzzleId"/> gives: this row is in a different file from the puzzle.
    /// </summary>
    public required string PuzzleId { get; set; }

    /// <summary>The board's values, one character per cell in cell-id order, <c>0</c> for an empty cell.</summary>
    public required string Values { get; set; }

    /// <summary>
    /// The pencil marks, one entry per cell in cell-id order, the symbols marked there run together.
    /// An empty entry is a cell with nothing written in it — the same shape a hint request carries.
    /// </summary>
    public List<string> Marks { get; set; } = [];

    /// <summary>When this board was saved. Saving again moves it.</summary>
    public DateTimeOffset SavedAt { get; set; }

    public override string ToString() => $"{PlayerId}/{PuzzleId} at {SavedAt:u}";
}
