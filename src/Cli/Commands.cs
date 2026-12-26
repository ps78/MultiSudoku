using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using SudokuLib.Api.Contracts;
using SudokuLib.Api.Services;
using SudokuLib.Data;
using SudokuLib.Data.Entities;

namespace SudokuLib.Cli;

/// <summary>
/// Implementations of the CLI verbs.
/// </summary>
/// <remarks>
/// The library, the writer and the miner arrive lazily because all three need a database, and most
/// verbs do not: opening one for <c>multisudoku strategies</c> would create a file nobody asked for.
/// </remarks>
public class Commands(GeometryCatalog catalog, PuzzleService puzzles, Lazy<PuzzleLibrary> library,
                      Lazy<PuzzleWriter> writer, Lazy<ExampleMiner> miner, Lazy<ExampleSelector> selector)
{
    #region Public properties and methods

    public void Geometries()
    {
        Console.WriteLine($"{"ID",-16} {"CELLS",6} {"GRIDS",6} {"EXTENT",9}  NAME");
        foreach (var g in catalog.GetSummaries())
            Console.WriteLine($"{g.Id,-16} {g.CellCount,6} {g.GridCount,6} " +
                              $"{$"{g.Extent.Row}x{g.Extent.Col}",9}  {g.Name}");
    }

    public void Strategies()
    {
        Console.WriteLine($"{"LEVEL",-13} {"PRIO",4} {"TYPE",-11} {"UNIQUE",6}  NAME");
        foreach (var s in puzzles.GetStrategies())
            Console.WriteLine($"{s.Level,-13} {s.Priority,4} {s.Type,-11} " +
                              $"{(s.RequiresUniqueSolution ? "yes" : ""),6}  {s.Name}");
    }

    /// <summary>
    /// Solves a puzzle step by step, printing each technique's premise on the board.
    ///
    /// This is the by-eye check on the evidence the strategies report: what is coloured here is
    /// exactly what a technique page will highlight, so a wrong-looking board here is a wrong page.
    /// </summary>
    public async Task Explain(Args args)
    {
        var (sudoku, geometryId) = await ResolveAsync(args);

        var collector = new EvidenceCollector();
        var catalogue = StrategyFactory.Create(
            maxLevel: Level(args)).WithEvidence(collector);

        string? only = args.String("technique");

        for (int step = 1; ; step++)
        {
            collector.Clear();

            ISolverStrategy? fired = null;
            foreach (var strategy in catalogue)
                if (sudoku.Apply(strategy).Count > 0)
                {
                    fired = strategy;
                    break;
                }

            if (fired is null)
            {
                Console.WriteLine("No technique applies. Stopped here.");
                break;
            }

            foreach (var instance in collector.Instances)
            {
                if (only is not null && TechniqueCatalogue.SlugOf(fired) != only)
                    continue;

                Console.WriteLine();
                Console.WriteLine($"--- step {step} " + new string('-', 50));
                EvidenceConsole.Print(sudoku, instance);
            }

            if (sudoku.SolutionState == SolutionState.Solved)
            {
                Console.WriteLine();
                Console.WriteLine($"Solved in {step} steps.");
                break;
            }
        }

        EvidenceConsole.Clear(sudoku);
        _ = geometryId;
    }

    /// <summary>
    /// Mines the bundled corpora for positions that demonstrate each technique and writes them to
    /// the example file the technique pages are built from, and to the practice boards.
    /// </summary>
    public void MineExamples(Args args)
    {
        string? collection = args.String("collection");
        if (collection == "all")
            collection = null;

        int limit = args.Int("limit", -1);
        int perTechnique = args.Int("per-technique", 2);
        int practice = args.Int("practice", ExampleSelector.PracticePerTechnique);
        var budget = TimeSpan.FromSeconds(args.Int("budget-seconds", 60));
        int branch = args.Int("branch", 0);
        bool verbose = args.Flag("verbose");

        var clock = Stopwatch.StartNew();
        Console.WriteLine("Mining...");

        var mined = miner.Value.Mine(collection, limit, budget, branch,
            cap: args.Int("cap", ExampleMiner.DefaultCap),
            branchLimit: args.Int("branch-limit", ExampleMiner.DefaultBranchLimit),
            progress: verbose ? name => Console.WriteLine($"  {name}") : null);

        Console.WriteLine($"{mined.Count} positions found in {clock.Elapsed.TotalSeconds:F1}s.");
        Console.WriteLine();

        if (args.Flag("dry-run"))
        {
            ReportYield(mined);
            return;
        }

        Console.WriteLine("Verifying and selecting...");
        int? maxVerified = args.OptionalInt("max-verified");
        var selection = selector.Value.Build(mined, perTechnique, practice, maxVerified,
            progress: verbose ? slug => Console.WriteLine($"  {slug}") : null);

        string path = args.String("out") ??
            ResourceLocator.Combine("techniques", "examples.json");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(selection.Examples, JsonOptions));

        // one file per technique, so a re-mine that changes one technique's boards changes one file
        string folder = Path.Combine(Path.GetDirectoryName(path)!, TechniqueLibrary.PracticeFolder);
        Directory.CreateDirectory(folder);

        long bytes = 0;
        foreach (var set in selection.Practice)
        {
            string file = Path.Combine(folder, $"{set.Slug}.json");
            File.WriteAllText(file, JsonSerializer.Serialize(set, JsonOptions));
            bytes += new FileInfo(file).Length;
        }

        Console.WriteLine();
        ReportSelection(selection.Examples, selection.Practice, practice);
        Console.WriteLine();
        Console.WriteLine($"Written to {path} ({new FileInfo(path).Length / 1024} KB) and " +
                          $"{folder} ({bytes / 1024} KB) " +
                          $"in {clock.Elapsed.TotalSeconds:F1}s.");
    }

    /// <summary>
    /// The collections in the store, or the puzzles of one of them.
    /// <para>
    /// A rating in brackets was measured against an older technique catalogue. The claimed column is
    /// whatever the corpus said before this engine looked at the puzzle, and the two disagreeing is
    /// the normal case rather than a fault: for the bundled cross puzzles they disagree 13 times out
    /// of 18.
    /// </para>
    /// <para>
    /// <c>--min-total-score</c> and <c>--max-total-score</c> bound what the measured solve cost, in
    /// full rather than as <c>--min-score</c>, because the metrics carry a <c>MaxScore</c> of their
    /// own and it means the hardest single technique rather than the ceiling of anything.
    /// </para>
    /// </summary>
    public async Task Library(Args args)
    {
        string? collection = args.At(0) ?? args.String("collection");
        int? minTotalScore = args.OptionalInt("min-total-score");
        int? maxTotalScore = args.OptionalInt("max-total-score");
        string? sort = args.String("sort");

        // a filter of any kind is a request for puzzles; only an unfiltered call is asking what
        // collections there are
        if (collection is null && args.String("difficulty") is null && args.String("type") is null &&
            minTotalScore is null && maxTotalScore is null && sort is null)
        {
            Console.WriteLine($"{"ID",-24} {"PUZZLES",8}  NAME");
            foreach (var c in await library.Value.GetCollectionsAsync())
                Console.WriteLine($"{c.Id,-24} {c.Count,8}  {c.Name}");

            return;
        }

        var page = await library.Value.ListAsync(new PuzzleFilterDto(
            CollectionId: collection,
            PuzzleTypeId: args.String("type"),
            Difficulty: args.String("difficulty"),
            MinTotalScore: minTotalScore,
            MaxTotalScore: maxTotalScore,
            Page: args.Int("page", 1),
            PageSize: args.Int("limit", 50),
            Sort: sort,
            Descending: args.Flag("desc")));

        // LEFT is only interesting where a solve stopped, and that is exactly when the scores are
        // not: it says how much of the grid the catalogue never reached
        Console.WriteLine(
            $"{"ID",-18} {"TYPE",-14} {"GIVENS",6} {"RATING",-16} {"TOTAL",6} {"LEFT",5}  CLAIMED");

        foreach (var p in page.Puzzles)
        {
            // brackets say "this is what an older catalogue thought", which is a thing a file name
            // could never tell you
            string rating = p.Rating is null ? "-"
                          : p.Rating.Current ? p.Rating.Label
                          : $"({p.Rating.Label})";

            // the number the score filter runs against, so a listing shows what it was narrowed by.
            // A rating from before the metrics existed carries none.
            string total = p.Rating?.Metrics is { } metrics ? metrics.TotalScore.ToString() : "-";

            // blank rather than 0 for a solve that finished: there is nothing left to report
            string left = p.Rating is { Solved: false, Metrics.CellsLeft: { } cellsLeft }
                ? cellsLeft.ToString()
                : "";

            Console.WriteLine(
                $"{p.Id,-18} {p.PuzzleTypeId,-14} {p.GivenCount,6} {rating,-16} {total,6} {left,5}  " +
                $"{p.SourceDifficulty ?? ""}");
        }

        Console.WriteLine();
        Console.WriteLine($"{page.Puzzles.Count} of {page.Total}");
    }

    public async Task Show(Args args)
    {
        var (sudoku, _) = await ResolveAsync(args);

        Console.WriteLine($"{sudoku.Name} - {sudoku.Cells.Count(c => c.Empty)} empty of {sudoku.Cells.Count} cells, state {sudoku.SolutionState}");
        if (args.Flag("marks"))
            sudoku.PrintMarks();
        else
            sudoku.Print();
    }

    public async Task Solve(Args args)
    {
        var (_, request) = await ResolveAsync(args);

        var result = puzzles.Solve(request, args.Int("max-solutions", 2));

        Console.WriteLine($"Solutions found: {result.SolutionCount}" +
                          (result.SolutionCount >= 2 ? " (or more - search stopped at the limit)" : ""));
        Console.WriteLine($"State: {result.State}");
        Console.WriteLine($"Iterations: {result.Iterations}, time: {result.ElapsedMs:0.00} ms");

        if (result.SolutionCount > 0)
        {
            var solved = puzzles.Create(request.GeometryId, result.Values, request.Name);
            solved.Print();
        }
    }

    public async Task Analyze(Args args)
    {
        var (_, request) = await ResolveAsync(args);

        Console.WriteLine("Solving with human techniques - this can take a while on cross puzzles...");
        var result = puzzles.Analyze(
            request, Level(args), !args.Flag("no-backtracking"), measureOptions: args.Flag("options"));

        var d = result.Difficulty;
        var m = d.Metrics;
        Console.WriteLine($"{(d.Solved ? "Solved" : "NOT solved")} in {result.ElapsedMs / 1000.0:0.00} s");
        Console.WriteLine($"Rated: {d.Level.ToLowerInvariant()}" +
                          (d.BacktrackCount > 0 ? $", guessed {d.BacktrackCount}x" : ""));
        Console.WriteLine($"Hardest technique needed: {d.MaxLevel} (score {m.MaxScore})");
        Console.WriteLine($"Total score: {m.TotalScore} over {m.DeductionCount} deductions" +
                          $" - {m.Effort:0.0} per deduction");
        Console.WriteLine($"Techniques used: {m.TechniqueCount}," +
                          $" longest stretch without a placement: {m.LongestEliminationRun}");
        Console.WriteLine($"Opening move scores {m.FirstMoveScore}," +
                          $" first placement needs {m.FirstPlacementScore}");

        if (m.MeanOptions is { } meanOptions)
            Console.WriteLine($"Ways forward: {meanOptions:0.00} on average over the opening," +
                              $" fewest {m.MinOptions}, forced {m.ForcedStepCount}x");

        Console.WriteLine($"Cells changed: {d.StepCount} over {result.Path.Count} steps\n");

        foreach (var (name, count) in d.StrategyCounts)
            Console.WriteLine($"  {count,5}x  {name}");

        if (args.Flag("path"))
        {
            Console.WriteLine();
            foreach (var step in result.Path)
            {
                string cells = string.Join(", ", step.Changes.Select(
                    c => $"{c.CellName}={string.Join('/', c.Symbols)}"));
                Console.WriteLine($"  {step.Index,4}. {step.Strategy} ({step.Level}): {cells}");
            }
        }

        if (!d.Solved)
        {
            var remaining = puzzles.Create(request.GeometryId, result.Puzzle.Values, request.Name);
            Console.WriteLine($"\n{remaining.Cells.Count(c => c.Empty)} cells left empty");
        }
    }

    /// <summary>
    /// Generates single-grid puzzles, keeping only those the human solver rates at the target
    /// level. Generation is an unbounded search: the solver produces random proper puzzles and
    /// everything that misses the target is discarded, so asking for a rare difficulty takes
    /// longer than asking for a common one.
    /// </summary>
    /// <summary>
    /// Generates single-grid puzzles at a target difficulty, printing each and storing it.
    /// <para>
    /// The rating the generator already computed is what gets stored: it had to solve the puzzle to
    /// decide whether it matched the target, and running that again in <c>multisudoku rate</c> would
    /// be work done twice to reach the same answer.
    /// </para>
    /// </summary>
    public async Task Generate(Args args)
    {
        RowCol blockSize = BlockSize(args);
        int wanted = args.Int("count", 1);
        var targetLevel = Level(args, SolverStrategyLevel.Advanced);
        bool backtracking = !args.Flag("no-backtracking");
        bool save = !args.Flag("no-save");

        var type = save ? await RequireTypeAsync(GeometryFactory.StandardKind, blockSize) : null;

        var symbols = new SymbolSet(blockSize.Product);
        var proxy = ProxyBuilder.BuildStandardMultiSudoku(blockSize);
        var solver = new SimpleMultiSolver(proxy);
        var humanStrategy = new HumanStrategy(targetLevel, backtracking);

        string run = RunReference("generate");
        int found = 0;
        int tried = 0;
        var sw = Stopwatch.StartNew();

        foreach (var generated in Source(solver, symbols, targetLevel, args))
        {
            tried++;

            var rated = new MultiSudoku(generated, "human");
            var puzzleTimer = Stopwatch.StartNew();
            rated.Apply(humanStrategy);
            double elapsed = puzzleTimer.Elapsed.TotalMilliseconds;

            // Matched on the label rather than on the hardest technique, which is what the api and
            // a listing both mean by a difficulty. They differ: effort can raise a level, so a
            // puzzle of nothing but singles can be an intermediate one, and a digger aiming at
            // intermediate hands back exactly that puzzle. Asking for the hardest technique instead
            // would have made that a miss and then never found anything else.
            bool matches = rated.SolutionState == SolutionState.Solved &&
                           SolveMetrics.From(humanStrategy).Level == targetLevel;
            if (!matches)
                continue;

            found++;
            Console.WriteLine($"--- {found}/{wanted} ({tried} generated, {sw.Elapsed.TotalSeconds:0.0} s) " +
                              $"{generated[0].FilledCells.Count} clues, " +
                              $"max {humanStrategy.MaxStrategyLevel}, guessed {humanStrategy.NumberOfBacktracking}x");
            Console.WriteLine(generated.AsString('0'));
            generated.Print();

            if (type is not null)
                await StoreAsync(type.Id, generated.AsString(PuzzleMapper.BlankChar),
                                 rated.AsString(PuzzleMapper.BlankChar),
                                 humanStrategy, rated.SolutionState, elapsed, run, args);

            if (found >= wanted)
                break;
        }
    }

    /// <summary>
    /// Generates 5-cross puzzles into the store.
    /// <para>
    /// These used to be written to <c>Resources/5CrossMultiSudokus</c> as a value string plus a
    /// workbook, named with a number taken from whatever was already in the directory and the
    /// difficulty the generator happened to measure. Both were load-bearing and neither was durable:
    /// the number depended on the directory's contents, and 13 of the 18 difficulties that scheme
    /// produced are now wrong. A row carries the same information without either problem, and
    /// <c>multisudoku export</c> makes the workbook when one is actually wanted.
    /// </para>
    /// </summary>
    public async Task GenerateCross(Args args)
    {
        string geometryId = args.String("geometry") ?? "cross5-9x9";
        int wanted = args.Int("count", 1);
        bool save = !args.Flag("no-save");

        var type = save ? await RequireTypeForGeometryAsync(geometryId) : null;

        var proxy = catalog.GetProxy(geometryId);
        var symbols = catalog.GetSymbols(geometryId);
        var solver = new SimpleMultiSolver(proxy);
        var strategy = new HumanStrategy(Level(args), includeBacktracking: true);

        string run = RunReference("generate-cross");
        int created = 0;

        foreach (var generated in Source(solver, symbols, Level(args), args))
        {
            var rated = new MultiSudoku(generated, "human");
            var timer = Stopwatch.StartNew();
            rated.Apply(strategy);
            double elapsed = timer.Elapsed.TotalMilliseconds;

            // The solution is stored whether or not the human techniques reached it, so this solves
            // a separate copy by brute force. It also keeps the old check that the generator did not
            // produce something unsolvable, which is a bug rather than a hard puzzle.
            var solved = new MultiSudoku(generated, "solution");
            solver.Solve(solved);
            if (solved.SolutionState != SolutionState.Solved)
                throw new InvalidOperationException(
                    $"An unsolvable puzzle was generated:\n{generated.AsString(PuzzleMapper.BlankChar)}");

            created++;

            if (type is null)
                Console.WriteLine(generated.AsString(PuzzleMapper.BlankChar));
            else
                await StoreAsync(type.Id, generated.AsString(PuzzleMapper.BlankChar),
                                 solved.AsString(PuzzleMapper.BlankChar),
                                 strategy, rated.SolutionState, elapsed, run, args);

            if (created >= wanted)
                break;
        }
    }

    /// <summary>
    /// Writes a bundled puzzle and its solution to a workbook.
    /// </summary>
    public async Task Export(Args args)
    {
        var (sudoku, request) = await ResolveAsync(args);
        string output = args.String("out") ?? $"{sudoku.Name}.xlsx";

        WriteWorkbook(sudoku, request.GeometryId, output);
        Console.WriteLine($"Wrote {Path.GetFullPath(output)}");
    }

    /// <summary>
    /// Times the brute-force solver over a corpus, in parallel, with one solver per thread.
    /// </summary>
    public void Benchmark(Args args)
    {
        var set = args.String("set", "opensudoku")!.ToLowerInvariant() switch
        {
            "opensudoku" => PuzzleSet.OpenSudoku,
            "magictour" => PuzzleSet.MagicTourTop1465,
            "playersforum" => PuzzleSet.PlayersForumHardest,
            var other => throw new ArgumentException($"Unknown corpus '{other}'.")
        };

        var loaded = SudokuFactory.LoadPuzzlesMulti(set, args.String("subset"), args.Int("limit", -1)).ToList();
        if (loaded.Count == 0)
        {
            Console.WriteLine("No puzzles loaded.");
            return;
        }

        int threads = args.Int("parallel", Environment.ProcessorCount);
        var proxy = catalog.GetProxy(GeometryCatalog.DefaultGeometryId);

        Console.WriteLine($"Solving {loaded.Count} puzzles from {set} on {threads} threads");

        var chunks = loaded
            .Chunk((int)Math.Ceiling((double)loaded.Count / threads))
            .Select(chunk => (solver: new SimpleMultiSolver(proxy), chunk))
            .ToList();

        var iterations = new ConcurrentBag<ulong>();
        var unsolved = new ConcurrentBag<int>();

        var sw = Stopwatch.StartNew();
        Parallel.ForEach(chunks, entry =>
        {
            ulong chunkIterations = 0;
            int chunkUnsolved = 0;
            foreach (var puzzle in entry.chunk)
            {
                if (entry.solver.Solve(puzzle) == 0) chunkUnsolved++;
                chunkIterations += entry.solver.IterationCount;
            }
            unsolved.Add(chunkUnsolved);
            iterations.Add(chunkIterations);
        });
        var runtime = sw.Elapsed;

        Console.WriteLine($"Done in {runtime.TotalSeconds:0.00} s, {unsolved.Sum()} unsolved");
        Console.WriteLine($"{loaded.Count / runtime.TotalSeconds:0} puzzles/sec, " +
                          $"{runtime.TotalMilliseconds / loaded.Count:0.00} ms each");
        Console.WriteLine($"{iterations.Sum(x => (double)x) / loaded.Count:0.0} iterations on average");
    }

    #endregion

    #region Private and protected members

    /// <summary>
    /// Builds the puzzle the command should act on, either from <c>--geometry</c> plus
    /// <c>--values</c> or from a stored puzzle's id.
    /// <para>
    /// A stored puzzle is named by its own id and nothing else. It used to take a collection and an
    /// index, which meant the same two arguments picked out a different puzzle after a corpus was
    /// re-read; an id is a property of the puzzle and survives that.
    /// </para>
    /// </summary>
    private async Task<(MultiSudoku sudoku, PuzzleRequestDto request)> ResolveAsync(Args args)
    {
        // positional form: show <puzzle-id>
        string? puzzleId = args.At(0) ?? args.String("puzzle");

        if (puzzleId is not null)
        {
            var dto = await library.Value.FindAsync(puzzleId)
                ?? throw new KeyNotFoundException(
                    $"No puzzle '{puzzleId}' in the store. 'multisudoku library <collection>' lists " +
                    "what is there; 'multisudoku import' fills an empty store.");

            var request = new PuzzleRequestDto(dto.GeometryId, dto.Values, dto.Name);
            return (puzzles.Create(request.GeometryId, request.Values, request.Name), request);
        }

        string geometryId = args.String("geometry", GeometryCatalog.DefaultGeometryId)!;
        string? values = args.String("values");

        if (values is null && args.String("file") is string file)
            values = new string([.. File.ReadAllText(file).Where(c => !char.IsWhiteSpace(c))]);

        if (values is null)
            throw new ArgumentException(
                "Give a puzzle with --values / --file, or a stored one with --puzzle <id>.");

        var directRequest = new PuzzleRequestDto(geometryId, values, args.String("name") ?? "puzzle");
        return (puzzles.Create(geometryId, values, directRequest.Name), directRequest);
    }

    /// <summary>
    /// Where a generating verb gets its puzzles: dug to the wanted level, or sampled and minimised.
    /// <para>
    /// Digging is the default below expert, because it is the only way to reach an easy puzzle in
    /// reasonable time and the only way at all on a figure of several overlapping grids. What it
    /// makes is not minimal — a dig stops on arrival at its band, so clues it could have gone on
    /// removing are still there, and that is the point. <c>--minimal</c> asks for the old generator
    /// at any level, for a caller who wants a puzzle with nothing redundant in it and is prepared to
    /// wait for the difficulty to turn up.
    /// </para>
    /// </summary>
    private static IEnumerable<MultiSudoku> Source(
        SimpleMultiSolver solver, SymbolSet symbols, SolverStrategyLevel level, Args args)
    {
        if (args.Flag("minimal") || level is SolverStrategyLevel.Expert or SolverStrategyLevel.Machine)
            return solver.CreateRandom(symbols);

        var options = TargetOptions.Default with
        {
            TargetGivens = args.String("givens") is { Length: > 0 } ? args.Int("givens", 0) : null,
        };

        return solver.CreateTargeted(symbols, level, options);
    }

    private static SolverStrategyLevel Level(Args args, SolverStrategyLevel fallback = SolverStrategyLevel.Expert)
    {
        string? raw = args.String("level");
        if (raw is null)
            return fallback;
        if (!Enum.TryParse<SolverStrategyLevel>(raw, ignoreCase: true, out var level))
            throw new ArgumentException(
                $"Unknown level '{raw}'. Use one of: {string.Join(", ", Enum.GetNames<SolverStrategyLevel>())}.");
        return level;
    }

    private static RowCol BlockSize(Args args)
    {
        string raw = args.String("block", "3x3")!;
        var parts = raw.Split('x', 'X');
        if (parts.Length != 2 || !int.TryParse(parts[0], out int rows) || !int.TryParse(parts[1], out int cols))
            throw new ArgumentException($"--block expects <rows>x<cols>, got '{raw}'.");
        return new RowCol(rows, cols);
    }

    /// <summary>
    /// Writes a puzzle next to its brute-force solution.
    /// </summary>
    private void WriteWorkbook(MultiSudoku sudoku, string geometryId, string path)
    {
        var solution = new MultiSudoku(sudoku, "");
        new SimpleMultiSolver(catalog.GetProxy(geometryId)).Solve(solution);

        new MultiSudokuExcelWriter().ToExcel(sudoku, path, solution);
    }

    /// <summary>
    /// The next free number in the generated-puzzle sequence.
    /// </summary>
    /// <summary>
    /// Stores one generated puzzle together with the rating the generator already measured, and says
    /// what happened to it.
    /// </summary>
    private async Task StoreAsync(
        string puzzleTypeId,
        string givens,
        string? solution,
        HumanStrategy strategy,
        SolutionState state,
        double elapsedMs,
        string run,
        Args args)
    {
        var (puzzle, added) = await writer.Value.StoreAsync(
            puzzleTypeId,
            givens,
            solution,
            sourceRef: run,
            collectionId: args.String("collection") ?? PuzzleWriter.DefaultCollectionId,
            collectionName: "Generated");

        var rating = await writer.Value.SaveRatingAsync(
            puzzle, strategy, state, elapsedMs, TechniqueMapper.CatalogueHash());

        // A generator can produce a grid that is already stored. Content is identity, so that is one
        // row rather than a duplicate, and saying so beats pretending something new was made.
        Console.WriteLine(added
            ? $"stored {puzzle.PublicId}  {rating.Label}"
            : $"already stored as {puzzle.PublicId}  {rating.Label}");
    }

    /// <summary>A reference that ties everything one generating run produced together.</summary>
    private static string RunReference(string command) =>
        $"{command}:{DateTime.UtcNow:yyyyMMdd-HHmmss}";

    /// <exception cref="KeyNotFoundException">The catalogue has no type for that shape.</exception>
    private async Task<PuzzleType> RequireTypeAsync(string kind, RowCol blockSize) =>
        await writer.Value.FindTypeAsync(kind, blockSize)
        ?? throw new KeyNotFoundException(
            $"The catalogue has no puzzle type on a {kind} geometry with {blockSize.Row}x{blockSize.Col} " +
            "blocks, so there is nothing to store a puzzle against. Seed one, or pass --no-save.");

    /// <exception cref="KeyNotFoundException">The catalogue has no type on that geometry.</exception>
    private async Task<PuzzleType> RequireTypeForGeometryAsync(string geometryId) =>
        await writer.Value.FindTypeForGeometryAsync(geometryId)
        ?? throw new KeyNotFoundException(
            $"The catalogue has no puzzle type built on geometry '{geometryId}', so there is nothing " +
            "to store a puzzle against. Seed one, or pass --no-save.");

    /// <summary>
    /// What the mining run found per technique, before anything is verified or chosen. This is the
    /// number to read before deciding how to handle the techniques a cheaper one always beats.
    /// </summary>
    private static void ReportYield(IReadOnlyList<MinedExample> mined)
    {
        var bySlug = mined.GroupBy(m => m.Slug).ToDictionary(g => g.Key, g => g.ToArray());

        // Found is what the miner recorded; distinct drops the same board reached twice; puzzles is
        // how many puzzles those come from; pictures is how many of them can be shown together
        // without two being the same picture by the selector's rule - one per puzzle, and none
        // that look alike - which is what decides whether a technique can have its examples and
        // its practice boards. Counted greedily, so it is a floor rather than the best possible.
        Console.WriteLine($"{"TECHNIQUE",-28} {"LEVEL",-13} {"SCORE",5} {"FOUND",6} {"DISTINCT",8} {"PUZZLES",7} {"PICTURES",8}");
        foreach (var strategy in StrategyFactory.Create())
        {
            string slug = TechniqueCatalogue.SlugOf(strategy);
            var found = bySlug.GetValueOrDefault(slug) ?? [];

            int distinct = found.Select(m => $"{m.Snapshot.Values}|{string.Concat(m.Snapshot.Candidates)}")
                                .Distinct().Count();
            int puzzles = found.Select(m => $"{m.Source.Collection}/{m.Source.Puzzle}").Distinct().Count();

            var pictures = new List<string>();
            foreach (var group in found.GroupBy(m => $"{m.Source.Collection}/{m.Source.Puzzle}"))
            {
                var board = group.Select(m => m.Snapshot.Values)
                                 .FirstOrDefault(v => !pictures.Any(p => ExampleSelector.LookAlike(p, v)));
                if (board is not null)
                    pictures.Add(board);
            }

            Console.WriteLine($"{slug,-28} {strategy.Level,-13} {strategy.Priority,5} " +
                              $"{found.Length,6} {distinct,8} {puzzles,7} {pictures.Count,8}");
        }
    }

    /// <summary>
    /// What actually shipped, and how strong each example's claim is.
    /// </summary>
    private static void ReportSelection(
        TechniqueExampleFileDto file, IReadOnlyList<TechniquePracticeFileDto> practice, int target)
    {
        var boards = practice.ToDictionary(p => p.Slug);

        Console.WriteLine($"{"TECHNIQUE",-28} {"COUNT",5}  {"PRACTICE",8} {"PUZZLES",7}  MINIMALITY");
        foreach (var technique in file.Techniques)
        {
            var positions = boards.TryGetValue(technique.Slug, out var set) ? set.Positions : [];

            string tiers = technique.Examples.Count + positions.Count == 0
                ? "-"
                : string.Join(", ", technique.Examples.Select(e => e.Minimality)
                    .Concat(positions.Select(p => p.Minimality))
                    .GroupBy(m => m)
                    .Select(g => $"{g.Count()} {g.Key.ToLowerInvariant()}"));

            int puzzles = positions.Select(p => $"{p.Source.Collection}/{p.Source.Puzzle}").Distinct().Count();
            // a technique short of its count is one the corpus could not give that many different
            // boards; the tests refuse the files until it is fixed, so say so here first
            string shortfall = positions.Count < target ? $"  << {target - positions.Count} short" : "";

            Console.WriteLine($"{technique.Slug,-28} {technique.Examples.Count,5}  " +
                              $"{positions.Count,8} {puzzles,7}  {tiers}{shortfall}");
        }

        int missing = file.Techniques.Count(t => t.Examples.Count == 0);
        if (missing > 0)
            Console.WriteLine($"\n{missing} technique(s) have no example. Those need a handmade position.");
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // the file is a generated asset that is read by a machine and committed to git; indenting
        // it triples the size for a diff nobody reads line by line anyway
        WriteIndented = false,
    };

    #endregion
}
