using System.Collections;

namespace SudokuLib;

/// <summary>
/// Allows storing and passing mutable state of a PencilMarks instance
/// </summary>
public interface IPartitionState { }

public class Partition : IEnumerable<Cell>, IInvalidatable, INamed
{
    #region PartitionState class

    /// <summary>
    /// Allows saving the state of a Partition instance
    /// Accessible from outside only by IPartitionState
    /// </summary>
    private class State : IPartitionState
    {
        public SolutionState SolutionState;
        public int[] SymbolCounts;
        public bool PartitionValid;
        public State(Partition p)
        {
            SolutionState = p._solutionState;
            SymbolCounts = new int[p._symbolCounts.Length];
            Array.Copy(p._symbolCounts, SymbolCounts, p._symbolCounts.Length);
            PartitionValid = p._valid;
        }
    }

    #endregion
    #region Fields

    /// <summary>
    /// Reference to the Sudoku(s) this partition is member of. Use AttachTo to set it
    /// </summary>
    private readonly List<Sudoku> _sudokus = [];

    /// <summary>
    /// The cells of the partition
    /// </summary>
    private readonly Cell[] _cells;

    /// <summary>
    /// The same cells in id order, which is the order every cell group handed out is in. Kept so
    /// that <see cref="GetCellsBySymbol"/> can hand them out in that order without sorting.
    /// </summary>
    private readonly Cell[] _cellsById;

    /// <summary>
    /// A read-only view of <see cref="_sudokus"/>, made once; see the same field on <see cref="Cell"/>.
    /// </summary>
    private readonly System.Collections.ObjectModel.ReadOnlyCollection<Sudoku> _sudokusView;

    /// <summary>
    /// Vector with counts for each symbol in _symbolSet
    /// Only up to date if _valid == true
    /// NOTE: _symbolCounts[0] is the number of empty cells
    /// </summary>
    private readonly int[] _symbolCounts;

    /// <summary>
    /// Indidates if the lazy updated properties are valid or not:
    /// - _solutionState
    /// - _symbolCounts
    /// </summary>
    private bool _valid = false;

    /// <summary>
    /// Consolidated state of the partition. 
    /// Is only up to date if _validState==true
    /// </summary>
    private SolutionState _solutionState = SolutionState.Unkown;

    /// <summary>
    /// Unique Id of the partition within the puzzle
    /// </summary>
    public readonly int Id;

    /// <summary>
    /// The symbols used by the Sudoku
    /// </summary>
    public readonly SymbolSet Symbols;

    /// <summary>
    /// Type of the partition
    /// </summary>
    public readonly PartitionType Type;

    /// <summary>
    /// Reference to the parent Sudokus. Use AttachTo to set it
    /// </summary>
    public IList<Sudoku> Sudokus => _sudokusView;

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Unique name of the partition within the puzzle
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Number of cells in the partition
    /// </summary>
    public int Count => _cells.Length;

    /// <summary>
    /// Vector with counts for each symbol in _symbolSet
    /// Only up to date if _valid == true
    /// NOTE: SymbolCounts[0] is the number of empty cells
    /// /// </summary>
    public IReadOnlyList<int> SymbolCounts
    {
        get
        {
            if (!_valid)
                Update();
            return _symbolCounts.AsReadOnly();
        }
    }

    /// <summary>
    /// Returns all cells that are not solved yet
    /// </summary>
    public List<Cell> EmptyCells
    {
        get
        {
            var result = new List<Cell>(_cells.Length);
            foreach (var cell in _cells)
                if (cell.Empty)
                    result.Add(cell);
            return result;
        }
    }

    /// <summary>
    /// Returns all cells that have a value
    /// </summary>
    public List<Cell> FilledCells => _cells.Where(c => !c.Empty).ToList();

    /// <summary>
    /// Returns the symbols that are missing in the cells of the partition
    /// </summary>
    public List<Symbol> MissingSymbols
    {
        get
        { 
            var result = new List<Symbol>();
            for (var i = 1; i < SymbolCounts.Count; i++)
                if (SymbolCounts[i] == 0)
                    result.Add(Symbols[i]);
            return result;
        }
    }

