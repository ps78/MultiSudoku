using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Entities;

namespace SudokuLib.Api.Services;

/// <summary>
/// The players, what they have solved, and the games they are part-way through.
/// <para>
/// Read and write in one class, unlike the puzzle library: what a player may change is their own
/// record, so there is no importer-owns-this distinction to keep the two sides apart. The one rule
/// worth stating is the opposite one — <b>nothing here is destructive</b>. Recording a solve either
/// adds a row or counts another go at one; there is no call that makes a player's record worse, and
/// none that rewrites it: the row is the first solve and stays the first solve.
/// </para>
/// <para>
/// Games in progress and restore points are not part of that record, and are the things here that
/// are replaced and thrown away: saving again overwrites them, and solving the puzzle deletes them.
/// They are boards, not facts about anything that happened.
/// </para>
/// <para>
/// <b>Built for more than one player from the start.</b> A result is keyed by the pair (player,
/// puzzle), so "how did the two of us do on this one" is <see cref="GetLeaderboardAsync"/> rather
/// than a redesign. Who may see whose is not decided here: the caller narrows by the circle
/// <see cref="FriendLibrary"/> works out, and this answers for whoever it is handed.
/// </para>
/// <para>
/// <b>The only class that spans both stores.</b> Records live in <see cref="UserDbContext"/> and the
/// puzzles they are about live in <see cref="PuzzleDbContext"/>, in a different file, so a result
/// and its puzzle cannot be fetched in one statement. Both directions are bounded — one player's
/// solves, or one puzzle's leaderboard — which is why this is the boundary that was chosen: the
/// read path for listing puzzles never crosses it.
/// </para>
/// </summary>
public class PlayerLibrary(PuzzleDbContext corpus, UserDbContext users)
{
    #region Fields

    /// <summary>Longest name a player may have, matching the column.</summary>
    public const int MaxNameLength = 128;

    /// <summary>
    /// Most pencil marks one cell of a restore point may carry. A mark is a symbol, so a cell can
    /// usefully hold no more of them than its board has symbols — 25 on the largest grid the shape
    /// editor can make. The headroom is deliberate; the bound is there so that a restore point
    /// cannot be used to store anything but a board.
    /// </summary>
    public const int MaxMarksPerCell = 64;

    /// <summary>
    /// How many steps of a game's undo stack are kept. The player sends no more than this — the last
    /// twenty steps are what anybody undoes — and the bound is what stops a game row from growing
    /// with every tap of a long evening.
    /// </summary>
    public const int MaxHistory = 20;

    /// <summary>
    /// How many distinct hints or checks one game may carry, and how long the identity of one may
    /// be. Far beyond anything a solve produces; there so that a game row holds a game.
    /// </summary>
    public const int MaxHelpKeys = 1000;

    /// <inheritdoc cref="MaxHelpKeys"/>
    public const int MaxHelpKeyLength = 1024;

    /// <summary>
    /// How many games in progress one player keeps. Saving one more lets the one touched longest ago
    /// go — the same bargain the browser's list used to make at twelve, made generously now that a
    /// row costs the server kilobytes rather than the browser its quota.
    /// </summary>
    public const int MaxSavedGames = 50;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// How many public ids to ask the corpus about at once. A player with a career behind them is
    /// still only a few thousand rows, but an <c>IN</c> clause with a few thousand literals in it is
    /// a different kind of query from one with fifty, and not one worth handing to a Pi.
    /// </summary>
    private const int _lookupBatch = 500;

    private readonly string _catalogueHash = TechniqueMapper.CatalogueHash();

    #endregion
    #region Players

