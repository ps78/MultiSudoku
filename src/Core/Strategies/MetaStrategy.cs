namespace SudokuLib.Strategies;

/// <summary>
/// Strategy that uses other strategies in sequence given
/// </summary>
/// <param name="measureOptions">
/// Whether to count, at every step, how many other deductions were available from the same
/// position. Off by default because it re-runs a band of the catalogue per step — see
/// <see cref="CountOptions"/> for what that costs and why it is worth having at all.
/// </param>
public class MetaStrategy(string name, IEnumerable<ISolverStrategy> strategies, int priority,
                          bool onlyOneIteration, bool measureOptions = false) :
    StrategyBase(Init(name, strategies, out StrategyType type, out SolverStrategyLevel level,
                  out bool requiresUniqueSolution),
             type, level, priority, onlyOneIteration, requiresUniqueSolution)
{
    private readonly List<(CellSymbolGroup cellSymbol, ISolverStrategy strategy)> _path = [];

    private readonly List<SolveStep> _steps = [];

    private readonly List<ISolverStrategy> _strategies = strategies.ToList();

    /// <summary>Counts what was available at a position, or null when nothing is measuring it.</summary>
    private readonly OptionCounter? _counter = measureOptions ? new OptionCounter() : null;

    /// <summary>
    /// The maximum level of any strategy actually applied during the last Apply() call
    /// </summary>
    public SolverStrategyLevel MaxStrategyLevel { get; protected set; } = SolverStrategyLevel.Undefined;

    /// <summary>
    /// How many cells were still empty when the solve stopped. 0 when it finished.
    /// <para>
    /// The one thing worth knowing about a solve that did not finish, and the only honest way to
    /// order such solves against each other. What they cost cannot do it: the total is the sum over
    /// the deductions that happened, so it measures how far the catalogue got rather than how hard
    /// the puzzle was, and it runs the wrong way — a puzzle abandoned two cells from the end totals
    /// more than one abandoned on the first move.
    /// </para>
    /// <para>
    /// Recorded here rather than passed to <see cref="SolveMetrics.From"/> because this is a fact
    /// about the solve, and the solve is what this object is. Threading it through the four
    /// signatures between here and a stored rating would have been four places to forget it.
    /// </para>
    /// </summary>
    public int CellsLeft { get; protected set; }

    /// <summary>
    /// The strategies used by the meta strategy, in order of priority
    /// </summary>
    public IReadOnlyList<ISolverStrategy> Strategies => _strategies.AsReadOnly();

    /// <summary>
    /// After call to Apply(), the path contains the sequence of strategies applied and the
    /// cells affected by this
    /// </summary>
    public IReadOnlyCollection<(CellSymbolGroup cellSymbol, ISolverStrategy strategy)> Path => _path;

    /// <summary>
    /// After a call to Apply(), the deductions the solve took, in order — one entry per firing of a
    /// technique rather than one per changed cell. This is the sequence to measure a solve by;
    /// <see cref="Path"/> is the sequence to draw it from.
    /// </summary>
    public IReadOnlyList<SolveStep> Steps => _steps;

    /// <summary>
    /// After a call to Apply(), how often each technique was applied, keyed by name — what a
    /// player means by "three X-Wings and forty hidden singles".
    /// <para>
    /// Neither <see cref="Path"/> nor <see cref="Steps"/> says that on its own. A step is one
    /// technique applied to exhaustion, so a run of hidden singles is one step placing a dozen
    /// values; and a path entry is one changed cell, so an X-Wing clearing four candidates is four
    /// entries. A technique that places values is therefore counted once per value placed, and one
    /// that only eliminates once per step — which can undercount a pass that found two separate
    /// patterns of it, and never counts one pattern twice.
    /// </para>
    /// </summary>
    public Dictionary<string, int> CountApplications()
    {
        Dictionary<string, int> counts = [];
        foreach (var step in _steps)
        {
            int uses = step.Strategy.Type == StrategyType.Cell ? step.ChangeCount : 1;
            counts[step.Strategy.Name] = counts.GetValueOrDefault(step.Strategy.Name) + uses;
        }
        return counts;
    }

    /// <summary>
    /// Whether <see cref="SolveStep.Options"/> holds a measurement rather than the placeholder 1.
    /// </summary>
    public bool MeasuresOptions => _counter is not null;

    /// <summary>
    /// Handed down to every technique this sequences, so that setting it on a <c>HumanStrategy</c>
    /// cancels the whole solve rather than only the outer loop. Without the hand-down the token
    /// would be read once per pass over the catalogue and a pass is the thing that takes the time.
    ///
    /// There is no cycle to guard against: <see cref="SingleBacktrackingStrategy"/> is built over
    /// the list of techniques as it stood before the backtracker was added to it, so it never
    /// contains itself.
    /// </summary>
    public override CancellationToken Cancellation
    {
        get => base.Cancellation;
        set
        {
            base.Cancellation = value;

            foreach (var strategy in _strategies.OfType<StrategyBase>())
                strategy.Cancellation = value;
        }
    }

    /// <summary>
    /// Initializer for the constructor parameters
    /// </summary>
    private static string Init(string name, IEnumerable<ISolverStrategy> strategies, out StrategyType type,
                               out SolverStrategyLevel level, out bool requiresUniqueSolution)
    {
        type = strategies.Any(s => s.Type == StrategyType.PencilMark) ? StrategyType.PencilMark : StrategyType.Cell;
        level = strategies.Max(s => s.Level);
        requiresUniqueSolution = strategies.Any(s => s.RequiresUniqueSolution);
        return name;
    }

    protected override void BeforeApply()
    {
        base.BeforeApply();
        MaxStrategyLevel = SolverStrategyLevel.Undefined;
        _path.Clear();
        _steps.Clear();
    }

    /// <summary>
    /// Notes where the board stands at the end of every pass. The last pass is the one that found
    /// nothing and ended the loop, so what it leaves behind is the position the solve stopped at.
    /// </summary>
    private void RecordProgress(MultiSudoku sudoku) => CellsLeft = sudoku.Cells.Count(c => c.Empty);

    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        // The position every technique below is offered. Snapshotting it is not free, so it is only
        // taken when something is going to rewind to it.
        var before = _counter is null ? null : sudoku.GetState();

        try
        {
            ApplyOneStep(sudoku, ref updated, before);
        }
        finally
        {
            // after the strategies have had their turn, and after any rewinding they did
            RecordProgress(sudoku);
        }
    }

    /// <summary>
    /// One pass over the catalogue: the cheapest technique that finds anything, and nothing after
    /// it. Split out from <see cref="ApplyStrategy"/> only so that the progress note above cannot
    /// be skipped by the <c>break</c> that ends the pass.
    /// </summary>
    private void ApplyOneStep(MultiSudoku sudoku, ref List<CellSymbolGroup> updated,
                              IMultiSudokuState? before)
    {
        foreach (var strategy in Strategies)
        {
            var newUpdates = sudoku.Apply(strategy).ToArray();

            // move to the next strategy only if this one was not successful
            // if we could progress with the solution, we go back to the easiest strategy
            if (newUpdates.Length == 0)
                continue;

            int options = 1;
            if (before is not null)
            {
                sudoku.RestoreState(before);
                options = CountOptions(sudoku, strategy.Level, before);

                // counting rewound the board, so the deduction this step is actually making has to
                // be made again
                newUpdates = sudoku.Apply(strategy).ToArray();
            }

            updated.AddRange(newUpdates);

            if (strategy.Level > MaxStrategyLevel)
                MaxStrategyLevel = strategy.Level;

            _path.AddRange(newUpdates.Select(u => (u, strategy)));

            // a placement leaves its cell filled; an elimination only ever touches empty ones
            _steps.Add(new SolveStep(
                strategy, newUpdates.Length, options, newUpdates.Any(u => !u.Cell.Empty)));

            break;
        }
    }

    /// <summary>
    /// How many deductions this position offers to a solver who can see <paramref name="band"/>.
    /// <para>
    /// The hardest technique a puzzle needs says how hard its worst step is to <i>understand</i>; it
    /// says nothing about how hard that step is to <i>find</i>. A position with ten available naked
    /// singles and a position with one are not equally easy, and the difference is invisible to a
    /// rating built on the technique alone. This is the count that makes it visible.
    /// </para>
    /// <para>
    /// Only techniques in the same level band as the one that fired are offered the position. A
    /// cheaper one has already been tried and found nothing, and a dearer one is no help: a solver
    /// who cannot see an X-chain gains nothing from one existing.
    /// </para>
    /// <para>
    /// Each technique is run from <paramref name="before"/> and the board rewound afterwards, so
    /// they are counted against the same position rather than against each other's work. The count
    /// is of reported pattern instances, which is why every technique has to report evidence for
    /// this to be complete — and why it costs what it does, since reporting builds annotations that
    /// an ordinary solve short-circuits.
    /// </para>
    /// </summary>
    private int CountOptions(MultiSudoku sudoku, SolverStrategyLevel band, IMultiSudokuState before)
    {
        _counter!.Clear();

        foreach (var candidate in _strategies)
        {
            // a strategy that cannot report is one this count cannot see, so it is left out rather
            // than guessed at
            if (candidate.Level != band || candidate is not StrategyBase reporting)
                continue;

            var listener = reporting.Evidence;
            reporting.Evidence = _counter;
            try
            {
                candidate.Apply(sudoku);
            }
            finally
            {
                reporting.Evidence = listener;
                sudoku.RestoreState(before);
            }
        }

        // the step being measured is itself one of the ways forward, so there is always at least one
        return Math.Max(1, _counter.Count);
    }

    /// <summary>
    /// Counts the distinct deductions reported from one position.
    /// </summary>
    private sealed class OptionCounter : IEvidenceSink
    {
        private readonly HashSet<(int strategy, int outcome)> _seen = [];

        private int _unkeyed;

        public int Count => _seen.Count + _unkeyed;

        public void Clear()
        {
            _seen.Clear();
            _unkeyed = 0;
        }

        public void Report(PatternInstance instance)
        {
            // Only the first pass counts. A later one is reading a board this measurement has
            // already changed, and what it finds there was not on offer at the position being
            // measured.
            if (instance.Iteration != 0)
                return;

            // Two techniques that find the same placement are two ways of spotting it and count
            // twice; one technique reporting the same outcome twice in a pass is one way. The key is
            // a fold of the outcome's hashes rather than the outcome itself: this runs per firing
            // per step, and a metric can afford a collision where a ledger could not.
            int outcome = 0;
            foreach (var elimination in instance.Eliminations)
                outcome ^= elimination.GetHashCode();
            foreach (var placement in instance.Placements)
                outcome ^= placement.GetHashCode();

            if (outcome == 0)
                _unkeyed++;
            else
                _seen.Add((instance.Strategy.Name.GetHashCode(StringComparison.Ordinal), outcome));
        }
    }
}
