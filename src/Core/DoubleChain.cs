using System.Collections;
using System.Data;
using System.Text;

namespace SudokuLib;

/// <summary>
/// A DoubleChain is a set of chain links consisting of cells with exactly
/// two candidates, of which at least one is shared. The cells must also 
/// share a common partition.
/// The class is immutable.
/// The Equals comparison considers two chains identical regardless of the 
/// start/end link if they are closed and go through the same cells.
/// /// </summary>
public class DoubleChain : IEnumerable<Cell>, IEquatable<DoubleChain>
{
    #region Fields

    /// <summary>
    /// The cells of the chain. Can be an empty array
    /// </summary>
    private readonly Cell[] _cells;

    /// <summary>
    /// The symbols linking the cells of the cell. Can be an empty array
    /// _links[0] is the symbol linking _cells[0] to _cells[1]
    /// An open chain has one element less in _links than in _cells
    /// </summary>
    private readonly Symbol[] _links;

    #endregion
    #region Properties

    public static DoubleChain Empty => new();

    /// <summary>
    /// The cells of the chain
    /// </summary>
    public IReadOnlyList<Cell> Cells => _cells.AsReadOnly();

    /// <summary>
    /// The links between the cells
    /// </summary>
    public IReadOnlyList<Symbol> Links => _links.AsReadOnly();

    /// <summary>
    /// The first cell of the chain. Throws an InvalidOperationException
    /// if the chain is empty
    /// </summary>
    public Cell StartCell
    {
        get
        {
            if (_cells.Length > 0)
                return _cells[0];
            else
                throw new InvalidOperationException("Tried to access start cell of an empty chain");
        }
    }

    /// <summary>
    /// The last cell of the chain. Throws an InvalidOperationException
    /// if the chain is empty
    /// </summary>
    public Cell EndCell
    {
        get
        {
            if (_cells.Length > 0)
                return _cells[^1];
            else
                throw new InvalidOperationException("Tried to access end cell of an empty chain");
        }
    }

    /// <summary>
    /// A chain is closed if start and end cells are identical and there are
    /// at least 3 links
    /// </summary>
    public bool IsClosed => _cells.Length == _links.Length && _links.Length >= 3;

    /// <summary>
    /// Number of cells in the chain
    /// </summary>
    public int Length => _cells.Length;

    #endregion
    #region Public Methods

    /// <summary>
    /// Creates an empty chain
    /// </summary>
    public DoubleChain()
    {
        _cells = [];
        _links = [];
    }

    /// <summary>
    /// Copy constructor
    /// </summary>
    public DoubleChain(DoubleChain other)
    {
        _cells = [.. other._cells];
        _links = [.. other._links];
    }

    /// <summary>
    /// Creates a chain with a single cell
    /// </summary>
    public DoubleChain(Cell cell)
    {
        _cells = [cell];
        _links = [];
    }

    /// <summary>
    /// Constructor to create a chain from cells
    /// Throws an InvalidOperationExcption if this goes wrong
    /// </summary>
    /// <param name="cells"></param>
    public DoubleChain(IEnumerable<Cell> cells, Symbol preferLink = default)
    {
        if (Empty.TryAppend(cells, out DoubleChain chain, preferLink))
        {
            _cells = new Cell[chain._cells.Length];
            Array.Copy(chain._cells, _cells, chain._cells.Length);
            _links = new Symbol[chain._links.Length];
            Array.Copy(chain._links, _links, chain._links.Length);
        }
        else
            throw new InvalidOperationException("Cannot construct consistent chain from the given cells");
    }

    /// <summary>
    /// Returns the index of the given cell within the chain
    /// -1 if it doesn't exist in the chain
    /// </summary>
    public int GetIndex(Cell cell)
    {
        for (int i = 0; i < _cells.Length; i++)
            if (_cells[i] == cell)
                return i;
        return -1;
    }

    /// <summary>
    /// Checks if the chain contains cell
    /// </summary>
    public bool Contains(Cell cell) => GetIndex(cell) != -1;

    /// <summary>
    /// Return the incoming/outgoing links of cell within the chain
    /// For links that don't exist, Symbol.None is returned.
    /// If the cell is not in the chain (None,None) is returned.
    /// </summary>
    public (Symbol incoming, Symbol outgoing) GetLinks(Cell cell)
    {
        int cellIdx = GetIndex(cell);
        if (cellIdx == -1)
        {
            return (cell.Symbols.None, cell.Symbols.None);
        }
        else
        {
            if (IsClosed)
            {
                Symbol incoming = cellIdx == 0 ? _links[^1] : _links[cellIdx - 1];
                Symbol outgoing = _links[cellIdx];
                return (incoming, outgoing);
            }
            else
            {
                Symbol incoming = cellIdx > 0 ? _links[cellIdx - 1] : cell.Symbols.None;
                Symbol outgoing = cellIdx <= _links.Length - 1 ? _links[cellIdx] : cell.Symbols.None;
                return (incoming, outgoing);
            }
        }
    }

