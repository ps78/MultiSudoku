namespace SudokuLib.Data.Entities;

/// <summary>
/// A puzzle somebody is part-way through: the board, the notes, the undo stack, the clock and the
/// help taken so far, exactly as they were when the player last touched it.
/// <para>
/// <b>Kept on the server so that a game follows its player</b> — started on a phone, carried on on a
/// laptop, and not lost with a cleared cache. It used to live in the browser's <c>localStorage</c>,
/// on the argument that a half-finished grid is nobody else's business. That argument still holds and
/// is kept a different way: these rows are first-person on read as well as write, the same as a
/// <see cref="RestorePoint"/>, and no friendship reaches them.
/// </para>
/// <para>
/// <b>One per player per puzzle</b>, keyed by the pair: saving again replaces it. Finishing the puzzle
/// deletes it in the same write that files the <see cref="PlayerResult"/>, so this table holds games
/// still going rather than every board anybody ever touched.
/// </para>
/// <para>
/// The puzzle's shape and clues are copied in when the game is first saved, the way a
/// <see cref="SolvedPuzzle"/> copies them: the corpus is replaced wholesale from the development
/// machine, and a game should not become unopenable because the library lost the puzzle it is of.
/// </para>
/// </summary>
public class SavedGame
{
    public required string PlayerId { get; set; }

    public Player? Player { get; set; }

    /// <summary>Which puzzle, by <c>Puzzle.PublicId</c> — the content hash, as every row in this file uses.</summary>
    public required string PuzzleId { get; set; }

    /// <summary>The shape the puzzle is laid out on, copied from the corpus when the game was first saved.</summary>
    public required string GeometryId { get; set; }

    /// <summary>The puzzle's clues, one character per cell, copied for the same reason.</summary>
    public required string Givens { get; set; }

    /// <summary>What the player app called the puzzle when it was opened, so the list says the same thing.</summary>
    public string Name { get; set; } = "";

    /// <summary>The board's values, one character per cell in cell-id order, <c>0</c> for an empty cell.</summary>
    public required string Values { get; set; }

    /// <summary>The pencil marks, one entry per cell in cell-id order, the symbols marked there run together.</summary>
    public List<string> Marks { get; set; } = [];

    /// <summary>
    /// The undo stack, oldest first, as JSON: an array of boards shaped like this one's
    /// <see cref="Values"/> and <see cref="Marks"/>. Text rather than a mapped collection because it
    /// is only ever read and written whole, and nothing queries inside it.
    /// </summary>
    public string History { get; set; } = "[]";

    /// <summary>What the player's clock had counted, so it resumes rather than restarting.</summary>
    public long ElapsedMs { get; set; }

    /// <summary>
    /// The distinct hints this attempt has had, by their identity rather than their number — the set
    /// rather than a count, so that being told the same thing again after coming back is not counted
    /// twice. What identifies a hint is the client's business; this only keeps the set.
    /// </summary>
    public List<string> HintKeys { get; set; } = [];

    /// <summary>
    /// The distinct boards this attempt has been checked on, for the same reason: checking twice
    /// without changing anything is asking the same question twice.
    /// </summary>
    public List<string> CheckKeys { get; set; } = [];

    /// <summary>Whether this attempt had its pencil marks filled in by the app.</summary>
    public bool MarksFilled { get; set; }

    /// <summary>When this game was first saved. Stays put, so the list of games does not reshuffle.</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>When it was last written.</summary>
    public DateTimeOffset SavedAt { get; set; }

    public override string ToString() => $"{PlayerId}/{PuzzleId} at {SavedAt:u}";
}
