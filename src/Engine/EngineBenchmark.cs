namespace SudokuLib.Engine;

/// <summary>
/// Times the engine on a fixed set of puzzles, one call at a time, so that the same file run
/// natively (<c>multisudoku engine-bench</c>) and in a browser (src/Wasm's page) gives numbers that
/// can be laid side by side.
/// <para>
/// One call at a time rather than a loop over the set, because a browser page has to hand control
/// back between calls to stay alive and show progress; the native runner walks it the same way so
/// that both pay for the same things.
/// </para>
/// </summary>
public static class EngineBenchmark
{
    #region Fields

    /// <summary>
    /// What can be timed. <c>solve</c> is the brute-force proof that a puzzle is proper — what
    /// Check and the builder lean on. <c>hint</c> is a Hint pressed on the untouched puzzle: the
    /// solution found to check the board against, then the cheapest deduction. <c>human</c> is a
    /// full human solve at full strength, which is what analysis and rating cost and the ceiling of
    /// any one hint on the same puzzle.
    /// </summary>
    public static readonly IReadOnlyList<string> Tasks = ["solve", "hint", "human"];

    private static EngineJson Json => EngineJson.Default;

    /// <summary>The set is committed, and one puzzle to a line is what makes it diffable.</summary>
    private static readonly EngineJson Indented = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    });

    #endregion

    #region Public properties and methods

    /// <summary>Reads a set written by <see cref="Write"/>.</summary>
    public static BenchmarkSet Read(string json) =>
        JsonSerializer.Deserialize(json, Json.BenchmarkSet)
        ?? throw new ArgumentException("No benchmark set.", nameof(json));

    /// <summary>Writes a set, for the browser to fetch.</summary>
    public static string Write(BenchmarkSet set) => JsonSerializer.Serialize(set, Indented.BenchmarkSet);

    /// <summary>Writes the results of a run, for a browser run to be compared against.</summary>
    public static string WriteResults(IReadOnlyList<BenchmarkResult> results) =>
        JsonSerializer.Serialize(results, Indented.IReadOnlyListBenchmarkResult);

    /// <summary>
    /// Times one task on one puzzle.
    /// </summary>
    /// <exception cref="ArgumentException">A task not in <see cref="Tasks"/>.</exception>
    public static BenchmarkResult Run(PuzzleEngine engine, BenchmarkPuzzle puzzle, string task)
    {
        string geometry = JsonSerializer.Serialize(puzzle.Geometry, Json.GeometryRecipe);
        var clock = Stopwatch.StartNew();

        string answer = task switch
        {
            "solve" => engine.Solve(geometry, puzzle.Values),
            "hint" => engine.Hint(geometry, JsonSerializer.Serialize(
                new EngineHintRequest(puzzle.Values, puzzle.Values), Json.EngineHintRequest)),
            "human" => engine.Analyze(geometry, puzzle.Values),
            _ => throw new ArgumentException($"Unknown task '{task}'. Known: {string.Join(", ", Tasks)}.", nameof(task))
        };

        double elapsed = clock.Elapsed.TotalMilliseconds;
        return new BenchmarkResult(puzzle.Name, task, elapsed, Summarise(task, answer));
    }

    /// <summary><see cref="Run(PuzzleEngine, BenchmarkPuzzle, string)"/> as JSON in and out, for the browser.</summary>
    public static string Run(PuzzleEngine engine, string puzzle, string task)
    {
        var parsed = JsonSerializer.Deserialize(puzzle, Json.BenchmarkPuzzle)
            ?? throw new ArgumentException("No puzzle.", nameof(puzzle));

        return JsonSerializer.Serialize(Run(engine, parsed, task), Json.BenchmarkResult);
    }

    #endregion

    #region Private and protected members

    /// <summary>A few words on what a call answered, enough to see two runs agree.</summary>
    private static string Summarise(string task, string answer)
    {
        if (answer == "null")
            return "nothing";

        switch (task)
        {
            case "solve":
                var solve = JsonSerializer.Deserialize(answer, Json.EngineSolve)!;
                return $"{solve.SolutionCount} solution(s), {solve.Iterations} nodes";

            case "hint":
                var hint = JsonSerializer.Deserialize(answer, Json.EngineHint)!;
                return hint.Step is { } step
                    ? $"{step.Strategy}, {step.Changes.Count} cell(s)"
                    : $"{hint.WrongValues.Count} wrong, {hint.MissingCandidates.Count} missing";

            default:
                var analysis = JsonSerializer.Deserialize(answer, Json.EngineAnalysis)!;
                return $"{(analysis.Solved ? "solved" : "stalled")} {analysis.Level}, " +
                       $"{analysis.StepCount} steps, {analysis.BacktrackCount} guesses";
        }
    }

    #endregion
}
