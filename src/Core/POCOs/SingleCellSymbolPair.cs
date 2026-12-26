namespace SudokuLib.POCOs;

/// <summary>
/// A single cell assiciated with two symbols (pencil mark)
/// Cells and Symbols are automatically ordered by Id
/// </summary>
public readonly struct SingleCellSymbolPair(Cell cell, SymbolPair symbolPair) 
    : IEquatable<SingleCellSymbolPair>, IOrderedCellCollection, IOrderedSymbolCollection
{
    public readonly Cell Cell = cell;

    public readonly SymbolPair SymbolPair = symbolPair;

    public IReadOnlyList<Cell> Cells => [Cell];

    public Symbol Symbol1 => SymbolPair.Symbol1;

    public Symbol Symbol2 => SymbolPair.Symbol2;

    public IReadOnlyList<Symbol> Symbols => SymbolPair.Symbols;

    public SingleCellSymbolPair(Cell cell, Symbol symbol1, Symbol symbol2) 
        : this(cell, new SymbolPair(symbol1, symbol2)) { }

    public SingleCellSymbolPair(Cell cell, IEnumerable<Symbol> symbols)
        : this(cell, new SymbolPair(symbols)) { }

    public bool Contains(Cell cell) => Cell == cell;

    public bool Contains(Symbol symbol) => SymbolPair.Contains(symbol);

    public bool Equals(SingleCellSymbolPair other) => Cell == other.Cell && SymbolPair == other.SymbolPair;

    public override string ToString() => $"({SymbolPair},{Cell})";

    public override bool Equals(object? obj) => obj is SingleCellSymbolPair pair && Equals(pair);

    public static bool operator ==(SingleCellSymbolPair left, SingleCellSymbolPair right) => left.Equals(right);

    public static bool operator !=(SingleCellSymbolPair left, SingleCellSymbolPair right) => !left.Equals(right);

    public override int GetHashCode() => Cell.GetHashCode() ^ SymbolPair.GetHashCode();

    public static implicit operator ValueTuple<Cell, SymbolPair>(SingleCellSymbolPair t) => (t.Cell, t.SymbolPair);

    public static implicit operator ValueTuple<SymbolPair, Cell>(SingleCellSymbolPair t) => (t.SymbolPair, t.Cell);

    public static implicit operator SingleCellSymbolPair(ValueTuple<Cell, SymbolPair> t) => new(t.Item1, t.Item2);

    public static implicit operator SingleCellSymbolPair(ValueTuple<SymbolPair, Cell> t) => new(t.Item2, t.Item1);

    public void Deconstruct(out Cell cell, out SymbolPair symbolPair) => (cell, symbolPair) = (Cell, SymbolPair);
}
