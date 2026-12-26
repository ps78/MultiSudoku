namespace SudokuLib.Tests;

public class TestSimpleSolver
{
    private SymbolSet _symbols9 = new("123456789", "0.");
    private SymbolSet _symbols6 = new("123456", "0.");

    [Fact]
    public void TestSolve3x3Sudoku()
    {
        var sudoku = new Sudoku((3,3), "12.3.....4.5...6...7.....2.6..1..3....453.........8..9...45.1.........8......2..7",
            _symbols9).AsMultiSudoku();
        var solver = new SimpleMultiSolver(sudoku.Proxy);

        int solutionCount = solver.Solve(sudoku);

        solutionCount.Should().Be(1);
    }

    [Fact]
    public void TestGenerate3x2Sudoku()
    {
        var proxy = ProxyBuilder.BuildStandardMultiSudoku((3, 2));
        var solver = new SimpleMultiSolver(proxy);

        var sudoku = solver.CreateRandom(_symbols6).First();

        sudoku.Should().NotBeNull();
        solver.Solve(sudoku).Should().Be(1);
    }

    [Fact]
    public void TestGenerate3x3Sudokus()
    {
        var proxy = ProxyBuilder.BuildStandardMultiSudoku((3, 3));
        var solver = new SimpleMultiSolver(proxy);

        var sudoku = solver.CreateRandom(_symbols9).First();

        sudoku.Should().NotBeNull();
        solver.Solve(sudoku).Should().Be(1);
    }

    [Fact]
    public void TestSolveAcceptsAnEquivalentStructure()
    {
        // the solver is built from a proxy created by the builder, but the puzzle carries a
        // proxy regenerated from its own live objects. Both describe the same structure, so
        // the solver must accept the puzzle
        var solver = new SimpleMultiSolver(ProxyBuilder.BuildStandardMultiSudoku((3, 3)));
        var sudoku = new Sudoku((3, 3), "12.3.....4.5...6...7.....2.6..1..3....453.........8..9...45.1.........8......2..7",
            _symbols9).AsMultiSudoku();

        solver.Solve(sudoku).Should().Be(1);
    }

