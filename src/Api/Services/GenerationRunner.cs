using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace SudokuLib.Api.Services;

/// <summary>
/// What a generating run is doing, or did.
/// </summary>
/// <param name="Difficulty">
/// The single level being asked for, or null when several are or none is. Kept as the word the
/// request used, which is the same vocabulary a listing is filtered by.
/// </param>
/// <param name="Difficulties">
/// Every level being asked for, easiest first. Empty when the run keeps whatever turns up.
/// </param>
/// <param name="PerDifficulty">
/// How many of <i>each</i> level were asked for. The same number as <paramref name="Wanted"/> when
/// nothing in particular was asked for, and <paramref name="Wanted"/> divided by the number of
/// levels otherwise.
/// </param>
/// <param name="Attempts">
/// Puzzles generated and measured, whether or not they matched. The ratio between this and
/// <paramref name="Made"/> is what a target costs: near one for a level the generator can be aimed
/// at, and however many it takes for one it can only wait for, which is expert.
/// </param>
/// <param name="Seen">
/// What the attempts turned out to be, by label. This is what says whether a target producing
/// nothing is merely rare or is out of reach for the shape — asking a 4x4 for an expert puzzle
/// would otherwise look exactly like asking a 9x9 for one.
/// </param>
/// <param name="Made">
/// Distinct puzzles the run put in the collection — the length of <paramref name="PuzzleIds"/>.
/// </param>
/// <param name="MadeByDifficulty">
/// How many of each level have been kept so far. What a run with several targets is really doing:
/// the total says nothing about whether the rare one is still outstanding.
/// </param>
/// <param name="Repeats">
/// Matches that turned out to be a puzzle the run had already made. Identity is the content, so one
/// of those is the same row rather than a second, and it is not something made. Always 0 on a 9x9,
/// where the space is astronomical; routine on a 4x4, where it is not, and where it is the reason a
/// run can stop finding anything new long before it reaches its count.
/// </param>
/// <param name="PuzzleIds">Public ids of what the run stored, oldest first.</param>
/// <param name="Workers">How many cores the run is using.</param>
/// <param name="Abandoned">
/// The run was declared over on the stop deadline rather than because its workers had all finished.
/// See <see cref="GenerationRunner.StopGrace"/>: what they were measuring is thrown away, and the
/// cores come back as each one notices rather than at a moment anything promises.
/// </param>
public record GenerationRunDto(
    bool Running,
    bool Stopping,
    string GeometryId,
    string? Difficulty,
    IReadOnlyList<string> Difficulties,
    int PerDifficulty,
    string CollectionId,
    int Wanted,
    int Made,
    IReadOnlyDictionary<string, int> MadeByDifficulty,
    int Attempts,
    int Repeats,
    int Workers,
    IReadOnlyDictionary<string, int> Seen,
    IReadOnlyList<string> PuzzleIds,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    double ElapsedMs,
    double PerMinute,
    string? Outcome,
    bool Abandoned,
    string? Error);

