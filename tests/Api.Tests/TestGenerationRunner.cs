using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SudokuLib.Data;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// The run that makes puzzles of a wanted difficulty.
/// <para>
/// What is worth pinning is not that the generator generates — <c>SimpleMultiSolver</c> is tested
/// for that — but the three properties that make an unbounded search usable: everything it keeps
/// really is what was asked for, it keeps exactly as many as were asked for however many cores
/// raced to the last one, and it can be stopped without losing what it already stored.
/// </para>
/// <para>
/// The tests that have to finish ask for <i>any</i> difficulty, which the first attempt always
/// matches. A target is a search with no bound on it, so a test that waited for one would be a test
/// that sometimes waits for ever.
/// </para>
/// </summary>
public class TestGenerationRunner : IDisposable
{
    #region Fields

    /// <summary>
    /// The smallest shape there is. A 4x4 is generated and solved in well under a millisecond, so a
    /// run of them is over before a test notices.
    /// </summary>
    private const string _small = "standard-4x4";

    private readonly string _path;
    private readonly ServiceProvider _services;
    private readonly GenerationRunner _runner;
    private readonly GeometryCatalog _catalog = new();

    public TestGenerationRunner()
    {
        _path = Path.Combine(Path.GetTempPath(), $"multisudoku-gen-{Guid.NewGuid():N}.db");

        var services = new ServiceCollection();
        services.AddDbContext<PuzzleDbContext>(
            options => options.UseSqlite(PuzzleDatabase.ConnectionString(_path)),
            ServiceLifetime.Scoped);

        services.AddSingleton(_catalog);
        services.AddSingleton<SolverPool>();
        services.AddSingleton<PuzzleService>();
        services.AddScoped<PuzzleLibrary>();
        services.AddScoped<LibraryEditor>();

        _services = services.BuildServiceProvider();

        using (var scope = _services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<PuzzleDbContext>();
            context.Database.Migrate();
            CatalogueSeed.ApplyAsync(context).GetAwaiter().GetResult();
        }

        _runner = new GenerationRunner(
            _services.GetRequiredService<IServiceScopeFactory>(),
            _catalog,
            _services.GetRequiredService<SolverPool>());
    }

