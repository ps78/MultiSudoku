using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SudokuLib.Data;
using SudokuLib.Data.Repositories;

namespace SudokuLib.Api.Services;

/// <summary>
/// What a rating run is doing, or did.
/// </summary>
/// <param name="Remaining">
/// How many puzzles in scope still have no rating from the current catalogue. Counted when the run
/// starts and then decremented, rather than re-queried, because counting three million rows is not
/// something to do on every poll.
/// </param>
/// <param name="Current">Public id of the puzzle being rated right now.</param>
/// <param name="Stopping">The run has been asked to stop and is finishing the puzzle in hand.</param>
/// <param name="Workers">How many cores the run is rating on.</param>
/// <param name="Outcome">
/// How the run ended: <c>Completed</c> when the queue emptied, <c>Stopped</c> when it was asked to,
/// <c>Failed</c> when it threw, and <c>Stalled</c> when the head of the queue is puzzles this build
/// cannot construct — they never get a rating, so they never leave the queue, and continuing would
/// mean handing back the same batch forever. <paramref name="Error"/> says how many.
/// </param>
public record RatingRunDto(
    bool Running,
    bool Stopping,
    string? CollectionId,
    int Rated,
    int Skipped,
    int Remaining,
    string? Current,
    int Workers,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    double ElapsedMs,
    double PerMinute,
    string? Outcome,
    string? Error);

/// <summary>
/// Rates every puzzle that has no rating from the current technique catalogue, for as long as that
/// takes.
/// <para>
/// This is a different thing from <see cref="AnalysisJobQueue"/>, which runs one solve for someone
/// who is waiting. Rating the whole store is measured in days: three million puzzles at tens of
/// milliseconds each, and the 5-cross ones take seconds. So it is a single long-lived pass with a
/// progress reading and a stop button rather than a job with a result.
/// </para>
/// <para>
/// <b>Resumable by construction.</b> Every rating is written as it is made and the work queue is
/// "what has no rating from this catalogue", so stopping — or the process dying, or the machine
/// rebooting — loses at most the puzzle in hand. Starting again picks up exactly where it left off,
/// without any run state having to survive.
/// </para>
/// <para>
/// <b>It uses the whole machine.</b> Ratings are independent of each other, so a batch is spread
/// over every core — measured at 2.9× on sixteen threads, which is what the allocation rate of the
/// solver leaves on the table rather than what the cores could do.
/// <see cref="PuzzleAnalyser"/> is where that happens; this class only decides how many cores and
/// how big a batch to hand it.
/// </para>
/// <para>
/// One run at a time. Two passes over the same queue would rate the same puzzles twice and finish
/// no sooner, since the first one already has every core busy.
/// </para>
/// </summary>
public class RatingRunner(IServiceScopeFactory scopes)
{
    #region Fields

    /// <summary>
    /// Puzzles fetched per round trip, per core. Large enough that the queue query is not most of
    /// the work for fast puzzles, and the batch is what keeps every core busy rather than what a
    /// stop has to wait for — the token is checked between puzzles, not between batches, so a bigger
    /// batch does not make stopping slower.
    /// </summary>
    private const int _batchPerWorker = 16;

    /// <summary>
    /// The smallest batch worth a round trip, whatever the machine's size.
    /// </summary>
    private const int _minimumBatch = 50;

    /// <summary>Guards <see cref="_state"/>, which the run writes and every poll reads.</summary>
    private readonly object _gate = new();

    private CancellationTokenSource? _cancellation;
    private Task? _task;
    private State _state = new();

    #endregion
    #region Public properties and methods

    /// <summary>What the run is doing. Safe to poll.</summary>
    public RatingRunDto Status
    {
        get
        {
            lock (_gate)
                return _state.ToDto();
        }
    }

    /// <summary>
    /// Starts rating everything in scope. Does nothing if a run is already going.
    /// </summary>
    /// <param name="collectionId">Only this collection; null for the whole store.</param>
    /// <param name="measureOptions">
    /// Whether to also measure how many ways forward each position offered. Roughly doubles the
    /// time per puzzle, so it belongs to a run over a collection worth the wait rather than to a
    /// pass over the whole store.
    /// </param>
    /// <param name="workers">
    /// Cores to rate on. Every one of them when omitted, and never more than the machine has. Worth
    /// lowering only to leave the machine usable for something else while the run goes on.
    /// </param>
    /// <exception cref="InvalidOperationException">A run is already going.</exception>
    public RatingRunDto Start(
        string? collectionId = null,
        SolverStrategyLevel level = SolverStrategyLevel.Expert,
        bool includeBacktracking = true,
        bool measureOptions = false,
        int? workers = null)
    {
        int cores = Math.Clamp(workers ?? Environment.ProcessorCount, 1, Environment.ProcessorCount);

        lock (_gate)
        {
            if (_state.Running)
                throw new InvalidOperationException(
                    "A rating run is already going. Stop it before starting another.");

            _cancellation = new CancellationTokenSource();
            _state = new State
            {
                Running = true,
                CollectionId = collectionId,
                Workers = cores,
                StartedAt = DateTimeOffset.UtcNow,
                Clock = Stopwatch.StartNew()
            };

            var token = _cancellation.Token;
            _task = Task.Run(
                () => Run(collectionId, level, includeBacktracking, measureOptions, cores, token),
                CancellationToken.None);

            return _state.ToDto();
        }
    }