/// <summary>
/// Makes puzzles of the wanted difficulties, as many of each as were asked for, on every core there
/// is.
/// <para>
/// <b>Below expert the generator is aimed; at expert it is still waited for.</b>
/// <c>SimpleMultiSolver.CreateTargeted</c> digs a puzzle down to a wanted band and stops there, so a
/// beginner or intermediate run is a handful of attempts whatever the shape — on a clover it used to
/// be an evening. Expert has no digger (see <see cref="Directed"/>) and reaches its target the old
/// way: make a minimal puzzle with <c>CreateRandom</c>, measure it with the human solver, throw away
/// everything that missed. That is still why this is a run with a stop button rather than a request.
/// Nothing bounds how long an expert target takes, and the person who asked is the only one who can
/// decide it has taken long enough.
/// </para>
/// <para>
/// Either way the puzzle that is kept is measured here, at full strength, and stored with that
/// measurement. A digger holds its own oracle to the level it is aiming at, which reaches the same
/// answer — a <c>MetaStrategy</c> applies the cheapest technique that fires, so a larger catalogue
/// only ever offers alternatives that are never reached — but the rating that goes in the store is
/// the one every other part of the application would arrive at, and it is taken here.
/// </para>
/// <para>
/// <b>The count is per difficulty, not across them.</b> Levels do not turn up equally often — on a
/// 9x9 most attempts are intermediate and an expert one is rare — so a run asked for a hundred
/// puzzles that were "beginner or expert" would come back with a hundred beginners and call itself
/// finished. Each wanted level carries its own quota instead, a match for a level whose quota is
/// full is discarded like any other miss, and the run is over when every quota is.
/// </para>
/// <para>
/// <b>Embarrassingly parallel, so it is parallel.</b> Attempts are independent — each is a random
/// puzzle nothing else has seen — so the run puts one worker on every core, each with its own
/// solver out of <see cref="SolverPool"/>, since one instance cannot serve two at once and carries
/// the random source besides. Only the storing is serialised, and that costs nothing — SQLite takes
/// one writer at a time regardless, and the run's cost is the measuring. Whether there is still a
/// puzzle to make is asked inside that same lock, which is what stops as many cores as the machine
/// has each storing the one that finished the run.
/// </para>
/// <para>
/// <b>A stop is prompt, and it is prompt in two ways.</b> The token reaches the human solve itself
/// (<c>StrategyBase.Cancellation</c>), so a worker leaves off between techniques rather than at the
/// end of the measurement it happens to be in — which on a 52-grid clover is the difference between
/// a moment and several minutes. And if the workers are somehow still going <see cref="StopGrace"/>
/// after the button was pressed, the run is declared over anyway and they are abandoned: a stop
/// still saying "Stopping…" five minutes later is not a stop. What was stored stays stored either
/// way.
/// </para>
/// <para>
/// One run at a time, for the same reason there is one rating run: a second would compete for the
/// cores the first is already using and neither would finish sooner.
/// </para>
/// </summary>
public class GenerationRunner(IServiceScopeFactory scopes, GeometryCatalog catalog, SolverPool solvers)
{
    #region Fields

    /// <summary>
    /// Most puzzles one run may be asked for of any one difficulty. Not a technical limit — a run
    /// is stoppable and stores as it goes — but a number that cannot have been typed by accident,
    /// since a run that would take a week looks exactly like one that would take a minute until it
    /// does not finish.
    /// </summary>
    public const int MaxCount = 1000;

    /// <summary>
    /// The levels a puzzle can be dug to rather than waited for, easiest first.
    /// <para>
    /// Everything but expert, and expert is left out because it does not want what a digger does.
    /// Digging stops at the moment a puzzle reaches its band, so what it makes is the <i>easiest</i>
    /// puzzle of that difficulty — clues it could have gone on removing are still on the board. An
    /// expert puzzle wants the opposite: nothing redundant anywhere, which is what
    /// <c>CreateRandom</c> already makes, and sampling for one works because a minimal puzzle is
    /// where the hard ones live in the first place.
    /// </para>
    /// </summary>
    private static readonly SolverStrategyLevel[] Directed =
    [
        SolverStrategyLevel.Beginner,
        SolverStrategyLevel.Intermediate,
        SolverStrategyLevel.Advanced,
    ];

    /// <summary>
    /// How long a stop waits for the workers before the run is declared over regardless.
    /// <para>
    /// Cancellation is cooperative and reaches a long way down — into the solve, not merely between
    /// attempts — so the workers normally leave off well inside this. It is here for the case where
    /// one of them does not: a single technique's pass over a large figure is not interruptible, and
    /// the person who pressed Stop should not have to find out how long that particular one takes.
    /// Past the deadline the run reports itself stopped, a new one may be started, and the abandoned
    /// workers exit at the next thing they check. Nothing is corrupted by that: a worker past the
    /// deadline stores nothing, and what it was measuring was going to be thrown away.
    /// </para>
    /// </summary>
    public static readonly TimeSpan StopGrace = TimeSpan.FromSeconds(5);

    /// <summary>Guards <see cref="_state"/>, which the workers write and every poll reads.</summary>
    private readonly object _gate = new();

