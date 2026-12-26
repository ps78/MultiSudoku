namespace SudokuLib.POCOs;

/// <summary>
/// A triple of cells and symbols, automatically ordered by Id
/// </summary>
public readonly struct CellSymbolTriple(CellTriple cellTriple, SymbolTriple symbolTriple) 
    : IEquatable<CellSymbolTriple>, IOrderedCellCollection, IOrderedSymbolCollection
{
    public readonly CellTriple CellTriple = cellTriple;

    public readonly SymbolTriple SymbolTriple = symbolTriple;

    public Cell Cell1 => CellTriple.Cell1;

    public Cell Cell2 => CellTriple.Cell2;

    public Cell Cell3 => CellTriple.Cell3;

    public IReadOnlyList<Cell> Cells => CellTriple.Cells;
    
    public Symbol Symbol1 => SymbolTriple.Symbol1;

    public Symbol Symbol2 => SymbolTriple.Symbol2;

    public Symbol Symbol3 => SymbolTriple.Symbol3;

    public IReadOnlyList<Symbol> Symbols => SymbolTriple.Symbols;

    public CellSymbolTriple(Cell cell1, Cell cell2, Cell cell3, Symbol symbol1, Symbol symbol2, Symbol symbol3) 
        : this(new CellTriple(cell1, cell2, cell3), new SymbolTriple(symbol1, symbol2, symbol3)) { }

    public bool Contains(Cell cell) => CellTriple.Contains(cell);

    public bool Contains(Symbol symbol) => SymbolTriple.Contains(symbol);

    public bool Equals(CellSymbolTriple other) => CellTriple.Equals(other.CellTriple) && SymbolTriple.Equals(other.SymbolTriple);

    public override string ToString() => $"({SymbolTriple},{CellTriple})";

    public override bool Equals(object? obj) => obj is CellSymbolTriple triple && Equals(triple);

    public static bool operator ==(CellSymbolTriple left, CellSymbolTriple right) => left.Equals(right);

    public static bool operator !=(CellSymbolTriple left, CellSymbolTriple right) => !left.Equals(right);

    public override int GetHashCode() => CellTriple.GetHashCode() ^ SymbolTriple.GetHashCode();

    public static implicit operator ValueTuple<CellTriple, SymbolTriple>(CellSymbolTriple t) => (t.CellTriple, t.SymbolTriple);

    public static implicit operator ValueTuple<SymbolTriple, CellTriple>(CellSymbolTriple t) => (t.SymbolTriple, t.CellTriple);

    public static implicit operator CellSymbolTriple(ValueTuple<CellTriple, SymbolTriple> t) => new(t.Item1, t.Item2);

    public static implicit operator CellSymbolTriple(ValueTuple<SymbolTriple, CellTriple> t) => new(t.Item2, t.Item1);

    public void Deconstruct(out CellTriple cellTriple, out SymbolTriple symbolTriple) => (cellTriple, symbolTriple) = (CellTriple, SymbolTriple);
}