    /// <summary>
    /// Tries appending cell to the end of the chain and returns the new chain if 
    /// successful. If not success full, chain will be set to Empty.
    /// 
    /// If a cell is appended to a chain consisting of a single cell and both
    /// cells have the same two candidates, there are two ways to link the cells.
    /// In this case, the preferLink attribute should be set to select which of the
    /// two options shall be chosen. Otherwise it's smaller symbol.
    /// </summary>
    public bool TryAppend(Cell cell, out DoubleChain chain, Symbol preferLink = default)
    {
        chain = Empty;

        // cannot append anything to a closed chain and
        // cannot append the cell if it is already in the chain
        if (IsClosed || Contains(cell))
            return false;

        // A cell that does not share a partition with the end of the chain cannot follow it. Asked
        // here, ahead of the symbols, only because it is the test nearly every cell offered fails
        // and the cheapest one to make: it is the same test made further down.
        if (Length > 0 && !SharePartition(_cells[^1], cell))
            return false;

        // get the symbols set in the new cell. There must be exactly 2
        var cellSymbols = cell.PencilMarks.GetMarksSet();
        if (cellSymbols.Length != 2)
            return false;

        // no start cell defined yet, just create a single-cell chain
        if (Length == 0)
        {
            chain = new DoubleChain(cell);
            return true;
        }
        else
        {
            // the cells must share a partition
            if (!SharePartition(_cells[^1], cell))
                return false;

            var endCellSymbols = _cells[^1].PencilMarks.GetMarksSet();

            // the chain consists on only one value: in this case we
            // might need preferLink to decide which symbol to use as link
            if (Length == 1)
            {
                // the existing and new cell have the same symbols. Use preferLink to break the tie
                if (cellSymbols[0] == endCellSymbols[0] && cellSymbols[1] == endCellSymbols[1])
                {
                    if (preferLink == 0)
                        preferLink = cellSymbols[0];

                    if (cellSymbols[0] == preferLink || cellSymbols[1] == preferLink)
                    {
                        chain = new DoubleChain(cells: [.. _cells, cell], links: [preferLink]);
                        return true;
                    }
                    else
                        return false;
                }
                // the first symbol matches
                else if (cellSymbols[0] == endCellSymbols[0] || cellSymbols[0] == endCellSymbols[1])
                {
                    chain = new DoubleChain(cells: [_cells[0], cell], links: [cellSymbols[0]]);
                    return true;
                }
                // the second symbol matches
                else if (cellSymbols[1] == endCellSymbols[0] || cellSymbols[1] == endCellSymbols[1])
                {
                    chain = new DoubleChain(cells: [_cells[0], cell], links: [cellSymbols[1]]);
                    return true;
                }
                // no match -> abort
                else
                    return false;
            }
            // we have an open chain with at least 2 cells (and at least 1 link)
            else
            {
                // symbol to use for the new link:
                Symbol newLink = endCellSymbols[0] == _links[^1] ? endCellSymbols[1] : endCellSymbols[0];

                // the first symbol matches
                if (cellSymbols[0] == newLink || cellSymbols[1] == newLink)
                {
                    chain = new DoubleChain(cells: [.. _cells, cell], links: [.. _links, newLink]);
                    return true;
                }
                // no match -> abort
                else
                    return false;
            }
        }
    }

    /// <summary>
    /// Tries to append a series of cells.
    /// If successful, chain is the new chain. preferLink is only relevant if 
    /// the chain is initially empty and the first two cells have the same symbols
    /// </summary>
    public bool TryAppend(IEnumerable<Cell> cells, out DoubleChain chain, Symbol preferLink = default)
    {
        chain = Empty;
        DoubleChain ch = this;
        foreach (var cell in cells)
        {
            if (!ch.TryAppend(cell, out DoubleChain newChain, preferLink))
            {
                return false;
            }
            ch = newChain;
        }
        chain = ch;
        return true;
    }

    /// <summary>
    /// Tries to link the last with the first cell
    /// </summary>
    public bool TryClose(out DoubleChain chain)
    {
        chain = Empty;

        if (Length < 3 || IsClosed)
            return false;

        if (!SharePartition(_cells[0], _cells[^1]))
            return false;

        Symbol freeFirstSymbol = OtherSymbol(_cells[0], _links[0]);
        Symbol freeLastSymbol = OtherSymbol(_cells[^1], _links[^1]);
        if (freeFirstSymbol == freeLastSymbol)
        {
            chain = new DoubleChain(_cells, [.. _links, freeLastSymbol]);
            return true;
        }
        else
            return false;
    }

