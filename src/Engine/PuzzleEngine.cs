namespace SudokuLib.Engine;

/// <summary>
/// The engine as a client calls it: a geometry recipe and value strings in, JSON out.
/// <para>
/// Strings at the edge because that is what crosses into JavaScript cheaply and without
/// marshalling code of its own; src/Wasm exports these methods one for one. The JSON is the
/// server's wire format wherever the server has one for the same question — a hint from here and a
/// hint from <c>/api/puzzles/hint</c> are the same document — so a client can switch between the
/// two without a second set of types.
/// </para>
/// <para>
/// <b>Not thread-safe.</b> A built geometry is shared, but its <see cref="SimpleMultiSolver"/>
/// keeps per-solve state, and there is one per geometry. A browser runs this on one thread; a
/// native caller that wants several gets an engine each.
/// </para>
/// </summary>
public sealed class PuzzleEngine
{
    #region Fields

    private readonly Dictionary<string, (MultiSudokuProxy Proxy, SymbolSet Symbols, SimpleMultiSolver Solver)> _geometries = [];

    private static EngineJson Json => EngineJson.Default;

    #endregion

    #region Public properties and methods

    /// <summary>
    /// Solves by brute force. <paramref name="maxSolutions"/> of 2 answers "is this proper?": 0
    /// means unsolvable, 1 proper, 2 ambiguous.
    /// </summary>
    /// <returns>An <see cref="EngineSolve"/>.</returns>
    public string Solve(string geometry, string values, int maxSolutions = 2)
    {
        var (sudoku, solver) = Create(geometry, values);

        var clock = Stopwatch.StartNew();
        int count = solver.Solve(sudoku, maxSolutions);
        double elapsed = clock.Elapsed.TotalMilliseconds;

        return JsonSerializer.Serialize(new EngineSolve(
            count, sudoku.AsString('0'), sudoku.SolutionState.ToString(), solver.IterationCount, elapsed),
            Json.EngineSolve);
    }

    /// <summary>
    /// How many solutions there are, up to two — the count the server takes before it lets a
    /// uniqueness technique near a grid. See <see cref="SimpleMultiSolver.CountSolutions"/>.
    /// </summary>
    public int CountSolutions(string geometry, string values)
    {
        var (sudoku, solver) = Create(geometry, values);
        return solver.CountSolutions(sudoku);
    }

    /// <summary>
    /// The candidates the engine derives from the values alone, one string per cell in cell-id
    /// order; empty for a cell holding a value. What Fill marks writes.
    /// </summary>
    /// <returns>A JSON array of strings.</returns>
    public string Candidates(string geometry, string values)
    {
        var (sudoku, _) = Create(geometry, values);
        return JsonSerializer.Serialize(Position.Snapshot(sudoku).Candidates, Json.IReadOnlyListString);
    }

    /// <summary>
    /// What would help next, exactly as <c>PuzzleService.Hint</c> answers it: the same checks of
    /// the values and the marks against the solution, then the first instance of the cheapest
    /// technique, both through <see cref="HintFinder"/>.
    /// </summary>
    /// <param name="request">An <see cref="EngineHintRequest"/>.</param>
    /// <returns>An <see cref="EngineHint"/>, or <c>null</c> when there is nothing to say.</returns>
    /// <exception cref="ArgumentException">The marks do not fit the geometry.</exception>
    public string Hint(string geometry, string request)
    {
        var hint = JsonSerializer.Deserialize(request, Json.EngineHintRequest)
            ?? throw new ArgumentException("No hint request.", nameof(request));

        var (sudoku, solver) = Create(geometry, hint.Values);
        var marks = hint.Marks;

        if (marks is not null)
        {
            var symbols = Built(geometry).Symbols;

            if (marks.Count != sudoku.Cells.Count)
                throw new ArgumentException(
                    $"The geometry has {sudoku.Cells.Count} cells but marks for {marks.Count} were given.",
                    nameof(request));

            foreach (string cell in marks)
                foreach (char c in cell)
                    if (!symbols.Contains(c))
                        throw new ArgumentException($"'{c}' is not a symbol of the geometry.", nameof(request));
        }

        string? solution = null;
        if (!string.IsNullOrEmpty(hint.Clues))
        {
            var (clues, _) = Create(geometry, hint.Clues);
            if (solver.Solve(clues, 1) == 1)
                solution = clues.AsString('0');
        }

        var finding = HintFinder.Find(sudoku, hint.Values, solution, marks);
        if (finding is null)
            return "null";

        EngineStep? step = finding.Step is { } s
            ? new EngineStep(0, s.Strategy.Name, s.Strategy.Level.ToString(), s.Strategy.Priority,
                             s.Strategy.Type.ToString(),
                             [.. s.Changes.Select(c => new EngineChange(
                                 c.Cell.Id, c.Cell.Name, [.. c.Symbols.Select(x => x.ToString())]))])
            : null;

        return JsonSerializer.Serialize(
            new EngineHint(step, finding.WrongValues, finding.MissingCandidates,
                           finding.Step?.Pattern is { } pattern ? EngineAnnotations.From(pattern) : null,
                           finding.Step?.Pattern?.Note), Json.EngineHint);
    }

