namespace SudokuLib.Interfaces;

public interface IMultiSolver
{
    /// <summary>
    /// Number of iterations done during last Solve call
    /// </summary>
    public ulong IterationCount { get; }

    /// <summary>
    /// Tries to solve the given Sudoku. Will stop at the given 
    /// maximum number of solutions and returns the number of found.
    /// A proper Sudoku has has exactly one solution and Solve will
    /// return 1 in this case.
    /// solutions
    /// <param name="multiSudoku"></param>
    /// <param name="maxSolutions">when to abort backtracking</param>
    /// <returns></returns>
    public int Solve(MultiSudoku multiSudoku, int maxSolutions = 2);
}
