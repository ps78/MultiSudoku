using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Entities;
using SudokuLib.Data.Repositories;

namespace SudokuLib.Api.Services;

/// <summary>
/// The stored puzzles: what collections exist, what is in them, and one puzzle by its id.
/// <para>
/// This used to read <c>Resources</c> directly, with a folder for a collection, a file name for an
/// identity and an array index for a puzzle id. It is a repository over the database now, which is
/// what makes the questions in <see cref="PuzzleFilterDto"/> askable at all — "a hard 9x9 I have not
/// seen" is not a question a directory can answer.
/// </para>
/// <para>
/// The engine is not behind this. A puzzle comes out of the database as a value string and is handed
/// to the same <see cref="GeometryCatalog"/> and <c>MultiSudoku</c> as before; nothing about solving
/// moved.
/// </para>
/// </summary>
public class PuzzleLibrary(PuzzleDbContext context, GeometryCatalog catalog)
{
    #region Fields

    /// <summary>
    /// The label a puzzle gets when the human solver could not finish it, and the value
    /// <see cref="PuzzleFilterDto.Difficulty"/> takes to ask for those.
    /// </summary>
    public const string MachineDifficulty = "machine";

    private readonly PuzzleRepository _repository = new(context);

    /// <summary>
    /// The catalogue every rating in this instance's answers is judged against. Computed once
    /// because it hashes the whole technique catalogue, and a listing asks per puzzle.
    /// </summary>
    private readonly string _catalogueHash = TechniqueMapper.CatalogueHash();

    /// <summary>Geometry per puzzle type, read once per instance. The table has seven rows.</summary>
    private Dictionary<string, string>? _geometryByType;

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Every collection with how many puzzles it holds, in catalogue order.
    /// </summary>
    public async Task<IReadOnlyList<CollectionDto>> GetCollectionsAsync(CancellationToken cancellationToken = default) =>
        await context.Collections
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .Select(c => new CollectionDto(c.Id, c.Name, c.Description, c.Puzzles.Count, c.Editable))
            .ToListAsync(cancellationToken);

