namespace SudokuLib.Strategies.Explain;

public static class EvidenceExtensions
{
    /// <summary>
    /// Attaches a sink to every strategy in the sequence that can carry one, and returns it.
    ///
    /// Nothing outside <see cref="StrategyBase"/> reports evidence, so a strategy that is not one —
    /// there are none today — is passed through untouched rather than rejected. The sequence is
    /// materialised because <see cref="StrategyFactory.Create"/> returns a lazy query that builds a
    /// fresh instance per enumeration; attaching to a query that is enumerated again later would
    /// set the property on objects nobody keeps.
    /// </summary>
    public static IReadOnlyList<ISolverStrategy> WithEvidence(
        this IEnumerable<ISolverStrategy> strategies, IEvidenceSink sink)
    {
        var all = strategies.ToArray();

        foreach (var strategy in all)
            if (strategy is StrategyBase b)
                b.Evidence = sink;

        return all;
    }
}
