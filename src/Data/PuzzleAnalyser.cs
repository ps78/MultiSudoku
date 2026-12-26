using System.Collections.Concurrent;
using System.Diagnostics;

namespace SudokuLib.Data;

/// <summary>
/// What one analysis pass did.
/// </summary>
/// <param name="Rated">Puzzles that came out with a rating.</param>
/// <param name="Solved">Puzzles whose solution was filled in.</param>
/// <param name="Ambiguous">
/// Puzzles with more than one solution, or none. They are still rated, but without the techniques
/// that assume a unique solution, so the rating says how far reasoning gets rather than claiming a
/// finish.
/// </param>
/// <param name="Skipped">Puzzles whose geometry this build cannot materialise.</param>
/// <param name="Workers">Cores the pass rated on.</param>
/// <param name="Cancelled">
/// The pass was asked to stop and left the rest of its batch alone. The counts are still exact —
/// every rating it did make was written — which is what lets a caller decrement a queue by them
/// rather than having to re-count.
/// </param>
public record AnalysisReport(
    int Rated, int Solved, int Ambiguous, int Skipped, double ElapsedMs,
    int Workers = 1, bool Cancelled = false);

/// <summary>
/// Fills in what the store can only get by asking the engine: a puzzle's solution and its rating.
/// <para>
/// This is what makes difficulty stop being a file name. The rating is written against the hash of
/// the technique catalogue that produced it, so re-rating a technique does not corrupt what is
/// stored — it makes every existing rating visibly belong to an older catalogue, and
/// <see cref="IPuzzleRepository.NeedingRatingAsync"/> hands them back as a work queue.
/// </para>
/// <para>
/// Deliberately not run as part of an import. Rating is seconds per puzzle for a 5-cross, and the
/// largest corpus is three million puzzles; the two have to be able to happen at different times and
/// on different machines.
/// </para>
/// </summary>
public class PuzzleAnalyser(PuzzleDbContext context, string catalogueHash, string? engineVersion = null)
{
    #region Fields

    /// <summary>
    /// Proxies are expensive to build and depend only on the geometry. A proxy describes structure
    /// and holds no puzzle state, so one is shared by every core rating a puzzle of that shape.
    /// Filled while the pass is still single-threaded, which is why a plain dictionary is enough.
    /// </summary>
    private readonly Dictionary<string, Resources> _byGeometry = [];

    /// <summary>
    /// Brute-force solvers to lend out, per geometry.
    /// <para>
    /// A <see cref="SimpleMultiSolver"/> precomputes a structure from its proxy and keeps mutable
    /// per-solve state, so one instance cannot serve two cores at once — and it is dear enough to
    /// build that one per puzzle would cost more than the solve. So they are pooled: a core takes
    /// one for the geometry in front of it and puts it back. The Api layer's <c>SolverPool</c> is
    /// the same bargain; this layer cannot reach it.
    /// </para>
    /// </summary>
    private readonly ConcurrentDictionary<string, ConcurrentBag<SimpleMultiSolver>> _solvers = new();

    #endregion
    #region Public properties and methods

    /// <summary>
    /// The version of the engine assembly in this build.
    /// </summary>
    public static string CurrentEngineVersion =>
        typeof(MultiSudoku).Assembly.GetName().Version?.ToString() ?? "0.0.0";

    /// <summary>
    /// The engine build a rating is attributed to.
    /// </summary>
    public string EngineVersion { get; } = engineVersion ?? CurrentEngineVersion;

