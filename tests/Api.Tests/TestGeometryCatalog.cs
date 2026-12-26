namespace SudokuLib.Api.Tests;

public class TestGeometryCatalog
{
    private readonly GeometryCatalog _catalog = new();

    /// <summary>
    /// The geometries exist in two places until phase 3 of the persistence plan: hard-coded here,
    /// and as rows written by <c>CatalogueSeed</c>. Two lists of the same thing drift, and a puzzle
    /// stored against a geometry the code catalogue does not offer is a puzzle nothing can draw —
    /// so they are checked against each other rather than trusted to stay in step.
    /// </summary>
    [Fact]
    public void TestTheCodeCatalogueAgreesWithTheDatabaseSeed()
    {
        _catalog.Ids.Should().BeEquivalentTo(SudokuLib.Data.Seed.CatalogueSeed.GeometryIds);
    }

    [Fact]
    public void TestEverySeededGeometryDescribesWhatTheCatalogueBuilds()
    {
        foreach (string id in SudokuLib.Data.Seed.CatalogueSeed.GeometryIds)
        {
            var summary = _catalog.GetSummary(id);
            var seeded = SudokuLib.Data.GeometryFactory.Describe(
                id, summary.Name, summary.Kind,
                new RowCol(summary.BlockSize.Row, summary.BlockSize.Col));

            seeded.Size.Should().Be(summary.Size);
            seeded.CellCount.Should().Be(summary.CellCount);
            seeded.GridCount.Should().Be(summary.GridCount);
            seeded.ExtentRows.Should().Be(summary.Extent.Row);
            seeded.ExtentCols.Should().Be(summary.Extent.Col);
        }
    }

    /// <summary>
    /// The abbreviation is the one thing a puzzle listing says about a shape, so the two lists of
    /// built-ins have to agree about it as well as about which shapes there are.
    /// </summary>
    [Fact]
    public void TestEverySeededGeometryHasTheAbbreviationTheCatalogueOffers()
    {
        var seeded = SudokuLib.Data.Seed.CatalogueSeed.Abbreviations;

        foreach (string id in SudokuLib.Data.Seed.CatalogueSeed.GeometryIds)
        {
            _catalog.GetSummary(id).Abbreviation.Should().Be(seeded[id]);
            seeded[id].Length.Should().BeLessThanOrEqualTo(
                SudokuLib.Data.GeometryFactory.MaxAbbreviationLength);
        }
    }

    /// <summary>
    /// The browser's engine builds a geometry from the recipe the catalogue hands out, and a value
    /// string only means anything in cell-id order — so the recipe has to rebuild the very structure
    /// the id names, for a built-in and for a composed shape whose grids are numbered past nine.
    /// </summary>
    [Fact]
    public void TestEveryRecipeRebuildsTheGeometryItDescribes()
    {
        // eleven grids down a diagonal, overlapping one block each: "Grid 10" and "Grid 11" are where
        // an ordinal sort of the names would put the origins in the wrong order
        RowCol[] origins = [.. Enumerable.Range(0, 11).Select(i => new RowCol(6 * i, 6 * i))];
        _catalog.Add(SudokuLib.Data.GeometryFactory.Describe(
            "test-diagonal", "diagonal", SudokuLib.Data.GeometryFactory.ComposedKind, new RowCol(3, 3), origins));

        foreach (string id in _catalog.Ids)
        {
            var recipe = _catalog.GetGeometry(id).Recipe;
            var rebuilt = ProxyBuilder.BuildOfKind(
                recipe.Kind, new RowCol(recipe.BlockRows, recipe.BlockCols),
                recipe.Origins?.Select(o => new RowCol(o.Row, o.Col)).ToList());

            SudokuLib.Data.GeometryFactory.StructureHash(rebuilt).Should().Be(
                SudokuLib.Data.GeometryFactory.StructureHash(_catalog.GetProxy(id)), id);
        }

        _catalog.GetGeometry("test-diagonal").Recipe.Origins.Should().Equal(
            origins.Select(PointDto.From), "the origins in the order that named the grids");
        _catalog.GetGeometry("cross5-9x9").Recipe.Origins.Should().BeNull();
    }

    [Fact]
    public void TestKnownGeometries()
    {
        _catalog.Ids.Should().Contain(["standard-9x9", "cross5-9x9"]);
        _catalog.Contains(GeometryCatalog.DefaultGeometryId).Should().BeTrue();
        _catalog.Contains("nonsense").Should().BeFalse();

        var act = () => _catalog.GetProxy("nonsense");
        act.Should().Throw<KeyNotFoundException>();
    }

