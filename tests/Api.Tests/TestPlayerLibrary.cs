using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// The players and what they have solved.
/// <para>
/// The property worth pinning is that recording a solve is never destructive. A player's record is
/// the only thing in this application that cannot be recomputed from anything else — a rating can
/// be measured again, a puzzle can be generated again, an evening cannot — so the rules about when
/// a row is written are the ones that have to be right. Since the record became the first solve,
/// the rule is that it is never rewritten at all.
/// </para>
/// </summary>
public class TestPlayerLibrary : IDisposable
{
    #region Fields

    private const string _easy =
        "530070000600195000098000060800060003400803001700020006060000280000419005000080079";

    private const string _other =
        "020000000000600003074080000000003002080040010600500000000010780500009000000000040";

    private readonly string _path;
    private readonly string _userPath;
    private readonly PuzzleDbContext _context;
    private readonly UserDbContext _users;
    private readonly PlayerLibrary _players;
    private readonly LibraryEditor _editor;

    public TestPlayerLibrary()
    {
        string stem = Path.Combine(Path.GetTempPath(), $"multisudoku-players-{Guid.NewGuid():N}");
        _path = stem + ".db";
        _userPath = stem + ".user.db";

        _context = PuzzleDatabase.Open(_path);
        PuzzleDatabase.Migrate(_context);
        CatalogueSeed.ApplyAsync(_context).GetAwaiter().GetResult();

        _users = UserDatabase.Open(_userPath);
        UserDatabase.Migrate(_users);
        TestPlayers.Add(_users);

        var catalog = new GeometryCatalog();
        _editor = new LibraryEditor(_context, new PuzzleService(catalog, new SolverPool(catalog)));
        _players = new PlayerLibrary(_context, _users);
    }

    public void Dispose()
    {
        _context.Dispose();
        _users.Dispose();
        PuzzleDatabase.ReleaseConnections(_path);
        PuzzleDatabase.ReleaseConnections(_userPath);

        foreach (string file in new[]
                 {
                     _path, _path + "-wal", _path + "-shm",
                     _userPath, _userPath + "-wal", _userPath + "-shm"
                 })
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
    #region Players

    [Fact]
    public async Task TestTheRosterIsInSortOrder()
    {
        var players = await _players.GetPlayersAsync();

        players.Select(p => p.Id).Should().Equal("player", "friend");
        players.Select(p => p.Name).Should().Equal("Player", "Friend");
        players.Should().OnlyContain(p => p.Solved == 0);
    }

    [Fact]
    public async Task TestTheRosterCanBeNarrowedToTheOnesNamed()
    {
        var players = await _players.GetPlayersAsync(new HashSet<string> { "friend" });

        players.Should().ContainSingle().Which.Id.Should().Be("friend");
    }


    [Fact]
    public async Task TestAPlayerCanBeAdded()
    {
        var added = await _players.CreatePlayerAsync(new PlayerRequestDto("Ada Lovelace"));

        added.Id.Should().Be("ada-lovelace");
        added.Name.Should().Be("Ada Lovelace");
        added.Solved.Should().Be(0);

        (await _players.GetPlayersAsync()).Should().HaveCount(3);
    }

    [Fact]
    public async Task TestTwoPlayersCannotShareAnId()
    {
        var again = () => _players.CreatePlayerAsync(new PlayerRequestDto("Player"));

        await again.Should().ThrowAsync<InvalidOperationException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task TestAPlayerNeedsAName(string name)
    {
        var nameless = () => _players.CreatePlayerAsync(new PlayerRequestDto(name));

        await nameless.Should().ThrowAsync<ArgumentException>();
    }

    #endregion
    #region Recording a solve

    [Fact]
    public async Task TestASolveIsRecordedAgainstThePlayerAndThePuzzle()
    {
        string puzzleId = await StoreAsync(_easy);

        var result = await _players.RecordSolveAsync(
            "player", new RecordSolveRequestDto(puzzleId, ElapsedMs: 125_000, HintsUsed: 2));

        result.PlayerId.Should().Be("player");
        result.PuzzleId.Should().Be(puzzleId);
        result.ElapsedMs.Should().Be(125_000);
        result.HintsUsed.Should().Be(2);
        result.Solves.Should().Be(1);
        result.FirstSolvedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));

        (await _players.GetPlayersAsync()).Single(p => p.Id == "player").Solved.Should().Be(1);
    }

