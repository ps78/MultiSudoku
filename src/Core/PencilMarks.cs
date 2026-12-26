using System.Collections;
using System.Text;

namespace SudokuLib;

/// <summary>
/// Allows storing and passing mutable state of a PencilMarks instance
/// </summary>
public interface IPencilMarkState { }

/// <summary>
/// Class used to manage pencil marks for a cell.
/// Allows enumerating over the pencil marks (by the symbol-indexes)
/// </summary>
public class PencilMarks : IEnumerable<Symbol> // enumerate over the marks that are set
{
    #region PencilMarkState class

    /// <summary>
    /// Allows saving the state of a PencilMarks instance
    /// Accessible from outside only by IPencilMarksState
    /// </summary>
    private class State : IPencilMarkState
    {
        public bool[] Marks;
        
        public int CountSet = 0;
        
        public State(PencilMarks pencilMarks)
        {
            Marks = new bool[pencilMarks._marks.Length];
            Array.Copy(pencilMarks._marks, Marks, pencilMarks._marks.Length);
            CountSet = pencilMarks.CountSet;
        }

        /// <summary>
        /// s must be a string containing the symbols of all 
        /// candidates that must be set. Symbol.None values are
        /// allowed and are skipped 
        /// </summary>
        public State(string s, SymbolSet ss)
        {
            Marks = new bool[ss.Count + 1];
            CountSet = 0;
            foreach (var ch in s)
                if (!ss.IsNone(ch))
                {
                    Marks[ss[ch].Index] = true;
                    CountSet++;
                }
        }

        public override string ToString()
        {
            return string.Join("", Marks.Select(m => m ? "X" : "."));
        }
    }

    #endregion
    #region Fields

    /// <summary>
    /// The marks, array of size Symbols.Count+1, index 0 is not used
    /// True means the symbol is possible for the cell, false means not
    /// </summary>
    private readonly bool[] _marks;

    /// <summary>
    /// Reference to the symbolset (same as the Sudoku it belongs to)
    /// </summary>
    private readonly SymbolSet _symbols;

    /// <summary>
    /// Reference to the parent cell
    /// </summary>
    private readonly Cell _cell;

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Number of potential marks
    /// </summary>
    public int Count => _marks.Length - 1;

    /// <summary>
    /// Reference to the parent cell
    /// </summary>
    public Cell Cell => _cell;

    /// <summary>
    /// Accesses a single pencil mark
    /// </summary>
    /// <param name="symbolIndex">1-based index of the index</param>
    public bool this[int symbolIndex]
    {
        get
        {
            if (symbolIndex < 1 || symbolIndex >= _marks.Length)
                throw new IndexOutOfRangeException($"Index of pencil marks must be in the range 1..{_symbols.Count}");
            else
                return _marks[symbolIndex];
        }
        set
        {
            if (symbolIndex < 1 || symbolIndex >= _marks.Length)
                throw new IndexOutOfRangeException($"Index of pencil marks must be in the range 1..{_symbols.Count}");

            if (value != _marks[symbolIndex])
            {
                _marks[symbolIndex] = value;
                CountSet += (value ? 1 : -1);
                InvalidatePartitions();
            }
        }
    }

    /// <summary>
    /// Gives access to the individual marks by symbol
    /// </summary>
    public bool this[Symbol symbol]
    {
        get => this[symbol.Index];
        set => this[symbol.Index] = value;
    }

    /// <summary>
    /// Number of marks set
    /// </summary>
    public int CountSet { get; private set; }

    /// <summary>
    /// Constructor
    /// </summary>
    public PencilMarks(Cell cell, SymbolSet symbols, bool initialValue = true)
    {
        _cell = cell;
        _symbols = symbols;
        _marks = new bool[_symbols.Count + 1];
        if (initialValue)
        {
            Array.Fill(_marks, true, 1, _symbols.Count);
            CountSet = symbols.Count;
        }
        else
            CountSet = 0;
    }

    /// <summary>
    /// Copy constructor
    /// </summary>
    public PencilMarks(PencilMarks other) : this(other._cell, other._symbols)
    {
        var state = other.GetState();
        RestoreState(state);
    }

    /// <summary>
    /// Initializes the pencil marks with the given array
    /// </summary>
    /// <param name="marks"></param>
    public PencilMarks(Cell cell, SymbolSet symbols, IEnumerable<bool> marks)
    {
        if (marks.Count() != symbols.Count)
            throw new ArgumentException("Incompatible size of SymbolSet and marks array");

        _cell = cell;
        _symbols = symbols;
        _marks = [false, .. marks];
        CountSet = _marks.Count(m => m);
    }

    /// <summary>
    /// Creates a zeroed int-array with Count+1 elements
    /// Can be used to count marks
    /// </summary>
    /// <returns></returns>
    public int[] NewCounterArray() => new int[_marks.Length];

    /// <summary>
    /// Clear all marks
    /// </summary>
    public Symbol[] ClearAll()
    {
        var result = GetMarksSet();
        Array.Clear(_marks);
        CountSet = 0;
        
        InvalidatePartitions();
        
        return result;
    }