    /// <summary>
    /// The distinct names given to a collection's puzzles, with what is available under each.
    /// <para>
    /// The question a dated series is browsed by. A client offering "the daily challenge of a day
    /// you pick, at a difficulty you pick" needs to know which days exist and what each day holds
    /// <i>before</i> it offers either, or it offers days with nothing behind them and difficulties
    /// that answer 204. Both halves come back together because they are one question asked once per
    /// screen.
    /// </para>
    /// <para>
    /// Ordered by label, earliest first, with the unnamed puzzles last as a single group — the same
    /// order and the same treatment a listing gives them. A collection nobody has named anything in
    /// therefore comes back as exactly one row, which is what the shapeless collections are.
    /// </para>
    /// <para>
    /// Two queries rather than one: the counts group the membership rows, and the difficulties are
    /// a distinct over the ratings joined to them. Both are grouped in the database, so the cost is
    /// a scan of the collection and not a row per puzzle crossing the wire — but it <i>is</i> a
    /// scan, and on the three-million-row corpus that is seconds. This is meant for a series, which
    /// is hundreds.
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<CollectionLabelDto>> GetLabelsAsync(
        string collectionId,
        CancellationToken cancellationToken = default)
    {
        var counts = await context.CollectionPuzzles
            .Where(cp => cp.CollectionId == collectionId)
            .GroupBy(cp => cp.Puzzle!.Label)
            .Select(g => new { Label = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        // Distinct in the database, so this is at most one row per label per level rather than one
        // per puzzle. SelectMany over the filtered ratings is an inner join: a puzzle with no
        // current rating contributes no difficulty, which is exactly what the filter would do with
        // it.
        var levels = await context.CollectionPuzzles
            .Where(cp => cp.CollectionId == collectionId)
            .SelectMany(
                cp => cp.Puzzle!.Ratings.Where(r => r.CatalogueHash == _catalogueHash),
                (cp, rating) => new { cp.Puzzle!.Label, rating.Level, rating.Solved })
            .Distinct()
            .ToListAsync(cancellationToken);

        var difficulties = levels
            .GroupBy(row => row.Label)
            .ToDictionary(
                g => g.Key ?? "",
                // A solve that did not finish is 'machine' whatever level the deductions it managed
                // were filed at, which is the same translation ToQuery does in the other direction.
                g => g.Select(row => row.Solved ? row.Level.ToString().ToLowerInvariant() : MachineDifficulty)
                      .Distinct()
                      .OrderBy(DifficultyOrder)
                      .ToList());

        return
        [
            .. counts
                .OrderBy(row => row.Label is null)
                .ThenBy(row => row.Label, StringComparer.Ordinal)
                .Select(row => new CollectionLabelDto(
                    Label: row.Label,
                    Count: row.Count,
                    Difficulties: difficulties.TryGetValue(row.Label ?? "", out var found)
                        ? found
                        : []))
        ];
    }

    /// <summary>
    /// One page of puzzles, with the rating each carries from the current technique catalogue.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The filter names a difficulty this build does not know, or a total-score range nothing can
    /// be inside.
    /// </exception>
    public async Task<PuzzlePageDto> ListAsync(
        PuzzleFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        var query = ToQuery(filter);

        int total = await _repository.CountAsync(query, cancellationToken);
        var puzzles = await _repository.ListAsync(query, cancellationToken);
        var geometries = await GeometriesByTypeAsync(cancellationToken);

        return new PuzzlePageDto(
            Puzzles: [.. puzzles.Select(p => ToSummary(p, geometries))],
            Total: total,
            Page: Math.Max(1, filter.Page),
            PageSize: query.Take);
    }

    /// <summary>
    /// One puzzle with its candidates, or null when there is no such puzzle.
    /// </summary>
    public async Task<PuzzleDto?> FindAsync(string publicId, CancellationToken cancellationToken = default)
    {
        var puzzle = await _repository.FindAsync(publicId, cancellationToken);

        return puzzle is null ? null : await ToPuzzleAsync(puzzle, cancellationToken);
    }

    /// <summary>
    /// One puzzle drawn at random from those matching a filter, or null when nothing matches.
    /// </summary>
    public async Task<PuzzleDto?> RandomAsync(
        PuzzleFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        var puzzle = await _repository.RandomAsync(ToQuery(filter), cancellationToken);

        return puzzle is null ? null : await ToPuzzleAsync(puzzle, cancellationToken);
    }

    /// <summary>
    /// The puzzles of a collection as raw clue strings, for offline batch work that wants a whole
    /// corpus rather than a page of it.
    /// </summary>
    /// <param name="limit">Maximum to return; -1 for all of them.</param>
    public async Task<IReadOnlyList<PuzzleValuesDto>> GetValuesAsync(
        string collectionId,
        int limit = -1,
        CancellationToken cancellationToken = default)
    {
        var query = new PuzzleQuery
        {
            CollectionId = collectionId,
            Take = limit < 0 ? int.MaxValue : limit
        };

        var puzzles = await _repository.ListAsync(query, cancellationToken);
        var geometries = await GeometriesByTypeAsync(cancellationToken);

        return [.. puzzles.Select(p => new PuzzleValuesDto(
            Id: p.PublicId,
            GeometryId: GeometryIdOf(p.PuzzleTypeId, geometries),
            Values: p.Givens))];
    }

    /// <summary>
    /// Turns a filter into a repository query, translating the difficulty vocabulary the api speaks
    /// into the two columns that carry it.
    /// <para>
    /// Public because it is where the vocabulary and the refusals live, and a second caller has
    /// turned up that acts on a whole match set rather than reading a page of it:
    /// <see cref="LabelEditor"/>, which has to mean the same thing by <c>difficulty=expert</c> as
    /// the listing beside it does. Translating a filter twice is how the two would drift apart.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The difficulty is not a level this build knows, the sort is not a key it can order by, the
    /// total-score range is empty, or a cost — as a bound or as an ordering — is asked for
    /// alongside <c>machine</c>, which has no solve to have cost anything.
    /// </exception>
    public PuzzleQuery ToQuery(PuzzleFilterDto filter)
    {
        int pageSize = Math.Clamp(filter.PageSize, 1, 500);
        int page = Math.Max(1, filter.Page);
        var sort = ParseSort(filter.Sort);

        var query = new PuzzleQuery
        {
            CollectionId = filter.CollectionId,
            PuzzleTypeId = filter.PuzzleTypeId,
            GeometryId = filter.GeometryId,
            Labelled = filter.Labelled,
            Label = filter.Label,
            ExcludePublicIds = filter.ExcludePuzzleIds,
            Sort = sort,
            Descending = filter.Descending,
            Skip = (page - 1) * pageSize,
            Take = pageSize
        };

        if (filter.MinTotalScore is { } min && filter.MaxTotalScore is { } max && min > max)
            throw new ArgumentException(
                $"A total score cannot be both at least {min} and at most {max}. " +
                "Give the lower bound first, or leave one of them out.");

        var techniques = ToRequirement(filter);

        bool wantsScore = filter.MinTotalScore is not null || filter.MaxTotalScore is not null;
        bool wantsMachine = string.Equals(
            filter.Difficulty, MachineDifficulty, StringComparison.OrdinalIgnoreCase);

        // Asking a cost of these is asking what a solve that never happened was worth, whether the
        // question is a bound or an ordering.
        if (wantsMachine && (wantsScore || SortsByCost(sort)))
            throw new ArgumentException(
                $"A cost and '{MachineDifficulty}' cannot be asked for together. A cost is what a " +
                "solve was worth, and these are the puzzles no solve got through — what is stored " +
                "against one of them is the cost of the deductions it managed before it stopped, " +
                "which says how far the catalogue got rather than how hard the puzzle is. Order " +
                $"them by {nameof(PuzzleSort.CellsLeft).ToLowerInvariant()} instead.");

        // Nothing about a rating was asked, so the catalogue hash is not needed and the repository
        // is free to page off an index. Label and Created join Id here: all three are columns on
        // the puzzle, so ordering by one reaches every puzzle rather than only the measured ones.
        if (string.IsNullOrEmpty(filter.Difficulty) && !wantsScore && techniques is null && !SortsByRating(sort))
            return query;

        // Every question about a rating is about the current catalogue: one measured against an
        // older catalogue is evidence about an older engine, and quietly counting it would be the
        // file name problem all over again. That holds for a score as much as for a level — the
        // scale a technique is scored on is part of what a catalogue decides.
        query = query with
        {
            CatalogueHash = _catalogueHash,
            MinTotalScore = filter.MinTotalScore,
            MaxTotalScore = filter.MaxTotalScore,
            Techniques = techniques
        };

        // A cost is a question about what a solve was worth, so it only reaches the puzzles that
        // had one — as a bound or as an ordering, because it is the same question either way.
        // Without this, the store's hardest puzzles answer it: a solve that stopped after one
        // contradiction chain is filed at 500, below two hundred puzzles that really did cost that
        // much, and one that stopped two cells from the end is filed above all of them.
        // A technique list is a fact about a solve that finished, for the same reason a cost is: on
        // one that stopped, the list is what the solver managed before giving up, and "these were
        // enough" is exactly what it does not say.
        if (wantsScore || techniques is not null || SortsByCost(sort))
            query = query with { Solved = true };

        if (string.IsNullOrEmpty(filter.Difficulty))
            return query;

        if (wantsMachine)
            return query with { Solved = false };

        if (!Enum.TryParse<SolverStrategyLevel>(filter.Difficulty, ignoreCase: true, out var level))
            throw new ArgumentException(
                $"'{filter.Difficulty}' is not a difficulty. Use one of " +
                $"{string.Join(", ", Enum.GetNames<SolverStrategyLevel>().Select(n => n.ToLowerInvariant()))}, " +
                $"or '{MachineDifficulty}'.");

        // the level is the one the label is written from — the harder of the techniques the solve
        // needed and the effort it took — so asking for "hard" gets what is shown as hard. The '+'
        // in a label is about backtracking, not about level, so asking for "expert" gets expert+ too
        return query with { Level = level, Solved = true };
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// The technique test a filter asks for, or null when it asks none.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// A slug names no technique in this build, or techniques were asked for without saying which
    /// are being learnt — which would ask for a puzzle needing nothing in particular.
    /// </exception>
    private static TechniqueRequirement? ToRequirement(PuzzleFilterDto filter)
    {
        bool hasLearning = filter.LearningSlugs is { Count: > 0 };
        bool hasKnown = filter.KnownSlugs is { Count: > 0 };

        if (!hasLearning)
        {
            // Known without learning is not a narrower question, it is a different one — "a puzzle
            // I could already solve" — and answering it as though it were would hand back puzzles
            // with nothing to learn in them.
            if (hasKnown)
                throw new ArgumentException(
                    "Techniques to learn have to be named alongside the ones already known. " +
                    "Without them there is no technique the puzzle has to contain.");

            return null;
        }

        long learning = MaskOf(filter.LearningSlugs!);
        long known = hasKnown ? MaskOf(filter.KnownSlugs!) : 0;

        // What is being learnt is allowed as well as required: a solve that used it would otherwise
        // fail its own test.
        return new TechniqueRequirement(learning, learning | known);
    }

    /// <exception cref="ArgumentException">A slug names no technique in this build.</exception>
    private static long MaskOf(IReadOnlyCollection<string> slugs)
    {
        if (TechniqueBits.TryMaskOf(slugs, out long mask))
            return mask;

        string unknown = string.Join(", ", slugs.Where(s => !TechniqueBits.TryIndexOf(s, out _)));
        throw new ArgumentException(
            $"No technique here is called '{unknown}'. Ask /api/techniques what there is.");
    }

    /// <summary>
    /// The key a listing is ordered by, from the word a client sent.
    /// <para>
    /// By label, then insertion order, when nothing was asked for. A label is what a person called
    /// the puzzle, so it is the order they put things in; the unlabelled fall to the end in
    /// insertion order, which is what the default used to be for all of them.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">Not a key this build can order by.</exception>
    private static PuzzleSort ParseSort(string? sort)
    {
        if (string.IsNullOrWhiteSpace(sort))
            return PuzzleSort.Label;

        if (Enum.TryParse<PuzzleSort>(sort, ignoreCase: true, out var parsed))
            return parsed;

        throw new ArgumentException(
            $"'{sort}' is not something a listing can be ordered by. Use one of " +
            $"{string.Join(", ", Enum.GetNames<PuzzleSort>().Select(Camel))}.");
    }

    /// <summary>
    /// Where a difficulty word sits on the scale, so a list of them reads easiest first.
    /// <para>
    /// The enum's own order, with <c>machine</c> after the lot of it: it is not a level — it is
    /// what a puzzle is called when no solve got through — but it is the hardest thing on offer and
    /// belongs at that end rather than sorted alphabetically into the middle.
    /// </para>
    /// </summary>
    private static int DifficultyOrder(string difficulty) =>
        Enum.TryParse<SolverStrategyLevel>(difficulty, ignoreCase: true, out var level)
            ? (int)level
            : int.MaxValue;

    /// <summary>
    /// Whether this key asks what a solve was worth, as opposed to what became of it.
    /// <para>
    /// <c>CellsLeft</c> is deliberately not one: it is the measure of a solve that stopped, and the
    /// whole reason it exists is that the costs cannot order those. <c>Difficulty</c> is one,
    /// because it breaks ties on the total — so it asks a cost of every row it orders.
    /// </para>
    /// </summary>
    private static bool SortsByCost(PuzzleSort sort) =>
        sort is PuzzleSort.TotalScore or PuzzleSort.MaxScore or PuzzleSort.Deductions
             or PuzzleSort.Difficulty;

    /// <summary>
    /// Whether this key is read off a rating, which is what decides whether the listing narrows to
    /// the puzzles that have one.
    /// </summary>
    private static bool SortsByRating(PuzzleSort sort) =>
        SortsByCost(sort) || sort is PuzzleSort.CellsLeft;

    /// <summary>An enum name as the wire spells it: <c>cellsLeft</c> rather than <c>CellsLeft</c>.</summary>
    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    private async Task<PuzzleDto> ToPuzzleAsync(Puzzle puzzle, CancellationToken cancellationToken)
    {
        var geometries = await GeometriesByTypeAsync(cancellationToken);
        string geometryId = GeometryIdOf(puzzle.PuzzleTypeId, geometries);

        var sudoku = new MultiSudoku(
            catalog.GetProxy(geometryId),
            catalog.GetSymbols(geometryId),
            puzzle.Givens,
            puzzle.Name ?? puzzle.PublicId);

        // A stored puzzle carries what was measured of it; one built from a value string has no
        // identity to have been rated under. Asked for by id, it carries the whole measurement —
        // opening a puzzle in the builder is exactly when someone wants to see what it cost, and
        // making them re-run the solve to find out is asking the machine to rediscover a fact it
        // wrote down.
        return PuzzleMapper.ToDto(sudoku, geometryId) with
        {
            Rating = ToRatingDto(puzzle, detailed: true),
            SourceDifficulty = puzzle.SourceDifficulty,
            Label = puzzle.Label,
            CreatedAt = puzzle.CreatedAt,
            Id = puzzle.PublicId
        };
    }

    /// <summary>
    /// The rating to show for a puzzle: the current one if there is one, otherwise the most recent
    /// stale one, reported as stale. Showing an out-of-date measurement honestly beats showing
    /// nothing, and beats showing it as though it were current — which is what a file name did.
    /// </summary>
    private RatingDto? ToRatingDto(Puzzle puzzle, bool detailed = false)
    {
        var rating = puzzle.Ratings.FirstOrDefault(r => r.CatalogueHash == _catalogueHash)
                     ?? puzzle.Ratings.OrderByDescending(r => r.RatedAt).FirstOrDefault();

        return rating is null ? null : PuzzleMapper.ToRating(rating, _catalogueHash, detailed);
    }

    private PuzzleSummaryDto ToSummary(Puzzle puzzle, IReadOnlyDictionary<string, string> geometries) =>
        new PuzzleSummaryDto(
            Id: puzzle.PublicId,
            Name: puzzle.Name,
            PuzzleTypeId: puzzle.PuzzleTypeId,
            GeometryId: GeometryIdOf(puzzle.PuzzleTypeId, geometries),
            GivenCount: puzzle.GivenCount,
            SourceDifficulty: puzzle.SourceDifficulty,
            Rating: ToRatingDto(puzzle),
            Label: puzzle.Label,
            CreatedAt: puzzle.CreatedAt);

    private async Task<IReadOnlyDictionary<string, string>> GeometriesByTypeAsync(CancellationToken cancellationToken) =>
        _geometryByType ??= await context.PuzzleTypes
            .ToDictionaryAsync(t => t.Id, t => t.GeometryId, cancellationToken);

    /// <exception cref="KeyNotFoundException">
    /// The puzzle names a type that is not in the database. A foreign key makes that impossible
    /// through the api, so it means the row was written round the side.
    /// </exception>
    private static string GeometryIdOf(string puzzleTypeId, IReadOnlyDictionary<string, string> geometries) =>
        geometries.TryGetValue(puzzleTypeId, out string? geometryId)
            ? geometryId
            : throw new KeyNotFoundException($"Puzzle type '{puzzleTypeId}' is not in the catalogue.");

    #endregion
}
