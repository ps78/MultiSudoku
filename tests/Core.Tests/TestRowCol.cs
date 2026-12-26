namespace SudokuLib.Tests;

public class TestRowCol
{
    [Fact]
    public void RowCol_ShouldInitializeCorrectly()
    {
        var rowCol = new RowCol(3, 4);
        rowCol.Row.Should().Be(3);
        rowCol.Col.Should().Be(4);
    }

    [Fact]
    public void Product_ShouldReturnCorrectValue()
    {
        var rowCol = new RowCol(3, 4);
        rowCol.Product.Should().Be(12);
    }

    [Fact]
    public void Contains_ShouldReturnTrue_WhenNumberIsInRowOrCol()
    {
        var rowCol = new RowCol(3, 4);
        rowCol.Contains(3).Should().BeTrue();
        rowCol.Contains(4).Should().BeTrue();
    }

    [Fact]
    public void Contains_ShouldReturnFalse_WhenNumberIsNotInRowOrCol()
    {
        var rowCol = new RowCol(3, 4);
        rowCol.Contains(5).Should().BeFalse();
    }

    [Fact]
    public void Equals_ShouldReturnTrue_ForEqualRowCols()
    {
        var rowCol1 = new RowCol(3, 4);
        var rowCol2 = new RowCol(3, 4);
        rowCol1.Equals(rowCol2).Should().BeTrue();
    }

    [Fact]
    public void Equals_ShouldReturnFalse_ForDifferentRowCols()
    {
        var rowCol1 = new RowCol(3, 4);
        var rowCol2 = new RowCol(5, 6);
        rowCol1.Equals(rowCol2).Should().BeFalse();
    }

    [Fact]
    public void ToString_ShouldReturnCorrectFormat()
    {
        var rowCol = new RowCol(3, 4);
        rowCol.ToString().Should().Be("(3,4)");
    }

    [Fact]
    public void OperatorPlus_ShouldWorkCorrectly()
    {
        var rowCol1 = new RowCol(3, 4);
        var rowCol2 = new RowCol(1, 2);
        var sum = rowCol1 + rowCol2;

        sum.Should().Be(new RowCol(4, 6));
    }

    [Fact]
    public void OperatorMinus_ShouldWorkCorrectly()
    {
        var rowCol1 = new RowCol(3, 4);
        var rowCol2 = new RowCol(1, 2);
        var diff = rowCol1 - rowCol2;

        diff.Should().Be(new RowCol(2, 2));
    }

    [Fact]
    public void OperatorEqual_ShouldWorkCorrectly()
    {
        var rowCol1 = new RowCol(3, 4);
        var rowCol2 = new RowCol(1, 4);
        var rowCol3 = new RowCol(3, 4);

        (rowCol1 == rowCol2).Should().BeFalse();
        (rowCol1 == rowCol3).Should().BeTrue();
        (rowCol1 != rowCol2).Should().BeTrue();
        (rowCol1 != rowCol3).Should().BeFalse();
    }

    [Fact]
    public void ImplicitConversion_ShouldWorkCorrectly()
    {
        var rowCol = new RowCol(3, 4);

        var tuple = (ValueTuple<int, int>)rowCol;
        tuple.Should().Be((3, 4));

        var newRowCol = (RowCol)tuple;
        newRowCol.Should().Be(rowCol);
    }

    [Fact]
    public void Deconstruct_ShouldWorkCorrectly()
    {
        var rowCol = new RowCol(3, 4);
        var (row, col) = rowCol;
        row.Should().Be(3);
        col.Should().Be(4);
    }
}
