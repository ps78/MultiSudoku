namespace SudokuLib.Strategies.Expert;

/// <summary>
/// ALS-XZ in its general form: any two almost locked sets of up to four cells with a
/// restricted common candidate. See <see cref="AlsXzStrategyBase"/> for the rule.
///
/// The small cases are named techniques of their own and are picked up earlier by
/// <see cref="Advanced.XYWingStrategy"/>, <see cref="Advanced.XYZWingStrategy"/> and
/// <see cref="Advanced.WXYZWingStrategy"/>; what is left here are the sets that no longer
/// have a common name.
/// </summary>
public class AlsXzStrategy() :
    AlsXzStrategyBase("ALS-XZ", SolverStrategyLevel.Expert, 300, maxAlsSize: 4)
{
    protected override bool Accept(AlmostLockedSet first, AlmostLockedSet second) => true;
}
