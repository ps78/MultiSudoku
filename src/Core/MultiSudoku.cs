using System.Collections;
using System.Linq.Expressions;
using System.Runtime.Serialization;
using System.Text;

namespace SudokuLib;

/// <summary>
/// Represents the state of a MultiSudoku. Used to save/restore the state of a MultiSudoku
/// </summary>
public interface IMultiSudokuState 
{
    ISudokuState this[int sudokuId] { get; }
}

public class MultiSudoku : IInvalidatable, IEnumerable<Sudoku>
{
    #region MultiSudokuState class

    private class State : IMultiSudokuState
    {
        private readonly ISudokuState[] _sudokuStates;
        
        public ISudokuState this[int sudokuId] => _sudokuStates[sudokuId];
        
        public State(MultiSudoku multiSudoku)
        {
            _sudokuStates = new ISudokuState[multiSudoku.Count];
            foreach (var sudoku in multiSudoku)
                _sudokuStates[sudoku.Id] = sudoku.GetState();
        }
    }

    #endregion
    #region Fields

    /// <summary>
    /// All Sudokus of the MultiSudoku.
    /// Index = Sudoku.Id
    /// </summary>
    private readonly Sudoku[] _sudokus;

    /// <summary>
    /// All (distinct) partitions of all Sudokus in the MultiSudoku. 
    /// Index = Partition.Id
    /// </summary>
    private readonly Partition[] _partitions;

    /// <summary>
    /// All (distinct) cells of all Sudokus in the MultiSudoku.
    /// Index = Cell.Id
    /// </summary>
    private readonly Cell[] _cells;

    private MultiSudokuProxy? _proxy;

    #endregion
    #region Public properties and methods

    public string Name { get; set; } = "";

    /// <summary>
    /// Returns the proxy object used to create the MultiSudoku. If it 
    /// does not exist, it is created and cached
    /// </summary>
    public MultiSudokuProxy Proxy
    {
        get
        {
            if (_proxy is null)
                _proxy = CreateProxy();
            return _proxy;
        }
    }

    /// <summary>
    /// The Symbolset used in the MultiSudoku
    /// </summary>
    public readonly SymbolSet Symbols;

    /// <summary>
    /// Number of Sudokus in the MultiSudoku
    /// </summary>
    public int Count => _sudokus.Length;

    /// <summary>
    /// Gives access to the Sudokus by index (Sudoku.id)
    /// </summary>
    public Sudoku this[int sudokuIdx] => _sudokus[sudokuIdx];

    /// <summary>
    /// Access a Sudoku by name, throws an exception if the name is not found
    /// </summary>
    public Sudoku this[string name] => _sudokus.First(s => s.Name == name);

    /// <summary>
    /// Gives access to the disinct cells by index (cell.Id)
    /// </summary>
    public IReadOnlyList<Cell> Cells => _cells.AsReadOnly();

    /// <summary>
    /// Returns the cell with the given name. Throws an Exception if not found
    /// </summary>
    public Cell CellByName(string name) => _cells.First(c => c.Name == name);

    /// <summary>
    /// Gives access to the distinct partitions by index (partition.Id)
    /// </summary>
    public IReadOnlyList<Partition> Partitions => _partitions.AsReadOnly();

    /// <summary>
    /// Returns the partition with the given name. Throws an Exception if not found
    /// </summary>
    public Partition PartitionByName(string name) => _partitions.First(p => p.Name == name);

    /// <summary>
    /// The overall solution state of the MultiSudoku. A single unknown or invalid state 
    /// of a Sudoku will result in an overall unknown or invalid state.
    /// </summary>
    public SolutionState SolutionState
    {
        get
        {
            int countUnknown = 0;
            int countSolved = 0;
            foreach (var sudoku in _sudokus)
            {
                if (sudoku.SolutionState == SolutionState.Invalid)
                    return SolutionState.Invalid;
                else if (sudoku.SolutionState == SolutionState.Solved)
                    countSolved++;
                else if (sudoku.SolutionState == SolutionState.Unkown)
                    countUnknown++;
            }
            if (countSolved == Count)
                return SolutionState.Solved;
            else if (countUnknown > 0)
                return SolutionState.Unkown;
            else
                return SolutionState.Open;
        }
    }

