namespace SudokuLib.Data.Entities;

/// <summary>
/// One variant constraint belonging to one puzzle.
/// <para>
/// This is the layer the file-based storage had no room for at all. A killer cage, a thermometer, an
/// arrow, a kropki dot and a sandwich clue are all <i>different for every puzzle of the same type</i>,
/// so they cannot live on the geometry or the type. Four columns — what kind of rule, which cells in
/// what order, an optional origin outside the grid, and a small parameter payload — cover every
/// variant family surveyed in <c>docs/persistence-plan.md</c>.
/// </para>
/// </summary>
public class PuzzleConstraint
{
    public int PuzzleId { get; set; }

    public Puzzle? Puzzle { get; set; }

    /// <summary>
    /// Position within the puzzle. Part of the key so the set is stable and addressable, but
    /// deliberately <i>not</i> part of <see cref="PuzzleContentHash"/>: two puzzles whose cages are
    /// listed in a different order are the same puzzle.
    /// </summary>
    public int Ordinal { get; set; }

    /// <summary>
    /// Which rule this is: <c>killer-cage</c>, <c>thermo</c>, <c>kropki-black</c>, <c>sandwich</c>.
    /// See <see cref="ConstraintKinds"/> for the ones that are known, and for which of them care
    /// about the order of <see cref="Cells"/>.
    /// </summary>
    public required string Kind { get; set; }

    /// <summary>
    /// The cells the constraint covers, as cell ids, in the order the constraint was drawn. Order is
    /// meaningful for a thermometer or an arrow and meaningless for a cage; which of the two applies
    /// is a property of the <see cref="Kind"/> rather than of the row. Empty for a clue that sits
    /// outside the grid and addresses a partition through <see cref="Anchor"/>.
    /// </summary>
    public List<int> Cells { get; set; } = [];

    /// <summary>
    /// Where a clue outside the grid attaches, as a JSON object — e.g.
    /// <c>{"partition":"Row 3","from":"left"}</c> for a sandwich or skyscraper clue. Null for a
    /// constraint that lives entirely on cells.
    /// </summary>
    public string? Anchor { get; set; }

    /// <summary>
    /// The constraint's payload as a JSON object: <c>{"sum":23}</c> for a cage, <c>{"ratio":2}</c>
    /// for a kropki dot, <c>{"count":3}</c> for a skyscraper clue. Null when the kind needs none —
    /// a thermometer says everything it has to say with its cells.
    /// </summary>
    public string? Parameters { get; set; }

    public override string ToString() => $"{Kind}[{string.Join(',', Cells)}]";
}
