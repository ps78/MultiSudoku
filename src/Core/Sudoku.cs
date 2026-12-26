using System.Data;
using System.Text;

namespace SudokuLib;

/// <summary>
/// Allows storing and passing mutable state of a PencilMarks instance
/// </summary>
public interface ISudokuState { }

public class Sudoku : IInvalidatable, INamed
{
    #region SudokuState class

    /// <summary>
    /// Allows saving the state of a Partition instance
    /// Accessible from outside only by IPartitionState
    /// </summary>
    private class State : ISudokuState
    {
        public SolutionState SolutionState;
        public bool SudokuValidState;
        public ICellState[] Cells;
        public IPartitionState[] Partitions;
        public State(Sudoku s)
        {
            SolutionState = s._solutionState;
            SudokuValidState = s._valid;
            Cells = new ICellState[s.Cells.Length];
            for (int i = 0; i < Cells.Length; i++)
                Cells[i] = s.Cells[i].GetState();
            Partitions = new IPartitionState[s.PartitionCount];
            int j = 0;
            foreach (var part in s.AllPartitions)
                Partitions[j++] = part.GetState();
        }
        public override string ToString()
        {
            var sb = new StringBuilder();
            foreach (var cell in Cells)
                sb.Append(cell.ToString());
                
            return sb.ToString();
        }
    }

    #endregion
    #region Fields

    /// <summary>
    /// Number of rows / cols / symbols
    /// </summary>
    public int Size { get; init; }

    /// <summary>
    /// Dimensions of a block of the Sudoku
    /// </summary>
    public RowCol BlockSize { get; init; }

    /// <summary>
    /// The cells of the Sudoku, access by linear index (row-by-row, left to right, top-down)
    /// </summary>
    public Cell[] Cells { get; init; }

    /// <summary>
    /// Row partitions
    /// </summary>
    public Partition[] Rows { get; init; }

    /// <summary>
    /// Column partitions
    /// </summary>
    public Partition[] Cols { get; init; }

    /// <summary>
    /// Block partitions
    /// </summary>
    public Partition[] Blocks { get; init; }

    /// <summary>
    /// The SymbolSet of the Sudoku
    /// </summary>
    public SymbolSet Symbols { get; init; }
    
    /// <summary>
    /// If true, the _state variables are up to date
    /// </summary>
    private bool _valid = false;

    /// <summary>
    /// Accessible through the public property
    /// </summary>
    private SolutionState _solutionState = SolutionState.Unkown;

    /// <summary>
    /// Intersections of all partitions. 
    /// </summary>
    public readonly Intersection[] Intersections;

    /// <summary>
    /// Collection of cells that will be printed yellow using Print() and PrintMarks()
    /// Can be set arbitrarily
    /// </summary>
    public HashSet<CellSymbolGroup> HighlightYellow { get; } = [];

    /// <summary>
    /// Collection of cells that will be printed green using Print() and PrintMarks()
    /// Can be set arbitrarily
    /// </summary>
    public HashSet<CellSymbolGroup> HighlightGreen { get; } = [];

    #endregion
    #region Constructors

    public Sudoku(SudokuProxy proxy, SymbolSet? symbols = null, int id = 0)
    {
        (Id, Name, BlockSize, Size, Symbols) = InitProperties(id, proxy.Name, proxy.BlockSize, symbols);

        (Cells, Rows, Cols, Blocks, Intersections) = FromProxy(proxy, Symbols);

        AllPartitions.ToList().ForEach(part => part.AttachTo(this));

        CheckConsistency();
    }

    public Sudoku(RowCol blockSize, IEnumerable<Partition> partitions, 
                  SymbolSet? symbols = null, int id = 0, string name = "")
    {
        (Id, Name, BlockSize, Size, Symbols) = InitProperties(id, name, blockSize, symbols);

        Cells = partitions.SelectMany(p => p).Distinct().ToArray();
        Rows = partitions.Where(p => p.Type == PartitionType.Row).ToArray();
        Cols = partitions.Where(p => p.Type == PartitionType.Column).ToArray();
        Blocks = partitions.Where(p => p.Type == PartitionType.Block).ToArray();
        Intersections = BuildIntersections(AllPartitions);
        
        AllPartitions.ToList().ForEach(part => part.AttachTo(this));

        CheckConsistency();
    }