    /// <summary>
    /// Returns the symbols that are present in the cells of the partition
    /// </summary>
    public List<Symbol> PresentSymbols
    {
        get
        {
            var result = new List<Symbol>();
            for (var i = 1; i < SymbolCounts.Count; i++)
                if (SymbolCounts[i] > 0)
                    result.Add(Symbols[i]);
            return result;
        }
    }

    /// <summary>
    /// Access a cell by linear index
    /// </summary>
    public Cell this[int index] => _cells[index];

    /// <summary>
    /// True if the cell is one of the partition's. Shadows LINQ's <c>Contains</c>, which would walk
    /// the partition through its enumerator.
    /// </summary>
    public bool Contains(Cell cell) => Array.IndexOf(_cells, cell) >= 0;

    /// <summary>
    /// True if the partition belongs to the given Sudoku. What <c>Sudokus.Contains</c> answers,
    /// without making a view to ask it of.
    /// </summary>
    public bool BelongsTo(Sudoku sudoku) => _sudokus.Contains(sudoku);

    /// <summary>
    /// Returns all cells that are empty and have the given symbol (candidate) set
    /// </summary>
    public IEnumerable<Cell> this[Symbol symbol] => _cells.Where(c => c[symbol]);

    /// <summary>
    /// Aggregate state of the partition
    /// </summary>
    public SolutionState SolutionState
    {
        get
        {
            if (!_valid)
                Update();
            
            return _solutionState;
        }
    }

    public Partition(int id, PartitionType type, IEnumerable<Cell> cells, SymbolSet symbolSet, string name = "")
    {
        if (cells.Count() != symbolSet.Count)
            throw new ArgumentException("The partition must contain as many cells as there are symbols");

        Id = id;
        Type = type;
        Name = string.IsNullOrEmpty(name) ? id.ToString() : name;
        _cells = cells.ToArray();
        _cellsById = [.. _cells.OrderBy(c => c.Id)];
        _sudokusView = _sudokus.AsReadOnly();
        Symbols = symbolSet;
        _symbolCounts = new int[symbolSet.Count + 1];
        _cells.OrderBy(c => c.Id).ToList().ForEach(c => c.AttachToPartition(this));
    }

    /// <summary>
    /// Attaches the partition to a Sudoku
    /// </summary>
    public void AttachTo(Sudoku sudoku)
    {
        if (!_sudokus.Contains(sudoku))
        {
            _sudokus.Add(sudoku);
            foreach (var cell in _cells)
                cell.AttachToSudoku(sudoku);
        }
    }

    /// <summary>
    /// Counts the pencil marks for all symbols for all cells in the partition and
    /// returns an array with these counts.
    /// The index in the array corresponds to the symbol-index, the value to the count
    /// </summary>    

    /// <summary>
    /// Counts the pencil marks for all symbols for all cells in the partition and
    /// returns for each symbol the cells where it is a candidate.
    /// Optional min/maxCellCount filters can be used to reduce the returned dictionary
    /// to entries with cell counts in the given range.
    /// If not set, also symbols with cell count 0 will be returned.
    /// </summary>
    /// <remarks>
    /// The groups come in symbol order and each holds its cells in id order. Nearly every technique
    /// asks this of nearly every partition on every pass, so it counts first and fills arrays of
    /// exactly the right size, rather than growing a list per symbol and sorting each one.
    /// </remarks>
    public SingleSymbolCellGroup[] GetCellsBySymbol(int minCellCount = -1, int maxCellCount = -1)
    {
        int symbols = Symbols.Count;
        Span<int> counts = symbols < 128 ? stackalloc int[symbols + 1] : new int[symbols + 1];

        foreach (var cell in _cellsById)
        {
            if (cell.PencilMarks.CountSet == 0)
                continue;

            var marks = cell.PencilMarks.Marks;
            for (int i = 1; i <= symbols; i++)
                if (marks[i])
                    counts[i]++;
        }

        var buckets = new Cell[]?[symbols + 1];
        int groups = 0;
        for (int i = 1; i <= symbols; i++)
            if ((minCellCount == -1 || counts[i] >= minCellCount) &&
                (maxCellCount == -1 || counts[i] <= maxCellCount))
            {
                buckets[i] = new Cell[counts[i]];
                groups++;
            }

        if (groups == 0)
            return [];

        // fill each bucket in id order, reusing the counts as each bucket's next free slot
        counts.Clear();
        foreach (var cell in _cellsById)
        {
            if (cell.PencilMarks.CountSet == 0)
                continue;

            var marks = cell.PencilMarks.Marks;
            for (int i = 1; i <= symbols; i++)
                if (marks[i] && buckets[i] is { } bucket)
                    bucket[counts[i]++] = cell;
        }

        var result = new SingleSymbolCellGroup[groups];
        int next = 0;
        for (int i = 1; i <= symbols; i++)
            if (buckets[i] is { } bucket)
                result[next++] = SingleSymbolCellGroup.InIdOrder(Symbols[i], bucket, this);

        return result;
    }

