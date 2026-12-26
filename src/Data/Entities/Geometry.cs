namespace SudokuLib.Data.Entities;

/// <summary>
/// The shape of a puzzle: which cells exist, which partitions they form, and where everything sits
/// in the shared coordinate space.
/// <para>
/// A geometry is data <i>about</i> a structure, not the structure itself. The rows here are a
/// registry — <see cref="Kind"/> plus <see cref="Parameters"/> say which factory builds the
/// <c>MultiSudokuProxy</c> and with what, and the remaining columns are the summary a client needs
/// to pick and draw one without materialising it. Building the proxy stays the job of
/// <c>ProxyBuilder</c>, which is where that knowledge belongs.
/// </para>
/// <para>
/// Row, column, block, diagonal and extra-region constraints are all <c>Partition</c>s in the
/// engine, so jigsaw, X-Sudoku, Windoku and disjoint groups are geometries rather than rules. Only
/// constraints the partition abstraction cannot express live elsewhere — see
/// <see cref="PuzzleType.Rules"/> and <see cref="PuzzleConstraint"/>.
/// </para>
/// </summary>
public class Geometry
{
    /// <summary>Stable id, e.g. <c>standard-9x9</c> or <c>cross5-9x9</c>.</summary>
    public required string Id { get; set; }

    /// <summary>Human readable name, e.g. <c>Standard 9x9 (3x3 blocks)</c>.</summary>
    public required string Name { get; set; }

    /// <summary>
    /// Five characters or fewer that stand for the shape, e.g. <c>9x9</c> or <c>+9x9</c>.
    /// <para>
    /// A puzzle listing shows one row per puzzle and has no room for "5-cross 9x9 (3x3 blocks)",
    /// which is why a listing used to say nothing at all about the shape — and a user collection is
    /// exactly where the shapes are mixed and the reader most needs to know. Null for a row written
    /// before this column existed; the catalogue falls back to describing the size.
    /// </para>
    /// </summary>
    public string? Abbreviation { get; set; }

    /// <summary>
    /// Which factory builds this geometry: <c>standard</c>, <c>cross5</c>, <c>composed</c>,
    /// <c>jigsaw</c>, or <c>explicit</c> for one whose full cell and partition layout is carried in
    /// <see cref="Parameters"/>. The explicit path is designed but not yet built.
    /// </summary>
    public required string Kind { get; set; }

    /// <summary>
    /// Arguments for the factory, as a JSON object — e.g. <c>{"blockRows":3,"blockCols":3}</c>, and
    /// for a <c>composed</c> shape an <c>origins</c> array saying where each grid sits. Free-form
    /// because each kind takes different arguments; never queried by its interior.
    /// </summary>
    public string Parameters { get; set; } = "{}";

    /// <summary>Number of symbols, i.e. the number of cells in a partition.</summary>
    public int Size { get; set; }

    /// <summary>Number of distinct cells, counting a cell shared between grids once.</summary>
    public int CellCount { get; set; }

    /// <summary>Number of overlapping sudokus. 1 for a single grid, 5 for the cross.</summary>
    public int GridCount { get; set; }

    /// <summary>Rows a renderer must provide.</summary>
    public int ExtentRows { get; set; }

    /// <summary>Columns a renderer must provide.</summary>
    public int ExtentCols { get; set; }

    /// <summary>
    /// The alphabet puzzles of this geometry use by default. Null means derive it from
    /// <see cref="Size"/>, which is what <c>SymbolSet</c> does.
    /// </summary>
    public string? Symbols { get; set; }

    /// <summary>
    /// Hash of the materialised structure. The factories live in code and the rows live in the
    /// database, so the two can drift; storing the hash makes that drift detectable instead of
    /// silently changing what every stored puzzle of this geometry means.
    /// </summary>
    public required string StructureHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The puzzle types built on this shape.</summary>
    public List<PuzzleType> PuzzleTypes { get; } = [];

    public override string ToString() => Id;
}