    public Sudoku(RowCol blockSize, SymbolSet? symbols = null, int id = 0, string name = "")
            : this(ProxyBuilder.BuildStandardSudoku(blockSize, name), symbols) 
    { 
        Id = id; 
    }

    public Sudoku(RowCol blockSize, string rowData, SymbolSet? symbols = null, int id = 0, string name = "")
        : this(ProxyBuilder.BuildStandardSudoku(blockSize, name), symbols)
    {
        Id = id;
        Assign(rowData);
    }

    /// <summary>
    /// Copy constructor. Name and Id can optionally be changed, if omitted, 
    /// the same name and id like in other are used
    /// </summary>
    public Sudoku(Sudoku other, int id = -1, string name = "")
    {
        Id = id == -1 ? other.Id : id;
        Name = string.IsNullOrEmpty(name) ? other.Name : name;
        BlockSize = other.BlockSize;
        Size = BlockSize.Product;
        Symbols = other.Symbols;

        (Cells, Rows, Cols, Blocks, Intersections) = FromProxy(ProxyBuilder.BuildStandardSudoku(BlockSize), Symbols);

        AllPartitions.ToList().ForEach(part => part.AttachTo(this));

        CheckConsistency();

        RestoreState(other.GetState());
    }

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Unique Id of the Sudoku (relevant if it is part of a MultiSudoku)
    /// </summary>
    public readonly int Id;

    /// <summary>
    /// Unique name of the Sudoku (relevant if it is part of a MultiSudoku)
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Returns a union of all Row, Column and Block partitions
    /// </summary>
    public IEnumerable<Partition> AllPartitions => Rows.Concat(Cols).Concat(Blocks);

    /// <summary>
    /// Total number of partitions. Faster than calling AllPartitions.Count()
    /// </summary>
    public int PartitionCount => Rows.Length + Cols.Length + Blocks.Length;

    /// <summary>
    /// The aggregated state of the Sudoku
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

    /// <summary>
    /// Allows accessing the symbol of a cell of the Sudoku by row/col coordinate
    /// </summary>
    public Symbol this[int row, int col]
    {
        get => Rows[row][col].Value;
        set => Rows[row][col].Value = value;
    }

    /// <summary>
    /// Allows accessing the symbol of a cell of the Sudoku by row/col coordinate
    /// </summary>
    public Symbol this[RowCol rc]
    {
        get => Rows[rc.Row][rc.Col].Value;
        set => Rows[rc.Row][rc.Col].Value = value;
    }

    public MultiSudoku AsMultiSudoku() => new([this], Name);

    /// <summary>
    /// Allows accessing a cell of the Sudoku by row/col coordinate
    /// </summary>    
    public Cell Cell(int row, int col) => Rows[row][col];

    /// <summary>
    /// Returns the row, column, block index of a given cell
    /// </summary>
    public (int rowIdx, int colIdx, int blockIdx) GetFullIndex(Cell cell)
    {
        var rowIdx = Array.FindIndex(Rows, (p) => p == cell.Row(this));
        var colIdx = Array.FindIndex(Cols, (p) => p == cell.Col(this));
        var blockIdx = Array.FindIndex(Blocks, (p) => p == cell.Block(this));
        return (rowIdx, colIdx, blockIdx);
    }

    /// <summary>
    /// Returns the row, column index of a given cell
    /// </summary>
    public (int rowIdx, int colIdx) GetRCIndex(Cell cell)
    {
        var rowIdx = Array.FindIndex(Rows, (p) => p == cell.Row(this));
        var colIdx = Array.FindIndex(Cols, (p) => p == cell.Col(this));
        return (rowIdx, colIdx);
    }

    /// <summary>
    /// Returns all cells that are not solved yet
    /// </summary>
    public List<Cell> EmptyCells => Cells.Where(c => c.Empty).ToList();

    /// <summary>
    /// Returns all cells that have a value
    /// </summary>
    public List<Cell> FilledCells => Cells.Where(c => !c.Empty).ToList();

