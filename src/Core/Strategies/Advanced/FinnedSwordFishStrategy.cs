namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// Finned (and sashimi) swordfish: an <see cref="SwordFishStrategy"/> whose three base
/// lines carry a few extra candidates, all inside one block.
/// </summary>
public class FinnedSwordFishStrategy() :
    FinnedFishStrategy(n: 3, "Finned swordfish", SolverStrategyLevel.Advanced, 201) { }
