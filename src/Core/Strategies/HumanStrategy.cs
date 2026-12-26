namespace SudokuLib.Strategies;

/// <param name="measureOptions">
/// Whether to count how many deductions each position offered. See
/// <see cref="MetaStrategy.MeasuresOptions"/>; it roughly doubles the cost of a solve.
/// </param>
/// <param name="assumeUnique">
/// Whether the techniques that rest on the puzzle having exactly one solution — the unique
/// rectangles, the hidden unique rectangle and BUG — take part. Leave it on only for a puzzle known
/// to be proper. On one that is not, they eliminate one of its solutions and the solve runs on to a
/// full grid as if nothing were wrong; with them left out, a solve that finishes is itself the proof
/// that the answer is unique, because every step it took was sound.
/// </param>
public class HumanStrategy(SolverStrategyLevel level, bool includeBacktracking, bool measureOptions = false,
                           bool assumeUnique = true) :
    MetaStrategy(Init(level, includeBacktracking, assumeUnique, out IEnumerable<ISolverStrategy> strategies),
                 strategies, 1, false, measureOptions)
{
    public int NumberOfBacktracking => Path.Count(s => s.strategy is SingleBacktrackingStrategy);

    /// <summary>
    /// Constructor parameter initialization
    /// </summary>
    private static string Init(SolverStrategyLevel level, bool includeBacktracking, bool assumeUnique,
                               out IEnumerable<ISolverStrategy> strategies)
    {
        List<ISolverStrategy> strats = [.. StrategyFactory.Create(maxLevel: level)
                                                          .Where(s => assumeUnique || !s.RequiresUniqueSolution)];

        if (includeBacktracking)
            strats.Add(new SingleBacktrackingStrategy(strats));

        strategies = strats;

        return $"Human ({Enum.GetName(level)})";
    }
}
