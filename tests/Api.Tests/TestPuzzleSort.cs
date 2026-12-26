using SudokuLib.Data;
using SudokuLib.Data.Entities;
using SudokuLib.Data.Repositories;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// What order a listing comes back in.
/// <para>
/// The keys that read a rating are the interesting ones, and <c>cellsLeft</c> is why the sort was
/// added at all: it is the only measure that orders the puzzles no solve got through, since the
/// costs on those say how far the catalogue got rather than how hard the puzzle was.
/// </para>
/// <para>
/// Six puzzles written by hand — five rated, one not — because the ordering questions worth asking
/// need a tie, an unmeasured row, and two unfinished solves that the costs would order the wrong
/// way round. No corpus obliges with that.
/// </para>
/// </summary>
public class TestPuzzleSort : IDisposable
{
    #region Fields

    /// <summary>A real 9x9, so every variant of it below is a consistent grid.</summary>
    private const string _base =
        "530070000600195000098000060800060003400803001700020006060000280000419005000080079";

    private readonly string _path;
    private readonly PuzzleDbContext _context;
    private readonly PuzzleLibrary _library;
    private readonly string _catalogue = TechniqueMapper.CatalogueHash();

    /// <summary>The public ids of the six, in the order they were stored.</summary>
    private readonly Dictionary<string, string> _ids = [];

    public TestPuzzleSort()
    {
        _path = Path.Combine(Path.GetTempPath(), $"multisudoku-sort-{Guid.NewGuid():N}.db");

        _context = PuzzleDatabase.Open(_path);
        PuzzleDatabase.Migrate(_context);
        CatalogueSeed.ApplyAsync(_context).GetAwaiter().GetResult();

        _library = new PuzzleLibrary(_context, new GeometryCatalog());

        //         name      variant  solved  total  maxScore  deductions  cellsLeft
        Store("cheap", 0, true, 100, 50, 20, 0);
        Store("dear", 1, true, 500, 500, 5, 0);
        Store("dear-too", 2, true, 500, 500, 5, 0);
        Store("nearly", 3, false, 17335, 500, 342, 2);
        Store("barely", 4, false, 500, 500, 1, 58);
        Store("unrated", 5, null, 0, 0, 0, null);
    }

    public void Dispose()
    {
        _context.Dispose();
        PuzzleDatabase.ReleaseConnections(_path);

        foreach (string file in new[] { _path, _path + "-wal", _path + "-shm" })
        {
            try
            {
                if (File.Exists(file)) File.Delete(file);
            }
            catch (IOException)
            {
                // a leaked handle should not fail a test run
            }
        }
    }

    #endregion
    #region Tests

    [Fact]
    public async Task TestNothingAskedForIsInsertionOrderWhileNothingIsNamed()
    {
        // The default is by label now, and with nothing labelled that has to be exactly what the
        // default used to be — otherwise changing it would have quietly reshuffled every corpus.
        var page = await List();

        page.Puzzles.Should().HaveCount(6);
        page.Puzzles.Select(p => p.Id).Should().Equal(
            _ids["cheap"], _ids["dear"], _ids["dear-too"], _ids["nearly"], _ids["barely"], _ids["unrated"]);
    }

    [Fact]
    public async Task TestTheNamedComeFirstInNameOrderAndTheRestKeepInsertionOrder()
    {
        Label("nearly", "2026-09-14");
        Label("unrated", "2026-09-13");

        var page = await List();

        page.Total.Should().Be(6, "a label is a column on the puzzle, so ordering by one leaves nothing out");

        // named first, in name order; then everything else exactly as it was
        page.Puzzles.Select(p => p.Id).Should().Equal(
            _ids["unrated"], _ids["nearly"],
            _ids["cheap"], _ids["dear"], _ids["dear-too"], _ids["barely"]);
    }

    [Fact]
    public async Task TestTheUnnamedStayLastTheOtherWayRoundToo()
    {
        Label("cheap", "a");
        Label("dear", "b");

        var page = await List(descending: true);

        // "no name" is not a name that sorts before every other one; it is the absence of one, and
        // either end of the list would be a claim about it that is not true
        page.Puzzles.Select(p => p.Id).Take(2).Should().Equal(_ids["dear"], _ids["cheap"]);
        page.Puzzles.Select(p => p.Id).Skip(2).Should().NotContain(
            new[] { _ids["dear"], _ids["cheap"] });
    }

    [Fact]
    public async Task TestOrderingByNameNeedsNoRatingAtAll()
    {
        Label("unrated", "named");

        var page = await List(sort: "label");

        page.Total.Should().Be(6);
        page.Puzzles[0].Id.Should().Be(_ids["unrated"], "a puzzle nothing has measured can still be named");
    }

