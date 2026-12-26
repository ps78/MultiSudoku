using System.Diagnostics;

namespace SudokuLib.Api.Services;

/// <summary>
/// The use cases the CLI and the two web UIs share: build a puzzle, solve it, analyse it, ask what
/// techniques exist.
/// <para>
/// This is the only place that knows how to go from a geometry id plus a value string to a live
/// <see cref="MultiSudoku"/>, which keeps that knowledge out of both the HTTP layer and the CLI.
/// </para>
/// </summary>
/// <param name="measurements">
/// Where a full-strength human solve is remembered, so that a puzzle measured while it was still a
/// draft keeps its rating when it is saved. Optional: the CLI has a store of its own to write to and
/// hands this nothing.
/// </param>
public class PuzzleService(GeometryCatalog catalog, SolverPool solvers, RatingMemo? measurements = null)
{
    #region Public properties and methods

    /// <summary>
    /// The geometry catalogue this service resolves ids against.
    /// </summary>
    public GeometryCatalog Catalog => catalog;

    /// <summary>
    /// Builds a live puzzle from a geometry id and a value string.
    /// </summary>
    /// <param name="values">
    /// One character per cell in cell-id order. <c>0</c>, <c>.</c> and a space all mean empty. An
    /// empty or null string produces an empty puzzle.
    /// </param>
    /// <exception cref="KeyNotFoundException">Unknown geometry id.</exception>
    /// <exception cref="ArgumentException">The value string has the wrong length or an unknown symbol.</exception>
    public MultiSudoku Create(string geometryId, string? values = null, string? name = null)
    {
        var proxy = catalog.GetProxy(geometryId);
        var symbols = catalog.GetSymbols(geometryId);
        int cellCount = proxy.AllCells.Count();

        if (string.IsNullOrEmpty(values))
            return new MultiSudoku(proxy, symbols, name ?? "");

        if (values.Length != cellCount)
            throw new ArgumentException(
                $"Geometry '{geometryId}' has {cellCount} cells but {values.Length} values were given.",
                nameof(values));

        foreach (char c in values)
            if (!symbols.Contains(c) && !symbols.IsNone(c))
                throw new ArgumentException(
                    $"'{c}' is not a symbol of geometry '{geometryId}'.", nameof(values));

        return new MultiSudoku(proxy, symbols, values, name ?? "");
    }

    /// <summary>
    /// Builds a puzzle from a request and describes it, including candidates.
    /// </summary>
    public PuzzleDto Describe(PuzzleRequestDto request)
    {
        var sudoku = Create(request.GeometryId, request.Values, request.Name);
        return PuzzleMapper.ToDto(sudoku, request.GeometryId);
    }

    /// <summary>
    /// Solves a puzzle by brute force. Fast — tens of milliseconds even for a 5-cross — so it is
    /// safe to call inline from a request.
    /// </summary>
    /// <param name="maxSolutions">
    /// Stop after this many solutions. The default of 2 is what you want to answer "is this puzzle
    /// proper?": 0 means unsolvable, 1 proper, 2 ambiguous.
    /// </param>
    public SolveResultDto Solve(PuzzleRequestDto request, int maxSolutions = 2)
    {
        var sudoku = Create(request.GeometryId, request.Values, request.Name);

        using var lease = solvers.Rent(request.GeometryId);

        var sw = Stopwatch.StartNew();
        int count = lease.Solver.Solve(sudoku, maxSolutions);
        double elapsed = sw.Elapsed.TotalMilliseconds;

        return new SolveResultDto(
            SolutionCount: count,
            Values: sudoku.AsString(PuzzleMapper.BlankChar),
            State: sudoku.SolutionState.ToString(),
            Iterations: lease.Solver.IterationCount,
            ElapsedMs: elapsed);
    }

    /// <summary>
    /// Whether the puzzle has exactly one solution, counted by brute force on a copy.
    /// <para>
    /// Asked before every human solve that rates something, because the answer decides which
    /// catalogue that solve may use: the uniqueness techniques are only sound on a proper puzzle,
    /// and on an ambiguous one they remove one of its answers and finish anyway. A puzzle in the
    /// builder is exactly the kind nobody has checked yet.
    /// </para>
    /// </summary>
    public bool HasOneSolution(string geometryId, MultiSudoku sudoku)
    {
        using var lease = solvers.Rent(geometryId);
        return lease.Solver.CountSolutions(new MultiSudoku(sudoku, "probe")) == 1;
    }

