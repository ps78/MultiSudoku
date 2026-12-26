namespace SudokuLib.Strategies;

/// <summary>
/// One deduction in a solve: the technique that fired from one position, and what it cost to find.
/// <para>
/// The unit is a <i>step</i> of <see cref="MetaStrategy"/>'s loop — one technique applied to
/// exhaustion before the loop goes back to the cheapest one — not a changed cell.
/// <see cref="MetaStrategy.Path"/> records the cells, and there are several of those per step, so
/// anything that wants to weigh a solve by the deductions it took has to count these instead.
/// Weighing it by <c>Path</c> would score an ALS-XZ that kills five candidates as five ALS-XZs.
/// </para>
/// </summary>
/// <param name="Strategy">The technique that fired. Its <c>Priority</c> is its difficulty score.</param>
/// <param name="ChangeCount">How many cells the step touched.</param>
/// <param name="Options">
/// How many deductions were available from the position this step started at, counting only
/// techniques in the same level band as the one that fired — the number of different ways a solver
/// who could see this step could have made progress here. 1 when nothing measured it; see
/// <see cref="MetaStrategy.MeasuresOptions"/>.
/// </param>
/// <param name="Places">Whether the step put a value in a cell, rather than only clearing marks.</param>
public readonly record struct SolveStep(
    ISolverStrategy Strategy,
    int ChangeCount,
    int Options,
    bool Places);