    [Fact]
    public async Task TestOrderingByCreationIsInsertionOrder()
    {
        // SQLite cannot ORDER BY a DateTimeOffset, so this is the surrogate key — which is the same
        // order, because the date is stamped as the row is written
        var page = await List(sort: "created");

        page.Total.Should().Be(6);
        page.Puzzles.Select(p => p.Id).Should().Equal(
            _ids["cheap"], _ids["dear"], _ids["dear-too"], _ids["nearly"], _ids["barely"], _ids["unrated"]);

        var down = await List(sort: "created", descending: true);
        down.Puzzles.Select(p => p.Id).Should().Equal(
            _ids["unrated"], _ids["barely"], _ids["nearly"], _ids["dear-too"], _ids["dear"], _ids["cheap"]);
    }

    [Fact]
    public async Task TestOrderingByDifficultyIsByLevelAndNotAlphabetical()
    {
        // Level is stored as a string, and alphabetically "Advanced" comes before "Beginner" and
        // "Expert" before "Intermediate" — an ordering that looks like a difficulty and is not.
        Store("easy", 6, true, 60, 5, 12, 0, SolverStrategyLevel.Beginner);
        Store("middling", 7, true, 900, 100, 40, 0, SolverStrategyLevel.Intermediate);
        Store("hard", 8, true, 80, 200, 3, 0, SolverStrategyLevel.Advanced);

        var page = await List(sort: "difficulty");

        page.Puzzles.Select(p => p.Rating!.Level).Should().Equal(
            "Beginner", "Intermediate", "Advanced", "Expert", "Expert", "Expert");

        // and the hard one costing 80 still sorts above the middling one costing 900, which is the
        // whole reason the level is the first key rather than the total
        page.Puzzles.Select(p => p.Id).Take(3).Should().Equal(
            _ids["easy"], _ids["middling"], _ids["hard"]);
    }

