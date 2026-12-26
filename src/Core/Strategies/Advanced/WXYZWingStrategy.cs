namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// WXYZ-Wing: four cells holding four candidates in total, split into two almost locked sets
/// - a bi-value cell plus a three-cell set, or two pairs - that share a restricted common
/// candidate. It is the four-cell member of the wing family and follows directly from the
/// ALS-XZ rule; see <see cref="AlsXzStrategyBase"/> for the argument.
///
/// The three-cell wings are left to <see cref="XYWingStrategy"/> and
/// <see cref="XYZWingStrategy"/>, which run earlier and describe the same deduction in the
/// terms a solver would use.
///
/// https://www.sudokuwiki.org/WXYZ_Wing
/// </summary>
public class WXYZWingStrategy() :
    AlsXzStrategyBase("WXYZ-Wing", SolverStrategyLevel.Advanced, 210, maxAlsSize: 3)
{
    protected override bool Accept(AlmostLockedSet first, AlmostLockedSet second)
        => first.Count + second.Count == 4 && first.CountUnion(second) == 4;
}
