namespace SudokuLib.POCOs;

/// <summary>
/// A tuple of a cell and a symbol collection
/// </summary>
public readonly struct CellSymbolGroup(Cell cell, IEnumerable<Symbol> symbols) 
    : IEquatable<CellSymbolGroup>, IOrderedCellCollection, IOrderedSymbolCollection
{
    public readonly Cell Cell = cell;

    private readonly Symbol[] _symbols = [.. symbols.Distinct().OrderBy(s => s.Value)];

    public IReadOnlyList<Symbol> Symbols => _symbols;

    public IReadOnlyList<Cell> Cells => [Cell];

    public bool Contains(Cell cell) => Cell == cell;

    public bool Contains(Symbol symbol) => _symbols.Contains(symbol);

    public bool Equals(CellSymbolGroup other) => Cell == other.Cell && _symbols.SequenceEqual(other._symbols);

    public override string ToString() => $"({Cell},{string.Join(',', Symbols)})";

    public override bool Equals(object? obj) => obj is CellSymbolGroup csg && Equals(csg);

    public static bool operator ==(CellSymbolGroup left, CellSymbolGroup right) => left.Equals(right);

    public static bool operator !=(CellSymbolGroup left, CellSymbolGroup right) => !left.Equals(right);

    public override int GetHashCode()
    {
        int code = Cell.GetHashCode();
        foreach (var symbol in _symbols)
            code ^= symbol.GetHashCode();
        return code;
    }

    public static implicit operator ValueTuple<Cell, Symbol[]>(CellSymbolGroup t) => (t.Cell, t.Symbols.ToArray());

    public static implicit operator ValueTuple<Symbol[], Cell>(CellSymbolGroup t) => (t.Symbols.ToArray(), t.Cell);

    public static implicit operator CellSymbolGroup(ValueTuple<Cell, IEnumerable<Symbol>> t) => new(t.Item1, t.Item2);

    public static implicit operator CellSymbolGroup(ValueTuple<IEnumerable<Symbol>, Cell> t) => new(t.Item2, t.Item1);

    public void Deconstruct(out Cell cell, out Symbol[] symbols) => (cell, symbols) = (Cell, Symbols.ToArray());
}