    /// <summary>
    /// Returns the cell values of the Sudoku as one concatenated string
    /// This can be used to instantiate a new Sudoku.
    /// Blanks are shown as '0' by default
    /// </summary>
    /// <returns></returns>
    public string AsString(char? overrideBlankChar = null)
    {
        var sb = new StringBuilder(this.Cells.Length);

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
    /// Returns all partitions of the given type(s)
    /// </summary>
    public IEnumerable<Partition> GetPartitions(PartitionType pt) 
        => AllPartitions.Where(p => (p.Type & pt) != 0);

    /// <summary>
    /// Assigns the values from a series of strings to the Sudoku
    /// 
    /// The content can either be just the cell values, or the cell values with PencilMarks:
    /// 
    /// Values only, where blank or 0 means no value:
    /// "123040907"
    /// "540006091" ..
    /// 
    /// If pencial marks are provided, the columns must be separated by '|'. Each
    /// entry then consists of the cell value followed by the pencil marks. E.g. for a 
    /// row with 9 cells:
    /// "087|3|0142|7|9|1|04786|0214|2"
    /// 
    /// </summary>
    /// <param name="rows">Strings representing the values with or without pencil marks
    /// for each row of the Sudoku</param>
    /// <exception cref="ArgumentException"></exception>
    public Sudoku Assign(IEnumerable<string> rows)
    {
        char separator = '|';

        if (rows.Count() != Size)
            throw new ArgumentException("Wrong number of rows");

        // first we reset all pencil marks
        foreach (var cell in Cells)
            cell.PencilMarks.SetAll();

        // assign values row by row
        int rowIdx = 0;
        foreach (var row in rows)
        {
            // set cell values and pencil marks
            if (row.Contains(separator))
            {
                if (row.Count(ch => ch == separator) != Size - 1)
                    throw new ArgumentException("Wrong number of columns");

                int colIdx = 0;
                foreach (var c in row.Split(separator))
                {
                    var cell = Rows[rowIdx][colIdx++];
                    if (Symbols.IsNone(c[0]))
                    {
                        cell.PencilMarks.ClearAllBut(c.Skip(1).Select(ch => Symbols[ch]));
                        cell.Value = Symbols.None;
                    }
                    else
                        cell.Value = Symbols[c[0]];
                }
            }
            // only set cell values
            else
            {
                if (row.Length != Size)
                    throw new ArgumentException("Wrong number of columns");

                int colIdx = 0;
                foreach (var c in row)
                    this[rowIdx, colIdx++] = Symbols[c];
            }
            rowIdx++;
        }
        return this;
    }

    /// <summary>
    /// Assign the values of a string given as concatenated rows to the Sudoku
    /// </summary>
    public Sudoku Assign(string values)
    {
        if (values.Length != Cells.Length)
            throw new ArgumentException($"The string must have the length {Cells.Length}");

        var rows = Enumerable.Range(0, Size).Select(selector: i => values.Substring(i * Size, Size)).ToArray();
        return Assign(rows);
    }

    /// <summary>
    /// Resets all pencil marks to their state based solely on 
    /// the currently set cell values
    /// </summary>
    public void ResetAllPencilMarks()
    {        
        foreach (var cell in Cells)
        {
            // for empty cells, check all cells with a value in all partition of the cell
            if (cell.Empty)
            {
                var allValues = cell.Partitions.SelectMany(p => p.FilledCells).Select(c => c.Value).Distinct().ToArray();
                cell.PencilMarks.SetAll();
                cell.PencilMarks.Clear(allValues);
            }
            // if the cell has a value, clear all pencil marks
            else
            {
                cell.PencilMarks.ClearAll();
            }
        }
    }

    /// <summary>
    /// Returns true of the Sudoku is identical to other in terms of values and pencil marks
    /// </summary>
    /// <param name="other"></param>
    /// <returns></returns>
    public bool ContentEquals(Sudoku? other)
    {
        if (other == null) return false;

        if (other.Size != Size || !other.BlockSize.Equals(BlockSize)) return false;

        if (!other.Symbols.Equals(Symbols)) return false;

        for (int i = 0; i < Cells.Length; i++)
        {
            if (other.Cells[i].Value != Cells[i].Value) return false;

            if (!other.Cells[i].PencilMarks.ContentEquals(Cells[i].PencilMarks)) return false;
        }

        return true;
    }

    /// <summary>
    /// Prints the Sudoku to the Console
    /// </summary>
    public void Print(IEnumerable<CellSymbolGroup>? highlightRed = null)
    {
        HashSet<Cell> highlightRedCell = highlightRed == null ? [] : highlightRed.Select(x => x.Cell).ToHashSet();
        HashSet<Cell> highlightYellowCell = HighlightYellow.Select(x => x.Cell).ToHashSet();
        HashSet<Cell> highlightGreenCell = HighlightGreen.Select(x => x.Cell).ToHashSet();

        var blockHLine = new string('─', 3 * BlockSize.Col);

        Console.WriteLine('┌' + string.Concat(Enumerable.Repeat(blockHLine + '┬', Size / BlockSize.Col - 1)) + blockHLine + '┐');

        for (int row = 0; row < Size; row++)
        {
            Console.Write('│');
            for (int col = 0; col < Size; col++)
            {
                if (highlightRedCell.Contains(Cell(row, col)))
                    Console.ForegroundColor = ConsoleColor.Red;
                else if (highlightYellowCell.Contains(Cell(row, col)))
                    Console.ForegroundColor = ConsoleColor.Yellow;
                else if (highlightGreenCell.Contains(Cell(row, col)))
                    Console.ForegroundColor = ConsoleColor.Green;

                char symb = this[row, col].IsNone ? '·' : Symbols[this[row, col]];

                Console.Write($" {symb} ");
                Console.ResetColor();
                if ((col + 1) % BlockSize.Col == 0)
                    Console.Write('│');
            }
            Console.WriteLine();

            if ((row + 1) % BlockSize.Row == 0 && row < Size - 1)
                Console.WriteLine('├' + string.Concat(Enumerable.Repeat(blockHLine + '┼', Size / BlockSize.Col - 1)) + blockHLine + '┤');
        }

        Console.WriteLine('└' + string.Concat(Enumerable.Repeat(blockHLine + '┴', Size / BlockSize.Col - 1)) + blockHLine + '┘');
    }
    
    public void PrintMarks(IEnumerable<CellSymbolGroup>? highlightRed = null)
    {
        Dictionary<Cell, CellSymbolGroup> highlightRedCell = highlightRed == null ? [] : ToDictionary(highlightRed);
        Dictionary<Cell, CellSymbolGroup> highlightYellowCell = ToDictionary(HighlightYellow);
        Dictionary<Cell, CellSymbolGroup> highlightGreenCell = ToDictionary(HighlightGreen);

        var blockHLine = new string('─', (3 + Symbols.Count) * BlockSize.Col);

        Console.WriteLine('┌' + string.Concat(Enumerable.Repeat(blockHLine + '┬', Size / BlockSize.Col - 1)) + blockHLine + '┐');
        for (int row = 0; row < Size; row++)
        {
            Console.Write('│');
            for (int col = 0; col < Size; col++)
            {
                var cell = Cell(row, col);
                var cellColor = Console.ForegroundColor;

                if (highlightRedCell.TryGetValue(cell, out CellSymbolGroup valueR))
                    cellColor = ConsoleColor.Red;
                else if (highlightYellowCell.TryGetValue(cell, out CellSymbolGroup valueY))
                    cellColor = ConsoleColor.Yellow;
                else if (highlightGreenCell.TryGetValue(cell, out CellSymbolGroup valueG))
                    cellColor = ConsoleColor.Green;

                Console.ForegroundColor = cellColor;
                Console.Write($"[{cell.Value}]");
                Console.ResetColor();

                foreach (var symbol in Symbols)
                {
                    bool isHighlight = false;

                    var symbolColor = Console.ForegroundColor;
                    if (highlightRedCell.TryGetValue(cell, out valueR) && valueR.Contains(symbol))
                    {
                        symbolColor = ConsoleColor.Red;
                        isHighlight = true;
                    }
                    else if (highlightYellowCell.TryGetValue(cell, out CellSymbolGroup valueY) && valueY.Contains(symbol))
                    {
                        symbolColor = ConsoleColor.Yellow;
                        isHighlight = true;
                    }
                    else if (highlightGreenCell.TryGetValue(cell, out CellSymbolGroup valueG) && valueG.Contains(symbol))
                    {
                        symbolColor = ConsoleColor.Green;
                        isHighlight = true;
                    }

                    if (isHighlight)
                    {
                        Console.ForegroundColor = symbolColor;
                        Console.Write(symbol);
                        Console.ResetColor();
                    }
                    else
                    {
                        Console.Write(cell[symbol] ? symbol : '·');
                    }
                }
                if ((col + 1) % BlockSize.Col == 0)
                    Console.Write('│');
            }
            Console.WriteLine();
            if ((row + 1) % BlockSize.Row == 0 && row < Size - 1)
                Console.WriteLine('├' + string.Concat(Enumerable.Repeat(blockHLine + '┼', Size / BlockSize.Col - 1)) + blockHLine + '┤');
        }
        Console.WriteLine('└' + string.Concat(Enumerable.Repeat(blockHLine + '┴', Size / BlockSize.Col - 1)) + blockHLine + '┘');
    }

    public override string ToString()
    {
        var sb = new StringBuilder();
        foreach (var row in Rows)
        { 
            foreach (var cell in row)
            {
                sb.Append(cell.Value.ToString().Replace(" ", "."));
            }
            sb.AppendLine("\n");
        }
        return sb.ToString();
    }

    /// <summary>
    /// For Debugging. TODO: remove 
    /// </summary>
    /// <param name="other"></param>
    public void FindDifference(Sudoku other)
    {
        Console.WriteLine("<< Start Comparison");

        if (SolutionState != other.SolutionState)
            Console.WriteLine("Found different Sudoku solution state");

        for (int r = 0; r < Rows.Length; r++)
            for (int c = 0; c < Cols.Length; c++)
            {
                if (this[r,c].Value !=  other[r,c].Value)
                    Console.WriteLine($"Found different cell value at ({r},{c})");
                for (int p = 1; p <= Symbols.Count; p++)
                    if (this.Cell(r, c).PencilMarks[p] != other.Cell(r, c).PencilMarks[p])
                        Console.WriteLine($"Found different pencil mark {p} at ({r},{c})");
            }

        var comparePartitions = Rows.Zip(other.Rows).Union(Cols.Zip(other.Cols)).Union(Blocks.Zip(other.Blocks)).ToArray();
        foreach ( (var part1, var part2) in comparePartitions)
        {
            if (part1.SolutionState != part2.SolutionState)
                Console.WriteLine("Found different partition Solution state");

            var cellBySym1 = part1.GetCellsBySymbol();
            var cellBySym2 = part2.GetCellsBySymbol();
            if (cellBySym1.Length != cellBySym2.Length)
                Console.WriteLine("Fatal structural difference");
            else
            {
                for (int i = 0; i < cellBySym1.Length; i++)
                {
                    if (cellBySym1[i].Symbol != cellBySym2[i].Symbol)
                        Console.WriteLine($"Different symbol parition candidate count of partition {part1}");
                    if (cellBySym1[i].Cells.Count != cellBySym2[i].Cells.Count)
                        Console.WriteLine($"Different cell count in parition {part1} for symbol {cellBySym1[i].Symbol}");
                }
            }
        }

        Console.WriteLine("Finished Comparison >>");
    }

    #endregion
    #region Interface implementation

    public ISudokuState GetState() => new State(this);

    public void RestoreState(ISudokuState state)
    {
        if (state is not State s)
            throw new InvalidOperationException("Invalid state type");

        _solutionState = s.SolutionState;
        for (int i = 0; i < Cells.Length; i++)
            Cells[i].RestoreState(s.Cells[i]);
        int j = 0;
        foreach (var part in AllPartitions)
            part.RestoreState(s.Partitions[j++]);
        _valid = s.SudokuValidState;
    }

    /// <summary>
    /// Marks the object as invalidated, i.e. the next access to any
    /// field that needs calculation will trigger it (like State)
    /// </summary>
    public void Invalidate()
    {
        if (_valid)
            _valid = false;
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// Updates all fields that need to be updated if the 
    /// Sudoku is in _valid=false state
    /// </summary>
    private void Update()
    {
        int countOpen = 0;
        bool isInvalidState = false;
        foreach (var part in AllPartitions)
            if (part.SolutionState == SolutionState.Invalid)
            {
                isInvalidState = true;
                break;
            }
            else if (part.SolutionState == SolutionState.Open)
                countOpen++;

        // NOTE: the state must be derived from the partitions alone. Testing the previous
        // value of _solutionState here would make an Invalid state permanent, i.e. the
        // Sudoku would never recover once a conflict has been removed again
        if (isInvalidState)
            _solutionState = SolutionState.Invalid;
        else
            _solutionState = countOpen > 0 ? SolutionState.Open : SolutionState.Solved;

        _valid = true;
    }

    /// <summary>
    /// Used by constructors to normalize parameters
    /// </summary>
    protected static (int id, string name, RowCol blockSize, int size, SymbolSet symbols) 
        InitProperties(int id, string name, RowCol blockSize, SymbolSet? symbols)
    {
        return (
            id,
            name,
            blockSize,
            blockSize.Product,
            symbols ?? new SymbolSet(blockSize.Product)
        );
    }

    /// <summary>
    /// Generates the cell, partition and intersection arrays from a given proxy object
    /// Used in the constructors
    /// </summary>
    protected static (Cell[] cells, Partition[] rows, Partition[] cols, Partition[] blocks, Intersection[] intersections) 
        FromProxy(SudokuProxy proxy, SymbolSet symbols)
    {
        int cellId = 0;
        int partitionId = 0;

        // create dictionaries to store cells and partitions
        var cells = new Dictionary<string, Cell>();
        var partitions = new List<Partition>();
        foreach (PartitionProxy partition in proxy.Partitions)
        {
            // Add partition to Sudoku
            var partitionCells = new List<Cell>();
            foreach (CellProxy cell in partition.Cells)
            {
                // Add cell to partition
                if (cells.TryGetValue(cell.Name, out var existingCell))
                {
                    partitionCells.Add(existingCell);
                }
                // create a new cell if none with the given name exists
                else
                {
                    var newCell = new Cell(cellId++, symbols, cell.Name);
                    cells[cell.Name] = newCell;
                    partitionCells.Add(newCell);
                }
            }
            partitions.Add(new Partition(partitionId++, partition.Type, partitionCells, symbols, partition.Name));
        }        
        var rows = partitions.Where(p => p.Type == PartitionType.Row).ToArray();
        var cols = partitions.Where(p => p.Type == PartitionType.Column).ToArray();
        var blocks = partitions.Where(p => p.Type == PartitionType.Block).ToArray();
        var intersections = BuildIntersections(partitions);

        return (cells.Values.ToArray(), rows, cols, blocks, intersections);
    }

    /// <summary>
    /// For each cell of the Sudoku, returns the symbols set in the cell
    /// </summary>
    /// <param name="cellSymbols"></param>
    /// <returns></returns>
    protected static Dictionary<Cell, CellSymbolGroup> ToDictionary(IEnumerable<CellSymbolGroup> cellSymbols)
    {
        var result = cellSymbols.Select(x => x.Cell)
                              .Distinct()
                              .Select(c => (c, new List<Symbol>()))
                              .ToDictionary();

        foreach (var item in cellSymbols)
            result[item.Cell].AddRange(item.Symbols);

        return result.Select(x => (x.Key, new CellSymbolGroup(x.Key, x.Value.Distinct()))).ToDictionary();
    }

    /// <summary>
    /// Creates all non-empty intersection objects from the given partitions
    /// </summary>
    protected static Intersection[] BuildIntersections(IEnumerable<Partition> partitions)
    {
        List<Intersection> isec = [];
        Partition[] allParts = partitions.ToArray();
        for (int i = 0; i < allParts.Length; i++)
            for (int j = i + 1; j < allParts.Length; j++)
                if (allParts[i].Intersect(allParts[j]).Any())
                    isec.Add(new Intersection(allParts[i], allParts[j]));
        return [.. isec];
    }

    /// <summary>
    /// Runs a series of structural consistency checks and throws ArgumentExceptions if anything
    /// is not consistent.
    /// This method is called in the constructors or whenever the structure of the Sudoku
    /// </summary>
    /// <exception cref="ArgumentException"></exception>
    protected void CheckConsistency()
    {
        // 1. Check if the number of cells in each partition matches the number of symbols
        foreach (var part in AllPartitions)
            if (part.Count != Symbols.Count)
                throw new ArgumentException($"Partition {part.Name} has different number of cells ({part.Count}) and symbols ({Symbols.Count}");

        // 2. Check that partitions have unique names
        if (AllPartitions.Count() != AllPartitions.Select(p => p.Name).Distinct().Count())
            throw new ArgumentException("Partition names must be unique");

        // 3. Check that cells have unique names
        if (Cells.Length != Cells.Select(c => c.Name).Distinct().Count())
            throw new ArgumentException("Cell names must be unique");
    }

    #endregion
}