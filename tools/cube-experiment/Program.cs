// Sudoku cube experiment: an N x N x N cube (N = box * box) in which every axis-aligned slice is a
// standard N x N Sudoku. 3N slices, every cell in three of them. See README.md for how to run it and
// docs/cube-plan.md for what was found with it.
//
// Usage:  dotnet run -c Release -- <command> [options]
//
//   structure                     build the cube, report its houses, check the formula cube
//   fill                          time brute-force fills: empty cube, one slice given, completions
//   count [--cap n]               count every solution cube (only feasible for --box 2)
//   minimal [--count n]           SimpleMultiSolver.CreateRandom: minimal puzzles (box 2 only)
//   targeted [--count n]          SimpleMultiSolver.CreateTargeted at each level (box 2 only)
//   dig <level> [--count n]       this file's digger over symmetry-moved formula cubes (any box)
//
//   --box b     box side, default 3 (the 9x9x9 cube); 2 gives the 4x4x4
//   --seed s    random seed, default 1
//
// Every puzzle is rated by Rate(): the full catalogue with the ways forward counted.

using System.Diagnostics;
using SudokuLib;
using SudokuLib.Build;
using SudokuLib.Interfaces;
using SudokuLib.POCOs;
using SudokuLib.Strategies;

string command = args.Length > 0 ? args[0] : "structure";
int box = Option("--box", 3);
int seed = Option("--seed", 1);
int count = Option("--count", 3);

var cube = new Cube(box);
Console.WriteLine($"{cube.N}x{cube.N}x{cube.N} cube: {cube.CellCount} cells, {cube.Describe()}");
Console.WriteLine($"formula cube is a solution: {cube.FormulaCube().SolutionState == SolutionState.Solved}");

switch (command)
{
    case "structure":
        break;

    case "fill":
        Fill();
        break;

    case "count":
    {
        int cap = Option("--cap", 1_000_000);
        var timer = Stopwatch.StartNew();
        int found = new SimpleMultiSolver(cube.Proxy).Solve(cube.Empty(), cap);
        Console.WriteLine($"solution cubes: {found}{(found == cap ? "+ (cap reached)" : "")}, " +
                          $"{timer.Elapsed.TotalSeconds:0.0} s");
        break;
    }

    case "minimal":
    case "targeted":
        Generate(command == "minimal");
        break;

    case "dig":
        Dig(Enum.Parse<SolverStrategyLevel>(args.Length > 1 ? args[1] : "Beginner", ignoreCase: true));
        break;

    default:
        Console.WriteLine($"unknown command '{command}' - see the header of Program.cs");
        return 1;
}
return 0;

// ---- commands -----------------------------------------------------------------------------------

// The brute-force solver cannot fill an empty 9x9x9 (it was still searching after 60 s, and
// CreateTargeted's own fill gives up after 20 x 250 000 steps), but completes one given slice in
// tens of milliseconds - and the formula's slice has more than one completion.
void Fill()
{
    Timed("fill the empty cube", () =>
    {
        var empty = cube.Empty();
        return $"{new SimpleMultiSolver(cube.Proxy).Solve(empty, 1)} solution, {empty.SolutionState}";
    });

    Timed("fill from the formula's slice z=1", () =>
    {
        var seeded = cube.WithFormulaSlice();
        return $"{new SimpleMultiSolver(cube.Proxy).Solve(seeded, 1)} solution, {seeded.SolutionState}";
    });

    Timed("completions of the formula's slice (2 = more than one)", () =>
        new SimpleMultiSolver(cube.Proxy).Solve(cube.WithFormulaSlice(), 2).ToString());

    // A random 9x9 as slice z=1: never completed within the limit in ~30 tries. Either most
    // Sudokus are not the face of any cube, or the search gets lost - undecided.
    var flatProxy = ProxyBuilder.BuildStandardMultiSudoku(new RowCol(box, box), "flat");
    var flatSolver = new SimpleMultiSolver(flatProxy, seed);
    var flat = flatSolver.CreateRandom(cube.Symbols).First();
    flatSolver.Solve(flat, 1);
    var flatIds = flatProxy.GetIndexMap<Cell>();
    Timed("fill from a random Sudoku as slice z=1", () =>
    {
        var seeded = cube.Empty();
        for (int r = 0; r < cube.N; r++)
            for (int c = 0; c < cube.N; c++)
                seeded.Cells[cube.Id(c, r, 0)].Value = flat.Cells[flatIds[$"{r + 1}-{c + 1}"]].Value;
        return $"{new SimpleMultiSolver(cube.Proxy).Solve(seeded, 1)} solution, {seeded.SolutionState}";
    });
}

