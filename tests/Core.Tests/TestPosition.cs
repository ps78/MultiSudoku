namespace SudokuLib.Tests;

/// <summary>
/// Round-trips for <see cref="Position"/>, which is what lets a mid-solve position be stored.
///
/// The interesting case is a position past the singles: those leave the marks derivable from the
/// values, so a plain puzzle string round-trips them by accident. Anything that *eliminates* a
/// candidate does not, and that is exactly what the technique examples are made of.
/// </summary>
public class TestPosition
{
    #region Shared

    private const string Puzzle =
        "000490007269157348740360590010075000072631480000049700390586270085723000627914800";

    private static MultiSudoku Fresh() => new([new Sudoku((3, 3), Puzzle)], "");

    private static MultiSudoku Empty()
        => new([new Sudoku((3, 3), new string('0', 81))], "");

    #endregion
    #region Tests

    [Fact]
    public void TestSnapshotRestoreRoundTripsValues()
    {
        var source = Fresh();
        var target = Empty();

        Position.Restore(target, Position.Snapshot(source));

        target.AsString('0').Should().Be(source.AsString('0'));
        target.ContentEquals(source).Should().BeTrue();
    }

    [Fact]
    public void TestSnapshotRestoreRoundTripsEliminatedCandidates()
    {
        var source = Fresh();

        // an X-Wing eliminates candidates that no amount of re-deriving from the values brings
        // back — this is the state a puzzle string cannot carry
        source.Apply(new XWingStrategy(), true).Should().NotBeEmpty();

        var target = Empty();
        Position.Restore(target, Position.Snapshot(source));

        target.ContentEquals(source).Should().BeTrue();
    }

    [Fact]
    public void TestRestoreIsNotFooledByADerivedPosition()
    {
        // guards the point of the whole type: a position built from the value string alone has
        // *more* candidates than one that has been reasoned about
        var reasoned = Fresh();
        reasoned.Apply(new XWingStrategy(), true);

        var derived = Fresh();

        derived.ContentEquals(reasoned).Should().BeFalse();
    }

    [Fact]
    public void TestSnapshotRestoreRoundTripsACrossPuzzle()
    {
        var proxy = ProxyBuilder.Build5CrossMultiSudoku((3, 3));
        var symbols = new SymbolSet(9);

        var source = new MultiSudoku(proxy, symbols, "cross");
        var target = new MultiSudoku(proxy, symbols, "cross");

        // a value in a shared cell must come back on both grids it belongs to
        var shared = source.Cells.First(c => c.Sudokus.Count > 1);
        shared.Value = symbols[1];

        Position.Restore(target, Position.Snapshot(source));

        target.ContentEquals(source).Should().BeTrue();
        target.CellByName(shared.Name).Value.Should().Be(symbols[1]);
    }

    [Fact]
    public void TestRestoreRejectsASnapshotOfTheWrongSize()
    {
        var target = Empty();

        var act = () => Position.Restore(target, new string('0', 80), new string[80]);

        act.Should().Throw<ArgumentException>();
    }

    #endregion
}
