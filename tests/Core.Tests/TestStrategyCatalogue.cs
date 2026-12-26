namespace SudokuLib.Tests;

/// <summary>
/// Tests over the strategy catalogue as a whole rather than over single techniques.
///
/// The difficulty rating a puzzle gets is <c>MetaStrategy.MaxStrategyLevel</c>, so it is
/// decided entirely by the Level and Priority every strategy declares. These tests pin that
/// classification: Priority is the technique's difficulty score, Level is the band the score
/// falls into, and the namespace follows the level.
/// </summary>
public class TestStrategyCatalogue
{
    #region Shared

    /// <summary>
    /// Upper bound of the difficulty score for each level. See docs/engine.md for where the
    /// scores come from.
    /// </summary>
    private static readonly (SolverStrategyLevel Level, int MaxScore)[] Bands =
    [
        // The beginner band is what a player can solve with no pencil marks at all, because this
        // app does not keep them for anyone: a full house, a block cross-hatched, and a symbol with
        // one place left in a line. The naked single is the deduction that needs marks — nothing
        // points you at the cell to test — so it sits above the line at 49 despite HoDoKu's 4.
        (SolverStrategyLevel.Beginner, 14),

        // Marks kept, and read locally: the locked candidates and the pairs and triples, each of
        // them a statement about the cells you can see at once.
        (SolverStrategyLevel.Intermediate, 100),

        // Uniqueness arguments and single-digit chains. The uniqueness family reasons about the
        // puzzle having one answer rather than about the grid, and the turbot fish and its named
        // special cases — skyscraper, empty rectangle — are chains of strong links. Both are a step
        // up from reading a mark off a house, whatever HoDoKu's 101-130 suggests next to a naked
        // pair at 60.
        (SolverStrategyLevel.Advanced, 210),

        (SolverStrategyLevel.Expert, int.MaxValue),
    ];

    private static ISolverStrategy[] All => [.. StrategyFactory.Create()];

    #endregion
    #region Tests

    [Fact]
    public void TestEveryStrategyIsDiscovered()
    {
        // StrategyFactory finds strategies by reflection, so a class without a parameterless
        // constructor silently disappears from the catalogue
        var declared = typeof(StrategyBase).Assembly
            .GetTypes()
            .Where(t => typeof(ISolverStrategy).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface)
            .ToArray();

        var undiscoverable = declared
            .Where(t => t != typeof(MetaStrategy) &&
                        t != typeof(HumanStrategy) &&
                        t != typeof(SingleBacktrackingStrategy) &&
                        t.GetConstructor(Type.EmptyTypes) == null)
            .Select(t => t.Name);

        undiscoverable.Should().BeEmpty("every technique must be constructible by StrategyFactory");
        All.Should().HaveCount(declared.Length - 3, "only the three meta strategies are excluded");
    }

    [Fact]
    public void TestLevelMatchesDifficultyScore()
    {
        foreach (var strategy in All)
        {
            var expected = Bands.First(b => strategy.Priority <= b.MaxScore).Level;

            strategy.Level.Should().Be(expected,
                $"'{strategy.Name}' scores {strategy.Priority}, which is in the {expected} band");
        }
    }

    [Fact]
    public void TestNamespaceMatchesLevel()
    {
        foreach (var strategy in All)
            strategy.GetType().Namespace
                .Should().Be($"SudokuLib.Strategies.{strategy.Level}",
                             $"'{strategy.Name}' is rated {strategy.Level}");
    }

