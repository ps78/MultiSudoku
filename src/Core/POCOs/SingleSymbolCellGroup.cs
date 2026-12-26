namespace SudokuLib.POCOs;

/// <summary>
/// A group of cells (at least one) assiciated with a symbol (pencil mark)
/// </summary>
public readonly struct SingleSymbolCellGroup
    : IEquatable<SingleSymbolCellGroup>, IOrderedCellCollection, IOrderedSymbolCollection
{
    public readonly Symbol Symbol;

    /// <summary>
    /// The partition the group was found in, when it was found by asking one — which is the whole
    /// premise of every single-digit technique ("the symbol is a candidate only in these cells
    /// *of this house*"). Null when the group was built from a bare tuple.
    ///
    /// Deliberately not part of equality: XChainStrategy and SimpleColouringStrategy both
    /// Distinct() over strong pairs gathered from every partition, and a pair that is strong in
    /// both its row and its block must keep collapsing to one. Including the partition here would
    /// stop that and change what the solver deduces.
    /// </summary>
    public readonly Partition? Partition;

    private readonly Cell[] _cells;

    public SingleSymbolCellGroup(Symbol symbol, IEnumerable<Cell> cells, Partition? partition = null)
        : this([.. cells.Distinct().OrderBy(c => c.Id)], symbol, partition) { }

    /// <summary>
    /// Takes the cells as they are. The parameters are in a different order from the public
    /// constructor's only so that the two cannot be confused.
    /// </summary>
    private SingleSymbolCellGroup(Cell[] cellsInIdOrder, Symbol symbol, Partition? partition)
    {
        Symbol = symbol;
        Partition = partition;
        _cells = cellsInIdOrder;
    }

    /// <summary>
    /// A group from cells that are already distinct and in id order, which the public constructor
    /// would otherwise sort again. For <see cref="Partition.GetCellsBySymbol"/>, which builds them
    /// that way; the array is kept, not copied.
    /// </summary>
    internal static SingleSymbolCellGroup InIdOrder(Symbol symbol, Cell[] cells, Partition partition)
        => new(cells, symbol, partition);

    public IReadOnlyList<Cell> Cells => _cells;

    public IReadOnlyList<Symbol> Symbols => [Symbol];

    public bool Contains(Cell cell) => _cells.Contains(cell);

    public bool Contains(Symbol symbol) => Symbol == symbol;

    public bool Equals(SingleSymbolCellGroup other) => Symbol == other.Symbol && _cells.SequenceEqual(other.Cells);

    public override string ToString() => $"({Symbol},{string.Join(",", _cells.ToString())})";

    public override bool Equals(object? obj) => obj is SingleSymbolCellGroup triple && Equals(triple);

    public static bool operator ==(SingleSymbolCellGroup left, SingleSymbolCellGroup right) => left.Equals(right);

    public static bool operator !=(SingleSymbolCellGroup left, SingleSymbolCellGroup right) => !left.Equals(right);

    public override int GetHashCode()
    {
        int code = Symbol.GetHashCode();
        foreach (var cell in _cells)
            code ^= cell.GetHashCode();
        return code;
    }

    public static implicit operator ValueTuple<Symbol, Cell[]>(SingleSymbolCellGroup t) => (t.Symbol, t.Cells.ToArray());

    public static implicit operator ValueTuple<Cell[], Symbol>(SingleSymbolCellGroup t) => (t.Cells.ToArray(), t.Symbol);

    public static implicit operator SingleSymbolCellGroup(ValueTuple<Symbol, Cell[]> t) => new(t.Item1, t.Item2);

    public static implicit operator SingleSymbolCellGroup(ValueTuple<Cell[], Symbol> t) => new(t.Item2, t.Item1);

    public void Deconstruct(out Symbol symbol, out Cell[] cells) => (symbol, cells) = (Symbol, Cells.ToArray());
}