    [Fact]
    public async Task TestASlowerSolveCountsButDoesNotSpoilTheRecord()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 60_000, 1));
        var after = await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 90_000, 7));

        after.ElapsedMs.Should().Be(60_000, "the record is the first solve, not the latest");
        after.HintsUsed.Should().Be(1);
        after.Solves.Should().Be(2, "but doing it again is still doing it again");
    }

    [Fact]
    public async Task TestAFasterSecondSolveDoesNotReplaceTheFirst()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.RecordSolveAsync(
            "player", new RecordSolveRequestDto(puzzleId, 90_000, 1, MarksFilled: true, Checks: 2));
        var after = await _players.RecordSolveAsync(
            "player", new RecordSolveRequestDto(puzzleId, 30_000, 0, MarksFilled: false, Checks: 0));

        // A second run at a grid somebody already knows is quicker for reasons that say nothing
        // about them, so it is counted and compared with nothing: every number is the first run's.
        after.ElapsedMs.Should().Be(90_000);
        after.HintsUsed.Should().Be(1);
        after.MarksFilled.Should().BeTrue();
        after.Checks.Should().Be(2);
        after.Solves.Should().Be(2);
    }

    [Fact]
    public async Task TestHowOftenItWasCheckedTravelsWithTheSolve()
    {
        string puzzleId = await StoreAsync(_easy);

        var result = await _players.RecordSolveAsync(
            "player", new RecordSolveRequestDto(puzzleId, 60_000, 0, Checks: 3));

        result.Checks.Should().Be(3);
        (await _players.GetResultsAsync("player")).Single().Checks.Should().Be(3);
    }

    [Fact]
    public async Task TestWhetherTheMarksWereFilledInTravelsWithTheSolve()
    {
        string puzzleId = await StoreAsync(_easy);

        var result = await _players.RecordSolveAsync(
            "player", new RecordSolveRequestDto(puzzleId, 60_000, 0, MarksFilled: true));

        result.MarksFilled.Should().BeTrue();
    }

    [Fact]
    public async Task TestALaterSolveDoesNotTaintTheRecordWithItsOwnHelp()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 60_000, 0));
        var after = await _players.RecordSolveAsync(
            "player", new RecordSolveRequestDto(puzzleId, 90_000, 4, MarksFilled: true, Checks: 5));

        after.MarksFilled.Should().BeFalse("the record is the first solve, which did it unaided");
        after.HintsUsed.Should().Be(0);
        after.Checks.Should().Be(0);
    }

    [Fact]
    public async Task TestSolvingItAgainDoesNotMoveWhenItWasFirstDone()
    {
        string puzzleId = await StoreAsync(_easy);

        var first = await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 90_000, 0));
        await Task.Delay(20);
        var second = await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 10_000, 0));

        second.FirstSolvedAt.Should().Be(first.FirstSolvedAt, "that is the date somebody did it");
        first.LastSolvedAt.Should().Be(first.FirstSolvedAt, "until it is done again");
        second.LastSolvedAt.Should().BeAfter(first.LastSolvedAt, "and this is when it last was");
    }

    [Fact]
    public async Task TestOnePuzzleIsOneRowPerPlayer()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 90_000, 0));
        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 80_000, 0));

        _users.PlayerResults.Count().Should().Be(1, "a record is about the puzzle, not the evening");
    }

    [Fact]
    public async Task TestTwoPlayersKeepSeparateRecordsOfTheSamePuzzle()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 90_000, 0));
        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(puzzleId, 70_000, 3));

        var mine = await _players.GetResultsAsync("player");
        var theirs = await _players.GetResultsAsync("friend");

        mine.Should().ContainSingle().Which.ElapsedMs.Should().Be(90_000);
        theirs.Should().ContainSingle().Which.ElapsedMs.Should().Be(70_000);
    }

    [Fact]
    public async Task TestRecordingForSomebodyWhoIsNotThereIsRefused()
    {
        string puzzleId = await StoreAsync(_easy);

        var nobody = () => _players.RecordSolveAsync(
            "nobody", new RecordSolveRequestDto(puzzleId, 1000, 0));

        await nobody.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task TestRecordingAPuzzleThatIsNotThereIsRefused()
    {
        var nothing = () => _players.RecordSolveAsync(
            "player", new RecordSolveRequestDto("nothing", 1000, 0));

        await nothing.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Theory]
    [InlineData(-1, 0, 0)]
    [InlineData(0, -1, 0)]
    [InlineData(0, 0, -1)]
    public async Task TestANumberNoSolveCouldHaveProducedIsRefused(long elapsed, int hints, int checks)
    {
        string puzzleId = await StoreAsync(_easy);

        var impossible = () => _players.RecordSolveAsync(
            "player", new RecordSolveRequestDto(puzzleId, elapsed, hints, Checks: checks));

        await impossible.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestAPuzzleThatHasLeftTheLibraryCanStillBeSolvedFromTheCopy()
    {
        string puzzleId = await StoreAsync(_easy);
        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(puzzleId, 1000, 0));
        await _editor.DeletePuzzleAsync(puzzleId);

        // Opened from somebody's history, where the board is laid out from the copy kept beside the
        // solve. A player meeting it for the first time has a first solve worth keeping.
        var result = await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 2000, 1));

        result.ElapsedMs.Should().Be(2000);
        result.InStore.Should().BeFalse();
        result.Values.Should().Be(ValueStrings.Normalise(_easy));
        result.GeometryId.Should().Be("standard-9x9");
    }

    [Fact]
    public async Task TestSolvingThePuzzleThrowsTheGameInProgressAway()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.SaveGameAsync("player", puzzleId, Game(WithValue(_easy, 2, '1')));
        await _players.SaveGameAsync("friend", puzzleId, Game(_easy));

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 1000, 0));

        // That player's, and nobody else's: somebody else is still in the middle of it.
        (await _players.GetGameAsync("player", puzzleId)).Should().BeNull();
        (await _players.GetGameAsync("friend", puzzleId)).Should().NotBeNull();
    }

    #endregion
    #region Reading a record back

    [Fact]
    public async Task TestAPlayersResultsCarryEnoughToListThem()
    {
        string puzzleId = await StoreAsync(_easy);
        await _editor.SetLabelAsync(puzzleId, new PuzzleLabelRequestDto("2026-09-13"));
        await _editor.RatePuzzleAsync(puzzleId);

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 45_000, 1));

        var result = (await _players.GetResultsAsync("player")).Single();

        result.PuzzleLabel.Should().Be("2026-09-13", "a listing shows what the puzzle is called");
        result.GeometryId.Should().Be("standard-9x9");
        result.Rating.Should().NotBeNull();
    }

    [Fact]
    public async Task TestTheSolvedIdsAreJustTheIds()
    {
        string first = await StoreAsync(_easy);
        string second = await StoreAsync(_other);

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(first, 45_000, 1));
        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(second, 30_000, 0));

        // What the random draw subtracts: this player's, and nobody else's
        (await _players.GetSolvedPuzzleIdsAsync("player")).Should().BeEquivalentTo([first]);
        (await _players.GetSolvedPuzzleIdsAsync("friend")).Should().BeEquivalentTo([second]);
    }

    [Fact]
    public async Task TestAPlayerWhoHasNeverPlayedHasSolvedNothing()
    {
        // Not a KeyNotFoundException, unlike reading a career. The question this answers is "what
        // has this person already had", and refusing it would turn choosing Nobody into an error
        // on a screen that is only trying to pick a puzzle.
        (await _players.GetSolvedPuzzleIdsAsync("nobody-at-all")).Should().BeEmpty();
    }

    [Fact]
    public async Task TestResultsCanBeNarrowedToOneCollection()
    {
        string here = await StoreAsync(_easy);
        string elsewhere = await StoreAsync(_other, "somewhere-else");

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(here, 1000, 0));
        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(elsewhere, 1000, 0));

        (await _players.GetResultsAsync("player")).Should().HaveCount(2);
        (await _players.GetResultsAsync("player", LibraryEditor.DefaultUserCollectionId))
            .Should().ContainSingle().Which.PuzzleId.Should().Be(here);
    }

    [Fact]
    public async Task TestAskingForSomebodyWhoIsNotThereIsRefused()
    {
        var nobody = () => _players.GetResultsAsync("nobody");

        await nobody.Should().ThrowAsync<KeyNotFoundException>();
    }

    #endregion
    #region The multiplayer question

    [Fact]
    public async Task TestOnePuzzleReportsEverybodyWhoFinishedItQuickestFirst()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 90_000, 0));
        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(puzzleId, 70_000, 3));

        var board = await _players.GetLeaderboardAsync(puzzleId, _everybody);

        board.PuzzleId.Should().Be(puzzleId);
        board.Results.Select(r => r.PlayerId).Should().Equal("friend", "player");
        board.Results.Select(r => r.ElapsedMs).Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task TestADrawOnTheClockIsBrokenByWhoNeededFewerHints()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 60_000, 4));
        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(puzzleId, 60_000, 1));

        // a standing that reshuffles on every read is not a standing
        var board = await _players.GetLeaderboardAsync(puzzleId, _everybody);
        board.Results.Select(r => r.PlayerId).Should().Equal("friend", "player");

        var again = await _players.GetLeaderboardAsync(puzzleId, _everybody);
        again.Results.Select(r => r.PlayerId).Should().Equal("friend", "player");
    }

    [Fact]
    public async Task TestADrawOnTheClockAndTheHintsIsBrokenByWhoCheckedLess()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 60_000, 1, Checks: 3));
        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(puzzleId, 60_000, 1, Checks: 1));

        var board = await _players.GetLeaderboardAsync(puzzleId, _everybody);

        board.Results.Select(r => r.PlayerId).Should().Equal("friend", "player");
    }

    [Fact]
    public async Task TestTheBoardHasOnlyTheCircleItWasAskedFor()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 90_000, 0));
        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(puzzleId, 70_000, 3));

        // what a player who is friends with nobody sees: themselves, and not a quicker stranger
        var board = await _players.GetLeaderboardAsync(puzzleId, new HashSet<string> { "player" });

        board.Results.Should().ContainSingle().Which.PlayerId.Should().Be("player");
    }

    [Fact]
    public async Task TestTheBoardSaysWhoEachRowIs()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(puzzleId, 70_000, 0));

        var board = await _players.GetLeaderboardAsync(puzzleId, _everybody);

        board.Results.Single().PlayerName.Should().Be("Friend");
    }

    [Fact]
    public async Task TestAPuzzleThatHasLeftTheLibraryStillHasABoard()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(puzzleId, 70_000, 0));
        await _editor.DeletePuzzleAsync(puzzleId);

        var board = await _players.GetLeaderboardAsync(puzzleId, _everybody);

        board.Results.Should().ContainSingle().Which.InStore.Should().BeFalse();
    }

    [Fact]
    public async Task TestAPuzzleNobodyHasFinishedHasAnEmptyBoardRatherThanNone()
    {
        string puzzleId = await StoreAsync(_easy);

        var board = await _players.GetLeaderboardAsync(puzzleId, _everybody);

        board.Results.Should().BeEmpty();
    }

    [Fact]
    public async Task TestDeletingAPuzzleLeavesTheRecordOfHavingSolvedIt()
    {
        string puzzleId = await StoreAsync(_easy);
        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 1000, 0));

        await _editor.DeletePuzzleAsync(puzzleId);

        // The two stores are separate files, so there is no cascade to carry the deletion across —
        // and on reflection that is the behaviour to want. A solve is a fact about the evening
        // somebody had; the puzzle leaving the library does not unmake it, and a corpus that gets
        // the puzzle back makes the record visible again.
        _users.PlayerResults.Should().ContainSingle().Which.PuzzleId.Should().Be(puzzleId);
    }

    [Fact]
    public async Task TestFinishingAPuzzleKeepsACopyOfIt()
    {
        string puzzleId = await StoreAsync(_easy);
        await _editor.SetLabelAsync(puzzleId, new PuzzleLabelRequestDto("2026-09-13"));

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 1000, 0));

        // The corpus is authored elsewhere and replaced wholesale; this side keeps things. A few
        // hundred characters is what it costs to be able to draw the board again whatever happens
        // to the library.
        var kept = _users.SolvedPuzzles.Single();

        kept.PublicId.Should().Be(puzzleId);
        kept.GeometryId.Should().Be("standard-9x9");
        kept.Givens.Should().Be(ValueStrings.Normalise(_easy));
        kept.Label.Should().Be("2026-09-13", "the name it was finished under is the one worth keeping");
    }

    [Fact]
    public async Task TestSolvingItAgainDoesNotTakeASecondCopy()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 1000, 0));
        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(puzzleId, 900, 0));

        // two players, two records, one grid
        _users.SolvedPuzzles.Should().ContainSingle();
        _users.PlayerResults.Should().HaveCount(2);
    }

    [Fact]
    public async Task TestAResultWhosePuzzleIsGoneStillCarriesTheGrid()
    {
        string puzzleId = await StoreAsync(_easy);
        await _editor.SetLabelAsync(puzzleId, new PuzzleLabelRequestDto("2026-09-13"));
        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 1000, 0));

        await _editor.DeletePuzzleAsync(puzzleId);

        // The point of the copy: deleting a puzzle in the builder costs the library a row and the
        // player nothing. Everything a board needs comes back, so the solve is still openable.
        var result = (await _players.GetResultsAsync("player")).Single();

        result.InStore.Should().BeFalse();
        result.Values.Should().Be(ValueStrings.Normalise(_easy));
        result.GeometryId.Should().Be("standard-9x9");
        result.PuzzleLabel.Should().Be("2026-09-13");
        result.Rating.Should().BeNull("a rating is a measurement of a stored puzzle, and there is none");
    }

    [Fact]
    public async Task TestTheGridIsNotSentForAPuzzleTheStoreStillHas()
    {
        string puzzleId = await StoreAsync(_easy);
        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 1000, 0));

        // A request away, and a career of clue strings on every listing would be paying for the
        // rare case on every row.
        (await _players.GetResultsAsync("player")).Single().Values.Should().BeNull();
    }

    [Fact]
    public async Task TestOlderSolvesAreCaughtUpWhileTheirPuzzlesAreStillThere()
    {
        string puzzleId = await StoreAsync(_easy);
        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 1000, 0));

        // a record written before copies were kept
        _users.SolvedPuzzles.RemoveRange(_users.SolvedPuzzles);
        await _users.SaveChangesAsync();

        (await _players.RememberSolvedPuzzlesAsync()).Should().Be(1);
        _users.SolvedPuzzles.Single().PublicId.Should().Be(puzzleId);

        // and it is not work that repeats itself
        (await _players.RememberSolvedPuzzlesAsync()).Should().Be(0);
    }

    [Fact]
    public async Task TestCatchingUpCannotRecoverAPuzzleThatHasAlreadyGone()
    {
        string puzzleId = await StoreAsync(_easy);
        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 1000, 0));

        _users.SolvedPuzzles.RemoveRange(_users.SolvedPuzzles);
        await _users.SaveChangesAsync();
        await _editor.DeletePuzzleAsync(puzzleId);

        // Nothing anywhere has that grid any more, which is the one case a finished puzzle cannot
        // be shown again. The record stands, listed and honest about it.
        (await _players.RememberSolvedPuzzlesAsync()).Should().Be(0);

        var result = (await _players.GetResultsAsync("player")).Single();

        result.InStore.Should().BeFalse();
        result.Values.Should().BeNull();
        result.ElapsedMs.Should().Be(1000);
    }

    [Fact]
    public async Task TestAResultWhosePuzzleIsGoneIsStillListed()
    {
        string kept = await StoreAsync(_easy);
        string deleted = await StoreAsync(_other);

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(kept, 1000, 0));
        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(deleted, 2000, 0));

        await _editor.DeletePuzzleAsync(deleted);

        // Listed bare rather than left out. These rows used to be dropped — there is nothing to say
        // about a puzzle this store does not have except the hash of one — and what that actually
        // did was unsolve an evening somebody had spent, whenever a puzzle was deleted or a corpus
        // was replaced by a push. What is solved stays solved; what is gone says so.
        var results = await _players.GetResultsAsync("player");

        results.Should().HaveCount(2);

        var orphan = results.Single(r => r.PuzzleId == deleted);
        orphan.InStore.Should().BeFalse();
        orphan.ElapsedMs.Should().Be(2000, "the solve is the record, not the puzzle");
        orphan.Rating.Should().BeNull("nothing is left in the corpus to have been measured");

        results.Single(r => r.PuzzleId == kept).InStore.Should().BeTrue();
    }

    [Fact]
    public async Task TestACollectionFilterStillLeavesOutWhatIsNotInIt()
    {
        string kept = await StoreAsync(_easy);
        string deleted = await StoreAsync(_other);

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(kept, 1000, 0));
        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(deleted, 2000, 0));

        await _editor.DeletePuzzleAsync(deleted);

        // "Which of these have I had" is a different question from "what have I done": a puzzle the
        // store has never heard of is in no collection, so it is not an answer to it.
        var narrowed = await _players.GetResultsAsync("player", LibraryEditor.DefaultUserCollectionId);

        narrowed.Should().ContainSingle().Which.PuzzleId.Should().Be(kept);
    }

    [Fact]
    public async Task TestARatingFromAnOlderCatalogueIsShownAsStaleRatherThanNotAtAll()
    {
        string puzzleId = await StoreAsync(_easy);
        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 1000, 0));

        // What re-banding the catalogue does to every rating in the store at once. Reported as the
        // measurement it is, marked not current — because a history whose difficulties all vanish
        // the day a technique moves band is a list of rows nothing tells apart.
        await RateUnderAnOlderCatalogueAsync(puzzleId, SolverStrategyLevel.Expert);

        var result = (await _players.GetResultsAsync("player")).Single();

        result.Rating.Should().NotBeNull();
        result.Rating!.Current.Should().BeFalse();
        result.Rating.Level.Should().Be(nameof(SolverStrategyLevel.Expert));
    }

    [Fact]
    public async Task TestTheCurrentCatalogueWinsOverAnOlderOne()
    {
        string puzzleId = await StoreAsync(_easy);
        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 1000, 0));

        await RateUnderAnOlderCatalogueAsync(puzzleId, SolverStrategyLevel.Expert);
        await _editor.RatePuzzleAsync(puzzleId);

        var result = (await _players.GetResultsAsync("player")).Single();

        result.Rating.Should().NotBeNull();
        result.Rating!.Current.Should().BeTrue("a measurement of the running engine beats an older one");
        result.Rating.Level.Should().NotBe(nameof(SolverStrategyLevel.Expert));
    }

    [Fact]
    public async Task TestARecordSurvivesTheCorpusBeingRebuilt()
    {
        string puzzleId = await StoreAsync(_easy);
        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 1000, 0));

        // What a push of a re-imported corpus does: the same puzzle comes back, but as a different
        // row with a different surrogate key. Keyed by that key the record would now describe a
        // solve of whatever else landed on the number; keyed by the content hash it still describes
        // this puzzle, which is the whole reason the column holds one.
        await _editor.DeletePuzzleAsync(puzzleId);
        string reimported = await StoreAsync(_easy);

        reimported.Should().Be(puzzleId, "identity is the content, not the row number");

        var results = await _players.GetResultsAsync("player");
        results.Should().ContainSingle().Which.ElapsedMs.Should().Be(1000);
    }

    #endregion
    #region Restore points

    [Fact]
    public async Task TestARestorePointKeepsTheValuesAndEveryMark()
    {
        string puzzleId = await StoreAsync(_easy);
        var marks = MarksWith((2, "12"), (3, "468"));

        await _players.SaveRestorePointAsync(
            "player", puzzleId, new SaveRestorePointRequestDto(WithValue(_easy, 2, '1'), marks));

        // Read back through the store rather than handed back from the save, so that the marks have
        // been through the column and out again.
        var point = await _players.GetRestorePointAsync("player", puzzleId);

        point.Should().NotBeNull();
        point!.PuzzleId.Should().Be(puzzleId);
        point.Values.Should().Be(WithValue(_easy, 2, '1'));
        point.Marks.Should().Equal(marks);
        point.SavedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task TestNothingSavedIsNothingRatherThanAnError()
    {
        string puzzleId = await StoreAsync(_easy);

        (await _players.GetRestorePointAsync("player", puzzleId)).Should().BeNull();
        (await _players.GetRestorePointAsync("player", "not-a-puzzle")).Should().BeNull();
    }

    [Fact]
    public async Task TestSavingAgainReplacesTheRestorePointRatherThanAddingOne()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.SaveRestorePointAsync(
            "player", puzzleId, new SaveRestorePointRequestDto(_easy, MarksWith((2, "12"))));
        await _players.SaveRestorePointAsync(
            "player", puzzleId, new SaveRestorePointRequestDto(WithValue(_easy, 2, '1'), MarksWith()));

        // one per puzzle: the second save is the one that is there, and it is the only one
        _users.RestorePoints.Should().ContainSingle();

        var point = await _players.GetRestorePointAsync("player", puzzleId);
        point!.Values.Should().Be(WithValue(_easy, 2, '1'));
        point.Marks.Should().OnlyContain(marks => marks.Length == 0);
    }

    [Fact]
    public async Task TestTwoPlayersKeepARestorePointEachOnTheSamePuzzle()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.SaveRestorePointAsync(
            "player", puzzleId, new SaveRestorePointRequestDto(WithValue(_easy, 2, '1'), MarksWith()));
        await _players.SaveRestorePointAsync(
            "friend", puzzleId, new SaveRestorePointRequestDto(WithValue(_easy, 2, '4'), MarksWith()));

        (await _players.GetRestorePointAsync("player", puzzleId))!.Values.Should().Be(WithValue(_easy, 2, '1'));
        (await _players.GetRestorePointAsync("friend", puzzleId))!.Values.Should().Be(WithValue(_easy, 2, '4'));
    }

    [Fact]
    public async Task TestSolvingThePuzzleThrowsItsRestorePointAway()
    {
        string puzzleId = await StoreAsync(_easy);
        string otherId = await StoreAsync(_other);

        await _players.SaveRestorePointAsync("player", puzzleId, new SaveRestorePointRequestDto(_easy, MarksWith()));
        await _players.SaveRestorePointAsync("friend", puzzleId, new SaveRestorePointRequestDto(_easy, MarksWith()));
        await _players.SaveRestorePointAsync("player", otherId, new SaveRestorePointRequestDto(_other, MarksWith()));

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 1000, 0));

        // That player's, on that puzzle, and nothing else: somebody else is still in the middle of
        // it, and the other puzzle has not been finished by anybody.
        (await _players.GetRestorePointAsync("player", puzzleId)).Should().BeNull();
        (await _players.GetRestorePointAsync("friend", puzzleId)).Should().NotBeNull();
        (await _players.GetRestorePointAsync("player", otherId)).Should().NotBeNull();
    }

    [Fact]
    public async Task TestAPuzzleThatHasLeftTheLibraryCanStillHaveOne()
    {
        string puzzleId = await StoreAsync(_easy);
        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(puzzleId, 1000, 0));
        await _editor.DeletePuzzleAsync(puzzleId);

        // Opened again from somebody's history, where the clues come from the copy kept beside the
        // solve — and that copy is what the board is checked against.
        var point = await _players.SaveRestorePointAsync(
            "player", puzzleId, new SaveRestorePointRequestDto(WithValue(_easy, 2, '1'), MarksWith()));

        point.Values.Should().Be(WithValue(_easy, 2, '1'));
    }

    [Fact]
    public async Task TestARestorePointForSomebodyOrSomethingNotThereIsRefused()
    {
        string puzzleId = await StoreAsync(_easy);

        var nobody = () => _players.SaveRestorePointAsync(
            "nobody", puzzleId, new SaveRestorePointRequestDto(_easy, MarksWith()));
        var nothing = () => _players.SaveRestorePointAsync(
            "player", "not-a-puzzle", new SaveRestorePointRequestDto(_easy, MarksWith()));

        await nobody.Should().ThrowAsync<KeyNotFoundException>();
        await nothing.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task TestABoardThatIsNotOfThePuzzleIsRefused()
    {
        string puzzleId = await StoreAsync(_easy);

        // the clue in cell 0 is a 5
        string[] boards = [_easy[..80], _easy + "0", WithValue(_easy, 0, '6'), _other];

        foreach (string board in boards)
        {
            var saving = () => _players.SaveRestorePointAsync(
                "player", puzzleId, new SaveRestorePointRequestDto(board, MarksWith()));

            await saving.Should().ThrowAsync<ArgumentException>(board);
        }

        _users.RestorePoints.Should().BeEmpty();
    }

    [Fact]
    public async Task TestMarksThatCannotBeABoardsAreRefused()
    {
        string puzzleId = await StoreAsync(_easy);

        IReadOnlyList<string>[] markings =
        [
            [.. MarksWith().Skip(1)],
            [.. MarksWith(), ""],
            MarksWith((2, "1123")),
            MarksWith((2, new string('x', PlayerLibrary.MaxMarksPerCell + 1)))
        ];

        foreach (var marks in markings)
        {
            var saving = () => _players.SaveRestorePointAsync(
                "player", puzzleId, new SaveRestorePointRequestDto(_easy, marks));

            await saving.Should().ThrowAsync<ArgumentException>();
        }

        _users.RestorePoints.Should().BeEmpty();
    }

    #endregion
    #region The circle's results

    [Fact]
    public async Task TestTheCircleIsEverySolveOfTheOnesNamedAndNobodyElse()
    {
        string first = await StoreAsync(_easy);
        string second = await StoreAsync(_other);

        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(first, 90_000, 1));
        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(first, 70_000, 0));
        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(second, 50_000, 0));
        await _players.CreatePlayerAsync(new PlayerRequestDto("A Stranger"));
        await _players.RecordSolveAsync("a-stranger", new RecordSolveRequestDto(second, 10_000, 0));

        var results = await _players.GetCircleResultsAsync(new HashSet<string> { "player", "friend" });

        // every solve of both, one row each, and none of the stranger's
        results.Should().HaveCount(3);
        results.Select(r => r.PlayerId).Should().NotContain("a-stranger");
        results.Where(r => r.PuzzleId == first).Select(r => r.PlayerId)
            .Should().BeEquivalentTo(["player", "friend"]);
    }

    [Fact]
    public async Task TestEachOfTheCirclesRowsSaysWhoItIsAndWhereThePuzzleIsFiled()
    {
        string puzzleId = await StoreAsync(_easy, "daily-test");

        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(puzzleId, 70_000, 0));

        var row = (await _players.GetCircleResultsAsync(new HashSet<string> { "friend" })).Single();

        row.PlayerName.Should().Be("Friend");
        row.CollectionIds.Should().Equal("daily-test");
    }

    [Fact]
    public async Task TestAPuzzleThatHasLeftTheLibraryIsInNoCollection()
    {
        string puzzleId = await StoreAsync(_easy);
        await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(puzzleId, 70_000, 0));
        await _editor.DeletePuzzleAsync(puzzleId);

        var row = (await _players.GetCircleResultsAsync(new HashSet<string> { "friend" })).Single();

        row.InStore.Should().BeFalse();
        row.CollectionIds.Should().BeEmpty("there is no membership left to report, and empty is not unknown");
        row.Values.Should().Be(ValueStrings.Normalise(_easy), "and it still opens from the copy");
    }

    [Fact]
    public async Task TestAPlayersOwnHistoryIsNotWeighedDownWithThem()
    {
        string puzzleId = await StoreAsync(_easy);
        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(puzzleId, 70_000, 0));

        var row = (await _players.GetResultsAsync("player")).Single();

        // nothing on a player's own list asks which collection a puzzle is in, or who solved it
        row.CollectionIds.Should().BeNull();
        row.PlayerName.Should().BeNull();
    }

    #endregion
    #region Games in progress

    [Fact]
    public async Task TestAGameComesBackExactlyAsItWasSaved()
    {
        string puzzleId = await StoreAsync(_easy);
        var marks = MarksWith((2, "12"), (3, "468"));
        var history = new List<BoardDto> { new(_easy, MarksWith()), new(_easy, MarksWith((2, "12"))) };

        await _players.SaveGameAsync("player", puzzleId, new SaveGameRequestDto(
            "Tuesday", WithValue(_easy, 2, '1'), marks, history, ElapsedMs: 61_000,
            HintKeys: ["Naked Single|5:4"], CheckKeys: ["abc"], MarksFilled: true));

        // read back through the store, so every list has been through its column and out again
        var game = await _players.GetGameAsync("player", puzzleId);

        game.Should().NotBeNull();
        game!.Name.Should().Be("Tuesday");
        game.GeometryId.Should().Be("standard-9x9");
        game.Clues.Should().Be(ValueStrings.Normalise(_easy));
        game.Values.Should().Be(WithValue(_easy, 2, '1'));
        game.Marks.Should().Equal(marks);
        game.History.Should().HaveCount(2);
        game.History[1].Marks.Should().Equal(MarksWith((2, "12")));
        game.ElapsedMs.Should().Be(61_000);
        game.HintKeys.Should().Equal("Naked Single|5:4");
        game.CheckKeys.Should().Equal("abc");
        game.MarksFilled.Should().BeTrue();
    }

    [Fact]
    public async Task TestNoGameIsNothingRatherThanAnError()
    {
        string puzzleId = await StoreAsync(_easy);

        (await _players.GetGameAsync("player", puzzleId)).Should().BeNull();
        (await _players.GetGamesAsync("player")).Should().BeEmpty();
    }

    [Fact]
    public async Task TestSavingAgainReplacesTheGameAndKeepsWhenItStarted()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.SaveGameAsync("player", puzzleId, Game(_easy));
        var started = (await _players.GetGameAsync("player", puzzleId))!.StartedAt;
        await Task.Delay(20);

        await _players.SaveGameAsync("player", puzzleId, Game(WithValue(_easy, 2, '1')));

        _users.SavedGames.Should().ContainSingle("one game per puzzle");

        var game = await _players.GetGameAsync("player", puzzleId);
        game!.Values.Should().Be(WithValue(_easy, 2, '1'));
        game.StartedAt.Should().Be(started, "a list ordered by this must not reshuffle as games are played");
        game.SavedAt.Should().BeAfter(started);
    }

    [Fact]
    public async Task TestTheListSaysHowFarInEachGameIsAndWhatItIsWorth()
    {
        string first = await StoreAsync(_easy);
        string second = await StoreAsync(_other);
        await _editor.RatePuzzleAsync(first);

        await _players.SaveGameAsync("player", first, Game(WithValue(_easy, 2, '1')));
        await Task.Delay(20);
        await _players.SaveGameAsync("player", second, Game(_other));

        var games = await _players.GetGamesAsync("player");

        // newest started first
        games.Select(g => g.PuzzleId).Should().Equal(second, first);

        var tuesday = games.Single(g => g.PuzzleId == first);
        tuesday.Filled.Should().Be(ValueStrings.CountGivens(_easy) + 1);
        tuesday.Total.Should().Be(81);
        tuesday.Clues.Should().Be(ValueStrings.Normalise(_easy));
        tuesday.Rating.Should().NotBeNull("the corpus still has the puzzle and has measured it");
    }

    [Fact]
    public async Task TestEachPlayerHasTheirOwnGames()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.SaveGameAsync("player", puzzleId, Game(WithValue(_easy, 2, '1')));
        await _players.SaveGameAsync("friend", puzzleId, Game(WithValue(_easy, 2, '4')));

        (await _players.GetGameAsync("player", puzzleId))!.Values.Should().Be(WithValue(_easy, 2, '1'));
        (await _players.GetGameAsync("friend", puzzleId))!.Values.Should().Be(WithValue(_easy, 2, '4'));
        (await _players.GetGamesAsync("player")).Should().ContainSingle();
    }

    [Fact]
    public async Task TestAGameCarriesOnAfterTheLibraryLosesThePuzzle()
    {
        string puzzleId = await StoreAsync(_easy);
        await _players.SaveGameAsync("player", puzzleId, Game(_easy));

        await _editor.DeletePuzzleAsync(puzzleId);

        // the row's own copy of the clues is what it is checked against from now on
        await _players.SaveGameAsync("player", puzzleId, Game(WithValue(_easy, 2, '1')));

        var listed = (await _players.GetGamesAsync("player")).Single();
        listed.Clues.Should().Be(ValueStrings.Normalise(_easy));
        listed.Rating.Should().BeNull();
    }

    [Fact]
    public async Task TestDiscardingAGameLeavesNothingBehind()
    {
        string puzzleId = await StoreAsync(_easy);
        await _players.SaveGameAsync("player", puzzleId, Game(_easy));

        await _players.DeleteGameAsync("player", puzzleId);
        await _players.DeleteGameAsync("player", puzzleId);

        (await _players.GetGameAsync("player", puzzleId)).Should().BeNull("and twice is not an error");
    }

    [Fact]
    public async Task TestAGameForSomebodyOrSomethingNotThereIsRefused()
    {
        string puzzleId = await StoreAsync(_easy);

        var nobody = () => _players.SaveGameAsync("nobody", puzzleId, Game(_easy));
        var nothing = () => _players.SaveGameAsync("player", "not-a-puzzle", Game(_easy));

        await nobody.Should().ThrowAsync<KeyNotFoundException>();
        await nothing.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task TestAGameThatIsNotOfThePuzzleIsRefused()
    {
        string puzzleId = await StoreAsync(_easy);

        SaveGameRequestDto[] games =
        [
            Game(WithValue(_easy, 0, '6')),
            Game(_easy) with { History = [new BoardDto(_other, MarksWith())] },
            Game(_easy) with { History = [.. Enumerable.Repeat(new BoardDto(_easy, MarksWith()), PlayerLibrary.MaxHistory + 1)] },
            Game(_easy) with { ElapsedMs = -1 },
            Game(_easy) with { HintKeys = [""] },
            Game(_easy) with { CheckKeys = [new string('x', PlayerLibrary.MaxHelpKeyLength + 1)] }
        ];

        foreach (var game in games)
        {
            var saving = () => _players.SaveGameAsync("player", puzzleId, game);

            await saving.Should().ThrowAsync<ArgumentException>();
        }

        _users.SavedGames.Should().BeEmpty();
    }

    [Fact]
    public async Task TestTheSameHelpTwiceIsKeptOnce()
    {
        string puzzleId = await StoreAsync(_easy);

        await _players.SaveGameAsync("player", puzzleId, Game(_easy) with
        {
            HintKeys = ["a", "a", "b"], CheckKeys = ["c", "c"]
        });

        var game = await _players.GetGameAsync("player", puzzleId);
        game!.HintKeys.Should().Equal("a", "b");
        game.CheckKeys.Should().Equal("c");
    }

    [Fact]
    public async Task TestTheOldestGamesGoOnceThereAreTooMany()
    {
        // Puzzles cheaply, as copies kept beside solves: a game can be saved on any puzzle this
        // store can account for, and a copy is one row rather than a corpus import.
        List<string> ids = [.. Enumerable.Range(0, PlayerLibrary.MaxSavedGames + 1).Select(i => $"copy{i:D12}")];

        _users.SolvedPuzzles.AddRange(ids.Select(id => new Data.Entities.SolvedPuzzle
        {
            PublicId = id,
            GeometryId = "standard-9x9",
            Givens = ValueStrings.Normalise(_easy),
            SavedAt = DateTimeOffset.UtcNow
        }));
        await _users.SaveChangesAsync();

        foreach (string id in ids)
            await _players.SaveGameAsync("player", id, Game(_easy));

        var kept = await _players.GetGamesAsync("player");

        kept.Should().HaveCount(PlayerLibrary.MaxSavedGames);
        kept.Select(g => g.PuzzleId).Should().NotContain(ids[0], "the one touched longest ago goes");
    }

    #endregion
    #region Private and protected members

    /// <summary>Everybody the store starts with, as the circle a leaderboard is narrowed to.</summary>
    private static readonly IReadOnlySet<string> _everybody = new HashSet<string> { "player", "friend" };

    /// <summary>A game of a 9x9 with this board on it, no marks, and nothing else said.</summary>
    private static SaveGameRequestDto Game(string values) => new("A game", values, MarksWith());

    /// <summary>A 9x9's marks, one entry per cell, empty except where named.</summary>
    private static string[] MarksWith(params (int Cell, string Marks)[] marked)
    {
        string[] marks = [.. Enumerable.Repeat("", 81)];

        foreach (var (cell, symbols) in marked)
            marks[cell] = symbols;

        return marks;
    }

    private static string WithValue(string values, int cell, char symbol) =>
        values[..cell] + symbol + values[(cell + 1)..];

    /// <summary>
    /// Files a rating against a puzzle under a catalogue that is not the running one — what every
    /// stored rating becomes the moment a technique moves band.
    /// </summary>
    private async Task RateUnderAnOlderCatalogueAsync(string publicId, SolverStrategyLevel level)
    {
        var puzzle = await _context.Puzzles.FirstAsync(p => p.PublicId == publicId);

        _context.Ratings.Add(new Data.Entities.Rating
        {
            PuzzleId = puzzle.Id,
            EngineVersion = "0.0.0",
            CatalogueHash = "an-older-catalogue",
            Level = level,
            MaxLevel = level,
            Solved = true,
            RatedAt = DateTimeOffset.UtcNow.AddYears(-1)
        });

        await _context.SaveChangesAsync();
    }

    private async Task<string> StoreAsync(string values, string? collectionId = null)
    {
        // only the default user collection makes itself on first save; any other has to exist
        if (collectionId is { Length: > 0 } named)
            await _editor.CreateCollectionAsync(new CollectionRequestDto(named, named));

        var saved = await _editor.SavePuzzleAsync(
            collectionId ?? LibraryEditor.DefaultUserCollectionId,
            new SavePuzzleRequestDto("standard-9x9", values));

        return saved.Id;
    }

    #endregion
}
