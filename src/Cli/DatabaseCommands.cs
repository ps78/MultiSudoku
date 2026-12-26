using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using Microsoft.EntityFrameworkCore;
using SudokuLib.Api.Services;
using SudokuLib.Data;
using SudokuLib.Data.Entities;
using SudokuLib.Data.Import;
using SudokuLib.Data.Repositories;

namespace SudokuLib.Cli;

/// <summary>
/// The verbs that maintain the puzzle store: filling it, rating what is in it, and saying what it
/// holds.
/// <para>
/// Separate from <see cref="Commands"/> because these reach past the Api layer straight at the
/// database, which is right for maintenance and wrong for reading. Listing and fetching puzzles is
/// <see cref="Commands.Library"/>'s job and goes through <see cref="PuzzleLibrary"/>, so the CLI and
/// the HTTP host see exactly the same thing.
/// </para>
/// </summary>
public class DatabaseCommands
{
    #region Public properties and methods

    /// <summary>
    /// Reads the bundled corpora into the database, creating it if it is not there.
    /// </summary>
    public async Task Import(Args args)
    {
        using var context = Open(args, out string path);

        var importers = args.String("source") is { } id
            ? new[] { CorpusCatalogue.Find(id) }
            : [.. CorpusCatalogue.Default];

        int limit = args.Int("limit", -1);
        var progress = args.Flag("verbose") ? new Progress<string>(Console.WriteLine) : null;

        Console.WriteLine($"database  {path}");

        var reports = await CorpusCatalogue.ImportAsync(context, importers, limit, progress);

        Console.WriteLine();
        Console.WriteLine($"{"CORPUS",-14} {"STATUS",-11} {"READ",8} {"ADDED",8} {"PRESENT",8} {"REJECTED",9} {"TIME",8}");

        foreach (var report in reports)
        {
            string status = report.Available ? "ok" : "not present";
            Console.WriteLine(
                $"{report.Source,-14} {status,-11} {report.Read,8} {report.Added,8} " +
                $"{report.AlreadyPresent,8} {report.Rejected,9} {report.ElapsedMs / 1000,7:F1}s");
        }

        if (args.Flag("rate"))
        {
            Console.WriteLine();
            await Rate(args);
            return;
        }

        int pending = await PendingCount(context);
        if (pending > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"{pending} puzzles have no rating from the current technique catalogue.");
            Console.WriteLine("Run 'multisudoku rate' to measure them.");
        }
    }

    /// <summary>
    /// Rates puzzles that have no rating from the current technique catalogue, filling in their
    /// solution while it is there.
    /// </summary>
    public async Task Rate(Args args)
    {
        using var context = Open(args, out _);

        int limit = args.Int("limit", 100);
        string? collection = args.String("collection");
        bool measureOptions = args.Flag("options");
        int workers = Math.Clamp(args.Int("parallel", Environment.ProcessorCount), 1, Environment.ProcessorCount);
        string catalogueHash = TechniqueMapper.CatalogueHash();

        var analyser = new PuzzleAnalyser(context, catalogueHash);
        var progress = args.Flag("verbose") ? new Progress<string>(id => Console.WriteLine($"  rated {id}")) : null;

        string scope = collection is null ? "the store" : $"'{collection}'";
        Console.WriteLine($"rating up to {limit} puzzles from {scope} against catalogue {catalogueHash} " +
                          $"on {workers} core{(workers == 1 ? "" : "s")}" +
                          (measureOptions ? ", counting the ways forward at each step" : ""));

        // Ctrl+C stops it; every rating is written as it is made, so the next run continues rather
        // than starting over.
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            Console.WriteLine("stopping after the puzzles in hand...");
            cancellation.Cancel();
        };

        var report = await analyser.AnalyseAsync(
            limit,
            Level(args),
            includeBacktracking: !args.Flag("no-backtracking"),
            progress,
            collection,
            measureOptions,
            workers,
            cancellation.Token);

        Console.WriteLine(
            $"rated {report.Rated} ({report.Solved} solved, {report.Ambiguous} without a unique " +
            $"solution, {report.Skipped} skipped) in {report.ElapsedMs / 1000:F1}s");

        // A stop leaves the rest of the batch in the queue, and what it did rate is already written.
        if (report.Cancelled)
            Console.WriteLine("stopped. Run again to carry on from here.");

        int pending = await PendingCount(context, collection);
        if (pending > 0)
            Console.WriteLine($"{pending} still to go.");
    }

    /// <summary>
    /// What the database holds.
    /// </summary>
    public async Task Status(Args args)
    {
        using var context = Open(args, out string path);

        string catalogueHash = TechniqueMapper.CatalogueHash();

        Console.WriteLine($"database   {path}");
        Console.WriteLine($"catalogue  {catalogueHash}");
        Console.WriteLine();
        Console.WriteLine($"geometries {await context.Geometries.CountAsync(),8}");
        Console.WriteLine($"types      {await context.PuzzleTypes.CountAsync(),8}");
        Console.WriteLine($"sources    {await context.Sources.CountAsync(),8}");
        Console.WriteLine($"puzzles    {await context.Puzzles.CountAsync(),8}");
        Console.WriteLine($"  solved   {await context.Puzzles.CountAsync(p => p.Solution != null),8}");
        // A rating is current only if both the techniques and the way they were turned into numbers
        // are this build's, so counting by catalogue alone would report ratings as current that the
        // queue below is about to hand back as work.
        int metricsVersion = Rating.CurrentMetricsVersion;
        int current = await context.Ratings.CountAsync(
            r => r.CatalogueHash == catalogueHash && r.MetricsVersion == metricsVersion);

        Console.WriteLine($"ratings    {await context.Ratings.CountAsync(),8}");
        Console.WriteLine($"  current  {current,8}");
        Console.WriteLine($"  stale    {await context.Ratings.CountAsync() - current,8}");
        Console.WriteLine($"unrated    {await PendingCount(context),8}");

        var collections = await context.Collections
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.Name, Count = c.Puzzles.Count })
            .ToListAsync();

        if (collections.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"{"COLLECTION",-22} {"PUZZLES",8}  NAME");
            foreach (var collection in collections)
                Console.WriteLine($"{collection.Id,-22} {collection.Count,8}  {collection.Name}");
        }

        await ShowUsers(args);
    }

    /// <summary>
    /// Fills in the interned technique set beside each rating, so that "which techniques did this
    /// solve use" becomes a question the store can answer.
    ///
    /// <para>
    /// Nothing is solved. <see cref="Rating.StrategyCounts"/> already records what the rating pass
    /// used; this reads it, maps the display names back to slugs and turns the set into a mask. A
    /// pass over three million rows is minutes of JSON, against days of re-rating.
    /// </para>
    /// <para>
    /// <c>--dry-run</c> measures without writing, and is worth running first: the design assumes the
    /// corpus draws on a few thousand distinct technique sets rather than millions, and that
    /// assumption is checkable from data already in the database.
    /// </para>
    /// </summary>
    public async Task BackfillTechniques(Args args)
    {
        using var context = Open(args, out string path);

        string catalogueHash = TechniqueMapper.CatalogueHash();
        int limit = args.Int("limit", -1);
        int batchSize = Math.Max(1, args.Int("batch", 10_000));
        bool dryRun = args.Flag("dry-run");

        Console.WriteLine($"database  {path}");
        Console.WriteLine($"catalogue {catalogueHash} ({TechniqueBits.Count} techniques)");
        Console.WriteLine(dryRun ? "dry run: measuring only" : $"writing in batches of {batchSize:N0}");
        Console.WriteLine();

        var counts = new Dictionary<long, int>();
        var sizes = new Dictionary<int, int>();
        long rows = 0, unsolved = 0, empty = 0, unmapped = 0, masked = 0, written = 0;
        var clock = Stopwatch.StartNew();

        // Paged by the surrogate key rather than by "still null", because the rows that end up with
        // no mask stay null for ever: asking for them again is how a resumable pass turns into one
        // that never finishes.
        int watermark = 0;

        while (limit < 0 || rows < limit)
        {
            int take = limit < 0 ? batchSize : Math.Min(batchSize, (int)(limit - rows));

            var batch = await context.Ratings
                .Where(r => r.CatalogueHash == catalogueHash && r.Id > watermark)
                .OrderBy(r => r.Id)
                .Take(take)
                .ToListAsync();

            if (batch.Count == 0)
                break;

            watermark = batch[^1].Id;

            foreach (var rating in batch)
            {
                rows++;

                long? mask = Rating.MaskOf(rating);
                if (mask is null)
                {
                    // Three ways to have no answer, counted apart because they mean different work:
                    // an unsolved solve never will have one, a rating from before the counts were
                    // kept needs re-rating, and an unmappable name means a technique was renamed.
                    if (!rating.Solved) unsolved++;
                    else if (rating.StrategyCounts.Count == 0) empty++;
                    else unmapped++;
                    continue;
                }

                masked++;
                counts[mask.Value] = counts.GetValueOrDefault(mask.Value) + 1;

                int size = BitOperations.PopCount((ulong)mask.Value);
                sizes[size] = sizes.GetValueOrDefault(size) + 1;

                if (rating.TechniqueMask != mask)
                {
                    rating.TechniqueMask = mask;
                    written++;
                }
            }

            if (!dryRun)
                await context.SaveChangesAsync();

            // The tracker is cleared rather than carried: holding three million ratings alive to
            // update ten thousand of them is how a resumable pass runs out of memory instead.
            context.ChangeTracker.Clear();

            Console.WriteLine($"  {rows,10:N0} rows  {counts.Count,8:N0} distinct sets  " +
                              $"{clock.Elapsed.TotalSeconds,6:F0}s");
        }

        Console.WriteLine();
        Console.WriteLine($"{"ratings at this catalogue",-38} {rows,12:N0}");
        Console.WriteLine($"{"  with a technique set",-38} {masked,12:N0}");
        Console.WriteLine($"{"  unsolved, so no set",-38} {unsolved,12:N0}");
        Console.WriteLine($"{"  rated before counts were kept",-38} {empty,12:N0}");
        Console.WriteLine($"{"  naming a technique this build has not",-38} {unmapped,12:N0}");
        Console.WriteLine();
        Console.WriteLine($"{"distinct technique sets",-38} {counts.Count,12:N0}");
        Console.WriteLine($"{(dryRun ? "  would be written" : "  written"),-38} {written,12:N0}");
        Console.WriteLine($"{"in",-38} {clock.Elapsed.TotalSeconds,11:F1}s");

        if (sizes.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"{"TECHNIQUES",10} {"RATINGS",12}");
            foreach (var size in sizes.OrderBy(s => s.Key))
                Console.WriteLine($"{size.Key,10} {size.Value,12:N0}");
        }

        if (counts.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"{"RATINGS",12}  COMMONEST SETS");
            foreach (var set in counts.OrderByDescending(s => s.Value).Take(8))
                Console.WriteLine($"{set.Value,12:N0}  {string.Join(", ", TechniqueBits.SlugsOf(set.Key))}");

            ReportTeachability(counts);
        }

        if (dryRun)
        {
            Console.WriteLine();
            Console.WriteLine("dry run: nothing written.");
        }
    }

    /// <summary>
    /// Counts the solutions of every stored puzzle, up to two, and names the ones that do not have
    /// exactly one.
    /// <para>
    /// Written after the digger shipped advanced puzzles with two solutions: a rating says nothing
    /// about that, because the human solver's uniqueness techniques assume the answer and so fill
    /// an ambiguous grid in as if it were proper. Only a brute-force count settles it. A collection
    /// larger than <see cref="VerifyCeiling"/> is skipped unless named with <c>--collection</c> —
    /// the players-forum corpus is three million puzzles of somebody else's, already vetted.
    /// </para>
    /// </summary>
    public async Task Verify(Args args)
    {
        using var context = Open(args, out string path);

        string? only = args.String("collection");
        int workers = Math.Clamp(args.Int("parallel", Environment.ProcessorCount), 1, Environment.ProcessorCount);
        string catalogueHash = TechniqueMapper.CatalogueHash();

        var collections = await context.Collections
            .Where(c => only == null || c.Id == only)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .Select(c => new { c.Id, Count = c.Puzzles.Count })
            .ToListAsync();

        if (only is not null && collections.Count == 0)
            throw new KeyNotFoundException($"No collection '{only}'.");

        var geometries = await context.PuzzleTypes
            .Include(t => t.Geometry)
            .ToDictionaryAsync(t => t.Id, t => t.Geometry);
        var shapes = new ConcurrentDictionary<string, (MultiSudokuProxy proxy, SymbolSet symbols)>();
        var solvers = new ConcurrentDictionary<string, ConcurrentBag<SimpleMultiSolver>>();

        Console.WriteLine($"database  {path}");
        Console.WriteLine();
        Console.WriteLine($"{"COLLECTION",-34} {"PUZZLES",8} {"PROPER",8} {"AMBIGUOUS",10} {"NONE",6} {"TIME",8}");

        var improper = new List<string>();

        foreach (var collection in collections)
        {
            if (only is null && collection.Count > VerifyCeiling)
            {
                Console.WriteLine($"{collection.Id,-34} {collection.Count,8}  skipped: name it with --collection");
                continue;
            }

            var puzzles = await context.CollectionPuzzles
                .Where(cp => cp.CollectionId == collection.Id)
                .Select(cp => new
                {
                    cp.Puzzle!.PublicId,
                    cp.Puzzle.Label,
                    cp.Puzzle.Givens,
                    cp.Puzzle.PuzzleTypeId,
                    Level = context.Ratings
                        .Where(r => r.PuzzleId == cp.PuzzleId && r.CatalogueHash == catalogueHash)
                        .Select(r => (SolverStrategyLevel?)r.Level)
                        .FirstOrDefault()
                })
                .ToListAsync();

            var clock = Stopwatch.StartNew();
            int proper = 0, ambiguous = 0, none = 0, skipped = 0;

            await Parallel.ForEachAsync(
                puzzles,
                new ParallelOptions { MaxDegreeOfParallelism = workers },
                (puzzle, _) =>
                {
                    var geometry = geometries.GetValueOrDefault(puzzle.PuzzleTypeId);
                    if (geometry is null || !GeometryFactory.CanBuild(geometry))
                    {
                        Interlocked.Increment(ref skipped);
                        return ValueTask.CompletedTask;
                    }

                    var (proxy, symbols) = shapes.GetOrAdd(geometry.Id, _ =>
                    {
                        var built = GeometryFactory.Build(geometry);
                        return (built, geometry.Symbols is { Length: > 0 } alphabet
                            ? new SymbolSet(alphabet)
                            : new SymbolSet(built.Size));
                    });

                    // one solver per core per shape: a solver keeps per-solve state
                    var pool = solvers.GetOrAdd(geometry.Id, _ => []);
                    var solver = pool.TryTake(out var rented) ? rented : new SimpleMultiSolver(proxy);

                    int count;
                    try
                    {
                        count = solver.CountSolutions(new MultiSudoku(proxy, symbols, puzzle.Givens, puzzle.PublicId));
                    }
                    finally
                    {
                        pool.Add(solver);
                    }

                    if (count == 1)
                    {
                        Interlocked.Increment(ref proper);
                        return ValueTask.CompletedTask;
                    }

                    if (count == 0)
                        Interlocked.Increment(ref none);
                    else
                        Interlocked.Increment(ref ambiguous);

                    lock (improper)
                        improper.Add($"{collection.Id,-34} {puzzle.PublicId}  {puzzle.Label ?? "-",-12} " +
                                     $"{puzzle.Level?.ToString().ToLowerInvariant() ?? "unrated",-13} {(count == 0 ? "no solution" : "2+ solutions")}");

                    return ValueTask.CompletedTask;
                });

            Console.WriteLine(
                $"{collection.Id,-34} {puzzles.Count,8} {proper,8} {ambiguous,10} {none,6} {clock.Elapsed.TotalSeconds,7:F1}s" +
                (skipped > 0 ? $"  ({skipped} of a shape this build cannot draw)" : ""));
        }

        Console.WriteLine();

        if (improper.Count == 0)
        {
            Console.WriteLine("every puzzle checked has exactly one solution.");
            return;
        }

        Console.WriteLine($"{improper.Count} puzzles without exactly one solution:");
        foreach (string line in improper.Order())
            Console.WriteLine($"  {line}");
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// The largest collection <see cref="Verify"/> checks without being asked by name.
    /// </summary>
    private const int VerifyCeiling = 100_000;

    /// <summary>
    /// What teaching mode would have to work with: for each technique, how many rated solves used
    /// it, and how many of those a player learning it could be given.
    ///
    /// <para>
    /// The second column is the one that matters, and it assumes the curriculum runs in the order
    /// the solver does — when you sit down to learn a technique you already know everything cheaper
    /// than it. Because the bit index *is* that order, "nothing harder than the one being learnt"
    /// is a single mask of the low bits.
    /// </para>
    /// </summary>
    private static void ReportTeachability(Dictionary<long, int> counts)
    {
        Console.WriteLine();
        Console.WriteLine($"{"USES",8} {"TEACHABLE",9}  TECHNIQUE");

        for (int index = 0; index < TechniqueBits.Count; index++)
        {
            long bit = 1L << index;

            // everything up to and including this technique
            long allowed = index == 63 ? -1 : (1L << (index + 1)) - 1;

            int uses = 0, teachable = 0;
            foreach (var (mask, ratings) in counts)
            {
                if ((mask & bit) == 0) continue;

                uses += ratings;
                if ((mask & ~allowed) == 0) teachable += ratings;
            }

            Console.WriteLine($"{uses,8} {teachable,9}  {TechniqueBits.Slugs[index]}");
        }
    }

    /// <summary>
    /// Opens the database named by <c>--db</c>, or the one <see cref="PuzzleDatabase.ResolvePath"/>
    /// finds, and brings it up to the current schema.
    /// <para>
    /// Public because <c>Program</c> builds one lazily for the verbs that read puzzles through the
    /// Api layer, and there should be one place that decides which file that is.
    /// </para>
    /// </summary>
    public static PuzzleDbContext Open(Args args, out string path)
    {
        path = args.String("db") is { } configured
            ? System.IO.Path.GetFullPath(configured)
            : PuzzleDatabase.ResolvePath();

        var context = PuzzleDatabase.Open(path);
        PuzzleDatabase.Migrate(context);

        return context;
    }

    /// <summary>
    /// The user store named by <c>--user-db</c>, or the one <see cref="UserDatabase.ResolvePath"/>
    /// finds. Resolved independently of the corpus: pointing <c>--db</c> at a second corpus is a
    /// question about puzzles, not a reason to go looking for a second set of players.
    /// </summary>
    public static string UserPath(Args args) =>
        args.String("user-db") is { } configured
            ? System.IO.Path.GetFullPath(configured)
            : UserDatabase.ResolvePath();

    /// <summary>
    /// What the user store holds, appended to <see cref="Status"/>.
    /// <para>
    /// Read without migrating, and skipped when the file is not there. Every other verb here may
    /// create the database it opens, because filling one is what they are for; saying what is in a
    /// store is not a reason to bring a second one into existence.
    /// </para>
    /// </summary>
    private static async Task ShowUsers(Args args)
    {
        string path = UserPath(args);

        Console.WriteLine();

        if (!File.Exists(path))
        {
            Console.WriteLine($"user store {path}");
            Console.WriteLine("           not created yet; the api host makes it on first start");
            return;
        }

        using var users = UserDatabase.Open(path);

        var players = await users.Players
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, Solved = p.Results.Count })
            .ToListAsync();

        Console.WriteLine($"user store {path}");
        Console.WriteLine($"players    {players.Count,8}");
        Console.WriteLine($"results    {await users.PlayerResults.CountAsync(),8}");

        if (players.Count == 0)
            return;

        Console.WriteLine();
        Console.WriteLine($"{"PLAYER",-22} {"SOLVED",8}  NAME");
        foreach (var player in players)
            Console.WriteLine($"{player.Id,-22} {player.Solved,8}  {player.Name}");
    }

    private static Task<int> PendingCount(PuzzleDbContext context, string? collectionId = null) =>
        new PuzzleRepository(context).CountNeedingRatingAsync(
            TechniqueMapper.CatalogueHash(), collectionId);

    private static SolverStrategyLevel Level(Args args) =>
        args.String("level") is { } raw && Enum.TryParse<SolverStrategyLevel>(raw, true, out var level)
            ? level
            : SolverStrategyLevel.Expert;

    #endregion
}