    /// <summary>
    /// Returns all strong pairs in the partition. A strong pair is a pair of cells with a candidate that
    /// appears only in these two cells within the partition
    /// </summary>
    public IEnumerable<SingleSymbolCellPair> GetStrongPairs()
        => GetCellsBySymbol(minCellCount: 2, maxCellCount: 2)
            .Select(x => new SingleSymbolCellPair(x.Symbol, x.Cells, this))
            .ToArray();
    
    /// <summary>
    /// Returns all strong triples in the partition. A strong triple is a triple of cells with a candidate that
    /// appears only in these three cells within the partition
    /// </summary>
    public IEnumerable<SingleSymbolCellTriple> GetStrongTriples()
        => GetCellsBySymbol(minCellCount: 3, maxCellCount: 3)
            .Select(x => new SingleSymbolCellTriple(x.Symbol, x.Cells, this))
            .ToArray();

    /// <summary>
    /// Looks for pairs of cells within the partition, that hold
    /// the same pencil mark, which is not present in any other cell
    /// in the partition. 
    /// </summary>
    /// <returns>Pairs of cells, where the first Cell is the one with the lower Id</returns>
    public SingleSymbolCellPair[] GetConjugatePairs() =>
        GetCellsBySymbol(minCellCount: 2, maxCellCount: 2)
            .Select(x => new SingleSymbolCellPair(x.Symbol, x.Cells, this))
            .ToArray();

    /// <summary>
    /// Returns all cells that contain only two candidates
    /// </summary>
    public SingleCellSymbolPair[] GetIsolatedPairs()
        => _cells.Where(c => c.PencilMarks.CountSet == 2)
            .Select(c => new SingleCellSymbolPair(c, c.PencilMarks.GetMarksSet()))
            .ToArray();

    /// <summary>
    /// Returns all cells that contain a single candidate
    /// </summary>
    /// <returns></returns>
    public CellSymbol[] GetNakedSingles()
    {
        return _cells.Where(c => c.PencilMarks.CountSet == 1)
                     .Select(c => new CellSymbol(c, c.PencilMarks.GetMarksSet().First()))
                     .ToArray();
    }

    /// <summary>
    /// Returns all pairs of cells that contain only two symbols and nothing else
    /// </summary>
    public CellSymbolPair[] GetNakedPairs()
    {
        var result = new List<CellSymbolPair>();

        var candidateCells = _cells.Where(c => c.PencilMarks.CountSet == 2).ToArray();
        if (candidateCells.Length >= 2)
            foreach (var comb in candidateCells.Combinations(2))
            {
                // index 0 of the marks is unused and need not agree
                if (!comb[0].PencilMarks.Marks[1..].SequenceEqual(comb[1].PencilMarks.Marks[1..]))
                    continue;

                var symbols = comb[0].PencilMarks.GetMarksSet();
                result.Add(new CellSymbolPair(comb[0], comb[1], symbols[0], symbols[1]));
            }

        return [.. result];
    }

