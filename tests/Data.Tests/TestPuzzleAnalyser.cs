using SudokuLib.Data.Seed;

namespace SudokuLib.Data.Tests;

public class TestPuzzleAnalyser
{
    private const string _catalogue = "catalogue-under-test";

    /// <summary>A 9x9 that falls to singles, so the test is about the plumbing and not the solver.</summary>
    private const string _easy =
        "530070000600195000098000060800060003400803001700020006060000280000419005000080079";

    [Fact]
    public async Task TestAnalysingFillsInTheSolutionAndTheRating()
    {
        using var db = await SeededDatabase();
        var puzzle = await Store(db, _easy);

        var report = await new PuzzleAnalyser(db.Context, _catalogue).AnalyseAsync(limit: 10);

        report.Rated.Should().Be(1);
        report.Solved.Should().Be(1);

        using var fresh = db.NewContext();
        var stored = fresh.Puzzles.Single(p => p.Id == puzzle.Id);

        stored.Solution.Should().NotBeNull();
        stored.Solution.Should().HaveLength(81);
        stored.Solution.Should().NotContain("0");
    }

    [Fact]
    public async Task TestTheRatingSaysWhichCatalogueMeasuredIt()
    {
        using var db = await SeededDatabase();
        await Store(db, _easy);

        await new PuzzleAnalyser(db.Context, _catalogue).AnalyseAsync(limit: 10);

        var rating = db.NewContext().Ratings.Single();

        rating.CatalogueHash.Should().Be(_catalogue);
        rating.EngineVersion.Should().NotBeEmpty();
        rating.Solved.Should().BeTrue();
        rating.Label.Should().NotBe("machine");
        rating.StepCount.Should().BePositive();
        rating.StrategyCounts.Should().NotBeEmpty();
    }

    [Fact]
    public async Task TestTheRatingCarriesTheNumbersBehindTheLevel()
    {
        using var db = await SeededDatabase();
        await Store(db, _easy);

        await new PuzzleAnalyser(db.Context, _catalogue).AnalyseAsync(limit: 10);

        var rating = db.NewContext().Ratings.Single();

        rating.MetricsVersion.Should().Be(Rating.CurrentMetricsVersion);
        rating.DeductionCount.Should().BeGreaterThan(0);
        rating.TotalScore.Should().BeGreaterThan(0);
        rating.MaxScore.Should().BeGreaterThan(0);
        rating.TechniqueCount.Should().BeGreaterThan(0);
        rating.Effort.Should().BeApproximately((double)rating.TotalScore / rating.DeductionCount, 1e-9);

        // the label is written from the combined level, which never falls below the techniques
        ((int)rating.Level).Should().BeGreaterThanOrEqualTo((int)rating.MaxLevel);
        rating.Label.Should().Be(rating.Level.ToString().ToLowerInvariant());

        // counting the ways forward is opt-in, and this run did not ask
        rating.MeanOptions.Should().BeNull();
        rating.MinOptions.Should().BeNull();
        rating.ForcedStepCount.Should().BeNull();
    }

    [Fact]
    public async Task TestTheWaysForwardAreMeasuredOnlyWhenAskedFor()
    {
        using var db = await SeededDatabase();
        await Store(db, _easy);

        await new PuzzleAnalyser(db.Context, _catalogue).AnalyseAsync(limit: 10, measureOptions: true);

        var rating = db.NewContext().Ratings.Single();

        rating.MeanOptions.Should().NotBeNull();
        rating.MinOptions.Should().BeGreaterThan(0);
        rating.ForcedStepCount.Should().NotBeNull();
    }

    [Fact]
    public async Task TestAPuzzleIsNotRatedTwiceByTheSameCatalogue()
    {
        using var db = await SeededDatabase();
        await Store(db, _easy);

        await new PuzzleAnalyser(db.Context, _catalogue).AnalyseAsync(limit: 10);
        var second = await new PuzzleAnalyser(db.Context, _catalogue).AnalyseAsync(limit: 10);

        second.Rated.Should().Be(0);
        db.NewContext().Ratings.Should().ContainSingle();
    }