    [Fact]
    public void TestProxyIsSharedNotRebuilt()
    {
        // the solver's structure guard compares proxies, and building one per request would be
        // wasteful; the catalogue must hand out the same instance every time
        _catalog.GetProxy("standard-9x9").Should().BeSameAs(_catalog.GetProxy("standard-9x9"));
    }

    [Fact]
    public void TestStandardSummary()
    {
        var summary = _catalog.GetSummary("standard-9x9");

        summary.Kind.Should().Be("standard");
        summary.Size.Should().Be(9);
        summary.GridCount.Should().Be(1);
        summary.CellCount.Should().Be(81);
        summary.Extent.Should().Be(new PointDto(9, 9));
        summary.BlockSize.Should().Be(new PointDto(3, 3));
    }

    [Fact]
    public void TestCrossSummary()
    {
        var summary = _catalog.GetSummary("cross5-9x9");

        summary.Kind.Should().Be("cross5");
        summary.GridCount.Should().Be(5);
        summary.CellCount.Should().Be(369);      // 5 * 81 - 4 * 9 shared
        summary.Extent.Should().Be(new PointDto(21, 21));
    }

    [Fact]
    public void TestGeometryCellsAreCompleteAndUnique()
    {
        var geometry = _catalog.GetGeometry("cross5-9x9");

        geometry.Cells.Should().HaveCount(369);
        geometry.Grids.Should().HaveCount(5);
        geometry.Symbols.Should().Equal(["1", "2", "3", "4", "5", "6", "7", "8", "9"]);

        // ids must be 0..n-1 so that a cell id doubles as an index into the value string
        geometry.Cells.Select(c => c.Id).Should().BeInAscendingOrder();
        geometry.Cells.Select(c => c.Id).Should().Equal(Enumerable.Range(0, 369));

        // no two cells may claim the same place
        geometry.Cells.Select(c => (c.Position.Row, c.Position.Col)).Distinct().Should().HaveCount(369);

        // every position must be inside the declared extent
        geometry.Cells.Should().OnlyContain(c =>
            c.Position.Row >= 0 && c.Position.Row < 21 &&
            c.Position.Col >= 0 && c.Position.Col < 21);
    }

    [Fact]
    public void TestSharedCellsReportBothGrids()
    {
        var geometry = _catalog.GetGeometry("cross5-9x9");

        var shared = geometry.Cells.Where(c => c.GridIds.Count > 1).ToList();

        // four overlapping blocks of nine cells each
        shared.Should().HaveCount(36);
        shared.Should().OnlyContain(c => c.GridIds.Count == 2);

        // each overlap is a single block, so the shared cells fall into exactly four blocks
        shared.Select(c => c.BlockId).Distinct().Should().HaveCount(4);

        // and each of those blocks is shared with the centre grid
        int centreId = geometry.Grids.First(g => g.Name == "Center").Id;
        shared.Should().OnlyContain(c => c.GridIds.Contains(centreId));
    }

    [Fact]
    public void TestBlocksHaveTheRightSize()
    {
        var geometry = _catalog.GetGeometry("cross5-9x9");

        foreach (var block in geometry.Cells.GroupBy(c => c.BlockId))
            block.Should().HaveCount(9, "every block holds exactly Size cells");
    }

    [Fact]
    public void TestGridOriginsMatchCellPositions()
    {
        var geometry = _catalog.GetGeometry("cross5-9x9");
        var origins = geometry.Grids.ToDictionary(g => g.Id, g => g.Origin);

        // a grid's origin must be the top-left of the cells that belong to it
        foreach (var grid in geometry.Grids)
        {
            var cells = geometry.Cells.Where(c => c.GridIds.Contains(grid.Id)).ToList();
            cells.Should().HaveCount(81);
            cells.Min(c => c.Position.Row).Should().Be(origins[grid.Id].Row);
            cells.Min(c => c.Position.Col).Should().Be(origins[grid.Id].Col);
        }
    }

    [Theory]
    [InlineData("standard-4x4", 16)]
    [InlineData("standard-6x6", 36)]
    [InlineData("standard-9x9", 81)]
    [InlineData("standard-12x12", 144)]
    [InlineData("standard-16x16", 256)]
    [InlineData("cross5-6x6", 156)]
    [InlineData("cross5-9x9", 369)]
    public void TestEveryGeometryIsDrawable(string id, int cellCount)
    {
        // no geometry may be offered that a renderer cannot place
        var geometry = _catalog.GetGeometry(id);

        geometry.Cells.Should().HaveCount(cellCount);
        geometry.Summary.CellCount.Should().Be(cellCount);
        _catalog.GetProxy(id).HasTopology.Should().BeTrue();
    }
}