    /// <summary>
    /// Clears all marks except for the given symbols
    /// </summary>
    public Symbol[] ClearAllBut(IEnumerable<Symbol> exclude)
    {
        // the indexer invalidates the partitions on every change it makes
        List<Symbol> result = [];
        var excl = exclude.ToArray();
        for (int i = 1; i < _marks.Length; i++)
            if (_marks[i] && !excl.Contains(_symbols[i]))
            {
                this[i] = false;
                result.Add(_symbols[i]);
            }

        return [.. result];
    }

    /// <summary>
    /// Sets all marks
    /// </summary>
    public void SetAll()
    {
        Array.Fill(_marks, true);
        CountSet = _marks.Length - 1;
        InvalidatePartitions();
    }

    /// <summary>
    /// Clears a single position
    /// </summary>
    public bool Clear(Symbol s)
    {
        if (this[s])
        {
            // the indexer invalidates the partitions
            this[s] = false;
            return true;
        }
        else
            return false;
    }

    /// <summary>
    /// Clears the mark for the given symbols
    /// </summary>
    /// <param name="symbolIndices">1-based symbol.Index</param>
    public Symbol[] Clear(IEnumerable<Symbol> symbols)
    {
        // the indexer invalidates the partitions on every change it makes
        List<Symbol> result = [];
        foreach (var symbol in symbols)
            if (this[symbol])
            {
                this[symbol] = false;
                result.Add(symbol);
            }

        return [.. result];
    }

    /// <summary>
    /// Sets the mark for the given symbols
    /// </summary>
    /// <param name="symbolIndices">1-based symbol.Index</param>
    public Symbol[] Set(IEnumerable<Symbol> symbols)
    {
        // the indexer invalidates the partitions on every change it makes
        List<Symbol> result = [];
        foreach (var symbol in symbols)
            if (!this[symbol])
            {
                this[symbol] = true;
                result.Add(symbol);
            }

        return [.. result];
    }

    /// <summary>
    /// Returns the Symbol-indices of the symbols with a pencil mark
    /// in ascending order by SymbolIndex
    /// </summary>
    /// <returns></returns>
    public Symbol[] GetMarksSet() => Collect(true);

    /// <summary>
    /// Returns the symbol-indices of the symbols without a pencil mark
    /// </summary>
    /// <returns></returns>
    public Symbol[] GetMarksCleared() => Collect(false);

    /// <summary>
    /// The marks as they are stored: index i is symbol index i, and index 0 is unused. Read-only,
    /// for the techniques' inner loops, which would otherwise go through the bounds-checked
    /// indexer once per symbol per cell.
    /// </summary>
    internal ReadOnlySpan<bool> Marks => _marks;

    /// <summary>
    /// The marks as a bit set, bit <c>i - 1</c> for symbol index <c>i</c>. See
    /// <see cref="CandidateMask"/> for what a mask may be used for.
    /// </summary>
    /// <exception cref="NotSupportedException">More symbols than a mask holds.</exception>
    internal ulong Mask
    {
        get
        {
            CandidateMask.Require(Count);

            ulong mask = 0;
            for (int i = 1; i < _marks.Length; i++)
                if (_marks[i])
                    mask |= 1UL << (i - 1);
            return mask;
        }
    }

    public IPencilMarkState GetState() => new State(this);

    public void RestoreState(IPencilMarkState state)
    {
        if (state is not State s)
            throw new InvalidOperationException("Invalid state type");

        CountSet = s.CountSet;
        Array.Copy(s.Marks, _marks, _marks.Length);
        InvalidatePartitions();
    }

    /// <summary>
    /// Creates a state from the given string s, which must consist 
    /// of one symbol per candidate
    /// </summary>
    public IPencilMarkState StateFromString(string s) => new State(s, _symbols);

    public override string ToString()
    {
        var sb = new StringBuilder();
        for (int i = 1; i < _marks.Length; i++)
            sb.Append(_marks[i] ? _symbols[i].ToString() : ".");
        return sb.ToString();
    }

    /// <summary>
    /// Returns true if the marks of other are identical to this
    /// </summary>
    /// <param name="other"></param>
    /// <returns></returns>
    public bool ContentEquals(PencilMarks? other)
    {
        if (other == null)
            return false;

        for (int i = 1; i < _marks.Length; i++)
            if (other._marks[i] != _marks[i])
                return false;

        return true;
    }

    #endregion
    #region Private methods

    /// <summary>
    /// Marks the paritions of the associated cell as invalidated
    /// </summary>
    private void InvalidatePartitions() => _cell.InvalidatePartitions();

    /// <summary>
    /// The symbols whose mark is set, or not set, in index order. Collected on the stack and
    /// copied out once: this is asked for on every cell of every pass of every technique.
    /// </summary>
    private Symbol[] Collect(bool set)
    {
        Span<Symbol> found = _marks.Length <= 128 ? stackalloc Symbol[_marks.Length] : new Symbol[_marks.Length];
        int count = 0;

        for (int i = 1; i < _marks.Length; i++)
            if (_marks[i] == set)
                found[count++] = _symbols[i];

        return found[..count].ToArray();
    }

    #endregion
    #region Interface Implementation

    public IEnumerator<Symbol> GetEnumerator() => new SymbolEnumerator(GetMarksSet());

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    
    #endregion
}
