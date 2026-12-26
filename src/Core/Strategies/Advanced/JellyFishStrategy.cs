namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// If in 4 rows (columns), a candidate only exists in the same 4 columns (rows), 
/// then all identical candidates in these columns (rows) can be cleared
/// https://www.ahr-sudoku.de/solving.php/technic/Jellyfish
/// </summary>
public class JellyFishStrategy() :
    NFishStrategy(n: 4, "Jellyfish", SolverStrategyLevel.Advanced, 160, true) { }
