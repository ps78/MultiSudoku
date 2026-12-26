namespace SudokuLib.Api.Services;

/// <summary>
/// Translates between the core's object graph and the flat contracts the transport uses.
/// <para>
/// Everything is keyed by cell id, which the core assigns by sorting cell names naturally. The same
/// order backs the compact value string, so a dto's <c>Id</c>, the index into
/// <see cref="PuzzleDto.Values"/> and <c>Cell.Id</c> are all the same number.
/// </para>
/// </summary>
public static class PuzzleMapper
{
    #region Public properties and methods

    /// <summary>
    /// Character used for an empty cell in the compact value string. It is one of the symbol set's
    /// "none" characters, so a string written with it can be read back.
    /// </summary>
    public const char BlankChar = '0';

    /// <summary>
    /// Describes a puzzle.
    /// </summary>
    /// <param name="sudoku">The puzzle.</param>
    /// <param name="geometryId">Id the geometry is registered under in the catalogue.</param>
    /// <param name="givens">
    /// Ids of the cells that are clues. The core does not distinguish a clue from a filled-in
    /// answer, so the caller has to say. When null, every non-empty cell counts as a clue, which is
    /// the right answer for a freshly loaded puzzle.
    /// </param>
    /// <param name="includeCells">
    /// Whether to include per-cell detail with candidates. Skipping it keeps responses small when
    /// only the values matter.
    /// </param>
    public static PuzzleDto ToDto(MultiSudoku sudoku, string geometryId,
                                  IReadOnlySet<int>? givens = null, bool includeCells = true)
    {
        givens ??= sudoku.Cells.Where(c => !c.Empty).Select(c => c.Id).ToHashSet();

        return new PuzzleDto(
            GeometryId: geometryId,
            Name: sudoku.Name,
            Values: sudoku.AsString(BlankChar),
            State: sudoku.SolutionState.ToString(),
            Givens: [.. givens.Order()],
            Cells: includeCells ? ToCellDtos(sudoku, givens) : null);
    }

    /// <summary>
    /// Per-cell state including the remaining candidates.
    /// </summary>
    public static IReadOnlyList<CellStateDto> ToCellDtos(MultiSudoku sudoku, IReadOnlySet<int> givens) =>
        [.. sudoku.Cells.Select(c => new CellStateDto(
            Id: c.Id,
            Value: c.Empty ? null : c.Value.ToString(),
            Given: givens.Contains(c.Id),
            Candidates: c.Empty ? [.. c.PencilMarks.GetMarksSet().Select(s => s.ToString())] : []))];

    /// <summary>
    /// Turns a solver's path into steps.
    /// <para>
    /// <see cref="MetaStrategy.Path"/> records one entry per changed cell. Consecutive entries that
    /// came from the same strategy instance are one deduction — a hidden pair, for instance, clears
    /// candidates from several cells at once — so they are grouped back together here.
    /// </para>
    /// </summary>
    public static IReadOnlyList<SolveStepDto> ToSteps(
        IEnumerable<(CellSymbolGroup cellSymbol, ISolverStrategy strategy)> path)
    {
        var steps = new List<SolveStepDto>();
        ISolverStrategy? current = null;
        List<CellChangeDto>? changes = null;

        void Flush()
        {
            if (current is null || changes is null || changes.Count == 0)
                return;

            steps.Add(new SolveStepDto(
                Index: steps.Count,
                Strategy: current.Name,
                Level: current.Level.ToString(),
                Priority: current.Priority,
                Type: current.Type.ToString(),
                Changes: changes));
        }

        foreach (var (cellSymbol, strategy) in path)
        {
            if (!ReferenceEquals(strategy, current))
            {
                Flush();
                current = strategy;
                changes = [];
            }

            changes!.Add(new CellChangeDto(
                CellId: cellSymbol.Cell.Id,
                CellName: cellSymbol.Cell.Name,
                Symbols: [.. cellSymbol.Symbols.Select(s => s.ToString())]));
        }
        Flush();

        return steps;
    }

    /// <summary>
    /// Summarises what a human solve cost.
    /// </summary>
    public static DifficultyDto ToDifficulty(HumanStrategy strategy, SolutionState state)
    {
        var counts = strategy.Path
            .GroupBy(x => x.strategy.Name)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key)
            .ToDictionary(g => g.Key, g => g.Count());

