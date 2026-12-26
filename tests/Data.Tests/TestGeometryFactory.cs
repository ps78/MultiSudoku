namespace SudokuLib.Data.Tests;

public class TestGeometryFactory
{
    [Theory]
    [InlineData("standard-4x4", 2, 2, 4, 16, 1)]
    [InlineData("standard-9x9", 3, 3, 9, 81, 1)]
    [InlineData("standard-12x12", 3, 4, 12, 144, 1)]
    [InlineData("cross5-9x9", 3, 3, 9, 369, 5)]
    public void TestARowDescribesWhatTheFactoryProduces(
        string id, int blockRows, int blockCols, int size, int cells, int grids)
    {
        string kind = id.StartsWith("cross5") ? GeometryFactory.Cross5Kind : GeometryFactory.StandardKind;

        var geometry = GeometryFactory.Describe(id, id, kind, new RowCol(blockRows, blockCols));

        geometry.Size.Should().Be(size);
        geometry.CellCount.Should().Be(cells);
        geometry.GridCount.Should().Be(grids);
        geometry.StructureHash.Should().NotBeEmpty();
    }

    [Fact]
    public void TestTheCrossGeometryIsTheOneTheStoredPuzzlesAssume()
    {
        // the bundled cross files are 369 characters, one per cell in cell-id order; a geometry that
        // disagreed would silently re-interpret every one of them
        var geometry = GeometryFactory.Describe(
            "cross5-9x9", "5-cross", GeometryFactory.Cross5Kind, new RowCol(3, 3));

        geometry.CellCount.Should().Be(369);
    }

    [Fact]
    public void TestARowRoundTripsBackIntoAProxy()
    {
        var geometry = GeometryFactory.Describe(
            "standard-9x9", "Standard", GeometryFactory.StandardKind, new RowCol(3, 3));

        var proxy = GeometryFactory.Build(geometry);

        proxy.Size.Should().Be(9);
        proxy.AllCells.Should().HaveCount(81);
    }

    [Fact]
    public void TestTheStructureHashSurvivesRebuilding()
    {
        var first = GeometryFactory.Describe("standard-9x9", "a", GeometryFactory.StandardKind, new RowCol(3, 3));
        var second = GeometryFactory.Describe("standard-9x9", "b", GeometryFactory.StandardKind, new RowCol(3, 3));

        // the name is not structure
        first.StructureHash.Should().Be(second.StructureHash);
    }

    [Fact]
    public void TestDifferentShapesHashDifferently()
    {
        var standard = GeometryFactory.Describe("standard-6x6", "a", GeometryFactory.StandardKind, new RowCol(2, 3));
        var transposed = GeometryFactory.Describe("standard-6x6", "a", GeometryFactory.StandardKind, new RowCol(3, 2));

        standard.StructureHash.Should().NotBe(transposed.StructureHash);
    }

    [Fact]
    public void TestAnUnknownKindIsRefusedRatherThanGuessedAt()
    {
        var geometry = new Entities.Geometry
        {
            Id = "jigsaw-9x9",
            Name = "Jigsaw",
            Kind = "explicit",
            Parameters = GeometryFactory.Parameters(new RowCol(3, 3)),
            StructureHash = "",
            CreatedAt = DateTimeOffset.UtcNow
        };

        var build = () => GeometryFactory.Build(geometry);

        build.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void TestAComposedRowCarriesWhereEachGridSits()
    {
        // two 9x9 grids sharing a corner block: the cross's arrangement, two grids of it
        var geometry = GeometryFactory.Describe(
            "composed-pair", "A pair", GeometryFactory.ComposedKind, new RowCol(3, 3),
            [new RowCol(0, 0), new RowCol(6, 6)]);

        geometry.GridCount.Should().Be(2);
        geometry.CellCount.Should().Be(2 * 81 - 9);
        geometry.ExtentRows.Should().Be(15);
        geometry.ExtentCols.Should().Be(15);

        // the recipe has to survive the round trip, because it is the only record of the figure
        GeometryFactory.BlockSize(geometry).Should().Be(new RowCol(3, 3));
        GeometryFactory.Origins(geometry).Should().Equal([new RowCol(0, 0), new RowCol(6, 6)]);

        GeometryFactory.Build(geometry).AllCells.Should().HaveCount(2 * 81 - 9);
    }

    [Fact]
    public void TestTwoComposedShapesOfDifferentFiguresHashDifferently()
    {
        var diagonal = GeometryFactory.Describe(
            "a", "a", GeometryFactory.ComposedKind, new RowCol(3, 3),
            [new RowCol(0, 0), new RowCol(6, 6)]);

        var sideBySide = GeometryFactory.Describe(
            "b", "b", GeometryFactory.ComposedKind, new RowCol(3, 3),
            [new RowCol(0, 0), new RowCol(0, 6)]);

        diagonal.StructureHash.Should().NotBe(sideBySide.StructureHash);
    }

    [Fact]
    public void TestAComposedRowWithNoOriginsIsRejected()
    {
        // the block shape alone does not say what the figure is, and guessing at one would store
        // puzzles against a geometry nobody chose
        var geometry = new Entities.Geometry
        {
            Id = "composed-nowhere",
            Name = "Nowhere",
            Kind = GeometryFactory.ComposedKind,
            Parameters = GeometryFactory.Parameters(new RowCol(3, 3)),
            StructureHash = "",
            CreatedAt = DateTimeOffset.UtcNow
        };

        var build = () => GeometryFactory.Build(geometry);

        build.Should().Throw<ArgumentException>().WithMessage("*says nowhere where they are*");
    }

    [Fact]
    public void TestParametersWithoutABlockShapeAreRejected()
    {
        var geometry = new Entities.Geometry
        {
            Id = "broken",
            Name = "Broken",
            Kind = GeometryFactory.StandardKind,
            Parameters = """{"cells":81}""",
            StructureHash = "",
            CreatedAt = DateTimeOffset.UtcNow
        };

        var build = () => GeometryFactory.Build(geometry);

        build.Should().Throw<ArgumentException>();
    }
}
