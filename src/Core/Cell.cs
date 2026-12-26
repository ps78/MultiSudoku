using System.Collections;
using System.Collections.ObjectModel;

namespace SudokuLib;

/// <summary>
/// Allows storing and passing mutable state of a PencilMarks instance
/// </summary>
public interface ICellState { }

/// <summary>
/// Represents a single cell in a Sudoku
/// Allows enumerating over all candidates (pencil marks) of the cell
/// </summary>
public class Cell : IEnumerable<Symbol>, INamed
{
    #region CellState class

    /// <summary>
    /// Allows saving the state of a Cell instance
    /// Accessible from outside only by ICellState
    /// </summary>
    private class State : ICellState
    {
        public int SymbolIndex;

        public IPencilMarkState PencilMarks;
        
        public State(Cell cell)
        {
            SymbolIndex = cell._value.Index;
            PencilMarks = cell.PencilMarks.GetState();
        }
        /// <summary>
        /// Creates the state from the strin s, which must one of:
        /// - just the symbol (Symbol.None for an empty cell)
        /// - the symbol then the separator ':' followed by the Pencilmarks
        /// </summary>
        public State(string s, Cell c)
        {
            var parts = s.Split(':');
            SymbolIndex = c.Symbols[parts[0].First()];
            PencilMarks = c.PencilMarks.StateFromString(parts.Length == 1 ? string.Join("", c.Symbols) : parts[1]);
        }
        public override string ToString()
        {
            return $"{SymbolIndex}-{PencilMarks}";
        }
    }

    #endregion
    #region Fields

    /// <summary>
    /// The Symbol the cell is set to. Access through the public property
    /// </summary>
    private Symbol _value;

    /// <summary>
    /// Referencep to the parent Sudoku
    /// </summary>
    private readonly List<Sudoku> _sudokus = [];

    /// <summary>
    /// List of assigned partitions. Only adding is possible, there is no 
    /// use case for removing any
    /// </summary>
    private readonly List<Partition> _partitions = [];

    /// <summary>
    /// Read-only views of the two lists above, made once. A view is live, so handing out the same
    /// one every time is no different from making a new one - except that the solver asks for
    /// them millions of times.
    /// </summary>
    private readonly ReadOnlyCollection<Sudoku> _sudokusView;

    private readonly ReadOnlyCollection<Partition> _partitionsView;

    #endregion
    #region Public members

    /// <summary>
    /// A human readable, unique name for the cell
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Unique identifier of a cell
    /// </summary>
    public readonly int Id;

    /// <summary>
    /// Gives access to the pencil marks. The index in the array
    /// corresponds to the Symbol.Index. 
    /// I.e. PencilMarks[0] is not used
    /// </summary>
    public readonly PencilMarks PencilMarks;

    /// <summary>
    /// The SymbolSet to which this symbol belongs
    /// </summary>
    public readonly SymbolSet Symbols;

    /// <summary>
    /// True if the value of the cell is Symbol.None
    /// </summary>
    public bool Empty => _value.IsNone;

    /// <summary>
    /// The symbol set in the cell. Can be used to update the cell
    /// </summary>
    public Symbol Value
    {
        get => _value;
        set
        {
            if (_value == value)
                return;

            _value = value;

            foreach (var p in _partitions)
                p.Invalidate();

            // update pencil marks
            if (!value.IsNone)
            {
                PencilMarks.ClearAll();
                if (_sudokus.Count > 0)
                    foreach (var p in _partitions)
                        foreach (var c in p)
                            c.PencilMarks.Clear(value);
            }
            else
            {
                if (_sudokus.Count == 0)
                    PencilMarks.SetAll();
                else
                    _sudokus.ForEach(s => s.ResetAllPencilMarks());
            }
        }
    }

    /// <summary>
    /// The parent Sudoku. Use AttachToSudoku to attach to one
    /// </summary>
    public IList<Sudoku> Sudokus => _sudokusView;

    /// <summary>
    /// The partitions to which the cell belongs. Use AttachToPartition to add one.
    /// </summary>
    public ReadOnlyCollection<Partition> Partitions => _partitionsView;

    /// <summary>
    /// Direct access to candidate state for a specific symbol
    /// </summary>
    public bool this[Symbol symbol] => PencilMarks[symbol];

    /// <summary>
    /// Returns the candidate state for a symbol index
    /// </summary>
    public bool this[int symbolIndex] => PencilMarks[symbolIndex];

    /// <summary>
    /// Constructor for an empty cell
    /// The name is optional. If omitted, it is set equal to the id
    /// </summary>
    public Cell(int id, SymbolSet symbols, string name = "")
    {        
        _sudokusView = _sudokus.AsReadOnly();
        _partitionsView = _partitions.AsReadOnly();
        Id = id;
        Symbols = symbols;
        Name = string.IsNullOrEmpty(name) ? id.ToString() : name;
        PencilMarks = new PencilMarks(this, Symbols);
        Value = symbols.None;
    }

    /// <summary>
    /// Constructor for a cell with a specific value
    /// </summary>
    public Cell(int id, Symbol value, SymbolSet symbols, string name = "") : this(id, symbols, name)
    { 
        Value = value;
    }

