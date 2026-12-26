namespace SudokuLib.Data.Entities;

/// <summary>
/// A puzzle somebody here has finished, kept in the user store so that the solve can always be
/// opened again.
/// <para>
/// <b>Why a copy.</b> A <see cref="PlayerResult"/> names its puzzle by content hash and nothing
/// else, because the two live in different files and a hash is the only key that means the same
/// thing in both. That is enough to say <i>that</i> a puzzle was solved and nothing at all about
/// <i>what</i> it was: delete the puzzle in the builder, or push a corpus that no longer has it,
/// and the record survives with no grid behind it. The corpus is authored on the development
/// machine and replaced wholesale; a solve is made here and cannot be recomputed. So the few
/// hundred characters it takes to redraw the board are copied to the side that keeps things.
/// </para>
/// <para>
/// One row per puzzle rather than per solve: two players finishing the same puzzle are two results
/// and one grid, and the leaderboard reads it that way round too.
/// </para>
/// <para>
/// Only the clues are kept. The solution is not — <c>/puzzles/solve</c> and <c>/puzzles/hint</c>
/// work from a geometry and a value string, so Check, Hint and the finishing comparison all still
/// answer for a puzzle the corpus has never heard of. What is lost with the corpus row is its
/// rating, which is a measurement of an engine rather than a fact about the evening.
/// </para>
/// <para>
/// No foreign key to <see cref="PlayerResult"/> in either direction. A result may have no snapshot
/// — every row written before this table existed, until the backfill reaches it — and a snapshot
/// outlives the result that caused it being deleted, which is what makes re-solving cheap. They are
/// joined by <see cref="PublicId"/> in the one class that reads both.
/// </para>
/// </summary>
public class SolvedPuzzle
{
    /// <summary>
    /// The puzzle's content hash, the same value <see cref="PlayerResult.PuzzleId"/> holds. The key
    /// here rather than a surrogate: this table is a lookup by that hash and nothing else.
    /// </summary>
    public required string PublicId { get; set; }

    /// <summary>
    /// Which shape it is laid out on, e.g. <c>standard-9x9</c>. The geometry rather than the
    /// corpus's puzzle type: a type is a row in the other file and would take this straight back to
    /// depending on it, and the geometry id is what a client asks the catalogue for anyway.
    /// </summary>
    public required string GeometryId { get; set; }

    /// <summary>The clues, one character per cell in cell-id order, <c>0</c> for an empty cell.</summary>
    public required string Givens { get; set; }

    /// <summary>
    /// What the puzzle was called when it was solved, or null if nobody had named it.
    /// <para>
    /// Copied rather than read across, so that a finished puzzle keeps the name it was finished
    /// under. A label is a column a person writes and the corpus is free to lose it; "Mon, 14 Sep
    /// 2026" is how somebody recognises the evening they had.
    /// </para>
    /// </summary>
    public string? Label { get; set; }

    /// <summary>When this copy was taken — at the solve, or at the backfill that caught it up.</summary>
    public DateTimeOffset SavedAt { get; set; }

    public override string ToString() => $"{PublicId} on {GeometryId}";
}