    [Fact]
    public void TestSolveRejectsADifferentStructure()
    {
        var solver = new SimpleMultiSolver(ProxyBuilder.BuildStandardMultiSudoku((3, 2)));
        var cross = new MultiSudoku(ProxyBuilder.Build5CrossMultiSudoku((3, 2)), _symbols6, "");

        var solve = () => solver.Solve(cross);

        solve.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void TestGenerate5xMultiSudoku()
    {
        var proxy = ProxyBuilder.Build5CrossMultiSudoku((3, 2));
        var solver = new SimpleMultiSolver(proxy);

        var sudoku = solver.CreateRandom(_symbols6).First();

        sudoku.Should().NotBeNull();
        solver.Solve(sudoku).Should().Be(1);
    }

    #region Digging to a difficulty

    /// <summary>
    /// The claim the whole easy band rests on: what the digger hands back needs nothing but
    /// singles, whatever else the catalogue might have found in it.
    /// </summary>
    [Fact]
    public void TestABeginnerPuzzleIsSolvedBySinglesAlone()
    {
        var solver = new SimpleMultiSolver(ProxyBuilder.BuildStandardMultiSudoku((3, 3)), seed: 1);

        foreach (var puzzle in solver.CreateTargeted(_symbols9, SolverStrategyLevel.Beginner).Take(5))
        {
            var metrics = Measure(puzzle, SolverStrategyLevel.Beginner, out var solved);

            solved.Should().Be(SolutionState.Solved);

            // hidden single is the dearest technique in the singles band, at 14
            metrics.MaxScore.Should().BeLessThanOrEqualTo(14,
                "a beginner puzzle must not need anything but a single");
        }
    }

    /// <summary>
    /// The digger never counts solutions — it relies on a completed singles solve being a proof of
    /// uniqueness. This is that proof, checked against the brute-force solver that used to do it.
    /// </summary>
    [Fact]
    public void TestADugPuzzleHasExactlyOneSolution()
    {
        var solver = new SimpleMultiSolver(ProxyBuilder.BuildStandardMultiSudoku((3, 3)), seed: 2);

        foreach (var puzzle in solver.CreateTargeted(_symbols9, SolverStrategyLevel.Beginner).Take(10))
            solver.Solve(new MultiSudoku(puzzle, "check")).Should().Be(1);
    }

    /// <summary>
    /// The same promise above the singles. A human solve that finishes proves uniqueness only when
    /// no step assumed it: a unique rectangle or a BUG on an ambiguous puzzle removes one of the
    /// solutions and the solve runs on to a full grid. The digger's oracle used to include them, and
    /// since reaching the advanced band by making a puzzle ambiguous is exactly what a uniqueness
    /// technique then "solves", 83 of the first 110 advanced daily and surprise puzzles went out
    /// with two solutions.
    /// </summary>
    [Theory]
    [InlineData(SolverStrategyLevel.Intermediate, 7)]
    [InlineData(SolverStrategyLevel.Advanced, 8)]
    [InlineData(SolverStrategyLevel.Advanced, 9)]
    public void TestAPuzzleDugAboveTheSinglesHasExactlyOneSolution(SolverStrategyLevel target, int seed)
    {
        var solver = new SimpleMultiSolver(ProxyBuilder.BuildStandardMultiSudoku((3, 3)), seed);

        foreach (var puzzle in solver.CreateTargeted(_symbols9, target).Take(3))
            solver.Solve(new MultiSudoku(puzzle, "check"), 2).Should().Be(1,
                $"a puzzle dug to {target} must be proper: {puzzle.AsString('0')}");
    }

    /// <summary>
    /// The trap itself, on the puzzle that exposed it — the advanced daily challenge of 2026-09-26.
    /// It has more than one solution, and the full human solver still fills it in, because a unique
    /// rectangle takes the uniqueness it is looking at for granted — and without the uniqueness
    /// techniques the same solver gets stuck, which is the answer the digger needs to hear.
    /// </summary>
    [Fact]
    public void TestAUniquenessTechniqueFinishesAnAmbiguousPuzzle()
    {
        const string givens =
            "040006030830002000069500010000030002000001000000058004200100700400000501580000000";
        var solver = new SimpleMultiSolver(ProxyBuilder.BuildStandardMultiSudoku((3, 3)));
        var puzzle = new Sudoku((3, 3), givens, _symbols9).AsMultiSudoku();

        solver.Solve(new MultiSudoku(puzzle, "count"), 2).Should().Be(2);

        var trusting = new HumanStrategy(SolverStrategyLevel.Expert, includeBacktracking: false);
        var assumed = new MultiSudoku(puzzle, "assumed");
        assumed.Apply(trusting);

        assumed.SolutionState.Should().Be(SolutionState.Solved);
        trusting.Steps.Should().Contain(step => step.Strategy.RequiresUniqueSolution);

        var sound = new HumanStrategy(SolverStrategyLevel.Expert, includeBacktracking: false,
                                      assumeUnique: false);
        var proven = new MultiSudoku(puzzle, "proven");
        proven.Apply(sound);

        proven.SolutionState.Should().NotBe(SolutionState.Solved);
        sound.Strategies.Should().NotContain(s => s.RequiresUniqueSolution);
    }

    /// <summary>
    /// The quick answers: a proper 9x9 is settled by the budgeted search and comes back filled in,
    /// and an ambiguous one is caught by it too, because a second solution turns up early.
    /// </summary>
    [Fact]
    public void TestCountingSolutionsAnswersAQuickSearch()
    {
        var solver = new SimpleMultiSolver(ProxyBuilder.BuildStandardMultiSudoku((3, 3)));

        var proper = new Sudoku((3, 3), "12.3.....4.5...6...7.....2.6..1..3....453.........8..9...45.1.........8......2..7",
            _symbols9).AsMultiSudoku();
        solver.CountSolutions(proper).Should().Be(1);
        proper.SolutionState.Should().Be(SolutionState.Solved);

        var ambiguous = new Sudoku((3, 3),
            "040006030830002000069500010000030002000001000000058004200100700400000501580000000",
            _symbols9).AsMultiSudoku();
        solver.CountSolutions(ambiguous).Should().Be(2);

        var contradictory = new Sudoku((3, 3), "11" + new string('.', 79), _symbols9).AsMultiSudoku();
        solver.CountSolutions(contradictory).Should().Be(0);
    }

    /// <summary>
    /// An advanced whirlwind — eight overlapping 9x9s — on which the brute-force search does not end
    /// in any time worth waiting for: proving there is no second solution means exhausting it, and it
    /// ran past five million nodes. The sound human solve settles it in seconds, which is what lets
    /// the store be checked and the builder rate such a puzzle at all.
    /// </summary>
    [Fact]
    public void TestCountingSolutionsFallsBackToASoundHumanSolve()
    {
        const string whirlwind =
            "091000000050030000800000000000005400700000800000009000000000005100000029032400060057" +
            "000000000000000010000006000000000000078000000900800000000900000000001400000000030010" +
            "000000400080200000500000590042000000000000000000302000080000001709040000003000200000" +
            "000036100100000000000000009002000000000300020000050008008000400500700080400008007003" +
            "000000000000000060010900900004020000309000000000600007600000040900300070070000006000" +
            "000000030000000000090000005000000000830806400001003000000000400065074000900052900080";
        RowCol[] origins = [new(0, 6), new(3, 12), new(6, 3), new(6, 18),
                            new(12, 0), new(12, 15), new(15, 6), new(18, 12)];

        var proxy = ProxyBuilder.BuildComposedMultiSudoku(new RowCol(3, 3), origins);
        var solver = new SimpleMultiSolver(proxy);
        var puzzle = new MultiSudoku(proxy, _symbols9, whirlwind, "whirlwind");
        var clock = System.Diagnostics.Stopwatch.StartNew();

        solver.CountSolutions(puzzle).Should().Be(1);

        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(60));
        puzzle.SolutionState.Should().Be(SolutionState.Solved);
        solver.IterationCount.Should().BeGreaterThan(SimpleMultiSolver.QuickCountBudget,
            "the budgeted search must have run out, or this is not testing the fallback");
    }

