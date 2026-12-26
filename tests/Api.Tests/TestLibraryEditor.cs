using SudokuLib.Data;
using SudokuLib.Data.Entities;
using SudokuLib.Data.Import;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// The write side of the library: making collections, saving puzzles into them, and keeping a
/// rating.
/// <para>
/// A store with a protected collection in it, so that the distinction this class exists to enforce
/// — a collection an importer owns is not the user's to change — can actually be tested. It is
/// written here rather than imported: <c>cross5</c> used to stand in for it and no longer can,
/// because that one collection is now deliberately the user's, and a fixture that depended on the
/// bundled files being present to have anything protected at all was one deleted folder away from
/// passing for the wrong reason.
/// </para>
/// </summary>
public class TestLibraryEditor : IDisposable
{
    #region Fields

    /// <summary>A 9x9 that falls to singles, so the tests are about storing rather than solving.</summary>
    private const string _easy =
        "530070000600195000098000060800060003400803001700020006060000280000419005000080079";

    /// <summary>A collection an importer owns, which is what nothing here may change.</summary>
    private const string _corpus = "a-corpus";

    private readonly string _path;
    private readonly PuzzleDbContext _context;
    private readonly PuzzleService _puzzles;
    private readonly RatingMemo _measurements = new();
    private readonly LibraryEditor _editor;
    private readonly PuzzleLibrary _library;

