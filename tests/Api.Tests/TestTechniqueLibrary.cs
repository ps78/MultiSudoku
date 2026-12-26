namespace SudokuLib.Api.Tests;

/// <summary>
/// Shared fixture for the example checks.
///
/// Building the geometry, the solver pool and reading the example file once for the whole class
/// matters here: verifying an example rebuilds its position and runs every cheaper technique on it,
/// which is the expensive part, and there is no reason to pay for the setup as well.
/// </summary>
public class TechniqueFixture
{
    public GeometryCatalog Catalog { get; } = new();

    public PuzzleService Puzzles { get; }

    public SolverPool Solvers { get; }

    public TechniqueLibrary Library { get; } = new();

    public TechniqueFixture()
    {
        Solvers = new SolverPool(Catalog);
        Puzzles = new PuzzleService(Catalog, Solvers);
    }

    /// <summary>Every technique that has at least one example, as (slug, example id) pairs.</summary>
    public static TheoryData<string, string> Examples
    {
        get
        {
            var library = new TechniqueLibrary();
            var data = new TheoryData<string, string>();

            foreach (var strategy in StrategyFactory.Create())
                foreach (var example in library.ExamplesFor(strategy))
                    data.Add(TechniqueCatalogue.SlugOf(strategy), example.Id);

            // an empty TheoryData makes xUnit fail the whole class rather than skip it, and a
            // repository that has not been mined yet is a legitimate state
            if (data.Count == 0)
                data.Add("", "");

            return data;
        }
    }
}

/// <summary>
/// The check that keeps the technique pages honest.
///
/// <para>
/// Every worked example is a claim: that this position demonstrates this technique, that these are
/// the candidates it removes, and — usually — that nothing easier would have got you there. The
/// examples are generated against one state of the catalogue, and re-rating a technique or fixing a
/// strategy can quietly falsify any of that. So each one is rebuilt from what shipped and every
/// claim re-checked against the live engine.
/// </para>
/// </summary>
public class TestTechniqueLibrary : IClassFixture<TechniqueFixture>
{
    #region Fields

    private readonly TechniqueFixture _fixture;

    public TestTechniqueLibrary(TechniqueFixture fixture) => _fixture = fixture;

    #endregion
    #region Catalogue

    [Fact]
    public void TestEveryTechniqueIsListed()
    {
        var techniques = _fixture.Library.GetTechniques();

        techniques.Should().HaveCount(StrategyFactory.Create().Count());
        techniques.Should().OnlyHaveUniqueItems(t => t.Slug);
        techniques.Should().OnlyContain(t => t.Description.Length > 0);

        // easiest first, the order the solver tries them in
        techniques.Select(t => t.Priority).Should().BeInAscendingOrder();
    }

    [Fact]
    public void TestUnknownSlugIsNotFound()
    {
        var act = () => _fixture.Library.GetTechnique("no-such-technique");

        act.Should().Throw<KeyNotFoundException>();
    }

    [Fact]
    public void TestExamplesAreInStepWithTheCatalogue()
    {
        if (_fixture.Library.GeneratedAgainst is null)
            return; // nothing mined yet

        _fixture.Library.GeneratedAgainst.Should().Be(TechniqueMapper.CatalogueHash(),
            "a technique has been renamed or re-rated since the examples were generated - "
            + "re-run 'multisudoku mine-examples'");
    }

    [Fact]
    public void TestEveryTechniqueHasAnExample()
    {
        if (_fixture.Library.GeneratedAgainst is null)
            return;

        var missing = _fixture.Library.GetTechniques()
            .Where(t => t.ExampleCount == 0)
            .Select(t => t.Slug)
            .ToArray();

        missing.Should().BeEmpty("a technique with no example has a blank page");
    }

    #endregion
    #region Every example, re-checked

    [Theory]
    [MemberData(nameof(TechniqueFixture.Examples), MemberType = typeof(TechniqueFixture))]
    public void TestExampleStillDemonstratesItsTechnique(string slug, string exampleId)
    {
        if (slug.Length == 0)
            return; // nothing mined yet

        var (strategy, example) = Find(slug, exampleId);
        var snapshot = Snapshot(example);

        // -- the position is a real position -----------------------------------------------
        var sudoku = Restore(example, snapshot);
        sudoku.SolutionState.Should().NotBe(SolutionState.Invalid);

        // a technique arguing from uniqueness is unsound on a puzzle that has none, so the ones
        // that do get their position checked rather than assumed
        if (strategy.RequiresUniqueSolution)
        {
            using var lease = _fixture.Solvers.Rent(example.GeometryId);
            lease.Solver.Solve(Restore(example, snapshot), 2).Should().Be(1);
        }

        // -- the technique still fires here, and still argues the same way ------------------
        var collector = new EvidenceCollector();
        var live = Restore(example, snapshot);
        var fresh = StrategyFactory.Create().First(s => TechniqueCatalogue.SlugOf(s) == slug);
        ((StrategyBase)fresh).Evidence = collector;

        live.Apply(fresh).Should().NotBeEmpty($"'{slug}' no longer fires on its own example");

        // *some* instance, not the first: two of the strategies iterate a Dictionary, whose
        // enumeration order is not contractual
        collector.Instances.Should().Contain(
            instance => Matches(instance, example),
            $"'{exampleId}' records eliminations the technique no longer makes");
    }

