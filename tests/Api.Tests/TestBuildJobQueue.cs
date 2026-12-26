namespace SudokuLib.Api.Tests;

/// <summary>
/// Building as a job that can be stopped.
/// <para>
/// The point is not that the work happens elsewhere — it is that a person who has watched thirty
/// seconds go by has a way out. So what these check is the stop: that the token reaches the
/// generator's loops, that the job says <c>Cancelled</c> rather than failing, and that nothing is
/// left running behind it.
/// </para>
/// </summary>
public class TestBuildJobQueue
{
    #region Fields

    private readonly GeometryCatalog _catalog = new();
    private readonly BuildJobQueue _jobs;

    /// <summary>Longest a test here waits for a job to reach a state, before calling it stuck.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(60);

    public TestBuildJobQueue() =>
        _jobs = new BuildJobQueue(new PuzzleService(_catalog, new SolverPool(_catalog)));

    #endregion
    #region Tests

    [Fact]
    public async Task TestAStartedBuildFinishesAndCarriesItsResult()
    {
        var started = _jobs.Start(new BuildRequestDto("standard-9x9", new string('0', 81)));

        started.Status.Should().BeOneOf("Pending", "Running");
        started.Result.Should().BeNull("a job answers before the work is done");

        var done = await Settled(started.Id);

        done.Status.Should().Be("Succeeded");
        done.Result!.AddedClues.Should().BePositive();
        done.Result.Puzzle.Givens.Should().HaveCount(done.Result.AddedClues,
            "an empty board had nothing on it, so every clue is one the build put there");
    }

    /// <summary>
    /// The one that matters: a build of an empty 5-cross runs for tens of seconds, and stopping it
    /// has to end it rather than merely stop somebody watching.
    /// </summary>
    [Fact]
    public async Task TestAStoppedBuildEndsAsCancelled()
    {
        var started = _jobs.Start(new BuildRequestDto("cross5-9x9", new string('0', 369)));

        _jobs.Cancel(started.Id).Should().NotBeNull();

        var done = await Settled(started.Id);

        done.Status.Should().Be("Cancelled", "a stopped search is not a failed one");
        done.Result.Should().BeNull();
        done.Error.Should().BeNull("nothing went wrong; somebody changed their mind");
    }

    [Fact]
    public async Task TestStoppingAFinishedBuildLeavesItsAnswerAlone()
    {
        var started = _jobs.Start(new BuildRequestDto("standard-4x4", new string('0', 16)));
        var done = await Settled(started.Id);
        done.Status.Should().Be("Succeeded");

        _jobs.Cancel(started.Id)!.Status.Should().Be("Succeeded");
        _jobs.Get(started.Id)!.Result.Should().NotBeNull();
    }

    [Fact]
    public void TestStoppingAJobNobodyStartedIsNotFound()
    {
        _jobs.Cancel("no-such-job").Should().BeNull();
        _jobs.Get("no-such-job").Should().BeNull();
    }

    /// <summary>
    /// A malformed request is reported to the caller who made it, not to whoever polls afterwards:
    /// answering 202 for a request that cannot possibly succeed hides the mistake behind a job id.
    /// </summary>
    [Fact]
    public void TestAMalformedRequestFailsWhileTheCallerIsStillListening()
    {
        var start = () => _jobs.Start(new BuildRequestDto("standard-9x9", "123"));

        start.Should().Throw<ArgumentException>();
    }

    #endregion
    #region Private and protected members

    /// <summary>The job once it has stopped moving, or a failure saying it never did.</summary>
    private async Task<JobDto<BuildResultDto>> Settled(string id)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();

        while (clock.Elapsed < _patience)
        {
            var job = _jobs.Get(id);
            job.Should().NotBeNull("a running job is never evicted");

            if (job!.Status is not ("Pending" or "Running"))
                return job;

            await Task.Delay(20);
        }

        throw new TimeoutException($"Job {id} was still running after {_patience.TotalSeconds:0} s.");
    }

    #endregion
}