    /// <summary>
    /// Applies the given strategy and returns the upated cells
    /// </summary>
    public List<CellSymbolGroup> Apply(ISolverStrategy strategy, bool repeat = false)
    {
        var result = new List<CellSymbolGroup>();

        do
        {
            var updates = strategy.Apply(this).ToArray();
            if (updates.Length == 0)
                break;

            result.AddRange(updates);
        } while (repeat);

        return result;
    }

    /// <summary>
    /// Returns the cell values of the Sudoku as one concatenated string
    /// This can be used to instantiate a new Sudoku.
    /// Blanks are shown as '0' by default
    /// </summary>
    /// <returns></returns>
    public string AsString(char? overrideBlankChar = null)
    {
        var sb = new StringBuilder(Cells.Count);
        
        if (overrideBlankChar != null)
            // use special blank character
            foreach (var cell in Cells)
                sb.Append(cell.Value.IsNone ? overrideBlankChar : cell.Value.Value);
        else
            // use default blank character from SymbolSet
            foreach (var cell in Cells)
                sb.Append(cell.Value.Value);

        return sb.ToString();
    }

    /// <summary>
    /// Compares the content with other
    /// </summary>
    /// <returns></returns>
    public bool ContentEquals(MultiSudoku? other)
    {
        if (other == null)
            return false;

        if (_sudokus.Length != other._sudokus.Length)
            return false;

        for (int i = 0; i < _sudokus.Length; i++)
            if (!_sudokus[i].ContentEquals(other._sudokus[i]))
                return false;

        return true;
    }

    /// <summary>
    /// Prints the MultiSudoku to the console
    /// </summary>
    public void Print()
    {
        foreach (var s in _sudokus)
        {
            Console.WriteLine($"Sudoku {s.Name}");
            s.Print();
        }
    }

    /// <summary>
    /// Prints the MultiSudoku to the console
    /// </summary>
    public void PrintMarks()
    {
        foreach (var s in _sudokus)
        {
            Console.WriteLine($"Sudoku {s.Name}");
            s.PrintMarks();
        }
    }

    #endregion
    #region Constructors

    public MultiSudoku(MultiSudokuProxy proxy, SymbolSet symbols, string name)
    {
        Symbols = symbols;
        Name = name;
        _cells = new Cell[proxy.AllCells.Count()];
        _partitions = new Partition[proxy.AllPartitions.Count()];
        _sudokus = new Sudoku[proxy.Sudokus.Count];
        _proxy = proxy;

        // Ids of all elements must be 0-based, consecutive and ascending by name
        var sudokuIds = proxy.GetIndexMap<Sudoku>();
        var partitionIds = proxy.GetIndexMap<Partition>();
        var cellIds = proxy.GetIndexMap<Cell>();

        Dictionary<string, Cell> addedCells = [];
        Dictionary<string, Partition> addedPartitions = [];

        foreach (SudokuProxy sudoku in proxy.Sudokus)
        {
            var sudokuPartitions = new List<Partition>();
            foreach (PartitionProxy partition in sudoku.Partitions)
            {
                // Add partition to Sudoku
                if (addedPartitions.TryGetValue(partition.Name, out Partition? part))
                {
                    sudokuPartitions.Add(part);
                }
                // Create a new partition if none with the given name exists
                else
                {
                    var partitionCells = new List<Cell>();
                    foreach (CellProxy cell in partition.Cells)
                    {
                        // Add cell to partition
                        if (addedCells.TryGetValue(cell.Name, out Cell? cl))
                        {
                            partitionCells.Add(cl);
                        }
                        // create a new cell if none with the given name exists
                        else
                        {
                            var newCell = new Cell(cellIds[cell.Name], symbols, cell.Name);
                            addedCells[cell.Name] = newCell;
                            _cells[newCell.Id] = newCell;
                            partitionCells.Add(newCell);
                        }
                    }
                    var newPartition = new Partition(partitionIds[partition.Name], 
                                            partition.Type, partitionCells, symbols, partition.Name);
                    addedPartitions[partition.Name] = newPartition;
                    _partitions[newPartition.Id] = newPartition;
                    sudokuPartitions.Add(newPartition);
                }
            }
            // create the new Sudoku
            var newSudoku = new Sudoku(sudoku.BlockSize, sudokuPartitions, symbols, sudokuIds[sudoku.Name], sudoku.Name);

            // TODO: make sure that every cell and every partition contains references to all Sudokus
            // Does not work currently, cells/partitions in the overlapping area only contain a reference
            // to a single Sudoku, not two.

            _sudokus[newSudoku.Id] = newSudoku;
        }
    }

