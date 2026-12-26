namespace SudokuLib.POCOs;

/// <summary>
/// A tuple consisting of a PartitionType and a Symbol
/// </summary>
public readonly struct TypeSymbolTuple(PartitionType type, Symbol symbol) 
    : IEquatable<TypeSymbolTuple>, IOrderedSymbolCollection
{
    public readonly PartitionType Type = type;

    public readonly Symbol Symbol = symbol;

    public IReadOnlyList<Symbol> Symbols => [Symbol];

    public bool Contains(Symbol symbol) => Symbol == symbol;

    public override string ToString() => $"({Type},{Symbol})";

    public bool Equals(TypeSymbolTuple other) => other.Type == Type && other.Symbol == Symbol;

    public override bool Equals(object? obj) => obj is TypeSymbolTuple tuple && Equals(tuple);

    public static bool operator ==(TypeSymbolTuple left, TypeSymbolTuple right) => left.Equals(right);

    public static bool operator !=(TypeSymbolTuple left, TypeSymbolTuple right) => !left.Equals(right);

    public override int GetHashCode() => Type.GetHashCode() ^ Symbol.GetHashCode();

    public static implicit operator ValueTuple<PartitionType, Symbol>(TypeSymbolTuple t) => (t.Type, t.Symbol);

    public static implicit operator ValueTuple<Symbol, PartitionType>(TypeSymbolTuple t) => (t.Symbol, t.Type);

    public static implicit operator TypeSymbolTuple(ValueTuple<PartitionType, Symbol> t) => new(t.Item1, t.Item2);

    public static implicit operator TypeSymbolTuple(ValueTuple<Symbol, PartitionType> t) => new(t.Item2, t.Item1);

    public void Deconstruct(out PartitionType partitionType, out Symbol symbol) => (partitionType, symbol) = (Type, Symbol);
}