    /// <summary>
    /// Every player, in the order they should be offered, with how many puzzles each has solved —
    /// or only the ones named, when the caller is answering for somebody who may not see everybody.
    /// </summary>
    /// <param name="only">The players to list; null for all of them.</param>
    public async Task<IReadOnlyList<PlayerDto>> GetPlayersAsync(
        IReadOnlySet<string>? only = null,
        CancellationToken cancellationToken = default)
    {
        var query = users.Players.AsQueryable();

        if (only is not null)
        {
            var ids = only.ToList();
            query = query.Where(p => ids.Contains(p.Id));
        }

        // counted in the query rather than by loading the results: a player who has solved a
        // thousand puzzles should not cost a thousand rows to list
        var players = await query
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, p.CreatedAt, Solved = p.Results.Count })
            .ToListAsync(cancellationToken);

        return [.. players.Select(p => new PlayerDto(p.Id, p.Name, p.Solved, p.CreatedAt))];
    }

    /// <summary>
    /// One player, or null when there is no such id.
    /// </summary>
    public async Task<PlayerDto?> FindPlayerAsync(string id, CancellationToken cancellationToken = default)
    {
        var player = await users.Players
            .Where(p => p.Id == id)
            .Select(p => new { p.Id, p.Name, p.CreatedAt, Solved = p.Results.Count })
            .FirstOrDefaultAsync(cancellationToken);

        return player is null ? null : new PlayerDto(player.Id, player.Name, player.Solved, player.CreatedAt);
    }

    /// <summary>
    /// Adds a player.
    /// </summary>
    /// <exception cref="ArgumentException">The name is empty, too long, or produces no usable id.</exception>
    /// <exception cref="InvalidOperationException">A player with that id already exists.</exception>
    public async Task<PlayerDto> CreatePlayerAsync(
        PlayerRequestDto request,
        CancellationToken cancellationToken = default)
    {
        string name = (request.Name ?? "").Trim();

        if (name.Length == 0)
            throw new ArgumentException("A player needs a name.");

        if (name.Length > MaxNameLength)
            throw new ArgumentException(
                $"A name may be at most {MaxNameLength} characters, and that one is {name.Length}.");

        string id = Slugs.From(request.Id ?? name);

        if (id.Length == 0)
            throw new ArgumentException($"'{name}' does not produce a usable player id.");

        if (await users.Players.AnyAsync(p => p.Id == id, cancellationToken))
            throw new InvalidOperationException($"A player '{id}' already exists.");

        var player = new Player
        {
            Id = id,
            Name = name,

            // after the seeded ones, in the order they were added
            SortOrder = 900,
            CreatedAt = DateTimeOffset.UtcNow
        };

        users.Players.Add(player);
        await users.SaveChangesAsync(cancellationToken);

        return new PlayerDto(player.Id, player.Name, 0, player.CreatedAt);
    }

    #endregion
    #region Results

    /// <summary>
    /// Records that a player has finished a puzzle, and reports their record for it afterwards.
    /// <para>
    /// <b>The first solve is the record.</b> It writes the row; a later one always counts —
    /// <c>Solves</c> and <c>LastSolvedAt</c> move every time — and changes nothing else. The time,
    /// the hints, the checks and the filled marks are those of the attempt on a puzzle the player had
    /// not seen, which is the only attempt two players can fairly be compared on: a second run at a
    /// grid somebody already knows is quicker for reasons that say nothing about them.
    /// </para>
    /// <para>
    /// The puzzle is looked up before the row is written even though the row only needs its public
    /// id. That lookup is the whole of what the missing foreign key used to do: a solve of a puzzle
    /// this store has never heard of is a client bug, and it is better to say so than to write a
    /// record that will never be readable. "Heard of" includes the copies this store keeps of solved
    /// puzzles, so a puzzle that has left the library can still be played again from somebody's
    /// history — and recorded, for a player meeting it for the first time.
    /// </para>
    /// <para>
    /// It is also where the grid is copied into this store, as a <see cref="SolvedPuzzle"/>. That
    /// copy is what makes a finished puzzle openable for good: the corpus is authored elsewhere and
    /// replaced wholesale, and without it a deleted puzzle leaves a record naming a hash and nothing
    /// to draw.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such player, or no such puzzle.</exception>
    /// <exception cref="ArgumentException">The time or a count is not a number a solve could have produced.</exception>
    public async Task<PlayerResultDto> RecordSolveAsync(
        string playerId,
        RecordSolveRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var (result, puzzle) = await StageSolveAsync(
            playerId, request, collaborative: false, DateTimeOffset.UtcNow, cancellationToken);

        await users.SaveChangesAsync(cancellationToken);

        return await DescribeSolveAsync(result, puzzle, cancellationToken);
    }

    /// <summary>
    /// Records a puzzle two players have just finished together on a shared board — the same solve
    /// for both, marked collaborative — and throws the shared game away in the same write.
    /// <para>
    /// The whole solve each, not half: the time, the help and so the points are the game's, and
    /// both of them are filed with all of it. What says it was done together is the flag. Each
    /// record otherwise follows the rule every record follows, so a player who had solved this
    /// puzzle on their own before keeps that first solve and only has another one counted.
    /// </para>
    /// <para>
    /// One write for all of it, so there is no moment at which the game is gone and a record is not
    /// there, or one player has the solve and the other does not.
    /// </para>
    /// </summary>
    /// <returns>The host's record, then the guest's.</returns>
    internal async Task<IReadOnlyList<PlayerResultDto>> RecordTogetherAsync(
        CoopGame game,
        CancellationToken cancellationToken = default)
    {
        var request = new RecordSolveRequestDto(
            game.PuzzleId, game.ElapsedMs, game.HintKeys.Count, game.MarksFilled, game.CheckKeys.Count);

        // one instant for both, so the two records say they were finished at the same moment
        var now = DateTimeOffset.UtcNow;

        var (host, puzzle) = await StageSolveAsync(game.HostId, request, collaborative: true, now, cancellationToken);
        var (guest, _) = await StageSolveAsync(game.GuestId, request, collaborative: true, now, cancellationToken);

        if (await users.CoopGames.FindAsync([game.Id], cancellationToken) is { } row)
            users.CoopGames.Remove(row);

        await users.SaveChangesAsync(cancellationToken);

        return
        [
            await DescribeSolveAsync(host, puzzle, cancellationToken),
            await DescribeSolveAsync(guest, puzzle, cancellationToken)
        ];
    }

    /// <summary>
    /// Everything recording one solve writes, added to the context and not yet saved: the result,
    /// the copy of the grid, and the restore point and saved game it makes pointless.
    /// </summary>
    private async Task<(PlayerResult Result, KnownPuzzle Puzzle)> StageSolveAsync(
        string playerId,
        RecordSolveRequestDto request,
        bool collaborative,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (!await users.Players.AnyAsync(p => p.Id == playerId, cancellationToken))
            throw new KeyNotFoundException($"No player '{playerId}'.");

        if (request.ElapsedMs < 0)
            throw new ArgumentException("A solve cannot have taken less than no time.");

        if (request.HintsUsed < 0)
            throw new ArgumentException("A solve cannot have used fewer than no hints.");

        if (request.Checks < 0)
            throw new ArgumentException("A solve cannot have been checked fewer than no times.");

        var puzzle = await FindPuzzleAsync(request.PuzzleId, cancellationToken)
            ?? throw new KeyNotFoundException($"No puzzle '{request.PuzzleId}'.");

        var result = await users.PlayerResults
            .FirstOrDefaultAsync(r => r.PlayerId == playerId && r.PuzzleId == puzzle.PublicId,
                                 cancellationToken);

        if (result is null)
        {
            result = new PlayerResult
            {
                PlayerId = playerId,
                PuzzleId = puzzle.PublicId,
                ElapsedMs = request.ElapsedMs,
                HintsUsed = request.HintsUsed,
                Checks = request.Checks,
                MarksFilled = request.MarksFilled,
                Collaborative = collaborative,
                FirstSolvedAt = now,
                LastSolvedAt = now,
                Solves = 1
            };

            users.PlayerResults.Add(result);
        }
        else
        {
            result.Solves++;
            result.LastSolvedAt = now;
        }

        // A shape this build cannot name is a shape no client could lay the puzzle out on, so there
        // would be nothing to reopen. The solve is still recorded; only the copy is skipped.
        if (puzzle.GeometryId is { Length: > 0 } shape)
            Remember(puzzle.PublicId, shape, puzzle.Givens, puzzle.Label, now);

        // A solved puzzle has nothing left to go back to and nothing left to carry on with, and the
        // next attempt at it starts from empty. Both dropped in the same write as the result, so
        // none of the three can disagree.
        if (await users.RestorePoints.FindAsync([playerId, puzzle.PublicId], cancellationToken)
            is { } restorePoint)
        {
            users.RestorePoints.Remove(restorePoint);
        }

        if (await users.SavedGames.FindAsync([playerId, puzzle.PublicId], cancellationToken)
            is { } game)
        {
            users.SavedGames.Remove(game);
        }

        return (result, puzzle);
    }

    /// <summary>A record as it is reported back once written: with the puzzle's name, shape and rating.</summary>
    private async Task<PlayerResultDto> DescribeSolveAsync(
        PlayerResult result, KnownPuzzle puzzle, CancellationToken cancellationToken) =>
        puzzle.CorpusId is { } corpusId
            ? ToDto(result, puzzle.Label, puzzle.GeometryId, await RatingOfAsync(corpusId, cancellationToken))
            : puzzle.Scanned
                ? ToDto(result, puzzle.Label, puzzle.GeometryId, puzzle.Rating)
                : ToDto(result, puzzle.Label, puzzle.GeometryId, rating: null, inStore: false, values: puzzle.Givens);

    /// <summary>
    /// The public ids of every puzzle this player has finished, or an empty set for a player the
    /// store has never heard of.
    /// <para>
    /// The cheap half of <see cref="GetResultsAsync"/>, for the caller that only wants to subtract
    /// them from something: one column of one table, with nothing fetched from the corpus and
    /// nothing mapped. An unknown player is empty rather than a <see cref="KeyNotFoundException"/>,
    /// because the question being asked of it is "what has this person already had" and the answer
    /// for somebody who has never played is "nothing" — refusing would turn choosing <i>Nobody</i>
    /// into an error on a screen that is only trying to pick a puzzle.
    /// </para>
    /// <para>
    /// Not narrowed by collection, which it could only do by asking the corpus which of these ids
    /// are in one. Whoever is subtracting them has already said which collection they are drawing
    /// from, so the ids from elsewhere match nothing and cost a comparison each.
    /// </para>
    /// </summary>
    public async Task<IReadOnlySet<string>> GetSolvedPuzzleIdsAsync(
        string playerId,
        CancellationToken cancellationToken = default)
    {
        var ids = await users.PlayerResults
            .Where(r => r.PlayerId == playerId)
            .Select(r => r.PuzzleId)
            .ToListAsync(cancellationToken);

        return ids.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// What a player has solved, most recently finished first.
    /// <para>
    /// <b>Nothing a player has finished is ever left out of their own history.</b> A result whose
    /// puzzle the corpus no longer has comes back with <c>InStore</c> false rather than being
    /// dropped. It used to be dropped, on the grounds that a row saying nothing but a hash is not
    /// much of a listing, and that was the wrong trade: a deleted puzzle, or a corpus replaced by a
    /// push, silently unsolved evenings that had happened.
    /// </para>
    /// <para>
    /// And it is not bare either, because the grid was copied here when it was solved. Such a row
    /// carries its shape, its name and its clues off the <see cref="SolvedPuzzle"/> kept beside the
    /// record, which is everything a client needs to lay the board out again without asking the
    /// corpus anything — so a solve stays openable whatever happens to the library it came from.
    /// The one thing that cannot come back is the rating, which is a measurement of an engine
    /// against a stored puzzle rather than a fact about the evening.
    /// </para>
    /// <para>
    /// A collection filter is the one thing that does narrow it, because that is a caller asking a
    /// different question — "which of these have I had" — and a puzzle the store has never heard of
    /// is in no collection.
    /// </para>
    /// </summary>
    /// <param name="collectionId">Only puzzles in this collection; null for everything.</param>
    public async Task<IReadOnlyList<PlayerResultDto>> GetResultsAsync(
        string playerId,
        string? collectionId = null,
        CancellationToken cancellationToken = default)
    {
        if (!await users.Players.AnyAsync(p => p.Id == playerId, cancellationToken))
            throw new KeyNotFoundException($"No player '{playerId}'.");

        var results = await users.PlayerResults
            .Where(r => r.PlayerId == playerId)
            .ToListAsync(cancellationToken);

        return await DescribeAsync(results, collectionId, names: null, cancellationToken);
    }

    /// <summary>
    /// Everything a set of players has solved, as one list — what the central leaderboard is built
    /// from — most recently finished first, each row naming its player and the collections its
    /// puzzle is in.
    /// <para>
    /// One request rather than one per friend, and every row of every career rather than a page:
    /// the standings are computed in the player app over the whole of it, the way the statistics
    /// screen computes its figures, so that there is one definition of a point. That is bounded by
    /// the circle — a household, or a few dozen friends — and is the thing to revisit, with paging
    /// and a period filter in SQL, if a circle ever holds tens of thousands of solves.
    /// </para>
    /// <para>
    /// The collections are what the leaderboard's family filter matches on: the player app knows
    /// which collections are the daily challenge, the weekly ones and the surprise bags by their
    /// names, and a result only knows its puzzle. A puzzle the corpus no longer has is in none.
    /// </para>
    /// </summary>
    /// <param name="players">
    /// Whose solves to include: the reader's circle, as <see cref="FriendLibrary.CircleOfAsync"/>
    /// works it out. Deciding who may be in it is the caller's business, as it is for the
    /// leaderboard.
    /// </param>
    public async Task<IReadOnlyList<PlayerResultDto>> GetCircleResultsAsync(
        IReadOnlySet<string> players,
        CancellationToken cancellationToken = default)
    {
        var ids = players.ToList();

        var results = await users.PlayerResults
            .Where(r => ids.Contains(r.PlayerId))
            .ToListAsync(cancellationToken);

        var names = await users.Players
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        return await DescribeAsync(results, collectionId: null, names, cancellationToken);
    }

    /// <summary>
    /// Copies into this store every solved puzzle it has not got a copy of yet, and reports how
    /// many it took.
    /// <para>
    /// The catch-up for solves recorded before the copies existed. Those rows name a puzzle and
    /// nothing else, so this is the one moment they can be completed: while the corpus still has the
    /// puzzle. Run it at start, and an installation upgrades into "a finished puzzle stays
    /// openable" rather than only applying it to what is solved from now on.
    /// </para>
    /// <para>
    /// Bounded by how many distinct puzzles this household has finished, which is the same number
    /// the history screen lists, and it does nothing at all once every result has its copy. A solve
    /// whose puzzle has <i>already</i> left the corpus cannot be recovered by this or by anything
    /// else — that grid is gone — and is left alone rather than counted as a failure.
    /// </para>
    /// </summary>
    public async Task<int> RememberSolvedPuzzlesAsync(CancellationToken cancellationToken = default)
    {
        var missing = await users.PlayerResults
            .Select(r => r.PuzzleId)
            .Distinct()
            .Where(id => !users.SolvedPuzzles.Any(p => p.PublicId == id))
            .ToListAsync(cancellationToken);

        if (missing.Count == 0) return 0;

        var geometries = await GeometriesByTypeAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        int taken = 0;

        for (int start = 0; start < missing.Count; start += _lookupBatch)
        {
            var batch = missing.Skip(start).Take(_lookupBatch).ToList();

            var rows = await corpus.Puzzles
                .Where(p => batch.Contains(p.PublicId))
                .Select(p => new { p.PublicId, p.PuzzleTypeId, p.Givens, p.Label })
                .ToListAsync(cancellationToken);

            foreach (var row in rows)
            {
                if (geometries.GetValueOrDefault(row.PuzzleTypeId) is not { Length: > 0 } shape)
                    continue;

                Remember(row.PublicId, shape, row.Givens, row.Label, now);
                taken++;
            }
        }

        if (taken > 0) await users.SaveChangesAsync(cancellationToken);

        return taken;
    }

    /// <summary>
    /// How one puzzle has gone for the players named, quickest first solve first.
    /// <para>
    /// Ties on the clock are broken by who needed fewer hints, then fewer checks, and then by who did
    /// it first — because a draw that reshuffles on every read is not a standing. Filled-in marks
    /// are reported beside each row rather than ranked: they are help, but not help that a number
    /// of can be weighed against a number of hints.
    /// </para>
    /// <para>
    /// A puzzle the corpus has lost still has a board, out of the copies kept of solved ones — it
    /// was solved by somebody, which is how there is anything to rank.
    /// </para>
    /// </summary>
    /// <param name="among">
    /// Whose solves to include: the reader's circle, as <see cref="FriendLibrary.CircleOfAsync"/>
    /// works it out. Required, because there is nobody this should answer for everybody to.
    /// </param>
    /// <exception cref="KeyNotFoundException">No such puzzle.</exception>
    public async Task<PuzzleLeaderboardDto> GetLeaderboardAsync(
        string puzzleId,
        IReadOnlySet<string> among,
        CancellationToken cancellationToken = default)
    {
        var puzzle = await FindPuzzleAsync(puzzleId, cancellationToken)
            ?? throw new KeyNotFoundException($"No puzzle '{puzzleId}'.");

        var ids = among.ToList();

        // At most one row per player, so the ordering is done here rather than asked of the
        // database — which could not do the last key anyway, since SQLite will not ORDER BY a
        // DateTimeOffset.
        var rows = await users.PlayerResults
            .Where(r => r.PuzzleId == puzzle.PublicId && ids.Contains(r.PlayerId))
            .ToListAsync(cancellationToken);

        var names = await users.Players
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        var results = rows
            .OrderBy(r => r.ElapsedMs)
            .ThenBy(r => r.HintsUsed)
            .ThenBy(r => r.Checks)
            .ThenBy(r => r.FirstSolvedAt)
            .ToList();

        var rating = puzzle.CorpusId is { } corpusId ? await RatingOfAsync(corpusId, cancellationToken) : puzzle.Rating;

        return new PuzzleLeaderboardDto(
            puzzleId,
            [
                .. results.Select(r => ToDto(
                    r, puzzle.Label, puzzle.GeometryId, rating,
                    inStore: puzzle.CorpusId is not null || puzzle.Scanned,
                    playerName: names.GetValueOrDefault(r.PlayerId)))
            ]);
    }

    #endregion
    #region Restore points

    /// <summary>
    /// The board this player put aside on this puzzle, or null when there is none.
    /// <para>
    /// Null rather than <see cref="KeyNotFoundException"/>, for a player as much as for a puzzle:
    /// the question is asked every time a puzzle is opened, and "nothing saved" is its usual answer
    /// rather than a mistake.
    /// </para>
    /// </summary>
    public async Task<RestorePointDto?> GetRestorePointAsync(
        string playerId,
        string puzzleId,
        CancellationToken cancellationToken = default)
    {
        var point = await users.RestorePoints.FindAsync([playerId, puzzleId], cancellationToken);

        return point is null ? null : ToDto(point);
    }

    /// <summary>
    /// Puts a board aside for this player on this puzzle, replacing whatever was there.
    /// <para>
    /// Checked against the puzzle before it is kept: the same number of cells, every clue where the
    /// puzzle has it, and one entry of marks per cell. A board that fails any of those is not a
    /// board of this puzzle, and restoring it would be worse than having nothing to restore. It is
    /// also what bounds the row — a restore point is exactly as large as the puzzle it is of.
    /// </para>
    /// <para>
    /// The puzzle is looked for in the corpus and then among the copies kept of solved ones, so a
    /// puzzle opened again from a player's history after it left the library can still have one.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such player, or no such puzzle.</exception>
    /// <exception cref="ArgumentException">The board is not a board of that puzzle.</exception>
    public async Task<RestorePointDto> SaveRestorePointAsync(
        string playerId,
        string puzzleId,
        SaveRestorePointRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (!await users.Players.AnyAsync(p => p.Id == playerId, cancellationToken))
            throw new KeyNotFoundException($"No player '{playerId}'.");

        string givens = (await FindPuzzleAsync(puzzleId, cancellationToken))?.Givens
            ?? throw new KeyNotFoundException($"No puzzle '{puzzleId}'.");

        string values = CheckBoard(givens, request.Values, request.Marks);

        var point = await users.RestorePoints.FindAsync([playerId, puzzleId], cancellationToken);

        if (point is null)
        {
            point = new RestorePoint { PlayerId = playerId, PuzzleId = puzzleId, Values = values };
            users.RestorePoints.Add(point);
        }

        point.Values = values;
        point.Marks = [.. request.Marks];
        point.SavedAt = DateTimeOffset.UtcNow;

        await users.SaveChangesAsync(cancellationToken);

        return ToDto(point);
    }

    #endregion
    #region Games in progress

    /// <summary>
    /// Every game this player is part-way through, most recently started first — enough of each to
    /// list it and to open it, without the boards themselves.
    /// <para>
    /// Ordered by when it was started rather than when it was last saved: opening a game and leaving
    /// it again saves it, and a list ordered by that reshuffled under the finger every time it was
    /// used. That was true of the list when it lived in the browser, and is no less true here.
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<SavedGameSummaryDto>> GetGamesAsync(
        string playerId,
        CancellationToken cancellationToken = default)
    {
        // the board's values for the count of what is filled in; not the marks, and not the undo
        // stack, which are most of a row and none of a list
        var rows = await users.SavedGames
            .Where(g => g.PlayerId == playerId)
            .OrderByDescending(g => g.StartedAt)
            .Select(g => new
            {
                g.PuzzleId, g.GeometryId, g.Name, g.Givens, g.Values, g.ElapsedMs, g.StartedAt, g.SavedAt
            })
            .ToListAsync(cancellationToken);

        if (rows.Count == 0)
            return [];

        var puzzles = await PuzzlesByPublicIdAsync(
            [.. rows.Select(g => g.PuzzleId)], collectionId: null, cancellationToken);

        var scans = await ScansByPublicIdAsync(
            [.. rows.Select(g => g.PuzzleId).Where(id => !puzzles.ContainsKey(id))], cancellationToken);

        return
        [
            .. rows.Select(g =>
            {
                var facts = puzzles.GetValueOrDefault(g.PuzzleId);
                var scan = scans.GetValueOrDefault(g.PuzzleId);

                return new SavedGameSummaryDto(
                    g.PuzzleId,
                    g.GeometryId,
                    g.Name,
                    g.Givens,
                    Filled: ValueStrings.CountGivens(g.Values),
                    Total: g.Values.Length,
                    g.ElapsedMs,
                    g.StartedAt,
                    g.SavedAt,
                    facts?.Rating is { } rating
                        ? PuzzleMapper.ToRating(rating, _catalogueHash)
                        : scan is null ? null : ScanLibrary.RatingOf(scan.Puzzle, _catalogueHash),
                    facts?.SourceDifficulty);
            })
        ];
    }

    /// <summary>
    /// The game this player is part-way through on this puzzle, whole, or null when there is none —
    /// which is the usual answer to a question asked every time a puzzle is opened, not a mistake.
    /// </summary>
    public async Task<SavedGameDto?> GetGameAsync(
        string playerId,
        string puzzleId,
        CancellationToken cancellationToken = default)
    {
        var game = await users.SavedGames.FindAsync([playerId, puzzleId], cancellationToken);

        return game is null ? null : ToDto(game);
    }

    /// <summary>
    /// Writes down where a game has got to, replacing whatever this player had saved on the puzzle.
    /// <para>
    /// Checked as a restore point is: the board and every step of its undo stack must be boards of
    /// this puzzle, with its clues where it has them, or restoring them would be worse than having
    /// nothing. The puzzle's shape and clues are copied in on the first save and kept from then on,
    /// so a game carries on even if the library loses the puzzle in the meantime.
    /// </para>
    /// <para>
    /// Saving one game too many lets the one touched longest ago go — see
    /// <see cref="MaxSavedGames"/>.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such player, or no such puzzle.</exception>
    /// <exception cref="ArgumentException">The board, its history or its help is not a game of that puzzle.</exception>
    public async Task SaveGameAsync(
        string playerId,
        string puzzleId,
        SaveGameRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (!await users.Players.AnyAsync(p => p.Id == playerId, cancellationToken))
            throw new KeyNotFoundException($"No player '{playerId}'.");

        var game = await users.SavedGames.FindAsync([playerId, puzzleId], cancellationToken);

        // The row's own copy when there is one: it was checked against the puzzle on the first save,
        // and is what keeps a game going once the corpus has let the puzzle go.
        (string givens, string geometryId) = game is not null
            ? (game.Givens, game.GeometryId)
            : await FindPuzzleAsync(puzzleId, cancellationToken) is { GeometryId: { Length: > 0 } shape } found
                ? (found.Givens, shape)
                : throw new KeyNotFoundException($"No puzzle '{puzzleId}'.");

        string values = CheckBoard(givens, request.Values, request.Marks);

        var history = request.History ?? [];

        if (history.Count > MaxHistory)
            throw new ArgumentException($"A game keeps at most {MaxHistory} steps to undo.");

        List<BoardDto> steps = [.. history.Select(step =>
            new BoardDto(CheckBoard(givens, step?.Values, step?.Marks), [.. step!.Marks]))];

        if (request.ElapsedMs < 0)
            throw new ArgumentException("A game cannot have taken less than no time.");

        var now = DateTimeOffset.UtcNow;

        if (game is null)
        {
            game = new SavedGame
            {
                PlayerId = playerId,
                PuzzleId = puzzleId,
                GeometryId = geometryId,
                Givens = givens,
                Values = values,
                StartedAt = now
            };

            users.SavedGames.Add(game);
        }

        string name = (request.Name ?? "").Trim();

        game.Name = name.Length > MaxNameLength ? name[..MaxNameLength] : name;
        game.Values = values;
        game.Marks = [.. request.Marks];
        game.History = JsonSerializer.Serialize(steps, _json);
        game.ElapsedMs = request.ElapsedMs;
        game.HintKeys = CheckHelp(request.HintKeys, "hints");
        game.CheckKeys = CheckHelp(request.CheckKeys, "checks");
        game.MarksFilled = request.MarksFilled;
        game.SavedAt = now;

        await users.SaveChangesAsync(cancellationToken);

        await PruneGamesAsync(playerId, cancellationToken);
    }

    /// <summary>
    /// Throws a game in progress away — discarded from the list, or started again. Nothing there is
    /// not an error: either way there is no game afterwards, which is what was asked for.
    /// </summary>
    public async Task DeleteGameAsync(
        string playerId,
        string puzzleId,
        CancellationToken cancellationToken = default)
    {
        if (await users.SavedGames.FindAsync([playerId, puzzleId], cancellationToken) is not { } game)
            return;

        users.SavedGames.Remove(game);
        await users.SaveChangesAsync(cancellationToken);
    }

    #endregion
    #region Private and protected members

    /// <summary>What a result needs to know about the puzzle it is about.</summary>
    private sealed record PuzzleFacts(
        string PublicId, int CorpusId, string? Label, string PuzzleTypeId, Rating? Rating, string? SourceDifficulty);

    /// <summary>
    /// Results as a client wants them: each with what the corpus says about its puzzle, or with the
    /// copy kept beside the solve when the corpus no longer has it, most recently finished first.
    /// </summary>
    /// <param name="collectionId">Only puzzles in this collection; null for everything.</param>
    /// <param name="names">
    /// The players' names, when the rows are about several people and should say who each is; null
    /// for one player's own history. The collections each puzzle is in come with the names, because
    /// the list that needs one needs the other.
    /// </param>
    private async Task<IReadOnlyList<PlayerResultDto>> DescribeAsync(
        IReadOnlyList<PlayerResult> results,
        string? collectionId,
        IReadOnlyDictionary<string, string>? names,
        CancellationToken cancellationToken)
    {
        if (results.Count == 0)
            return [];

        List<string> publicIds = [.. results.Select(r => r.PuzzleId).Distinct(StringComparer.Ordinal)];

        var puzzles = await PuzzlesByPublicIdAsync(publicIds, collectionId, cancellationToken);

        var geometries = await GeometriesByTypeAsync(cancellationToken);

        // Only for the ones the corpus could not answer for. A career's worth of clue strings is a
        // few hundred kilobytes, and reading it to serve rows that are about to be filled in from
        // the corpus anyway would be paying for the rare case on every listing. A scanned puzzle
        // is the first place to look after the corpus: it is still openable by id, and it is rated.
        // It is in no collection, so a listing narrowed to one leaves it out like any other.
        var scans = collectionId is { Length: > 0 }
            ? []
            : await ScansByPublicIdAsync([.. publicIds.Where(id => !puzzles.ContainsKey(id))], cancellationToken);

        var kept = await KeptPuzzlesAsync(
            [.. publicIds.Where(id => !puzzles.ContainsKey(id) && !scans.ContainsKey(id))], cancellationToken);

        var memberships = names is null
            ? null
            : await CollectionsOfAsync([.. puzzles.Values.Select(p => p.CorpusId)], cancellationToken);

        // Ordered after it is read, not in the query: SQLite cannot ORDER BY a DateTimeOffset, which
        // is the same wall PuzzleSort.Created runs into. In memory is fine here and is not there —
        // a player's results are bounded by how many puzzles they have solved, and `?collection=`
        // is what keeps even that from being a career at a time.
        return
        [
            .. results
                // A collection was named, so a puzzle outside it — or one the store does not have —
                // is not part of the question. Without one, everything the player has done stands.
                .Where(r => collectionId is not { Length: > 0 } || puzzles.ContainsKey(r.PuzzleId))
                .OrderByDescending(r => r.LastSolvedAt)
                .Select(r => puzzles.TryGetValue(r.PuzzleId, out var facts)
                    ? ToDto(
                        r,
                        facts.Label,
                        geometries.GetValueOrDefault(facts.PuzzleTypeId),
                        facts.Rating is { } rating ? PuzzleMapper.ToRating(rating, _catalogueHash) : null,
                        playerName: names?.GetValueOrDefault(r.PlayerId),
                        collectionIds: memberships is null
                            ? null
                            : memberships.GetValueOrDefault(facts.CorpusId) ?? [])
                    : scans.TryGetValue(r.PuzzleId, out var scan)
                    ? ToDto(
                        r,
                        scan.LabelFor(r.PlayerId),
                        scan.Puzzle.GeometryId,
                        ScanLibrary.RatingOf(scan.Puzzle, _catalogueHash),
                        playerName: names?.GetValueOrDefault(r.PlayerId),
                        collectionIds: memberships is null ? null : [])
                    : ToDto(
                        r,
                        kept.GetValueOrDefault(r.PuzzleId)?.Label,
                        kept.GetValueOrDefault(r.PuzzleId)?.GeometryId,
                        rating: null,
                        inStore: false,
                        values: kept.GetValueOrDefault(r.PuzzleId)?.Givens,
                        playerName: names?.GetValueOrDefault(r.PlayerId),
                        collectionIds: memberships is null ? null : []))
        ];
    }

    /// <summary>
    /// The collections each of these corpus puzzles is in, by the puzzle's surrogate key. Batched
    /// like every other lookup here; read from the membership table, which is keyed that way round.
    /// </summary>
    private async Task<Dictionary<int, List<string>>> CollectionsOfAsync(
        IReadOnlyList<int> corpusIds,
        CancellationToken cancellationToken)
    {
        var found = new Dictionary<int, List<string>>(corpusIds.Count);

        for (int start = 0; start < corpusIds.Count; start += _lookupBatch)
        {
            var batch = corpusIds.Skip(start).Take(_lookupBatch).ToList();

            var rows = await corpus.CollectionPuzzles
                .Where(m => batch.Contains(m.PuzzleId))
                .Select(m => new { m.PuzzleId, m.CollectionId })
                .ToListAsync(cancellationToken);

            foreach (var row in rows)
            {
                if (!found.TryGetValue(row.PuzzleId, out var list))
                    found[row.PuzzleId] = list = [];

                list.Add(row.CollectionId);
            }
        }

        return found;
    }

    /// <summary>
    /// A puzzle this store can account for: the corpus's row, or the copy kept beside a solve of it.
    /// </summary>
    /// <param name="CorpusId">The corpus row's surrogate key, or null when only the copy is left.</param>
    /// <param name="GeometryId">The shape, or null for a corpus row of a type this build cannot name.</param>
    /// <param name="Scanned">
    /// Whether it is a puzzle somebody scanned: not in the corpus, and still openable by id and
    /// rated, so a result about it is reported as one about a stored puzzle.
    /// </param>
    /// <param name="Rating">What a scanned puzzle was measured at. A corpus puzzle's is read when wanted.</param>
    private sealed record KnownPuzzle(
        string PublicId, int? CorpusId, string? GeometryId, string Givens, string? Label,
        bool Scanned = false, RatingDto? Rating = null);

    /// <summary>A scanned puzzle with everybody's scan of it, which is where its names are.</summary>
    private sealed record ScanFacts(ScannedPuzzle Puzzle, IReadOnlyList<PlayerScan> Scans)
    {
        /// <summary>
        /// What this player calls it, else what whoever scanned it first does. A scan's name is the
        /// scanner's own, so a list of somebody's solves names their scans the way they named them.
        /// </summary>
        public string? LabelFor(string? playerId) =>
            Scans.FirstOrDefault(s => s.PlayerId == playerId)?.Label
            ?? Scans.FirstOrDefault(s => s.PlayerId == Puzzle.FirstScannedBy)?.Label;
    }

    private static PlayerResultDto ToDto(
        PlayerResult result,
        string? puzzleLabel,
        string? geometryId,
        RatingDto? rating,
        bool inStore = true,
        string? values = null,
        string? playerName = null,
        IReadOnlyList<string>? collectionIds = null) =>
        new(
            PlayerId: result.PlayerId,
            PuzzleId: result.PuzzleId,
            ElapsedMs: result.ElapsedMs,
            HintsUsed: result.HintsUsed,
            FirstSolvedAt: result.FirstSolvedAt,
            LastSolvedAt: result.LastSolvedAt,
            Solves: result.Solves,
            PuzzleLabel: puzzleLabel,
            GeometryId: geometryId,
            Rating: rating,
            InStore: inStore,
            Values: values,
            MarksFilled: result.MarksFilled,
            Checks: result.Checks,
            PlayerName: playerName,
            CollectionIds: collectionIds,
            Collaborative: result.Collaborative);

    private static RestorePointDto ToDto(RestorePoint point) =>
        new(point.PuzzleId, point.Values, point.Marks, point.SavedAt);

    private static SavedGameDto ToDto(SavedGame game) =>
        new(
            game.PuzzleId,
            game.GeometryId,
            game.Name,
            game.Givens,
            game.Values,
            game.Marks,
            JsonSerializer.Deserialize<List<BoardDto>>(game.History, _json) ?? [],
            game.ElapsedMs,
            game.HintKeys,
            game.CheckKeys,
            game.MarksFilled,
            game.StartedAt,
            game.SavedAt);

    /// <summary>
    /// A puzzle by its public id: the corpus's row while it has one, else a puzzle somebody scanned,
    /// else the copy kept beside a solve of it, else null.
    /// </summary>
    private async Task<KnownPuzzle?> FindPuzzleAsync(string publicId, CancellationToken cancellationToken)
    {
        var row = await corpus.Puzzles
            .Where(p => p.PublicId == publicId)
            .Select(p => new { p.Id, p.PuzzleTypeId, p.Givens, p.Label })
            .FirstOrDefaultAsync(cancellationToken);

        if (row is not null)
        {
            return new KnownPuzzle(
                publicId, row.Id, await GeometryOfAsync(row.PuzzleTypeId, cancellationToken),
                row.Givens, row.Label);
        }

        if ((await ScansByPublicIdAsync([publicId], cancellationToken)).GetValueOrDefault(publicId) is { } scan)
        {
            return new KnownPuzzle(
                publicId, null, scan.Puzzle.GeometryId, scan.Puzzle.Givens, scan.LabelFor(null),
                Scanned: true, Rating: ScanLibrary.RatingOf(scan.Puzzle, _catalogueHash));
        }

        var kept = await users.SolvedPuzzles.FindAsync([publicId], cancellationToken);

        return kept is null ? null : new KnownPuzzle(publicId, null, kept.GeometryId, kept.Givens, kept.Label);
    }

    /// <summary>
    /// The scanned puzzles among these public ids, each with everybody's scan of it. Batched like
    /// every other lookup here.
    /// </summary>
    private async Task<Dictionary<string, ScanFacts>> ScansByPublicIdAsync(
        IReadOnlyList<string> publicIds,
        CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, ScanFacts>(StringComparer.Ordinal);

        for (int start = 0; start < publicIds.Count; start += _lookupBatch)
        {
            var batch = publicIds.Skip(start).Take(_lookupBatch).ToList();

            var rows = await users.ScannedPuzzles
                .Where(p => batch.Contains(p.PublicId))
                .Include(p => p.Scans)
                .ToListAsync(cancellationToken);

            foreach (var row in rows)
                found[row.PublicId] = new ScanFacts(row, row.Scans);
        }

        return found;
    }

    /// <summary>
    /// Checks that a board is a board of the puzzle with these clues — the same number of cells,
    /// every clue where the puzzle has it, and one entry of marks per cell — and returns its values
    /// in the stored form.
    /// <para>
    /// A board that fails any of those is not a board of this puzzle, and restoring it would be worse
    /// than having nothing to restore. It is also what bounds a row: a board is exactly as large as
    /// the puzzle it is of.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">It is not.</exception>
    private static string CheckBoard(string givens, string? boardValues, IReadOnlyList<string>? marks)
    {
        string values = ValueStrings.Normalise(boardValues ?? "");

        if (values.Length != givens.Length)
            throw new ArgumentException(
                $"The puzzle has {givens.Length} cells and the board has {values.Length}.");

        for (int cell = 0; cell < givens.Length; cell++)
        {
            if (givens[cell] != ValueStrings.Blank && values[cell] != givens[cell])
                throw new ArgumentException($"The board does not keep the puzzle's clue in cell {cell}.");
        }

        if (marks is null || marks.Count != givens.Length)
            throw new ArgumentException($"A board of this puzzle has {givens.Length} cells of marks.");

        foreach (string? cell in marks)
        {
            if (cell is null || cell.Length > MaxMarksPerCell || cell.Distinct().Count() != cell.Length)
                throw new ArgumentException(
                    $"A cell's marks are at most {MaxMarksPerCell} symbols, each written once.");
        }

        return values;
    }

    /// <summary>
    /// A set of help identities as it is kept: distinct, and within the bounds a game row allows.
    /// </summary>
    /// <param name="what">What they are identities of, for the refusal.</param>
    /// <exception cref="ArgumentException">Too many, or one too long, or one empty.</exception>
    private static List<string> CheckHelp(IReadOnlyList<string>? keys, string what)
    {
        List<string> distinct = [.. (keys ?? []).Distinct(StringComparer.Ordinal)];

        if (distinct.Count > MaxHelpKeys)
            throw new ArgumentException($"A game keeps at most {MaxHelpKeys} distinct {what}.");

        if (distinct.Any(key => string.IsNullOrEmpty(key) || key.Length > MaxHelpKeyLength))
            throw new ArgumentException(
                $"Each of a game's {what} is named in 1 to {MaxHelpKeyLength} characters.");

        return distinct;
    }

    /// <summary>
    /// Lets this player's oldest games go once there are more than <see cref="MaxSavedGames"/>,
    /// oldest by when they were last touched — the one nobody has looked at longest is the one least
    /// likely to be missed.
    /// </summary>
    private async Task PruneGamesAsync(string playerId, CancellationToken cancellationToken)
    {
        var surplus = await users.SavedGames
            .Where(g => g.PlayerId == playerId)
            .OrderByDescending(g => g.SavedAt)
            .Skip(MaxSavedGames)
            .ToListAsync(cancellationToken);

        if (surplus.Count == 0) return;

        users.SavedGames.RemoveRange(surplus);
        await users.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Keeps a copy of a puzzle in this store, so that finishing it is enough to be able to open it
    /// again for good. Tracked rather than saved: the caller's <c>SaveChangesAsync</c> writes it
    /// along with the record it belongs to, or neither is written.
    /// <para>
    /// The first solve wins. A puzzle's identity is its content, so a second copy would be the same
    /// grid — but the label is not part of that identity and can be edited afterwards, and the name
    /// worth keeping is the one it was finished under.
    /// </para>
    /// </summary>
    private void Remember(string publicId, string geometryId, string givens, string? label, DateTimeOffset now)
    {
        if (users.SolvedPuzzles.Local.Any(p => p.PublicId == publicId)) return;
        if (users.SolvedPuzzles.Any(p => p.PublicId == publicId)) return;

        users.SolvedPuzzles.Add(new SolvedPuzzle
        {
            PublicId = publicId,
            GeometryId = geometryId,
            Givens = givens,
            Label = label,
            SavedAt = now
        });
    }

    /// <summary>
    /// Copies this store holds of puzzles it has been asked about, by public id. Batched like the
    /// corpus lookup and for the same reason.
    /// </summary>
    private async Task<Dictionary<string, SolvedPuzzle>> KeptPuzzlesAsync(
        IReadOnlyList<string> publicIds,
        CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, SolvedPuzzle>(publicIds.Count);

        for (int start = 0; start < publicIds.Count; start += _lookupBatch)
        {
            var batch = publicIds.Skip(start).Take(_lookupBatch).ToList();

            var rows = await users.SolvedPuzzles
                .Where(p => batch.Contains(p.PublicId))
                .ToListAsync(cancellationToken);

            foreach (var row in rows)
                found[row.PublicId] = row;
        }

        return found;
    }

    /// <summary>
    /// The puzzles behind a set of results, by public id, with the rating each carries. Ids the
    /// corpus does not have are simply absent from the result, and so is anything the collection
    /// filter excludes.
    /// <para>
    /// The current catalogue's rating when there is one, and the most recent older one when there
    /// is not — the same fallback <c>PuzzleLibrary</c> makes, and for the same reason: a stale
    /// measurement shown as stale beats showing nothing. Without it, re-banding the catalogue takes
    /// the difficulty off every solve in a player's history at once and leaves rows that can only
    /// be told apart by their times, until a re-rating run measured in days catches up.
    /// </para>
    /// </summary>
    private async Task<Dictionary<string, PuzzleFacts>> PuzzlesByPublicIdAsync(
        IReadOnlyList<string> publicIds,
        string? collectionId,
        CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, PuzzleFacts>(publicIds.Count);

        for (int start = 0; start < publicIds.Count; start += _lookupBatch)
        {
            var batch = publicIds.Skip(start).Take(_lookupBatch).ToList();

            var query = corpus.Puzzles.Where(p => batch.Contains(p.PublicId));

            if (collectionId is { Length: > 0 } collection)
                query = query.Where(p => p.Collections.Any(c => c.CollectionId == collection));

            // Ordered by Id rather than by RatedAt: ratings are inserted in the order they are
            // taken, and SQLite will not ORDER BY a DateTimeOffset — the same wall the listing's
            // created sort runs into.
            var rows = await query
                .Select(p => new
                {
                    p.PublicId,
                    p.Id,
                    p.Label,
                    p.PuzzleTypeId,
                    p.SourceDifficulty,
                    Current = p.Ratings.FirstOrDefault(x => x.CatalogueHash == _catalogueHash),
                    Latest = p.Ratings.OrderByDescending(x => x.Id).FirstOrDefault()
                })
                .ToListAsync(cancellationToken);

            foreach (var row in rows)
            {
                found[row.PublicId] = new PuzzleFacts(
                    row.PublicId, row.Id, row.Label, row.PuzzleTypeId, row.Current ?? row.Latest, row.SourceDifficulty);
            }
        }

        return found;
    }

    /// <summary>
    /// What one puzzle is rated: the current catalogue's measurement, or the most recent older one
    /// reported as stale. Same fallback as <see cref="PuzzlesByPublicIdAsync"/>, so a solve says the
    /// same thing about its puzzle whether it was just recorded or read back in a listing.
    /// </summary>
    private async Task<RatingDto?> RatingOfAsync(int puzzleId, CancellationToken cancellationToken)
    {
        var rating = await corpus.Ratings
            .FirstOrDefaultAsync(r => r.PuzzleId == puzzleId && r.CatalogueHash == _catalogueHash,
                                 cancellationToken)
            ?? await corpus.Ratings
                .Where(r => r.PuzzleId == puzzleId)
                .OrderByDescending(r => r.Id)
                .FirstOrDefaultAsync(cancellationToken);

        return rating is null ? null : PuzzleMapper.ToRating(rating, _catalogueHash);
    }

    private Task<string?> GeometryOfAsync(string puzzleTypeId, CancellationToken cancellationToken) =>
        corpus.PuzzleTypes
            .Where(t => t.Id == puzzleTypeId)
            .Select(t => (string?)t.GeometryId)
            .FirstOrDefaultAsync(cancellationToken);

    private async Task<IReadOnlyDictionary<string, string>> GeometriesByTypeAsync(
        CancellationToken cancellationToken) =>
        await corpus.PuzzleTypes.ToDictionaryAsync(t => t.Id, t => t.GeometryId, cancellationToken);

    #endregion
}