    /// <summary>
    /// Constructs a MultiSudoku from a set of individual Sudokus. 
    /// Does not copy the Sudokus, references them
    /// </summary>
    /// <param name="sudokus"></param>
    public MultiSudoku(IEnumerable<Sudoku> sudokus, string name)
    {
        Symbols = sudokus.First().Symbols;
        Name = name;
        _sudokus = sudokus.ToArray();
        _partitions = sudokus.SelectMany(s => s.AllPartitions).Distinct().ToArray();
        _cells = _partitions.SelectMany(p => p).Distinct().ToArray();
    }

    /// <summary>
    /// Copy constructor. Copies the structure and the values of the cells, but not 
    /// the marks. These are simply set automatically while setting the cell values
    /// </summary>
    /// <param name="other"></param>
    public MultiSudoku(MultiSudoku other, string name) : this(other.Proxy, other.Symbols, name)
    {
        for (int cellIdx = 0; cellIdx < other.Cells.Count; cellIdx++)
            Cells[cellIdx].Value = other.Cells[cellIdx].Value;
    }

    /// <summary>
    /// Constructor to initialize a MultiSudoku from a string representation of the cell values, 
    /// e.g. previously created with AsString()
    /// </summary>
    public MultiSudoku(MultiSudokuProxy proxy, SymbolSet symbols, string data, string name) : this(proxy, symbols, name)
    {
        if (data.Length != Cells.Count)
            throw new ArgumentException("Invalid data length");

        for (int cellIdx = 0; cellIdx < Cells.Count; cellIdx++)
        {
            var symbol = symbols[data[cellIdx]];
            if (!symbol.IsNone)
                Cells[cellIdx].Value = symbol;
        }
    }

    #endregion
    #region Private and Proctected methods

    /// <summary>
    /// Creates a proxy object from the instance
    /// </summary>
    protected MultiSudokuProxy CreateProxy()
    {
        var sudokuProxies = new SudokuProxy[_sudokus.Length];
        var partProxies= new PartitionProxy[_partitions.Length];
        var cellProxies = new CellProxy[_cells.Length];

        foreach (var sudoku in _sudokus)
        {
            var partitions = new List<PartitionProxy>();
            foreach (var partition in sudoku.AllPartitions)
            {
                var cells = new List<CellProxy>();
                foreach (var cell in partition)
                {
                    if (cellProxies[cell.Id] is null)
                        cellProxies[cell.Id] = new CellProxy(cell.Name);
                    cells.Add(cellProxies[cell.Id]);
                }
                if (partProxies[partition.Id] is null)
                    partProxies[partition.Id] = new PartitionProxy(partition.Name, partition.Type, cells);
                partitions.Add(partProxies[partition.Id]);
            }

            var sudokuProxy = new SudokuProxy(sudoku.Name, sudoku.BlockSize, partitions);

            // recover each cell's position within its own grid from the row/column partitions it
            // belongs to, so a regenerated proxy is not layout-blind
            foreach (var cell in sudoku.Cells)
            {
                var (rowIdx, colIdx) = sudoku.GetRCIndex(cell);
                sudokuProxy.Topology[cellProxies[cell.Id]] = new RowCol(rowIdx, colIdx);
            }

            sudokuProxies[sudoku.Id] = sudokuProxy;
        }

        var proxy = new MultiSudokuProxy(sudokuProxies);

        // Where the grids sit relative to each other is geometry the ProxyBuilder knows and a bare
        // MultiSudoku does not. For a single grid there is only one possible answer; for several,
        // the regenerated proxy is left without a layout rather than given a wrong one.
        if (sudokuProxies.Length == 1)
            proxy.SetOrigin(sudokuProxies[0], new RowCol(0, 0));

        return proxy;
    }

    #endregion
    #region Interface implementations

    public IMultiSudokuState GetState() => new State(this);

    public void RestoreState(IMultiSudokuState state)
    {
        foreach (var sudoku in _sudokus)
        {
            sudoku.RestoreState(state[sudoku.Id]);
        }
    }

    public void Invalidate()
    {
        foreach (var sudoku in _sudokus)
            sudoku.Invalidate();
    }

    public IEnumerator<Sudoku> GetEnumerator() => _sudokus.ToList().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    #endregion
}