    /// <summary>
    /// All row-type partitions the cell is part of (identical to property Row in a standard Sudoku)
    /// </summary>
    public IEnumerable<Partition> Rows 
        => _partitions.Where(p => p.Type == PartitionType.Row);

    /// <summary>
    /// All column-type partitions the cell is part of (identical to property Column in a standard Sudoku)
    /// </summary>
    public IEnumerable<Partition> Cols
        => _partitions.Where(p => p.Type == PartitionType.Column);

    /// <summary>
    /// All block-type partitions the cell is part of (identical to property Block in a standard Sudoku)
    /// </summary>
    public IEnumerable<Partition> Blocks 
        => _partitions.Where(p => p.Type == PartitionType.Block);

    /// <summary>
    /// True if the two cells share at least one partition and therefore cannot hold the
    /// same symbol. A cell does not see itself.
    /// In a MultiSudoku this includes partitions of an overlapping grid.
    /// </summary>
    public bool Sees(Cell other)
    {
        if (this == other)
            return false;

        foreach (var mine in _partitions)
            foreach (var theirs in other._partitions)
                if (mine == theirs)
                    return true;

        return false;
    }

    /// <summary>
    /// Returns all partitions of the cell of a particular type
    /// </summary>
    public IEnumerable<Partition> GetPartitions(PartitionType pt, Sudoku? sudoku) 
        => sudoku == null ? 
                _partitions.Where(p => (p.Type & pt) != 0) :
                _partitions.Where(p => (p.Type & pt) != 0 && p.BelongsTo(sudoku));

    /// <summary>
    /// Returns the row of the cell, or the first row if there are multiple
    /// </summary>
    public Partition Row(Sudoku? sudoku) => FirstOfType(PartitionType.Row, sudoku);

    /// <summary>
    /// Returns the column of the cell, or the first column if there are multiple
    /// </summary>
    public Partition Col(Sudoku? sudoku) => FirstOfType(PartitionType.Column, sudoku);

    /// <summary>
    /// Returns the block of the cell, or the first block if there are multiple
    /// </summary>
    public Partition Block(Sudoku? sudoku) => FirstOfType(PartitionType.Block, sudoku);

    /// <summary>
    /// Returns the first partition of the given type within the given Sudoku
    /// </summary>
    public Partition Partition(PartitionType type, Sudoku? sudoku) =>
        type switch
        {
            PartitionType.Column => Col(sudoku),
            PartitionType.Row => Row(sudoku),
            PartitionType.Block => Block(sudoku),
            _ => throw new ArgumentException($"Cannot return partition of type {type}")
        };

    /// <summary>
    /// Adds part to the partitions of the cell
    /// </summary>
    /// <param name="part"></param>
    public void AttachToPartition(Partition part)
    {
        if (!_partitions.Contains(part))
        {
            _partitions.Add(part);
            part.Invalidate();
        }
    }

    /// <summary>
    /// Removes the cell from the given partition
    /// </summary>
    /// <param name="part"></param>
    public void DetachFromPartition(Partition part)
    {
        if (_partitions.Remove(part))
            part.Invalidate();
    }

    /// <summary>
    /// Attaches the cell to a Sudoku
    /// </summary>
    public void AttachToSudoku(Sudoku sudoku)
    {
        if (!_sudokus.Contains(sudoku))
        {
            _sudokus.Add(sudoku);
            sudoku.Invalidate();
        }
    }

    public ICellState GetState() => new State(this);

    public void RestoreState(ICellState state)
    {
        if (state is not State s)
            throw new InvalidOperationException("Invalid state type");

        _value = Symbols[s.SymbolIndex];
        if (s.PencilMarks != null)
            PencilMarks.RestoreState(s.PencilMarks);
    }

    public override string ToString() => $"Cell {Name} [{Value}]({_partitions.Count} partitions)";

    #endregion   
    #region Private and protected members

    /// <summary>
    /// Marks every partition of the cell as needing its lazy state recomputed. What
    /// <see cref="PencilMarks"/> calls on every change, so it walks the list itself rather than
    /// through <see cref="Partitions"/>, whose enumerator is an allocation.
    /// </summary>
    internal void InvalidatePartitions()
    {
        foreach (var p in _partitions)
            p.Invalidate();
    }

    /// <summary>
    /// The first partition of the given type, in the given grid when one is named. What
    /// <see cref="Row"/>, <see cref="Col"/> and <see cref="Block"/> share, written as a loop
    /// because the techniques ask it in their innermost loops.
    /// </summary>
    /// <exception cref="InvalidOperationException">The cell has no such partition.</exception>
    private Partition FirstOfType(PartitionType type, Sudoku? sudoku)
    {
        foreach (var p in _partitions)
            if (p.Type == type && (sudoku is null || p.BelongsTo(sudoku)))
                return p;

        throw new InvalidOperationException($"Cell {Name} has no {type} partition" +
                                            (sudoku is null ? "." : $" in {sudoku.Name}."));
    }

    #endregion
    #region Interface Implementation

    // GetMarksSet already hands back an array of its own, so it needs no copying
    public IEnumerator<Symbol> GetEnumerator() => new SymbolEnumerator(PencilMarks.GetMarksSet());

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    #endregion
}