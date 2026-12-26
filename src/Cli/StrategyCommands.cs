using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using SudokuLib.Engine;

namespace SudokuLib.Cli;

/// <summary>
/// Times the human solve technique by technique, to find out where a rating's time goes.
/// </summary>
public class StrategyCommands
{
    #region Fields

    /// <summary>How many of each bundled 9x9 corpus go in the default set.</summary>
    private const int PerCorpus = 25;

    #endregion

    #region Public properties and methods

    /// <summary>
    /// <c>strategy-bench</c>: solves every puzzle of a set at full strength, the way a rating does,
    /// with each technique wrapped in a clock.
    /// <para>
    /// The catalogue is the one a rating runs — every technique up to expert, then single
    /// backtracking over them — so what is timed is a technique where it actually sits in the
    /// sequence: called on every position where the cheaper ones found nothing. That is the cost
    /// that matters, and it is mostly the cost of finding nothing. Time inside backtracking's trial
    /// solves is charged to the techniques it ran, and reported apart from the main line.
    /// </para>
    /// <para>
    /// <c>--trace &lt;file&gt;</c> writes one line per puzzle with a hash of the whole solve path, so
    /// that two runs can be checked to have made exactly the same deductions in the same order.
    /// A change meant to make a technique faster must leave that file byte for byte the same.
    /// </para>
    /// </summary>
    public void Bench(Args args)
    {
        var set = args.String("data") is string data
            ? EngineBenchmark.Read(File.ReadAllText(data))
            : FromResources();

        var puzzles = set.Puzzles.AsEnumerable();
        if (args.String("only") is string only)
            puzzles = puzzles.Where(p => p.Name.Contains(only, StringComparison.OrdinalIgnoreCase));
        if (args.String("skip") is string skip)
            puzzles = puzzles.Where(p => !p.Name.Contains(skip, StringComparison.OrdinalIgnoreCase));
        int limit = args.Int("limit", -1);
        if (limit > 0)
            puzzles = puzzles.Take(limit);
        var chosen = puzzles.ToList();

        bool backtracking = !args.Flag("no-backtracking");
        bool verbose = args.Flag("verbose");

        var clock = new StrategyClock();
        var meta = Catalogue(clock, backtracking);
        var geometries = new Dictionary<string, (MultiSudokuProxy Proxy, SymbolSet Symbols)>();

        // the first solve pays for the JIT; left in, it would be charged to whichever technique
        // happened to be first to reach each code path
        if (chosen.Count > 0)
        {
            Build(chosen[0], geometries).Apply(meta);
            clock.Clear();
        }

        Console.WriteLine($"Solving {chosen.Count} puzzles, backtracking {(backtracking ? "on" : "off")}");

        var results = new List<(string Name, string Shape, double Ms, bool Solved, int Left, int Steps, string Hash)>();
        var total = Stopwatch.StartNew();

        foreach (var puzzle in chosen)
        {
            var sudoku = Build(puzzle, geometries);
            var timer = Stopwatch.StartNew();
            sudoku.Apply(meta);
            double ms = timer.Elapsed.TotalMilliseconds;

            bool solved = sudoku.SolutionState == SolutionState.Solved;
            results.Add((puzzle.Name, Shape(puzzle), ms, solved, meta.CellsLeft, meta.Steps.Count, Hash(meta)));

            if (verbose)
                Console.WriteLine($"  {puzzle.Name,-48} {ms,10:0.0} ms  {(solved ? "solved" : $"{meta.CellsLeft} left")}");
        }

        double wall = total.Elapsed.TotalMilliseconds;

        if (args.String("trace") is string trace)
            File.WriteAllLines(trace, results.Select(r => $"{r.Name}\t{r.Solved}\t{r.Left}\t{r.Steps}\t{r.Hash}"));

        PrintShapes(results.Select(r => (r.Shape, r.Ms, r.Solved)));
        PrintTechniques(clock, wall);
    }

    #endregion

    #region Private and protected members

