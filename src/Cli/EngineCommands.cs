using SudokuLib.Engine;

namespace SudokuLib.Cli;

/// <summary>
/// The engine as a browser runs it (src/Engine, exported by src/Wasm), timed natively so the two
/// can be compared on the same work.
/// </summary>
public class EngineCommands
{
    #region Fields

    /// <summary>How many of magictour's hardest 9x9s go in the set beside the eighteen crosses.</summary>
    private const int NineByNineCount = 20;

    #endregion

    #region Public properties and methods

    /// <summary>
    /// <c>engine-bench</c>: times every task in <see cref="EngineBenchmark.Tasks"/> on every puzzle
    /// of the benchmark set, one call at a time, exactly as the browser page does.
    /// <para>
    /// The set is the eighteen 5-cross puzzles in <c>Resources/5CrossMultiSudokus</c> and the first
    /// twenty of magictour's top 1465 — read from <c>--data</c> when given, so that a native run
    /// and a browser run are certain to have worked on the same file. <c>--export</c> writes the
    /// set out, which is how the browser's copy is made.
    /// </para>
    /// </summary>
    public void Bench(Args args)
    {
        var set = args.String("data") is string data
            ? EngineBenchmark.Read(File.ReadAllText(data))
            : FromResources();

        if (args.String("export") is string export)
        {
            File.WriteAllText(export, EngineBenchmark.Write(set) + Environment.NewLine);
            Console.WriteLine($"Wrote {set.Puzzles.Count} puzzles to {export}");
            return;
        }

        var tasks = args.String("tasks") is string asked
            ? asked.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [.. EngineBenchmark.Tasks];

        var engine = new PuzzleEngine();

        // the first call of each kind pays for the JIT, which a browser's interpreter does not;
        // left in, it would be charged to whichever puzzle happened to come first
        var warmUp = set.Puzzles.First(p => p.Geometry.Kind == ProxyBuilder.StandardKind);
        foreach (string task in tasks)
            EngineBenchmark.Run(engine, warmUp, task);

        Console.WriteLine($"{"puzzle",-34} {"task",-6} {"ms",10}  detail");

        var results = new List<BenchmarkResult>();
        foreach (var puzzle in set.Puzzles)
        {
            foreach (string task in tasks)
            {
                var result = EngineBenchmark.Run(engine, puzzle, task);
                results.Add(result);
                Console.WriteLine($"{result.Puzzle,-34} {result.Task,-6} {result.ElapsedMs,10:0.0}  {result.Detail}");
            }
        }

        // the browser page shows these beside its own when it finds them next to the set
        if (args.String("json") is string json)
            File.WriteAllText(json, EngineBenchmark.WriteResults(results) + Environment.NewLine);

        Console.WriteLine();
        Console.WriteLine($"{"task",-6} {"shape",-6} {"count",5} {"total ms",10} {"mean ms",9} {"max ms",9}  slowest");

        foreach (var group in results.GroupBy(r => (r.Task, Shape: Shape(set, r.Puzzle))))
        {
            var slowest = group.MaxBy(r => r.ElapsedMs)!;
            Console.WriteLine($"{group.Key.Task,-6} {group.Key.Shape,-6} {group.Count(),5} " +
                              $"{group.Sum(r => r.ElapsedMs),10:0} {group.Average(r => r.ElapsedMs),9:0.0} " +
                              $"{slowest.ElapsedMs,9:0.0}  {slowest.Puzzle}");
        }
    }

    #endregion

    #region Private and protected members

    private static BenchmarkSet FromResources()
    {
        var cross = new GeometryRecipe(ProxyBuilder.Cross5Kind, 3, 3);
        var standard = new GeometryRecipe(ProxyBuilder.StandardKind, 3, 3);

        string folder = ResourceLocator.Combine("5CrossMultiSudokus");
        var files = Directory.GetFiles(folder, "5CrossSudoku_*.txt");
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        List<BenchmarkPuzzle> puzzles =
        [
            .. files.Select(f => new BenchmarkPuzzle(
                Path.GetFileNameWithoutExtension(f), cross, File.ReadAllText(f).Trim())),
            .. SudokuFactory.LoadPuzzleStrings(PuzzleSet.MagicTourTop1465, limit: NineByNineCount)
                .Select((values, i) => new BenchmarkPuzzle($"top1465 #{i + 1}", standard, values)),
        ];

        return new BenchmarkSet(puzzles);
    }

    private static string Shape(BenchmarkSet set, string puzzle) =>
        set.Puzzles.First(p => p.Name == puzzle).Geometry.Kind == ProxyBuilder.Cross5Kind ? "cross" : "9x9";

    #endregion
}
