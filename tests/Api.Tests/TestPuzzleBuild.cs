namespace SudokuLib.Api.Tests;

/// <summary>
/// Giving a puzzle with several solutions enough clues to have exactly one.
/// </summary>
public class TestPuzzleBuild
{
    #region Fields

    private readonly GeometryCatalog _catalog = new();
    private readonly PuzzleService _puzzles;

    public TestPuzzleBuild() => _puzzles = new PuzzleService(_catalog, new SolverPool(_catalog));

    /// <summary>A proper 9x9: exactly one solution, nothing to build.</summary>
    private const string _proper =
        "530070000600195000098000060800060003400803001700020006060000280000419005000080079";

    #endregion
    #region Building

    [Fact]
    public void TestAnEmptyGridBecomesAProperPuzzle()
    {
        var result = Build(new string('0', 81));

        result.AddedClues.Should().BePositive();
        Solutions(result.Puzzle.Values).Should().Be(1);
    }

    [Fact]
    public void TestAPuzzleThatIsAlreadyProperIsLeftAlone()
    {
        var result = Build(_proper);

        result.AddedClues.Should().Be(0);
        result.Puzzle.Values.Should().Be(_proper);
    }

    [Fact]
    public void TestTheCluesAlreadyOnTheBoardAreKept()
    {
        // half the clues of a proper puzzle: several solutions, and every one of those clues has to
        // survive or the result is a different puzzle than the one being built on
        string partial = Thinned(_proper, keepEvery: 2);
        Solutions(partial).Should().BeGreaterThan(1);

        var result = Build(partial);

        Solutions(result.Puzzle.Values).Should().Be(1);
        for (int i = 0; i < partial.Length; i++)
            if (partial[i] != '0')
                result.Puzzle.Values[i].Should().Be(partial[i], "clue at {0} was on the board", i);
    }

    [Fact]
    public void TestTheResultIsConsistentWithTheOriginal()
    {
        string partial = Thinned(_proper, keepEvery: 3);

        var result = Build(partial);

        // building adds clues, so the answer it settles on has to be one the original allowed
        Solutions(result.Puzzle.Values).Should().Be(1);
        result.Puzzle.Values.Count(c => c != '0')
            .Should().BeGreaterThan(partial.Count(c => c != '0'));
    }

    #endregion
    #region Steering it

    [Fact]
    public void TestMarkedCellsAreFilledBeforeAnyOthers()
    {
        string partial = Thinned(_proper, keepEvery: 3);

        // the empty cells at the end of the grid, which a random search would be unlikely to reach
        // first among the sixty-odd that are free
        var marked = Enumerable.Range(0, 81)
            .Where(i => partial[i] == '0')
            .TakeLast(6)
            .ToList();

        var result = Build(partial, marked);

        int added = result.Puzzle.Values
            .Select((c, i) => (c, i))
            .Count(x => x.c != '0' && partial[x.i] == '0');

        int addedInMarked = marked.Count(i => result.Puzzle.Values[i] != '0');

        addedInMarked.Should().BePositive("the marked cells are tried first");
        addedInMarked.Should().Be(Math.Min(added, marked.Count),
            "nothing outside the marked cells should be filled while marked ones are still free");
    }

    [Fact]
    public void TestAMarkedCellThatAlreadyHasAClueIsIgnored()
    {
        string partial = Thinned(_proper, keepEvery: 2);
        var occupied = Enumerable.Range(0, 81).Where(i => partial[i] != '0').Take(4).ToList();

        var result = Build(partial, occupied);

        Solutions(result.Puzzle.Values).Should().Be(1);
    }

    [Fact]
    public void TestCellIdsOutsideTheGridAreIgnored()
    {
        var result = Build(Thinned(_proper, keepEvery: 2), [-1, 5000, 81]);

        Solutions(result.Puzzle.Values).Should().Be(1);
    }

    #endregion
    #region Refusing

    [Fact]
    public void TestAContradictoryPuzzleIsRefused()
    {
        // two 1s in the first row: no solution exists, so there is nothing to build on and the
        // generator would search for a clue that cannot be placed
        string broken = "11" + new string('0', 79);

        var build = () => Build(broken);

        build.Should().Throw<InvalidOperationException>();
    }

    #endregion
    #region Private and protected members

    private BuildResultDto Build(string values, IReadOnlyList<int>? preferred = null) =>
        _puzzles.Build(new BuildRequestDto("standard-9x9", values, "test", preferred));

    private int Solutions(string values) =>
        _puzzles.Solve(new PuzzleRequestDto("standard-9x9", values, "check"), 2).SolutionCount;

    /// <summary>Keeps every n-th clue and clears the rest, which loosens a puzzle predictably.</summary>
    private static string Thinned(string values, int keepEvery)
    {
        var cells = values.ToCharArray();
        int seen = 0;

        for (int i = 0; i < cells.Length; i++)
            if (cells[i] != '0' && seen++ % keepEvery != 0)
                cells[i] = '0';

        return new string(cells);
    }

    #endregion
}