    /// <summary>
    /// One store at a time.
    /// <para>
    /// Storing a puzzle is three check-then-insert pairs — the source row, the collection, and the
    /// puzzle's own content hash — and sixteen workers reaching the first of those together all see
    /// no <c>generated</c> source and all insert one, which is a <c>UNIQUE constraint failed</c> and
    /// a dead run. Nothing is lost by taking them in turn: the database is SQLite, which admits one
    /// writer at a time whatever is asked of it, and the run's cost is the human solve rather than
    /// the row. Making the writer itself safe against concurrent callers would be the wider fix and
    /// would still leave the writes queued behind each other.
    /// </para>
    /// </summary>
    private readonly SemaphoreSlim _store = new(1, 1);

    private CancellationTokenSource? _cancellation;
    private State _state = new();

    #endregion
    #region Public properties and methods

    /// <summary>What the run is doing. Safe to poll.</summary>
    public GenerationRunDto Status
    {
        get
        {
            lock (_gate)
                return _state.ToDto();
        }
    }

    /// <summary>
    /// Starts generating, and returns as soon as the workers are going.
    /// <para>
    /// Everything that can be known to be wrong is checked here, while the caller is still
    /// listening: an unknown shape, a difficulty that is not one, a collection that belongs to an
    /// importer, or a shape the catalogue has no puzzle type for. A run certain to fail on its
    /// first store would otherwise report that only to whoever polled.
    /// </para>
    /// </summary>
    /// <exception cref="InvalidOperationException">A run is already going, or the collection cannot be written to.</exception>
    /// <exception cref="KeyNotFoundException">Unknown geometry, collection, or no puzzle type built on that shape.</exception>
    /// <exception cref="ArgumentException">The count or one of the difficulties is not one that can be asked for.</exception>
    public async Task<GenerationRunDto> StartAsync(
        GenerationRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (!catalog.Contains(request.GeometryId))
            throw new KeyNotFoundException($"No geometry '{request.GeometryId}'.");

        if (request.Count < 1 || request.Count > MaxCount)
            throw new ArgumentException(
                $"Ask for between 1 and {MaxCount} puzzles of each difficulty, not {request.Count}.");

        var targets = ParseTargets(request);

        string collectionId = request.CollectionId is { Length: > 0 } named
            ? named
            : LibraryEditor.DefaultUserCollectionId;

        int workers = Math.Clamp(request.Workers ?? Environment.ProcessorCount, 1, Environment.ProcessorCount);

        // The collection has to be writable and the shape has to have a puzzle type to be stored
        // against. Both are cheap to ask now, and both are ways in which every store the run made
        // would fail identically.
        using (var scope = scopes.CreateScope())
        {
            var editor = scope.ServiceProvider.GetRequiredService<LibraryEditor>();
            await editor.EnsureWritableCollectionAsync(collectionId, cancellationToken);
            await editor.RequireTypeForGeometryAsync(request.GeometryId, cancellationToken);
        }

        lock (_gate)
        {
            if (_state.Running)
                throw new InvalidOperationException(
                    "A generating run is already going. Stop it before starting another.");

            _cancellation = new CancellationTokenSource();

            var state = new State
            {
                Running = true,
                GeometryId = request.GeometryId,
                CollectionId = collectionId,
                PerDifficulty = request.Count,
                Workers = workers,
                StartedAt = DateTimeOffset.UtcNow,
                Clock = Stopwatch.StartNew()
            };

            foreach (string target in targets)
                state.Targets[target] = request.Count;

            _state = state;

            var cancellation = _cancellation;
            _ = Task.Run(() => RunAsync(state, cancellation), CancellationToken.None);

            return state.ToDto();
        }
    }

