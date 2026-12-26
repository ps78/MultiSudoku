namespace SudokuLib.POCOs;

/// <summary>
/// A pair of cells assiciated with two symbols (pencil mark)
/// Cells and Symbols are automatically ordered by Id
/// </summary>
public readonly struct CellSymbolPair(CellPair cellPair, SymbolPair symbolPair) 
    : IEquatable<CellSymbolPair>, IOrderedCellCollection, IOrderedSymbolCollection
{
    public readonly CellPair CellPair = cellPair;

    public readonly SymbolPair SymbolPair = symbolPair;

    public Cell Cell1 => CellPair.Cell1;

    public Cell Cell2 => CellPair.Cell2;

    public IReadOnlyList<Cell> Cells => CellPair.Cells;

    public Symbol Symbol1 => SymbolPair.Symbol1;

    public Symbol Symbol2 => SymbolPair.Symbol2;

    public IReadOnlyList<Symbol> Symbols => SymbolPair.Symbols;

    public CellSymbolPair(Cell cell1, Cell cell2, Symbol symbol1, Symbol symbol2) 
        : this(new CellPair(cell1, cell2), new SymbolPair(symbol1, symbol2)) { }

    public bool Contains(Cell cell) => Cell1 == cell || Cell2 == cell;

    public bool Contains(Symbol symbol) => Symbol1 == symbol || Symbol2 == symbol;

    /// <summary>
    /// Finds all partitions of the given type that the cells of this pair and 
    /// the cells of the other pair have in common
    /// </summary>
    public IEnumerable<Partition> ConnectedPartitions(CellSymbolPair other, PartitionType partitionType)
        => CellPair.ConnectedPartitions(other.CellPair, partitionType);

    public bool Equals(CellSymbolPair other) => CellPair.Equals(other.CellPair) && SymbolPair.Equals(other.SymbolPair);

    public override string ToString() => $"({SymbolPair},{CellPair})";

    public override bool Equals(object? obj) => obj is CellSymbolPair pair && Equals(pair);

    public static bool operator ==(CellSymbolPair left, CellSymbolPair right) => left.Equals(right);

    public static bool operator !=(CellSymbolPair left, CellSymbolPair right) => !left.Equals(right);

    public override int GetHashCode() => CellPair.GetHashCode() ^ SymbolPair.GetHashCode();

    public static implicit operator ValueTuple<CellPair, SymbolPair>(CellSymbolPair t) => (t.CellPair, t.SymbolPair);

    public static implicit operator ValueTuple<SymbolPair, CellPair>(CellSymbolPair t) => (t.SymbolPair, t.CellPair);

    public static implicit operator CellSymbolPair(ValueTuple<CellPair, SymbolPair> t) => new(t.Item1, t.Item2);

    public static implicit operator CellSymbolPair(ValueTuple<SymbolPair, CellPair> t) => new(t.Item2, t.Item1);

    public void Deconstruct(out CellPair cellPair, out SymbolPair symbolPair) => (cellPair, symbolPair) = (CellPair, SymbolPair);
}
