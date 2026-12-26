using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Repositories;

namespace SudokuLib.Api.Services;

/// <summary>
/// Naming and un-naming puzzles many at a time.
/// <para>
/// A label is what a person calls a puzzle, and naming them one at a time is what
/// <c>LibraryEditor.SetLabelAsync</c> is for. That stops being the right shape of operation at about
/// the point a collection is a year of dailies: the names are not thought up one by one, they are a
/// run of dates, and the only thing anybody wants to decide is where the run starts.
/// </para>
/// <para>
/// The two halves are deliberately scoped differently, because the questions are different.
/// <b>Naming</b> takes a whole collection and touches only the puzzles that have no name — it is
/// filling in gaps, and a run of dates with a filter cut through it would number a collection in a
/// way nothing afterwards could read. <b>Clearing</b> takes the filter the listing is showing,
/// because undoing a naming is an act of correction and what you can see is what you meant.
/// </para>
/// <para>
/// Allowed on an imported puzzle, like every other labelling: the column is the user's own and no
/// import writes it, so there is nothing for the next one to undo. Which is also why the cap below
/// exists — the collections an importer owns are the ones with three million rows in them.
/// </para>
/// </summary>
public class LabelEditor(PuzzleDbContext context, PuzzleLibrary library)
{
    #region Fields

    /// <summary>
    /// Most puzzles one call will name or un-name.
    /// <para>
    /// Not a technical limit so much as a shape-of-mistake one. A dated series over 2000 puzzles is
    /// five years of dailies, which is more than anybody is filing by hand; ten times that is a
    /// finger slip on the collection list, and it would be an eight-thousand-year run of dates
    /// written over an imported corpus with no undo. The refusal says the number, so narrowing the
    /// filter is the obvious next move.
    /// </para>
    /// </summary>
    public const int MaxBulk = 2000;

    private readonly PuzzleRepository _repository = new(context);

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Names every puzzle in a collection that has no name yet, as a run of dates from
    /// <see cref="LabelSeriesRequestDto.Start"/>.
    /// <para>
    /// <b>A date is spent on one puzzle of each difficulty, not on one puzzle.</b> That is what a
    /// day of a puzzle set is: the same date offered at beginner, intermediate, advanced and expert,
    /// so whoever opens it picks how hard a time they want. A hundred puzzles evenly spread over
    /// four levels is twenty-five dates rather than a hundred, and a level with fewer than the
    /// others simply runs out — the later dates carry one fewer rather than stopping, or pulling
    /// something else in to fill the gap.
    /// </para>
    /// <para>
    /// Within a level the order is the stored one, which is creation order: a collection filled by
    /// one generating run is numbered in the order the run made it. Puzzles that already carry a
    /// label are left exactly as they are — this fills gaps, it does not renumber — so running it
    /// again after adding a dozen more puzzles continues the series only if the start date is moved
    /// on by hand. It cannot do that for you: nothing records that the labels in a collection came
    /// from a series rather than from a person.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such collection.</exception>
    /// <exception cref="ArgumentException">The scheme is not one of <see cref="LabelSeriesDto"/>.</exception>
    /// <exception cref="InvalidOperationException">More than <see cref="MaxBulk"/> would be named.</exception>
    public async Task<BulkLabelResultDto> ApplySeriesAsync(
        string collectionId,
        LabelSeriesRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var scheme = ParseScheme(request.Scheme);

        await RequireCollectionAsync(collectionId, cancellationToken);

        var puzzles = await MatchingAsync(
            new PuzzleFilterDto(CollectionId: collectionId, Labelled: false), cancellationToken);

        // One queue per difficulty, each in stored order, and a date is spent across all of them at
        // once. That is what a day of a puzzle set is: the same date offered at every level, so
        // whoever opens it picks how hard a time they want rather than what the stored order
        // happened to put there.
        var queues = await ByDifficultyAsync(collectionId, puzzles, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        int dates = queues.Count == 0 ? 0 : queues.Max(queue => queue.Count);
        string? first = null;
        string? last = null;

        for (int date = 0; date < dates; date++)
        {
            last = LabelFor(scheme, request.Start, date);
            first ??= last;

            foreach (var queue in queues)
            {
                // "if available": a level with fewer puzzles than another simply runs out, and the
                // dates past that carry one fewer rather than stopping or shifting something else
                // into the gap.
                if (date >= queue.Count)
                    continue;

                queue[date].Label = last;
                queue[date].UpdatedAt = now;
            }
        }

        await context.SaveChangesAsync(cancellationToken);

        return new BulkLabelResultDto(puzzles.Count, first, last);
    }

    /// <summary>
    /// Clears the label of every puzzle a filter matches — the listing the person is looking at,
    /// filters and all, rather than the whole collection.
    /// <para>
    /// The ones that have no label are not counted, so the answer is how many names went rather
    /// than how many rows were looked at.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such collection.</exception>
    /// <exception cref="ArgumentException">The filter is not one that can be asked.</exception>
    /// <exception cref="InvalidOperationException">More than <see cref="MaxBulk"/> would be cleared.</exception>
    public async Task<BulkLabelResultDto> ClearAsync(
        PuzzleFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        if (filter.CollectionId is { Length: > 0 } collectionId)
            await RequireCollectionAsync(collectionId, cancellationToken);

        var puzzles = await MatchingAsync(filter with { Labelled = true }, cancellationToken);

        var now = DateTimeOffset.UtcNow;

        foreach (var puzzle in puzzles)
        {
            puzzle.Label = null;
            puzzle.UpdatedAt = now;
        }

        await context.SaveChangesAsync(cancellationToken);

        return new BulkLabelResultDto(puzzles.Count, null, null);
    }

    /// <summary>
    /// What the <paramref name="index"/>-th puzzle of a series starting on <paramref name="start"/>
    /// is called. Public because it is the whole of what a scheme means, and a test that could not
    /// reach it would have to go through the database to ask what March looks like.
    /// </summary>
    public static string LabelFor(LabelSeriesDto scheme, DateOnly start, int index) => scheme switch
    {
        // The day itself either way. A week named for the Monday it starts on sorts and reads the
        // same as a day does, and "2026-W12" would be a thing you have to decode.
        LabelSeriesDto.Daily => start.AddDays(index).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        LabelSeriesDto.Weekly => start.AddDays(7 * index).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),

        // Spelled out, and invariant: a month is read rather than sorted, and the server's locale is
        // not something a stored label should depend on. The year leads so that a year of months
        // still sorts into order.
        _ => start.AddMonths(index).ToString("yyyy MMMM", CultureInfo.InvariantCulture)
    };