    public void Dispose()
    {
        _runner.Stop();
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        _services.Dispose();
        PuzzleDatabase.ReleaseConnections(_path);

        foreach (string file in new[] { _path, _path + "-wal", _path + "-shm" })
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
    #region Tests

    [Fact]
    public void TestNothingIsRunningToBeginWith()
    {
        var status = _runner.Status;

        status.Running.Should().BeFalse();
        status.Made.Should().Be(0);
        status.Outcome.Should().BeNull();
    }

    [Fact]
    public async Task TestARunMakesWhatWasAskedForAndStoresIt()
    {
        await _runner.StartAsync(new GenerationRequestDto(_small, Count: 3));
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        var status = _runner.Status;

        status.Outcome.Should().Be("Completed");
        status.Made.Should().Be(3);
        status.PuzzleIds.Should().HaveCount(3);
        status.Attempts.Should().BeGreaterThanOrEqualTo(3);

        (await StoredAsync()).Should().Be(3);
    }

    [Fact]
    public async Task TestEveryCoreIsPutToWorkAndTheyStopAtTheCountBetweenThem()
    {
        // The last matches land together on as many cores as there are, and each worker believes it
        // is the one that finished the run. One puzzle too many per core is what claiming the slot
        // before the store exists to prevent.
        await _runner.StartAsync(new GenerationRequestDto(_small, Count: 1));
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        var status = _runner.Status;

        status.Workers.Should().Be(Environment.ProcessorCount);
        status.Made.Should().Be(1);

        (await StoredAsync()).Should().Be(1);
    }

    [Fact]
    public async Task TestARunUsesNoMoreCoresThanTheMachineHas()
    {
        await _runner.StartAsync(new GenerationRequestDto(_small, Count: 1, Workers: 500));
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        _runner.Status.Workers.Should().Be(Environment.ProcessorCount);
    }

    [Fact]
    public async Task TestEverythingKeptIsRatedAtTheDifficultyThatWasAskedFor()
    {
        // Started rather than waited on: a target has no bound on how long it takes to hit, and on a
        // 4x4 it may never be hit at all. The property being pinned holds either way — whatever the
        // run did keep is what was asked for.
        await _runner.StartAsync(new GenerationRequestDto(_small, "beginner", Count: 2));
        Thread.Sleep(2000);
        _runner.Stop();
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        var status = _runner.Status;
        status.Difficulty.Should().Be("beginner");
        status.Attempts.Should().BeGreaterThan(0, "two seconds of 4x4s is a great many attempts");

        foreach (string id in status.PuzzleIds)
        {
            var stored = await FindAsync(id);

            stored!.Rating.Should().NotBeNull("a run stores the measurement that decided it matched");
            stored.Rating!.Level.Should().Be("Beginner");
            stored.Rating.Current.Should().BeTrue("it was measured by the catalogue that is running");
        }
    }

    [Fact]
    public async Task TestACountIsPerDifficultyRatherThanAcrossThem()
    {
        // The levels do not turn up equally often, so a count shared between them is a count the
        // commonest one spends: ten puzzles asked for as "beginner or expert" would be ten
        // beginners and a finished run. Each level carries the whole count instead.
        await _runner.StartAsync(new GenerationRequestDto(
            _small, Count: 3, Difficulties: ["expert", "beginner"]));

        var status = _runner.Status;

        status.PerDifficulty.Should().Be(3);
        status.Wanted.Should().Be(6);
        status.Difficulties.Should().Equal(["beginner", "expert"], "they are reported easiest first");
        status.Difficulty.Should().BeNull("there is no single difficulty when several were asked for");

        _runner.Stop();
        WaitUntilIdle(TimeSpan.FromSeconds(60));
    }

    [Fact]
    public async Task TestNothingIsKeptBeyondTheQuotaOfItsOwnDifficulty()
    {
        // Every level at once, so that the common ones fill up early and the run goes on for the
        // rare ones — which is where a match that is no longer wanted has to be discarded rather
        // than stored. Started and stopped rather than waited on: expert on a 4x4 never arrives.
        await _runner.StartAsync(new GenerationRequestDto(
            _small, Count: 2, Difficulties: ["beginner", "intermediate", "advanced", "expert", "machine"]));

        Thread.Sleep(2000);
        _runner.Stop();
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        var status = _runner.Status;

        status.Attempts.Should().BeGreaterThan(0, "two seconds of 4x4s is a great many attempts");
        status.MadeByDifficulty.Values.Should().OnlyContain(
            made => made <= 2, "a level's quota is the most that can be kept of it");
        status.MadeByDifficulty.Keys.Should().BeSubsetOf(status.Difficulties);

        // the two ways of counting what a run made, which a quota letting one extra through would
        // leave disagreeing
        status.MadeByDifficulty.Values.Sum().Should().Be(status.Made);
        (await StoredAsync()).Should().Be(status.Made);
    }

    [Fact]
    public async Task TestALevelTheShapeNeverProducesKeepsNothing()
    {
        // No 4x4 is ever expert. What that looks like is the point: attempts climb, the breakdown
        // fills up, and nothing is kept — which is the same thing a merely rare target looks like,
        // and why the run reports what it saw instead of failing.
        await _runner.StartAsync(new GenerationRequestDto(_small, Count: 1, Difficulties: ["expert"]));

        Thread.Sleep(1000);
        _runner.Stop();
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        var status = _runner.Status;

        status.Attempts.Should().BeGreaterThan(0);
        status.Made.Should().Be(0);
        status.Outcome.Should().Be("Stopped");
        status.Seen.Should().NotContainKey("expert");
    }

    [Fact]
    public async Task TestAFinishedRunDoesNotWaitOutTheCoresStillGenerating()
    {
        // One of anything, so the first attempt to reach the store matches and the run has what it
        // was asked for — while the other fifteen cores are part-way through a puzzle nobody needs.
        //
        // Finishing has to call them off, and before it did the run went on reporting itself
        // running for as long as the slowest of them took: the panel read "4 of 4" with the Stop
        // button still showing, and on a clover that lasted ten minutes. The loop only asks whether
        // the run is over *between* attempts, so a worker inside one never sees it.
        await _runner.StartAsync(new GenerationRequestDto("cross5-9x9", Count: 1));

        var clock = Stopwatch.StartNew();
        TimeSpan? stored = null;

        while (clock.Elapsed < TimeSpan.FromSeconds(60))
        {
            var polled = _runner.Status;

            // Read before the running test, so the last poll of a run that finished between two of
            // them still credits the moment it was done rather than missing it.
            if (stored is null && polled.Made >= polled.Wanted)
                stored = clock.Elapsed;

            if (!polled.Running)
                break;

            Thread.Sleep(25);
        }

        var status = _runner.Status;

        status.Running.Should().BeFalse();
        status.Outcome.Should().Be("Completed");
        status.Abandoned.Should().BeFalse("it finished rather than being called off on a deadline");

        stored.Should().NotBeNull("the run stored what it was asked for");
        (clock.Elapsed - stored!.Value).Should().BeLessThan(
            TimeSpan.FromSeconds(2),
            "a run with everything it was asked for calls the other cores off rather than waiting " +
            "out the puzzles they are generating — one of those is several seconds on this shape");
    }

    [Fact]
    public async Task TestAStopIsOverWithinTheDeadlineHoweverLongTheMeasurementWouldHaveTaken()
    {
        // The complaint this exists for: on a large figure one human solve is minutes, and a stop
        // that waited out the measurement in hand sat saying "Stopping…" for all of them. The token
        // now reaches into the solve, and past StopGrace the run is declared over regardless — so
        // whichever of the two gets there first, the button means something. A 5-cross is the
        // largest shape a test can reach and is already far too slow to stop the old way.
        await _runner.StartAsync(new GenerationRequestDto("cross5-9x9", "expert", Count: GenerationRunner.MaxCount));
        Thread.Sleep(500);

        var clock = Stopwatch.StartNew();
        _runner.Stop();

        var allowed = GenerationRunner.StopGrace + TimeSpan.FromSeconds(5);
        WaitUntilIdle(allowed);

        clock.Elapsed.Should().BeLessThan(
            allowed, "a stop is bounded by the deadline rather than by the puzzle in hand");
        _runner.Status.Stopping.Should().BeFalse("a run that is over is not still stopping");
    }

    [Fact]
    public async Task TestWhatTheAttemptsTurnedOutToBeIsReported()
    {
        await _runner.StartAsync(new GenerationRequestDto(_small, Count: 4));
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        var status = _runner.Status;

        // the breakdown is what tells a target that is producing nothing apart from one that cannot
        // be met at all, so it has to account for every attempt
        status.Seen.Values.Sum().Should().Be(status.Attempts);
        status.Seen.Keys.Should().OnlyContain(k => k == k.ToLowerInvariant());
    }

    [Fact]
    public async Task TestStoppingKeepsWhatWasAlreadyMade()
    {
        await _runner.StartAsync(new GenerationRequestDto(_small, Count: GenerationRunner.MaxCount));
        Thread.Sleep(500);
        _runner.Stop();
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        var status = _runner.Status;
        status.Running.Should().BeFalse();
        status.Outcome.Should().Be("Stopped");
        status.Made.Should().BeLessThan(GenerationRunner.MaxCount);

        // Hundreds of stores from as many cores as the machine has, which is what this run is
        // really exercising. Storing a puzzle is three check-then-insert pairs — the source row,
        // the collection, the content hash — and every worker reaching the first of them together
        // is a UNIQUE constraint failure and a dead run, until the stores are taken in turn.
        status.Error.Should().BeNull();

        (await StoredAsync()).Should().Be(status.Made);
    }

    [Fact]
    public async Task TestMakingTheSameGridTwiceIsOnePuzzleAndNotTwo()
    {
        // Identity is the content, so a grid a run has already made is the same row rather than a
        // second one, and counting it as made would promise a collection larger than the one that
        // turned up. A 4x4 is small enough for that to happen — not on every run, which is why what
        // is pinned here is the invariant rather than the repeat: what the run says it made is what
        // is in the collection, however many times it drew the same grid.
        await _runner.StartAsync(new GenerationRequestDto(_small, Count: GenerationRunner.MaxCount));
        Thread.Sleep(1500);
        _runner.Stop();
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        var status = _runner.Status;

        status.PuzzleIds.Should().OnlyHaveUniqueItems();
        status.Made.Should().Be(status.PuzzleIds.Count);
        status.Repeats.Should().BeGreaterThanOrEqualTo(0);

        // the two ways of counting the same thing, which is what a repeat used to make disagree
        (await StoredAsync()).Should().Be(status.Made);
    }

    [Fact]
    public async Task TestTwoRunsCannotGoAtOnce()
    {
        await _runner.StartAsync(new GenerationRequestDto(_small, Count: GenerationRunner.MaxCount));

        // a second run would compete for the cores the first is already using
        var again = () => _runner.StartAsync(new GenerationRequestDto(_small, Count: 1));
        await again.Should().ThrowAsync<InvalidOperationException>();

        _runner.Stop();
        WaitUntilIdle(TimeSpan.FromSeconds(60));
    }

    [Fact]
    public async Task TestAnUnknownShapeIsRefusedBeforeAnythingStarts()
    {
        var start = () => _runner.StartAsync(new GenerationRequestDto("no-such-shape"));

        await start.Should().ThrowAsync<KeyNotFoundException>();
        _runner.Status.Running.Should().BeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(GenerationRunner.MaxCount + 1)]
    public async Task TestACountNobodyMeantIsRefused(int count)
    {
        var start = () => _runner.StartAsync(new GenerationRequestDto(_small, Count: count));

        await start.Should().ThrowAsync<ArgumentException>();
    }

    [Theory]
    [InlineData("beginner")]
    [InlineData("expert")]
    [InlineData("machine")]
    [InlineData("MACHINE")]
    public async Task TestEveryWordARatingIsLabelledWithCanBeAskedFor(string difficulty)
    {
        // the vocabulary is the one a listing is filtered by, machine included: a puzzle nothing in
        // the catalogue cracks is a thing to want, not a mistake
        await _runner.StartAsync(new GenerationRequestDto(_small, difficulty, Count: 1));

        _runner.Status.Difficulty.Should().Be(difficulty.ToLowerInvariant());

        _runner.Stop();
        WaitUntilIdle(TimeSpan.FromSeconds(60));
    }

    [Fact]
    public async Task TestAWordThatIsNotADifficultyIsRefused()
    {
        var start = () => _runner.StartAsync(new GenerationRequestDto(_small, "fiendish"));

        await start.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestAnImportersCollectionIsRefusedBeforeAnythingStarts()
    {
        using (var scope = _services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<PuzzleDbContext>();
            context.Collections.Add(new Data.Entities.Collection
            {
                Id = "imported",
                Name = "Imported",
                Editable = false,
                CreatedAt = DateTimeOffset.UtcNow
            });
            await context.SaveChangesAsync();
        }

        var start = () => _runner.StartAsync(
            new GenerationRequestDto(_small, Count: 1, CollectionId: "imported"));

        await start.Should().ThrowAsync<InvalidOperationException>();
        _runner.Status.Running.Should().BeFalse();
    }

    /// <summary>
    /// The tests above start a target and stop it rather than waiting, because a target used to be
    /// an unbounded search. Below expert it is not one any more — the puzzle is dug down to the
    /// level rather than waited for — and these are the tests that say so, by doing the thing the
    /// others deliberately do not: asking for a difficulty and waiting for it.
    /// </summary>
    [Theory]
    [InlineData("beginner")]
    [InlineData("intermediate")]
    [InlineData("advanced")]
    public async Task TestATargetBelowExpertIsReachedRatherThanWaitedFor(string difficulty)
    {
        await _runner.StartAsync(new GenerationRequestDto("standard-9x9", difficulty, Count: 2));

        WaitUntilIdle(TimeSpan.FromSeconds(120));

        var status = _runner.Status;

        status.Outcome.Should().Be("Completed");
        status.Made.Should().Be(2);

        foreach (string id in status.PuzzleIds)
        {
            var stored = await FindAsync(id);
            stored!.Rating!.Level.Should().Be(difficulty[..1].ToUpperInvariant() + difficulty[1..]);
        }
    }

    /// <summary>
    /// The user's complaint, in the form the api sees it. Sampling for anything below expert on
    /// five overlapping grids used to be hopeless: every attempt costs a brute-force solution count
    /// per clue, and most attempts miss.
    /// </summary>
    [Fact]
    public async Task TestAnEasyCrossTargetFinishes()
    {
        await _runner.StartAsync(new GenerationRequestDto("cross5-6x6", "beginner", Count: 1));

        WaitUntilIdle(TimeSpan.FromSeconds(120));

        _runner.Status.Outcome.Should().Be("Completed");
        _runner.Status.Made.Should().Be(1);
    }

    [Fact]
    public async Task TestAnExpertTargetStillDiscardsItsMisses()
    {
        // Expert has no digger and reaches its target the old way, which is the one thing this
        // change had to leave alone. A 4x4 has no expert puzzle at all, so every attempt is a miss
        // and Seen is nothing but misses.
        await _runner.StartAsync(new GenerationRequestDto(_small, "expert", Count: 1));

        Thread.Sleep(2000);
        _runner.Stop();
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        var status = _runner.Status;

        status.Made.Should().Be(0);
        status.Attempts.Should().BeGreaterThan(0);
        status.Seen.Keys.Should().NotContain("expert", "a 4x4 has no expert puzzle to find");
    }

    #endregion
    #region Private and protected members

    private void WaitUntilIdle(TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;

        while (_runner.Status.Running && DateTimeOffset.UtcNow < deadline)
            Thread.Sleep(50);

        _runner.Status.Running.Should().BeFalse("the run should have finished within {0}", timeout);
    }

    private async Task<int> StoredAsync()
    {
        using var scope = _services.CreateScope();
        var library = scope.ServiceProvider.GetRequiredService<PuzzleLibrary>();

        var page = await library.ListAsync(
            new PuzzleFilterDto(CollectionId: LibraryEditor.DefaultUserCollectionId));

        return page.Total;
    }

    private async Task<PuzzleDto?> FindAsync(string publicId)
    {
        using var scope = _services.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<PuzzleLibrary>().FindAsync(publicId);
    }

    #endregion
}
