using System.Text.Json;
using System.Text.Json.Nodes;
using SudokuLib.Engine;

namespace SudokuLib.Api.Tests;

/// <summary>
/// The engine a browser runs (src/Engine, exported by src/Wasm) has to answer exactly as the server
/// does, or a client switching from one to the other would see a different hint for the same board.
/// Every answer is compared as the JSON a client would receive from each.
/// </summary>
public class TestPuzzleEngine
{
    private const string Standard = """{"kind":"standard","blockRows":3,"blockCols":3}""";
    private const string Cross = """{"kind":"cross5","blockRows":3,"blockCols":3}""";

    /// <summary>Proper, advanced, and finished without guessing — the one TestPuzzleService plays through.</summary>
    private const string HardPuzzle =
        "090860000600000705020104609700001090203090504050300007401509070502000008000087050";

    /// <summary>What the API host answers with: ASP.NET Core's web defaults.</summary>
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private readonly GeometryCatalog _catalog = new();
    private readonly PuzzleService _service;
    private readonly PuzzleEngine _engine = new();

    public TestPuzzleEngine()
    {
        _service = new PuzzleService(_catalog, new SolverPool(_catalog));
    }

    /// <summary>
    /// Every hint of a whole solve, from the first to the last, as the player's marks narrow — the
    /// path on which the two would drift apart if the reasoning were not one piece of code.
    /// </summary>
    [Fact]
    public void TestEveryHintOfASolveIsTheServers()
    {
        string values = HardPuzzle;
        var marks = CandidatesOf(values);

        for (int i = 0; i < 1000 && values.Contains('0'); i++)
        {
            var server = _service.Hint(new HintRequestDto("standard-9x9", values, HardPuzzle, marks));
            string engine = _engine.Hint(Standard, Request(values, HardPuzzle, marks));

            ShouldBeTheSame(engine, server, $"hint {i}");

            var step = server!.Step!;
            foreach (var change in step.Changes)
            {
                if (step.Type == "Cell")
                    values = values[..change.CellId] + change.Symbols[0] + values[(change.CellId + 1)..];
                else
                    foreach (var symbol in change.Symbols)
                        marks[change.CellId] = marks[change.CellId].Replace(symbol, "");
            }

            if (step.Type == "Cell")
            {
                var derived = CandidatesOf(values);
                for (int cell = 0; cell < marks.Length; cell++)
                    marks[cell] = string.Concat(marks[cell].Where(derived[cell].Contains));
            }
        }

        values.Should().NotContain("0", "the walk is only worth something if it got to the end");
    }

    [Fact]
    public void TestAWrongValueIsReportedAsTheServerReportsIt()
    {
        string solution = _service.Solve(new PuzzleRequestDto("standard-9x9", HardPuzzle), 1).Values;
        int at = HardPuzzle.IndexOf('0');
        char wrong = solution[at] == '9' ? '1' : (char)(solution[at] + 1);
        string values = HardPuzzle[..at] + wrong + HardPuzzle[(at + 1)..];

        var server = _service.Hint(new HintRequestDto("standard-9x9", values, HardPuzzle));
        server!.WrongValues.Should().Equal(at);

        ShouldBeTheSame(_engine.Hint(Standard, Request(values, HardPuzzle, null)), server);
    }

    [Fact]
    public void TestAMarkThatLostTheAnswerIsReportedAsTheServerReportsIt()
    {
        string solution = _service.Solve(new PuzzleRequestDto("standard-9x9", HardPuzzle), 1).Values;
        var marks = CandidatesOf(HardPuzzle);
        int at = HardPuzzle.IndexOf('0');
        marks[at] = marks[at].Replace(solution[at].ToString(), "");

        var server = _service.Hint(new HintRequestDto("standard-9x9", HardPuzzle, HardPuzzle, marks));
        server!.MissingCandidates.Should().Equal(at);

        ShouldBeTheSame(_engine.Hint(Standard, Request(HardPuzzle, HardPuzzle, marks)), server);
    }

    [Fact]
    public void TestNothingToSayIsNull()
    {
        string solved = _service.Solve(new PuzzleRequestDto("standard-9x9", HardPuzzle), 1).Values;

        _engine.Hint(Standard, Request(solved, HardPuzzle, null)).Should().Be("null");
    }

    [Fact]
    public void TestAHintOnACrossIsTheServers()
    {
        string puzzle = CrossPuzzle();

        ShouldBeTheSame(_engine.Hint(Cross, Request(puzzle, puzzle, null)),
                        _service.Hint(new HintRequestDto("cross5-9x9", puzzle, puzzle)));
    }

