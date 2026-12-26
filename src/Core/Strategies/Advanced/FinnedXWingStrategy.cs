namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// Finned (and sashimi) X-Wing: an <see cref="XWingStrategy"/> whose two base
/// lines carry a few extra candidates, all inside one block.
///
/// Scored 145. HoDoKu says 130 for a finned X-Wing and 150 for a sashimi one, and
/// <see cref="FinnedFishStrategy"/> finds both, so the honest value is somewhere between them.
/// Nearer the top of that range because HoDoKu's 130 puts a finned X-Wing *below* a plain one at
/// 140, which is hard to defend: the fin is extra work, not less. It was 200 for a while, which is
/// HoDoKu's score for the finned swordfish - both finned fish had been anchored to the same row.
/// </summary>
public class FinnedXWingStrategy() :
    FinnedFishStrategy(n: 2, "Finned X-Wing", SolverStrategyLevel.Advanced, 145) { }
