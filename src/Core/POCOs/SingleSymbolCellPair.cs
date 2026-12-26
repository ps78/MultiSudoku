namespace SudokuLib.POCOs;

/// <summary>
/// A pair of cells assiciated with a symbol (pencil mark)
/// </summary>
public readonly struct SingleSymbolCellPair(Symbol symbol, CellPair cellPair, Partition? partition = null) 
    : IEquatable<SingleSymbolCellPair>, IOrderedCellCollection, IOrderedSymbolCollection
{
    public readonly Symbol Symbol = symbol;

    public readonly CellPair CellPair = cellPair;

    /// <summary>
    /// The partition the pair was found in — the house that makes the link strong. Null when the
    /// pair was built from a bare tuple. Deliberately not part of equality; see
    /// <see cref="SingleSymbolCellGroup.Partition"/> for why.
    /// </summary>
    public readonly Partition? Partition = partition;

    public Cell Cell1 => CellPair.Cell1;

    public Cell Cell2 => CellPair.Cell2;

    public IReadOnlyList<Cell> Cells => CellPair.Cells;

    public IReadOnlyList<Symbol> Symbols => [Symbol];

    public IEnumerable<Partition> Partitions => CellPair.Partitions;

    public SingleSymbolCellPair(Symbol symbol, Cell cell1, Cell cell2, Partition? partition = null)
        : this(symbol, new CellPair(cell1, cell2), partition) { }

    public SingleSymbolCellPair(Symbol symbol, IEnumerable<Cell> cells, Partition? partition = null)
        : this(symbol, new CellPair(cells), partition) { }

    public bool Contains(Cell cell) => CellPair.Contains(cell);

    public bool Contains(Symbol symbol) => Symbol == symbol;

    /// <summary>
    /// Finds all partitions of the given type that the cells of this pair and 
    /// the cells of the other pair have in common
    /// </summary>
    public IEnumerable<Partition> ConnectedPartitions(SingleSymbolCellPair other, PartitionType partitionType)
        => CellPair.ConnectedPartitions(other.CellPair, partitionType);

    public bool Equals(SingleSymbolCellPair other) => Symbol == other.Symbol && CellPair.Equals(other.CellPair);

    public override string ToString() => $"({Symbol},{CellPair})";

    public override bool Equals(object? obj) => obj is SingleSymbolCellPair pair && Equals(pair);

    public override int GetHashCode() => CellPair.GetHashCode() ^ Symbol.GetHashCode();

    public static bool operator ==(SingleSymbolCellPair left, SingleSymbolCellPair right) => left.Equals(right);

    public static bool operator !=(SingleSymbolCellPair left, SingleSymbolCellPair right) => !left.Equals(right);

    public static implicit operator ValueTuple<Symbol, CellPair>(SingleSymbolCellPair t) => (t.Symbol, t.CellPair);

    public static implicit operator ValueTuple<CellPair, Symbol>(SingleSymbolCellPair t) => (t.CellPair, t.Symbol);

    public static implicit operator SingleSymbolCellPair(ValueTuple<Symbol, CellPair> t) => new(t.Item1, t.Item2);

    public static implicit operator SingleSymbolCellPair(ValueTuple<CellPair, Symbol> t) => new(t.Item2, t.Item1);

    public void Deconstruct(out Symbol symbol, out CellPair cellPair) => (symbol, cellPair) = (Symbol, CellPair);
}