    [Fact]
    public void TestASolveIsTheServers()
    {
        string puzzle = CrossPuzzle();
        var server = _service.Solve(new PuzzleRequestDto("cross5-9x9", puzzle));
        var engine = JsonNode.Parse(_engine.Solve(Cross, puzzle))!;

        engine["solutionCount"]!.GetValue<int>().Should().Be(server.SolutionCount).And.Be(1);
        engine["values"]!.GetValue<string>().Should().Be(server.Values);
        engine["state"]!.GetValue<string>().Should().Be(server.State);
    }

    [Fact]
    public void TestCandidatesAreTheServers()
    {
        var engine = JsonSerializer.Deserialize<string[]>(_engine.Candidates(Standard, HardPuzzle));

        engine.Should().Equal(CandidatesOf(HardPuzzle));
    }

    [Fact]
    public void TestCountingSolutionsTellsAProperPuzzleFromAnAmbiguousOne()
    {
        _engine.CountSolutions(Standard, HardPuzzle).Should().Be(1);
        _engine.CountSolutions(Standard, new string('0', 81)).Should().Be(2);
    }

    /// <summary>
    /// A composed shape is named by its recipe in the browser and by its row on the server; both
    /// have to come out the same structure, or a value string would mean different cells.
    /// </summary>
    [Fact]
    public void TestAComposedRecipeBuildsTheShapeTheStoreWould()
    {
        RowCol[] origins = [new(0, 0), new(6, 6), new(12, 0)];
        var row = Data.GeometryFactory.Describe("test-composed", "test", Data.GeometryFactory.ComposedKind,
                                                new RowCol(3, 3), origins);

        string recipe = """{"kind":"composed","blockRows":3,"blockCols":3,"origins":""" +
                        """[{"row":0,"col":0},{"row":6,"col":6},{"row":12,"col":0}]}""";

        int cells = JsonSerializer.Deserialize<string[]>(_engine.Candidates(recipe, new string('0', row.CellCount)))!.Length;
        cells.Should().Be(row.CellCount);

        var proxy = ProxyBuilder.BuildOfKind(ProxyBuilder.ComposedKind, new RowCol(3, 3), origins);
        Data.GeometryFactory.StructureHash(proxy).Should().Be(row.StructureHash);
    }

    /// <summary>
    /// The player's solution path shows a stored rating's applications when it has them and the
    /// engine's when it does not, so the two must be the same count of the same solve — or one
    /// puzzle would read differently depending on when it was rated.
    /// </summary>
    [Fact]
    public void TestAnAnalysisCountsWhatARatingStores()
    {
        var analysis = JsonSerializer.Deserialize(_engine.Analyze(Standard, HardPuzzle), EngineJson.Default.EngineAnalysis)!;

        var sudoku = new Sudoku((3, 3), HardPuzzle).AsMultiSudoku();
        var strategy = new HumanStrategy(SolverStrategyLevel.Expert, includeBacktracking: true, assumeUnique: true);
        sudoku.Apply(strategy);
        var rating = SudokuLib.Data.PuzzleAnalyser.ToRating(0, strategy, sudoku.SolutionState, 0, "test");

        analysis.Solved.Should().BeTrue();
        analysis.CellsLeft.Should().Be(0);
        analysis.Applications.Should().BeEquivalentTo(rating.StrategyApplications);
        analysis.DeductionCount.Should().Be(rating.DeductionCount);
        analysis.Effort.Should().Be(rating.Effort);
    }

    [Fact]
    public void TestAnUnknownKindIsRefused()
    {
        var act = () => _engine.Solve("""{"kind":"jigsaw","blockRows":3,"blockCols":3}""", new string('0', 81));

        act.Should().Throw<NotSupportedException>().WithMessage("*jigsaw*");
    }

    [Fact]
    public void TestValuesThatDoNotFitAreRefused()
    {
        var act = () => _engine.Solve(Standard, "123");

        act.Should().Throw<ArgumentException>().WithMessage("*81 cells but 3 values*");
    }

    #region Helpers

    private static string Request(string values, string? clues, IReadOnlyList<string>? marks) =>
        JsonSerializer.Serialize(new EngineHintRequest(values, clues, marks), EngineJson.Default.EngineHintRequest);

    private static void ShouldBeTheSame(string engine, HintDto? server, string because = "")
    {
        string expected = JsonSerializer.Serialize(server, Web);

        JsonNode.DeepEquals(JsonNode.Parse(engine), JsonNode.Parse(expected))
            .Should().BeTrue($"{because}: the engine said {engine} and the server {expected}");
    }

    private string[] CandidatesOf(string values) =>
        [.. _service.Describe(new PuzzleRequestDto("standard-9x9", values)).Cells!
            .OrderBy(c => c.Id)
            .Select(c => string.Concat(c.Candidates))];

    private static string CrossPuzzle() =>
        File.ReadAllText(ResourceLocator.Combine("5CrossMultiSudokus", "5CrossSudoku_002_intermediate.txt")).Trim();

    #endregion
}
