namespace SudokuLib.POCOs;

/// <summary>
/// A triple of cells assiciated with a symbol (pencil mark)
/// </summary>
public readonly struct SingleSymbolCellTriple(Symbol symbol, CellTriple cellTriple, Partition? partition = null) 
    : IEquatable<SingleSymbolCellTriple>, IOrderedCellCollection, IOrderedSymbolCollection
{
    public readonly Symbol Symbol = symbol;

    public readonly CellTriple CellTriple = cellTriple;

    /// <summary>
    /// The partition the triple was found in. Null when it was built from a bare tuple.
    /// Deliberately not part of equality; see <see cref="SingleSymbolCellGroup.Partition"/>.
    /// </summary>
    public readonly Partition? Partition = partition;

    public Cell Cell1 => CellTriple.Cell1;

    public Cell Cell2 => CellTriple.Cell2;

    public Cell Cell3 => CellTriple.Cell3;

    public IReadOnlyList<Cell> Cells => CellTriple.Cells;

    public IReadOnlyList<Symbol> Symbols => [Symbol];

    public SingleSymbolCellTriple(Symbol symbol, Cell cell1, Cell cell2, Cell cell3, Partition? partition = null)
        : this(symbol, new CellTriple(cell1, cell2, cell3), partition) { }

    public SingleSymbolCellTriple(Symbol symbol, IEnumerable<Cell> cells, Partition? partition = null)
        : this(symbol, new CellTriple(cells), partition) { }

    public bool Contains(Cell cell) => CellTriple.Contains(cell);

    public bool Contains(Symbol symbol) => Symbol == symbol;

    public bool Equals(SingleSymbolCellTriple other) => Symbol == other.Symbol && CellTriple.Equals(other.CellTriple);

    public override string ToString() => $"({Symbol},{CellTriple})";

    public override bool Equals(object? obj) => obj is SingleSymbolCellTriple triple && Equals(triple);

    public static bool operator ==(SingleSymbolCellTriple left, SingleSymbolCellTriple right) => left.Equals(right);

    public static bool operator !=(SingleSymbolCellTriple left, SingleSymbolCellTriple right) => !left.Equals(right);

    public override int GetHashCode() => Symbol.GetHashCode() ^ CellTriple.GetHashCode();

    public static implicit operator ValueTuple<Symbol, CellTriple>(SingleSymbolCellTriple t) => (t.Symbol, t.CellTriple);

    public static implicit operator ValueTuple<CellTriple, Symbol>(SingleSymbolCellTriple t) => (t.CellTriple, t.Symbol);

    public static implicit operator SingleSymbolCellTriple(ValueTuple<Symbol, CellTriple> t) => new(t.Item1, t.Item2);

    public static implicit operator SingleSymbolCellTriple(ValueTuple<CellTriple, Symbol> t) => new(t.Item2, t.Item1);

    public void Deconstruct(out Symbol symbol, out CellTriple cellTriple) => (symbol, cellTriple) = (Symbol, CellTriple);
}