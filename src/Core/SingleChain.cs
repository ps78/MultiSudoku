using System.Collections;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace SudokuLib;

/// <summary>
/// Immutable class representing a chain of cells that have only two candidates 
/// each. All cells share one candidate
/// </summary>
public class SingleChain : IEquatable<SingleChain>, IEnumerable<Cell>
{
    #region Fields

    private readonly Cell[] _cells = [];

    public readonly Symbol SharedSymbol;

    #endregion
    #region Properties

    public static SingleChain Empty => new();

    public IReadOnlyList<Cell> Cells => _cells.AsReadOnly();

    public int Length => _cells.Length;

    #endregion
    #region Public Methods

    public SingleChain() { }

    /// <summary>
    /// Construct chain from cells and shared symbol.
    /// NOTE: no checks are done on the given cells. This constructor must only
    /// be called from within the class when it is verified that the cells and symbol
    /// represent a consistent chain of strong pairs.
    /// </summary>
    private SingleChain(Cell[] cells, Symbol sharedSymbol)
    {
        _cells = new Cell[cells.Length];
        Array.Copy(cells, _cells, cells.Length);
        SharedSymbol = sharedSymbol;
    }

    public bool Contains(Cell cell) => _cells.Contains(cell);

    public bool CanAppend(SingleSymbolCellPair strongPair) => TryAppend(strongPair, out _);

    public bool TryAppend(SingleSymbolCellPair strongPair, out SingleChain chain)
    {
        if (VerifyAppend(strongPair, out Cell[] cells))
        {
            chain = new SingleChain(cells, strongPair.Symbol);
            return true;
        }
        else
        {
            chain = Empty;
            return false;
        }
    }

    /// <summary>
    /// Checks if the given cell shares a partition with an even cell of the 
    /// chain and also an odd cell of the chain.
    /// </summary>
    public bool IsUnderExclusiveInfluence(Cell cell)
    {
        bool evenInfluence = false;
        bool oddInfluence = false;

        if (!cell.PencilMarks[SharedSymbol])
            return false;

        var cellPartitions = cell.Partitions.ToArray();

        for (int i = 0; i < _cells.Length; i += 2)
            if (cell != _cells[i] && _cells[i].Partitions.Intersect(cellPartitions).Any())
            {
                evenInfluence = true;
                break;
            }
        if (evenInfluence)
        {
            for (int i = 1; i < _cells.Length; i += 2)
                if (cell != _cells[i] && _cells[i].Partitions.Intersect(cellPartitions).Any())
                {
                    oddInfluence = true;
                    break;
                }
        }
        return evenInfluence && oddInfluence;
    }

    public override string ToString()
    {
        if (Length == 0)
            return "<Empty>";

        var sb = new StringBuilder();
        sb.Append($"<{SharedSymbol}:");
        for (int i = 0; i < Length; i++)
        {
            sb.Append($"[{_cells[i].Name}]");
            if (i < Length - 1)
                sb.Append('-');
        }
        
        sb.Append('>');
        return sb.ToString();
    }

    #endregion
    #region Private Methods

    /// <summary>
    /// Verifies if the given strong pair can be appended to the current chain
    /// Besides success/fail it also returns the full sequence of cells in case of 
    /// success (an empty array otherwise)
    /// </summary>
    private bool VerifyAppend(SingleSymbolCellPair strongPair, out Cell[] cells)
    {
        cells = [];

        // always succeed if chain is empty
        if (Length == 0)
        {
            cells = [strongPair.Cell1, strongPair.Cell2];
            return true;
        }
        // we don't allow chains of length 1
        else if (Length == 1)
        {
            return false;
        }
        // for a non-empty chain, an existing cell must match
        else
        {
            if (SharedSymbol != strongPair.Symbol)
                return false;

            if (Contains(strongPair.Cell1) && Contains(strongPair.Cell2))
                return false;

            Cell lastCell = _cells[^1];

            // if the current chain has a length of 2, we can also flip 
            // the existing 2 cells
            if (Length == 2)
            {
                Cell firstCell = _cells[0];

                if (firstCell == strongPair.Cell1)
                    cells = [lastCell, firstCell, strongPair.Cell2];
                else if (firstCell == strongPair.Cell2)
                    cells = [lastCell, firstCell, strongPair.Cell1];
                else if (lastCell == strongPair.Cell1)
                    cells = [firstCell, lastCell, strongPair.Cell2];
                else if (lastCell == strongPair.Cell2)
                    cells = [firstCell, lastCell, strongPair.Cell1];
                else
                    return false;

                return true;
            }
            // for chains longer than 2, the last existing cell must match
            else
            {
                if (lastCell == strongPair.Cell1)
                    cells = [.. _cells, strongPair.Cell2];
                else if (lastCell == strongPair.Cell2)
                    cells = [.. _cells, strongPair.Cell1];
                else
                    return false;

                return true;
            }
        }
    }

    #endregion
    #region Interface Implementation

    public bool Equals(SingleChain? other)
    {
        if (other is null) 
            return false;

        if (SharedSymbol != other.SharedSymbol || Length != other.Length)
            return false;

        // forward compairison
        bool forwardEquals = true;
        for (int i = 0; i < Length; i++)
            if (_cells[i] != other._cells[i])
            {
                forwardEquals = false;
                break;
            }

        // backward compairison
        if (!forwardEquals)
            for (int i = 0; i < Length; i++)
                if (_cells[i] != other._cells[Length - i - 1])
                    return false;

        return true;
    }

    public IEnumerator<Cell> GetEnumerator() => new CellEnumerator(_cells);

    IEnumerator IEnumerable.GetEnumerator() => _cells.GetEnumerator();

    public override bool Equals(object? obj) => obj is SingleChain ch && Equals(ch);

    public override int GetHashCode()
    {
        int code = SharedSymbol.GetHashCode();
        foreach (var cell in _cells) 
            code ^= cell.GetHashCode();
        return code;
    }

    #endregion
}