    #endregion
    #region Private and protected members

    /// <summary>
    /// The puzzles split into one queue per difficulty, hardest last, each in stored order.
    /// <para>
    /// Difficulty means what it means everywhere else: the level of the rating from the <i>current</i>
    /// technique catalogue, <c>machine</c> for a solve that did not finish, and a queue of its own
    /// for the ones nothing has rated yet — those are still puzzles somebody wants a date on, and
    /// leaving them out would name most of a collection and silently skip the rest.
    /// </para>
    /// <para>
    /// Read with one query over the memberships rather than an <c>IN</c> over the ids, for the same
    /// reason the listing is paged that way: the collection on the other end of this may have three
    /// million rows, and the unlabelled ones are the only ones being asked about.
    /// </para>
    /// </summary>
    private async Task<IReadOnlyList<List<Data.Entities.Puzzle>>> ByDifficultyAsync(
        string collectionId,
        IReadOnlyList<Data.Entities.Puzzle> puzzles,
        CancellationToken cancellationToken)
    {
        string catalogueHash = TechniqueMapper.CatalogueHash();

        var rated = await context.CollectionPuzzles
            .Where(cp => cp.CollectionId == collectionId)
            .Join(context.Puzzles.Where(p => p.Label == null), cp => cp.PuzzleId, p => p.Id,
                  (_, puzzle) => puzzle)
            .Join(context.Ratings.Where(r => r.CatalogueHash == catalogueHash),
                  puzzle => puzzle.Id, rating => rating.PuzzleId,
                  (puzzle, rating) => new { puzzle.Id, rating.Level, rating.Solved })
            .ToListAsync(cancellationToken);

        var levels = rated.ToDictionary(r => r.Id, r => r.Solved ? r.Level : null as SolverStrategyLevel?);

        // Sorted so the answer does not depend on the order the rows came back in. Unrated last,
        // because it is not a level and has no place among them.
        var queues = new SortedDictionary<int, List<Data.Entities.Puzzle>>();

        foreach (var puzzle in puzzles)
        {
            int rank = levels.TryGetValue(puzzle.Id, out var level)
                ? (int?)level ?? UnsolvedRank
                : UnratedRank;

            if (!queues.TryGetValue(rank, out var queue))
                queues[rank] = queue = [];

            queue.Add(puzzle);
        }

        return [.. queues.Values];
    }

    /// <summary>Where <c>machine</c> sorts: after every level, since it is the end of the scale.</summary>
    private const int UnsolvedRank = 100;

    /// <summary>Where "nothing has rated this" sorts: after <c>machine</c>, since it is not a level.</summary>
    private const int UnratedRank = 200;

    /// <exception cref="ArgumentException">Not a scheme this build knows.</exception>
    private static LabelSeriesDto ParseScheme(string? scheme)
    {
        if (Enum.TryParse<LabelSeriesDto>(scheme, ignoreCase: true, out var parsed))
            return parsed;

        throw new ArgumentException(
            $"'{scheme}' is not a naming scheme. Use one of " +
            $"{string.Join(", ", Enum.GetNames<LabelSeriesDto>().Select(n => n.ToLowerInvariant()))}.");
    }

    /// <summary>
    /// Says so plainly when the collection is not there, rather than letting an empty match set say
    /// "nothing to do" about a collection that does not exist.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such collection.</exception>
    private async Task RequireCollectionAsync(string collectionId, CancellationToken cancellationToken)
    {
        if (!await context.Collections.AnyAsync(c => c.Id == collectionId, cancellationToken))
            throw new KeyNotFoundException($"No collection '{collectionId}'.");
    }

    /// <summary>
    /// The rows a filter matches, in stored order, refusing rather than truncating when there are
    /// more of them than <see cref="MaxBulk"/>. One more than the cap is read so that the refusal
    /// can be told from a set that exactly fills it.
    /// </summary>
    /// <exception cref="InvalidOperationException">More than <see cref="MaxBulk"/> matched.</exception>
    private async Task<IReadOnlyList<Data.Entities.Puzzle>> MatchingAsync(
        PuzzleFilterDto filter,
        CancellationToken cancellationToken)
    {
        // Translated by the reader rather than here, so that difficulty and score mean the same
        // thing to this as they do to the listing these puzzles were picked out of.
        var query = library.ToQuery(filter) with { Skip = 0, Take = MaxBulk + 1 };

        var puzzles = await _repository.ListPlainAsync(query, cancellationToken);

        if (puzzles.Count > MaxBulk)
            throw new InvalidOperationException(
                $"That would change more than {MaxBulk} puzzles at once, which is more than this is " +
                "meant for. Narrow the filter, or use a collection of the size you mean to name.");

        return puzzles;
    }

    #endregion
}