    [Fact]
    public async Task TestOrderingByDifficultyBreaksTiesOnWhatTheSolveCost()
    {
        var page = await List(sort: "difficulty");

        // the three Expert ones that finished, cheapest first
        var experts = page.Puzzles.Where(p => p.Rating!.Level == "Expert").ToList();
        experts.Select(p => p.Rating!.Metrics!.TotalScore).Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task TestOrderingByDifficultyOnlyReachesTheSolvesThatFinished()
    {
        // it breaks ties on the total, so it asks a cost of every row it orders — and on a solve
        // that stopped the total is how far the catalogue got rather than what the puzzle is worth
        var page = await List(sort: "difficulty");

        page.Puzzles.Should().OnlyContain(p => p.Rating!.Solved);
        page.Total.Should().Be(3, "the two unfinished and the unrated one cannot answer a cost");
    }

    [Fact]
    public async Task TestDifficultyCannotBeAskedOfTheMachinePuzzles()
    {
        var both = () => List(difficulty: "machine", sort: "difficulty");

        await both.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestOrderingByCluesNeedsNoRatingAtAll()
    {
        var page = await List(sort: "givens");

        page.Total.Should().Be(6, "a clue count is a column on the puzzle");
        page.Puzzles.Select(p => p.GivenCount).Should().BeInAscendingOrder();

        var down = await List(sort: "givens", descending: true);
        down.Puzzles.Select(p => p.GivenCount).Should().BeInDescendingOrder();
    }

    [Fact]
    public async Task TestOrderingByWhatASolveCostOnlyReachesTheSolvesThatFinished()
    {
        var page = await List(sort: "totalScore", descending: true);

        // the two unfinished ones are filed at 17335 and 500, and neither is a cost
        page.Total.Should().Be(3);
        page.Puzzles.Select(p => p.Id).Should().NotContain(_ids["nearly"]);
        page.Puzzles.Should().OnlyContain(p => p.Rating!.Solved);
        page.Puzzles[0].Rating!.Metrics!.TotalScore.Should().Be(500);
        page.Puzzles.Last().Rating!.Metrics!.TotalScore.Should().Be(100);
    }

    [Fact]
    public async Task TestOrderingByHowFarASolveGotPutsTheUnfinishedOnesInOrder()
    {
        var page = await List(difficulty: "machine", sort: "cellsLeft");

        // this is the ordering the costs get backwards: 'nearly' stopped two cells from the end and
        // totals 17335, where 'barely' stopped 58 cells short and totals 500
        page.Puzzles.Select(p => p.Id).Should().Equal(_ids["nearly"], _ids["barely"]);
        page.Puzzles.Select(p => p.Rating!.Metrics!.CellsLeft).Should().Equal(2, 58);

        var down = await List(difficulty: "machine", sort: "cellsLeft", descending: true);
        down.Puzzles.Select(p => p.Id).Should().Equal(_ids["barely"], _ids["nearly"]);
    }

    [Fact]
    public async Task TestARowThatNeverCountedTheCellsComesLastEitherWay()
    {
        // what a rating written before the column looks like: current, and with nothing to say here
        var rating = _context.Ratings.Single(r => r.CellsLeft == 2);
        rating.CellsLeft = null;
        await _context.SaveChangesAsync();

        var up = await List(difficulty: "machine", sort: "cellsLeft");
        var down = await List(difficulty: "machine", sort: "cellsLeft", descending: true);

        up.Puzzles.Last().Id.Should().Be(_ids["nearly"], "unknown is not zero");
        down.Puzzles.Last().Id.Should().Be(_ids["nearly"], "and it is not the far end either");
    }

    [Fact]
    public async Task TestAKeyOverARatingLeavesOutWhatWasNeverMeasured()
    {
        var page = await List(sort: "deductions");

        page.Total.Should().Be(3, "the total has to describe the listing the page came from");
        page.Puzzles.Select(p => p.Id).Should().NotContain(_ids["unrated"]);
    }

    [Fact]
    public async Task TestTiesKeepInsertionOrderSoPagingIsStable()
    {
        var page = await List(sort: "totalScore", descending: true);

        // both are filed at 500; the surrogate key breaks it, so the page cannot shuffle between
        // one request and the next
        page.Puzzles.Select(p => p.Id).Take(2).Should().Equal(_ids["dear"], _ids["dear-too"]);

        var first = await List(sort: "totalScore", descending: true, pageSize: 1, page: 1);
        var second = await List(sort: "totalScore", descending: true, pageSize: 1, page: 2);

        first.Puzzles.Single().Id.Should().Be(_ids["dear"]);
        second.Puzzles.Single().Id.Should().Be(_ids["dear-too"]);
    }

    [Fact]
    public async Task TestACostOrderingAndMachineTogetherAreRefused()
    {
        var act = () => List(difficulty: "machine", sort: "maxScore");

        (await act.Should().ThrowAsync<ArgumentException>())
            .WithMessage("*cannot be asked for together*");
    }

    [Fact]
    public async Task TestAKeyThisBuildCannotOrderByIsRefused()
    {
        var act = () => List(sort: "prettiness");

        (await act.Should().ThrowAsync<ArgumentException>()).WithMessage("*cellsLeft*");
    }

    [Fact]
    public async Task TestARandomPickHasNoOrderButKeepsWhatTheKeyImplies()
    {
        // An unnamed puzzle is named by its public id, which is how the pick is identified here.
        // Asking for an order by cost still means "among the puzzles that have one" — a pick has no
        // order to be in, but the set the question presupposes is the same set.
        for (int i = 0; i < 10; i++)
        {
            var picked = await _library.RandomAsync(new PuzzleFilterDto(Sort: "totalScore"));

            picked!.Rating!.Solved.Should().BeTrue();
            picked.Name.Should().NotBe(_ids["unrated"]);
        }

        // and with nothing asked for, every stored puzzle is reachable
        var seen = new HashSet<string>();
        for (int i = 0; i < 60; i++)
            seen.Add((await _library.RandomAsync(new PuzzleFilterDto()))!.Name!);

        seen.Should().Contain(_ids["unrated"]);
    }

    #endregion
    #region Private and protected members

    private Task<PuzzlePageDto> List(
        string? difficulty = null, string? sort = null, bool descending = false,
        int pageSize = 100, int page = 1) =>
        _library.ListAsync(new PuzzleFilterDto(
            Difficulty: difficulty, Sort: sort, Descending: descending, PageSize: pageSize, Page: page));

    /// <summary>Names one of the stored puzzles.</summary>
    private void Label(string name, string label)
    {
        var puzzle = _context.Puzzles.Single(p => p.PublicId == _ids[name]);
        puzzle.Label = label;
        _context.SaveChanges();
    }

    /// <summary>The base puzzle with its n-th clue rubbed out: a different, still consistent grid.</summary>
    private static string Variant(int n)
    {
        var chars = _base.ToCharArray();
        int seen = 0;

        for (int i = 0; i < chars.Length; i++)
            if (chars[i] != '0' && seen++ == n)
            {
                chars[i] = '0';
                break;
            }

        return new string(chars);
    }

    private void Store(string name, int variant, bool? solved, int total, int maxScore,
                       int deductions, int? cellsLeft,
                       SolverStrategyLevel level = SolverStrategyLevel.Expert)
    {
        var (puzzle, _) = new PuzzleWriter(_context)
            .StoreAsync("classic-9x9", Variant(variant)).GetAwaiter().GetResult();

        _ids[name] = puzzle.PublicId;

        if (solved is null)
            return;

        new PuzzleRepository(_context).SaveRatingAsync(new Rating
        {
            PuzzleId = puzzle.Id,
            EngineVersion = "test",
            CatalogueHash = _catalogue,
            MetricsVersion = Rating.CurrentMetricsVersion,
            Solved = solved.Value,
            Level = level,
            MaxLevel = level,
            MaxScore = maxScore,
            TotalScore = total,
            DeductionCount = deductions,
            TechniqueCount = 1,
            CellsLeft = cellsLeft,
            StepCount = deductions,
            RatedAt = DateTimeOffset.UtcNow
        }).GetAwaiter().GetResult();
    }

    #endregion
}
