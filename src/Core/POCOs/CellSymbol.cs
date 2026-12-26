namespace SudokuLib.POCOs;

/// <summary>
/// A tuple of one cell and one symbol
/// </summary>
public readonly struct CellSymbol(Cell cell, Symbol symbol) : IEquatable<CellSymbol>
{
    public readonly Cell Cell = cell;

    public readonly Symbol Symbol = symbol;

    public IEnumerable<Partition> Partitions => Cell.Partitions;

    public override string ToString() => $"({Cell},{Symbol})";

    public bool Equals(CellSymbol other) => (Cell == other.Cell && Symbol == other.Symbol);

    public override bool Equals(object? obj) => obj is CellSymbol cs && Equals(cs);

    public override int GetHashCode() => Cell.GetHashCode() ^ Symbol.GetHashCode();

    public static bool operator ==(CellSymbol left, CellSymbol right) => left.Equals(right);

    public static bool operator !=(CellSymbol left, CellSymbol right) => !left.Equals(right);
    
    public static implicit operator ValueTuple<Cell, Symbol>(CellSymbol t) => (t.Cell, t.Symbol);

    public static implicit operator CellSymbol(ValueTuple<Cell, Symbol> t) => new(t.Item1, t.Item2);

    public void Deconstruct(out Cell cell, out Symbol symbol) => (cell, symbol) = (Cell, Symbol);
}