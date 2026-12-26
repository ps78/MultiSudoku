using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Entities;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// Keeping what was scanned: milestone M2 of docs/ar-plan.md.
/// <para>
/// The properties worth pinning are the server's: it decides what is kept, whatever the client
/// claimed — the id is computed, the solutions counted and the puzzle rated here — and a kept scan
/// is a puzzle like any other afterwards, played, saved and recorded through the paths that already
/// cope with a puzzle the corpus does not have.
/// </para>
/// </summary>
public class TestScanLibrary : IDisposable
{
    #region Fields

    private const string _puzzle =
        "530070000600195000098000060800060003400803001700020006060000280000419005000080079";

    private const string _solution =
        "534678912672195348198342567859761423426853791713924856961537284287419635345286179";

    private const string _other =
        "020000000000600003074080000000003002080040010600500000000010780500009000000000040";

    private const string _shape = "standard-9x9";

    private readonly string _path;
    private readonly string _userPath;
    private readonly PuzzleDbContext _context;
    private readonly UserDbContext _users;
    private readonly ScanLibrary _scans;
    private readonly PlayerLibrary _players;
    private readonly FriendLibrary _friends;
    private readonly LibraryEditor _editor;

    public TestScanLibrary()
    {
        string stem = Path.Combine(Path.GetTempPath(), $"multisudoku-scans-{Guid.NewGuid():N}");
        _path = stem + ".db";
        _userPath = stem + ".user.db";

        _context = PuzzleDatabase.Open(_path);
        PuzzleDatabase.Migrate(_context);
        CatalogueSeed.ApplyAsync(_context).GetAwaiter().GetResult();

        _users = UserDatabase.Open(_userPath);
        UserDatabase.Migrate(_users);
        TestPlayers.Add(_users);

        var catalog = new GeometryCatalog();
        var solvers = new SolverPool(catalog);
        var puzzles = new PuzzleService(catalog, solvers);

        _editor = new LibraryEditor(_context, puzzles);
        _players = new PlayerLibrary(_context, _users);
        _friends = new FriendLibrary(_users);
        _scans = new ScanLibrary(_context, _users, puzzles, solvers, new PuzzleLibrary(_context, catalog));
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
    #region Keeping

    [Fact]
    public async Task TestANewPuzzleIsKeptRatedAndCreditedToItsScanner()
    {
        var kept = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle, "Zeit, Saturday"));

        kept.Outcome.Should().Be("kept");
        kept.Label.Should().Be("Zeit, Saturday");
        kept.FirstScannedBy.Should().Be("Player");
        kept.Rating.Should().NotBeNull();
        kept.Rating!.Solved.Should().BeTrue();
        kept.Rating.Current.Should().BeTrue();

