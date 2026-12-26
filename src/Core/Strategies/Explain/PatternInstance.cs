namespace SudokuLib.Strategies.Explain;

/// <summary>
/// One firing of one technique: the premise it argued from and the changes that argument produced.
///
/// The unit is an *instance* of the pattern, not a call to
/// <see cref="StrategyBase.Apply(MultiSudoku)"/>. A single Apply can produce several instances —
/// <see cref="Beginner.FullHouseStrategy"/> is re-entered by the base class because its
/// <c>OnlyOneIteration</c> is false, and <see cref="Intermediate.UniqueRectangleType1Strategy"/>
/// does not return after a hit — so a strategy attributes its changes by marking
/// <c>updated.Count</c> before it starts and slicing from that mark when it reports.
/// </summary>
public sealed class PatternInstance(ISolverStrategy strategy)
{
    /// <summary>The technique that found this instance.</summary>
    public ISolverStrategy Strategy { get; } = strategy;

    /// <summary>Which pass of the base class's repeat loop this came from. Stamped by StrategyBase.</summary>
    public int Iteration { get; internal set; }

    /// <summary>Cells that play a part as a whole.</summary>
    public IReadOnlyList<CellNote> Cells { get; init; } = [];

    /// <summary>Individual pencil marks that play a part. Most techniques argue at this level.</summary>
    public IReadOnlyList<CandidateNote> Candidates { get; init; } = [];

    /// <summary>Rows, columns and blocks that play a part — usually as an absence claim.</summary>
    public IReadOnlyList<PartitionNote> Partitions { get; init; } = [];

    /// <summary>Inferences between candidates, for the chain and colouring families.</summary>
    public IReadOnlyList<CandidateLink> Links { get; init; } = [];

    /// <summary>
    /// The candidates this instance removed.
    ///
    /// Settable within the assembly rather than init-only, because a technique whose elimination
    /// lands on one of its own premise cells has to build the annotations *before* it mutates and
    /// fill this in afterwards. <see cref="StrategyBase.Report(PatternInstance?, List{CellSymbolGroup}, int)"/>
    /// is the way to do that.
    /// </summary>
    public IReadOnlyList<CellSymbolGroup> Eliminations { get; internal set; } = [];

    /// <summary>
    /// The values this instance placed. Built from the strategy's own locals rather than read out
    /// of the update list: FullHouse, HiddenSingle and BUG all report an empty symbol list, and
    /// they set <c>Cell.Value</c> — which wipes the marks — before reporting.
    /// </summary>
    public IReadOnlyList<CellSymbol> Placements { get; init; } = [];

    /// <summary>One sentence naming what makes this instance work, when the roles do not say it.</summary>
    public string? Note { get; init; }

    public override string ToString()
        => $"{Strategy.Name}: {Eliminations.Count} elimination(s), {Placements.Count} placement(s)";
}
