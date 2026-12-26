namespace SudokuLib.Data.Repositories;

/// <summary>
/// What to order a listing by.
/// <para>
/// Only real columns, and only ones a comparison means something on. There is no key for the level:
/// it is stored as its name, so ordering by it would put <c>advanced</c> before <c>beginner</c> —
/// and the scores say the same thing better. There is none for the effort either, which is a
/// computed ratio rather than a column, or for when a rating was taken, which SQLite cannot sort
/// because it is held as an offset-bearing string.
/// </para>
/// </summary>
public enum PuzzleSort
{
    /// <summary>
    /// Insertion order. Needs no rating, which is what lets a three-million-row collection be paged
    /// off its membership index.
    /// </summary>
    Id,

    /// <summary>
    /// What the puzzle is called, then insertion order. <b>The default.</b>
    /// <para>
    /// Unlabelled puzzles come last, in insertion order, so a collection nobody has named anything
    /// in reads exactly as it did when <see cref="Id"/> was the default — and one where the labels
    /// are dates reads as a diary. Last rather than first because that is the convention every other
    /// key here follows for a value that is not there.
    /// </para>
    /// </summary>
    Label,

    /// <summary>When the row was written, then insertion order. A column on the puzzle.</summary>
    Created,

    /// <summary>Number of clues. A column on the puzzle, so it needs no rating either.</summary>
    Givens,

    /// <summary>What the whole solve cost: every deduction added up.</summary>
    TotalScore,

    /// <summary>What the solve's hardest single technique cost.</summary>
    MaxScore,

    /// <summary>How many deductions the solve took.</summary>
    Deductions,

    /// <summary>
    /// How many cells the solve left empty. The key for the puzzles no solve got through, and the
    /// only one of these that means anything about them — see <c>Rating.CellsLeft</c>. Rows whose
    /// rating predates the column come last, either direction, rather than passing for zero.
    /// </summary>
    CellsLeft,

    /// <summary>
    /// How hard the puzzle is: its rating's level, and within a level what the solve cost.
    /// <para>
    /// The level on its own is five values over a catalogue of thirty-eight scored techniques, so it
    /// cannot order the four hundred puzzles inside one of them; the cost on its own puts a dear
    /// beginner grind above a cheap expert. Level first and cost within it is the order the labels
    /// are read in, which is what somebody asking for "by difficulty" means.
    /// </para>
    /// <para>
    /// Reads a cost, so like the other cost keys it only reaches the solves that finished.
    /// </para>
    /// </summary>
    Difficulty,
}
