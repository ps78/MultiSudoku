namespace SudokuLib.POCOs;

/// <summary>
/// A tuple of 4 symbols, ordered by Symbol.Index
/// </summary>
public readonly struct SymbolQuadruple :IEquatable<SymbolQuadruple>, IOrderedSymbolCollection
{
    public readonly Symbol Symbol1;
    
    public readonly Symbol Symbol2;
    
    public readonly Symbol Symbol3;

    public readonly Symbol Symbol4;

    private readonly Symbol[] _symbols;

    public IReadOnlyList<Symbol> Symbols => _symbols;

    public SymbolQuadruple(Symbol symbol1, Symbol symbol2, Symbol symbol3, Symbol symbol4) : 
        this([symbol1, symbol2, symbol3, symbol4]) { }

    public SymbolQuadruple(IEnumerable<Symbol> symbols)
    {
        _symbols = [.. symbols.OrderBy(s => s.Index)];

        if (_symbols.Length != 4)
            throw new ArgumentException("Expected 4 symbols");

        Symbol1 = _symbols[0];
        Symbol2 = _symbols[1];
        Symbol3 = _symbols[2];
        Symbol4 = _symbols[3];
    }

    public bool Contains(Symbol symbol) 
        => Symbol1 == symbol || Symbol2 == symbol || Symbol3 == symbol || Symbol4 == symbol;

    public override string ToString() => $"({Symbol1},{Symbol2},{Symbol3},{Symbol4})";

    public bool Equals(SymbolQuadruple other) 
        => Symbol1 == other.Symbol1 && Symbol2 == other.Symbol2 && Symbol3 == other.Symbol3 && Symbol4 == other.Symbol4;

    public override bool Equals(object? obj) => obj is SymbolQuadruple quad && Equals(quad);

    public static bool operator ==(SymbolQuadruple left, SymbolQuadruple right) => left.Equals(right);

    public static bool operator !=(SymbolQuadruple left, SymbolQuadruple right) => !left.Equals(right);

    public override int GetHashCode() 
        => Symbol1.GetHashCode() ^ Symbol2.GetHashCode() ^ Symbol3.GetHashCode() ^ Symbol4.GetHashCode();

    public static implicit operator ValueTuple<Symbol, Symbol, Symbol, Symbol>(SymbolQuadruple t) 
        => (t.Symbol1, t.Symbol2, t.Symbol3, t.Symbol4);

    public static implicit operator SymbolQuadruple(ValueTuple<Symbol, Symbol, Symbol, Symbol> t) 
        => new(t.Item1, t.Item2, t.Item3, t.Item4);

    public void Deconstruct(out Symbol symbol1, out Symbol symbol2, out Symbol symbol3, out Symbol symbol4) 
        => (symbol1, symbol2, symbol3, symbol4) = (Symbol1, Symbol2, Symbol3, Symbol4);
}
