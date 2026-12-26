namespace SudokuLib.POCOs;

/// <summary>
/// A tuple of 3 symbols, ordered by Symbol.Index
/// </summary>
public readonly struct SymbolTriple :IEquatable<SymbolTriple>, IOrderedSymbolCollection
{
    public readonly Symbol Symbol1;
    
    public readonly Symbol Symbol2;
    
    public readonly Symbol Symbol3;

    private readonly Symbol[] _symbols;

    public IReadOnlyList<Symbol> Symbols => _symbols;

    public SymbolTriple(Symbol symbol1, Symbol symbol2, Symbol symbol3) : this([symbol1, symbol2, symbol3]) { }

    public SymbolTriple(IEnumerable<Symbol> symbols)
    {
        _symbols = [.. symbols.OrderBy(s => s.Index)];

        if (_symbols.Length != 3)
            throw new ArgumentException("Expected 3 symbols");

        Symbol1 = _symbols[0];
        Symbol2 = _symbols[1];
        Symbol3 = _symbols[2];
    }

    public bool Contains(Symbol symbol) => Symbol1 == symbol || Symbol2 == symbol || Symbol3 == symbol;

    public override string ToString() => $"({Symbol1},{Symbol2},{Symbol3})";

    public bool Equals(SymbolTriple other) => Symbol1 == other.Symbol1 && Symbol2 == other.Symbol2 && Symbol3 == other.Symbol3;

    public override bool Equals(object? obj) => obj is SymbolTriple triple && Equals(triple);

    public static bool operator ==(SymbolTriple left, SymbolTriple right) => left.Equals(right);

    public static bool operator !=(SymbolTriple left, SymbolTriple right) => !left.Equals(right);

    public override int GetHashCode() => Symbol1.GetHashCode() ^ Symbol2.GetHashCode() ^ Symbol3.GetHashCode();

    public static implicit operator ValueTuple<Symbol, Symbol, Symbol>(SymbolTriple t) => (t.Symbol1, t.Symbol2, t.Symbol3);

    public static implicit operator SymbolTriple(ValueTuple<Symbol, Symbol, Symbol> t) => new(t.Item1, t.Item2, t.Item3);

    public void Deconstruct(out Symbol symbol1, out Symbol symbol2, out Symbol symbol3) 
        => (symbol1, symbol2, symbol3) = (Symbol1, Symbol2, Symbol3);
}