    /// <summary>
    /// Returns all triples of cells that contain only three symbols and nothing else
    /// </summary>
    public CellSymbolTriple[] GetNakedTriples()
    {
        var result = new List<CellSymbolTriple>();

        var candidateCells = _cells.Where(c => c.PencilMarks.CountSet >= 2 && c.PencilMarks.CountSet <= 3).ToArray();
        if (candidateCells.Length >= 3)
            foreach (var comb in candidateCells.Combinations(3))
            {
                var symbols = comb[0].PencilMarks.GetMarksSet()
                            .Union(comb[1].PencilMarks.GetMarksSet())
                            .Union(comb[2].PencilMarks.GetMarksSet()).ToArray();
                if (symbols.Length == 3)
                    result.Add(new CellSymbolTriple(comb[0], comb[1], comb[2], 
                                                    symbols[0], symbols[1], symbols[2]));
            }

        return [.. result];
    }

    /// <summary>
    /// Returns all quadruples of cells that contain only four symbols and nothing else
    /// </summary>
    public CellSymbolQuadruple[] GetNakedQuadruples()
    {
        var result = new List<CellSymbolQuadruple>();

        var candidateCells = _cells.Where(c => c.PencilMarks.CountSet >= 2 && c.PencilMarks.CountSet <= 4).ToArray();
        if (candidateCells.Length >= 4)
            foreach (var comb in candidateCells.Combinations(4))
            {
                var symbols = comb[0].PencilMarks.GetMarksSet()
                            .Union(comb[1].PencilMarks.GetMarksSet())
                            .Union(comb[2].PencilMarks.GetMarksSet())
                            .Union(comb[3].PencilMarks.GetMarksSet())
                            .ToArray();
                if (symbols.Length == 4)
                    result.Add(new CellSymbolQuadruple(comb[0], comb[1], comb[2], comb[3],
                                                       symbols[0], symbols[1], symbols[2], symbols[3]));
            }

        return [.. result];
    }

    /// <summary>
    /// Returns all symbols that have only one possible cell within
    /// the partition
    /// </summary>
    /// <returns></returns>
    public CellSymbol[] GetHiddenSingles()
        => GetCellsBySymbol(minCellCount: 1, maxCellCount: 1)
            .Select(x => new CellSymbol(x.Cells[0], x.Symbol))
            .ToArray();

    /// <summary>
    /// The first of <see cref="GetHiddenSingles"/>, if there is one, found without building the
    /// rest: the techniques that place singles take one and go round again, and they are asked of
    /// every partition on every pass of every solve.
    /// </summary>
    public bool TryGetFirstHiddenSingle(out CellSymbol single)
    {
        int symbols = Symbols.Count;
        Span<int> counts = symbols < 128 ? stackalloc int[symbols + 1] : new int[symbols + 1];

        foreach (var cell in _cellsById)
        {
            if (cell.PencilMarks.CountSet == 0)
                continue;

            var marks = cell.PencilMarks.Marks;
            for (int i = 1; i <= symbols; i++)
                if (marks[i])
                    counts[i]++;
        }

        for (int i = 1; i <= symbols; i++)
            if (counts[i] == 1)
                foreach (var cell in _cellsById)
                    if (cell.PencilMarks.Marks[i])
                    {
                        single = new CellSymbol(cell, Symbols[i]);
                        return true;
                    }

        single = default;
        return false;
    }

    /// <summary>
    /// Returns all pairs of cells that contain two symbols which are not present in 
    /// any other cell of the partition
    /// </summary>
    /// <returns></returns>
    public CellSymbolPair[] GetHiddenPairs()
    {
        var result = new List<CellSymbolPair>();

        var candidatePairs = GetCellsBySymbol(minCellCount: 2, maxCellCount: 2);
        foreach (var comb in candidatePairs.Combinations(2))
        {
            // both groups hold two cells in id order, so between them they cover two cells only
            // when they are the same two - the test below, made without building anything
            if (comb[0].Cells[0] != comb[1].Cells[0] || comb[0].Cells[1] != comb[1].Cells[1])
                continue;

            var cells = comb.SelectMany(c => c.Cells).ToHashSet();
            var symbols = comb.SelectMany(c => c.Symbols).ToHashSet();
            if (cells.Count == 2 && symbols.Count == 2)
            {
                result.Add(new CellSymbolPair(new CellPair(cells), new SymbolPair(symbols)));
            }
        }
        return [.. result];
    }