    public TestLibraryEditor()
    {
        _path = Path.Combine(Path.GetTempPath(), $"multisudoku-editor-{Guid.NewGuid():N}.db");

        _context = PuzzleDatabase.Open(_path);
        PuzzleDatabase.Migrate(_context);
        CatalogueSeed.ApplyAsync(_context).GetAwaiter().GetResult();
        new CrossPuzzleImporter().ImportAsync(_context, limit: 2).GetAwaiter().GetResult();

        // A corpus of the ordinary kind, holding whatever the import brought in. Two collections
        // over the same puzzles is a normal state — membership is many-to-many — and it is what
        // makes "this puzzle belongs to an importer" testable without a second set of files.
        _context.Collections.Add(new Collection
        {
            Id = _corpus,
            Name = "Somebody else's corpus",
            Editable = false,
            SortOrder = 20,
            CreatedAt = DateTimeOffset.UtcNow
        });
        _context.SaveChanges();

        foreach (int id in _context.Puzzles.Select(p => p.Id).ToList())
            _context.CollectionPuzzles.Add(new CollectionPuzzle { CollectionId = _corpus, PuzzleId = id });

        _context.SaveChanges();

        var catalog = new GeometryCatalog();
        _puzzles = new PuzzleService(catalog, new SolverPool(catalog), _measurements);

        _editor = new LibraryEditor(_context, _puzzles, _measurements);
        _library = new PuzzleLibrary(_context, catalog);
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
    #region Collections

    [Fact]
    public async Task TestACollectionIsCreatedWithAnIdMadeFromItsName()
    {
        var created = await _editor.CreateCollectionAsync(new CollectionRequestDto("My Best Puzzles"));

        created.Id.Should().Be("my-best-puzzles");
        created.Name.Should().Be("My Best Puzzles");
        created.Editable.Should().BeTrue();
        created.Count.Should().Be(0);
    }

    [Fact]
    public async Task TestARenameKeepsTheId()
    {
        await _editor.CreateCollectionAsync(new CollectionRequestDto("Scratch"));

        var renamed = await _editor.RenameCollectionAsync("scratch", new CollectionRequestDto("Keepers"));

        // memberships and links name the id, so a rename that moved it would break both
        renamed.Id.Should().Be("scratch");
        renamed.Name.Should().Be("Keepers");
    }

    [Fact]
    public async Task TestTwoCollectionsCannotShareAnId()
    {
        await _editor.CreateCollectionAsync(new CollectionRequestDto("Scratch"));

        var again = () => _editor.CreateCollectionAsync(new CollectionRequestDto("scratch"));

        await again.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TestACollectionNeedsAName()
    {
        var blank = () => _editor.CreateCollectionAsync(new CollectionRequestDto("   "));

        await blank.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestAnImportedCollectionCannotBeRenamedOrDeleted()
    {
        // the importer owns it: a rename would be undone the next time it ran, and finding that out
        // afterwards is worse than being told now
        var rename = () => _editor.RenameCollectionAsync(_corpus, new CollectionRequestDto("Mine now"));
        var delete = () => _editor.DeleteCollectionAsync(_corpus);

        await rename.Should().ThrowAsync<InvalidOperationException>();
        await delete.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TestTheGeneratedCrossCollectionIsTheUsersToDelete()
    {
        var collections = await _library.GetCollectionsAsync();
        if (collections.All(c => c.Id != "cross5")) return;   // the bundled files are not here

        // The exception to the rule above, and the reason the rule needed a collection of its own
        // to be tested against. These eighteen are files in this repository rather than a corpus
        // that gets refreshed, so nothing is waiting to undo a delete of the row.
        await _editor.RenameCollectionAsync("cross5", new CollectionRequestDto("Mine now"));
        await _editor.DeleteCollectionAsync("cross5");

        (await _library.GetCollectionsAsync()).Should().NotContain(c => c.Id == "cross5");

        // and the puzzles are still there, as they are for any other collection that goes
        _context.Puzzles.Should().NotBeEmpty();
    }

    [Fact]
    public async Task TestDeletingACollectionKeepsThePuzzlesInIt()
    {
        await _editor.CreateCollectionAsync(new CollectionRequestDto("Scratch"));
        await _editor.SavePuzzleAsync("scratch", new SavePuzzleRequestDto("standard-9x9", _easy));

        await _editor.DeleteCollectionAsync("scratch");

        var collections = await _library.GetCollectionsAsync();
        collections.Should().NotContain(c => c.Id == "scratch");

        // the membership went; the puzzle did not
        _context.Puzzles.Should().NotBeEmpty();
    }

    [Fact]
    public async Task TestAnUnknownCollectionIsReported()
    {
        var rename = () => _editor.RenameCollectionAsync("nope", new CollectionRequestDto("x"));

        await rename.Should().ThrowAsync<KeyNotFoundException>();
    }

    #endregion
    #region Saving puzzles

    [Fact]
    public async Task TestTheDefaultUserCollectionIsMadeOnFirstSave()
    {
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId,
            new SavePuzzleRequestDto("standard-9x9", _easy, "hand made"));

        saved.Name.Should().Be("hand made");
        saved.GivenCount.Should().Be(30);
        saved.GeometryId.Should().Be("standard-9x9");

        var collections = await _library.GetCollectionsAsync();
        collections.Should().Contain(c => c.Id == LibraryEditor.DefaultUserCollectionId && c.Editable);
    }

    [Fact]
    public async Task TestAnEmptyBoardIsStoredAtItsGeometrysFullWidth()
    {
        // An empty string is a legal way to ask for an empty puzzle. Storing it verbatim would put a
        // zero-length clue string against an 81-cell geometry, which is exactly the shape the
        // importer rejects — so what gets stored is what the engine made of it.
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId,
            new SavePuzzleRequestDto("standard-9x9", ""));

        saved.GivenCount.Should().Be(0);

        var stored = await _library.FindAsync(saved.Id);
        stored.Should().NotBeNull();
        stored!.Values.Should().HaveLength(81);
    }

    [Fact]
    public async Task TestSavingTheSameGridTwiceStoresItOnce()
    {
        var first = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));
        var second = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        second.Id.Should().Be(first.Id);

        var page = await _library.ListAsync(new PuzzleFilterDto(CollectionId: LibraryEditor.DefaultUserCollectionId));
        page.Total.Should().Be(1);
    }

