namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// If in two rows (columns), a candidate only exists in the same two columns (rows), 
/// then all identical candidates in these columns (rows) can be cleared
/// https://www.ahr-sudoku.de/solving.php/technic/X-Wing
/// </summary>
public class XWingStrategy() : 
    NFishStrategy(n: 2, "X-Wing", SolverStrategyLevel.Advanced, 140, true) { }