    /// <summary>
    /// Gives a puzzle with more than one solution enough extra clues to have exactly one.
    /// <para>
    /// The clues already on the board are kept and the ones in <see cref="BuildRequestDto.Preferred"/>
    /// are tried before any others, so a person can say where the puzzle should be tightened. What is
    /// added beyond that is minimised, so the result carries no clue it does not need — except the
    /// preferred ones, which are kept precisely because they were asked for.
    /// </para>
    /// </summary>
    /// <param name="cancellationToken">
    /// Abandons the search. Nothing bounds how long it takes — a figure with a lot of shared cells
    /// can spend half a minute discovering that a placement leads nowhere — so the builder runs
    /// this as a job and the person who started it can stop it. See <see cref="BuildJobQueue"/>.
    /// </param>
    /// <exception cref="InvalidOperationException">The puzzle has no solution at all.</exception>
    /// <exception cref="OperationCanceledException">The search was abandoned.</exception>
    public BuildResultDto Build(BuildRequestDto request, CancellationToken cancellationToken = default)
    {
        var sudoku = Create(request.GeometryId, request.Values, request.Name);
        int cluesBefore = sudoku.Cells.Count(c => !c.Empty);

        using var lease = solvers.Rent(request.GeometryId);
        var clock = Stopwatch.StartNew();

        // A contradictory puzzle cannot be built on: there is no value the added clues could take,
        // and the generator would spend the rest of the afternoon discovering that.
        var probe = Create(request.GeometryId, request.Values, request.Name);
        int solutions = lease.Solver.Solve(probe, 2);

        if (solutions == 0)
            throw new InvalidOperationException(
                "This puzzle has no solution, so there is nothing to build on. Remove a clue first.");

        if (solutions == 1)
            return new BuildResultDto(
                PuzzleMapper.ToDto(sudoku, request.GeometryId), 0, clock.Elapsed.TotalMilliseconds);

        var symbols = catalog.GetSymbols(request.GeometryId);

        // The generator places the given clues one at a time and stops the moment the puzzle is
        // proper, which would drop the rest — but it cannot happen here. Removing clues never
        // reduces the number of solutions, so if the whole set has more than one, so does every
        // prefix of it, and the check above has established that.
        var given = sudoku.Cells
            .Where(c => !c.Empty)
            .Select(c => (c.Id, c.Value))
            .ToList();

        var preferred = (request.Preferred ?? [])
            .Where(id => id >= 0 && id < sudoku.Cells.Count && sudoku.Cells[id].Empty)
            .Distinct()
            .ToList();

        var built = lease.Solver.CreateRandom(symbols, given, preferred, cancellationToken).First();
        built.Name = request.Name ?? sudoku.Name;

        int cluesAfter = built.Cells.Count(c => !c.Empty);

        return new BuildResultDto(
            PuzzleMapper.ToDto(built, request.GeometryId),
            cluesAfter - cluesBefore,
            clock.Elapsed.TotalMilliseconds);
    }

    /// <summary>
    /// Solves a puzzle the way a person would and reports the path taken.
    /// <para>
    /// <b>Slow.</b> A 9x9 takes about 25 ms, but a 5-cross takes anywhere from 300 ms to 34 s —
    /// the unsolvable ones are the slowest, because every technique is exhausted before the solver
    /// gives up. Never call this on a request thread that a user is waiting on; go through
    /// <see cref="AnalysisJobQueue"/> instead.
    /// </para>
    /// </summary>
    /// <param name="level">Hardest technique level the solver may use.</param>
    /// <param name="includeBacktracking">
    /// Whether the solver may guess when techniques run out. Puzzles that need this are rated
    /// <c>machine</c> rather than by a technique level.
    /// </param>
    /// <param name="measureOptions">
    /// Whether to also count how many ways forward each position offered. Roughly doubles what is
    /// already the slowest thing this class does, so it is off unless someone asked for it.
    /// </param>
    public AnalysisResultDto Analyze(PuzzleRequestDto request,
                                     SolverStrategyLevel level = SolverStrategyLevel.Expert,
                                     bool includeBacktracking = true,
                                     bool measureOptions = false)
    {
        var sudoku = Create(request.GeometryId, request.Values, request.Name);
        var givens = sudoku.Cells.Where(c => !c.Empty).Select(c => c.Id).ToHashSet();

        // the clues as the core writes them, taken before the solve fills the grid in
        string clues = sudoku.AsString(PuzzleMapper.BlankChar);

        // Without the uniqueness techniques unless the puzzle is known to be proper: on an
        // ambiguous one they would report a finished solve of a puzzle nobody can finish by
        // reasoning, and that measurement is what gets remembered and stored on save.
        var strategy = new HumanStrategy(level, includeBacktracking, measureOptions,
                                         assumeUnique: HasOneSolution(request.GeometryId, sudoku));

        var sw = Stopwatch.StartNew();
        sudoku.Apply(strategy);
        double elapsed = sw.Elapsed.TotalMilliseconds;

        // Only a solve at full strength is worth keeping. A run held below Expert, or one forbidden
        // to guess, measures what that run was allowed to do rather than what the puzzle costs, and
        // storing it as the puzzle's rating would put a number in the library that nothing else in
        // the system would ever reproduce.
        if (level == SolverStrategyLevel.Expert && includeBacktracking)
            measurements?.Remember(
                request.GeometryId, clues, new Measurement(strategy, sudoku.SolutionState, elapsed));

        return new AnalysisResultDto(
            Puzzle: PuzzleMapper.ToDto(sudoku, request.GeometryId, givens),
            Difficulty: PuzzleMapper.ToDifficulty(strategy, sudoku.SolutionState),
            Path: PuzzleMapper.ToSteps(strategy.Path),
            ElapsedMs: elapsed);
    }