// The repository's own generators. Fine on the 4x4x4; on the 9x9x9 both die in the empty fill.
void Generate(bool minimal)
{
    var solver = new SimpleMultiSolver(cube.Proxy, seed);
    SolverStrategyLevel[] levels = minimal
        ? [SolverStrategyLevel.Machine]
        : [SolverStrategyLevel.Beginner, SolverStrategyLevel.Intermediate,
           SolverStrategyLevel.Advanced, SolverStrategyLevel.Expert];

    foreach (var target in levels)
    {
        var source = minimal ? solver.CreateRandom(cube.Symbols) : solver.CreateTargeted(cube.Symbols, target);
        var timer = Stopwatch.StartNew();
        int made = 0;
        foreach (var puzzle in source)
        {
            Rate(puzzle, $"{(minimal ? "minimal" : $"asked {target}")} #{++made} ({timer.Elapsed.TotalMilliseconds:0} ms)");
            if (made >= count)
                break;
            timer.Restart();
        }
    }
}

// Removes clues from a full cube, in random order, while an oracle at the given level still solves
// it. The oracle has no uniqueness techniques and no backtracking, so a finished solve proves the
// puzzle proper - the rule SimpleMultiSolver.CreateTargeted keeps. The result is minimal with
// respect to that oracle, not necessarily minimal outright. One oracle solve per cell: ~16 ms each
// at beginner on the 9x9x9, ~30 at intermediate, 65-165 at advanced; expert did not finish one cube
// in 30 minutes.
void Dig(SolverStrategyLevel level)
{
    var rand = new Random(seed);
    var oracle = new HumanStrategy(level, includeBacktracking: false, assumeUnique: false);
    Console.WriteLine($"digging with a {level} oracle");

    for (int made = 1; made <= count; made++)
    {
        var timer = Stopwatch.StartNew();
        char[] values = cube.RandomSymmetricCube(rand).AsString('.').ToCharArray();

        int[] order = [.. Enumerable.Range(0, values.Length)];
        rand.Shuffle(order);
        foreach (int cell in order)
        {
            char kept = values[cell];
            values[cell] = '.';

            var trial = new MultiSudoku(cube.Proxy, cube.Symbols, new string(values), "trial");
            trial.Apply(oracle);
            if (trial.SolutionState != SolutionState.Solved)
                values[cell] = kept;
        }

        Rate(new MultiSudoku(cube.Proxy, cube.Symbols, new string(values), "dug"),
             $"#{made} dug in {timer.Elapsed.TotalSeconds:0.0} s");
    }
}

// ---- reporting ----------------------------------------------------------------------------------