    [Fact]
    public async Task TestReRatingAStaleRowMakesItCurrent()
    {
        using var db = await SeededDatabase();
        var puzzle = await Store(db, _easy);

        // A rating from the previous definition of the metrics, which is what the whole store looked
        // like the moment those columns were added. The row exists and the catalogue matches, so the
        // re-rate takes the update path rather than the insert one.
        var repository = new PuzzleRepository(db.Context);
        await repository.SaveRatingAsync(new Rating
        {
            PuzzleId = puzzle.Id,
            EngineVersion = "0.0.1",
            CatalogueHash = _catalogue,
            MetricsVersion = Rating.CurrentMetricsVersion - 1,
            Solved = true,
            MaxLevel = SolverStrategyLevel.Beginner,
            RatedAt = DateTimeOffset.UtcNow
        });

        var report = await new PuzzleAnalyser(db.Context, _catalogue).AnalyseAsync(limit: 10);
        report.Rated.Should().Be(1, "a stale row is work");

        using var fresh = db.NewContext();
        var stored = fresh.Ratings.Single();

        // The update path has to write every measured column, not the subset that existed before.
        // Leaving one behind leaves the row stale, so the queue hands the same puzzle back and a
        // bulk run walks the same batch for as long as it is allowed to.
        stored.MetricsVersion.Should().Be(Rating.CurrentMetricsVersion);
        stored.TotalScore.Should().BeGreaterThan(0);
        stored.DeductionCount.Should().BeGreaterThan(0);
        stored.MaxScore.Should().BeGreaterThan(0);
        stored.CellsLeft.Should().Be(0, "the easy puzzle solves, and the column has to be written");
        stored.EngineVersion.Should().NotBe("0.0.1");
        stored.StrategyApplications.Should().NotBeNullOrEmpty(
            "the row went in without the applications, and the update path has to write them");

        // The mask is the newest of those columns and the easiest to forget, because nothing else
        // reads it: the row went in without one, and a solve that finished has to leave one behind.
        stored.TechniqueMask.Should().NotBeNull();
        TechniqueBits.SlugsOf(stored.TechniqueMask!.Value).Should().BeEquivalentTo(
            stored.StrategyCounts.Keys.Select(TechniqueBits.SlugForName),
            "a mask that disagreed with the counts beside it would be worse than no mask");

        var again = await new PuzzleAnalyser(fresh, _catalogue).AnalyseAsync(limit: 10);
        again.Rated.Should().Be(0, "and the puzzle has to leave the queue");
    }

    [Fact]
    public async Task TestAChangedCatalogueBringsThePuzzleBackIntoTheQueue()
    {
        using var db = await SeededDatabase();
        await Store(db, _easy);

        await new PuzzleAnalyser(db.Context, _catalogue).AnalyseAsync(limit: 10);
        var after = await new PuzzleAnalyser(db.Context, "a-different-catalogue").AnalyseAsync(limit: 10);

        // this is the whole point of keying a rating by its catalogue: re-rating a technique does not
        // corrupt what is stored, it turns every existing rating into a work item
        after.Rated.Should().Be(1);
        db.NewContext().Ratings.Should().HaveCount(2);
    }

    [Fact]
    public async Task TestAPuzzleWithoutOneAnswerIsRatedButNotSolved()
    {
        using var db = await SeededDatabase();
        await Store(db, new string('0', 81));

        var report = await new PuzzleAnalyser(db.Context, _catalogue)
            .AnalyseAsync(limit: 10, includeBacktracking: false);

        report.Ambiguous.Should().Be(1);
        report.Solved.Should().Be(0);
        report.Rated.Should().Be(1);

        db.NewContext().Puzzles.Single().Solution.Should().BeNull();
    }

    /// <summary>
    /// The advanced daily challenge of 2026-09-26, which has more than one solution. Rated with the
    /// whole catalogue it came out a finished advanced solve, because a unique rectangle takes the
    /// uniqueness it argues from for granted and so removes one of the answers. The uniqueness
    /// techniques are only let in once the puzzle is known to be proper — and a stored answer is not
    /// that knowledge, since an importer writes whatever the corpus claims, so this one carries one.
    /// </summary>
    [Fact]
    public async Task TestAnAmbiguousPuzzleIsRatedWithoutAssumingItsAnswerIsUnique()
    {
        const string ambiguous =
            "040006030830002000069500010000030002000001000000058004200100700400000501580000000";
        const string oneOfItsAnswers =
            "142876935835912467769543218918734652654291873327658194293185746476329581581467329";

        using var db = await SeededDatabase();
        var puzzle = await new PuzzleRepository(db.Context).UpsertAsync(new Puzzle
        {
            PuzzleTypeId = "classic-9x9",
            Givens = ambiguous,
            Solution = oneOfItsAnswers
        });

        var report = await new PuzzleAnalyser(db.Context, _catalogue)
            .AnalyseAsync(limit: 10, includeBacktracking: false);

        report.Ambiguous.Should().Be(1);
        report.Rated.Should().Be(1);

        using var fresh = db.NewContext();
        var rating = fresh.Ratings.Single();

        var uniqueness = StrategyFactory.Create()
            .Where(s => s.RequiresUniqueSolution)
            .Select(s => s.Name)
            .ToList();
        uniqueness.Should().NotBeEmpty();

        rating.StrategyCounts.Keys.Should().NotContain(uniqueness);
        rating.Solved.Should().BeFalse("reasoning alone cannot choose between two answers");
        rating.CellsLeft.Should().BePositive();

        fresh.Puzzles.Single(p => p.Id == puzzle.Id).Solution.Should().Be(oneOfItsAnswers,
            "rating a puzzle is not the place to correct what its corpus claimed");
    }