    /// <summary>
    /// Asks the run to stop, and makes sure it does.
    /// <para>
    /// The token reaches the solve a worker is inside, so leaving off is a matter of milliseconds in
    /// the ordinary case rather than of however long the measurement in hand had left. Where it is
    /// not, <see cref="StopGrace"/> later the run says it is over regardless and the stragglers are
    /// left to notice in their own time. What was stored is kept.
    /// </para>
    /// </summary>
    public GenerationRunDto Stop()
    {
        State state;

        lock (_gate)
        {
            if (!_state.Running)
                return _state.ToDto();

            state = _state;
            state.Stopping = true;
            _cancellation?.Cancel();
        }

        // Detached on purpose: the caller is an HTTP request that has to answer now, and what it
        // answers is "stopping". Abandoning is idempotent and checks that this is still the run it
        // was scheduled for, so a second press only schedules a second harmless deadline.
        _ = Task.Delay(StopGrace).ContinueWith(
            _ => Abandon(state),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        lock (_gate)
            return state.ToDto();
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// The levels a request asks for, easiest first and without repeats. Empty when it asks for
    /// nothing in particular, which is the run that keeps the first puzzle it makes.
    /// <para>
    /// Both spellings are accepted and mean the same thing: <c>Difficulty</c> is the single target
    /// the api took before a run could have several, and <c>Difficulties</c> is the list. A target
    /// is matched as the word a rating would be <i>labelled</i> with rather than as a level, because
    /// that is what a person picking one is looking at. It comes to the same thing for the four
    /// solvable levels and it matters for <c>machine</c>, which is what both a solve that had to
    /// guess and one that did not finish are called.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">One of the words is not a difficulty.</exception>
    private static IReadOnlyList<string> ParseTargets(GenerationRequestDto request)
    {
        var levels = new List<SolverStrategyLevel>();

        foreach (string word in Asked(request))
        {
            if (!Enum.TryParse<SolverStrategyLevel>(word, ignoreCase: true, out var level) ||
                level == SolverStrategyLevel.Undefined)
            {
                throw new ArgumentException(
                    $"'{word}' is not a difficulty that can be generated. Use one of " +
                    $"{string.Join(", ", Levels)}, or nothing at all for whatever turns up.");
            }

            if (!levels.Contains(level))
                levels.Add(level);
        }

        return [.. levels.Order().Select(l => l.ToString().ToLowerInvariant())];

        static IEnumerable<string> Asked(GenerationRequestDto request)
        {
            if (request.Difficulty is { Length: > 0 } single)
                yield return single;

            foreach (string word in request.Difficulties ?? [])
            {
                if (word is { Length: > 0 })
                    yield return word;
            }
        }
    }

    /// <summary>The difficulties a run can be asked for, easiest first.</summary>
    private static IEnumerable<string> Levels =>
        Enum.GetValues<SolverStrategyLevel>()
            .Where(l => l != SolverStrategyLevel.Undefined)
            .Select(l => l.ToString().ToLowerInvariant());

    /// <summary>
    /// What a listing would call this solve.
    /// <para>
    /// The same rule <c>Rating.Label</c> follows, minus the <c>+</c> it adds for guessing — which is
    /// about backtracking rather than about level, and so is not something to ask for. Written from
    /// the level rather than from the hardest technique, so a run's target and a listing's
    /// <c>difficulty=</c> mean the same thing.
    /// </para>
    /// </summary>
    private static string Label(SolverStrategyLevel level, bool solved) =>
        solved ? level.ToString().ToLowerInvariant() : PuzzleLibrary.MachineDifficulty;

    /// <summary>
    /// Whether the run has everything it was asked for. Counted from what is in the collection
    /// rather than from what matched, so a grid the run had already made does not fill a slot. Call
    /// under <see cref="_gate"/>.
    /// </summary>
    private static bool Enough(State state) =>
        state.Targets.Count == 0
            ? state.Stored.Count >= state.PerDifficulty
            : state.Targets.All(t => state.MadeByDifficulty.GetValueOrDefault(t.Key) >= t.Value);

    /// <summary>
    /// Whether a puzzle that measured as <paramref name="label"/> still fills a slot. False for a
    /// level nobody asked for, and false for one whose quota is already full — which is what makes
    /// the rarest target decide when a run ends rather than the commonest. Call under
    /// <see cref="_gate"/>.
    /// </summary>
    private static bool Wants(State state, string label) =>
        state.Targets.Count == 0
            ? state.Stored.Count < state.PerDifficulty
            : state.Targets.TryGetValue(label, out int wanted) &&
              state.MadeByDifficulty.GetValueOrDefault(label) < wanted;

    private async Task RunAsync(State state, CancellationTokenSource cancellation)
    {
        // Which run produced a puzzle is worth being able to ask later, and SourceRef is where the
        // store keeps that — the same place `multisudoku generate` writes it.
        string reference = $"builder:{DateTime.UtcNow:yyyyMMdd-HHmmss}";

        await Task.WhenAll(Enumerable.Range(0, state.Workers).Select(_ => Task.Run(
            () => WorkAsync(state, reference, cancellation),
            CancellationToken.None)));

        lock (_gate)
        {
            // Already false when the stop deadline got here first, and then this is a straggler
            // reporting to a run that has been over for a while. Its counters are its own object,
            // so there is nothing of a later run's to overwrite.
            if (state.Running)
                Finish(state, abandoned: false);
        }
    }

    /// <summary>
    /// Declares the run over on the stop deadline, whatever its workers are still doing.
    /// <para>
    /// Idempotent, and tied to the run it was scheduled for: a deadline that arrives after the
    /// workers finished on their own, or after another run has started, does nothing.
    /// </para>
    /// </summary>
    private void Abandon(State state)
    {
        lock (_gate)
        {
            if (!state.Running || !ReferenceEquals(_state, state))
                return;

            Finish(state, abandoned: true);
        }
    }

    /// <summary>Writes down how a run ended. Call under <see cref="_gate"/>.</summary>
    private static void Finish(State state, bool abandoned)
    {
        state.Running = false;
        state.Stopping = false;
        state.Abandoned = abandoned;
        state.FinishedAt = DateTimeOffset.UtcNow;
        state.Outcome = state.Error is not null ? "Failed"
            : Enough(state) ? "Completed"
            : "Stopped";
        state.Clock?.Stop();
    }

    /// <summary>
    /// What a worker does when it cannot go on: says so once, and stops the rest.
    /// <para>
    /// Letting the exception out of the worker instead would be too late to act on. Whatever it was
    /// — a store that will not take a row, a shape that cannot be built — is going to stop the next
    /// attempt the same way, and <c>Task.WhenAll</c> does not report a fault until every other
    /// worker has finished: on a target that is out of reach, that is never.
    /// </para>
    /// </summary>
    private void Fail(State state, CancellationTokenSource cancellation, Exception ex)
    {
        // The innermost message, because the outer one is usually the layer that caught it: EF's
        // "an error occurred while saving the entity changes" says nothing a reader could act on,
        // and the SQLite message underneath it says exactly what went wrong.
        var cause = ex;
        while (cause.InnerException is not null)
            cause = cause.InnerException;

        lock (_gate)
            state.Error ??= cause.Message;

        Cancel(cancellation);
    }

    /// <summary>
    /// Calls the workers off, whatever it is they are doing.
    /// <para>
    /// Three things use this and they are not all failures: a stop, a worker that cannot go on, and
    /// — the one that is easy to miss — a run that has everything it was asked for. See
    /// <see cref="AttemptsAsync"/> for why finishing has to cancel like the other two do.
    /// </para>
    /// </summary>
    private static void Cancel(CancellationTokenSource cancellation)
    {
        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // the run was already over
        }
    }

    /// <summary>
    /// One core's worth of the run: generate, measure, keep it if it matched, and again.
    /// <para>
    /// The solver is rented once for the whole worker rather than once per attempt. It is what the
    /// geometry was precomputed into, it carries the random source the attempts come out of, and it
    /// cannot be shared with the worker on the next core — so one each, given back at the end.
    /// </para>
    /// </summary>
    private async Task WorkAsync(State state, string reference, CancellationTokenSource cancellation)
    {
        try
        {
            await AttemptsAsync(state, reference, cancellation);
        }
        catch (OperationCanceledException)
        {
            // Called off, which is not a failure — what was made is kept. Thrown out of the solve
            // and out of the generator as well as from between attempts, so this is the ordinary
            // way both a stop and a finished run land on a worker that is mid-puzzle.
        }
        catch (Exception ex)
        {
            Fail(state, cancellation, ex);
        }
    }

    /// <summary>The loop itself, so that <see cref="WorkAsync"/> is only about how it can end.</summary>
    private async Task AttemptsAsync(State state, string reference, CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;

        using var lease = solvers.Rent(state.GeometryId);
        var symbols = catalog.GetSymbols(state.GeometryId);

        // One sequence per way this run can make a puzzle: a digger for each level it was asked for
        // that can be aimed at, and the old sampler for expert and for a run that asked for nothing
        // in particular. Held open rather than restarted per attempt — neither keeps state between
        // puzzles, but a digger builds a technique catalogue when it starts.
        using var sampled = lease.Solver.CreateRandom(symbols, cancellationToken: token).GetEnumerator();
        var directed = new Dictionary<string, IEnumerator<MultiSudoku>>();

        foreach (var level in Directed)
        {
            string label = level.ToString().ToLowerInvariant();
            if (state.Targets.ContainsKey(label))
            {
                directed[label] = lease.Solver
                    .CreateTargeted(symbols, level, cancellationToken: token)
                    .GetEnumerator();
            }
        }

        try
        {
            int turn = 0;

            while (true)
            {
                if (token.IsCancellationRequested || Done(state))
                    return;

                // Round-robin over the levels still outstanding, so that a run asked for a beginner and
                // an expert works on both rather than finishing the cheap one and then starting the
                // search for the dear one.
                var source = Source(state, directed, sampled, turn++);

                if (!source.MoveNext())
                    return;

                var candidate = source.Current;

                // A full-strength solve, whatever was asked for. Holding the solver below Expert would
                // measure what the run was allowed to do rather than what the puzzle costs, and the
                // rating about to be stored has to be the one every other part of the system would
                // arrive at — the same rule PuzzleService.Analyze keeps when it decides what to remember.
                //
                // Cancellable, unlike every other solve in the application: this one's answer is thrown
                // away the moment the run is stopped, so there is nothing to be gained by finishing it,
                // and on a large figure a single measurement is minutes of a stop nobody can see.
                var strategy = new HumanStrategy(SolverStrategyLevel.Expert, includeBacktracking: true)
                {
                    Cancellation = token
                };
                var measured = new MultiSudoku(candidate, "generated");

                var clock = Stopwatch.StartNew();
                measured.Apply(strategy);
                double elapsed = clock.Elapsed.TotalMilliseconds;

                // the word a listing would show this puzzle under, so that what a run reports seeing and
                // what a filter would afterwards find are the same vocabulary
                string label = Label(
                    SolveMetrics.From(strategy).Level, measured.SolutionState == SolutionState.Solved);

                bool keep;
                lock (_gate)
                {
                    state.Attempts++;
                    state.Seen[label] = state.Seen.GetValueOrDefault(label) + 1;
                    keep = Wants(state, label);
                }

                // A level nobody asked for, or one whose quota is already full. Both are discarded the
                // same way, which is what "exactly as many of each as were asked for" comes down to.
                if (!keep)
                    continue;

                // Not cancellable once begun, and not concurrent: a stop must not leave a row without
                // the rating that belongs to it, and two of these at once race each other into the
                // store. Whether to begin at all is another matter — past a stop there is nothing worth
                // writing, and past the stop deadline the run has already reported itself over.
                await _store.WaitAsync(CancellationToken.None);
                try
                {
                    if (token.IsCancellationRequested)
                        return;

                    // Asked again here, holding the lock, and this is what keeps a run to its counts. As
                    // many cores as the machine has are part-way through an attempt when the last puzzle
                    // of a level is stored, and every one of them that matched arrives at this line
                    // believing it is the one that filled the quota.
                    lock (_gate)
                        keep = Wants(state, label);

                    if (!keep)
                        continue;

                    using var scope = scopes.CreateScope();
                    var editor = scope.ServiceProvider.GetRequiredService<LibraryEditor>();

                    // Stored with the measurement that decided it matched. Rating it afterwards would
                    // spend the dearest part of the run twice over to reach a number already in hand.
                    var saved = await editor.SavePuzzleAsync(
                        state.CollectionId,
                        new SavePuzzleRequestDto(state.GeometryId, candidate.AsString(PuzzleMapper.BlankChar)),
                        measured: new Measurement(strategy, measured.SolutionState, elapsed),
                        sourceName: Data.PuzzleWriter.SourceName,
                        sourceRef: reference,
                        cancellationToken: CancellationToken.None);

                    bool finished;
                    lock (_gate)
                    {
                        // Identity is the content, so a grid this run has already made is the same
                        // puzzle and not a second row. On a 9x9 that never happens; on a 4x4 there are
                        // few enough minimal puzzles that it happens constantly, and counting one as
                        // made would promise a collection ten puzzles larger than it got — and would
                        // fill a quota with a puzzle that is not there twice.
                        if (state.Stored.Add(saved.Id))
                        {
                            state.PuzzleIds.Add(saved.Id);
                            state.MadeByDifficulty[label] = state.MadeByDifficulty.GetValueOrDefault(label) + 1;
                        }
                        else
                        {
                            state.Repeats++;
                        }

                        finished = Enough(state);
                    }

                    // That was the last one, so every other core is part-way through a puzzle nobody
                    // needs. Calling them off is not a nicety: the loop below only asks whether the run
                    // is over *between* attempts, so without this the run goes on reporting itself
                    // running until the slowest worker finishes whatever it is generating — which on a
                    // clover is another minute after the panel has said 12 of 12. Finishing is
                    // cancellation like a stop is; it is just not a stop, so nothing is marked
                    // Stopping and the outcome still comes out Completed.
                    if (finished)
                        Cancel(cancellation);
                }
                finally
                {
                    _store.Release();
                }
            }
        }
        finally
        {
            foreach (var digger in directed.Values)
                digger.Dispose();
        }
    }

    /// <summary>
    /// Where the next attempt comes from: the digger for one of the levels still outstanding, or
    /// the sampler when that level cannot be dug for and when nothing in particular was asked.
    /// </summary>
    private IEnumerator<MultiSudoku> Source(
        State state, Dictionary<string, IEnumerator<MultiSudoku>> directed,
        IEnumerator<MultiSudoku> sampled, int turn)
    {
        string[] outstanding;

        lock (_gate)
        {
            outstanding =
            [
                .. state.Targets
                    .Where(t => state.MadeByDifficulty.GetValueOrDefault(t.Key) < t.Value)
                    .Select(t => t.Key)
            ];
        }

        if (outstanding.Length == 0)
            return sampled;

        string label = outstanding[(turn % outstanding.Length + outstanding.Length) % outstanding.Length];

        return directed.TryGetValue(label, out var digger) ? digger : sampled;
    }

    /// <summary>
    /// Whether this worker has nothing left to do. Takes the lock, which <see cref="Enough"/> does
    /// not — it is also called from inside it.
    /// </summary>
    private bool Done(State state)
    {
        lock (_gate)
            return Enough(state);
    }

    private class State
    {
        public bool Running;
        public bool Stopping;
        public bool Abandoned;
        public string GeometryId = "";
        public string CollectionId = "";

        /// <summary>How many of each wanted level, or how many in total when none is wanted.</summary>
        public int PerDifficulty;

        /// <summary>The wanted levels and the quota on each, easiest first. Empty for "anything".</summary>
        public readonly Dictionary<string, int> Targets = [];

        /// <summary>How many of each level have been kept, counted against <see cref="Targets"/>.</summary>
        public readonly Dictionary<string, int> MadeByDifficulty = [];
        public int Attempts;
        public int Repeats;
        public int Workers;
        public readonly Dictionary<string, int> Seen = [];
        public readonly List<string> PuzzleIds = [];

        /// <summary>The same ids as a set, so "have we made this one already?" is one lookup.</summary>
        public readonly HashSet<string> Stored = [];
        public DateTimeOffset? StartedAt;
        public DateTimeOffset? FinishedAt;
        public Stopwatch? Clock;
        public string? Outcome;
        public string? Error;

        public GenerationRunDto ToDto()
        {
            double elapsed = Clock?.Elapsed.TotalMilliseconds ?? 0;
            double minutes = elapsed / 60_000;
            int made = PuzzleIds.Count;

            return new GenerationRunDto(
                Running, Stopping, GeometryId,

                // The single target when there is exactly one, which is what a run asked for one
                // level has always reported and what the wire carried before a run could have
                // several.
                Difficulty: Targets.Count == 1 ? Targets.Keys.First() : null,
                Difficulties: [.. Targets.Keys],
                PerDifficulty,
                CollectionId,
                Wanted: Targets.Count == 0 ? PerDifficulty : PerDifficulty * Targets.Count,
                Made: made,
                MadeByDifficulty: new Dictionary<string, int>(MadeByDifficulty),
                Attempts, Repeats, Workers,
                Seen: new Dictionary<string, int>(Seen),
                PuzzleIds: [.. PuzzleIds],
                StartedAt, FinishedAt, elapsed,
                PerMinute: minutes > 0 ? Math.Round(made / minutes, 1) : 0,
                Outcome, Abandoned, Error);
        }
    }

    #endregion
}
