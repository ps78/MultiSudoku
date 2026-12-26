using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Entities;

namespace SudokuLib.Api.Services;

/// <summary>
/// Live races between two friends on one puzzle, each on a board of their own.
/// <para>
/// <b>Only a puzzle neither has touched.</b> A solve on record, a game in progress, a game together
/// or an earlier duel of the puzzle — any of those, for either player, and the race would be decided
/// before it began. So a challenge is refused when it is made, and called off when it is accepted if
/// one of them has touched the puzzle in between.
/// </para>
/// <para>
/// <b>The verdict is the server's.</b> Each player reports their own board as they go; what is kept
/// is how many cells are filled, which is all the other is shown, and the first report that equals
/// the answer — worked out once when the duel was made — wins. Reports to one duel go through its
/// gate one at a time, so two boards finished in the same second are still judged in an order.
/// </para>
/// <para>
/// <b>Leaving a duel that has begun is forfeiting it</b>: the other player wins the point. Before it
/// has begun, leaving is declining or withdrawing, and nobody wins anything.
/// </para>
/// <para>
/// <b>Over is not shut.</b> Whoever lost can finish their board, and their reports still move their
/// progress bar; nothing they do changes the verdict.
/// </para>
/// </summary>
public class DuelLibrary(
    UserDbContext users,
    PuzzleLibrary puzzles,
    PuzzleService solver,
    GeometryCatalog catalog,
    FriendLibrary friends,
    DuelHub hub)
{
    #region Fields

    /// <summary>
    /// How long after it is accepted a duel starts: three, two, one. Long enough for both boards to
    /// be open, short enough that nobody is waiting.
    /// </summary>
    public static readonly TimeSpan Countdown = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How early a report may arrive before the start and still be taken: the time a client's own
    /// count of the start can be ahead of this host's by, through latency alone.
    /// </summary>
    public static readonly TimeSpan EarlyAllowance = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How many duels one player may have open at once, asked or asking. There so that a client in a
    /// loop cannot fill the table with challenges; far beyond anything two people play.
    /// </summary>
    public const int MaxOpenDuels = 20;

    private const char _blank = PuzzleMapper.BlankChar;

    #endregion
    #region Making a duel, and ending one

    /// <summary>
    /// Challenges a friend to race on a puzzle, and makes the duel. It starts once they say yes.
    /// <para>
    /// Challenging again on the same puzzle while a duel between the two of them is still open is
    /// that duel rather than a second one — accepted, if it was the other who asked.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">Nobody named, or yourself named.</exception>
    /// <exception cref="InvalidOperationException">
    /// Not a friend, too many duels open, a puzzle with no answer, or one either of them has already
    /// solved or started.
    /// </exception>
    /// <exception cref="KeyNotFoundException">No such puzzle.</exception>
    public async Task<DuelDto> ChallengeAsync(
        string challengerId,
        DuelChallengeRequestDto request,
        CancellationToken cancellationToken = default)
    {
        string friendId = (request.FriendId ?? "").Trim();

        if (friendId.Length == 0)
            throw new ArgumentException("Say who to challenge.");

        if (string.Equals(friendId, challengerId, StringComparison.Ordinal))
            throw new ArgumentException("A duel needs somebody else in it.");

        // Both boards' progress is shown to the other, so a duel is offered only to somebody this
        // player has already agreed to share their solves with.
        if (!await friends.CanSeeAsync(challengerId, friendId, cancellationToken))
            throw new InvalidOperationException($"'{friendId}' is not a friend of yours, so you cannot challenge them.");

        var puzzle = await puzzles.FindAsync(request.PuzzleId, cancellationToken)
            ?? throw new KeyNotFoundException($"No puzzle '{request.PuzzleId}'.");

        string publicId = puzzle.Id ?? request.PuzzleId;

        var existing = await users.Duels
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.PuzzleId == publicId && d.Outcome == null &&
                                      ((d.ChallengerId == challengerId && d.OpponentId == friendId) ||
                                       (d.ChallengerId == friendId && d.OpponentId == challengerId)),
                                 cancellationToken);

        if (existing is not null)
        {
            return existing.OpponentId == challengerId && existing.AcceptedAt is null
                ? await AcceptAsync(existing.Id, challengerId, cancellationToken)
                : await DescribeAsync(existing, cancellationToken);
        }

        if (await TouchedAsync(publicId, [challengerId, friendId], challengerId, exceptDuel: null, cancellationToken)
            is { } touched)
            throw new InvalidOperationException($"{touched} so it cannot be a duel.");

        foreach (string player in new[] { challengerId, friendId })
        {
            int open = await users.Duels.CountAsync(
                d => d.Outcome == null && (d.ChallengerId == player || d.OpponentId == player), cancellationToken);

            if (open >= MaxOpenDuels)
                throw new InvalidOperationException(
                    $"'{player}' already has {open} duels open. Finish or leave one first.");
        }

        var answer = solver.Solve(new PuzzleRequestDto(puzzle.GeometryId, puzzle.Values), 1);

        if (answer.SolutionCount == 0)
            throw new InvalidOperationException("This puzzle has no solution, so there is nothing to race to.");

        var duel = new Duel
        {
            Id = NewId(),
            PuzzleId = publicId,
            GeometryId = puzzle.GeometryId,
            Givens = puzzle.Values,
            Solution = answer.Values,
            Name = Truncate((request.Name ?? "").Trim() is { Length: > 0 } named ? named : puzzle.Label ?? puzzle.Name),
            ChallengerId = challengerId,
            OpponentId = friendId,
            Blanks = puzzle.Values.Count(c => c == _blank),
            CreatedAt = hub.Now
        };

        users.Duels.Add(duel);
        await users.SaveChangesAsync(cancellationToken);

        return await DescribeAsync(duel, cancellationToken);
    }

    /// <summary>Every duel this player has been in, open or over, the most recently made first.</summary>
    public async Task<IReadOnlyList<DuelDto>> GetDuelsAsync(
        string playerId,
        CancellationToken cancellationToken = default)
    {
        var duels = await users.Duels
            .AsNoTracking()
            .Where(d => d.ChallengerId == playerId || d.OpponentId == playerId)
            .ToListAsync(cancellationToken);

        var names = await NamesAsync(duels.SelectMany(d => new[] { d.ChallengerId, d.OpponentId }), cancellationToken);

        return [.. duels.OrderByDescending(d => d.CreatedAt).Select(d => Describe(d, names))];
    }

    /// <summary>One duel, for one of the two players in it.</summary>
    /// <exception cref="KeyNotFoundException">No such duel, or not one this player is in.</exception>
    public async Task<DuelDto> GetDuelAsync(
        string duelId,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        var duel = await users.Duels.AsNoTracking().FirstOrDefaultAsync(d => d.Id == duelId, cancellationToken);

        if (duel is null || !duel.Involves(playerId))
            throw NotYours(duelId);

        return await DescribeAsync(duel, cancellationToken);
    }

    /// <summary>
    /// Says yes to a challenge, and sets the count going. Saying yes twice is saying it once.
    /// <para>
    /// The puzzle is looked at again first: if either of them has solved or started it since the
    /// challenge was made, the duel is called off — both are told why — and this throws.
    /// </para>
    /// </summary>
    /// <exception cref="InvalidOperationException">Not the one challenged, the duel is over, or it has just been called off.</exception>
    public async Task<DuelDto> AcceptAsync(
        string duelId,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        var room = hub.RoomOf(duelId);
        await room.Gate.WaitAsync(cancellationToken);
        string? calledOff = null;

        try
        {
            var duel = await LoadAsync(duelId, playerId, cancellationToken);

            if (duel.Outcome is not null)
                throw new InvalidOperationException(Over(duel));

            if (duel.AcceptedAt is not null)
                return await DescribeAsync(duel, cancellationToken);

            if (duel.OpponentId != playerId)
                throw new InvalidOperationException("Only the one challenged can accept a duel.");

            var now = hub.Now;

            if (await TouchedAsync(duel.PuzzleId, [duel.ChallengerId, duel.OpponentId], viewer: null, duel.Id, cancellationToken)
                is { } touched)
            {
                duel.Outcome = DuelOutcome.Aborted;
                duel.Note = $"{touched} so the duel is off.";
                duel.FinishedAt = now;
                calledOff = duel.Note;
            }
            else
            {
                duel.AcceptedAt = now;
                duel.StartsAt = now + Countdown;
            }

            var described = await CommitAsync(duel, room, cancellationToken);

            return calledOff is null ? described : throw new InvalidOperationException(calledOff);
        }
        finally
        {
            room.Gate.Release();
        }
    }

    /// <summary>
    /// Takes this player out of a duel. Before it is accepted that is declining it, or withdrawing it;
    /// once it is accepted — counting down included — it is forfeiting it, and the other player wins.
    /// A duel that is already over is left as it is.
    /// </summary>
    public async Task<DuelDto> LeaveAsync(
        string duelId,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        var room = hub.RoomOf(duelId);
        await room.Gate.WaitAsync(cancellationToken);

        try
        {
            var duel = await LoadAsync(duelId, playerId, cancellationToken);

            if (duel.Outcome is not null)
                return await DescribeAsync(duel, cancellationToken);

            duel.LeftBy = playerId;
            duel.FinishedAt = hub.Now;

            if (duel.AcceptedAt is null)
            {
                duel.Outcome = playerId == duel.OpponentId ? DuelOutcome.Declined : DuelOutcome.Withdrawn;
            }
            else
            {
                duel.Outcome = DuelOutcome.Forfeit;
                duel.WinnerId = duel.Other(playerId);
            }

            return await CommitAsync(duel, room, cancellationToken);
        }
        finally
        {
            room.Gate.Release();
        }
    }

    #endregion
    #region Racing

    /// <summary>
    /// Takes a player's board as it now stands: their progress moves, and the first board that equals
    /// the answer wins the duel. After the verdict a board still moves its player's progress, and
    /// changes nothing else.
    /// </summary>
    /// <exception cref="ArgumentException">A board that is not of this puzzle: the wrong length, a clue changed, or something that is not a symbol.</exception>
    /// <exception cref="InvalidOperationException">A duel not begun, called off, or left by this player.</exception>
    public async Task<DuelDto> ReportAsync(
        string duelId,
        string playerId,
        DuelBoardRequestDto request,
        CancellationToken cancellationToken = default)
    {
        string values = request.Values ?? "";
        var room = hub.RoomOf(duelId);
        await room.Gate.WaitAsync(cancellationToken);

        try
        {
            var duel = await LoadAsync(duelId, playerId, cancellationToken);
            var now = hub.Now;

            if (duel.StartsAt is not { } startsAt)
                throw new InvalidOperationException(duel.Outcome is null ? "The duel has not been accepted yet." : Over(duel));

            if (duel.Outcome == DuelOutcome.Aborted)
                throw new InvalidOperationException(Over(duel));

            if (duel.LeftBy == playerId)
                throw new InvalidOperationException("You left this duel, so it is over for you.");

            if (now < startsAt - EarlyAllowance)
                throw new InvalidOperationException("The duel has not started yet.");

            int filled = Filled(duel, values);
            bool won = duel.Outcome is null && values == duel.Solution;

            if (!won && filled == FilledBy(duel, playerId))
                return await DescribeAsync(duel, cancellationToken);

            if (playerId == duel.ChallengerId) duel.ChallengerFilled = filled;
            else duel.OpponentFilled = filled;

            if (won)
            {
                duel.Outcome = DuelOutcome.Solved;
                duel.WinnerId = playerId;
                duel.FinishedAt = now;
                duel.WinnerMs = Math.Max(0, (long)(now - startsAt).TotalMilliseconds);
            }

            return await CommitAsync(duel, room, cancellationToken);
        }
        finally
        {
            room.Gate.Release();
        }
    }

    #endregion
    #region Watching

    /// <summary>
    /// Starts somebody watching a duel. The first thing waiting for them is the duel whole, taken
    /// under its gate, so nothing that happens after it can be missing from what follows.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such duel, or not one this player is in.</exception>
    public async Task<DuelHub.Watcher> WatchAsync(
        string duelId,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        // asked before a room is made for it, so a stranger knocking does not leave one behind
        if (!await users.Duels.AnyAsync(d => d.Id == duelId && (d.ChallengerId == playerId || d.OpponentId == playerId), cancellationToken))
            throw NotYours(duelId);

        var room = hub.RoomOf(duelId);
        await room.Gate.WaitAsync(cancellationToken);

        try
        {
            var duel = await users.Duels.AsNoTracking().FirstAsync(d => d.Id == duelId, cancellationToken);
            var watcher = room.Add(playerId);

            watcher.Channel.Writer.TryWrite(await DescribeAsync(duel, cancellationToken));

            return watcher;
        }
        finally
        {
            room.Gate.Release();
        }
    }

    /// <summary>Stops somebody watching. Watching changes nothing about a duel, so nobody is told.</summary>
    public void Unwatch(string duelId, DuelHub.Watcher watcher)
    {
        if (hub.Find(duelId) is not { } room)
            return;

        room.Remove(watcher);
        hub.Forget(duelId, room);
    }

    #endregion
    #region Private and protected members

    /// <summary>Writes a change down and hands the duel, as it now stands, to everybody watching.</summary>
    private async Task<DuelDto> CommitAsync(Duel duel, DuelHub.Room room, CancellationToken cancellationToken)
    {
        duel.Version++;
        await users.SaveChangesAsync(cancellationToken);

        var described = await DescribeAsync(duel, cancellationToken);
        room.Publish(described);

        return described;
    }

    /// <summary>
    /// What makes this puzzle one that cannot be raced on, said of whichever of the players has
    /// touched it — "You have already solved this puzzle," — or null when neither has.
    /// </summary>
    /// <param name="viewer">Who is being told, and so is "you" rather than a name; null for a sentence both are shown.</param>
    /// <param name="exceptDuel">The duel being accepted, which is not itself a reason to call it off.</param>
    private async Task<string?> TouchedAsync(
        string puzzleId,
        IReadOnlyList<string> playerIds,
        string? viewer,
        string? exceptDuel,
        CancellationToken cancellationToken)
    {
        var names = await NamesAsync(playerIds, cancellationToken);

        foreach (string player in playerIds)
        {
            bool you = player == viewer;
            string who = you ? "You" : names.GetValueOrDefault(player, player);
            string have = you ? "have" : "has";

            if (await users.PlayerResults.AnyAsync(r => r.PlayerId == player && r.PuzzleId == puzzleId, cancellationToken))
                return $"{who} {have} already solved this puzzle,";

            if (await users.SavedGames.AnyAsync(g => g.PlayerId == player && g.PuzzleId == puzzleId, cancellationToken))
                return $"{who} {have} already started this puzzle,";

            if (await users.CoopGames.AnyAsync(g => g.PuzzleId == puzzleId && (g.HostId == player || g.GuestId == player), cancellationToken))
                return $"{who} {have} already started this puzzle together with somebody,";

            // An earlier race on it that was run — won or forfeited — whoever it was against.
            if (await users.Duels.AnyAsync(d => d.Id != exceptDuel && d.PuzzleId == puzzleId && d.AcceptedAt != null &&
                                               d.Outcome != DuelOutcome.Aborted &&
                                               (d.ChallengerId == player || d.OpponentId == player), cancellationToken))
                return $"{who} {have} already raced on this puzzle,";
        }

        return null;
    }

    /// <summary>How many of the cells the clues leave empty a board fills — refused unless it is a board of this puzzle.</summary>
    private int Filled(Duel duel, string values)
    {
        if (values.Length != duel.Givens.Length)
            throw new ArgumentException($"A board of this puzzle has {duel.Givens.Length} cells, not {values.Length}.");

        var symbols = hub.SymbolsOf(catalog, duel.GeometryId);
        int filled = 0;

        for (int i = 0; i < values.Length; i++)
        {
            char given = duel.Givens[i];

            if (given != _blank)
            {
                if (values[i] != given)
                    throw new ArgumentException($"Cell {i} is a clue, and clues do not change.");

                continue;
            }

            if (values[i] == _blank)
                continue;

            if (!symbols.Contains(values[i]))
                throw new ArgumentException($"'{values[i]}' is not something cell {i} can hold.");

            filled++;
        }

        return filled;
    }

    private static int FilledBy(Duel duel, string playerId) =>
        playerId == duel.ChallengerId ? duel.ChallengerFilled : duel.OpponentFilled;

    private static string StateOf(Duel duel, DateTimeOffset now) =>
        duel.Outcome is not null ? "over"
        : duel.StartsAt is not { } startsAt ? "invited"
        : now < startsAt ? "countdown"
        : "playing";

    /// <summary>What to say to somebody asking something of a duel that is over.</summary>
    private static string Over(Duel duel) =>
        duel.Outcome == DuelOutcome.Aborted && duel.Note is { } note ? note : "This duel is over.";

    private async Task<DuelDto> DescribeAsync(Duel duel, CancellationToken cancellationToken) =>
        Describe(duel, await NamesAsync([duel.ChallengerId, duel.OpponentId], cancellationToken));

    private DuelDto Describe(Duel duel, IReadOnlyDictionary<string, string> names)
    {
        var now = hub.Now;

        return new DuelDto(
            Id: duel.Id,
            PuzzleId: duel.PuzzleId,
            GeometryId: duel.GeometryId,
            Name: duel.Name,
            Shape: catalog.Contains(duel.GeometryId) ? catalog.GetSummary(duel.GeometryId).Name : duel.GeometryId,
            Clues: duel.Givens,
            Challenger: new DuelPlayerDto(duel.ChallengerId, names.GetValueOrDefault(duel.ChallengerId, duel.ChallengerId), duel.ChallengerFilled),
            Opponent: new DuelPlayerDto(duel.OpponentId, names.GetValueOrDefault(duel.OpponentId, duel.OpponentId), duel.OpponentFilled),
            Blanks: duel.Blanks,
            State: StateOf(duel, now),
            StartsInMs: duel.StartsAt is { } startsAt ? (long)(startsAt - now).TotalMilliseconds : null,
            Outcome: duel.Outcome,
            WinnerId: duel.WinnerId,
            LeftBy: duel.LeftBy,
            Note: duel.Note,
            WinnerMs: duel.WinnerMs,
            Version: duel.Version,
            CreatedAt: duel.CreatedAt,
            FinishedAt: duel.FinishedAt);
    }

    private async Task<IReadOnlyDictionary<string, string>> NamesAsync(
        IEnumerable<string> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct(StringComparer.Ordinal).ToList();

        return await users.Players
            .Where(p => wanted.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);
    }

    /// <summary>
    /// The duel, freshly read and tracked for a change, when this player is in it. A copy this
    /// context is already tracking is let go of first, as <c>CoopLibrary</c> does and for its reason.
    /// </summary>
    private async Task<Duel> LoadAsync(string duelId, string playerId, CancellationToken cancellationToken)
    {
        if (users.Duels.Local.FirstOrDefault(d => d.Id == duelId) is { } tracked)
            users.Entry(tracked).State = EntityState.Detached;

        var duel = await users.Duels.FirstOrDefaultAsync(d => d.Id == duelId, cancellationToken);

        return duel is not null && duel.Involves(playerId) ? duel : throw NotYours(duelId);
    }

    private static KeyNotFoundException NotYours(string duelId) =>
        new($"No duel '{duelId}' that you are in.");

    /// <summary>A duel's id: twelve url-safe characters, 72 random bits.</summary>
    private static string NewId() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(9)).Replace('+', '-').Replace('/', '_');

    private static string Truncate(string name) =>
        name.Length <= PlayerLibrary.MaxNameLength ? name : name[..PlayerLibrary.MaxNameLength];

    #endregion
}
