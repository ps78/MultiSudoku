namespace SudokuLib.Interfaces;

public enum SolverStrategyLevel
{
    Undefined = 0,
    Beginner,
    Intermediate,
    Advanced,
    Expert,
    Machine
}

/// <summary>
/// Classification of strategies
/// </summary>
public enum StrategyType
{
    Undefined,

    /// <summary>
    /// Strategy aims at discovering a cell value
    /// </summary>
    Cell,

    /// <summary>
    /// Strategy aims at clearing pencil marks
    /// </summary>
    PencilMark
}

public interface ISolverStrategy
{
    public string Name { get; }
    
    public StrategyType Type { get; }

    public SolverStrategyLevel Level { get; }

    /// <summary>
    /// Defines the order within a difficulty level to chose the strategy
    /// Lower numbers will be applied first
    /// </summary>
    public int Priority { get; }

    /// <summary>
    /// If true, the algorithm aborts after applying a single iteration
    /// </summary>
    public bool OnlyOneIteration { get; }

    /// <summary>
    /// If true, the strategy must only be used for puzzles with a
    /// unique solution (which is the case for every proper Sudoku)
    /// </summary>
    public bool RequiresUniqueSolution { get; }

    /// <summary>
    /// Applies the strategy and returns the cells and pencil marks
    /// that have been updated.
    /// If onlyOneIteration is true, the strategy shall be applied only
    /// for one update (which could contain multiple cells)
    /// </summary>
    public IEnumerable<CellSymbolGroup> Apply(MultiSudoku sudoku);
}
