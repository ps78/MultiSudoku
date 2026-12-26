namespace SudokuLib.Api.Tests;

public class TestPuzzleService
{
    /// <summary>A proper 9x9 puzzle with exactly one solution.</summary>
    private const string ProperPuzzle =
        "040000000000000000200057009009548201020716903000392050006984127492671835718235694";

    /// <summary>The same puzzle with its only clue in cell 1 removed, leaving it ambiguous.</summary>
    private const string EmptyPuzzle =
        "000000000000000000000000000000000000000000000000000000000000000000000000000000000";

    private readonly GeometryCatalog _catalog = new();
    private readonly PuzzleService _service;

    public TestPuzzleService()
    {
        _service = new PuzzleService(_catalog, new SolverPool(_catalog));
    }

    [Fact]
    public void TestCreateEmptyPuzzle()
    {
        var sudoku = _service.Create("standard-9x9");

        sudoku.Cells.Should().HaveCount(81);
        sudoku.Cells.Should().OnlyContain(c => c.Empty);
    }

    [Fact]
    public void TestCreateRejectsWrongLength()
    {
        var act = () => _service.Create("standard-9x9", "123");

        act.Should().Throw<ArgumentException>().WithMessage("*81 cells but 3 values*");
    }

    [Fact]
    public void TestCreateRejectsUnknownSymbol()
    {
        string values = new string('Z', 81);

        var act = () => _service.Create("standard-9x9", values);

        act.Should().Throw<ArgumentException>().WithMessage("*not a symbol*");
    }

    [Fact]
    public void TestCreateRejectsUnknownGeometry()
    {
        var act = () => _service.Create("standard-7x7", EmptyPuzzle);

        act.Should().Throw<KeyNotFoundException>();
    }

    [Fact]
    public void TestDescribeFillsCandidates()
    {
        var puzzle = _service.Describe(new PuzzleRequestDto("standard-9x9", ProperPuzzle, "test"));

        puzzle.State.Should().Be("Open");
        puzzle.Cells.Should().NotBeNull();
        puzzle.Values.Should().Be(ProperPuzzle);

        // clues are reported as givens and carry no candidates
        puzzle.Givens.Should().HaveCount(ProperPuzzle.Count(c => c != '0'));
        foreach (var cell in puzzle.Cells!.Where(c => c.Given))
        {
            cell.Value.Should().NotBeNull();
            cell.Candidates.Should().BeEmpty();
        }

        // every empty cell must keep at least one candidate in a solvable puzzle
        puzzle.Cells!.Where(c => c.Value is null).Should().OnlyContain(c => c.Candidates.Count > 0);
    }

    [Fact]
    public void TestSolveFindsTheSingleSolution()
    {
        var result = _service.Solve(new PuzzleRequestDto("standard-9x9", ProperPuzzle));

        result.SolutionCount.Should().Be(1);
        result.State.Should().Be("Solved");
        result.Values.Should().NotContain("0");
    }

    [Fact]
    public void TestSolveStopsAtTheSolutionLimit()
    {
        // an empty grid has billions of solutions; the search must stop at the limit rather than
        // enumerate them
        var result = _service.Solve(new PuzzleRequestDto("standard-9x9", EmptyPuzzle));

        result.SolutionCount.Should().Be(2);
    }

    [Fact]
    public void TestSolveReportsAnUnsolvablePuzzle()
    {
        // two 1s in the first row
        string contradictory = "11" + new string('0', 79);

        var result = _service.Solve(new PuzzleRequestDto("standard-9x9", contradictory));

        result.SolutionCount.Should().Be(0);
    }

    [Fact]
    public void TestAnalyzeSolvesAndReportsThePath()
    {
        var result = _service.Analyze(new PuzzleRequestDto("standard-9x9", ProperPuzzle));

        result.Difficulty.Solved.Should().BeTrue();
        result.Puzzle.Values.Should().NotContain("0");
        result.Path.Should().NotBeEmpty();

        // the path is grouped into steps, so there are never more steps than deductions
        result.Path.Should().HaveCountLessThanOrEqualTo(result.Difficulty.StepCount);
        result.Path.Sum(s => s.Changes.Count).Should().Be(result.Difficulty.StepCount);

        // step indices are contiguous from 0, which the UI relies on for selection
        result.Path.Select(s => s.Index).Should().Equal(Enumerable.Range(0, result.Path.Count));

        // the counts must agree with the path
        result.Difficulty.StrategyCounts.Values.Sum().Should().Be(result.Difficulty.StepCount);
    }

