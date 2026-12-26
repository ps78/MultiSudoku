using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Entities;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// Two friends racing on one puzzle, each on their own board.
/// <para>
/// What is pinned is what a player would feel go wrong: a race on a puzzle one of them has already
/// solved or started, a winner named by anything but the first correct board, a forfeit that is not
/// one, or a progress bar that says where the other player has written rather than how much.
/// </para>
/// <para>
/// The puzzle is a 9x9 answer with three cells left out, in three different rows, columns and
/// blocks, so each is the only gap in every house it is in and the answer is the only one.
/// </para>
/// </summary>
public class TestDuelLibrary : IDisposable
{
    #region Fields

    private const string _nine = "standard-9x9";
    private const string _challenger = "player";
    private const string _opponent = "friend";

    private readonly string _path;
    private readonly string _userPath;
    private readonly PuzzleDbContext _context;
    private readonly UserDbContext _users;
    private readonly GeometryCatalog _catalog = new();
    private readonly PuzzleService _puzzles;
    private readonly FriendLibrary _friends;
    private readonly ManualTime _time = new();
    private readonly DuelHub _hub;
    private readonly DuelLibrary _duels;

    private readonly string _solution;
    private readonly string _clues;
    private readonly int[] _gaps = [0, 40, 80];
    private readonly string _puzzleId;

