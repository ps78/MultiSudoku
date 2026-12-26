using SudokuLib.Data.Seed;

namespace SudokuLib.Data.Tests;

/// <summary>
/// The write path a generator takes.
/// <para>
/// What this replaces is worth remembering: a generated puzzle used to be a file whose name carried
/// an auto-incremented number and the difficulty the generator happened to measure. The number
/// depended on what was already in the directory and the difficulty went stale the moment a
/// technique was re-rated, so the cases below are largely about neither of those being possible any
/// more.
/// </para>
/// </summary>
public class TestPuzzleWriter
{
    private const string _type = "classic-9x9";
    private const string _catalogue = "catalogue-under-test";

    /// <summary>A 9x9 that falls to singles, so the tests are about storing rather than solving.</summary>
    private const string _easy =
        "530070000600195000098000060800060003400803001700020006060000280000419005000080079";

    #region Storing

    [Fact]
    public async Task TestAGeneratedPuzzleIsStoredWithItsProvenance()
    {
        using var db = await SeededDatabase();
        var writer = new PuzzleWriter(db.Context);

        var (puzzle, added) = await writer.StoreAsync(_type, _easy, sourceRef: "generate:20260909-120000");

        added.Should().BeTrue();

        var stored = db.NewContext().Puzzles.Single();
        stored.PublicId.Should().Be(puzzle.PublicId).And.HaveLength(16);
        stored.SourceRef.Should().Be("generate:20260909-120000");
        stored.GivenCount.Should().Be(30);

        // the name carries nothing, because a name that encodes a number or a difficulty is what
        // this replaced
        stored.Name.Should().BeNull();
    }

    [Fact]
    public async Task TestTheSourceAndCollectionAreCreatedOnFirstUse()
    {
        using var db = await SeededDatabase();

        await new PuzzleWriter(db.Context).StoreAsync(_type, _easy);

        using var fresh = db.NewContext();
        fresh.Sources.Select(s => s.Name).Should().Contain(PuzzleWriter.SourceName);
        fresh.Collections.Select(c => c.Id).Should().Contain(PuzzleWriter.DefaultCollectionId);
        fresh.CollectionPuzzles.Should().ContainSingle();
    }

    [Fact]
    public async Task TestGeneratingTheSameGridTwiceStoresItOnce()
    {
        using var db = await SeededDatabase();
        var writer = new PuzzleWriter(db.Context);

        var first = await writer.StoreAsync(_type, _easy);
        var second = await writer.StoreAsync(_type, _easy);

        first.Added.Should().BeTrue();

        // a generator can land on a grid it has already made; content is identity, so that is one
        // row and the caller is told rather than being shown a fresh id
        second.Added.Should().BeFalse();
        second.Puzzle.Id.Should().Be(first.Puzzle.Id);
        db.NewContext().Puzzles.Should().ContainSingle();
        db.NewContext().CollectionPuzzles.Should().ContainSingle();
    }

    [Fact]
    public async Task TestTheSameGridCanJoinASecondCollection()
    {
        using var db = await SeededDatabase();
        var writer = new PuzzleWriter(db.Context);

        await writer.StoreAsync(_type, _easy);
        await writer.StoreAsync(_type, _easy, collectionId: "favourites", collectionName: "Favourites");

        db.NewContext().Puzzles.Should().ContainSingle();
        db.NewContext().CollectionPuzzles.Should().HaveCount(2);
    }

    [Fact]
    public async Task TestTheSolutionIsStoredWhenTheGeneratorKnowsIt()
    {
        using var db = await SeededDatabase();
        string solution = "534678912672195348198342567859761423426853791713924856961537284287419635345286179";

        await new PuzzleWriter(db.Context).StoreAsync(_type, _easy, solution);

        db.NewContext().Puzzles.Single().Solution.Should().Be(solution);
    }

    #endregion
    #region Rating

    [Fact]
    public async Task TestTheRatingTheGeneratorMeasuredIsKept()
    {
        using var db = await SeededDatabase();
        var writer = new PuzzleWriter(db.Context);

        var (puzzle, _) = await writer.StoreAsync(_type, _easy);

        // the generator solves a puzzle to decide what it made; this is that solve, not another one
        var proxy = ProxyBuilder.BuildStandardMultiSudoku(new RowCol(3, 3));
        var sudoku = new MultiSudoku(proxy, new SymbolSet(9), _easy, "generated");
        var strategy = new HumanStrategy(SolverStrategyLevel.Expert, includeBacktracking: true);
        sudoku.Apply(strategy);

        var rating = await writer.SaveRatingAsync(puzzle, strategy, sudoku.SolutionState, 12.5, _catalogue);

        rating.CatalogueHash.Should().Be(_catalogue);
        rating.Solved.Should().BeTrue();
        rating.Label.Should().NotBe("machine");
        rating.StepCount.Should().BePositive();
        rating.ElapsedMs.Should().Be(12.5);

        db.NewContext().Ratings.Should().ContainSingle();
    }

    [Fact]
    public async Task TestAGeneratedPuzzleIsNotQueuedForRatingAgain()
    {
        using var db = await SeededDatabase();
        var writer = new PuzzleWriter(db.Context);

        var (puzzle, _) = await writer.StoreAsync(_type, _easy);

        var proxy = ProxyBuilder.BuildStandardMultiSudoku(new RowCol(3, 3));
        var sudoku = new MultiSudoku(proxy, new SymbolSet(9), _easy, "generated");
        var strategy = new HumanStrategy(SolverStrategyLevel.Expert, includeBacktracking: true);
        sudoku.Apply(strategy);

        await writer.SaveRatingAsync(puzzle, strategy, sudoku.SolutionState, 1, _catalogue);

        // the generator already paid for the solve, so the rating pass has nothing left to do
        var pending = await new PuzzleRepository(db.Context).NeedingRatingAsync(_catalogue, 10);
        pending.Should().BeEmpty();
    }

    #endregion
    #region Finding a type to store against

    [Fact]
    public async Task TestATypeIsFoundByTheShapeAGeneratorKnows()
    {
        using var db = await SeededDatabase();
        var writer = new PuzzleWriter(db.Context);

        var type = await writer.FindTypeAsync(GeometryFactory.StandardKind, new RowCol(3, 3));

        type.Should().NotBeNull();
        type!.GeometryId.Should().Be("standard-9x9");
    }

    [Fact]
    public async Task TestATypeIsFoundByItsGeometry()
    {
        using var db = await SeededDatabase();

        var type = await new PuzzleWriter(db.Context).FindTypeForGeometryAsync("cross5-9x9");

        type.Should().NotBeNull();
        type!.Id.Should().Be("cross5-9x9");
    }

    [Fact]
    public async Task TestAShapeNobodySeededHasNoType()
    {
        using var db = await SeededDatabase();
        var writer = new PuzzleWriter(db.Context);

        // 2x4 blocks would be an 8x8 grid, which the catalogue does not offer. Saying so beats
        // inventing a type to hang the puzzle on.
        (await writer.FindTypeAsync(GeometryFactory.StandardKind, new RowCol(2, 4))).Should().BeNull();
        (await writer.FindTypeForGeometryAsync("no-such-geometry")).Should().BeNull();
    }

    #endregion
    #region Private and protected members

    private static async Task<SqliteTestDatabase> SeededDatabase()
    {
        var db = new SqliteTestDatabase();
        await CatalogueSeed.ApplyAsync(db.Context);
        return db;
    }

    #endregion
}
