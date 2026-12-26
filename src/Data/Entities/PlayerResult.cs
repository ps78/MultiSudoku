namespace SudokuLib.Data.Entities;

/// <summary>
/// What one player has made of one puzzle.
/// <para>
/// One row per player per puzzle, not one per attempt. The questions this exists to answer are
/// "which puzzles have I solved", "how long did that take" and "how much help did I need", and all
/// three are about the puzzle rather than about an evening — a log of every attempt would answer
/// them only after a group-by, and would grow with how often somebody restarts.
/// </para>
/// <para>
/// <b>The row holds the first solve.</b> A later solve of the same puzzle moves
/// <see cref="Solves"/> and <see cref="LastSolvedAt"/> and nothing else: <see cref="ElapsedMs"/>,
/// <see cref="HintsUsed"/>, <see cref="Checks"/> and <see cref="MarksFilled"/> describe the attempt
/// on a puzzle nobody had seen yet, and that is the only one two people can be compared on. A
/// second run at a grid somebody already knows the answer to is quicker for a reason that has
/// nothing to do with how good they are. It used to hold the best solve, and rows written then keep
/// what they had — there is no telling a first run from a best one after the fact.
/// </para>
/// </summary>
public class PlayerResult
{
    /// <summary>Surrogate key. Identity is the pair of keys below, which is uniquely indexed.</summary>
    public int Id { get; set; }

    public required string PlayerId { get; set; }

    public Player? Player { get; set; }

    /// <summary>
    /// Which puzzle, by <c>Puzzle.PublicId</c> — the content hash, not the corpus row number.
    /// <para>
    /// This row lives in a different file from the puzzle it names, so the key has to be one that
    /// survives the corpus being replaced. <c>Puzzle.Id</c> does not: it is a surrogate handed out
    /// in import order, so a rebuilt corpus can hand the same number to a different puzzle, and a
    /// result keyed by one would then quietly describe a solve of something nobody solved. The
    /// public id is derived from the content, so the same grid is the same id in every store that
    /// holds it — which is exactly the promise this needs.
    /// </para>
    /// <para>
    /// The cost is that nothing enforces it. There is no foreign key across files, so a result can
    /// name a puzzle the corpus does not have — after a push of a corpus that dropped one, say.
    /// That is read as "no longer in this store", never as an error: what somebody scored is a fact
    /// about them, and the puzzle going missing is a fact about the library.
    /// </para>
    /// </summary>
    public required string PuzzleId { get; set; }

    /// <summary>
    /// How long the first solve took, by the player's own clock — which stops when they leave the
    /// puzzle, so it is time spent on it rather than time since they opened it.
    /// </summary>
    public long ElapsedMs { get; set; }

    /// <summary>
    /// How many <i>distinct</i> hints the first solve needed.
    /// <para>
    /// Distinct because asking twice for the same hint is asking once: a player who presses Hint,
    /// looks away, and presses it again has not been told anything new, and counting the presses
    /// would make the measure about their finger rather than about the puzzle. Two hints are the
    /// same when they name the same technique acting on the same cells and symbols, which is what
    /// the client keeps a set of.
    /// </para>
    /// </summary>
    public int HintsUsed { get; set; }

    /// <summary>
    /// Whether the solve started from pencil marks the app filled in rather than from a blank grid.
    ///
    /// <para>
    /// The bookkeeping half of a solve — writing out, for every empty cell, the symbols its row,
    /// column and block have not used — is mechanical and the engine already does it. Offering it
    /// is not cheating, but it is not nothing either: a grid that arrives with its candidates
    /// written out has had the tedious part done, and two solve times are not comparable when one
    /// of them did that by hand. So it is recorded, for the same reason hints are.
    /// </para>
    /// <para>
    /// A flag rather than a count. The button is offered only on a grid with no marks at all and
    /// goes as soon as there is one, so it can be taken once per solve and "how many times" is not
    /// a question.
    /// </para>
    /// </summary>
    public bool MarksFilled { get; set; }

    /// <summary>
    /// How many times the first solve was checked against the answer, counting each board once.
    /// <para>
    /// Help of the same kind as a hint and counted the same way: pressing Check twice without
    /// changing anything is asking the same question twice, so what is counted is the distinct boards
    /// that were checked, not the presses. The check the app makes on its own when the last cell goes
    /// in is not one — nobody asked for it.
    /// </para>
    /// </summary>
    public int Checks { get; set; }

    /// <summary>
    /// Whether the first solve was made together with a friend, on a <see cref="CoopGame"/>.
    /// <para>
    /// Both players are filed the whole solve — the same time, the same help, the same points — so the
    /// row on its own reads like anybody else's, and this is what says it was not one person's work.
    /// Like everything else on the row it describes the first solve: a puzzle played alone first and
    /// together afterwards stays a solo record.
    /// </para>
    /// </summary>
    public bool Collaborative { get; set; }

    /// <summary>When this puzzle was first solved — the solve this row describes. Set once.</summary>
    public DateTimeOffset FirstSolvedAt { get; set; }

    /// <summary>When this player last finished it, which is the first solve until they do it again.</summary>
    public DateTimeOffset LastSolvedAt { get; set; }

    /// <summary>How many times this player has finished this puzzle. At least 1 for any row here.</summary>
    public int Solves { get; set; }

    public override string ToString() => $"{PlayerId}/{PuzzleId} in {ElapsedMs} ms";
}
