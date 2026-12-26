using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// Two friends on one board, half of its grids each.
/// <para>
/// The properties worth pinning are the ones a player would feel go wrong: that nobody can write in
/// the other's grids, that Undo never takes back what the other one did, that the shared clock only
/// runs while somebody is looking, and that finishing files the whole solve for both — marked as
/// done together — in the same write that ends the game.
/// </para>
/// <para>
/// The board is a "twin four": two 4x4 grids sharing one 2x2 block, the smallest shape with an even
/// number of grids. Its puzzle is its own answer with three cells left out — one only in grid 0, one
/// only in grid 1, and one in the block they share — each the only gap in every house it is in, so
/// the answer is the only one.
/// </para>
/// </summary>
public class TestCoopLibrary : IDisposable
{
    #region Fields

    private const string _twin = "composed-twin-four";
    private const string _host = "player";
    private const string _guest = "friend";

    private readonly string _path;
    private readonly string _userPath;
    private readonly PuzzleDbContext _context;
    private readonly UserDbContext _users;
    private readonly GeometryCatalog _catalog = new();
    private readonly PuzzleService _puzzles;
    private readonly LibraryEditor _editor;
    private readonly FriendLibrary _friends;
    private readonly ManualTime _time = new();
    private readonly CoopHub _hub;
    private readonly CoopLibrary _coop;

    /// <summary>The twin's answer, and the three cells its puzzle leaves out.</summary>
    private readonly string _solution;
    private readonly int _onlyInGridZero;
    private readonly int _onlyInGridOne;
    private readonly int _shared;
    private readonly string _puzzleId;