    /// <summary>
    /// Asks the run to stop. Each core finishes the puzzle in hand — a solve cannot be interrupted
    /// halfway and be worth anything — and then leaves the rest of the queue for next time.
    /// </summary>
    public RatingRunDto Stop()
    {
        lock (_gate)
        {
            if (_state.Running)
            {
                _state.Stopping = true;
                _cancellation?.Cancel();
            }

            return _state.ToDto();
        }
    }

    #endregion
    #region Private and protected members

    private async Task Run(
        string? collectionId,
        SolverStrategyLevel level,
        bool includeBacktracking,
        bool measureOptions,
        int workers,
        CancellationToken token)
    {
        string? outcome = null;
        string? error = null;

        try
        {
            string catalogueHash = TechniqueMapper.CatalogueHash();

            // counted once: on three million rows this is not a per-poll question
            using (var scope = scopes.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<PuzzleDbContext>();
                int remaining = await new PuzzleRepository(context)
                    .CountNeedingRatingAsync(catalogueHash, collectionId, token);

                lock (_gate)
                    _state.Remaining = remaining;
            }

            while (!token.IsCancellationRequested)
            {
                // A scope per batch, not per run. A DbContext is not meant to live for days, and its
                // change tracker would grow for exactly as long.
                using var scope = scopes.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<PuzzleDbContext>();
                var analyser = new PuzzleAnalyser(context, catalogueHash);

                var report = await analyser.AnalyseAsync(
                    Math.Max(_minimumBatch, workers * _batchPerWorker),
                    level,
                    includeBacktracking,
                    new Progress<string>(id =>
                    {
                        lock (_gate) _state.Current = id;
                    }),
                    collectionId,
                    measureOptions,
                    workers,
                    token);

                lock (_gate)
                {
                    _state.Rated += report.Rated;
                    _state.Skipped += report.Skipped;
                    _state.Remaining = Math.Max(0, _state.Remaining - report.Rated - report.Skipped);
                }

                // A stop is not a queue that ran out. The batch reports what it managed before it
                // was asked to leave off, which is why this is asked after the counters above have
                // been credited with it rather than instead of them.
                if (report.Cancelled)
                    break;

                // A batch that rated nothing cannot be followed by one that rates something: the
                // queue is ordered by id and a puzzle only leaves it by getting a rating, so the
                // next batch would be the same puzzles again. Stopping on that rather than on an
                // empty batch is what keeps a bug in the write path from spinning here for as long
                // as someone lets it — which is exactly what a missed column in SaveRatingAsync did.
                if (report.Rated == 0)
                {
                    if (report.Skipped == 0)
                    {
                        outcome = "Completed";
                    }
                    else
                    {
                        // solvable by their type, unbuildable by this build's geometries
                        outcome = "Stalled";
                        error = $"{report.Skipped} puzzles at the head of the queue cannot be built " +
                                "by this build, so the run cannot get past them.";
                    }

                    break;
                }
            }

            outcome ??= "Stopped";
        }
        catch (OperationCanceledException)
        {
            outcome = "Stopped";
        }
        catch (Exception ex)
        {
            outcome = "Failed";
            error = ex.Message;
        }
        finally
        {
            lock (_gate)
            {
                _state.Running = false;
                _state.Stopping = false;
                _state.Current = null;
                _state.FinishedAt = DateTimeOffset.UtcNow;
                _state.Outcome = outcome;
                _state.Error = error;
                _state.Clock?.Stop();
            }
        }
    }

    private class State
    {
        public bool Running;
        public bool Stopping;
        public string? CollectionId;
        public int Rated;
        public int Skipped;
        public int Remaining;
        public string? Current;
        public int Workers;
        public DateTimeOffset? StartedAt;
        public DateTimeOffset? FinishedAt;
        public Stopwatch? Clock;
        public string? Outcome;
        public string? Error;

        public RatingRunDto ToDto()
        {
            double elapsed = Clock?.Elapsed.TotalMilliseconds ?? 0;
            double minutes = elapsed / 60_000;

            return new RatingRunDto(
                Running, Stopping, CollectionId, Rated, Skipped, Remaining, Current, Workers,
                StartedAt, FinishedAt, elapsed,
                PerMinute: minutes > 0 ? Math.Round(Rated / minutes, 1) : 0,
                Outcome, Error);
        }
    }

    #endregion
}
