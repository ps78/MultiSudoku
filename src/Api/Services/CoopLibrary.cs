using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Entities;

namespace SudokuLib.Api.Services;

/// <summary>
/// Multi-grid puzzles solved by two friends together, each owning half of the grids.
/// <para>
/// <b>The board is the server's.</b> Two people writing to one board at once need one copy that is
/// the board, so every move is applied to the <see cref="CoopGame"/> row here and handed on to the
/// other player from it — through <see cref="CoopHub"/>, which holds the streams and puts the writes
/// to one game in a line. A client draws what it has been told plus whatever of its own it is still
/// waiting to hear back about, and nothing else.
/// </para>
/// <para>
/// <b>Who may change which cell is the grids', and the check is made here.</b> A cell may be changed
/// by a player when any grid it is in is one of theirs, so the blocks where the two halves overlap
/// are shared and the rest belongs to one of them. A client offers only what its player may touch;
/// this refuses anything else, because a client is not where a rule is kept.
/// </para>
/// <para>
/// <b>Undo is per player and never undoes the other one.</b> Each move is kept, on its maker's own
/// stack, as the cells it changed with what each held before and after. Undoing puts a cell back only
/// while it still holds what that move left there: a cell the other player has written in since is
/// theirs now, and is left alone.
/// </para>
/// <para>
/// <b>The help is the game's.</b> A hint either of them asked for, a board either had checked, marks
/// either had filled in: the game keeps one set of each, and the solve is filed with all of it for
/// both — the whole score each, marked collaborative, in the same write that ends the game.
/// </para>
/// <para>
/// <b>Leaving takes one player out, not the game.</b> The other carries on, and whoever left can
/// come back without being asked again — joining is the same call whether it is the first time or
/// a return. While they are out their moves are refused, so a board left open on another device
/// cannot write behind their back. The game is deleted only when the second of the two leaves.
/// </para>
/// <para>
/// Restore points have no place here. A board put aside by one player would have to be put back over
/// the other's work, which is the one thing a shared board must never do to anybody.
/// </para>
/// </summary>
public class CoopLibrary(
    UserDbContext users,
    PuzzleLibrary puzzles,
    PuzzleService solver,
    GeometryCatalog catalog,
    FriendLibrary friends,
    PlayerLibrary players,
    CoopHub hub)
{
    #region Fields

    /// <summary>How many of a player's own moves Undo can take back — as many as on their own board.</summary>
    public const int MaxUndo = PlayerLibrary.MaxHistory;

    /// <summary>
    /// How many games together one player may be part of at once, asked or asking. There so that a
    /// client in a loop cannot fill the table with invitations; far beyond anything two people play.
    /// </summary>
    public const int MaxOpenGames = 20;

    private const char _blank = PuzzleMapper.BlankChar;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    #endregion
    #region Making a game, and ending one

    /// <summary>
    /// Asks a friend to solve a puzzle together, and makes the game: the board, the answer it is
    /// checked against, and the grids each of the two may write in, split at random — half each.
    /// <para>
    /// Asking again for the same puzzle and the same friend, either way round, is the game that is
    /// already going rather than a second one beside it — joined, if the one asking had left it or
    /// had been asked to it and not said yes.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">Nobody named, yourself named, or a shape that does not split in two.</exception>
    /// <exception cref="InvalidOperationException">Not a friend, too many games going, or a puzzle with no answer.</exception>
    /// <exception cref="KeyNotFoundException">No such puzzle.</exception>
    public async Task<CoopGameDto> InviteAsync(
        string hostId,
        CoopInviteRequestDto request,
        CancellationToken cancellationToken = default)
    {
        string friendId = (request.FriendId ?? "").Trim();

        if (friendId.Length == 0)
            throw new ArgumentException("Say who to play with.");

        if (string.Equals(friendId, hostId, StringComparison.Ordinal))
            throw new ArgumentException("A game together needs somebody else in it.");

        // A shared board is shown to whoever is in it, so it is offered only to somebody this player
        // has already agreed to share their solves with.
        if (!await friends.CanSeeAsync(hostId, friendId, cancellationToken))
            throw new InvalidOperationException($"'{friendId}' is not a friend of yours, so you cannot ask them to play.");

        var puzzle = await puzzles.FindAsync(request.PuzzleId, cancellationToken)
            ?? throw new KeyNotFoundException($"No puzzle '{request.PuzzleId}'.");

        string publicId = puzzle.Id ?? request.PuzzleId;
        var grids = catalog.GetGeometry(puzzle.GeometryId).Grids;

        if (grids.Count < 2 || grids.Count % 2 != 0)
            throw new ArgumentException(
                $"A puzzle of {grids.Count} grid{(grids.Count == 1 ? "" : "s")} cannot be split in two. " +
                "Only a shape with an even number of grids can be played together.");

        var existing = await users.CoopGames
            .AsNoTracking()
            .FirstOrDefaultAsync(g => g.PuzzleId == publicId &&
                                      ((g.HostId == hostId && g.GuestId == friendId) ||
                                       (g.HostId == friendId && g.GuestId == hostId)),
                                 cancellationToken);

        if (existing is not null)
            return await JoinAsync(existing.Id, hostId, cancellationToken);

        foreach (string player in new[] { hostId, friendId })
        {
            int open = await users.CoopGames.CountAsync(g => g.HostId == player || g.GuestId == player, cancellationToken);

            if (open >= MaxOpenGames)
                throw new InvalidOperationException(
                    $"'{player}' already has {open} games together going. Finish or leave one first.");
        }

        // Worked out once, now, rather than every time the board fills: it is what says the two of
        // them have solved it, and a puzzle with no answer is not one to start.
        var answer = solver.Solve(new PuzzleRequestDto(puzzle.GeometryId, puzzle.Values), 1);

        if (answer.SolutionCount == 0)
            throw new InvalidOperationException("This puzzle has no solution, so there is nothing to solve together.");

        var (hostGrids, guestGrids) = Split(grids.Select(g => g.Id));
        var now = hub.Now;

        var game = new CoopGame
        {
            Id = NewId(),
            PuzzleId = publicId,
            GeometryId = puzzle.GeometryId,
            Givens = puzzle.Values,
            Solution = answer.Values,
            Name = Truncate((request.Name ?? "").Trim() is { Length: > 0 } named ? named : puzzle.Label ?? puzzle.Name),
            HostId = hostId,
            GuestId = friendId,
            HostGrids = hostGrids,
            GuestGrids = guestGrids,
            Values = puzzle.Values,
            Marks = [.. Enumerable.Repeat("", puzzle.Values.Length)],
            CreatedAt = now,
            UpdatedAt = now
        };

        users.CoopGames.Add(game);
        await users.SaveChangesAsync(cancellationToken);

        return await DescribeAsync(game, cancellationToken);
    }

    /// <summary>Every game together this player is in, asked or asking, the most recently changed first.</summary>
    public async Task<IReadOnlyList<CoopGameDto>> GetGamesAsync(
        string playerId,
        CancellationToken cancellationToken = default)
    {
        var games = await users.CoopGames
            .AsNoTracking()
            .Where(g => g.HostId == playerId || g.GuestId == playerId)
            .ToListAsync(cancellationToken);

        var names = await NamesAsync(games.SelectMany(g => new[] { g.HostId, g.GuestId }), cancellationToken);

        return [.. games.OrderByDescending(g => g.UpdatedAt).Select(g => Describe(g, names))];
    }

    /// <summary>One game, whole, for one of the two players in it.</summary>
    /// <exception cref="KeyNotFoundException">No such game, or not one this player is in.</exception>
    public async Task<CoopGameDto> GetGameAsync(
        string gameId,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        var game = await users.CoopGames.AsNoTracking()
            .FirstOrDefaultAsync(g => g.Id == gameId, cancellationToken);

        if (game is null || !game.Involves(playerId))
            throw NotYours(gameId);

        return await DescribeAsync(game, cancellationToken);
    }

    /// <summary>
    /// Joins a game: says yes to being asked, or comes back to one this player left. For somebody
    /// already in it, it changes nothing — which is what lets the client ask it every time a game
    /// is opened without having to know which of the three it is.
    /// </summary>
    public async Task<CoopGameDto> JoinAsync(
        string gameId,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        var room = hub.RoomOf(gameId);
        await room.Gate.WaitAsync(cancellationToken);

        try
        {
            var game = await LoadAsync(gameId, playerId, cancellationToken);
            bool changed = false;

            if (game.GuestId == playerId && game.AcceptedAt is null)
            {
                game.AcceptedAt = hub.Now;
                changed = true;
            }

            if (game.HasLeft(playerId))
            {
                SetLeft(game, playerId, null);
                changed = true;
            }

            if (changed)
                await CommitAsync(game, room, playerId, cells: null, cancellationToken);

            return await DescribeAsync(game, cancellationToken);
        }
        finally
        {
            room.Gate.Release();
        }
    }

    /// <summary>
    /// Takes this player out of a game: declining an invitation, withdrawing one, or walking away
    /// part-way. The other player is told and carries on, and this one can come back with
    /// <see cref="JoinAsync"/> for as long as they do.
    /// <para>
    /// When the other has already left, nobody is in it any more, and the game is deleted: the
    /// players still watching are told it has ended and let go. Nothing is recorded either way —
    /// there is no solve to record.
    /// </para>
    /// </summary>
    public async Task LeaveAsync(
        string gameId,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        var room = hub.RoomOf(gameId);
        await room.Gate.WaitAsync(cancellationToken);
        bool ended = false;

        try
        {
            var game = await LoadAsync(gameId, playerId, cancellationToken);

            if (game.HasLeft(game.Other(playerId)))
            {
                users.CoopGames.Remove(game);
                await users.SaveChangesAsync(cancellationToken);

                room.Publish(new CoopEventDto("ended", By: playerId));
                ended = true;
            }
            else if (!game.HasLeft(playerId))
            {
                SetLeft(game, playerId, hub.Now);
                await CommitAsync(game, room, playerId, cells: null, cancellationToken);
            }
        }
        finally
        {
            room.Gate.Release();
        }

        if (ended)
            hub.Close(gameId);
    }

    #endregion
    #region Playing

    /// <summary>
    /// Applies one move: the cells it changes, as each should stand afterwards. The move goes on its
    /// maker's undo stack, and is handed on to whoever is watching.
    /// <para>
    /// The last move — the one that fills the board with its answer — files the solve for both and
    /// ends the game, and the change it reports carries the two records.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">A cell that does not exist, is a clue, or holds something that is not a symbol.</exception>
    /// <exception cref="InvalidOperationException">A cell only the other player may change.</exception>
    public async Task<CoopEventDto> MoveAsync(
        string gameId,
        string playerId,
        CoopMoveRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var cells = request.Cells ?? [];
        var room = hub.RoomOf(gameId);
        await room.Gate.WaitAsync(cancellationToken);

        try
        {
            var game = await LoadAsync(gameId, playerId, cancellationToken);
            RefuseALeaver(game, playerId);
            var shape = hub.ShapeOf(catalog, game.GeometryId);
            var mine = game.GridsOf(playerId).ToHashSet();

            if (cells.Count > game.Values.Length)
                throw new ArgumentException("A move cannot change more cells than the board has.");

            var values = game.Values.ToCharArray();
            var marks = game.Marks.ToList();
            var changes = new List<Change>();
            var seen = new HashSet<int>();

            foreach (var cell in cells)
            {
                int id = cell.Id;

                if (id < 0 || id >= values.Length)
                    throw new ArgumentException($"There is no cell {id} on this board.");

                if (!seen.Add(id))
                    throw new ArgumentException($"Cell {id} is named twice in one move.");

                if (game.Givens[id] != _blank)
                    throw new ArgumentException($"Cell {id} is a clue, and clues do not change.");

                if (!shape.GridsByCell[id].Any(mine.Contains))
                    throw new InvalidOperationException(
                        $"Cell {id} is only in the other player's grids, so only they can change it.");

                string value = cell.Value ?? _blank.ToString();

                if (value.Length != 1 || (value[0] != _blank && !shape.Symbols.Contains(value[0])))
                    throw new ArgumentException($"'{value}' is not something cell {id} can hold.");

                // a cell holding a value has no marks, as on every board in this application
                string cellMarks = value[0] == _blank ? CheckMarks(cell.Marks, shape, id) : "";
                string before = values[id].ToString();

                if (before == value && marks[id] == cellMarks)
                    continue;

                changes.Add(new Change(id, before, marks[id], value, cellMarks));
                values[id] = value[0];
                marks[id] = cellMarks;
            }

            // Nothing moved: nothing to keep, nothing to tell anybody. The reply still says where the
            // game stands, which is what a client waiting on it needs to hear.
            if (changes.Count == 0)
                return new CoopEventDto("status", StatusOf(game, room));

            game.Values = new string(values);
            game.Marks = marks;

            var stack = StackOf(game, playerId);
            stack.Add(new Step(changes));
            if (stack.Count > MaxUndo) stack.RemoveRange(0, stack.Count - MaxUndo);
            SetStack(game, playerId, stack);

            return await CommitAsync(game, room, playerId, [.. changes.Select(c => c.Now())], cancellationToken);
        }
        finally
        {
            room.Gate.Release();
        }
    }

    /// <summary>
    /// Takes back this player's last move — the cells of it the other player has not written in
    /// since. Their cells are theirs now, and taking one back would be undoing them.
    /// </summary>
    public async Task<CoopEventDto> UndoAsync(
        string gameId,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        var room = hub.RoomOf(gameId);
        await room.Gate.WaitAsync(cancellationToken);

        try
        {
            var game = await LoadAsync(gameId, playerId, cancellationToken);
            RefuseALeaver(game, playerId);
            var stack = StackOf(game, playerId);

            if (stack.Count == 0)
                return new CoopEventDto("status", StatusOf(game, room));

            var step = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            SetStack(game, playerId, stack);

            var values = game.Values.ToCharArray();
            var marks = game.Marks.ToList();
            var restored = new List<CoopCellDto>();

            foreach (var change in step.Cells)
            {
                // still as this move left it: nobody else has been here since
                if (values[change.Id].ToString() != change.After || marks[change.Id] != change.AfterMarks)
                    continue;

                values[change.Id] = change.Before[0];
                marks[change.Id] = change.BeforeMarks;
                restored.Add(new CoopCellDto(change.Id, change.Before, change.BeforeMarks));
            }

            game.Values = new string(values);
            game.Marks = marks;

            // A change even when every cell of it had been written over: the stack is one shorter,
            // and the player's Undo has to hear that it is.
            return await CommitAsync(game, room, playerId, restored, cancellationToken);
        }
        finally
        {
            room.Gate.Release();
        }
    }

    /// <summary>
    /// Adds help one of the two has had to what the game has had. A hint or a board already counted
    /// is not counted again, whoever asked the second time.
    /// </summary>
    public async Task<CoopEventDto> HelpAsync(
        string gameId,
        string playerId,
        CoopHelpRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var room = hub.RoomOf(gameId);
        await room.Gate.WaitAsync(cancellationToken);

        try
        {
            var game = await LoadAsync(gameId, playerId, cancellationToken);
            RefuseALeaver(game, playerId);
            bool changed = false;

            if (request.HintKey is { Length: > 0 } hint && !game.HintKeys.Contains(hint))
            {
                game.HintKeys = [.. game.HintKeys, CheckKey(hint, game.HintKeys.Count, "hint")];
                changed = true;
            }

            if (request.CheckKey is { Length: > 0 } check && !game.CheckKeys.Contains(check))
            {
                game.CheckKeys = [.. game.CheckKeys, CheckKey(check, game.CheckKeys.Count, "check")];
                changed = true;
            }

            if (request.MarksFilled && !game.MarksFilled)
            {
                game.MarksFilled = true;
                changed = true;
            }

            return changed
                ? await CommitAsync(game, room, playerId, cells: null, cancellationToken)
                : new CoopEventDto("status", StatusOf(game, room));
        }
        finally
        {
            room.Gate.Release();
        }
    }

    #endregion
    #region Watching

    /// <summary>
    /// Starts somebody watching a game: they count as having it in front of them, which keeps the
    /// shared clock running, and the first thing waiting for them is the whole game.
    /// <para>
    /// Arriving is under the game's gate like any change, so the snapshot and the changes after it
    /// are in one order: nothing that happens after the snapshot was taken can be missing from what
    /// follows it, and nothing before it is sent again.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such game, or not one this player is in.</exception>
    public async Task<CoopHub.Watcher> WatchAsync(
        string gameId,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        // asked before a room is made for it, so a stranger knocking does not leave one behind
        if (!await users.CoopGames.AnyAsync(g => g.Id == gameId && (g.HostId == playerId || g.GuestId == playerId), cancellationToken))
            throw NotYours(gameId);

        var room = hub.RoomOf(gameId);
        await room.Gate.WaitAsync(cancellationToken);

        try
        {
            var game = await LoadAsync(gameId, playerId, cancellationToken);
            var watcher = room.Add(playerId);

            try
            {
                var change = await CommitAsync(game, room, playerId, cells: null, cancellationToken, except: watcher);
                var whole = await DescribeAsync(game, cancellationToken);

                watcher.Channel.Writer.TryWrite(new CoopEventDto("snapshot", change.Status, Game: whole));

                return watcher;
            }
            catch
            {
                room.Remove(watcher);
                throw;
            }
            finally
            {
                // This context belongs to a request that stays open for as long as somebody watches,
                // and an entity it went on tracking would come back stale when they stop.
                users.Entry(game).State = EntityState.Detached;
            }
        }
        finally
        {
            room.Gate.Release();
        }
    }

    /// <summary>
    /// Stops somebody watching. When nobody is left the clock stops with them, and what it had
    /// counted is written down.
    /// </summary>
    public async Task UnwatchAsync(string gameId, CoopHub.Watcher watcher)
    {
        // The game may be over, and its room closed with it — then there is nobody to tell.
        if (hub.Find(gameId) is not { } room)
            return;

        await room.Gate.WaitAsync(CancellationToken.None);

        try
        {
            room.Remove(watcher);

            var game = await FreshAsync(gameId, CancellationToken.None);
            if (game is null)
                return;

            await CommitAsync(game, room, watcher.PlayerId, cells: null, CancellationToken.None);
            users.Entry(game).State = EntityState.Detached;
        }
        finally
        {
            room.Gate.Release();
        }
    }

    #endregion
    #region Private and protected members

    /// <summary>One cell's part in a move: what it held before, and what the move left in it.</summary>
    internal sealed record Change(int Id, string Before, string BeforeMarks, string After, string AfterMarks)
    {
        public CoopCellDto Now() => new(Id, After, AfterMarks);
    }

    /// <summary>One move on a player's undo stack.</summary>
    internal sealed record Step(List<Change> Cells);

    /// <summary>
    /// Writes a change down and hands it out: the clock brought up to date, the version moved on, and
    /// — when the board now holds its answer — the solve filed for both and the game closed.
    /// <para>
    /// Every write goes through here, presence included, so that the version counts every event a
    /// player can be sent. That is what lets a client put the stream and the replies to its own
    /// requests into one order, whichever reaches it first.
    /// </para>
    /// </summary>
    /// <param name="cells">The cells a move changed; null for a change to the status alone.</param>
    /// <param name="except">A watcher not to send it to, because it is being sent the whole game instead.</param>
    private async Task<CoopEventDto> CommitAsync(
        CoopGame game,
        CoopHub.Room room,
        string by,
        IReadOnlyList<CoopCellDto>? cells,
        CancellationToken cancellationToken,
        CoopHub.Watcher? except = null)
    {
        var now = hub.Now;

        Fold(game, room, now);
        game.Version++;

        if (cells is not null)
            game.UpdatedAt = now;

        IReadOnlyList<PlayerResultDto>? results = null;

        if (cells is not null && game.Values == game.Solution)
        {
            // the clock stops with the last cell, and the reading it stopped at is the solve's
            room.RunningSince = null;
            results = await players.RecordTogetherAsync(game, cancellationToken);
        }
        else
        {
            await users.SaveChangesAsync(cancellationToken);
        }

        var change = new CoopEventDto(
            cells is null ? "status" : "change", StatusOf(game, room, results), By: by, Cells: cells);

        room.Publish(change, except);

        if (results is not null)
            hub.Close(game.Id);

        return change;
    }

    /// <summary>
    /// Brings the clock's reading up to now and decides whether it goes on running: it runs while
    /// anybody is watching. Called on every write, so the row's reading is never more than one
    /// change behind.
    /// </summary>
    private static void Fold(CoopGame game, CoopHub.Room room, DateTimeOffset now)
    {
        if (room.RunningSince is { } since && now > since)
            game.ElapsedMs += (long)(now - since).TotalMilliseconds;

        room.RunningSince = room.Present.Count > 0 ? now : null;
    }

    private CoopStatusDto StatusOf(
        CoopGame game, CoopHub.Room? room, IReadOnlyList<PlayerResultDto>? results = null)
    {
        long elapsed = game.ElapsedMs;

        if (room?.RunningSince is { } since && hub.Now > since)
            elapsed += (long)(hub.Now - since).TotalMilliseconds;

        return new CoopStatusDto(
            Version: game.Version,
            ElapsedMs: elapsed,
            Running: room?.RunningSince is not null,
            Present: room?.Present ?? [],
            HintKeys: game.HintKeys,
            CheckKeys: game.CheckKeys,
            MarksFilled: game.MarksFilled,
            HostUndo: Steps(game.HostUndo).Count,
            GuestUndo: Steps(game.GuestUndo).Count,
            Accepted: game.AcceptedAt is not null,
            Left: [.. new[] { game.HostId, game.GuestId }.Where(game.HasLeft)],
            Results: results);
    }

    private async Task<CoopGameDto> DescribeAsync(CoopGame game, CancellationToken cancellationToken) =>
        Describe(game, await NamesAsync([game.HostId, game.GuestId], cancellationToken));

    private CoopGameDto Describe(CoopGame game, IReadOnlyDictionary<string, string> names) =>
        new(
            Id: game.Id,
            PuzzleId: game.PuzzleId,
            GeometryId: game.GeometryId,
            Name: game.Name,
            Shape: catalog.Contains(game.GeometryId) ? catalog.GetSummary(game.GeometryId).Name : game.GeometryId,
            Clues: game.Givens,
            Host: new CoopPlayerDto(game.HostId, names.GetValueOrDefault(game.HostId, game.HostId), game.HostGrids),
            Guest: new CoopPlayerDto(game.GuestId, names.GetValueOrDefault(game.GuestId, game.GuestId), game.GuestGrids),
            Values: game.Values,
            Marks: game.Marks,
            Status: StatusOf(game, hub.Find(game.Id)),
            CreatedAt: game.CreatedAt,
            UpdatedAt: game.UpdatedAt);

    private async Task<IReadOnlyDictionary<string, string>> NamesAsync(
        IEnumerable<string> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct(StringComparer.Ordinal).ToList();

        return await users.Players
            .Where(p => wanted.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);
    }

    /// <summary>The game, freshly read and tracked for a change, when this player is in it.</summary>
    private async Task<CoopGame> LoadAsync(string gameId, string playerId, CancellationToken cancellationToken)
    {
        var game = await FreshAsync(gameId, cancellationToken);

        return game is not null && game.Involves(playerId) ? game : throw NotYours(gameId);
    }

    /// <summary>
    /// The game as the database has it now. A copy this context is already tracking is let go of
    /// first: a context answers a query for a row it tracks with its own copy, however old that is.
    /// </summary>
    private async Task<CoopGame?> FreshAsync(string gameId, CancellationToken cancellationToken)
    {
        if (users.CoopGames.Local.FirstOrDefault(g => g.Id == gameId) is { } tracked)
            users.Entry(tracked).State = EntityState.Detached;

        return await users.CoopGames.FirstOrDefaultAsync(g => g.Id == gameId, cancellationToken);
    }

    private static KeyNotFoundException NotYours(string gameId) =>
        new($"No game together '{gameId}' that you are in.");

    /// <summary>
    /// Refuses a change from a player who has left: out of a game is out of it until they come back,
    /// so a board still open on another device cannot go on writing behind their back.
    /// </summary>
    private static void RefuseALeaver(CoopGame game, string playerId)
    {
        if (game.HasLeft(playerId))
            throw new InvalidOperationException("You have left this game. Open it again to rejoin it.");
    }

    private static void SetLeft(CoopGame game, string playerId, DateTimeOffset? at)
    {
        if (playerId == game.HostId) game.HostLeftAt = at;
        else game.GuestLeftAt = at;
    }

    private static List<Step> StackOf(CoopGame game, string playerId) =>
        Steps(playerId == game.HostId ? game.HostUndo : game.GuestUndo);

    private static void SetStack(CoopGame game, string playerId, List<Step> stack)
    {
        string json = JsonSerializer.Serialize(stack, _json);

        if (playerId == game.HostId) game.HostUndo = json;
        else game.GuestUndo = json;
    }

    private static List<Step> Steps(string json) =>
        JsonSerializer.Deserialize<List<Step>>(json, _json) ?? [];

    /// <summary>A cell's marks, refused unless every one of them is a symbol and none is there twice.</summary>
    private static string CheckMarks(string? marks, CoopHub.Shape shape, int id)
    {
        string written = marks ?? "";

        if (written.Any(mark => !shape.Symbols.Contains(mark)) || written.Distinct().Count() != written.Length)
            throw new ArgumentException($"'{written}' are not marks cell {id} can hold.");

        return written;
    }

    private static string CheckKey(string key, int count, string what)
    {
        if (key.Length > PlayerLibrary.MaxHelpKeyLength)
            throw new ArgumentException($"A {what}'s identity may be at most {PlayerLibrary.MaxHelpKeyLength} characters.");

        if (count >= PlayerLibrary.MaxHelpKeys)
            throw new ArgumentException($"A game may count at most {PlayerLibrary.MaxHelpKeys} of those.");

        return key;
    }

    /// <summary>
    /// The grids split in two at random, half each. Each half in grid order, so that the stored rows
    /// read the same way whichever order the shuffle happened to put them in.
    /// </summary>
    private static (List<int> Host, List<int> Guest) Split(IEnumerable<int> gridIds)
    {
        var shuffled = gridIds.ToArray();
        Random.Shared.Shuffle(shuffled);

        int half = shuffled.Length / 2;

        return ([.. shuffled.Take(half).Order()], [.. shuffled.Skip(half).Order()]);
    }

    /// <summary>A game's id: twelve url-safe characters, 72 random bits — unguessable, and short in a url.</summary>
    private static string NewId() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(9)).Replace('+', '-').Replace('/', '_');

    private static string Truncate(string name) =>
        name.Length <= PlayerLibrary.MaxNameLength ? name : name[..PlayerLibrary.MaxNameLength];

    #endregion
}