    /// <summary>
    /// The advanced daily challenge of 2026-09-26, which has more than one solution. With the
    /// uniqueness techniques a solve finishes it — a unique rectangle removes one of the answers —
    /// so the builder's Check only lets them in once a count has said the puzzle is proper.
    /// </summary>
    [Fact]
    public void TestAnalyzeDoesNotAssumeAnAmbiguousPuzzleIsUnique()
    {
        const string ambiguous =
            "040006030830002000069500010000030002000001000000058004200100700400000501580000000";

        _service.HasOneSolution("standard-9x9", _service.Create("standard-9x9", ambiguous))
            .Should().BeFalse();

        var result = _service.Analyze(new PuzzleRequestDto("standard-9x9", ambiguous),
                                      includeBacktracking: false);

        result.Difficulty.Solved.Should().BeFalse();
        result.Difficulty.StrategyCounts.Keys.Should().NotContain(
            StrategyFactory.Create().Where(s => s.RequiresUniqueSolution).Select(s => s.Name));
    }

    [Fact]
    public void TestHasOneSolutionSaysSoForAProperPuzzle()
    {
        _service.HasOneSolution("standard-9x9", _service.Create("standard-9x9", ProperPuzzle))
            .Should().BeTrue();
        _service.HasOneSolution("standard-9x9", _service.Create("standard-9x9", EmptyPuzzle))
            .Should().BeFalse();
    }

    [Fact]
    public void TestAnalyzeMarksTheOriginalCluesAsGivens()
    {
        var result = _service.Analyze(new PuzzleRequestDto("standard-9x9", ProperPuzzle));

        // the board is full afterwards, but only the original clues are givens
        result.Puzzle.Givens.Should().HaveCount(ProperPuzzle.Count(c => c != '0'));
    }

    [Fact]
    public void TestHintReturnsTheFirstApplicableStep()
    {
        var hint = _service.Hint(new HintRequestDto("standard-9x9", ProperPuzzle));

        hint.Should().NotBeNull();
        hint!.Step.Should().NotBeNull();
        hint.Step!.Changes.Should().NotBeEmpty();
        hint.Step.Index.Should().Be(0);
        hint.WrongValues.Should().BeEmpty();
        hint.MissingCandidates.Should().BeEmpty();
    }

    [Fact]
    public void TestHintOnASolvedPuzzleReturnsNothing()
    {
        var solved = _service.Solve(new PuzzleRequestDto("standard-9x9", ProperPuzzle));

        var hint = _service.Hint(new HintRequestDto("standard-9x9", solved.Values, ProperPuzzle));

        hint.Should().BeNull();
    }

    /// <summary>
    /// The technique is re-entered by the base class until it finds nothing, which on a nearly full
    /// board would place every value it can. A hint is one pattern: here, one value.
    /// </summary>
    [Fact]
    public void TestAHintIsOneDeduction()
    {
        // two full houses in different rows, columns and blocks
        string solution = _service.Solve(new PuzzleRequestDto("standard-9x9", ProperPuzzle), 1).Values;
        string values = "0" + solution[1..40] + "0" + solution[41..];

        var step = _service.Hint(new HintRequestDto("standard-9x9", values, ProperPuzzle))!.Step!;

        step.Type.Should().Be("Cell");
        step.Changes.Should().ContainSingle();
        step.Changes[0].Symbols.Should().Equal(solution[step.Changes[0].CellId].ToString());
    }

    /// <summary>
    /// The bug this pins: a hint worked out from the values alone re-derives every candidate, so
    /// once the player has made the first elimination the hint offers it again, for ever — a hidden
    /// pair on cells already marked down to the pair. A player who does exactly what each hint says
    /// has to be told something new every time, and get to the end.
    /// </summary>
    [Fact]
    public void TestFollowingTheHintsSolvesThePuzzle()
    {
        string values = HardPuzzle;
        var marks = CandidatesOf(values);

        _service.Analyze(new PuzzleRequestDto("standard-9x9", HardPuzzle), includeBacktracking: false)
            .Difficulty.Solved.Should().BeTrue("the catalogue has to be able to finish it without guessing");

        for (int i = 0; i < 1000 && values.Contains('0'); i++)
        {
            var hint = _service.Hint(new HintRequestDto("standard-9x9", values, HardPuzzle, marks));

            hint.Should().NotBeNull($"the board is not finished after {i} hints");
            hint!.WrongValues.Should().BeEmpty();
            hint.MissingCandidates.Should().BeEmpty();

            var step = hint.Step!;

            // "More…" draws the premise over the player's own marks, so it has to be there and be
            // made of marks the player can see
            hint.Pattern.Should().NotBeNull($"{step.Strategy} gave no pattern for hint {i}");
            foreach (var note in hint.Pattern!.Candidates)
                marks[note.CellId].Should().Contain(note.Symbol,
                    $"{step.Strategy} argued from {note.Symbol} in cell {note.CellId}, which the marks do not show");

            if (step.Type == "Cell")
            {
                foreach (var change in step.Changes)
                    values = values[..change.CellId] + change.Symbols[0] + values[(change.CellId + 1)..];

                // what placing a value does to the marks around it, the way the player's board does it
                var derived = CandidatesOf(values);
                for (int cell = 0; cell < marks.Length; cell++)
                    marks[cell] = string.Concat(marks[cell].Where(derived[cell].Contains));
            }
            else
            {
                foreach (var change in step.Changes)
                    foreach (var symbol in change.Symbols)
                    {
                        marks[change.CellId].Should().Contain(symbol,
                            $"{step.Strategy} offered to remove {symbol} from cell {change.CellId}, " +
                            "which the marks no longer show");
                        marks[change.CellId] = marks[change.CellId].Replace(symbol, "");
                    }
            }
        }

        values.Should().Be(_service.Solve(new PuzzleRequestDto("standard-9x9", HardPuzzle), 1).Values);
    }

