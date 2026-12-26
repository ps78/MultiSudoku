using System.Collections;

namespace SudokuLib;

/// <summary>
/// Used by SymbolSet to implement the IEnumerable<Symbol>-interface
/// </summary>
public class CellEnumerator : IEnumerator<Cell>
{
    private Cell[] _cells;
    private int _position = -1;

    // a plain bounds test rather than a caught IndexOutOfRangeException: same answer, and a
    // getter with a try block in it is not one the JIT will inline
    public Cell Current =>
        (uint)_position < (uint)_cells.Length ? _cells[_position] : throw new InvalidOperationException();

    object IEnumerator.Current => Current;

    public CellEnumerator(Cell[] cells) => _cells = cells;

    public void Dispose() { }

    public bool MoveNext()
    {
        _position++;
        return _position < _cells.Length;
    }

    public void Reset() => _position = -1;
}