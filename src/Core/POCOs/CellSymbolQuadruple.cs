namespace SudokuLib.POCOs;

/// <summary>
/// A quadruple of cells and symbols, automatically ordered by Id
/// </summary>
public readonly struct CellSymbolQuadruple(CellQuadruple cellQuadruple, SymbolQuadruple symbolQuadruple) 
    : IEquatable<CellSymbolTriple>, IOrderedCellCollection, IOrderedSymbolCollection
{
    public readonly CellQuadruple CellQuadruple = cellQuadruple;

    public readonly SymbolQuadruple SymbolQuadruple = symbolQuadruple;

    public Cell Cell1 => CellQuadruple.Cell1;

    public Cell Cell2 => CellQuadruple.Cell2;

    public Cell Cell3 => CellQuadruple.Cell3;

    public Cell Cell4 => CellQuadruple.Cell4;

    public IReadOnlyList<Cell> Cells => CellQuadruple.Cells;
    
    public Symbol Symbol1 => SymbolQuadruple.Symbol1;

    public Symbol Symbol2 => SymbolQuadruple.Symbol2;

    public Symbol Symbol3 => SymbolQuadruple.Symbol3;

    public Symbol Symbol4 => SymbolQuadruple.Symbol4;

    public IReadOnlyList<Symbol> Symbols => SymbolQuadruple.Symbols;

    public CellSymbolQuadruple(Cell cell1, Cell cell2, Cell cell3, Cell cell4,
                               Symbol symbol1, Symbol symbol2, Symbol symbol3, Symbol symbol4) 
        : this(new CellQuadruple(cell1, cell2, cell3, cell4), 
               new SymbolQuadruple(symbol1, symbol2, symbol3, symbol4)) { }

    public bool Contains(Cell cell) => CellQuadruple.Contains(cell);

    public bool Contains(Symbol symbol) => SymbolQuadruple.Contains(symbol);

    public bool Equals(CellSymbolTriple other) => CellQuadruple.Equals(other.CellTriple) && SymbolQuadruple.Equals(other.SymbolTriple);

    public override string ToString() => $"({SymbolQuadruple},{CellQuadruple})";

    public override bool Equals(object? obj) => obj is CellSymbolQuadruple quad && Equals(quad);

    public static bool operator ==(CellSymbolQuadruple left, CellSymbolQuadruple right) => left.Equals(right);

    public static bool operator !=(CellSymbolQuadruple left, CellSymbolQuadruple right) => !left.Equals(right);

    public override int GetHashCode() => CellQuadruple.GetHashCode() ^ SymbolQuadruple.GetHashCode();

    public static implicit operator ValueTuple<CellQuadruple, SymbolQuadruple>(CellSymbolQuadruple t) 
        => (t.CellQuadruple, t.SymbolQuadruple);

    public static implicit operator ValueTuple<SymbolQuadruple, CellQuadruple>(CellSymbolQuadruple t) 
        => (t.SymbolQuadruple, t.CellQuadruple);

    public static implicit operator CellSymbolQuadruple(ValueTuple<CellQuadruple, SymbolQuadruple> t) 
        => new(t.Item1, t.Item2);

    public static implicit operator CellSymbolQuadruple(ValueTuple<SymbolQuadruple, CellQuadruple> t) 
        => new(t.Item2, t.Item1);

    public void Deconstruct(out CellQuadruple cellQuad, out SymbolQuadruple symbolQuad) 
        => (cellQuad, symbolQuad) = (CellQuadruple, SymbolQuadruple);
}