    /// <summary>
    /// A mark rubbed out that the solution needs would let a technique prove something false, so it
    /// is said instead of a deduction — naming the cell but not the symbol, which is the answer.
    /// </summary>
    [Fact]
    public void TestAHintNamesAMarkThatHasLostTheAnswer()
    {
        string values = HardPuzzle;
        string solution = _service.Solve(new PuzzleRequestDto("standard-9x9", HardPuzzle), 1).Values;

        var marks = CandidatesOf(values);
        int cell = values.IndexOf('0');
        marks[cell] = marks[cell].Replace(solution[cell].ToString(), "");

        var hint = _service.Hint(new HintRequestDto("standard-9x9", values, HardPuzzle, marks));

        hint.Should().NotBeNull();
        hint!.Step.Should().BeNull();
        hint.WrongValues.Should().BeEmpty();
        hint.MissingCandidates.Should().Equal(cell);
    }

    /// <summary>
    /// A wrong value makes the candidates around it wrong too, so it is said first — ahead of the
    /// marks it has misled, which are not where the mistake is.
    /// </summary>
    [Fact]
    public void TestAHintNamesAWrongValueBeforeAnyMark()
    {
        string values = HardPuzzle;
        string solution = _service.Solve(new PuzzleRequestDto("standard-9x9", HardPuzzle), 1).Values;

        var marks = CandidatesOf(values);
        int missingAt = values.IndexOf('0');
        marks[missingAt] = marks[missingAt].Replace(solution[missingAt].ToString(), "");

        int wrongAt = values.IndexOf('0', missingAt + 1);
        char wrong = solution[wrongAt] == '9' ? '1' : (char)(solution[wrongAt] + 1);
        values = values[..wrongAt] + wrong + values[(wrongAt + 1)..];
        marks[wrongAt] = "";

        var hint = _service.Hint(new HintRequestDto("standard-9x9", values, HardPuzzle, marks));

        hint.Should().NotBeNull();
        hint!.Step.Should().BeNull();
        hint.WrongValues.Should().Equal(wrongAt);
        hint.MissingCandidates.Should().BeEmpty();
    }

    [Fact]
    public void TestAHintRefusesMarksThatDoNotFitTheBoard()
    {
        var act = () => _service.Hint(new HintRequestDto("standard-9x9", ProperPuzzle, null, ["12"]));

        act.Should().Throw<ArgumentException>().WithMessage("*81 cells*");
    }

    /// <summary>
    /// One of the bundled "very hard" puzzles: proper, rated advanced, and finished by the catalogue
    /// without guessing — but only through naked pairs, fish, wings and the like, so a player
    /// following the hints spends most of the solve on eliminations.
    /// </summary>
    private const string HardPuzzle =
        "090860000600000705020104609700001090203090504050300007401509070502000008000087050";

    /// <summary>What the engine derives for each cell, as marks in the form a hint request takes.</summary>
    private string[] CandidatesOf(string values) =>
        [.. _service.Describe(new PuzzleRequestDto("standard-9x9", values)).Cells!
            .OrderBy(c => c.Id)
            .Select(c => string.Concat(c.Candidates))];

    [Fact]
    public void TestStrategiesAreOrderedByLevel()
    {
        var strategies = _service.GetStrategies();

        strategies.Should().NotBeEmpty();
        strategies.Should().OnlyContain(s => s.Name.Length > 0);

        // the catalogue is offered easiest first, which is the order the solver applies them in
        var levels = strategies.Select(s => Enum.Parse<SolverStrategyLevel>(s.Level)).ToList();
        levels.Should().BeInAscendingOrder();
    }

    [Fact]
    public void TestSolverPoolReusesInstancesPerGeometry()
    {
        var pool = new SolverPool(_catalog);

        SimpleMultiSolver first;
        using (var lease = pool.Rent("standard-9x9"))
            first = lease.Solver;

        using var second = pool.Rent("standard-9x9");
        second.Solver.Should().BeSameAs(first, "a returned solver goes back into the pool");
    }

    [Fact]
    public void TestSolverPoolDoesNotMixGeometries()
    {
        var pool = new SolverPool(_catalog);

        using var standard = pool.Rent("standard-9x9");
        using var cross = pool.Rent("cross5-9x9");

        cross.Solver.Should().NotBeSameAs(standard.Solver);

        // the cross solver must actually accept a cross puzzle, i.e. it was built from the right proxy
        var puzzle = _service.Create("cross5-9x9");
        var act = () => cross.Solver.Solve(puzzle, 1);
        act.Should().NotThrow();
    }
}