    /// <summary>
    /// A full human solve at full strength — what the server's analysis and rating run — reported
    /// as its headline. The uniqueness techniques take part only when the puzzle is proper, by the
    /// same rule the server keeps.
    /// </summary>
    /// <returns>An <see cref="EngineAnalysis"/>.</returns>
    public string Analyze(string geometry, string values)
    {
        var (sudoku, solver) = Create(geometry, values);
        bool proper = solver.CountSolutions(new MultiSudoku(sudoku, "probe")) == 1;

        var strategy = new HumanStrategy(SolverStrategyLevel.Expert, includeBacktracking: true,
                                         assumeUnique: proper);

        var clock = Stopwatch.StartNew();
        sudoku.Apply(strategy);
        double elapsed = clock.Elapsed.TotalMilliseconds;

        var metrics = SolveMetrics.From(strategy);

        return JsonSerializer.Serialize(new EngineAnalysis(
            metrics.Level.ToString(), metrics.MaxLevel.ToString(),
            sudoku.SolutionState == SolutionState.Solved, strategy.Path.Count,
            strategy.NumberOfBacktracking, metrics.TotalScore, elapsed, strategy.CountApplications(),
            metrics.Effort, metrics.DeductionCount, metrics.CellsLeft), Json.EngineAnalysis);
    }

    #endregion

    #region Private and protected members

    /// <exception cref="ArgumentException">The value string has the wrong length or an unknown
    /// symbol, or the recipe cannot be read.</exception>
    private (MultiSudoku Sudoku, SimpleMultiSolver Solver) Create(string geometry, string values)
    {
        var (proxy, symbols, solver) = Built(geometry);
        int cellCount = proxy.AllCells.Count();

        if (values.Length != cellCount)
            throw new ArgumentException(
                $"The geometry has {cellCount} cells but {values.Length} values were given.", nameof(values));

        foreach (char c in values)
            if (!symbols.Contains(c) && !symbols.IsNone(c))
                throw new ArgumentException($"'{c}' is not a symbol of the geometry.", nameof(values));

        return (new MultiSudoku(proxy, symbols, values, ""), solver);
    }

    /// <summary>
    /// The geometry a recipe describes, built the first time it is asked for. Building one is not
    /// free — a 5-cross is 369 cells and their partitions — and a client asks about one shape
    /// again and again.
    /// </summary>
    private (MultiSudokuProxy Proxy, SymbolSet Symbols, SimpleMultiSolver Solver) Built(string geometry)
    {
        var recipe = JsonSerializer.Deserialize(geometry, Json.GeometryRecipe)
            ?? throw new ArgumentException("No geometry.", nameof(geometry));

        if (_geometries.TryGetValue(recipe.Key, out var built))
            return built;

        var proxy = ProxyBuilder.BuildOfKind(
            recipe.Kind, new RowCol(recipe.BlockRows, recipe.BlockCols),
            recipe.Origins?.Select(o => new RowCol(o.Row, o.Col)).ToList());

        built = (proxy, new SymbolSet(proxy.Size), new SimpleMultiSolver(proxy));
        _geometries[recipe.Key] = built;
        return built;
    }

    #endregion
}