    /// <summary>
    /// Returns all triples of cells that contain three symbols which are not present in 
    /// any other cell of the partition
    /// </summary>
    /// <returns></returns>
    public CellSymbolTriple[] GetHiddenTriples()
    {
        var result = new List<CellSymbolTriple>();

        var candidateTriples = GetCellsBySymbol(minCellCount: 2, maxCellCount: 3);

        foreach (var comb in candidateTriples.Combinations(3))
        {
            var cells = comb.SelectMany(c => c.Cells).ToHashSet();
            var symbols = comb.SelectMany(c => c.Symbols).ToHashSet();
            if (cells.Count == 3 && symbols.Count == 3)
            {
                result.Add(new CellSymbolTriple(new CellTriple(cells), new SymbolTriple(symbols)));
            }
        }
        return [.. result];
    }

    /// <summary>
    /// Returns all quadruples of cells that contain four symbols which are not present in 
    /// any other cell of the partition
    /// </summary>
    /// <returns></returns>
    public CellSymbolQuadruple[] GetHiddenQuadruples()
    {
        var result = new List<CellSymbolQuadruple>();

        var candidateQuads = GetCellsBySymbol(minCellCount: 2, maxCellCount: 4);
        
        foreach (var comb in candidateQuads.Combinations(4))
        {
            var cells = comb.SelectMany(c => c.Cells).ToHashSet();
            var symbols = comb.SelectMany(c => c.Symbols).ToHashSet();
            if (cells.Count == 4 && symbols.Count == 4)
            {
                result.Add(new CellSymbolQuadruple(new CellQuadruple(cells), new SymbolQuadruple(symbols)));
            }
        }
        return [.. result];
    }

    public IPartitionState GetState() => new State(this);

    public void RestoreState(IPartitionState state)
    {
        if (state is not State s)
            throw new InvalidOperationException("Invalid state type");

        _solutionState = s.SolutionState;
        Array.Copy(s.SymbolCounts, _symbolCounts, s.SymbolCounts.Length);
        _valid = s.PartitionValid;
    }

    public override string ToString() 
        => $"Partition {Id} {Type} ({Count} cells, {EmptyCells.Count} empty)";

    #endregion
    #region Interface implementation

    public IEnumerator<Cell> GetEnumerator() => new CellEnumerator(_cells);

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Marks the state as invalid and also invalidates all Sudokus this partition is member of
    /// </summary>
    public void Invalidate()
    {
        if (_valid)
        {
            _valid = false;
            foreach (var sudoku in _sudokus)
                sudoku.Invalidate();
        }
    }

    #endregion
    #region Private methods

    /// <summary>
    /// Updates the fields _state, _solutionState and _symbolCounts
    /// </summary>
    private void Update()
    {
        bool isInvalidState = false;

        Array.Clear(_symbolCounts);
        foreach (var cell in _cells)
        {
            _symbolCounts[cell.Value.Index]++;
            if (cell.Empty && cell.PencilMarks.CountSet == 0)
            {
                _solutionState = SolutionState.Invalid;
                isInvalidState = true;
            }
        }

        if (!isInvalidState)
        {
            // the counts of the symbols proper; index 0 counts the empty cells
            int minCount = int.MaxValue, maxCount = int.MinValue;
            for (int i = 1; i < _symbolCounts.Length; i++)
            {
                minCount = Math.Min(minCount, _symbolCounts[i]);
                maxCount = Math.Max(maxCount, _symbolCounts[i]);
            }

            if (maxCount > 1)
                _solutionState = SolutionState.Invalid;
            else if (minCount == 0)
                _solutionState = SolutionState.Open;
            else
                _solutionState = SolutionState.Solved;
        }

        _valid = true;
    }
    
    #endregion
}