        var metrics = SolveMetrics.From(strategy);

        return new DifficultyDto(
            Level: metrics.Level.ToString(),
            MaxLevel: metrics.MaxLevel.ToString(),
            Solved: state == SolutionState.Solved,
            BacktrackCount: strategy.NumberOfBacktracking,
            StepCount: strategy.Path.Count,
            Metrics: ToMetrics(metrics),
            StrategyCounts: counts);
    }

    /// <summary>
    /// The measured numbers behind a difficulty.
    /// </summary>
    public static SolveMetricsDto ToMetrics(SolveMetrics metrics) => new(
        MaxScore: metrics.MaxScore,
        TotalScore: metrics.TotalScore,
        DeductionCount: metrics.DeductionCount,
        Effort: metrics.Effort,
        TechniqueCount: metrics.TechniqueCount,
        LongestEliminationRun: metrics.LongestEliminationRun,
        FirstMoveScore: metrics.FirstMoveScore,
        FirstPlacementScore: metrics.FirstPlacementScore,
        MeanOptions: metrics.MeanOptions,
        MinOptions: metrics.MinOptions,
        ForcedStepCount: metrics.ForcedStepCount,
        CellsLeft: metrics.CellsLeft);

    /// <summary>
    /// Describes a stored rating.
    /// <para>
    /// One mapping, used by every path that reports a difficulty — the listing, one puzzle, and the
    /// answer to saving one. Two of them could disagree about when a rating counts as current, which
    /// is the one judgement a reader has no way of checking.
    /// </para>
    /// </summary>
    /// <param name="catalogueHash">
    /// The classification of the catalogue the running build has. A rating measured against any
    /// other is reported as what it is rather than passed off as current.
    /// </param>
    /// <param name="detailed">
    /// Whether to include the technique counts and when the measurement was taken. Off for a
    /// listing, where a hundred rows would carry a dictionary each to show one word per row.
    /// </param>
    public static RatingDto ToRating(Data.Entities.Rating rating, string catalogueHash, bool detailed = false)
    {
        // A rating written before the metrics existed has the columns but no values in them, and
        // reporting zeroes as though they had been measured is exactly the kind of confident wrong
        // answer this whole scheme exists to avoid.
        var metrics = rating.MetricsVersion < Data.Entities.Rating.CurrentMetricsVersion ? null : new SolveMetricsDto(
            MaxScore: rating.MaxScore,
            TotalScore: rating.TotalScore,
            DeductionCount: rating.DeductionCount,
            Effort: rating.Effort,
            TechniqueCount: rating.TechniqueCount,
            LongestEliminationRun: rating.LongestEliminationRun,
            FirstMoveScore: rating.FirstMoveScore,
            FirstPlacementScore: rating.FirstPlacementScore,
            MeanOptions: rating.MeanOptions,
            MinOptions: rating.MinOptions,
            ForcedStepCount: rating.ForcedStepCount,
            CellsLeft: rating.CellsLeft);

        return new RatingDto(
            Level: rating.Level.ToString(),
            MaxLevel: rating.MaxLevel.ToString(),
            Label: rating.Label,
            Solved: rating.Solved,
            BacktrackCount: rating.BacktrackCount,
            StepCount: rating.StepCount,
            Metrics: metrics,
            Current: rating.CatalogueHash == catalogueHash &&
                     rating.MetricsVersion == Data.Entities.Rating.CurrentMetricsVersion,
            StrategyCounts: detailed && rating.StrategyCounts.Count > 0 ? rating.StrategyCounts : null,
            ElapsedMs: detailed ? rating.ElapsedMs : null,
            RatedAt: detailed ? rating.RatedAt : null,
            StrategyApplications: detailed ? rating.StrategyApplications : null);
    }

    /// <summary>
    /// Describes a solving technique.
    /// </summary>
    public static StrategyDto ToDto(ISolverStrategy strategy) => new(
        Slug: TechniqueCatalogue.SlugOf(strategy),
        Name: strategy.Name,
        Level: strategy.Level.ToString(),
        Priority: strategy.Priority,
        Type: strategy.Type.ToString(),
        RequiresUniqueSolution: strategy.RequiresUniqueSolution);

    #endregion
}
