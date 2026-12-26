using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SudokuLib.Data;
using SudokuLib.Data.Repositories;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// The pass that rates everything without a current rating.
/// <para>
/// The property worth testing is not that it rates — <c>PuzzleAnalyser</c> is tested for that — but
/// that it can be stopped and started again without losing or repeating work, because over three
/// million puzzles it is going to be.
/// </para>
/// </summary>
public class TestRatingRunner : IDisposable
{
    #region Fields

    /// <summary>Nine 9x9 puzzles that fall to singles, so a run finishes fast.</summary>
    private static readonly string[] _easy =
    [
        "530070000600195000098000060800060003400803001700020006060000280000419005000080079",
        "020000000000600003074080000000003002080040010600500000000010780500009000000000040",
        "300000000050703008000028070700000043000000000003904105400300800100040000968000200",
        "302609005500730000000000900000940000000000109000057060000000000009003083800000000",
        "000000907000420180000705026100904000050000040000507009920108000034059000507000000",
        "000000012000035000000600070700000300000400800100000000000120000080000040050000600",
        "000000012400900000000000050070200000200000600000054000000000030009008700610000000",
        "000000039000001005003050800008090006070002000100400000009080050020000600400700000",
        "000000010400000000020000000000050407008000300001090000300400200050100000000806000",
    ];

    private readonly string _path;
    private readonly ServiceProvider _services;
    private readonly RatingRunner _runner;

    public TestRatingRunner()
    {
        _path = Path.Combine(Path.GetTempPath(), $"multisudoku-run-{Guid.NewGuid():N}.db");

        var services = new ServiceCollection();
        services.AddDbContext<PuzzleDbContext>(
            options => options.UseSqlite(PuzzleDatabase.ConnectionString(_path)),
            ServiceLifetime.Scoped);

        _services = services.BuildServiceProvider();

        using (var scope = _services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<PuzzleDbContext>();
            context.Database.Migrate();
            CatalogueSeed.ApplyAsync(context).GetAwaiter().GetResult();

            var writer = new PuzzleWriter(context);
            foreach (string values in _easy)
                writer.StoreAsync("classic-9x9", values, collectionId: "bulk",
                                  collectionName: "Bulk").GetAwaiter().GetResult();
        }

        _runner = new RatingRunner(_services.GetRequiredService<IServiceScopeFactory>());
    }

    public void Dispose()
    {
        _runner.Stop();
        WaitUntilIdle(TimeSpan.FromSeconds(30));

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
        status.Rated.Should().Be(0);
        status.Outcome.Should().BeNull();
    }

    [Fact]
    public void TestARunRatesEverythingAndReportsThatItFinished()
    {
        _runner.Start();
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        var status = _runner.Status;

        status.Running.Should().BeFalse();
        status.Outcome.Should().Be("Completed");
        status.Rated.Should().Be(_easy.Length);
        status.Remaining.Should().Be(0);

        Unrated().Should().Be(0);
    }

    [Fact]
    public void TestASecondRunFindsNothingLeftToDo()
    {
        _runner.Start();
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        // resumable means the queue is what has no rating, so a finished store is an empty queue
        _runner.Start();
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        _runner.Status.Rated.Should().Be(0);
        _runner.Status.Outcome.Should().Be("Completed");
    }

    [Fact]
    public void TestTwoRunsCannotGoAtOnce()
    {
        _runner.Start();

        // two passes over one queue would rate the same puzzles twice and finish no sooner
        var again = () => _runner.Start();
        again.Should().Throw<InvalidOperationException>();

        _runner.Stop();
        WaitUntilIdle(TimeSpan.FromSeconds(60));
    }

    [Fact]
    public void TestStoppingKeepsWhatWasRatedAndLeavesTheRest()
    {
        _runner.Start();
        _runner.Stop();
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        var status = _runner.Status;
        status.Running.Should().BeFalse();
        status.Outcome.Should().BeOneOf("Stopped", "Completed");

        // whatever it managed is kept: rated plus still-unrated accounts for every puzzle, so
        // nothing was lost and nothing was rated twice
        (status.Rated + Unrated()).Should().Be(_easy.Length);
    }

    [Fact]
    public void TestARunCarriesOnFromWhereTheLastOneStopped()
    {
        _runner.Start();
        _runner.Stop();
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        int afterFirst = Unrated();

        _runner.Start();
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        // this is the property that makes a run measured in days survivable
        Unrated().Should().Be(0).And.BeLessThanOrEqualTo(afterFirst);
    }

    [Fact]
    public void TestARunRatesOnEveryCoreUnlessToldOtherwise()
    {
        _runner.Start();
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        // the one thing here that scales with the machine, and the status has to say so: a pass
        // measured in days is worth knowing the width of
        _runner.Status.Workers.Should().Be(Environment.ProcessorCount);
    }

    [Fact]
    public void TestARunCanBeHeldToFewerCores()
    {
        // Asked for to leave the machine usable for something else, and never more than it has.
        _runner.Start(workers: 2);
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        var status = _runner.Status;

        status.Workers.Should().Be(Math.Min(2, Environment.ProcessorCount));
        status.Rated.Should().Be(_easy.Length, "fewer cores is slower, not less thorough");
        Unrated().Should().Be(0);
    }

    [Fact]
    public async Task TestARunCanBeScopedToOneCollection()
    {
        using (var scope = _services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<PuzzleDbContext>();
            await new PuzzleWriter(context)
                .StoreAsync("classic-9x9", _easy[0].Replace('5', '4'), collectionId: "elsewhere",
                            collectionName: "Elsewhere");
        }

        _runner.Start("bulk");
        WaitUntilIdle(TimeSpan.FromSeconds(60));

        _runner.Status.CollectionId.Should().Be("bulk");
        Unrated("bulk").Should().Be(0);
        Unrated("elsewhere").Should().Be(1);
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

    private int Unrated(string? collectionId = null)
    {
        using var scope = _services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<PuzzleDbContext>();

        return new PuzzleRepository(context)
            .CountNeedingRatingAsync(TechniqueMapper.CatalogueHash(), collectionId)
            .GetAwaiter().GetResult();
    }

    #endregion
}