    [Fact]
    public async Task TestAPuzzleCannotBeSavedIntoAnImportedCollection()
    {
        var save = () => _editor.SavePuzzleAsync(_corpus, new SavePuzzleRequestDto("standard-9x9", _easy));

        await save.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TestDeletingAPuzzleTakesItsRatingAndItsMembershipWithIt()
    {
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        await _editor.RatePuzzleAsync(saved.Id);
        _context.Ratings.Should().NotBeEmpty("so there is something for the delete to cascade");

        await _editor.DeletePuzzleAsync(saved.Id);

        (await _library.FindAsync(saved.Id)).Should().BeNull();
        _context.Ratings.Should().BeEmpty("the schema cascades the rating");
        _context.CollectionPuzzles.Where(cp => cp.CollectionId == LibraryEditor.DefaultUserCollectionId)
            .Should().BeEmpty("and the membership");

        // the collection itself is not a casualty of emptying it
        var collections = await _library.GetCollectionsAsync();
        collections.Should().Contain(c => c.Id == LibraryEditor.DefaultUserCollectionId && c.Count == 0);
    }

    [Fact]
    public async Task TestAnImportedPuzzleCannotBeDeleted()
    {
        var page = await _library.ListAsync(new PuzzleFilterDto(CollectionId: _corpus));
        if (page.Puzzles.Count == 0) return;

        // the next import would put it straight back, which is the same reason its collection
        // cannot be renamed
        var delete = () => _editor.DeletePuzzleAsync(page.Puzzles[0].Id);

        (await delete.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("*belongs to an importer*");

        (await _library.FindAsync(page.Puzzles[0].Id)).Should().NotBeNull();
    }

    [Fact]
    public async Task TestDeletingAnUnknownPuzzleIsReported()
    {
        var delete = () => _editor.DeletePuzzleAsync("nothing");

        await delete.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task TestCluesThatDoNotFitTheGeometryAreRefused()
    {
        var save = () => _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId,
            new SavePuzzleRequestDto("standard-9x9", new string('1', 80)));

        await save.Should().ThrowAsync<ArgumentException>();
    }

    #endregion
    #region Labels

    [Fact]
    public async Task TestAPuzzleStartsWithNoLabelAndIsShownByItsId()
    {
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        saved.Label.Should().BeNull("nothing has named it, so its id is what there is to show");
        saved.CreatedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task TestNamingAPuzzleKeepsItTheSamePuzzle()
    {
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        await _editor.RatePuzzleAsync(saved.Id);

        var named = await _editor.SetLabelAsync(saved.Id, new PuzzleLabelRequestDto("Tuesday's puzzle"));

        named.Label.Should().Be("Tuesday's puzzle");

        // The label is not part of the content hash, so the id, the url and the rating all stand.
        // A name that changed a puzzle's identity would orphan every link to it and throw away what
        // it cost to measure.
        named.Id.Should().Be(saved.Id);
        named.Rating.Should().NotBeNull();

        var reopened = await _library.FindAsync(saved.Id);
        reopened!.Label.Should().Be("Tuesday's puzzle");
        reopened.Rating.Should().NotBeNull();
    }

    [Fact]
    public async Task TestSavingTheSameGridAgainKeepsTheNameItWasGiven()
    {
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        await _editor.SetLabelAsync(saved.Id, new PuzzleLabelRequestDto("mine"));

        // identity is the content, so this finds the row rather than making one — and must not
        // quietly wipe the name off it
        var again = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        again.Id.Should().Be(saved.Id);
        again.Label.Should().Be("mine");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task TestClearingTheNameBringsTheIdBack(string? blank)
    {
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        await _editor.SetLabelAsync(saved.Id, new PuzzleLabelRequestDto("temporary"));

        // Blank and absent are the same thing said two ways. A label of spaces would be a puzzle
        // that looks unnamed everywhere while still counting as named.
        var cleared = await _editor.SetLabelAsync(saved.Id, new PuzzleLabelRequestDto(blank));

        cleared.Label.Should().BeNull();
    }

    [Fact]
    public async Task TestANameIsTrimmed()
    {
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        var named = await _editor.SetLabelAsync(saved.Id, new PuzzleLabelRequestDto("  spaced  "));

        named.Label.Should().Be("spaced");
    }

    [Fact]
    public async Task TestAnImportedPuzzleCanBeNamed()
    {
        var page = await _library.ListAsync(new PuzzleFilterDto(CollectionId: "cross5"));
        string imported = page.Puzzles[0].Id;

        // Deleting one of these is refused, because the next import would put it back. Naming one is
        // not: the label is a column no importer writes, so there is nothing to undo it — which is
        // the whole reason it is not a use of Puzzle.Name.
        var named = await _editor.SetLabelAsync(imported, new PuzzleLabelRequestDto("the hard one"));

        named.Label.Should().Be("the hard one");
        named.Name.Should().NotBe("the hard one", "the corpus's name for it is a separate thing");
    }

    [Fact]
    public async Task TestANameLongerThanTheColumnIsRefused()
    {
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        var tooLong = () => _editor.SetLabelAsync(
            saved.Id, new PuzzleLabelRequestDto(new string('x', LibraryEditor.MaxLabelLength + 1)));

        await tooLong.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestNamingAPuzzleThatIsNotThereIsRefused()
    {
        var missing = () => _editor.SetLabelAsync("nothing", new PuzzleLabelRequestDto("x"));

        await missing.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task TestANameShowsUpInAListing()
    {
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        await _editor.SetLabelAsync(saved.Id, new PuzzleLabelRequestDto("in the list"));

        var page = await _library.ListAsync(
            new PuzzleFilterDto(CollectionId: LibraryEditor.DefaultUserCollectionId));

        page.Puzzles.Should().ContainSingle()
            .Which.Label.Should().Be("in the list");
    }

    [Fact]
    public async Task TestEveryStoredPuzzleCarriesWhenItWasStored()
    {
        var page = await _library.ListAsync(new PuzzleFilterDto(CollectionId: "cross5"));

        page.Puzzles.Should().OnlyContain(p => p.CreatedAt != null);

        var opened = await _library.FindAsync(page.Puzzles[0].Id);
        opened!.CreatedAt.Should().NotBeNull();
    }

    #endregion
    #region Rating

    [Fact]
    public async Task TestRatingAStoredPuzzleKeepsWhatItMeasured()
    {
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        var result = await _editor.RatePuzzleAsync(saved.Id);

        result.Difficulty.Solved.Should().BeTrue();
        result.Path.Should().NotBeEmpty();

        // the point of rating over analysing: the answer is still there afterwards
        var page = await _library.ListAsync(new PuzzleFilterDto(CollectionId: LibraryEditor.DefaultUserCollectionId));
        var listed = page.Puzzles.Single();

        listed.Rating.Should().NotBeNull();
        listed.Rating!.Current.Should().BeTrue();
        listed.Rating.Label.Should().Be(result.Difficulty.MaxLevel.ToLowerInvariant());
    }

    /// <summary>
    /// Nothing requires a saved puzzle to be proper, so rating one must not assume it is. This is the
    /// advanced daily challenge of 2026-09-26, which has more than one solution and which a unique
    /// rectangle used to "finish".
    /// </summary>
    [Fact]
    public async Task TestRatingAnAmbiguousStoredPuzzleDoesNotAssumeItIsUnique()
    {
        const string ambiguous =
            "040006030830002000069500010000030002000001000000058004200100700400000501580000000";
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", ambiguous));

        var result = await _editor.RatePuzzleAsync(saved.Id, includeBacktracking: false);

        result.Difficulty.Solved.Should().BeFalse();
        result.Difficulty.StrategyCounts.Keys.Should().NotContain(
            StrategyFactory.Create().Where(s => s.RequiresUniqueSolution).Select(s => s.Name));
    }

    [Fact]
    public async Task TestARatedPuzzleLeavesTheRatingQueue()
    {
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        await _editor.RatePuzzleAsync(saved.Id);

        var repository = new Data.Repositories.PuzzleRepository(_context);
        var pending = await repository.NeedingRatingAsync(TechniqueMapper.CatalogueHash(), 100);

        pending.Should().NotContain(p => p.PublicId == saved.Id);
    }

    [Fact]
    public async Task TestRatingAnUnknownPuzzleIsReported()
    {
        var rate = () => _editor.RatePuzzleAsync("0000000000000000");

        await rate.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task TestSavingKeepsARatingMeasuredWhileTheGridWasStillADraft()
    {
        // what the builder does: Check rates the board before there is anything to attach the
        // answer to. Until the memo existed, saving threw that measurement away and the puzzle
        // arrived in the library unrated.
        _puzzles.Analyze(new PuzzleRequestDto("standard-9x9", _easy));

        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        saved.Rating.Should().NotBeNull();
        saved.Rating!.Current.Should().BeTrue();
        saved.Rating.Solved.Should().BeTrue();

        // and it is a stored row, not just something said in the response
        var stored = await _library.FindAsync(saved.Id);
        stored!.Rating.Should().NotBeNull();
        stored.Rating!.Label.Should().Be(saved.Rating.Label);
    }

    [Fact]
    public async Task TestSavingAnUnmeasuredGridLeavesItUnrated()
    {
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        // nothing measured it, so there is nothing to report — an invented rating would be worse
        // than none at all
        saved.Rating.Should().BeNull();
    }

    [Fact]
    public async Task TestASolveHeldBelowFullStrengthIsNotKeptAsTheRating()
    {
        // a run capped at beginner measures what that run was allowed to do, not what the puzzle
        // costs, so it must not become the number the library shows
        _puzzles.Analyze(
            new PuzzleRequestDto("standard-9x9", _easy),
            level: SolverStrategyLevel.Beginner,
            includeBacktracking: false);

        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        saved.Rating.Should().BeNull();
    }

    [Fact]
    public async Task TestAStoredRatingCarriesItsNumbersAndTechniquesBack()
    {
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        var measured = await _editor.RatePuzzleAsync(saved.Id);

        // opening the puzzle again must not need the solve re-run to say what it cost
        var reopened = await _library.FindAsync(saved.Id);
        var rating = reopened!.Rating;

        rating.Should().NotBeNull();
        rating!.Metrics.Should().NotBeNull();
        rating.Metrics!.TotalScore.Should().Be(measured.Difficulty.Metrics.TotalScore);
        rating.Metrics.DeductionCount.Should().Be(measured.Difficulty.Metrics.DeductionCount);
        rating.Metrics.Effort.Should().BeApproximately(measured.Difficulty.Metrics.Effort, 1e-9);
        rating.Metrics.MaxScore.Should().Be(measured.Difficulty.Metrics.MaxScore);
        rating.StepCount.Should().Be(measured.Difficulty.StepCount);
        rating.StrategyCounts.Should().BeEquivalentTo(measured.Difficulty.StrategyCounts);
        rating.RatedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task TestAListingLeavesTheTechniqueCountsOut()
    {
        var saved = await _editor.SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto("standard-9x9", _easy));

        await _editor.RatePuzzleAsync(saved.Id);

        // a hundred rows carrying a dictionary each, to show one word per row
        var page = await _library.ListAsync(
            new PuzzleFilterDto(CollectionId: LibraryEditor.DefaultUserCollectionId));

        var listed = page.Puzzles.Single();
        listed.Rating!.Metrics.Should().NotBeNull();
        listed.Rating.StrategyCounts.Should().BeNull();
    }

    #endregion
}
