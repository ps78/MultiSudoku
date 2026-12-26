namespace SudokuLib.Interfaces;

public interface IOrderedSymbolCollection
{
    // Elements are ordered by Id
    public IReadOnlyList<Symbol> Symbols { get; }

    public bool Contains(Symbol symbol);
}