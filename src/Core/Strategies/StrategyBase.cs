namespace SudokuLib.Strategies;

/// <summary>
/// Base class for all strategy.
/// 
/// Deriving classes must implement:
/// 
///     - Name
///     - Type
///     - Level
///     - ApplyStrategy
///     
/// and can optionally implement BeforeApply()
/// </summary>
public abstract class StrategyBase(
    string name,
    StrategyType type,
    SolverStrategyLevel level,
    int priority,
    bool onlyOneIteration,
    bool requiresUniqueSolution) : ISolverStrategy
{
    public string Name { get; init; } = name;

    public StrategyType Type { get; init; } = type;

    public SolverStrategyLevel Level { get; init; } = level;

    public int Priority { get; init; } = priority;

    public bool OnlyOneIteration { get; init; } = onlyOneIteration;

    public bool RequiresUniqueSolution { get; init; } = requiresUniqueSolution;

    /// <summary>
    /// Where to report the premise behind each firing, or null — the default — to report nothing.
    ///
    /// Off by default because the solver runs this on every position of every puzzle: a strategy
    /// reports with <c>Evidence?.Report(new PatternInstance(this) { ... })</c>, and the whole
    /// argument, annotation lists and all, is short-circuited when this is null. So an ordinary
    /// solve pays one null check per firing and allocates nothing. Set it from
    /// <see cref="Explain.EvidenceExtensions.WithEvidence"/> rather than by hand.
    /// </summary>
    public IEvidenceSink? Evidence { get; set; }

    /// <summary>
    /// Which pass of the repeat loop below is running. Stamped onto every reported instance so a
    /// consumer can tell a second-pass deduction from a first-pass one.
    /// </summary>
    protected int Iteration { get; private set; }

    /// <summary>
    /// Abandons the solve when it is cancelled. <see cref="CancellationToken.None"/> by default, so
    /// nothing that does not set it pays anything but a flag read per pass.
    ///
    /// A human solve cannot be interrupted halfway and still be worth something, so for most of the
    /// application this is not wanted: a rating is written from a solve that finished. It exists for
    /// the one caller that is throwing the answer away anyway - a generating run being stopped,
    /// which on a 52-grid figure would otherwise sit in a single measurement for minutes after the
    /// button was pressed. <see cref="MetaStrategy"/> passes it down to the techniques it sequences,
    /// so setting it on a <c>HumanStrategy</c> reaches the whole catalogue underneath it.
    ///
    /// The granularity is one pass of one technique, which is where the loop below can leave off
    /// without a half-applied deduction: the state a cancelled solve stops in is not meant to be
    /// read, but it is at least a position rather than a technique's scratch space.
    /// </summary>
    public virtual CancellationToken Cancellation { get; set; }

    /// <summary>
    /// Reports one instance of the pattern, if anyone is listening. Prefer this over touching
    /// <see cref="Evidence"/> directly: it stamps <see cref="Iteration"/>, which the caller has no
    /// business knowing about.
    /// </summary>
    protected void Report(PatternInstance instance)
    {
        instance.Iteration = Iteration;
        Evidence?.Report(instance);
    }

    /// <summary>
    /// Reports an instance whose annotations were built before the mutation, filling in the
    /// eliminations from everything appended to <paramref name="updated"/> since
    /// <paramref name="mark"/>.
    ///
    /// For the techniques whose target is also part of the pattern - unique rectangle type 4, the
    /// hidden unique rectangle, simple colouring's wrap - where reading the premise off the board
    /// after the elimination would read it off a board that no longer shows it.
    /// </summary>
    protected void Report(PatternInstance? instance, List<CellSymbolGroup> updated, int mark)
    {
        if (instance is null)
            return;

        instance.Eliminations = [.. updated.Skip(mark)];
        Report(instance);
    }

    protected virtual void BeforeApply() { }

    public virtual IEnumerable<CellSymbolGroup> Apply(MultiSudoku sudoku)
    {
        BeforeApply();

        // repeatedly apply the strategy until no more cells are updated
        // unless onyOneIteration is set, the we abort after the first update
        var totalUpdated = new List<CellSymbolGroup>();
        Iteration = 0;
        while (true)
        {
            Cancellation.ThrowIfCancellationRequested();

            var updated = new List<CellSymbolGroup>();
            
            ApplyStrategy(sudoku, ref updated);
            
            if (updated.Count == 0)
                break;
            else
                totalUpdated.AddRange(updated);

            if (sudoku.SolutionState == SolutionState.Solved || OnlyOneIteration)
                break;

            Iteration++;
        }

        return totalUpdated;
    }

    /// <summary>
    /// Overwrite this to implement the strategy. It will be called 
    /// by Apply() as many times as it produces a change.
    /// Must add the affected cells to updated.
    /// If onlyOneIteration is set, the algorithm should abort after one iteration of updates
    /// </summary>
    protected abstract void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated);
}