// Rates a puzzle the way the store would, plus the two numbers the plan wants a cube's difficulty to
// use: how many moves the opening offers on average (MeanOptions, over the first
// SolveMetrics.OptionWindow = 20 deductions, tuned for a 9x9) and how many steps had exactly one move
// (ForcedStepCount).
// Both are counted only within the band of the technique that fired - see SolveMetrics.
void Rate(MultiSudoku puzzle, string heading)
{
    int clues = puzzle.Cells.Count(c => !c.Empty);

    var singles = new MultiSudoku(puzzle, "singles");
    singles.Apply(new HumanStrategy(SolverStrategyLevel.Beginner, false));

    var rated = new MultiSudoku(puzzle, "human");
    var human = new HumanStrategy(SolverStrategyLevel.Expert, false, measureOptions: true);
    var timer = Stopwatch.StartNew();
    rated.Apply(human);
    double ms = timer.Elapsed.TotalMilliseconds;
    var m = SolveMetrics.From(human);

    Console.WriteLine();
    Console.WriteLine($"{heading}: {clues} clues ({100.0 * clues / cube.CellCount:0.0}%), " +
                      $"{rated.SolutionState} at {m.Level} (hardest technique {m.MaxLevel}), " +
                      $"{m.DeductionCount} deductions, total score {m.TotalScore}, rated in {ms:0} ms");
    Console.WriteLine($"    beginner techniques alone leave {singles.Cells.Count(c => c.Empty)} cells; " +
                      $"opening options mean {m.MeanOptions:0.0}, fewest {m.MinOptions}, " +
                      $"steps with one move {m.ForcedStepCount}");
    Console.WriteLine("    " + string.Join(", ", human.CountApplications()
        .OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")));
    Console.WriteLine("    " + puzzle.AsString('.'));
}

void Timed(string what, Func<string> work, int seconds = 60)
{
    var timer = Stopwatch.StartNew();
    var task = Task.Run(work);
    Console.WriteLine(task.Wait(TimeSpan.FromSeconds(seconds))
        ? $"{what}: {task.Result}, {timer.Elapsed.TotalMilliseconds:0} ms"
        : $"{what}: no answer within {seconds} s");
}

int Option(string name, int fallback)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? int.Parse(args[i + 1]) : fallback;
}

/// <summary>
/// The cube as an engine geometry: one cell per (x, y, z), and 3N slices, each a standard
/// SudokuProxy of N rows, N columns and N boxes.
/// <para>
/// Slice orientation: a z-slice has row = y, col = x; a y-slice row = z, col = x; an x-slice
/// row = z, col = y. A line belongs to two slices. Lines along x are a Row in both, lines along z a
/// Column in both, and those are shared as one partition (the type is part of the key, as in
/// ProxyBuilder.MergeIdenticalPartitions). Lines along y are a Column in z-slices and a Row in
/// x-slices, so they stay two partitions over the same cells. That is forced, not chosen: every
/// slice direction has one Row direction, three slice directions make three Row occurrences, and pairing them up
/// needs an even number. Duplicates are sound but count one deduction twice.
/// </para>
/// <para>
/// No SetOrigin is called, so HasTopology is false: the engine solves it, nothing can draw it.
/// </para>
/// </summary>
sealed class Cube
{
    public readonly int B, N, CellCount;
    public readonly MultiSudokuProxy Proxy;
    public readonly SymbolSet Symbols;

    private readonly CellProxy[,,] _cells;
    private readonly Dictionary<string, int> _ids;

    public Cube(int box)
    {
        B = box;
        N = box * box;
        CellCount = N * N * N;
        Symbols = new SymbolSet(N);

        _cells = new CellProxy[N, N, N];
        for (int x = 0; x < N; x++)
            for (int y = 0; y < N; y++)
                for (int z = 0; z < N; z++)
                    _cells[x, y, z] = new CellProxy($"{x + 1}-{y + 1}-{z + 1}");

        var lines = new Dictionary<string, PartitionProxy>();
        PartitionProxy Line(PartitionType type, IEnumerable<CellProxy> members, string name)
        {
            var list = members.ToList();
            string key = type + ":" + string.Join('|', list.Select(c => c.Name).Order(StringComparer.Ordinal));
            if (!lines.TryGetValue(key, out var partition))
                lines[key] = partition = new PartitionProxy(name, type, list);
            return partition;
        }

        var slices = new List<SudokuProxy>();
        foreach (char axis in "xyz")
            for (int k = 0; k < N; k++)
            {
                string name = $"{axis}{k + 1}";
                var parts = new List<PartitionProxy>();
                for (int r = 0; r < N; r++)
                    parts.Add(Line(PartitionType.Row, Enumerable.Range(0, N).Select(c => At(axis, k, r, c)), $"{name} Row {r + 1}"));
                for (int c = 0; c < N; c++)
                    parts.Add(Line(PartitionType.Column, Enumerable.Range(0, N).Select(r => At(axis, k, r, c)), $"{name} Column {c + 1}"));
                for (int br = 0; br < B; br++)
                    for (int bc = 0; bc < B; bc++)
                        parts.Add(new PartitionProxy($"{name} Block {br + 1}-{bc + 1}", PartitionType.Block,
                            from r in Enumerable.Range(br * B, B)
                            from c in Enumerable.Range(bc * B, B)
                            select At(axis, k, r, c)));
                slices.Add(new SudokuProxy(name, new RowCol(B, B), parts));
            }

        Proxy = new MultiSudokuProxy(slices);
        _ids = Proxy.GetIndexMap<Cell>();
    }

    /// <summary>The cell at (x, y, z), 0-based, as an index into a MultiSudoku's cells.</summary>
    public int Id(int x, int y, int z) => _ids[_cells[x, y, z].Name];

    public string Describe()
    {
        var parts = Proxy.AllPartitions.ToList();
        return $"{Proxy.Sudokus.Count} slices, {parts.Count} partitions " +
               $"({parts.Count(p => p.Type == PartitionType.Row)} rows, " +
               $"{parts.Count(p => p.Type == PartitionType.Column)} columns, " +
               $"{parts.Count(p => p.Type == PartitionType.Block)} boxes)";
    }

    public MultiSudoku Empty() => new(Proxy, Symbols, "empty");

    /// <summary>
    /// A solution cube, 0-based value. Split each coordinate into band and position, x = B*x1 + x2;
    /// the value is the pair (v1, v2) over Z_B with v1 = x2 + y1 + z1 + z2 and v2 = x1 + y2 + z2.
    /// It is linear, so it is a solution exactly when each axis's map is invertible (lines) and the
    /// three "position" columns (1,0), (0,1), (1,1) are pairwise independent (boxes in each slice
    /// direction) - true for any B, which is why the 4x4x4 has one too.
    /// </summary>
    public int Formula(int x, int y, int z) =>
        B * ((x % B + y / B + z / B + z % B) % B) + (x / B + y % B + z % B) % B;

    public MultiSudoku FormulaCube()
    {
        var cube = Empty();
        for (int x = 0; x < N; x++)
            for (int y = 0; y < N; y++)
                for (int z = 0; z < N; z++)
                    cube.Cells[Id(x, y, z)].Value = Symbols[Formula(x, y, z) + 1];
        return cube;
    }

    /// <summary>The formula cube's slice z=1 alone.</summary>
    public MultiSudoku WithFormulaSlice()
    {
        var formula = FormulaCube();
        var seeded = Empty();
        for (int x = 0; x < N; x++)
            for (int y = 0; y < N; y++)
                seeded.Cells[Id(x, y, 0)].Value = formula.Cells[Id(x, y, 0)].Value;
        return seeded;
    }

    /// <summary>
    /// The formula cube moved by the cube's symmetries: digits relabelled, bands and the lines inside
    /// them shuffled on each axis, axes permuted. NOT a uniform sample of all cubes - it never leaves
    /// the formula's orbit, and other cubes exist (the formula's own slice has more than one
    /// completion). Generating truly random cubes is the open problem in docs/cube-plan.md.
    /// </summary>
    public MultiSudoku RandomSymmetricCube(Random rand)
    {
        int[] digits = [.. Enumerable.Range(0, N)];
        rand.Shuffle(digits);
        int[] px = BandPermutation(rand), py = BandPermutation(rand), pz = BandPermutation(rand);
        int[] axes = [0, 1, 2];
        rand.Shuffle(axes);

        var cube = Empty();
        for (int x = 0; x < N; x++)
            for (int y = 0; y < N; y++)
                for (int z = 0; z < N; z++)
                {
                    int[] moved = [px[x], py[y], pz[z]];
                    int value = digits[Formula(moved[axes[0]], moved[axes[1]], moved[axes[2]])];
                    cube.Cells[Id(x, y, z)].Value = Symbols[value + 1];
                }

        if (cube.SolutionState != SolutionState.Solved)
            throw new InvalidOperationException("A symmetry of the cube produced a non-solution.");
        return cube;
    }

    private CellProxy At(char axis, int k, int r, int c) => axis switch
    {
        'z' => _cells[c, r, k],
        'y' => _cells[c, k, r],
        _ => _cells[k, c, r],
    };

    private int[] BandPermutation(Random rand)
    {
        int[] bands = [.. Enumerable.Range(0, B)];
        rand.Shuffle(bands);
        var result = new List<int>();
        foreach (int band in bands)
        {
            int[] inner = [.. Enumerable.Range(0, B)];
            rand.Shuffle(inner);
            result.AddRange(inner.Select(i => band * B + i));
        }
        return [.. result];
    }
}
