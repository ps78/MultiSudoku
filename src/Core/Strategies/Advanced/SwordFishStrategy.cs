namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// If in 3 rows (columns), a candidate only exists in the same 3 columns (rows), 
/// then all identical candidates in these columns (rows) can be cleared
/// https://www.ahr-sudoku.de/solving.php/technic/Swordfish
///
/// Scored 150, which is HoDoKu's own value and keeps the basic fish on their ladder:
/// X-Wing 140, swordfish 150, jellyfish 160. It was 141 for a while, as though it tied with the
/// X-Wing and needed nudging off it. It does not tie with anything.
/// </summary>
public class SwordFishStrategy() : 
    NFishStrategy(n: 3, "Swordfish", SolverStrategyLevel.Advanced, 150, true) { }