    [Fact]
    public async Task TestABatchIsRatedOnEveryCoreAndEveryPuzzleIsRatedOnce()
    {
        using var db = await SeededDatabase();

        // Enough puzzles that more than one core has something to do, and all different, so a
        // rating landing on the wrong row would show up as a row without one.
        var stored = new List<Puzzle>();
        foreach (string givens in ManyEasy())
            stored.Add(await Store(db, givens));

        var report = await new PuzzleAnalyser(db.Context, _catalogue).AnalyseAsync(limit: 50);

        report.Rated.Should().Be(stored.Count);
        report.Solved.Should().Be(stored.Count);
        report.Cancelled.Should().BeFalse();
        report.Workers.Should().Be(Environment.ProcessorCount);

        using var fresh = db.NewContext();
        fresh.Ratings.Should().HaveCount(stored.Count);
        fresh.Ratings.Select(r => r.PuzzleId).Distinct().Should().HaveCount(stored.Count);
        fresh.Puzzles.Should().NotContain(p => p.Solution == null);
    }

    [Fact]
    public async Task TestRatingOnOneCoreAndOnAllOfThemAgree()
    {
        // A measurement that depended on how many cores made it would be worthless, which is the
        // same reason measuring the ways forward has to leave every other metric alone.
        using var one = await SeededDatabase();
        using var many = await SeededDatabase();

        await Store(one, _easy);
        await Store(many, _easy);

        await new PuzzleAnalyser(one.Context, _catalogue).AnalyseAsync(limit: 10, workers: 1);
        await new PuzzleAnalyser(many.Context, _catalogue).AnalyseAsync(limit: 10, workers: 8);

        var serial = one.NewContext().Ratings.Single();
        var parallel = many.NewContext().Ratings.Single();

        parallel.Level.Should().Be(serial.Level);
        parallel.TotalScore.Should().Be(serial.TotalScore);
        parallel.DeductionCount.Should().Be(serial.DeductionCount);
        parallel.StepCount.Should().Be(serial.StepCount);
        parallel.StrategyCounts.Should().BeEquivalentTo(serial.StrategyCounts);

        one.NewContext().Puzzles.Single().Solution
            .Should().Be(many.NewContext().Puzzles.Single().Solution);
    }

    [Fact]
    public async Task TestAStoppedPassSaysSoAndCountsOnlyWhatItWrote()
    {
        using var db = await SeededDatabase();

        foreach (string givens in ManyEasy())
            await Store(db, givens);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Cancelled before a single puzzle was handed to a core. What matters is that the pass
        // comes back saying it was stopped rather than saying the queue ran out — a run reading
        // that as "nothing left to do" would declare a three-million-puzzle pass complete.
        var report = await new PuzzleAnalyser(db.Context, _catalogue)
            .AnalyseAsync(limit: 50, cancellationToken: cancellation.Token);

        report.Cancelled.Should().BeTrue();
        report.Rated.Should().Be(db.NewContext().Ratings.Count());
    }

    [Fact]
    public async Task TestPuzzlesOfATypeTheEngineCannotSolveAreLeftAlone()
    {
        using var db = await SeededDatabase();

        var type = db.Context.PuzzleTypes.Single(t => t.Id == "classic-9x9");
        type.Solvable = false;
        await db.Context.SaveChangesAsync();

        await Store(db, _easy);

        var report = await new PuzzleAnalyser(db.Context, _catalogue).AnalyseAsync(limit: 10);

        report.Rated.Should().Be(0);
        db.NewContext().Ratings.Should().BeEmpty();
    }

    #region Private and protected members

    private static async Task<SqliteTestDatabase> SeededDatabase()
    {
        var db = new SqliteTestDatabase();
        await CatalogueSeed.ApplyAsync(db.Context);
        return db;
    }

    /// <summary>
    /// Nine different puzzles that all fall to singles: the easy one under each relabelling of its
    /// digits, which leaves the solve identical and makes each one its own puzzle, since identity is
    /// the content. Removing clues instead would be quicker to write and would keep handing back
    /// puzzles with more than one answer.
    /// </summary>
    private static IEnumerable<string> ManyEasy()
    {
        for (int shift = 0; shift < 9; shift++)
        {
            int by = shift;
            yield return new string(_easy
                .Select(ch => ch == '0' ? ch : (char)('1' + ((ch - '1' + by) % 9)))
                .ToArray());
        }
    }

    private static Task<Puzzle> Store(SqliteTestDatabase db, string givens) =>
        new PuzzleRepository(db.Context).UpsertAsync(new Puzzle
        {
            PuzzleTypeId = "classic-9x9",
            Givens = givens
        });

    #endregion
}
