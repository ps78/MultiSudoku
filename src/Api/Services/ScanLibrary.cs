using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Entities;

namespace SudokuLib.Api.Services;

/// <summary>
/// Puzzles read off paper, kept so that they can be played like any other: milestone M2 of
/// docs/ar-plan.md.
/// <para>
/// <b>The server decides, as it does for everything that is kept.</b> The scanner on the phone has
/// already judged the clues proper before it offers to keep them, and none of that is taken on
/// trust: the id is computed here, the solutions are counted here, and the rating is measured here.
/// The client's verdict is a courtesy, not evidence — a misread digit it believes in would otherwise
/// become a stored puzzle with no answer, or with two.
/// </para>
/// <para>
/// Three answers to "keep this", in the order they are looked for:
/// </para>
/// <list type="number">
/// <item><b>The corpus has it.</b> Nothing is copied; the answer is the library's puzzle, its id,
/// name and difficulty, and the player opens the real one.</item>
/// <item><b>Somebody has scanned it before.</b> This player gets their own <see cref="PlayerScan"/>
/// and the first scanner keeps the credit.</item>
/// <item><b>It is new.</b> Exactly one solution, or it is refused; then a full human solve rates it,
/// counted before rated and never the other way round — the rule the builder's Check keeps.</item>
/// </list>
/// <para>
/// In the user store rather than the corpus, because the corpus is replaced on the Pi by every
/// <c>./pi.sh push-db</c> and a scan cannot be made again. See <see cref="ScannedPuzzle"/>.
/// </para>
/// </summary>
public class ScanLibrary(
    PuzzleDbContext corpus,
    UserDbContext users,
    PuzzleService puzzles,
    SolverPool solvers,
    PuzzleLibrary library,
    TimeProvider? clock = null)
{
    #region Fields

    /// <summary>
    /// The shapes a scan may be of. The reader is built for a standard 9x9 and says so (the plan's
    /// fifth principle), and this is the server saying it too: a figure the reader cannot produce is
    /// a request no honest client sends, and a 5-cross is seconds of a shared Pi to rate.
    /// </summary>
    public static readonly IReadOnlySet<string> Shapes = new HashSet<string>(StringComparer.Ordinal)
    {
        "standard-9x9"
    };

    /// <summary>
    /// How many new puzzles one player may add in a day. Each one spends a solution count and a
    /// human solve, and the store is now something a player can grow; a scan of a page somebody
    /// else has already kept, or of a library puzzle, adds nothing and is not counted.
    /// </summary>
    public const int MaxNewPerDay = 50;

    /// <summary>Longest name a player may give a scan, matching the column.</summary>
    public const int MaxLabelLength = 128;

    private readonly string _catalogueHash = TechniqueMapper.CatalogueHash();

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Keeps a puzzle a player has scanned — or says which puzzle it already is.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such player.</exception>
    /// <exception cref="ArgumentException">
    /// A shape that cannot be scanned, clues that do not fit it, a board with no empty cell, or clues
    /// that do not have exactly one solution.
    /// </exception>
    /// <exception cref="InvalidOperationException">This player has added <see cref="MaxNewPerDay"/> today.</exception>
    public async Task<ScanResultDto> KeepAsync(
        string playerId,
        ScanRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (!await users.Players.AnyAsync(p => p.Id == playerId, cancellationToken))
            throw new KeyNotFoundException($"No player '{playerId}'.");

        // null when the body left it out, whatever the contract says
        string geometryId = request.GeometryId ?? "";

        if (!Shapes.Contains(geometryId))
            throw new ArgumentException(
                $"Only a {string.Join(" or ", Shapes)} can be scanned so far, not '{geometryId}'.");

        string? label = Label(request.Label);

        // Built through the path every puzzle takes, so clues that do not fit the shape are refused
        // here, and what is hashed is what the engine made of them rather than what arrived.
        var sudoku = puzzles.Create(geometryId, request.Values, "Scanned");
        string givens = sudoku.AsString(PuzzleMapper.BlankChar);

        // A solution from the back of the book is worth checking and not worth storing as a puzzle
        // with every cell given.
        if (!givens.Contains(ValueStrings.Blank))
            throw new ArgumentException("A board with every cell filled in is a solution, not a puzzle to keep.");

        string publicId = await PublicIdOfAsync(geometryId, givens, cancellationToken);

        // 1. Already in the library: say which puzzle it is, and copy nothing.
        if (await library.FindAsync(publicId, cancellationToken) is { } stored)
        {
            return new ScanResultDto(
                publicId, geometryId, "library", stored.Label ?? stored.Name, stored.Rating,
                FirstScannedBy: null);
        }

        var now = _clock.GetUtcNow();
        var kept = await users.ScannedPuzzles.FindAsync([publicId], cancellationToken);
        string outcome;

        if (kept is not null)
        {
            // 2. Scanned before, by somebody. This player's row, and the credit stays where it is.
            var mine = await users.PlayerScans.FindAsync([playerId, publicId], cancellationToken);

            if (mine is null)
            {
                users.PlayerScans.Add(new PlayerScan
                {
                    PlayerId = playerId, PuzzleId = publicId, Label = label, ScannedAt = now
                });
                outcome = "shared";
            }
            else
            {
                // Scanning the same page again names it, if it had no name, and changes nothing else.
                if (mine.Label is null && label is not null)
                    mine.Label = label;
                outcome = "again";
            }

            Remeasure(kept);
        }
        else
        {
            // 3. New. Counted against the day before anything is solved, since the solve is the cost.
            var since = now.AddDays(-1);

            if (await users.ScannedPuzzles.CountAsync(
                    p => p.FirstScannedBy == playerId && p.CreatedAt > since, cancellationToken) >= MaxNewPerDay)
            {
                throw new InvalidOperationException(
                    $"That is {MaxNewPerDay} new puzzles kept today, which is as many as a day allows. " +
                    "It can still be played, just not kept until tomorrow.");
            }

            string solution = SolveOnce(geometryId, givens);

            kept = new ScannedPuzzle
            {
                PublicId = publicId,
                GeometryId = geometryId,
                Givens = givens,
                Solution = solution,
                FirstScannedBy = playerId,
                CreatedAt = now
            };

            kept.WriteRating(Measure(kept));

            users.ScannedPuzzles.Add(kept);
            users.PlayerScans.Add(new PlayerScan
            {
                PlayerId = playerId, PuzzleId = publicId, Label = label, ScannedAt = now
            });
            outcome = "kept";
        }

        await users.SaveChangesAsync(cancellationToken);

        string? ownLabel = (await users.PlayerScans.FindAsync([playerId, publicId], cancellationToken))?.Label;

        return new ScanResultDto(
            publicId, kept.GeometryId, outcome, ownLabel, RatingOf(kept),
            await NameOfAsync(kept.FirstScannedBy, cancellationToken));
    }

    /// <summary>
    /// The scanned puzzles a player's circle has kept — their own and their friends' — one row per
    /// puzzle, most recently scanned first.
    /// <para>
    /// Who sees a scan is who sees a solve: the scanner and their friends. A puzzle is the thing two
    /// friends race on, and a newspaper's Saturday puzzle both of them scanned is exactly the head to
    /// head the per-puzzle leaderboard is for.
    /// </para>
    /// </summary>
    /// <param name="circle">The reader and their friends, as <see cref="FriendLibrary.CircleOfAsync"/> works it out.</param>
    public async Task<IReadOnlyList<ScannedPuzzleDto>> GetScansAsync(
        string playerId,
        IReadOnlySet<string> circle,
        CancellationToken cancellationToken = default)
    {
        var ids = circle.ToList();

        var scans = await users.PlayerScans
            .Where(s => ids.Contains(s.PlayerId))
            .Include(s => s.Puzzle)
            .ToListAsync(cancellationToken);

        if (scans.Count == 0)
            return [];

        // the circle, and whoever is credited with a puzzle in it, who may be from outside it
        List<string> named = [.. ids.Concat(scans.Select(s => s.Puzzle!.FirstScannedBy)).Distinct()];

        var names = await users.Players
            .Where(p => named.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        bool remeasured = false;
        foreach (var puzzle in scans.Select(s => s.Puzzle!).Distinct())
            remeasured |= Remeasure(puzzle);

        if (remeasured)
            await users.SaveChangesAsync(cancellationToken);

        // Grouped in memory, after the instants are read: one player's circle has scanned dozens.
        return
        [
            .. scans
                .GroupBy(s => s.PuzzleId, StringComparer.Ordinal)
                .Select(group =>
                {
                    var own = group.FirstOrDefault(s => s.PlayerId == playerId);
                    var earliest = group.OrderBy(s => s.ScannedAt).ToList();
                    var puzzle = group.First().Puzzle!;

                    return new ScannedPuzzleDto(
                        PuzzleId: puzzle.PublicId,
                        GeometryId: puzzle.GeometryId,
                        Givens: puzzle.Givens,
                        Label: own is not null ? own.Label : earliest.Select(s => s.Label).FirstOrDefault(l => l is not null),
                        Rating: RatingOf(puzzle),
                        Mine: own is not null,
                        ScannedAt: (own ?? earliest[0]).ScannedAt,
                        ScannedBy: [.. earliest
                            .OrderByDescending(s => s.PlayerId == playerId)
                            .Select(s => names.GetValueOrDefault(s.PlayerId) ?? s.PlayerId)],
                        FirstScannedBy: names.GetValueOrDefault(puzzle.FirstScannedBy));
                })
                .OrderByDescending(row => row.ScannedAt)
        ];
    }

    /// <summary>
    /// Names a scan in this player's own list, or clears the name with a blank.
    /// </summary>
    /// <exception cref="KeyNotFoundException">This player has not scanned that puzzle.</exception>
    /// <exception cref="ArgumentException">The name is too long.</exception>
    public async Task SetLabelAsync(
        string playerId,
        string puzzleId,
        ScanLabelRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var scan = await users.PlayerScans.FindAsync([playerId, puzzleId], cancellationToken)
            ?? throw new KeyNotFoundException($"'{playerId}' has not scanned a puzzle '{puzzleId}'.");

        scan.Label = Label(request.Label);

        await users.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Takes a puzzle out of this player's Scanned list, and with it their game in progress on it and
    /// their restore point — and the puzzle itself, once nobody else has a use for it.
    /// <para>
    /// The game and the restore point go because they would be left naming a puzzle the player has
    /// just said they do not want: the list of games in progress would go on offering it, and
    /// finishing it could no longer be recorded once the puzzle had gone. A solve already recorded
    /// stays, as every record does — the grid was copied beside it when it was filed
    /// (<see cref="SolvedPuzzle"/>), which is what a deleted library puzzle relies on too.
    /// </para>
    /// <para>
    /// The <see cref="ScannedPuzzle"/> row is shared, so it goes only when no other player lists it
    /// and nobody else has a game of it going, alone or together; otherwise it stays for them, the
    /// first scanner's credit with it. One player's delete is never another's loss.
    /// </para>
    /// <para>
    /// A puzzle deleted the day it was kept no longer counts towards <see cref="MaxNewPerDay"/>,
    /// which is a cap on what the store holds; the rate limit on keeping still bounds the solves.
    /// </para>
    /// </summary>
    /// <returns>Whether the puzzle itself went, rather than only this player's hold on it.</returns>
    /// <exception cref="KeyNotFoundException">This player has not scanned that puzzle.</exception>
    public async Task<bool> DeleteAsync(
        string playerId,
        string puzzleId,
        CancellationToken cancellationToken = default)
    {
        var scan = await users.PlayerScans.FindAsync([playerId, puzzleId], cancellationToken)
            ?? throw new KeyNotFoundException($"'{playerId}' has not scanned a puzzle '{puzzleId}'.");

        users.PlayerScans.Remove(scan);

        if (await users.SavedGames.FindAsync([playerId, puzzleId], cancellationToken) is { } game)
            users.SavedGames.Remove(game);

        if (await users.RestorePoints.FindAsync([playerId, puzzleId], cancellationToken) is { } point)
            users.RestorePoints.Remove(point);

        bool wanted =
            await users.PlayerScans.AnyAsync(s => s.PuzzleId == puzzleId && s.PlayerId != playerId, cancellationToken) ||
            await users.SavedGames.AnyAsync(g => g.PuzzleId == puzzleId && g.PlayerId != playerId, cancellationToken) ||
            await users.CoopGames.AnyAsync(g => g.PuzzleId == puzzleId, cancellationToken);

        if (!wanted && await users.ScannedPuzzles.FindAsync([puzzleId], cancellationToken) is { } puzzle)
            users.ScannedPuzzles.Remove(puzzle);

        await users.SaveChangesAsync(cancellationToken);

        return !wanted;
    }

    /// <summary>
    /// A scanned puzzle as <c>GET /puzzles/{id}</c> serves one, or null when nobody has scanned a
    /// puzzle with that id.
    /// <para>
    /// Called when the corpus has no such id, which is what makes a scan a puzzle like any other:
    /// opened by id, saved, resumed on another device, recorded and put on the leaderboard by the
    /// same paths that already cope with a puzzle the corpus does not have.
    /// </para>
    /// </summary>
    /// <param name="playerId">Who is asking, whose own name for it is the one it is called; null for nobody.</param>
    public async Task<PuzzleDto?> FindAsync(
        string publicId,
        string? playerId,
        CancellationToken cancellationToken = default)
    {
        var kept = await users.ScannedPuzzles.FindAsync([publicId], cancellationToken);

        if (kept is null)
            return null;

        if (Remeasure(kept))
            await users.SaveChangesAsync(cancellationToken);

        var scans = await users.PlayerScans
            .Where(s => s.PuzzleId == publicId)
            .ToListAsync(cancellationToken);

        string? label = scans.FirstOrDefault(s => s.PlayerId == playerId)?.Label
            ?? scans.FirstOrDefault(s => s.PlayerId == kept.FirstScannedBy)?.Label;

        var sudoku = puzzles.Create(kept.GeometryId, kept.Givens, "Scanned");

        return PuzzleMapper.ToDto(sudoku, kept.GeometryId) with
        {
            Rating = kept.ReadRating() is { } rating ? PuzzleMapper.ToRating(rating, _catalogueHash, detailed: true) : null,
            Label = label,
            CreatedAt = kept.CreatedAt,
            Id = kept.PublicId
        };
    }

    /// <summary>
    /// What a stored measurement reads as on the wire, or null when there is none.
    /// </summary>
    public static RatingDto? RatingOf(ScannedPuzzle puzzle, string catalogueHash) =>
        puzzle.ReadRating() is { } rating ? PuzzleMapper.ToRating(rating, catalogueHash) : null;

    #endregion
    #region Private and protected members

    private RatingDto? RatingOf(ScannedPuzzle puzzle) => RatingOf(puzzle, _catalogueHash);

    /// <summary>
    /// The id the corpus would give these clues on this shape: the content hash of a puzzle of the
    /// type built on it. The same computation, so that a page later imported into the library is
    /// recognised as the scan it already is — and a scan of a library page is recognised now.
    /// </summary>
    private async Task<string> PublicIdOfAsync(string geometryId, string givens, CancellationToken cancellationToken)
    {
        var type = await new PuzzleWriter(corpus).FindTypeForGeometryAsync(geometryId, cancellationToken)
            ?? throw new KeyNotFoundException($"The catalogue has no puzzle type built on geometry '{geometryId}'.");

        return PuzzleContentHash.PublicIdFor(PuzzleContentHash.Compute(type.Id, givens, null, []));
    }

    /// <summary>
    /// The one solution, or a refusal saying how many there are instead. Counted by
    /// <see cref="SimpleMultiSolver.CountSolutions"/>, never by a two-solution brute-force search: see
    /// AGENTS.md on proving there is no second solution.
    /// </summary>
    /// <exception cref="ArgumentException">None, or more than one.</exception>
    private string SolveOnce(string geometryId, string givens)
    {
        var sudoku = puzzles.Create(geometryId, givens, "count");

        using var lease = solvers.Rent(geometryId);

        return lease.Solver.CountSolutions(sudoku) switch
        {
            1 => sudoku.AsString(PuzzleMapper.BlankChar),
            0 => throw new ArgumentException(
                "These clues have no solution, so they are not a puzzle to keep. A misread digit is the usual reason."),
            _ => throw new ArgumentException(
                "These clues have more than one solution, so they are not a puzzle to keep. A clue missed or misread is the usual reason.")
        };
    }

    /// <summary>
    /// A full human solve of a puzzle known to be proper, as a rating. The uniqueness techniques are
    /// allowed because the count has already said there is one answer.
    /// </summary>
    private Rating Measure(ScannedPuzzle puzzle)
    {
        var sudoku = puzzles.Create(puzzle.GeometryId, puzzle.Givens, "rate");
        var strategy = new HumanStrategy(SolverStrategyLevel.Expert, includeBacktracking: true, assumeUnique: true);

        var watch = Stopwatch.StartNew();
        sudoku.Apply(strategy);

        return PuzzleAnalyser.ToRating(0, strategy, sudoku.SolutionState, watch.Elapsed.TotalMilliseconds, _catalogueHash);
    }

    /// <summary>
    /// Measures a puzzle again when its rating came from another catalogue or another definition of
    /// the metrics, as <c>RatingRunner</c> does for the corpus — which never walks this store. Cheap
    /// for a 9x9, and there are only as many as people have bothered to photograph.
    /// </summary>
    /// <returns>Whether it was measured, so that the caller knows to save.</returns>
    private bool Remeasure(ScannedPuzzle puzzle)
    {
        var rating = puzzle.ReadRating();

        if (rating is not null && rating.CatalogueHash == _catalogueHash &&
            rating.MetricsVersion == Rating.CurrentMetricsVersion)
        {
            return false;
        }

        puzzle.WriteRating(Measure(puzzle));
        return true;
    }

    private async Task<string?> NameOfAsync(string playerId, CancellationToken cancellationToken) =>
        await users.Players
            .Where(p => p.Id == playerId)
            .Select(p => p.Name)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>A label as it is kept: trimmed, and null for a blank.</summary>
    /// <exception cref="ArgumentException">Too long.</exception>
    private static string? Label(string? label)
    {
        string trimmed = (label ?? "").Trim();

        if (trimmed.Length > MaxLabelLength)
            throw new ArgumentException($"A name may be at most {MaxLabelLength} characters.");

        return trimmed.Length == 0 ? null : trimmed;
    }

    #endregion
}
