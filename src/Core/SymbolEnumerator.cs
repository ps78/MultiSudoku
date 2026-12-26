using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SudokuLib;


/// <summary>
/// Used by SymbolSet to implement the IEnumerable<Symbol>-interface
/// </summary>
public class SymbolEnumerator : IEnumerator<Symbol>
{
    private Symbol[] _symbols;
    private int _position = -1;

    // a plain bounds test rather than a caught IndexOutOfRangeException: same answer, and a
    // getter with a try block in it is not one the JIT will inline
    public Symbol Current =>
        (uint)_position < (uint)_symbols.Length ? _symbols[_position] : throw new InvalidOperationException();

    object IEnumerator.Current => Current;

    public SymbolEnumerator(Symbol[] symbols) => _symbols = symbols;

    public void Dispose() { }

    public bool MoveNext()
    {
        _position++;
        return _position < _symbols.Length;
    }

    public void Reset() => _position = -1;
}