    /// <summary>
    /// The catalogue a rating runs, every technique wrapped. Backtracking is handed the wrapped
    /// list, so the trial solves it runs are timed technique by technique too.
    /// </summary>
    private static MetaStrategy Catalogue(StrategyClock clock, bool backtracking)
    {
        List<ISolverStrategy> timed = [.. StrategyFactory.Create(maxLevel: SolverStrategyLevel.Expert)
                                                         .Select(s => new TimedStrategy(s, clock))];

        if (backtracking)
            timed.Add(new TimedStrategy(new SingleBacktrackingStrategy([.. timed]), clock));

        return new MetaStrategy("Timed human", timed, 1, false);
    }

    private static MultiSudoku Build(BenchmarkPuzzle puzzle,
                                     Dictionary<string, (MultiSudokuProxy Proxy, SymbolSet Symbols)> geometries)
    {
        var recipe = puzzle.Geometry;
        string key = $"{recipe.Kind}:{recipe.BlockRows}x{recipe.BlockCols}:" +
                     string.Join(';', (recipe.Origins ?? []).Select(o => $"{o.Row},{o.Col}"));

        if (!geometries.TryGetValue(key, out var built))
        {
            var proxy = ProxyBuilder.BuildOfKind(recipe.Kind, new RowCol(recipe.BlockRows, recipe.BlockCols),
                                                 recipe.Origins?.Select(o => new RowCol(o.Row, o.Col)).ToList());
            geometries[key] = built = (proxy, new SymbolSet(proxy.Size));
        }

        return new MultiSudoku(built.Proxy, built.Symbols, puzzle.Values, puzzle.Name);
    }