    public TestCoopLibrary()
    {
        string stem = Path.Combine(Path.GetTempPath(), $"multisudoku-coop-{Guid.NewGuid():N}");
        _path = stem + ".db";
        _userPath = stem + ".user.db";

        _context = PuzzleDatabase.Open(_path);
        PuzzleDatabase.Migrate(_context);
        CatalogueSeed.ApplyAsync(_context).GetAwaiter().GetResult();

        _users = UserDatabase.Open(_userPath);
        UserDatabase.Migrate(_users);
        TestPlayers.Add(_users);

        _puzzles = new PuzzleService(_catalog, new SolverPool(_catalog));
        _editor = new LibraryEditor(_context, _puzzles);
        _friends = new FriendLibrary(_users);
        _hub = new CoopHub(_time);

        _coop = new CoopLibrary(
            _users,
            new PuzzleLibrary(_context, _catalog),
            _puzzles,
            _catalog,
            _friends,
            new PlayerLibrary(_context, _users),
            _hub);

        new GeometryEditor(_context, _catalog)
            .ComposeAsync(new ComposedShapeRequestDto(
                "Twin four", new PointDto(2, 2), [new PointDto(0, 0), new PointDto(2, 2)]))
            .GetAwaiter().GetResult();

        var cells = _catalog.GetGeometry(_twin).Cells;
        int At(int row, int col) => cells.Single(c => c.Position.Row == row && c.Position.Col == col).Id;

        _onlyInGridZero = At(0, 0);
        _onlyInGridOne = At(5, 5);
        _shared = At(2, 2);

        _solution = _puzzles.Solve(new PuzzleRequestDto(_twin, new string('0', cells.Count)), 1).Values;

        var clues = _solution.ToCharArray();
        foreach (int id in new[] { _onlyInGridZero, _onlyInGridOne, _shared })
            clues[id] = '0';

        _puzzleId = _editor.SavePuzzleAsync(LibraryEditor.DefaultUserCollectionId,
            new SavePuzzleRequestDto(_twin, new string(clues))).GetAwaiter().GetResult().Id;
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
    #region Asking

    [Fact]
    public async Task TestTheGridsAreSplitHalfEach()
    {
        var game = await StartAsync();

        game.Host.Grids.Should().ContainSingle();
        game.Guest.Grids.Should().ContainSingle();
        game.Host.Grids.Concat(game.Guest.Grids).Should().BeEquivalentTo([0, 1]);

        game.Host.Name.Should().Be("Player");
        game.Guest.Name.Should().Be("Friend");
        game.Status.Accepted.Should().BeFalse();
    }

    [Fact]
    public async Task TestOnlyAFriendCanBeAsked()
    {
        var asking = () => _coop.InviteAsync(_host, new CoopInviteRequestDto(_puzzleId, _guest));

        await asking.Should().ThrowAsync<InvalidOperationException>();

        // asked and not answered is not a friend either
        await _friends.RequestAsync(_host, _guest);
        await asking.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TestNobodyCanPlayTogetherWithThemselves()
    {
        var asking = () => _coop.InviteAsync(_host, new CoopInviteRequestDto(_puzzleId, _host));

        await asking.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestAShapeWithAnOddNumberOfGridsCannotBeSplit()
    {
        await BefriendAsync();

        var single = await _editor.SavePuzzleAsync(LibraryEditor.DefaultUserCollectionId,
            new SavePuzzleRequestDto("standard-9x9",
                "530070000600195000098000060800060003400803001700020006060000280000419005000080079"));

        var asking = () => _coop.InviteAsync(_host, new CoopInviteRequestDto(single.Id, _guest));

        await asking.Should().ThrowAsync<ArgumentException>().WithMessage("*1 grid*");
    }

    [Fact]
    public async Task TestAskingAgainIsTheGameAlreadyGoing()
    {
        var first = await StartAsync();

        // from either side
        var again = await _coop.InviteAsync(_host, new CoopInviteRequestDto(_puzzleId, _guest));
        var back = await _coop.InviteAsync(_guest, new CoopInviteRequestDto(_puzzleId, _host));

        again.Id.Should().Be(first.Id);
        back.Id.Should().Be(first.Id);
        (await _users.CoopGames.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task TestOnlyTheTwoOfThemCanSeeIt()
    {
        var game = await StartAsync();

        (await _coop.GetGamesAsync(_host)).Should().ContainSingle().Which.Id.Should().Be(game.Id);
        (await _coop.GetGamesAsync(_guest)).Should().ContainSingle().Which.Id.Should().Be(game.Id);

        var stranger = await new PlayerLibrary(_context, _users).CreatePlayerAsync(new PlayerRequestDto("Stranger"));

        (await _coop.GetGamesAsync(stranger.Id)).Should().BeEmpty();

        var looking = () => _coop.GetGameAsync(game.Id, stranger.Id);
        await looking.Should().ThrowAsync<KeyNotFoundException>();

        var moving = () => _coop.MoveAsync(game.Id, stranger.Id, Set(_shared, '1'));
        await moving.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task TestOnlyTheOneAskedCanSayYes()
    {
        var game = await StartAsync();

        (await _coop.JoinAsync(game.Id, _host)).Status.Accepted.Should().BeFalse();
        (await _coop.JoinAsync(game.Id, _guest)).Status.Accepted.Should().BeTrue();
    }

    #endregion
    #region Leaving, and coming back

    [Fact]
    public async Task TestLeavingKeepsTheGameGoingForTheOther()
    {
        var game = await StartAsync();
        var (hostsOwn, guestsOwn) = Own(game);
        var host = await _coop.WatchAsync(game.Id, _host);

        await _coop.LeaveAsync(game.Id, _guest);

        // the host is told, and is still playing
        var told = Drain(host).Last();
        told.Kind.Should().Be("status");
        told.Status!.Left.Should().Equal(_guest);

        await _coop.MoveAsync(game.Id, _host, Set(hostsOwn, '1'));

        // both still see it — the one who left has to, to be able to come back
        (await _coop.GetGamesAsync(_guest)).Should().ContainSingle().Which.Status.Left.Should().Equal(_guest);
        (await _coop.GetGameAsync(game.Id, _host)).Values[hostsOwn].Should().Be('1');
    }

    [Fact]
    public async Task TestWhoeverLeftCanComeBackWithoutBeingAskedAgain()
    {
        var game = await StartAsync();
        var (_, guestsOwn) = Own(game);

        await _coop.JoinAsync(game.Id, _guest);
        await _coop.LeaveAsync(game.Id, _guest);

        var back = await _coop.JoinAsync(game.Id, _guest);

        back.Status.Left.Should().BeEmpty();
        back.Status.Accepted.Should().BeTrue();

        await _coop.MoveAsync(game.Id, _guest, Set(guestsOwn, '2'));
        (await _coop.GetGameAsync(game.Id, _host)).Values[guestsOwn].Should().Be('2');
    }

    [Fact]
    public async Task TestSayingNoIsLeavingAndCanBeTakenBack()
    {
        var game = await StartAsync();

        await _coop.LeaveAsync(game.Id, _guest);
        (await _coop.GetGameAsync(game.Id, _host)).Status.Left.Should().Equal(_guest);

        var changedTheirMind = await _coop.JoinAsync(game.Id, _guest);

        changedTheirMind.Status.Accepted.Should().BeTrue();
        changedTheirMind.Status.Left.Should().BeEmpty();
    }

    [Fact]
    public async Task TestNobodyWritesInAGameTheyHaveLeft()
    {
        var game = await StartAsync();
        var (hostsOwn, _) = Own(game);

        await _coop.LeaveAsync(game.Id, _host);

        var moving = () => _coop.MoveAsync(game.Id, _host, Set(hostsOwn, '1'));
        var undoing = () => _coop.UndoAsync(game.Id, _host);
        var helped = () => _coop.HelpAsync(game.Id, _host, new CoopHelpRequestDto(HintKey: "a hint"));

        await moving.Should().ThrowAsync<InvalidOperationException>().WithMessage("*left*");
        await undoing.Should().ThrowAsync<InvalidOperationException>();
        await helped.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TestAskingAgainAfterLeavingIsComingBack()
    {
        var game = await StartAsync();

        await _coop.LeaveAsync(game.Id, _host);

        var again = await _coop.InviteAsync(_host, new CoopInviteRequestDto(_puzzleId, _guest));

        again.Id.Should().Be(game.Id);
        again.Status.Left.Should().BeEmpty();
    }

    [Fact]
    public async Task TestLeavingTwiceIsLeavingOnce()
    {
        var game = await StartAsync();

        await _coop.LeaveAsync(game.Id, _guest);
        await _coop.LeaveAsync(game.Id, _guest);

        (await _users.CoopGames.AnyAsync()).Should().BeTrue();
    }

    #endregion
    #region Who may change what

    [Fact]
    public async Task TestEachCanWriteInTheirOwnGridsAndBothInTheSharedBlock()
    {
        var game = await StartAsync();
        var (hostsOwn, guestsOwn) = Own(game);

        await _coop.MoveAsync(game.Id, _host, Set(hostsOwn, Answer(hostsOwn)));
        await _coop.MoveAsync(game.Id, _guest, Set(guestsOwn, Answer(guestsOwn)));
        await _coop.MoveAsync(game.Id, _host, Set(_shared, Wrong(_shared)));
        await _coop.MoveAsync(game.Id, _guest, Set(_shared, Wrong(_shared), marks: ""));

        var board = await _coop.GetGameAsync(game.Id, _host);

        board.Values[hostsOwn].Should().Be(Answer(hostsOwn));
        board.Values[guestsOwn].Should().Be(Answer(guestsOwn));
        board.Values[_shared].Should().Be(Wrong(_shared));
    }

    [Fact]
    public async Task TestNobodyCanWriteInTheOtherPlayersGrid()
    {
        var game = await StartAsync();
        var (hostsOwn, guestsOwn) = Own(game);

        var intoTheGuests = () => _coop.MoveAsync(game.Id, _host, Set(guestsOwn, '1'));
        var intoTheHosts = () => _coop.MoveAsync(game.Id, _guest, Set(hostsOwn, '1'));

        await intoTheGuests.Should().ThrowAsync<InvalidOperationException>();
        await intoTheHosts.Should().ThrowAsync<InvalidOperationException>();

        // and a refused move changes nothing, the cells it was allowed to touch included
        var mixed = () => _coop.MoveAsync(game.Id, _host,
            new CoopMoveRequestDto([new CoopCellDto(hostsOwn, "1", ""), new CoopCellDto(guestsOwn, "1", "")]));

        await mixed.Should().ThrowAsync<InvalidOperationException>();
        (await _coop.GetGameAsync(game.Id, _host)).Values[hostsOwn].Should().Be('0');
    }

    [Fact]
    public async Task TestCluesDoNotChange()
    {
        var game = await StartAsync();
        int clue = Enumerable.Range(0, _solution.Length)
            .First(id => id != _onlyInGridZero && id != _onlyInGridOne && id != _shared);

        var writing = () => _coop.MoveAsync(game.Id, _host, Set(clue, '1'));

        await writing.Should().ThrowAsync<ArgumentException>().WithMessage("*clue*");
    }

    [Fact]
    public async Task TestAValueMustBeASymbolAndAMarkTooOnce()
    {
        var game = await StartAsync();

        var notASymbol = () => _coop.MoveAsync(game.Id, _host, Set(_shared, '9'));
        var twice = () => _coop.MoveAsync(game.Id, _host, Set(_shared, '0', marks: "11"));

        await notASymbol.Should().ThrowAsync<ArgumentException>();
        await twice.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestACellWithAValueHasNoMarks()
    {
        var game = await StartAsync();

        await _coop.MoveAsync(game.Id, _host, Set(_shared, '1', marks: "23"));

        (await _coop.GetGameAsync(game.Id, _host)).Marks[_shared].Should().BeEmpty();
    }

    [Fact]
    public async Task TestEveryChangeMovesTheVersionOnAndNothingDoesNot()
    {
        var game = await StartAsync();

        var first = await _coop.MoveAsync(game.Id, _host, Set(_shared, '1'));
        var same = await _coop.MoveAsync(game.Id, _host, Set(_shared, '1'));

        first.Kind.Should().Be("change");
        first.Status!.Version.Should().Be(game.Status.Version + 1);

        // writing what is already there is not a move, and is not on the undo stack
        same.Kind.Should().Be("status");
        same.Status!.Version.Should().Be(first.Status.Version);
        same.Status.HostUndo.Should().Be(1);
    }

    #endregion
    #region Undo

    [Fact]
    public async Task TestUndoTakesBackYourOwnMove()
    {
        var game = await StartAsync();
        var (hostsOwn, _) = Own(game);

        await _coop.MoveAsync(game.Id, _host, Set(hostsOwn, '0', marks: "12"));
        await _coop.MoveAsync(game.Id, _host, Set(hostsOwn, '3'));

        var undone = await _coop.UndoAsync(game.Id, _host);

        undone.Cells.Should().Equal(new CoopCellDto(hostsOwn, "0", "12"));
        undone.Status!.HostUndo.Should().Be(1);
    }

    [Fact]
    public async Task TestUndoNeverTakesBackTheOtherPlayersMove()
    {
        var game = await StartAsync();

        // the host writes in the shared block, then the guest writes over it
        await _coop.MoveAsync(game.Id, _host, Set(_shared, '1'));
        await _coop.MoveAsync(game.Id, _guest, Set(_shared, '2'));

        var undone = await _coop.UndoAsync(game.Id, _host);

        // the host's move is gone from their stack, and the cell is still the guest's
        undone.Cells.Should().BeEmpty();
        undone.Status!.HostUndo.Should().Be(0);
        undone.Status.GuestUndo.Should().Be(1);
        (await _coop.GetGameAsync(game.Id, _host)).Values[_shared].Should().Be('2');

        // and the guest's own Undo still works on it
        await _coop.UndoAsync(game.Id, _guest);
        (await _coop.GetGameAsync(game.Id, _host)).Values[_shared].Should().Be('1');
    }

    [Fact]
    public async Task TestUndoReachesPastTheOtherPlayersMovesToYourOwn()
    {
        var game = await StartAsync();
        var (hostsOwn, guestsOwn) = Own(game);

        await _coop.MoveAsync(game.Id, _host, Set(hostsOwn, '1'));
        await _coop.MoveAsync(game.Id, _guest, Set(guestsOwn, '2'));

        await _coop.UndoAsync(game.Id, _host);

        var board = await _coop.GetGameAsync(game.Id, _host);
        board.Values[hostsOwn].Should().Be('0');
        board.Values[guestsOwn].Should().Be('2');
    }

    [Fact]
    public async Task TestUndoWithNothingToUndoChangesNothing()
    {
        var game = await StartAsync();

        var undone = await _coop.UndoAsync(game.Id, _guest);

        undone.Kind.Should().Be("status");
        undone.Status!.Version.Should().Be(game.Status.Version);
    }

    [Fact]
    public async Task TestUndoKeepsTheLastTwentyMoves()
    {
        var game = await StartAsync();

        for (int i = 0; i < CoopLibrary.MaxUndo + 5; i++)
            await _coop.MoveAsync(game.Id, _host, Set(_shared, '0', marks: i % 2 == 0 ? "1" : "2"));

        (await _coop.GetGameAsync(game.Id, _host)).Status.HostUndo.Should().Be(CoopLibrary.MaxUndo);
    }

    #endregion
    #region Help, and the clock

    [Fact]
    public async Task TestHelpIsCountedOnceWhoeverAsked()
    {
        var game = await StartAsync();

        await _coop.HelpAsync(game.Id, _host, new CoopHelpRequestDto(HintKey: "hint-a"));
        var again = await _coop.HelpAsync(game.Id, _guest, new CoopHelpRequestDto(HintKey: "hint-a"));
        var check = await _coop.HelpAsync(game.Id, _guest, new CoopHelpRequestDto(CheckKey: "board-1", MarksFilled: true));

        again.Kind.Should().Be("status");
        check.Status!.HintKeys.Should().Equal("hint-a");
        check.Status.CheckKeys.Should().Equal("board-1");
        check.Status.MarksFilled.Should().BeTrue();
    }

    [Fact]
    public async Task TestTheClockRunsOnlyWhileSomebodyIsWatching()
    {
        var game = await StartAsync();

        _time.Advance(TimeSpan.FromMinutes(5));

        var host = await _coop.WatchAsync(game.Id, _host);
        _time.Advance(TimeSpan.FromSeconds(10));

        // a second watcher does not make it count twice
        var guest = await _coop.WatchAsync(game.Id, _guest);
        _time.Advance(TimeSpan.FromSeconds(20));

        (await _coop.GetGameAsync(game.Id, _host)).Status.Present.Should().BeEquivalentTo([_host, _guest]);

        await _coop.UnwatchAsync(game.Id, host);
        await _coop.UnwatchAsync(game.Id, guest);
        _time.Advance(TimeSpan.FromMinutes(5));

        var status = (await _coop.GetGameAsync(game.Id, _host)).Status;

        status.ElapsedMs.Should().Be(30_000);
        status.Running.Should().BeFalse();
        status.Present.Should().BeEmpty();
    }

    #endregion
    #region Watching

    [Fact]
    public async Task TestAWatcherIsSentTheWholeGameAndThenEveryChange()
    {
        var game = await StartAsync();

        var guest = await _coop.WatchAsync(game.Id, _guest);
        await _coop.MoveAsync(game.Id, _host, Set(_shared, '1'));

        var events = Drain(guest);

        events.Should().HaveCount(2);
        events[0].Kind.Should().Be("snapshot");
        events[0].Game!.Id.Should().Be(game.Id);
        events[1].Kind.Should().Be("change");
        events[1].By.Should().Be(_host);
        events[1].Cells.Should().Equal(new CoopCellDto(_shared, "1", ""));
        events[1].Status!.Version.Should().Be(events[0].Status!.Version + 1);
    }

    [Fact]
    public async Task TestTheOtherPlayerIsToldWhenSomebodyArrives()
    {
        var game = await StartAsync();

        var host = await _coop.WatchAsync(game.Id, _host);
        await _coop.WatchAsync(game.Id, _guest);

        var events = Drain(host);

        events.Select(e => e.Kind).Should().Equal("snapshot", "status");
        events[1].Status!.Present.Should().BeEquivalentTo([_host, _guest]);
    }

    [Fact]
    public async Task TestTheGameEndsOnlyWhenBothHaveLeft()
    {
        var game = await StartAsync();

        // still watching on another device after leaving, which is what hears the end
        var host = await _coop.WatchAsync(game.Id, _host);

        await _coop.LeaveAsync(game.Id, _host);
        (await _users.CoopGames.AnyAsync()).Should().BeTrue();

        await _coop.LeaveAsync(game.Id, _guest);

        var events = Drain(host);
        events.Last().Kind.Should().Be("ended");
        events.Last().By.Should().Be(_guest);
        host.Events.Completion.IsCompleted.Should().BeTrue();

        var looking = () => _coop.GetGameAsync(game.Id, _host);
        await looking.Should().ThrowAsync<KeyNotFoundException>();
        (await _users.CoopGames.AnyAsync()).Should().BeFalse();
        (await _users.PlayerResults.AnyAsync()).Should().BeFalse();
    }

    #endregion
    #region Finishing

    [Fact]
    public async Task TestFinishingFilesTheWholeSolveForBothAsCollaborative()
    {
        var game = await StartAsync();
        var (hostsOwn, guestsOwn) = Own(game);
        var watching = await _coop.WatchAsync(game.Id, _guest);

        await _coop.HelpAsync(game.Id, _host, new CoopHelpRequestDto(HintKey: "a hint"));
        await _coop.HelpAsync(game.Id, _guest, new CoopHelpRequestDto(CheckKey: "a board"));

        _time.Advance(TimeSpan.FromSeconds(90));

        await _coop.MoveAsync(game.Id, _host, Set(hostsOwn, Answer(hostsOwn)));
        await _coop.MoveAsync(game.Id, _guest, Set(guestsOwn, Answer(guestsOwn)));
        var last = await _coop.MoveAsync(game.Id, _guest, Set(_shared, Answer(_shared)));

        var results = last.Status!.Results;
        results.Should().HaveCount(2);
        results!.Select(r => r.PlayerId).Should().Equal(_host, _guest);
        results.Should().OnlyContain(r => r.Collaborative && r.ElapsedMs == 90_000 && r.HintsUsed == 1 && r.Checks == 1);

        // on record, and the game gone with the same write
        var rows = await _users.PlayerResults.AsNoTracking().ToListAsync();
        rows.Should().HaveCount(2).And.OnlyContain(r => r.Collaborative && r.PuzzleId == _puzzleId);
        (await _users.CoopGames.AnyAsync()).Should().BeFalse();

        // the one watching heard it, and was let go
        Drain(watching).Last().Status!.Results.Should().HaveCount(2);
        watching.Events.Completion.IsCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task TestAFullBoardThatIsWrongIsNotASolve()
    {
        var game = await StartAsync();
        var (hostsOwn, guestsOwn) = Own(game);

        await _coop.MoveAsync(game.Id, _host, Set(hostsOwn, Answer(hostsOwn)));
        await _coop.MoveAsync(game.Id, _guest, Set(guestsOwn, Answer(guestsOwn)));
        var last = await _coop.MoveAsync(game.Id, _guest, Set(_shared, Wrong(_shared)));

        last.Status!.Results.Should().BeNull();
        (await _users.PlayerResults.AnyAsync()).Should().BeFalse();
        (await _users.CoopGames.AnyAsync()).Should().BeTrue();
    }

    [Fact]
    public async Task TestASoloSolveBeforeStaysTheRecord()
    {
        var players = new PlayerLibrary(_context, _users);
        await players.RecordSolveAsync(_host, new RecordSolveRequestDto(_puzzleId, 12_345, 0));

        var game = await StartAsync();
        var (hostsOwn, guestsOwn) = Own(game);

        await _coop.MoveAsync(game.Id, _host, Set(hostsOwn, Answer(hostsOwn)));
        await _coop.MoveAsync(game.Id, _guest, Set(guestsOwn, Answer(guestsOwn)));
        var last = await _coop.MoveAsync(game.Id, _host, Set(_shared, Answer(_shared)));

        var (host, guest) = (last.Status!.Results![0], last.Status.Results[1]);

        // the host's record is still their first, solo, solve — counted again, not replaced
        host.Collaborative.Should().BeFalse();
        host.ElapsedMs.Should().Be(12_345);
        host.Solves.Should().Be(2);

        guest.Collaborative.Should().BeTrue();
        guest.Solves.Should().Be(1);
    }

    #endregion
    #region Private and protected members

    private async Task<CoopGameDto> StartAsync()
    {
        await BefriendAsync();

        return await _coop.InviteAsync(_host, new CoopInviteRequestDto(_puzzleId, _guest, "Twins"));
    }

    private async Task BefriendAsync()
    {
        await _friends.RequestAsync(_host, _guest);
        await _friends.RequestAsync(_guest, _host);
    }

    /// <summary>The gap only the host may fill, and the one only the guest may.</summary>
    private (int Host, int Guest) Own(CoopGameDto game) =>
        game.Host.Grids.Single() == 0 ? (_onlyInGridZero, _onlyInGridOne) : (_onlyInGridOne, _onlyInGridZero);

    private char Answer(int id) => _solution[id];

    /// <summary>A symbol that is not the answer for the cell, so a board holding it is full and wrong.</summary>
    private char Wrong(int id) => "1234".First(symbol => symbol != _solution[id]);

    private static CoopMoveRequestDto Set(int id, char value, string marks = "") =>
        new([new CoopCellDto(id, value.ToString(), marks)]);

    private static List<CoopEventDto> Drain(CoopHub.Watcher watcher)
    {
        var events = new List<CoopEventDto>();

        while (watcher.Events.TryRead(out var change))
            events.Add(change);

        return events;
    }

    /// <summary>A clock that only moves when it is told to.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 10, 8, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    #endregion
}
