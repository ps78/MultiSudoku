namespace SudokuLib.Data.Tests;

public class TestPuzzleRepository
{
    private const string _catalogue = "catalogue-a";

    #region Storing

    [Fact]
    public async Task TestUpsertComputesIdentityFromTheContent()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var stored = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "1.3" });

        stored.ContentHash.Should().Be(PuzzleContentHash.Compute(type, "103", null, []));
        stored.PublicId.Should().Be(stored.ContentHash[..16]);
        stored.Givens.Should().Be("103");
        stored.GivenCount.Should().Be(2);
    }

    [Fact]
    public async Task TestStoringTheSamePuzzleTwiceStoresItOnce()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var first = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "103" });

        // the same grid arriving from a second corpus, written with a different blank character
        var second = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "1.3" });

        second.Id.Should().Be(first.Id);
        db.NewContext().Puzzles.Should().HaveCount(1);
    }

    [Fact]
    public async Task TestASecondImportFillsInASolutionTheStoredCopyLacks()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "103" });
        await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "103", Solution = "123" });

        db.NewContext().Puzzles.Single().Solution.Should().Be("123");
    }

    [Fact]
    public async Task TestASecondImportDoesNotOverwriteWhatTheFirstRecorded()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        await repository.UpsertAsync(new Puzzle
        {
            PuzzleTypeId = type,
            Givens = "103",
            Name = "from the first corpus",
            SourceDifficulty = "hard"
        });

        await repository.UpsertAsync(new Puzzle
        {
            PuzzleTypeId = type,
            Givens = "103",
            Name = "from the second corpus",
            SourceDifficulty = "very hard"
        });

        var stored = db.NewContext().Puzzles.Single();
        stored.Name.Should().Be("from the first corpus");
        stored.SourceDifficulty.Should().Be("hard");
    }

    [Fact]
    public async Task TestConstraintsWithoutOrdinalsAreNumberedInListOrder()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var puzzle = new Puzzle { PuzzleTypeId = type, Givens = "103" };
        puzzle.Constraints.Add(new PuzzleConstraint { Kind = "thermo", Cells = [1, 2] });
        puzzle.Constraints.Add(new PuzzleConstraint { Kind = "thermo", Cells = [3, 4] });

        var stored = await repository.UpsertAsync(puzzle);

        stored.Constraints.Select(c => c.Ordinal).Should().Equal(0, 1);
    }

    [Fact]
    public async Task TestAPuzzleComesBackWithItsConstraintsInOrder()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var puzzle = new Puzzle { PuzzleTypeId = type, Givens = "103" };
        puzzle.Constraints.Add(new PuzzleConstraint { Ordinal = 2, Kind = "thermo", Cells = [5] });
        puzzle.Constraints.Add(new PuzzleConstraint { Ordinal = 0, Kind = "thermo", Cells = [1] });
        puzzle.Constraints.Add(new PuzzleConstraint { Ordinal = 1, Kind = "thermo", Cells = [3] });

        var stored = await repository.UpsertAsync(puzzle);

        var reloaded = await Repository(db.NewContext()).FindAsync(stored.PublicId);

        reloaded.Should().NotBeNull();
        reloaded!.Constraints.Select(c => c.Ordinal).Should().Equal(0, 1, 2);
    }

    #endregion
    #region Finding

    [Fact]
    public async Task TestAnUnknownPublicIdFindsNothing()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out _);

        (await repository.FindAsync("0000000000000000")).Should().BeNull();
    }

    [Fact]
    public async Task TestPuzzlesAreFilteredByType()
    {
        using var db = new SqliteTestDatabase();
        db.SeedType("classic-9x9");
        db.SeedType("killer-9x9");
        var repository = Repository(db.Context);

        await repository.UpsertAsync(new Puzzle { PuzzleTypeId = "classic-9x9", Givens = "103" });
        await repository.UpsertAsync(new Puzzle { PuzzleTypeId = "killer-9x9", Givens = "203" });

        var matches = await repository.ListAsync(new PuzzleQuery { PuzzleTypeId = "killer-9x9" });

        matches.Should().ContainSingle();
        matches[0].Givens.Should().Be("203");
    }

    [Fact]
    public async Task TestPuzzlesAreFilteredByCollection()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var wanted = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "103" });
        await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "203" });

        db.Context.Collections.Add(new Collection
        {
            Id = "cross5",
            Name = "5-cross",
            CreatedAt = DateTimeOffset.UtcNow
        });
        db.Context.CollectionPuzzles.Add(new CollectionPuzzle
        {
            CollectionId = "cross5",
            PuzzleId = wanted.Id
        });
        await db.Context.SaveChangesAsync();

        var matches = await repository.ListAsync(new PuzzleQuery { CollectionId = "cross5" });

        matches.Should().ContainSingle();
        matches[0].Id.Should().Be(wanted.Id);
    }

    [Fact]
    public async Task TestPuzzlesAreFilteredByDifficulty()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var easy = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "103" });
        var hard = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "203" });

        await repository.SaveRatingAsync(NewRating(easy.Id, SolverStrategyLevel.Beginner));
        await repository.SaveRatingAsync(NewRating(hard.Id, SolverStrategyLevel.Expert));

        var matches = await repository.ListAsync(new PuzzleQuery
        {
            Level = SolverStrategyLevel.Expert,
            CatalogueHash = _catalogue
        });

        matches.Should().ContainSingle();
        matches[0].Id.Should().Be(hard.Id);
    }

    [Fact]
    public async Task TestADifficultyFromAnotherCatalogueDoesNotMatch()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var puzzle = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "103" });
        await repository.SaveRatingAsync(NewRating(puzzle.Id, SolverStrategyLevel.Expert));

        // the rating exists, but it was measured against a catalogue that is no longer current, so it
        // is not evidence about this build's idea of "expert"
        var matches = await repository.ListAsync(new PuzzleQuery
        {
            Level = SolverStrategyLevel.Expert,
            CatalogueHash = "catalogue-b"
        });

        matches.Should().BeEmpty();
    }

    [Fact]
    public async Task TestFilteringByDifficultyWithoutACatalogueIsRejected()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out _);

        var query = new PuzzleQuery { Level = SolverStrategyLevel.Expert };

        await repository.Invoking(r => r.ListAsync(query))
            .Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestPuzzlesAreFilteredByTotalScore()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var cheap = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "103" });
        var middling = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "203" });
        var dear = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "303" });

        await repository.SaveRatingAsync(NewRating(cheap.Id, SolverStrategyLevel.Beginner, totalScore: 90));
        await repository.SaveRatingAsync(NewRating(middling.Id, SolverStrategyLevel.Beginner, totalScore: 400));
        await repository.SaveRatingAsync(NewRating(dear.Id, SolverStrategyLevel.Beginner, totalScore: 4000));

        // all three sit at the same level, so nothing but the score can be doing the narrowing
        var matches = await repository.ListAsync(new PuzzleQuery
        {
            MinTotalScore = 100,
            MaxTotalScore = 1000,
            CatalogueHash = _catalogue
        });

        matches.Should().ContainSingle();
        matches[0].Id.Should().Be(middling.Id);
    }

    [Fact]
    public async Task TestOneTotalScoreBoundLeavesTheOtherEndOpen()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var cheap = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "103" });
        var dear = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "203" });

        await repository.SaveRatingAsync(NewRating(cheap.Id, SolverStrategyLevel.Beginner, totalScore: 90));
        await repository.SaveRatingAsync(NewRating(dear.Id, SolverStrategyLevel.Expert, totalScore: 4000));

        var atLeast = await repository.ListAsync(new PuzzleQuery
        {
            MinTotalScore = 1000,
            CatalogueHash = _catalogue
        });

        var atMost = await repository.ListAsync(new PuzzleQuery
        {
            MaxTotalScore = 1000,
            CatalogueHash = _catalogue
        });

        atLeast.Select(p => p.Id).Should().Equal(dear.Id);
        atMost.Select(p => p.Id).Should().Equal(cheap.Id);
    }

    [Fact]
    public async Task TestATotalScoreFromAnotherCatalogueDoesNotMatch()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var puzzle = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "103" });
        await repository.SaveRatingAsync(NewRating(puzzle.Id, SolverStrategyLevel.Expert, totalScore: 400));

        // a score is on the scale the catalogue that measured it uses, so a number from an older one
        // is no more comparable than a level from it
        var matches = await repository.ListAsync(new PuzzleQuery
        {
            MinTotalScore = 100,
            CatalogueHash = "catalogue-b"
        });

        matches.Should().BeEmpty();
    }

    [Fact]
    public async Task TestFilteringByTotalScoreWithoutACatalogueIsRejected()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out _);

        var query = new PuzzleQuery { MinTotalScore = 100 };

        await repository.Invoking(r => r.ListAsync(query))
            .Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestPagingACollectionAgreesWithTheGeneralQuery()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        for (int i = 1; i <= 7; i++)
            await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = $"{i}03" });

        db.Context.Collections.Add(new Collection
        {
            Id = "shelf",
            Name = "Shelf",
            CreatedAt = DateTimeOffset.UtcNow
        });

        foreach (var puzzle in db.Context.Puzzles.ToList())
            db.Context.CollectionPuzzles.Add(new CollectionPuzzle
            {
                CollectionId = "shelf",
                PuzzleId = puzzle.Id
            });

        await db.Context.SaveChangesAsync();

        // A collection on its own is paged on the membership index, because ordering by the puzzle's
        // id makes SQLite sort the whole collection before it can take a page. Any other filter goes
        // the ordinary way. The two are supposed to be the same query, so they had better agree.
        var viaMembership = await repository.ListAsync(
            new PuzzleQuery { CollectionId = "shelf", Skip = 2, Take = 3 });

        var viaFilter = await repository.ListAsync(
            new PuzzleQuery { CollectionId = "shelf", PuzzleTypeId = type, Skip = 2, Take = 3 });

        viaMembership.Select(p => p.PublicId).Should().Equal(viaFilter.Select(p => p.PublicId));
        (await repository.CountAsync(new PuzzleQuery { CollectionId = "shelf" }))
            .Should().Be(await repository.CountAsync(new PuzzleQuery { CollectionId = "shelf", PuzzleTypeId = type }));
    }

    [Fact]
    public async Task TestPagingACollectionCoversItExactlyOnce()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        for (int i = 1; i <= 7; i++)
            await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = $"{i}03" });

        db.Context.Collections.Add(new Collection
        {
            Id = "shelf",
            Name = "Shelf",
            CreatedAt = DateTimeOffset.UtcNow
        });

        foreach (var puzzle in db.Context.Puzzles.ToList())
            db.Context.CollectionPuzzles.Add(new CollectionPuzzle
            {
                CollectionId = "shelf",
                PuzzleId = puzzle.Id
            });

        await db.Context.SaveChangesAsync();

        var seen = new List<string>();
        for (int skip = 0; skip < 7; skip += 3)
        {
            var page = await repository.ListAsync(
                new PuzzleQuery { CollectionId = "shelf", Skip = skip, Take = 3 });

            seen.AddRange(page.Select(p => p.PublicId));
        }

        seen.Should().HaveCount(7).And.OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task TestPagingIsStableAndDoesNotChangeTheCount()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        for (int i = 1; i <= 5; i++)
            await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = $"{i}03" });

        var firstPage = await repository.ListAsync(new PuzzleQuery { Take = 2 });
        var secondPage = await repository.ListAsync(new PuzzleQuery { Skip = 2, Take = 2 });

        firstPage.Should().HaveCount(2);
        secondPage.Should().HaveCount(2);
        secondPage.Select(p => p.Id).Should().NotIntersectWith(firstPage.Select(p => p.Id));
        (await repository.CountAsync(new PuzzleQuery { Take = 2 })).Should().Be(5);
    }

    [Fact]
    public async Task TestARandomPuzzleComesFromTheMatchesOnly()
    {
        using var db = new SqliteTestDatabase();
        db.SeedType("classic-9x9");
        db.SeedType("killer-9x9");
        var repository = Repository(db.Context);

        await repository.UpsertAsync(new Puzzle { PuzzleTypeId = "classic-9x9", Givens = "103" });
        await repository.UpsertAsync(new Puzzle { PuzzleTypeId = "killer-9x9", Givens = "203" });
        await repository.UpsertAsync(new Puzzle { PuzzleTypeId = "killer-9x9", Givens = "303" });

        for (int attempt = 0; attempt < 20; attempt++)
        {
            var picked = await repository.RandomAsync(new PuzzleQuery { PuzzleTypeId = "killer-9x9" });
            picked.Should().NotBeNull();
            picked!.PuzzleTypeId.Should().Be("killer-9x9");
        }
    }

    [Fact]
    public async Task TestARandomPuzzleIsNullWhenNothingMatches()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out _);

        (await repository.RandomAsync(new PuzzleQuery { PuzzleTypeId = "nothing-here" })).Should().BeNull();
    }

    #endregion
    #region Rating

    [Fact]
    public async Task TestRatingAgainstTheSameCatalogueReplacesTheEarlierOne()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var puzzle = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "103" });

        await repository.SaveRatingAsync(NewRating(puzzle.Id, SolverStrategyLevel.Beginner));
        await repository.SaveRatingAsync(NewRating(puzzle.Id, SolverStrategyLevel.Expert));

        var stored = db.NewContext().Ratings.Single();
        stored.MaxLevel.Should().Be(SolverStrategyLevel.Expert);
    }

    [Fact]
    public async Task TestRatingAgainstAnotherCatalogueIsKeptAlongside()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var puzzle = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "103" });

        await repository.SaveRatingAsync(NewRating(puzzle.Id, SolverStrategyLevel.Beginner));
        await repository.SaveRatingAsync(NewRating(puzzle.Id, SolverStrategyLevel.Expert, "catalogue-b"));

        // the older rating is history, not rubbish: it is what an earlier catalogue made of the same
        // puzzle, and keeping it is what makes re-rating auditable
        db.NewContext().Ratings.Should().HaveCount(2);
    }

    [Fact]
    public async Task TestOnlyUnratedPuzzlesAreQueuedForRating()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var rated = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "103" });
        var unrated = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "203" });

        await repository.SaveRatingAsync(NewRating(rated.Id, SolverStrategyLevel.Expert));

        var queued = await repository.NeedingRatingAsync(_catalogue, limit: 10);

        queued.Select(p => p.Id).Should().Equal(unrated.Id);
    }

    [Fact]
    public async Task TestAPuzzleRatedByAnOlderCatalogueIsQueuedAgain()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var puzzle = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "103" });
        await repository.SaveRatingAsync(NewRating(puzzle.Id, SolverStrategyLevel.Expert, "catalogue-old"));

        var queued = await repository.NeedingRatingAsync(_catalogue, limit: 10);

        queued.Select(p => p.Id).Should().Equal(puzzle.Id);
    }

    [Fact]
    public async Task TestAPuzzleRatedByAnOlderMetricsVersionIsQueuedAgain()
    {
        using var db = new SqliteTestDatabase();
        var repository = Repository(db, out string type);

        var puzzle = await repository.UpsertAsync(new Puzzle { PuzzleTypeId = type, Givens = "103" });

        // The catalogue is current, so the techniques mean what they meant. What changed is how the
        // solve is turned into numbers — and the columns this build reads are not in that row at
        // all, so it is outstanding work for the same reason an old catalogue's rating is.
        var rating = NewRating(puzzle.Id, SolverStrategyLevel.Expert);
        rating.MetricsVersion = Rating.CurrentMetricsVersion - 1;
        await repository.SaveRatingAsync(rating);

        var queued = await repository.NeedingRatingAsync(_catalogue, limit: 10);

        queued.Select(p => p.Id).Should().Equal(puzzle.Id);
    }

    [Fact]
    public async Task TestTypesTheEngineCannotSolveAreNotQueuedForRating()
    {
        using var db = new SqliteTestDatabase();
        db.SeedType("classic-9x9");
        db.SeedType("killer-9x9", solvable: false);
        var repository = Repository(db.Context);

        await repository.UpsertAsync(new Puzzle { PuzzleTypeId = "classic-9x9", Givens = "103" });
        await repository.UpsertAsync(new Puzzle { PuzzleTypeId = "killer-9x9", Givens = "203" });

        var queued = await repository.NeedingRatingAsync(_catalogue, limit: 10);

        queued.Should().ContainSingle();
        queued[0].PuzzleTypeId.Should().Be("classic-9x9");
    }

    #endregion
    #region Private and protected members

    private static PuzzleRepository Repository(PuzzleDbContext context) => new(context);

    private static PuzzleRepository Repository(SqliteTestDatabase db, out string type)
    {
        type = db.SeedType();
        return new PuzzleRepository(db.Context);
    }

    private static Rating NewRating(
        int puzzleId,
        SolverStrategyLevel level,
        string catalogueHash = _catalogue,
        int totalScore = 0) => new()
        {
            PuzzleId = puzzleId,
            EngineVersion = "1.0.0",
            CatalogueHash = catalogueHash,
            Solved = true,
            Level = level,
            MaxLevel = level,
            TotalScore = totalScore,
            RatedAt = DateTimeOffset.UtcNow
        };

    #endregion
}