    /// <summary>
    /// A rating from a human solve that has already happened.
    /// <para>
    /// Shared rather than written twice: a generated puzzle is rated by the generator as part of
    /// deciding what it made, and re-running the solve here to record the same answer would be
    /// wasteful — but two ways of turning a solve into a <see cref="Rating"/> could disagree, and a
    /// difficulty that depends on which command produced it is the problem this design exists to
    /// remove.
    /// </para>
    /// </summary>
    /// <param name="state">The solution state of the puzzle the strategy was applied to.</param>
    public static Rating ToRating(
        int puzzleId,
        HumanStrategy strategy,
        SolutionState state,
        double elapsedMs,
        string catalogueHash,
        string? engineVersion = null)
    {
        var metrics = SolveMetrics.From(strategy);

        return new Rating
        {
            PuzzleId = puzzleId,
            EngineVersion = engineVersion ?? CurrentEngineVersion,
            CatalogueHash = catalogueHash,
            MetricsVersion = Rating.CurrentMetricsVersion,
            Solved = state == SolutionState.Solved,
            Level = metrics.Level,
            MaxLevel = metrics.MaxLevel,
            MaxScore = metrics.MaxScore,
            TotalScore = metrics.TotalScore,
            DeductionCount = metrics.DeductionCount,
            TechniqueCount = metrics.TechniqueCount,
            LongestEliminationRun = metrics.LongestEliminationRun,
            FirstMoveScore = metrics.FirstMoveScore,
            FirstPlacementScore = metrics.FirstPlacementScore,
            MeanOptions = metrics.MeanOptions,
            MinOptions = metrics.MinOptions,
            ForcedStepCount = metrics.ForcedStepCount,
            CellsLeft = metrics.CellsLeft,
            BacktrackCount = strategy.NumberOfBacktracking,
            StepCount = strategy.Path.Count,
            StrategyCounts = strategy.Path
                .GroupBy(step => step.strategy.Name)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count()),
            StrategyApplications = strategy.CountApplications(),
            ElapsedMs = elapsedMs,
            RatedAt = DateTimeOffset.UtcNow
        };
    }

    /// <summary>
    /// Rates up to <paramref name="limit"/> puzzles that have no rating from this catalogue, filling
    /// in their solution while it is there.
    /// <para>
    /// The solves are spread over every core. They are independent — a rating is a property of one
    /// puzzle and of nothing else — so the machine's size is most of the answer to how long a pass
    /// over three million puzzles takes. Not all of it: the solver allocates hard enough that the
    /// run is GC-bound well before it is core-bound. Measured over 300 magictour puzzles on a
    /// 16-thread machine, 62.5 s became 21.3 s — 2.9×, not 16× — and <c>DOTNET_gcServer=1</c> took
    /// the same run to 15.3 s without a line of code changing.
    /// </para>
    /// <para>
    /// What is not parallel is the store. One <see cref="PuzzleDbContext"/> cannot serve two
    /// threads, so everything it is asked is asked before the cores start, and the ratings go back
    /// one at a time behind a gate. That is not where the time goes: of those 21.3 s, 5 were
    /// writing and 4 were waiting for the gate, against 296 s of solving.
    /// </para>
    /// <para>
    /// A cancellation is reported in <see cref="AnalysisReport.Cancelled"/> rather than thrown: what
    /// was rated before the stop is written and counted, and the rest of the batch is still in the
    /// queue.
    /// </para>
    /// </summary>
    /// <param name="level">Hardest technique level the human solver may use.</param>
    /// <param name="includeBacktracking">
    /// Whether the solver may guess when techniques run out. Puzzles that need it are what the old
    /// corpus labelled <c>machine</c>.
    /// </param>
    /// <param name="progress">
    /// Called with a puzzle's public id as it is finished. With several cores going that is one of
    /// the puzzles in hand rather than the only one, so it says the pass is moving and not where it
    /// has got to.
    /// </param>
    /// <param name="collectionId">Only rate puzzles in this collection; null for all of them.</param>
    /// <param name="measureOptions">
    /// Whether to also count how many ways forward each position offered. Roughly doubles the cost
    /// of a solve — 1.5× to 9.5× on a 9×9 and about 2× on a 5-cross — so it is off by default and
    /// meant for a collection worth the time rather than for the three-million-puzzle corpus.
    /// </param>
    /// <param name="workers">
    /// Cores to rate on. Every one of them when 0 or less, and never more than the machine has.
    /// </param>
    public async Task<AnalysisReport> AnalyseAsync(
        int limit,
        SolverStrategyLevel level = SolverStrategyLevel.Expert,
        bool includeBacktracking = true,
        IProgress<string>? progress = null,
        string? collectionId = null,
        bool measureOptions = false,
        int workers = 0,
        CancellationToken cancellationToken = default)
    {
        var repository = new PuzzleRepository(context);
        var stopwatch = Stopwatch.StartNew();

        int cores = Cores(workers);
        int rated = 0, solved = 0, ambiguous = 0, skipped = 0;
        bool cancelled = false;

        // The store, one caller at a time. Not a lock, because the body has to await inside it.
        using var store = new SemaphoreSlim(1, 1);

        try
        {
            var pending = await repository.NeedingRatingAsync(
                catalogueHash, limit, collectionId, cancellationToken);

            // Everything the store has to answer, answered while one thread is still asking: the
            // geometry behind each puzzle and the proxy built from it. A puzzle whose shape this
            // build cannot materialise never reaches a core.
            var work = new List<(Puzzle puzzle, Resources resources)>(pending.Count);

            foreach (var puzzle in pending)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var geometry = await GeometryOf(puzzle, cancellationToken);
                if (geometry is null || !GeometryFactory.CanBuild(geometry))
                {
                    skipped++;
                    continue;
                }

                work.Add((puzzle, ResourcesFor(geometry)));
            }

            await Parallel.ForEachAsync(
                work,
                new ParallelOptions { MaxDegreeOfParallelism = cores, CancellationToken = cancellationToken },
                async (item, _) =>
                {
                    var (puzzle, resources) = item;

                    // Read before the solve and not after: it is what decides whether this puzzle's
                    // answer is a thing to store, and the assignment below happens behind the gate.
                    bool wanted = puzzle.Solution is null;

                    // Counted for every puzzle, not only the ones with no stored answer, because a
                    // stored answer is not a proof: an importer writes whatever the corpus file
                    // claims. And it has to be known, because the uniqueness techniques are only
                    // sound on a proper puzzle — on an ambiguous one they eliminate one of its
                    // solutions and the solve finishes anyway, rating a puzzle nobody can solve
                    // by reasoning. Without them such a puzzle stops where reasoning stops, and is
                    // stored as the unfinished solve it is.
                    string? answer = UniqueSolution(resources, puzzle);
                    bool proper = answer is not null;

                    // Solving mutates the puzzle it is given, and the two solvers want to start from
                    // the same clues, so each gets its own instance built from the stored value string.
                    var toRate = new MultiSudoku(resources.Proxy, resources.Symbols, puzzle.Givens, puzzle.PublicId);
                    var strategy = new HumanStrategy(level, includeBacktracking, measureOptions,
                                                     assumeUnique: proper);

                    var puzzleTimer = Stopwatch.StartNew();
                    toRate.Apply(strategy);
                    double elapsed = puzzleTimer.Elapsed.TotalMilliseconds;

                    var rating = ToRating(
                        puzzle.Id, strategy, toRate.SolutionState, elapsed, catalogueHash, EngineVersion);

                    // Not cancellable. A stop must not tear a write in half, and the solve it belongs
                    // to has already been paid for — dropping the rating now would mean doing it again.
                    await store.WaitAsync(CancellationToken.None);
                    try
                    {
                        if (!proper)
                        {
                            // 0 solutions means unsolvable and 2 means it has more than one answer.
                            // Neither is a reason to refuse to rate it, but neither is a solution
                            // worth storing.
                            ambiguous++;
                        }
                        else if (wanted)
                        {
                            puzzle.Solution = answer;
                            puzzle.UpdatedAt = DateTimeOffset.UtcNow;
                            solved++;
                        }

                        await repository.SaveRatingAsync(rating, CancellationToken.None);

                        rated++;
                        progress?.Report(puzzle.PublicId);
                    }
                    finally
                    {
                        store.Release();
                    }
                });
        }
        catch (OperationCanceledException)
        {
            // Asked to stop, which is not a failure and not a loss: every rating already made is
            // already written, and the counts below say exactly how many. The rest of the batch is
            // still in the queue, because a puzzle only leaves it by getting a rating.
            //
            // Reported rather than thrown. A caller that has to re-count to find out what a stopped
            // pass managed is a caller that will get it wrong, and one that reads "rated nothing"
            // as "nothing left to rate" would call a three-million-puzzle queue finished.
            cancelled = true;
        }

        await context.SaveChangesAsync(CancellationToken.None);

        return new AnalysisReport(
            rated, solved, ambiguous, skipped, stopwatch.Elapsed.TotalMilliseconds, cores, cancelled);
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// What a shape costs to work with, built once and shared by every core rating that shape.
    /// </summary>
    private sealed record Resources(string GeometryId, MultiSudokuProxy Proxy, SymbolSet Symbols);

    /// <summary>
    /// How many cores to rate on: what was asked for, or all of them, and never more than there are.
    /// </summary>
    private static int Cores(int workers) =>
        Math.Clamp(workers <= 0 ? Environment.ProcessorCount : workers, 1, Environment.ProcessorCount);

    private async Task<Entities.Geometry?> GeometryOf(Puzzle puzzle, CancellationToken cancellationToken) =>
        await context.PuzzleTypes
            .Where(t => t.Id == puzzle.PuzzleTypeId)
            .Select(t => t.Geometry)
            .FirstOrDefaultAsync(cancellationToken);

    private Resources ResourcesFor(Entities.Geometry geometry)
    {
        if (_byGeometry.TryGetValue(geometry.Id, out var cached))
            return cached;

        var proxy = GeometryFactory.Build(geometry);
        var symbols = geometry.Symbols is { Length: > 0 } alphabet
            ? new SymbolSet(alphabet)
            : new SymbolSet(proxy.Size);

        return _byGeometry[geometry.Id] = new Resources(geometry.Id, proxy, symbols);
    }

    /// <summary>
    /// The puzzle's answer, if it has exactly one. Null when it has none or several — in both cases
    /// there is nothing worth storing, and in neither is there a reason not to rate it.
    /// </summary>
    private string? UniqueSolution(Resources resources, Puzzle puzzle)
    {
        var solver = Rent(resources);

        try
        {
            var candidate = new MultiSudoku(
                resources.Proxy, resources.Symbols, puzzle.Givens, puzzle.PublicId);

            return solver.CountSolutions(candidate) == 1 ? candidate.AsString(ValueStrings.Blank) : null;
        }
        finally
        {
            Pool(resources.GeometryId).Add(solver);
        }
    }

    private SimpleMultiSolver Rent(Resources resources) =>
        Pool(resources.GeometryId).TryTake(out var solver) ? solver : new SimpleMultiSolver(resources.Proxy);

    private ConcurrentBag<SimpleMultiSolver> Pool(string geometryId) =>
        _solvers.GetOrAdd(geometryId, _ => []);

    #endregion
}