    /// <summary>
    /// Every deduction of the solve in order — technique, cell and symbols — folded into one hash.
    /// </summary>
    private static string Hash(MetaStrategy meta)
    {
        var text = new StringBuilder();
        foreach (var (change, strategy) in meta.Path)
            text.Append(strategy.Name).Append(':').Append(change.Cell.Id).Append(':')
                .Append(string.Concat(change.Symbols.Select(s => s.Value))).Append(';');

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..16];
    }

    private static string Shape(BenchmarkPuzzle puzzle)
    {
        var g = puzzle.Geometry;
        string size = $"{g.BlockRows * g.BlockCols}x{g.BlockRows * g.BlockCols}";
        return g.Kind switch
        {
            ProxyBuilder.StandardKind => size,
            ProxyBuilder.Cross5Kind => $"+{size}",
            _ => $"{g.Origins?.Count ?? 1}grid {size}",
        };
    }

    private static void PrintShapes(IEnumerable<(string Shape, double Ms, bool Solved)> results)
    {
        Console.WriteLine();
        Console.WriteLine($"{"shape",-12} {"count",5} {"solved",6} {"total ms",10} {"mean ms",9} {"max ms",9}");
        foreach (var group in results.GroupBy(r => r.Shape).OrderBy(g => g.Key))
            Console.WriteLine($"{group.Key,-12} {group.Count(),5} {group.Count(r => r.Solved),6} " +
                              $"{group.Sum(r => r.Ms),10:0} {group.Average(r => r.Ms),9:0.0} {group.Max(r => r.Ms),9:0.0}");
        Console.WriteLine($"{"all",-12} {results.Count(),5} {results.Count(r => r.Solved),6} " +
                          $"{results.Sum(r => r.Ms),10:0}");
    }

    private static void PrintTechniques(StrategyClock clock, double wall)
    {
        double timed = clock.Entries.Sum(e => e.MainSelf + e.TrialSelf);

        Console.WriteLine();
        Console.WriteLine($"{"technique",-28} {"calls",8} {"fired",6} {"self ms",9} {"us/call",9} " +
                          $"{"trial calls",11} {"trial ms",9} {"share",6}");

        foreach (var e in clock.Entries.OrderByDescending(e => e.MainSelf + e.TrialSelf))
        {
            double self = e.MainSelf + e.TrialSelf;
            int calls = e.MainCalls + e.TrialCalls;
            Console.WriteLine($"{e.Name,-28} {e.MainCalls,8} {e.MainFired,6} {e.MainSelf,9:0} " +
                              $"{(calls == 0 ? 0 : self * 1000 / calls),9:0.0} {e.TrialCalls,11} {e.TrialSelf,9:0} " +
                              $"{self / wall,6:P1}");
        }

        Console.WriteLine();
        Console.WriteLine($"wall {wall:0} ms, in techniques {timed:0} ms, outside them {wall - timed:0} ms");
    }

    private static BenchmarkSet FromResources()
    {
        var standard = new GeometryRecipe(ProxyBuilder.StandardKind, 3, 3);
        var cross = new GeometryRecipe(ProxyBuilder.Cross5Kind, 3, 3);

        List<BenchmarkPuzzle> puzzles = [];
        foreach (string subset in new[] { "easy", "medium", "hard", "very_hard" })
            puzzles.AddRange(SudokuFactory.LoadPuzzleStrings(PuzzleSet.OpenSudoku, subset, PerCorpus)
                .Select((values, i) => new BenchmarkPuzzle($"opensudoku {subset} #{i + 1}", standard, values)));

        puzzles.AddRange(SudokuFactory.LoadPuzzleStrings(PuzzleSet.MagicTourTop1465, limit: PerCorpus * 4)
            .Select((values, i) => new BenchmarkPuzzle($"top1465 #{i + 1}", standard, values)));

        string folder = ResourceLocator.Combine("5CrossMultiSudokus");
        var files = Directory.GetFiles(folder, "5CrossSudoku_*.txt");
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        puzzles.AddRange(files.Select(f => new BenchmarkPuzzle(
            Path.GetFileNameWithoutExtension(f), cross, File.ReadAllText(f).Trim())));

        return new BenchmarkSet(puzzles);
    }

    #endregion

    #region Nested types

    /// <summary>
    /// Where the time went, per technique. Self time excludes whatever a technique spent running
    /// other wrapped techniques, which only backtracking does.
    /// </summary>
    private sealed class StrategyClock
    {
        public sealed class Entry(string name)
        {
            public string Name { get; } = name;
            public int MainCalls, MainFired, TrialCalls;
            public double MainSelf, TrialSelf;
        }

        private readonly Dictionary<string, Entry> _entries = [];

        /// <summary>Time spent by the techniques running inside the current one, per open call.</summary>
        private readonly Stack<double> _children = [];

        public IEnumerable<Entry> Entries => _entries.Values;

        public void Clear() => _entries.Clear();

        public IEnumerable<CellSymbolGroup> Time(ISolverStrategy strategy, MultiSudoku sudoku)
        {
            bool inTrial = _children.Count > 0;
            _children.Push(0);

            long start = Stopwatch.GetTimestamp();
            var result = strategy.Apply(sudoku).ToList();
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

            double self = elapsed - _children.Pop();
            if (_children.Count > 0)
                _children.Push(_children.Pop() + elapsed);

            if (!_entries.TryGetValue(strategy.Name, out var entry))
                _entries[strategy.Name] = entry = new Entry(strategy.Name);

            if (inTrial)
            {
                entry.TrialCalls++;
                entry.TrialSelf += self;
            }
            else
            {
                entry.MainCalls++;
                entry.MainSelf += self;
                if (result.Count > 0)
                    entry.MainFired++;
            }

            return result;
        }
    }

    /// <summary>
    /// A technique with a clock around it, otherwise indistinguishable from the technique.
    /// </summary>
    private sealed class TimedStrategy(ISolverStrategy inner, StrategyClock clock) : ISolverStrategy
    {
        public string Name => inner.Name;
        public StrategyType Type => inner.Type;
        public SolverStrategyLevel Level => inner.Level;
        public int Priority => inner.Priority;
        public bool OnlyOneIteration => inner.OnlyOneIteration;
        public bool RequiresUniqueSolution => inner.RequiresUniqueSolution;

        public IEnumerable<CellSymbolGroup> Apply(MultiSudoku sudoku) => clock.Time(inner, sudoku);
    }

    #endregion
}