    /// <summary>
    /// What would help next on a board in progress, or null when nothing is wrong with it and no
    /// technique in the given level range applies. Unlike <see cref="Analyze"/> this stops at the
    /// first deduction, so it is quick enough to serve inline.
    /// <para>
    /// The reasoning is <see cref="HintFinder"/>'s, shared with the browser's copy of the engine;
    /// what is left here is checking the request against the geometry and finding the solution.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">The marks do not fit the geometry.</exception>
    public HintDto? Hint(HintRequestDto request,
                         SolverStrategyLevel level = SolverStrategyLevel.Expert)
    {
        var sudoku = Create(request.GeometryId, request.Values);
        var marks = request.Marks;

        if (marks is not null)
        {
            var symbols = catalog.GetSymbols(request.GeometryId);

            if (marks.Count != sudoku.Cells.Count)
                throw new ArgumentException(
                    $"Geometry '{request.GeometryId}' has {sudoku.Cells.Count} cells but marks for {marks.Count} were given.",
                    nameof(request));

            foreach (string cell in marks)
                foreach (char c in cell)
                    if (!symbols.Contains(c))
                        throw new ArgumentException(
                            $"'{c}' is not a symbol of geometry '{request.GeometryId}'.", nameof(request));
        }

        var finding = HintFinder.Find(sudoku, request.Values, SolutionOf(request.GeometryId, request.Clues),
                                      marks, level);

        return finding is null ? null : new HintDto(
            finding.Step is { } step ? ToStep(step) : null,
            finding.WrongValues,
            finding.MissingCandidates,
            finding.Step?.Pattern is { } pattern ? TechniqueMapper.ToDto(pattern) : null,
            finding.Step?.Pattern?.Note);
    }

    /// <summary>
    /// Every solving technique the core knows about, easiest first.
    /// </summary>
    public IReadOnlyList<StrategyDto> GetStrategies() =>
        [.. StrategyFactory.Create().Select(PuzzleMapper.ToDto)];

    #endregion

    #region Private and protected members

    /// <summary>
    /// The solution of a puzzle given as its clues, or null when there are no clues to go on or
    /// they have no solution.
    /// <para>
    /// Stops at the first solution rather than counting to two: proving there is no second one
    /// exhausts the search, which is not something to do inline. A stored puzzle is proper, so the
    /// first solution is the solution; on an ambiguous one it is merely one of them.
    /// </para>
    /// </summary>
    private string? SolutionOf(string geometryId, string? clues)
    {
        if (string.IsNullOrEmpty(clues))
            return null;

        var sudoku = Create(geometryId, clues);

        using var lease = solvers.Rent(geometryId);
        return lease.Solver.Solve(sudoku, 1) == 1 ? sudoku.AsString(PuzzleMapper.BlankChar) : null;
    }

    /// <summary>
    /// A hint's deduction as the wire carries it.
    /// </summary>
    private static SolveStepDto ToStep(HintStep step) => new(
        Index: 0,
        Strategy: step.Strategy.Name,
        Level: step.Strategy.Level.ToString(),
        Priority: step.Strategy.Priority,
        Type: step.Strategy.Type.ToString(),
        Changes: [.. step.Changes.Select(c => new CellChangeDto(
            c.Cell.Id, c.Cell.Name, [.. c.Symbols.Select(s => s.ToString())]))]);

    #endregion
}