    public TestDuelLibrary()
    {
        string stem = Path.Combine(Path.GetTempPath(), $"multisudoku-duel-{Guid.NewGuid():N}");
        _path = stem + ".db";
        _userPath = stem + ".user.db";

        _context = PuzzleDatabase.Open(_path);
        PuzzleDatabase.Migrate(_context);
        CatalogueSeed.ApplyAsync(_context).GetAwaiter().GetResult();

        _users = UserDatabase.Open(_userPath);
        UserDatabase.Migrate(_users);
        TestPlayers.Add(_users);

        _puzzles = new PuzzleService(_catalog, new SolverPool(_catalog));
        _friends = new FriendLibrary(_users);
        _hub = new DuelHub(_time);
        _duels = new DuelLibrary(_users, new PuzzleLibrary(_context, _catalog), _puzzles, _catalog, _friends, _hub);

        _solution = _puzzles.Solve(new PuzzleRequestDto(_nine, new string('0', 81)), 1).Values;

        var clues = _solution.ToCharArray();
        foreach (int id in _gaps)
            clues[id] = '0';
        _clues = new string(clues);

        _puzzleId = new LibraryEditor(_context, _puzzles)
            .SavePuzzleAsync(LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto(_nine, _clues))
            .GetAwaiter().GetResult().Id;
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
    #region Challenging

    [Fact]
    public async Task TestAChallengeWaitsForAnAnswer()
    {
        var duel = await ChallengeAsync();

        duel.State.Should().Be("invited");
        duel.Challenger.Name.Should().Be("Player");
        duel.Opponent.Name.Should().Be("Friend");
        duel.Blanks.Should().Be(_gaps.Length);
        duel.StartsInMs.Should().BeNull();
        (await _duels.GetDuelsAsync(_opponent)).Should().ContainSingle(d => d.Id == duel.Id);
    }

    [Fact]
    public async Task TestOnlyAFriendCanBeChallenged()
    {
        var asking = () => _duels.ChallengeAsync(_challenger, new DuelChallengeRequestDto(_puzzleId, _opponent));

        await asking.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not a friend*");
    }

    [Fact]
    public async Task TestAPuzzleEitherHasSolvedCannotBeADuel()
    {
        await BefriendAsync();
        _users.PlayerResults.Add(new PlayerResult { PlayerId = _opponent, PuzzleId = _puzzleId });
        await _users.SaveChangesAsync();

        var asking = () => _duels.ChallengeAsync(_challenger, new DuelChallengeRequestDto(_puzzleId, _opponent));

        await asking.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Friend has already solved this puzzle, so it cannot be a duel.");
        (await _users.Duels.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task TestAPuzzleYouHaveStartedCannotBeADuel()
    {
        await BefriendAsync();
        await StartAGameAsync(_challenger);

        var asking = () => _duels.ChallengeAsync(_challenger, new DuelChallengeRequestDto(_puzzleId, _opponent));

        await asking.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("You have already started this puzzle, so it cannot be a duel.");
    }

    [Fact]
    public async Task TestChallengingTwiceIsTheSameDuel()
    {
        var first = await ChallengeAsync();
        var second = await _duels.ChallengeAsync(_challenger, new DuelChallengeRequestDto(_puzzleId, _opponent));

        second.Id.Should().Be(first.Id);
        (await _users.Duels.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task TestChallengingBackIsAccepting()
    {
        var first = await ChallengeAsync();
        var back = await _duels.ChallengeAsync(_opponent, new DuelChallengeRequestDto(_puzzleId, _challenger));

        back.Id.Should().Be(first.Id);
        back.State.Should().Be("countdown");
    }

    #endregion
    #region Accepting and leaving

    [Fact]
    public async Task TestAcceptingStartsTheCount()
    {
        var duel = await ChallengeAsync();

        var accepted = await _duels.AcceptAsync(duel.Id, _opponent);

        accepted.State.Should().Be("countdown");
        accepted.StartsInMs.Should().Be((long)DuelLibrary.Countdown.TotalMilliseconds);

        _time.Advance(DuelLibrary.Countdown);
        (await _duels.GetDuelAsync(duel.Id, _challenger)).State.Should().Be("playing");
    }

    [Fact]
    public async Task TestOnlyTheOneChallengedCanAccept()
    {
        var duel = await ChallengeAsync();

        var accepting = () => _duels.AcceptAsync(duel.Id, _challenger);

        await accepting.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TestADuelIsCalledOffWhenThePuzzleWasStartedInTheMeantime()
    {
        var duel = await ChallengeAsync();
        await StartAGameAsync(_opponent);

        var accepting = () => _duels.AcceptAsync(duel.Id, _opponent);

        await accepting.Should().ThrowAsync<InvalidOperationException>().WithMessage("*already started*");

        var after = await _duels.GetDuelAsync(duel.Id, _challenger);
        after.State.Should().Be("over");
        after.Outcome.Should().Be(DuelOutcome.Aborted);
        after.WinnerId.Should().BeNull();
        after.Note.Should().Be("Friend has already started this puzzle, so the duel is off.");
    }

    [Fact]
    public async Task TestLeavingBeforeItIsAnsweredWinsNobodyAnything()
    {
        var declined = await _duels.LeaveAsync((await ChallengeAsync()).Id, _opponent);

        declined.Outcome.Should().Be(DuelOutcome.Declined);
        declined.WinnerId.Should().BeNull();
    }

    [Fact]
    public async Task TestWithdrawingIsTheChallengerLeaving()
    {
        var withdrawn = await _duels.LeaveAsync((await ChallengeAsync()).Id, _challenger);

        withdrawn.Outcome.Should().Be(DuelOutcome.Withdrawn);
        withdrawn.LeftBy.Should().Be(_challenger);
    }

    [Fact]
    public async Task TestLeavingADuelThatHasBegunIsAForfeit()
    {
        var duel = await RacingAsync();

        var left = await _duels.LeaveAsync(duel.Id, _challenger);

        left.Outcome.Should().Be(DuelOutcome.Forfeit);
        left.WinnerId.Should().Be(_opponent);
        left.LeftBy.Should().Be(_challenger);
    }

    [Fact]
    public async Task TestLeavingDuringTheCountIsAForfeitToo()
    {
        var duel = await ChallengeAsync();
        await _duels.AcceptAsync(duel.Id, _opponent);

        (await _duels.LeaveAsync(duel.Id, _opponent)).WinnerId.Should().Be(_challenger);
    }

    [Fact]
    public async Task TestLeavingADecidedDuelChangesNothing()
    {
        var duel = await RacingAsync();
        await _duels.ReportAsync(duel.Id, _opponent, new DuelBoardRequestDto(_solution));

        var left = await _duels.LeaveAsync(duel.Id, _challenger);

        left.Outcome.Should().Be(DuelOutcome.Solved);
        left.WinnerId.Should().Be(_opponent);
        left.LeftBy.Should().BeNull();
    }

    [Fact]
    public async Task TestAPuzzleRacedOnCannotBeRacedOnAgain()
    {
        var duel = await RacingAsync();
        await _duels.LeaveAsync(duel.Id, _challenger);

        var asking = () => _duels.ChallengeAsync(_challenger, new DuelChallengeRequestDto(_puzzleId, _opponent));

        await asking.Should().ThrowAsync<InvalidOperationException>().WithMessage("You have already raced on this puzzle*");
    }

    [Fact]
    public async Task TestADeclinedPuzzleCanStillBeADuel()
    {
        await _duels.LeaveAsync((await ChallengeAsync()).Id, _opponent);

        var again = await _duels.ChallengeAsync(_challenger, new DuelChallengeRequestDto(_puzzleId, _opponent));

        again.State.Should().Be("invited");
    }

    #endregion
    #region Racing

    [Fact]
    public async Task TestNothingIsTakenBeforeTheStart()
    {
        var duel = await ChallengeAsync();
        await _duels.AcceptAsync(duel.Id, _opponent);

        var early = () => _duels.ReportAsync(duel.Id, _challenger, new DuelBoardRequestDto(Board([_gaps[0]])));

        await early.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not started*");
    }

    [Fact]
    public async Task TestProgressIsHowManyCellsAreFilledRightOrWrong()
    {
        var duel = await RacingAsync();

        var reported = await _duels.ReportAsync(duel.Id, _challenger,
            new DuelBoardRequestDto(Board([_gaps[0]], wrong: _gaps[1])));

        reported.Challenger.Filled.Should().Be(2);
        reported.Opponent.Filled.Should().Be(0);
        reported.State.Should().Be("playing");
        reported.WinnerId.Should().BeNull();
    }

    [Fact]
    public async Task TestTheFirstCorrectBoardWins()
    {
        var duel = await RacingAsync();
        _time.Advance(TimeSpan.FromSeconds(90));

        var won = await _duels.ReportAsync(duel.Id, _opponent, new DuelBoardRequestDto(_solution));

        won.State.Should().Be("over");
        won.Outcome.Should().Be(DuelOutcome.Solved);
        won.WinnerId.Should().Be(_opponent);
        won.WinnerMs.Should().Be(90_000);

        var second = await _duels.ReportAsync(duel.Id, _challenger, new DuelBoardRequestDto(_solution));

        second.WinnerId.Should().Be(_opponent);
        second.Challenger.Filled.Should().Be(_gaps.Length, "the one who lost can still finish their board");
    }

    [Fact]
    public async Task TestAFullWrongBoardDoesNotWin()
    {
        var duel = await RacingAsync();

        var full = await _duels.ReportAsync(duel.Id, _challenger,
            new DuelBoardRequestDto(Board([_gaps[0], _gaps[1]], wrong: _gaps[2])));

        full.Challenger.Filled.Should().Be(_gaps.Length);
        full.WinnerId.Should().BeNull();
    }

    [Fact]
    public async Task TestAClueCannotBeChanged()
    {
        var duel = await RacingAsync();
        var board = _solution.ToCharArray();
        board[1] = board[1] == '1' ? '2' : '1';

        var cheating = () => _duels.ReportAsync(duel.Id, _challenger, new DuelBoardRequestDto(new string(board)));

        await cheating.Should().ThrowAsync<ArgumentException>().WithMessage("*clue*");
    }

    [Fact]
    public async Task TestWhoeverForfeitedCannotGoOnReporting()
    {
        var duel = await RacingAsync();
        await _duels.LeaveAsync(duel.Id, _challenger);

        var reporting = () => _duels.ReportAsync(duel.Id, _challenger, new DuelBoardRequestDto(_solution));

        await reporting.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TestAWatcherHearsEveryChange()
    {
        var duel = await ChallengeAsync();
        var watcher = await _duels.WatchAsync(duel.Id, _challenger);

        await _duels.AcceptAsync(duel.Id, _opponent);
        _time.Advance(DuelLibrary.Countdown);
        await _duels.ReportAsync(duel.Id, _opponent, new DuelBoardRequestDto(Board([_gaps[0]])));

        var events = new List<DuelDto>();
        while (watcher.Events.TryRead(out var change))
            events.Add(change);

        events.Select(e => e.State).Should().Equal("invited", "countdown", "playing");
        events[^1].Opponent.Filled.Should().Be(1);
        events.Select(e => e.Version).Should().BeInAscendingOrder();

        _duels.Unwatch(duel.Id, watcher);
    }

    [Fact]
    public async Task TestAStrangerCannotWatch()
    {
        var duel = await ChallengeAsync();

        var watching = () => _duels.WatchAsync(duel.Id, "nobody");

        await watching.Should().ThrowAsync<KeyNotFoundException>();
    }

    #endregion
    #region Private and protected members

    private async Task<DuelDto> ChallengeAsync()
    {
        await BefriendAsync();

        return await _duels.ChallengeAsync(_challenger, new DuelChallengeRequestDto(_puzzleId, _opponent, "Race"));
    }

    /// <summary>A duel accepted and counted down: the race is on.</summary>
    private async Task<DuelDto> RacingAsync()
    {
        var duel = await ChallengeAsync();
        await _duels.AcceptAsync(duel.Id, _opponent);
        _time.Advance(DuelLibrary.Countdown);

        return duel;
    }

    private async Task BefriendAsync()
    {
        await _friends.RequestAsync(_challenger, _opponent);
        await _friends.RequestAsync(_opponent, _challenger);
    }

    private async Task StartAGameAsync(string playerId)
    {
        _users.SavedGames.Add(new SavedGame
        {
            PlayerId = playerId,
            PuzzleId = _puzzleId,
            GeometryId = _nine,
            Givens = _clues,
            Values = Board([_gaps[0]])
        });
        await _users.SaveChangesAsync();
    }

    /// <summary>The clues with <paramref name="right"/> filled with their answer, and <paramref name="wrong"/> with something else.</summary>
    private string Board(int[] right, int wrong = -1)
    {
        var board = _clues.ToCharArray();
        foreach (int id in right) board[id] = _solution[id];
        if (wrong >= 0) board[wrong] = "123456789".First(symbol => symbol != _solution[wrong]);
        return new string(board);
    }

    /// <summary>A clock that only moves when it is told to.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 10, 10, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    #endregion
}
