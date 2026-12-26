namespace SudokuLib.Data.Repositories;

/// <summary>
/// <see cref="IPuzzleRepository"/> over <see cref="PuzzleDbContext"/>.
/// </summary>
public class PuzzleRepository(PuzzleDbContext context) : IPuzzleRepository
{
    #region Interface implementation

    public Task<Puzzle?> FindAsync(string publicId, CancellationToken cancellationToken = default) =>
        Detailed(context.Puzzles).FirstOrDefaultAsync(p => p.PublicId == publicId, cancellationToken);

    public Task<Puzzle?> FindByContentHashAsync(string contentHash, CancellationToken cancellationToken = default) =>
        Detailed(context.Puzzles).FirstOrDefaultAsync(p => p.ContentHash == contentHash, cancellationToken);

    public async Task<IReadOnlyList<Puzzle>> ListAsync(
        PuzzleQuery query,
        CancellationToken cancellationToken = default)
    {
        // A key read off a rating is paged from the Rating table rather than from the puzzles, for
        // the same reason a collection is paged from its memberships: there is at most one rating
        // per puzzle per catalogue, so that side is hundreds of rows where the other is millions.
        if (SortsByRating(query.Sort))
            return await PageByRatingAsync(query, cancellationToken);

        // The membership index is in puzzle-id order, so it can only serve that ordering — and,
        // because the unlabelled sort last in insertion order, it serves the default too whenever
        // nothing in the collection is labelled. That is every imported corpus, and it is the
        // difference between a paged range over an index and sorting three million rows to return a
        // hundred: measured on the players-forum set, 0.29 s against 2.0 s.
        if (!query.Descending && query.CollectionId is { } collectionId && OnlyFiltersByCollection(query) &&
            (query.Sort == PuzzleSort.Id ||
             (query.Sort == PuzzleSort.Label && !await AnyLabelledAsync(collectionId, cancellationToken))))
            return await PageOfCollectionAsync(collectionId, query, cancellationToken);

        var filtered = Detailed(Filter(query));

        var ordered = Order(filtered, query);

        return await ordered
            .ThenBy(p => p.Id)
            .Skip(query.Skip)
            .Take(query.Take)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Puzzle>> ListPlainAsync(
        PuzzleQuery query,
        CancellationToken cancellationToken = default) =>
        await Filter(query)
            .OrderBy(p => p.Id)
            .Take(query.Take)
            .ToListAsync(cancellationToken);

    public Task<int> CountAsync(PuzzleQuery query, CancellationToken cancellationToken = default)
    {
        // Ordering by a rating leaves out the puzzles that have none, so the total has to say so
        // too — a page of five hundred out of "three million" would be a lie about the listing.
        if (SortsByRating(query.Sort))
        {
            string catalogueHash = query.CatalogueHash ?? "";

            return context.Ratings
                .Where(r => r.CatalogueHash == catalogueHash)
                .Join(Filter(query), r => r.PuzzleId, p => p.Id, (rating, _) => rating.Id)
                .CountAsync(cancellationToken);
        }

        // Counting a collection is counting its membership rows. Going through the join to Puzzle
        // means a lookup per row — three million of them for the players-forum corpus, a second and
        // a half spent on a number the join cannot change, since the foreign key guarantees exactly
        // one puzzle behind every membership. Any other filter does need the puzzle rows.
        if (query.CollectionId is { } collectionId && OnlyFiltersByCollection(query))
            return context.CollectionPuzzles
                .CountAsync(cp => cp.CollectionId == collectionId, cancellationToken);

        return Filter(query).CountAsync(cancellationToken);
    }

    public async Task<Puzzle?> RandomAsync(PuzzleQuery query, CancellationToken cancellationToken = default)
    {
        // A random pick has no order to be in, and leaving the key on would have the count below
        // and the skip under it walking different tables — the rating rows for one and the puzzles
        // for the other. What the key implies about the *set* is a filter and stays: a caller
        // asking to order by a cost is asking about the puzzles that have one either way.
        query = query with { Sort = PuzzleSort.Id, Descending = false };

        // Count and then skip, rather than ORDER BY RANDOM(). The latter reads and sorts every
        // matching row to throw all but one away, which is fine at eighteen puzzles and not fine at
        // three million; this is two passes that both ride the same indexes as a normal listing.
        int count = await CountAsync(query, cancellationToken);
        if (count == 0)
            return null;

        int offset = Random.Shared.Next(count);

        if (query.CollectionId is { } collectionId && OnlyFiltersByCollection(query))
            return (await PageOfCollectionAsync(
                collectionId, query with { Skip = offset, Take = 1 }, cancellationToken))
                .FirstOrDefault();

        return await Detailed(Filter(query))
            .OrderBy(p => p.Id)
            .Skip(offset)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<Puzzle> UpsertAsync(Puzzle puzzle, CancellationToken cancellationToken = default)
    {
        PuzzleIdentity.Apply(puzzle);

        var existing = await context.Puzzles
            .FirstOrDefaultAsync(p => p.ContentHash == puzzle.ContentHash, cancellationToken);

        if (existing is null)
        {
            var now = DateTimeOffset.UtcNow;
            puzzle.CreatedAt = now;
            puzzle.UpdatedAt = now;

            context.Puzzles.Add(puzzle);
            await context.SaveChangesAsync(cancellationToken);

            return puzzle;
        }

        // The stored copy wins on everything it already knows. A second import is not more
        // authoritative than the first, but it may carry something the first did not have.
        bool changed = false;

        if (existing.Solution is null && puzzle.Solution is not null)
        {
            existing.Solution = puzzle.Solution;
            changed = true;
        }

        if (existing.Name is null && puzzle.Name is not null)
        {
            existing.Name = puzzle.Name;
            changed = true;
        }

        if (changed)
        {
            existing.UpdatedAt = DateTimeOffset.UtcNow;
            await context.SaveChangesAsync(cancellationToken);
        }

        return existing;
    }

    public async Task<Rating> SaveRatingAsync(Rating rating, CancellationToken cancellationToken = default)
    {
        var existing = await context.Ratings.FirstOrDefaultAsync(
            r => r.PuzzleId == rating.PuzzleId && r.CatalogueHash == rating.CatalogueHash,
            cancellationToken);

        // Derived here rather than by every caller that builds a Rating, because this is the one
        // door into the store and a mask that disagreed with the counts beside it would be worse
        // than no mask at all.
        rating.TechniqueMask = Rating.MaskOf(rating);

        if (existing is null)
        {
            if (rating.RatedAt == default)
                rating.RatedAt = DateTimeOffset.UtcNow;

            context.Ratings.Add(rating);
            await context.SaveChangesAsync(cancellationToken);

            return rating;
        }

        // Every measured column, not a chosen subset. A field left behind here is a field that keeps
        // whatever an older run put in it, and if that field is MetricsVersion the row stays stale:
        // the queue hands the same puzzle back, and a bulk run walks the same batch until someone
        // stops it. TestReRatingAStaleRowMakesItCurrent is what holds this to being complete.
        existing.EngineVersion = rating.EngineVersion;
        existing.MetricsVersion = rating.MetricsVersion;
        existing.Solved = rating.Solved;
        existing.Level = rating.Level;
        existing.MaxLevel = rating.MaxLevel;
        existing.MaxScore = rating.MaxScore;
        existing.TotalScore = rating.TotalScore;
        existing.DeductionCount = rating.DeductionCount;
        existing.TechniqueCount = rating.TechniqueCount;
        existing.LongestEliminationRun = rating.LongestEliminationRun;
        existing.FirstMoveScore = rating.FirstMoveScore;
        existing.FirstPlacementScore = rating.FirstPlacementScore;
        existing.MeanOptions = rating.MeanOptions;
        existing.MinOptions = rating.MinOptions;
        existing.ForcedStepCount = rating.ForcedStepCount;
        existing.CellsLeft = rating.CellsLeft;
        existing.BacktrackCount = rating.BacktrackCount;
        existing.StepCount = rating.StepCount;
        existing.StrategyCounts = rating.StrategyCounts;
        existing.StrategyApplications = rating.StrategyApplications;
        existing.TechniqueMask = rating.TechniqueMask;
        existing.ElapsedMs = rating.ElapsedMs;
        existing.RatedAt = rating.RatedAt == default ? DateTimeOffset.UtcNow : rating.RatedAt;

        await context.SaveChangesAsync(cancellationToken);

        return existing;
    }

    public async Task<IReadOnlyList<Puzzle>> NeedingRatingAsync(
        string catalogueHash,
        int limit,
        string? collectionId = null,
        CancellationToken cancellationToken = default) =>
        await Unrated(catalogueHash, collectionId)
            .OrderBy(p => p.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public Task<int> CountNeedingRatingAsync(
        string catalogueHash,
        string? collectionId = null,
        CancellationToken cancellationToken = default) =>
        Unrated(catalogueHash, collectionId).CountAsync(cancellationToken);

    #endregion
    #region Private and protected members

    /// <summary>
    /// Whether this key lives on a rating rather than on the puzzle.
    /// </summary>
    private static bool SortsByRating(PuzzleSort sort) =>
        sort is PuzzleSort.TotalScore or PuzzleSort.MaxScore or PuzzleSort.Deductions
             or PuzzleSort.CellsLeft or PuzzleSort.Difficulty;

    /// <summary>
    /// Orders by one of the keys the puzzle row itself carries.
    /// <para>
    /// The nullable ones put "no value" last in both directions, which is why each is a separate
    /// first key rather than a sentinel: a puzzle nobody has named is not a puzzle named with the
    /// empty string, and either end of the list is a claim about it that is not true.
    /// </para>
    /// </summary>
    private static IOrderedQueryable<Puzzle> Order(IQueryable<Puzzle> puzzles, PuzzleQuery query) =>
        query.Sort switch
        {
            PuzzleSort.Givens => query.Descending
                ? puzzles.OrderByDescending(p => p.GivenCount)
                : puzzles.OrderBy(p => p.GivenCount),

            // By the surrogate key, which is the creation order.
            //
            // Not by CreatedAt itself: SQLite cannot ORDER BY a DateTimeOffset — EF says so and
            // throws — which is the same limitation LibraryEditor works round by ordering ratings
            // in memory. In memory is not open to a listing that pages three million rows.
            //
            // The key is an honest proxy rather than a substitute: CreatedAt is stamped when the row
            // is inserted and the key increases with every insert, so the two orders are the same
            // order. They would part company if an importer ever preserved a corpus's own dates —
            // none does — and that is the day this needs a sortable column rather than a proxy.
            PuzzleSort.Created => query.Descending
                ? puzzles.OrderByDescending(p => p.Id)
                : puzzles.OrderBy(p => p.Id),

            PuzzleSort.Label => query.Descending
                ? puzzles.OrderBy(p => p.Label == null).ThenByDescending(p => p.Label)
                : puzzles.OrderBy(p => p.Label == null).ThenBy(p => p.Label),

            _ => query.Descending
                ? puzzles.OrderByDescending(p => p.Id)
                : puzzles.OrderBy(p => p.Id),
        };

    /// <summary>
    /// Whether any puzzle in this collection carries a label.
    /// <para>
    /// Asked so that the default ordering can still be served off the membership index while the
    /// answer is no, which it is for every imported corpus — and a store-wide question would stop
    /// being able to say so the moment one puzzle anywhere was named.
    /// </para>
    /// <para>
    /// <b>Written from the puzzle side on purpose.</b> Starting from the memberships is an existence
    /// check per row, which on the players-forum collection is three million of them — the same
    /// mistake <see cref="Filter"/> documents for the collection filter itself. Starting here drives
    /// the partial index on <c>Label</c>, which holds only the labelled rows, and does one
    /// primary-key lookup per label.
    /// </para>
    /// </summary>
    private Task<bool> AnyLabelledAsync(string collectionId, CancellationToken cancellationToken) =>
        context.Puzzles
            .Where(p => p.Label != null)
            .AnyAsync(p => p.Collections.Any(c => c.CollectionId == collectionId), cancellationToken);

    /// <summary>
    /// One page ordered by something a rating knows, paged from the rating rows.
    /// <para>
    /// Driven from <c>Rating</c> and joined to whatever the filters left, rather than the other way
    /// round. Expressed over the puzzles it would be "every puzzle that has a current rating, sorted
    /// by a correlated subquery" — three million existence checks to order the five hundred rows
    /// that have one. There is at most one rating per puzzle per catalogue, so starting there is
    /// starting from the answer's own size.
    /// </para>
    /// <para>
    /// Two round trips, like <see cref="PageOfCollectionAsync"/>: the page of ids in the order
    /// asked for, then the puzzles by primary key. The second cannot be asked to keep an order —
    /// <c>WHERE id IN (...)</c> has none — so the ids put it back.
    /// </para>
    /// </summary>
    private async Task<IReadOnlyList<Puzzle>> PageByRatingAsync(
        PuzzleQuery query,
        CancellationToken cancellationToken)
    {
        string catalogueHash = query.CatalogueHash ?? "";

        // The level as a number that orders the way the levels do, carried alongside the pair.
        //
        // Level is stored as a string, so ORDER BY Level is alphabetical — advanced, beginner,
        // expert, intermediate — which is not a difficulty and is wrong in a way that reads like an
        // ordering. It is projected here rather than computed in a method because a method call is
        // not something EF can turn into SQL: written inline it becomes a CASE, written as a helper
        // it becomes an exception.
        var pairs = context.Ratings
            .Where(r => r.CatalogueHash == catalogueHash)
            .Join(Filter(query), r => r.PuzzleId, p => p.Id, (rating, puzzle) => new { rating, puzzle })
            .Select(x => new
            {
                x.rating,
                x.puzzle,
                rank =
                    x.rating.Level == SolverStrategyLevel.Beginner ? 1
                    : x.rating.Level == SolverStrategyLevel.Intermediate ? 2
                    : x.rating.Level == SolverStrategyLevel.Advanced ? 3
                    : x.rating.Level == SolverStrategyLevel.Expert ? 4
                    : x.rating.Level == SolverStrategyLevel.Machine ? 5
                    : 0,
            });

        // Unknown last in both directions, which is why it is a separate first key rather than a
        // sentinel: a rating from before the column existed has no answer to give, and a puzzle with
        // no cells left is not the same thing as one nobody counted.
        var ordered = query.Sort switch
        {
            PuzzleSort.TotalScore => query.Descending
                ? pairs.OrderByDescending(x => x.rating.TotalScore)
                : pairs.OrderBy(x => x.rating.TotalScore),

            PuzzleSort.MaxScore => query.Descending
                ? pairs.OrderByDescending(x => x.rating.MaxScore)
                : pairs.OrderBy(x => x.rating.MaxScore),

            PuzzleSort.Deductions => query.Descending
                ? pairs.OrderByDescending(x => x.rating.DeductionCount)
                : pairs.OrderBy(x => x.rating.DeductionCount),

            // Level first, cost within it. The level is what the label says and is five values
            // wide, so it cannot order the four hundred puzzles inside one of them; the cost can,
            // and on its own it would file a long beginner grind above a cheap expert.
            //
            // Ranked rather than ordered by the column: Level is stored as a string, so ordering by
            // it is alphabetical — advanced, beginner, expert, intermediate — which is not a
            // difficulty and reads plausibly enough to be missed.
            PuzzleSort.Difficulty => query.Descending
                ? pairs.OrderByDescending(x => x.rank).ThenByDescending(x => x.rating.TotalScore)
                : pairs.OrderBy(x => x.rank).ThenBy(x => x.rating.TotalScore),

            _ => query.Descending
                ? pairs.OrderBy(x => x.rating.CellsLeft == null).ThenByDescending(x => x.rating.CellsLeft)
                : pairs.OrderBy(x => x.rating.CellsLeft == null).ThenBy(x => x.rating.CellsLeft),
        };

        var ids = await ordered
            .ThenBy(x => x.puzzle.Id)
            .Skip(query.Skip)
            .Take(query.Take)
            .Select(x => x.puzzle.Id)
            .ToListAsync(cancellationToken);

        if (ids.Count == 0)
            return [];

        var page = await Detailed(context.Puzzles.Where(p => ids.Contains(p.Id)))
            .ToListAsync(cancellationToken);

        var byId = page.ToDictionary(p => p.Id);

        return [.. ids.Where(byId.ContainsKey).Select(id => byId[id])];
    }

    /// <summary>
    /// One page of a collection, paged on the membership table.
    /// <para>
    /// The obvious query — join the memberships to the puzzles and order by the puzzle's id — makes
    /// SQLite sort every joined row into a temporary b-tree before it can apply the limit. That is
    /// three million rows to hand back a hundred, and it costs a second. The order it is being asked
    /// for is the order the membership index is already in, since a membership's PuzzleId <i>is</i>
    /// the puzzle's id, but nothing in the query says so.
    /// </para>
    /// <para>
    /// So the page is taken from the membership index first, where the limit stops the scan, and the
    /// puzzles are then fetched by primary key. Two round trips, both of them cheap, instead of one
    /// that reads the whole collection.
    /// </para>
    /// </summary>
    private async Task<IReadOnlyList<Puzzle>> PageOfCollectionAsync(
        string collectionId,
        PuzzleQuery query,
        CancellationToken cancellationToken)
    {
        var ids = await context.CollectionPuzzles
            .Where(cp => cp.CollectionId == collectionId)
            .OrderBy(cp => cp.PuzzleId)
            .Skip(query.Skip)
            .Take(query.Take)
            .Select(cp => cp.PuzzleId)
            .ToListAsync(cancellationToken);

        if (ids.Count == 0)
            return [];

        // at most a page of them, fetched by primary key, so this sort is over a hundred rows
        return await Detailed(context.Puzzles.Where(p => ids.Contains(p.Id)))
            .OrderBy(p => p.Id)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Whether a collection is the only thing narrowing this query, which is what lets the count
    /// skip the puzzle table.
    /// </summary>
    private static bool OnlyFiltersByCollection(PuzzleQuery query) =>
        query.PuzzleTypeId is null &&
        query.GeometryId is null &&
        query.SourceName is null &&
        query.Level is null &&
        query.Solved is null &&
        query.Labelled is null &&
        query.Label is null &&
        query.MinTotalScore is null &&
        query.MaxTotalScore is null &&

        // An exclusion is a filter like any other here, and the membership shortcut below cannot
        // see it: it counts and pages the join table, where the public id is not. Left out of this
        // list it would be a random draw that counted the whole collection and then handed back
        // one of the puzzles it was told to leave out.
        query.ExcludePublicIds is not { Count: > 0 };

    /// <summary>
    /// Puzzles this build could rate and has not: solvable type, no rating from this catalogue and
    /// this definition of the metrics.
    /// <para>
    /// A rating from an older <see cref="Rating.MetricsVersion"/> is outstanding work for the same
    /// reason a rating from an older catalogue is: the numbers in it do not mean what the numbers
    /// this build writes mean, and the columns a newer version added are not there at all.
    /// </para>
    /// </summary>
    private IQueryable<Puzzle> Unrated(string catalogueHash, string? collectionId)
    {
        int metricsVersion = Rating.CurrentMetricsVersion;

        var puzzles = context.Puzzles
            .Where(p => p.PuzzleType != null && p.PuzzleType.Solvable)
            .Where(p => !p.Ratings.Any(r => r.CatalogueHash == catalogueHash &&
                                            r.MetricsVersion == metricsVersion));

        return collectionId is null
            ? puzzles
            : puzzles.Where(p => p.Collections.Any(c => c.CollectionId == collectionId));
    }

    /// <summary>
    /// Adds the two collections a caller of this repository always turns out to want: the
    /// constraints, in the order they are meant to be drawn, and every rating so that "is this one
    /// current?" can be answered without a second round trip.
    /// </summary>
    private static IQueryable<Puzzle> Detailed(IQueryable<Puzzle> puzzles) =>
        puzzles
            .Include(p => p.Constraints.OrderBy(c => c.Ordinal))
            .Include(p => p.Ratings);

    /// <summary>
    /// Applies a query's filters. Paging and ordering are left to the caller, so that
    /// <see cref="CountAsync"/> and <see cref="ListAsync"/> can share this without the count
    /// inheriting the page.
    /// </summary>
    private IQueryable<Puzzle> Filter(PuzzleQuery query)
    {
        bool wantsRating = query.Level is not null || query.Solved is not null ||
                           query.MinTotalScore is not null || query.MaxTotalScore is not null ||
                           query.Techniques is not null || SortsByRating(query.Sort);
        if (wantsRating && string.IsNullOrEmpty(query.CatalogueHash))
            throw new ArgumentException(
                $"Filtering by a rating needs a {nameof(PuzzleQuery.CatalogueHash)}: a rating only " +
                "means something next to the technique catalogue that produced it.", nameof(query));

        // A collection filter drives the query rather than testing each puzzle. Expressed as
        // "puzzles where a membership exists" it becomes an EXISTS evaluated per row, so counting a
        // collection means walking the whole Puzzle table — three million times over for the
        // players-forum set. Starting from the membership table makes it a range over that table's
        // primary key instead.
        IQueryable<Puzzle> puzzles = query.CollectionId is { } collectionId
            ? from membership in context.CollectionPuzzles
              where membership.CollectionId == collectionId
              join puzzle in context.Puzzles on membership.PuzzleId equals puzzle.Id
              select puzzle
            : context.Puzzles;

        if (query.PuzzleTypeId is { } puzzleTypeId)
            puzzles = puzzles.Where(p => p.PuzzleTypeId == puzzleTypeId);

        if (query.GeometryId is { } geometryId)
            puzzles = puzzles.Where(p => p.PuzzleType != null && p.PuzzleType.GeometryId == geometryId);

        if (query.SourceName is { } sourceName)
            puzzles = puzzles.Where(p => p.Source != null && p.Source.Name == sourceName);

        // Written as two branches rather than one expression over the captured bool: EF has to see
        // the comparison, and `labelled ? p.Label != null : p.Label == null` is a conditional it
        // would have to evaluate rather than translate.
        if (query.Labelled == true)
            puzzles = puzzles.Where(p => p.Label != null);
        else if (query.Labelled == false)
            puzzles = puzzles.Where(p => p.Label == null);

        if (query.Label is { } label)
            puzzles = puzzles.Where(p => p.Label == label);

        // A list rather than the collection as it came, because EF translates a `Contains` over one
        // into a single JSON parameter that SQLite unpacks with `json_each` — one bound value
        // however long the list is, instead of a statement with a career's worth of literals in it
        // that the query planner has to re-parse on every draw.
        if (query.ExcludePublicIds is { Count: > 0 } excluded)
        {
            var ids = excluded as List<string> ?? [.. excluded];

            puzzles = puzzles.Where(p => !ids.Contains(p.PublicId));
        }

        string catalogueHash = query.CatalogueHash ?? "";

        if (query.Level is { } level)
            puzzles = puzzles.Where(p =>
                p.Ratings.Any(r => r.CatalogueHash == catalogueHash && r.Level == level));

        if (query.Solved is { } solved)
            puzzles = puzzles.Where(p =>
                p.Ratings.Any(r => r.CatalogueHash == catalogueHash && r.Solved == solved));

        // Both bounds against the same rating row rather than one clause each, so a range asks
        // "is there a current rating that fits inside it" rather than "is there one above the
        // floor and one, possibly a different one, below the ceiling".
        if (query.MinTotalScore is not null || query.MaxTotalScore is not null)
        {
            int floor = query.MinTotalScore ?? int.MinValue;
            int ceiling = query.MaxTotalScore ?? int.MaxValue;

            puzzles = puzzles.Where(p => p.Ratings.Any(r =>
                r.CatalogueHash == catalogueHash &&
                r.TotalScore >= floor &&
                r.TotalScore <= ceiling));
        }

        if (query.Techniques is { } techniques)
        {
            long learning = techniques.Learning;

            // The complement is taken here rather than in the predicate: SQLite has `~`, but one
            // less operator for the translator to get right is one less thing that fails as a
            // silent full-table scan.
            long forbidden = ~techniques.Allowed;

            puzzles = puzzles.Where(p => p.Ratings.Any(r =>
                r.CatalogueHash == catalogueHash &&
                r.TechniqueMask != null &&
                (r.TechniqueMask.Value & learning) != 0 &&
                (r.TechniqueMask.Value & forbidden) == 0));
        }

        return puzzles;
    }

    #endregion
}
