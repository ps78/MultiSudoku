namespace SudokuLib.Engine;

/// <summary>
/// How to build a geometry: what <see cref="ProxyBuilder.BuildOfKind"/> takes, and what a stored
/// <c>Geometry</c> row's kind and parameters say. A client names a geometry by its recipe rather
/// than by its id, because the engine in a browser has no catalogue to look an id up in.
/// </summary>
/// <param name="Origins">Where each grid sits, in the order that names them, for a composed
/// geometry. Ignored by every other kind.</param>
public sealed record GeometryRecipe(string Kind, int BlockRows, int BlockCols, IReadOnlyList<GridOrigin>? Origins = null)
{
    /// <summary>One string per distinct geometry, to cache a built one under.</summary>
    internal string Key => Origins is null || Origins.Count == 0
        ? $"{Kind}:{BlockRows}x{BlockCols}"
        : $"{Kind}:{BlockRows}x{BlockCols}:{string.Join(';', Origins.Select(o => $"{o.Row},{o.Col}"))}";
}

/// <param name="Row">0-based row of the grid's top-left cell in the shared space.</param>
/// <param name="Col">0-based column of the same.</param>
public sealed record GridOrigin(int Row, int Col);

/// <summary>
/// What the Hint button sends: the server's <c>HintRequestDto</c> without the geometry id, which
/// the engine is handed as a recipe instead.
/// </summary>
public sealed record EngineHintRequest(string Values, string? Clues = null, IReadOnlyList<string>? Marks = null);

/// <summary>The server's <c>HintDto</c>, field for field, so a client can take either.</summary>
public sealed record EngineHint(EngineStep? Step, IReadOnlyList<int> WrongValues, IReadOnlyList<int> MissingCandidates,
                                EngineAnnotations? Pattern = null, string? Note = null);

/// <summary>The server's <c>AnnotationSetDto</c>, field for field.</summary>
public sealed record EngineAnnotations(
    IReadOnlyList<EngineCellAnnotation> Cells,
    IReadOnlyList<EngineCandidateAnnotation> Candidates,
    IReadOnlyList<EnginePartitionAnnotation> Partitions,
    IReadOnlyList<EngineLink> Links)
{
    /// <summary>The premise of one firing, flattened the way <c>TechniqueMapper.ToDto</c> does it.</summary>
    public static EngineAnnotations From(PatternInstance instance) => new(
        Cells: [.. instance.Cells.Select(n => new EngineCellAnnotation(n.Cell.Id, n.Role.ToString(), n.Note))],
        Candidates: [.. instance.Candidates.Select(n =>
            new EngineCandidateAnnotation(n.Cell.Id, n.Symbol.ToString(), n.Role.ToString(), n.Note))],
        Partitions: [.. instance.Partitions.Select(n => new EnginePartitionAnnotation(
            n.Partition.Id, n.Partition.Name, n.Partition.Type.ToString(),
            [.. n.Partition.Select(c => c.Id).Order()], n.Role.ToString(), n.Note))],
        Links: [.. instance.Links.Select(l => new EngineLink(
            l.From.Cell.Id, l.From.Symbol.ToString(), l.To.Cell.Id, l.To.Symbol.ToString(), l.Kind.ToString()))]);
}

/// <summary>The server's <c>CellAnnotationDto</c>, field for field.</summary>
public sealed record EngineCellAnnotation(int CellId, string Role, string? Note);

/// <summary>The server's <c>CandidateAnnotationDto</c>, field for field.</summary>
public sealed record EngineCandidateAnnotation(int CellId, string Symbol, string Role, string? Note);

/// <summary>The server's <c>PartitionAnnotationDto</c>, field for field.</summary>
public sealed record EnginePartitionAnnotation(int PartitionId, string Name, string Type,
                                               IReadOnlyList<int> CellIds, string Role, string? Note);

/// <summary>The server's <c>LinkDto</c>, field for field.</summary>
public sealed record EngineLink(int FromCellId, string FromSymbol, int ToCellId, string ToSymbol, string Kind);

/// <summary>The server's <c>SolveStepDto</c>, field for field.</summary>
public sealed record EngineStep(int Index, string Strategy, string Level, int Priority, string Type,
                                IReadOnlyList<EngineChange> Changes);

/// <summary>The server's <c>CellChangeDto</c>, field for field.</summary>
public sealed record EngineChange(int CellId, string CellName, IReadOnlyList<string> Symbols);

/// <summary>The server's <c>SolveResultDto</c>, field for field.</summary>
public sealed record EngineSolve(int SolutionCount, string Values, string State, ulong Iterations, double ElapsedMs);

/// <summary>
/// The headline of a human solve: enough to say how hard a puzzle is, what it took and how long it
/// took to find out, without the path.
/// </summary>
/// <param name="Applications">How often each technique was applied, as the stored rating's
/// <c>StrategyApplications</c> counts it — what the player's solution path shows for a puzzle
/// whose rating does not carry them.</param>
/// <param name="Effort">The total score over the deductions, as a stored rating's.</param>
/// <param name="CellsLeft">Cells the solve left empty; 0 when it finished.</param>
public sealed record EngineAnalysis(string Level, string MaxLevel, bool Solved, int StepCount,
                                    int BacktrackCount, int TotalScore, double ElapsedMs,
                                    IReadOnlyDictionary<string, int> Applications, double Effort,
                                    int DeductionCount, int CellsLeft);

/// <summary>A set of puzzles to time the engine on, the same file natively and in a browser.</summary>
public sealed record BenchmarkSet(IReadOnlyList<BenchmarkPuzzle> Puzzles);

public sealed record BenchmarkPuzzle(string Name, GeometryRecipe Geometry, string Values);

/// <summary>One timed call.</summary>
/// <param name="ElapsedMs">Measured inside the engine, around the whole call — building the
/// puzzle and writing the answer included, since a client pays for both.</param>
/// <param name="Detail">What came out, so two runs can be seen to have done the same work.</param>
public sealed record BenchmarkResult(string Puzzle, string Task, double ElapsedMs, string Detail);

/// <summary>
/// Every type the engine reads or writes, for a serialiser that needs no reflection: what keeps
/// the WebAssembly build trimmable.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(GeometryRecipe))]
[JsonSerializable(typeof(EngineHintRequest))]
[JsonSerializable(typeof(EngineHint))]
[JsonSerializable(typeof(EngineSolve))]
[JsonSerializable(typeof(EngineAnalysis))]
[JsonSerializable(typeof(BenchmarkSet))]
[JsonSerializable(typeof(BenchmarkPuzzle))]
[JsonSerializable(typeof(BenchmarkResult))]
[JsonSerializable(typeof(IReadOnlyList<BenchmarkResult>))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
public sealed partial class EngineJson : JsonSerializerContext;