        var row = await _users.ScannedPuzzles.SingleAsync();
        row.PublicId.Should().Be(kept.PuzzleId);
        row.Givens.Should().Be(_puzzle);
        row.Solution.Should().Be(_solution, "the one solution is found when the puzzle is kept");
        row.FirstScannedBy.Should().Be("player");
    }

    [Fact]
    public async Task TestTheIdIsTheOneTheCorpusWouldGiveIt()
    {
        var kept = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle));

        // the same puzzle saved in the builder: one computation, so one id
        var saved = await _editor.SavePuzzleAsync(LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto(_shape, _puzzle));

        kept.PuzzleId.Should().Be(saved.Id);
    }

    [Fact]
    public async Task TestDotsAndZerosAreTheSamePuzzle()
    {
        var zeros = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle));
        var dots = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle.Replace('0', '.')));

        dots.PuzzleId.Should().Be(zeros.PuzzleId);
        dots.Outcome.Should().Be("again");
    }

    [Fact]
    public async Task TestASecondScannerSharesTheFirstOnesRow()
    {
        var first = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle, "Zeit"));
        var second = await _scans.KeepAsync("friend", new ScanRequestDto(_shape, _puzzle, "Saturday paper"));

        second.Outcome.Should().Be("shared");
        second.PuzzleId.Should().Be(first.PuzzleId);
        second.FirstScannedBy.Should().Be("Player", "the credit stays with whoever scanned it first");
        second.Label.Should().Be("Saturday paper", "the name is the scanner's own");

        (await _users.ScannedPuzzles.CountAsync()).Should().Be(1);
        (await _users.PlayerScans.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task TestScanningTheSamePageAgainIsTheSameScan()
    {
        await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle));
        var again = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle, "Named the second time"));

        again.Outcome.Should().Be("again");
        again.Label.Should().Be("Named the second time");
        (await _users.PlayerScans.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task TestALibraryPuzzleIsAnsweredByReferenceAndNeverCopied()
    {
        var saved = await _editor.SavePuzzleAsync(LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto(_shape, _puzzle));
        await _editor.SetLabelAsync(saved.Id, new PuzzleLabelRequestDto("2026-10-09"));

        var answer = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle));

        answer.Outcome.Should().Be("library");
        answer.PuzzleId.Should().Be(saved.Id);
        answer.Label.Should().Be("2026-10-09");
        answer.FirstScannedBy.Should().BeNull();

        (await _users.ScannedPuzzles.CountAsync()).Should().Be(0);
        (await _users.PlayerScans.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task TestAnAmbiguousBoardIsRefusedWhateverTheClientClaimed()
    {
        // the puzzle with most of its clues missed
        string ambiguous = "530070000" + new string('0', 72);

        var act = () => _scans.KeepAsync("player", new ScanRequestDto(_shape, ambiguous));

        (await act.Should().ThrowAsync<ArgumentException>()).WithMessage("*more than one solution*");
        (await _users.ScannedPuzzles.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task TestAnImpossibleBoardIsRefused()
    {
        // a misread 8 for the 1 in row 1: the clues no longer agree with each other anywhere a
        // house would show it, and there is no solution
        string impossible = "530070000600195000098000060800060003400803008700020006060000280000419005000080079";

        var act = () => _scans.KeepAsync("player", new ScanRequestDto(_shape, impossible));

        (await act.Should().ThrowAsync<ArgumentException>()).WithMessage("*no solution*");
    }

    [Fact]
    public async Task TestClashingCluesAreRefused()
    {
        // two 5s in the first row
        string clash = "550070000" + _puzzle[9..];

        var act = () => _scans.KeepAsync("player", new ScanRequestDto(_shape, clash));

        await act.Should().ThrowAsync<ArgumentException>();
        (await _users.ScannedPuzzles.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task TestAFullBoardIsASolutionNotAPuzzle()
    {
        var act = () => _scans.KeepAsync("player", new ScanRequestDto(_shape, _solution));

        (await act.Should().ThrowAsync<ArgumentException>()).WithMessage("*solution, not a puzzle*");
    }

    [Theory]
    [InlineData("standard-16x16")]
    [InlineData("cross5-9x9")]
    [InlineData("")]
    public async Task TestOnlyAShapeTheReaderCanProduceIsKept(string shape)
    {
        var act = () => _scans.KeepAsync("player", new ScanRequestDto(shape, _puzzle));

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestCluesThatDoNotFitTheShapeAreRefused()
    {
        var act = () => _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle[..80]));

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestKeepingForSomebodyWhoIsNotThereIsRefused()
    {
        var act = () => _scans.KeepAsync("nobody-at-all", new ScanRequestDto(_shape, _puzzle));

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task TestADayHasAQuotaOfNewPuzzles()
    {
        var now = DateTimeOffset.UtcNow;

        for (int i = 0; i < ScanLibrary.MaxNewPerDay; i++)
        {
            _users.ScannedPuzzles.Add(new ScannedPuzzle
            {
                PublicId = $"{i:x16}",
                GeometryId = _shape,
                Givens = _other,
                Solution = _solution,
                FirstScannedBy = "player",
                CreatedAt = now.AddMinutes(-i)
            });
        }

        await _users.SaveChangesAsync();

        var act = () => _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle));
        await act.Should().ThrowAsync<InvalidOperationException>();

        // somebody else's day is their own, and a page already kept costs nothing
        (await _scans.KeepAsync("friend", new ScanRequestDto(_shape, _puzzle))).Outcome.Should().Be("kept");
        (await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle))).Outcome.Should().Be("shared");
    }

    [Fact]
    public async Task TestYesterdaysScansDoNotCountAgainstToday()
    {
        for (int i = 0; i < ScanLibrary.MaxNewPerDay; i++)
        {
            _users.ScannedPuzzles.Add(new ScannedPuzzle
            {
                PublicId = $"{i:x16}",
                GeometryId = _shape,
                Givens = _other,
                Solution = _solution,
                FirstScannedBy = "player",
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-2)
            });
        }

        await _users.SaveChangesAsync();

        (await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle))).Outcome.Should().Be("kept");
    }

    #endregion
    #region The Scanned list

    [Fact]
    public async Task TestAFriendsScansAreInTheListUnderTheirName()
    {
        await _scans.KeepAsync("friend", new ScanRequestDto(_shape, _puzzle, "From the bus"));
        await MakeFriendsAsync("player", "friend");

        var list = await _scans.GetScansAsync("player", await _friends.CircleOfAsync("player"));

        var row = list.Should().ContainSingle().Which;
        row.Mine.Should().BeFalse();
        row.Label.Should().Be("From the bus");
        row.ScannedBy.Should().Equal("Friend");
        row.FirstScannedBy.Should().Be("Friend");
        row.Givens.Should().Be(_puzzle);
        row.Rating.Should().NotBeNull();
    }

    [Fact]
    public async Task TestAStrangersScansAreNotInTheList()
    {
        await _scans.KeepAsync("friend", new ScanRequestDto(_shape, _puzzle));

        (await _scans.GetScansAsync("player", await _friends.CircleOfAsync("player"))).Should().BeEmpty();
    }

    [Fact]
    public async Task TestAPuzzleTwoFriendsScannedIsOneRowCalledWhatTheReaderCallsIt()
    {
        await _scans.KeepAsync("friend", new ScanRequestDto(_shape, _puzzle, "Hers"));
        await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle, "Mine"));
        await MakeFriendsAsync("player", "friend");

        var row = (await _scans.GetScansAsync("player", await _friends.CircleOfAsync("player")))
            .Should().ContainSingle().Which;

        row.Mine.Should().BeTrue();
        row.Label.Should().Be("Mine");
        row.ScannedBy.Should().Equal("Player", "Friend");
        row.FirstScannedBy.Should().Be("Friend");
    }

    [Fact]
    public async Task TestTheListIsNewestFirst()
    {
        var older = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle));
        var newer = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _other));

        var list = await _scans.GetScansAsync("player", new HashSet<string> { "player" });

        list.Select(row => row.PuzzleId).Should().Equal(newer.PuzzleId, older.PuzzleId);
    }

    [Fact]
    public async Task TestAScanCanBeNamedAndTheNameCleared()
    {
        var kept = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle));

        await _scans.SetLabelAsync("player", kept.PuzzleId, new ScanLabelRequestDto("  Zeit  "));
        (await Mine()).Label.Should().Be("Zeit");

        await _scans.SetLabelAsync("player", kept.PuzzleId, new ScanLabelRequestDto("   "));
        (await Mine()).Label.Should().BeNull();

        async Task<ScannedPuzzleDto> Mine() =>
            (await _scans.GetScansAsync("player", new HashSet<string> { "player" })).Single();
    }

    [Fact]
    public async Task TestOnlyAPuzzleYouScannedCanBeNamedByYou()
    {
        var kept = await _scans.KeepAsync("friend", new ScanRequestDto(_shape, _puzzle));

        var act = () => _scans.SetLabelAsync("player", kept.PuzzleId, new ScanLabelRequestDto("Not mine"));

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    #endregion
    #region Deleting

    [Fact]
    public async Task TestDeletingTheOnlyScanTakesThePuzzleWithIt()
    {
        var kept = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle));

        (await _scans.DeleteAsync("player", kept.PuzzleId)).Should().BeTrue();

        (await _users.ScannedPuzzles.AnyAsync()).Should().BeFalse();
        (await _users.PlayerScans.AnyAsync()).Should().BeFalse();
        (await _scans.GetScansAsync("player", new HashSet<string> { "player" })).Should().BeEmpty();
        (await _scans.FindAsync(kept.PuzzleId, "player")).Should().BeNull();
    }

    [Fact]
    public async Task TestDeletingYourScanLeavesTheOtherScannersTheirs()
    {
        var kept = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle, "Zeit"));
        await _scans.KeepAsync("friend", new ScanRequestDto(_shape, _puzzle, "Saturday paper"));

        (await _scans.DeleteAsync("player", kept.PuzzleId)).Should().BeFalse("somebody else still has it");

        var row = await _users.ScannedPuzzles.SingleAsync();
        row.FirstScannedBy.Should().Be("player", "the credit is a fact about the past and stays");
        (await _scans.GetScansAsync("friend", new HashSet<string> { "friend" })).Should().ContainSingle()
            .Which.Label.Should().Be("Saturday paper");
        (await _scans.GetScansAsync("player", new HashSet<string> { "player" })).Should().BeEmpty();
    }

    [Fact]
    public async Task TestDeletingAScanThrowsAwayYourGameOnItButKeepsYourSolves()
    {
        var kept = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _other));
        var solved = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle));

        await _players.SaveGameAsync("player", kept.PuzzleId, new SaveGameRequestDto(
            Values: _other, Marks: [.. Enumerable.Repeat("", 81)], History: [], ElapsedMs: 1000,
            HintKeys: [], CheckKeys: [], MarksFilled: false, Name: "Half done"));
        await _players.RecordSolveAsync("player", new RecordSolveRequestDto(solved.PuzzleId, 300_000, 0));

        await _scans.DeleteAsync("player", kept.PuzzleId);
        await _scans.DeleteAsync("player", solved.PuzzleId);

        (await _players.GetGameAsync("player", kept.PuzzleId)).Should().BeNull();
        (await _users.ScannedPuzzles.AnyAsync()).Should().BeFalse();

        var history = await _players.GetResultsAsync("player");
        history.Should().ContainSingle("a solve is a record, and a record is never deleted with its puzzle")
            .Which.PuzzleId.Should().Be(solved.PuzzleId);
    }

    [Fact]
    public async Task TestAPuzzleSomebodyElseIsPlayingStaysUntilTheyAreDone()
    {
        var kept = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle));

        // a friend opened it from the player's list and started, without scanning it themselves
        await _players.SaveGameAsync("friend", kept.PuzzleId, new SaveGameRequestDto(
            Values: _puzzle, Marks: [.. Enumerable.Repeat("", 81)], History: [], ElapsedMs: 1000,
            HintKeys: [], CheckKeys: [], MarksFilled: false, Name: "Player's"));

        (await _scans.DeleteAsync("player", kept.PuzzleId)).Should().BeFalse();

        (await _scans.FindAsync(kept.PuzzleId, "friend")).Should().NotBeNull();
        var record = await _players.RecordSolveAsync("friend", new RecordSolveRequestDto(kept.PuzzleId, 300_000, 0));
        record.PuzzleId.Should().Be(kept.PuzzleId);
    }

    [Fact]
    public async Task TestOnlyAPuzzleYouScannedCanBeDeletedByYou()
    {
        var kept = await _scans.KeepAsync("friend", new ScanRequestDto(_shape, _puzzle));

        var act = () => _scans.DeleteAsync("player", kept.PuzzleId);

        await act.Should().ThrowAsync<KeyNotFoundException>();
        (await _users.ScannedPuzzles.CountAsync()).Should().Be(1);
    }

    #endregion
    #region Playing a kept puzzle

    [Fact]
    public async Task TestAScanIsFoundByIdLikeAnyOtherPuzzle()
    {
        var kept = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle, "Zeit"));

        var puzzle = await _scans.FindAsync(kept.PuzzleId, "player");

        puzzle.Should().NotBeNull();
        puzzle!.Id.Should().Be(kept.PuzzleId);
        puzzle.GeometryId.Should().Be(_shape);
        puzzle.Values.Should().Be(_puzzle);
        puzzle.Label.Should().Be("Zeit");
        puzzle.Rating.Should().NotBeNull();

        (await _scans.FindAsync("0000000000000000", "player")).Should().BeNull();
    }

    [Fact]
    public async Task TestAScannedPuzzleIsPlayedToTheEndAndRecorded()
    {
        var kept = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle, "Zeit"));

        // saved part-way, as the board does on every change
        await _players.SaveGameAsync("player", kept.PuzzleId, new SaveGameRequestDto(
            Values: _puzzle, Marks: [.. Enumerable.Repeat("", 81)], History: [], ElapsedMs: 1000,
            HintKeys: [], CheckKeys: [], MarksFilled: false, Name: "Zeit"));

        (await _players.GetGamesAsync("player")).Should().ContainSingle()
            .Which.Rating.Should().NotBeNull("a scan is rated, so a game of one says how hard it is");

        var record = await _players.RecordSolveAsync("player", new RecordSolveRequestDto(kept.PuzzleId, 300_000, 0));

        record.PuzzleId.Should().Be(kept.PuzzleId);
        record.InStore.Should().BeTrue("a kept scan can be opened by id, so the client should ask for it");
        record.Rating.Should().NotBeNull();
        record.PuzzleLabel.Should().Be("Zeit");

        (await _players.GetGameAsync("player", kept.PuzzleId)).Should().BeNull("finishing throws the game away");

        var history = await _players.GetResultsAsync("player");
        history.Should().ContainSingle().Which.Rating.Should().NotBeNull();

        var board = await _players.GetLeaderboardAsync(kept.PuzzleId, new HashSet<string> { "player" });
        board.Results.Should().ContainSingle().Which.InStore.Should().BeTrue();
    }

    [Fact]
    public async Task TestAStaleRatingIsMeasuredAgainOnRead()
    {
        var kept = await _scans.KeepAsync("player", new ScanRequestDto(_shape, _puzzle));

        var row = await _users.ScannedPuzzles.SingleAsync();
        var rating = row.ReadRating()!;
        rating.CatalogueHash = "an-older-catalogue";
        row.WriteRating(rating);
        await _users.SaveChangesAsync();

        var puzzle = await _scans.FindAsync(kept.PuzzleId, "player");

        puzzle!.Rating!.Current.Should().BeTrue();
        (await _users.ScannedPuzzles.SingleAsync()).ReadRating()!.CatalogueHash
            .Should().Be(TechniqueMapper.CatalogueHash());
    }

    #endregion
    #region Private and protected members

    private async Task MakeFriendsAsync(string one, string other)
    {
        await _friends.RequestAsync(one, other);
        await _friends.RequestAsync(other, one);
    }

    #endregion
}