    [Fact]
    public void TestPrioritiesAreUnique()
    {
        // equal priorities would make the order of two techniques - and therefore which of
        // them gets credit for a deduction - depend on reflection order
        All.Select(s => s.Priority).Should().OnlyHaveUniqueItems();
        All.Select(s => s.Name).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void TestCatalogueIsOrderedEasiestFirst()
    {
        var strategies = All;

        strategies.Select(s => s.Level).Should().BeInAscendingOrder();
        strategies.Select(s => s.Priority).Should().BeInAscendingOrder(
            "levels are derived from the score, so ordering by level then score is ordering by score");
    }

    [Fact]
    public void TestLevelFilterIsHonoured()
    {
        StrategyFactory.Create(maxLevel: SolverStrategyLevel.Beginner)
            .Should().OnlyContain(s => s.Level == SolverStrategyLevel.Beginner)
            .And.NotBeEmpty();

        StrategyFactory.Create(minLevel: SolverStrategyLevel.Advanced)
            .Should().OnlyContain(s => s.Level >= SolverStrategyLevel.Advanced)
            .And.NotBeEmpty();
    }

    [Fact]
    public void TestUniquenessTechniquesAreFlagged()
    {
        // techniques resting on a uniqueness argument are unsound on improper puzzles and
        // must say so, otherwise HumanStrategy would use them where it may not
        foreach (var strategy in All.Where(s => s.Name.Contains("unique rectangle", StringComparison.OrdinalIgnoreCase) ||
                                                s.Name.Contains("universal grave", StringComparison.OrdinalIgnoreCase)))
            strategy.RequiresUniqueSolution.Should().BeTrue($"'{strategy.Name}' argues from uniqueness");

        // and nothing else claims to
        All.Where(s => s.RequiresUniqueSolution)
           .Should().OnlyContain(s => s.Name.Contains("unique rectangle", StringComparison.OrdinalIgnoreCase) ||
                                      s.Name.Contains("universal grave", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TestHumanStrategyLevelSelectsTheRightTechniques()
    {
        foreach (var level in new[] { SolverStrategyLevel.Beginner, SolverStrategyLevel.Intermediate,
                                      SolverStrategyLevel.Advanced, SolverStrategyLevel.Expert })
        {
            var human = new HumanStrategy(level, includeBacktracking: false);

            human.Strategies.Should().OnlyContain(s => s.Level <= level);
            human.Level.Should().Be(level, "the meta strategy reports the hardest level it may use");
        }
    }

    [Fact]
    public void TestEveryTechniqueHasABitAndTheBitsAreTheSolvingOrder()
    {
        var expected = StrategyFactory.Create().Select(TechniqueCatalogue.SlugOf).ToArray();

        TechniqueBits.Slugs.Should().Equal(expected,
            "a stored mask is read back against the catalogue order, so the two cannot disagree");

        for (int index = 0; index < expected.Length; index++)
            TechniqueBits.IndexOf(expected[index]).Should().Be(index);
    }

    [Fact]
    public void TestTheCatalogueStillFitsInAMask()
    {
        // 63 rather than 64: SQLite integers are signed, and a mask that can go negative turns
        // every stored comparison into a question about two's complement
        TechniqueBits.Count.Should().BeLessThanOrEqualTo(TechniqueBits.MaxTechniques,
            "adding a technique past this means widening what a rating stores");
    }

    [Fact]
    public void TestAMaskRoundTripsThroughItsSlugs()
    {
        var slugs = new[] { "full-house", "x-wing", "als-xz" };

        TechniqueBits.SlugsOf(TechniqueBits.MaskOf(slugs))
                     .Should().BeEquivalentTo(slugs);
    }

    [Fact]
    public void TestATechniqueIsReachableByItsDisplayNameToo()
    {
        // the one door a stored rating can come in through: Rating.StrategyCounts is keyed by the
        // display name, so every name in the catalogue has to map back to its slug
        foreach (var strategy in StrategyFactory.Create())
            TechniqueBits.SlugForName(strategy.Name)
                         .Should().Be(TechniqueCatalogue.SlugOf(strategy));
    }

    [Fact]
    public void TestANameThisBuildDoesNotHaveMakesNoMaskAtAll()
    {
        // a mask that quietly dropped the technique it could not place would claim the puzzle needs
        // less than it does, which is the one direction this must not fail in
        TechniqueBits.MaskOfNames(["Full house", "Sue de Coq"]).Should().BeNull();
    }

    [Fact]
    public void TestBacktrackingIsAppendedLast()
    {
        var human = new HumanStrategy(SolverStrategyLevel.Expert, includeBacktracking: true);

        human.Strategies[^1].Should().BeOfType<SingleBacktrackingStrategy>(
            "backtracking is the last resort, everything human comes first");
        human.Strategies.Count(s => s is SingleBacktrackingStrategy).Should().Be(1);
    }

    #endregion
}