    /// <summary>
    /// Tries to close the chain by linking the last element to any of the others, 
    /// such that a chain with at least 3 cells + 3 links is created.
    /// Returns nothing if the chain is already closed
    /// </summary>
    public IEnumerable<DoubleChain> CreateClosedChains()
    {
        if (_cells.Length >= 3 && !IsClosed)
        {
            Symbol freeEndSymbol = OtherSymbol(_cells[^1], _links[^1]);
            for (int startCellIdx = 0; startCellIdx < _cells.Length - 2; startCellIdx++)
            {
                var startCell = _cells[startCellIdx];
                var (incoming, outgoing) = GetLinks(startCell);
                var freeStartSymbol = incoming.IsNone ? OtherSymbol(startCell, outgoing) : incoming;
                if (freeStartSymbol == freeEndSymbol && SharePartition(startCell, _cells[^1]))
                {
                    yield return new DoubleChain(_cells[startCellIdx..], _links[startCellIdx..].Append(freeEndSymbol));
                }
            }
        }
    }

    public override string ToString()
    {
        if (Length == 0)
            return "<Empty>";

        var sb = new StringBuilder();
        sb.Append('<');
        for (int i = 0; i < Length; i++)
        {
            sb.Append($"[{_cells[i].Name}]");
            if (i < _links.Length)
                sb.Append($"-{_links[i].Value}-");
        }
        if (IsClosed)
            sb.Append($"[{_cells[0].Name}]");

        sb.Append('>');
        return sb.ToString();
    }

    public IEnumerator<Cell> GetEnumerator() => (IEnumerator<Cell>)_cells.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _cells.GetEnumerator();

    public bool Equals(DoubleChain? other)
    {
        if (other is null || _cells.Length != other._cells.Length || other._links.Length != _links.Length)
            return false;

        // the chains need not start with the same cell (if they are closed) to 
        // be equal
        int offset = other.GetIndex(_cells[0]);
        if (offset == -1)
            return false;

        // first try to match chains 'forward', i.e. with cells in same order
        bool forwardMatch = true;

        // compare cells
        for (int i = 0; i < _cells.Length; i++)
            if (_cells[i] != other._cells[(i + offset) % _cells.Length])
            {
                forwardMatch = false;
                break;
            }

        // compare links
        if (forwardMatch)
            for (int i = 0; i < _links.Length; i++)
                if (_links[i] != other._links[(i + offset) % _links.Length])
                {
                    forwardMatch = false; break;
                }

        if (forwardMatch)
            return true;

        // test the same also in reverse
        bool reverseMatch = true;

        for (int i = 0; i < _cells.Length; i++)
            if (_cells[i] != other._cells[(offset - i + _cells.Length) % _cells.Length])
            {
                reverseMatch = false;
                break;
            }

        if (reverseMatch)
            for (int i = 0; i < _links.Length; i++)
                if (_links[i] != other._links[(offset - i - 1 + _links.Length) % _links.Length])
                {
                    reverseMatch = false;
                    break;
                }

        return reverseMatch;
    }

    public override bool Equals(object? obj) => obj is DoubleChain chain && Equals(chain);

    public static bool operator ==(DoubleChain left, DoubleChain right) => left.Equals(right);

    public static bool operator !=(DoubleChain left, DoubleChain right) => !left.Equals(right);

    public override int GetHashCode()
    {
        int code = 0;
        foreach (var cell in _cells)
            code ^= cell.GetHashCode();
        foreach (var symbol in _links)
            code ^= symbol.GetHashCode();
        return code;
    }

    #endregion
    #region Private Methods

    /// <summary>
    /// Creates a chain from the given cells and links
    /// NOTE: this does not check the consistency, hence the constructor is private
    /// </summary>
    private DoubleChain(IEnumerable<Cell> cells, IEnumerable<Symbol> links)
    {
        _cells = cells.ToArray();
        _links = links.ToArray();
        if (_links.Length < _cells.Length - 1 || _links.Length > _cells.Length)
            throw new ArgumentException("A chain must contain as many links like cells or exactly one less");
    }

    /// <summary>
    /// Returns the first pencil mark set in cell that is different to symbol
    /// </summary>
    /// <exception cref="InvalidOperationException">The cell has no other mark.</exception>
    private static Symbol OtherSymbol(Cell cell, Symbol symbol)
    {
        var marks = cell.PencilMarks.Marks;
        for (int i = 1; i < marks.Length; i++)
            if (marks[i] && cell.Symbols[i] != symbol)
                return cell.Symbols[i];

        throw new InvalidOperationException($"Cell {cell.Name} has no mark other than {symbol}.");
    }

    /// <summary>
    /// Checks if cell1 and cell2 share a common partition
    /// </summary>
    private static bool SharePartition(Cell cell1, Cell cell2)
    {
        // Sees, except that a cell shares its partitions with itself
        return cell1 == cell2 ? cell1.Partitions.Count > 0 : cell1.Sees(cell2);
    }

    #endregion
}