    /// <summary>
    /// The promise the beginner band makes: a puzzle dug for it can be finished with no pencil
    /// marks, so the solve uses nothing but full houses, cross-hatching and the line scan.
    /// </summary>
    [Fact]
    public void TestABeginnerDigNeedsNoPencilMarks()
    {
        var solver = new SimpleMultiSolver(ProxyBuilder.BuildStandardMultiSudoku((3, 3)), seed: 3);

        foreach (var puzzle in solver.CreateTargeted(_symbols9, SolverStrategyLevel.Beginner).Take(3))
        {
            var metrics = Measure(puzzle, SolverStrategyLevel.Beginner, out var solved);

            solved.Should().Be(SolutionState.Solved);
            metrics.MaxScore.Should().BeLessThanOrEqualTo(new HiddenSingleStrategy().Priority,
                "the beginner band is what a player can see without writing candidates down");
        }
    }

    /// <summary>
    /// A puzzle asked for at a level comes back at that level, rather than at whatever the dig
    /// happened to produce.
    /// </summary>
    [Theory]
    [InlineData(SolverStrategyLevel.Beginner)]
    [InlineData(SolverStrategyLevel.Intermediate)]
    [InlineData(SolverStrategyLevel.Advanced)]
    public void TestAPuzzleIsRatedAtTheLevelItWasDugFor(SolverStrategyLevel target)
    {
        var solver = new SimpleMultiSolver(ProxyBuilder.BuildStandardMultiSudoku((3, 3)), seed: 4);

        var puzzle = solver.CreateTargeted(_symbols9, target).First();

        // measured the way a stored rating is: the whole catalogue, not the band it was dug for
        var metrics = Measure(puzzle, SolverStrategyLevel.Expert, out var solved);

        solved.Should().Be(SolutionState.Solved);
        metrics.Level.Should().Be(target);
    }

    /// <summary>
    /// The complaint this was all for. Generating anything below expert on a cross used to mean
    /// waiting for one to turn up, with a brute-force solution count per clue underneath it.
    /// </summary>
    [Theory]
    [InlineData(SolverStrategyLevel.Beginner)]
    [InlineData(SolverStrategyLevel.Intermediate)]
    public void TestACrossPuzzleIsDugQuickly(SolverStrategyLevel target)
    {
        var solver = new SimpleMultiSolver(ProxyBuilder.Build5CrossMultiSudoku((3, 2)), seed: 5);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var puzzle = solver.CreateTargeted(_symbols6, target).First();

        clock.Stop();
        solver.Solve(new MultiSudoku(puzzle, "check")).Should().Be(1);
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(60));
    }

    /// <summary>
    /// <c>Minimize</c> walks the clues once rather than restarting after every removal. It has to
    /// still arrive somewhere minimal, which is what this says: nothing left in the puzzle can come
    /// out without admitting a second solution.
    /// </summary>
    [Fact]
    public void TestMinimizingLeavesNoRemovableClue()
    {
        var proxy = ProxyBuilder.BuildStandardMultiSudoku((3, 2));
        var solver = new SimpleMultiSolver(proxy, seed: 6);

        var puzzle = solver.CreateRandom(_symbols6).First();

        foreach (var clue in puzzle.Cells.Where(c => !c.Empty).ToArray())
        {
            var smaller = new MultiSudoku(puzzle, "smaller");
            smaller.Cells.First(c => c.Id == clue.Id).Value = smaller.Symbols[0];

            solver.Solve(smaller, 2).Should().Be(2,
                $"removing the clue at {clue.Id} must leave the puzzle improper");
        }
    }

    /// <summary>Rates a puzzle the way the application does, without disturbing it.</summary>
    private static SolveMetrics Measure(MultiSudoku puzzle, SolverStrategyLevel level,
                                        out SolutionState state)
    {
        var strategy = new HumanStrategy(level, includeBacktracking: false);
        var copy = new MultiSudoku(puzzle, "measured");

        copy.Apply(strategy);
        state = copy.SolutionState;

        return SolveMetrics.From(strategy);
    }

    #endregion
}
