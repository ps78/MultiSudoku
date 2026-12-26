namespace SudokuLib.Data.Entities;

/// <summary>
/// A family of puzzles: a <see cref="Geometry"/> plus the rules that hold for every puzzle in it.
/// <para>
/// This is a separate table from <see cref="Geometry"/> because a rule can change without the shape
/// changing — a classic 9x9, an anti-knight 9x9 and a killer 9x9 are three types over one geometry.
/// For everything that exists today the relationship is 1:1; that is a deliberate bet on variants
/// arriving, and collapsing the two tables is a small migration if the bet does not pay off.
/// </para>
/// </summary>
public class PuzzleType
{
    /// <summary>Stable id, e.g. <c>classic-9x9</c>, <c>killer-9x9</c>, <c>cross5-9x9</c>.</summary>
    public required string Id { get; set; }

    /// <summary>Human readable name, e.g. <c>Killer Sudoku 9x9</c>.</summary>
    public required string Name { get; set; }

    public required string GeometryId { get; set; }

    public Geometry? Geometry { get; set; }

    /// <summary>
    /// Global rules that apply to every puzzle of this type and cannot be expressed as a partition:
    /// <c>anti-knight</c>, <c>anti-king</c>, <c>non-consecutive</c>. Empty for a classic puzzle.
    /// </summary>
    public List<string> Rules { get; set; } = [];

    /// <summary>
    /// Which <see cref="PuzzleConstraint.Kind"/> values puzzles of this type are expected to carry,
    /// e.g. <c>killer-cage</c>. An editor uses it to know what to offer; an importer uses it to
    /// reject a payload that does not belong.
    /// </summary>
    public List<string> ConstraintKinds { get; set; } = [];

    /// <summary>
    /// Whether the engine can currently solve puzzles of this type.
    /// <para>
    /// A Killer puzzle can be stored, listed and drawn long before the solver understands cages.
    /// Setting this false lets the corpus grow ahead of the engine, with the API withholding
    /// analysis rather than the import being blocked on solver work.
    /// </para>
    /// </summary>
    public bool Solvable { get; set; } = true;

    /// <summary>Order to offer types in. Ties are broken by <see cref="Id"/>.</summary>
    public int SortOrder { get; set; }

    public List<Puzzle> Puzzles { get; } = [];

    public override string ToString() => Id;
}