    [Theory]
    [MemberData(nameof(TechniqueFixture.Examples), MemberType = typeof(TechniqueFixture))]
    public void TestExampleMinimalityClaimHolds(string slug, string exampleId)
    {
        if (slug.Length == 0)
            return;

        var (strategy, example) = Find(slug, exampleId);
        var snapshot = Snapshot(example);

        var targets = example.Eliminations
            .SelectMany(e => e.Symbols.Select(sym => (e.CellId, sym)))
            .ToHashSet();

        var fire = new List<string>();
        var overlap = new List<string>();

        foreach (var cheaper in StrategyFactory.Create().Where(s => Score(s) < Score(strategy)))
        {
            // each on its own copy: applying one moves the position out from under the next
            var probe = Restore(example, snapshot);
            var updates = probe.Apply(cheaper);
            if (updates.Count == 0)
                continue;

            fire.Add(cheaper.Name);

            if (updates.Any(u => u.Symbols.Any(sym => targets.Contains((u.Cell.Id, sym.ToString())))))
                overlap.Add(cheaper.Name);
        }

        switch (example.Minimality)
        {
            case "Minimal":
                fire.Should().BeEmpty(
                    $"'{exampleId}' claims nothing easier applies, but {string.Join(", ", fire)} does");
                break;

            case "Focused":
                overlap.Should().BeEmpty(
                    $"'{exampleId}' claims no cheaper technique makes its eliminations, but "
                    + $"{string.Join(", ", overlap)} does");
                break;

            case "Illustrative":
                example.AlsoFires.Should().BeEquivalentTo(fire,
                    $"'{exampleId}' names the cheaper techniques that also fire here");
                break;

            default:
                Assert.Fail($"'{exampleId}' has an unknown minimality '{example.Minimality}'");
                break;
        }
    }

    [Theory]
    [MemberData(nameof(TechniqueFixture.Examples), MemberType = typeof(TechniqueFixture))]
    public void TestExampleAnnotationsPointAtRealCells(string slug, string exampleId)
    {
        if (slug.Length == 0)
            return;

        var (_, example) = Find(slug, exampleId);
        int cellCount = _fixture.Catalog.GetGeometry(example.GeometryId).Cells.Count;

        example.Values.Should().HaveLength(cellCount);

        // phrased as NotContain rather than OnlyContain because OnlyContain fails on an empty
        // collection, and a technique whose premise is entirely cells and houses has no candidate
        // annotations at all
        example.Annotations.Cells.Should().NotContain(c => c.CellId < 0 || c.CellId >= cellCount);
        example.Annotations.Candidates.Should().NotContain(
            c => c.CellId < 0 || c.CellId >= cellCount);
        example.Annotations.Links.Should().NotContain(
            l => l.FromCellId < 0 || l.FromCellId >= cellCount
              || l.ToCellId < 0 || l.ToCellId >= cellCount);
        example.Annotations.Partitions.Should().NotContain(
            p => p.CellIds.Any(id => id < 0 || id >= cellCount));

        // the conclusion is what the page shows last; an example with neither says nothing
        (example.Eliminations.Count + example.Placements.Count).Should().BeGreaterThan(0);
    }

    #endregion
    #region Private members

    private (ISolverStrategy Strategy, TechniqueExampleDto Example) Find(string slug, string exampleId)
    {
        var strategy = StrategyFactory.Create().First(s => TechniqueCatalogue.SlugOf(s) == slug);
        var example = _fixture.Library.ExamplesFor(strategy).First(e => e.Id == exampleId);
        return (strategy, example);
    }

    /// <summary>The stored position, as the core's snapshot form.</summary>
    private static PositionSnapshot Snapshot(TechniqueExampleDto example)
    {
        var candidates = new string[example.Values.Length];
        Array.Fill(candidates, string.Empty);

        foreach (var cell in example.Cells)
            candidates[cell.Id] = string.Concat(cell.Candidates);

        return new PositionSnapshot(example.Values, candidates);
    }

    private MultiSudoku Restore(TechniqueExampleDto example, PositionSnapshot snapshot)
    {
        var sudoku = _fixture.Puzzles.Create(example.GeometryId, null, example.Id);
        Position.Restore(sudoku, snapshot);
        return sudoku;
    }

    /// <summary>
    /// Whether a live firing is the one the example recorded, compared on what it changed.
    /// </summary>
    private static bool Matches(PatternInstance instance, TechniqueExampleDto example)
    {
        var recorded = example.Eliminations
            .SelectMany(e => e.Symbols.Select(sym => (e.CellId, sym)))
            .OrderBy(x => x.CellId).ThenBy(x => x.sym)
            .ToArray();

        var live = instance.Eliminations
            .SelectMany(e => e.Symbols.Select(sym => (e.Cell.Id, sym: sym.ToString())))
            .OrderBy(x => x.Id).ThenBy(x => x.sym)
            .ToArray();

        if (!recorded.SequenceEqual(live))
            return false;

        var recordedPlacements = example.Placements
            .Select(p => (p.CellId, string.Concat(p.Symbols)))
            .OrderBy(x => x.CellId)
            .ToArray();

        var livePlacements = instance.Placements
            .Select(p => (p.Cell.Id, p.Symbol.ToString()))
            .OrderBy(x => x.Id)
            .ToArray();

        return recordedPlacements.SequenceEqual(livePlacements);
    }

    private static int Score(ISolverStrategy strategy) => ExampleMiner.Score(strategy);

    #endregion
}
