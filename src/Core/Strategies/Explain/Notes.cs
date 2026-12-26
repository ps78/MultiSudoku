namespace SudokuLib.Strategies.Explain;

/// <summary>
/// A cell that plays a part in a technique's argument.
/// </summary>
/// <param name="cell">The cell.</param>
/// <param name="role">What part it plays.</param>
/// <param name="note">Optional wording specific to the technique, e.g. "floor" or "hinge".</param>
public readonly struct CellNote(Cell cell, EvidenceRole role, string? note = null)
{
    public readonly Cell Cell = cell;

    public readonly EvidenceRole Role = role;

    public readonly string? Note = note;

    public override string ToString() => $"{Cell}:{Role}";
}

/// <summary>
/// A single pencil mark that plays a part in a technique's argument. This is the granularity most
/// techniques actually argue at — a cell is rarely involved as a whole.
/// </summary>
public readonly struct CandidateNote(Cell cell, Symbol symbol, EvidenceRole role, string? note = null)
{
    public readonly Cell Cell = cell;

    public readonly Symbol Symbol = symbol;

    public readonly EvidenceRole Role = role;

    public readonly string? Note = note;

    public override string ToString() => $"{Cell}/{Symbol}:{Role}";
}

/// <summary>
/// A row, column or block that plays a part in a technique's argument. Carrying the partition
/// rather than a list of cells is what lets an absence claim be expressed at all — "the symbol
/// appears in no other cell of this house" is about the house, not about any cell in it.
/// </summary>
public readonly struct PartitionNote(Partition partition, EvidenceRole role, string? note = null)
{
    public readonly Partition Partition = partition;

    public readonly EvidenceRole Role = role;

    public readonly string? Note = note;

    public override string ToString() => $"{Partition.Name}:{Role}";
}

/// <summary>
/// An inference between two candidates, as drawn in a chain diagram.
/// </summary>
public readonly struct CandidateLink(CellSymbol from, CellSymbol to, LinkKind kind)
{
    public readonly CellSymbol From = from;

    public readonly CellSymbol To = to;

    public readonly LinkKind Kind = kind;

    public CandidateLink(Cell fromCell, Symbol fromSymbol, Cell toCell, Symbol toSymbol, LinkKind kind)
        : this(new CellSymbol(fromCell, fromSymbol), new CellSymbol(toCell, toSymbol), kind) { }

    /// <summary>A link on a single symbol, which is the common case outside XY-chains.</summary>
    public CandidateLink(Cell fromCell, Cell toCell, Symbol symbol, LinkKind kind)
        : this(new CellSymbol(fromCell, symbol), new CellSymbol(toCell, symbol), kind) { }

    public override string ToString() => $"{From} ={Kind}= {To}";
}
