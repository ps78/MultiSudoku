namespace SudokuLib.POCOs;

/// <summary>
/// A tuple of 2 symbols, ordered by Symbol.index
/// </summary>
public readonly struct SymbolPair :IEquatable<SymbolPair>, IOrderedSymbolCollection
{
    public readonly Symbol Symbol1;

    public readonly Symbol Symbol2;

    private readonly Symbol[] _symbols;

    public IReadOnlyList<Symbol> Symbols => _symbols;

    public SymbolPair(Symbol symbol1, Symbol symbol2) : this([symbol1, symbol2]) { }

    public SymbolPair(IEnumerable<Symbol> symbols)
    {
        _symbols = [.. symbols.OrderBy(s => s.Index)];

        if (_symbols.Length != 2)
            throw new ArgumentException("Expected 2 symbols");

        Symbol1 = _symbols[0];
        Symbol2 = _symbols[1];
    }

    public bool Contains(Symbol symbol) => Symbol1 == symbol || Symbol2 == symbol;

    public override string ToString() => $"({Symbol1},{Symbol2})";

    public bool Equals(SymbolPair other) => Symbol1 == other.Symbol1 && Symbol2 == other.Symbol2;

    public override bool Equals(object? obj) => obj is SymbolPair pair && Equals(pair);

    public static bool operator ==(SymbolPair left, SymbolPair right) => left.Equals(right);

    public static bool operator !=(SymbolPair left, SymbolPair right) => !left.Equals(right);

    public override int GetHashCode() => Symbol1.GetHashCode() ^ Symbol2.GetHashCode();

    public static implicit operator ValueTuple<Symbol, Symbol>(SymbolPair t) => (t.Symbol1, t.Symbol2);

    public static implicit operator SymbolPair(ValueTuple<Symbol, Symbol> t) => new(t.Item1, t.Item2);

    public void Deconstruct(out Symbol cell1, out Symbol cell2) => (cell1, cell2) = (Symbol1, Symbol2);
}
