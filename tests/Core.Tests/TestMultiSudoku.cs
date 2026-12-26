using SudokuLib;

namespace SudokuLib.Tests;

public class TestMultiSudoku
{
    private SymbolSet _symbols = new(6);

    [Fact]
    public void TestMultiSudoku_Constructor()
    {
        var proxy = ProxyBuilder.Build5CrossMultiSudoku((3, 2), "xy_");
        var ms = new MultiSudoku(proxy, _symbols, "");

        // check all 5 individual Sudokus for consistency
        ms.Count.Should().Be(5);
        foreach (var sudoku in ms)
        {
            sudoku.BlockSize.Should().Be((RowCol)(3, 2));
            sudoku.Rows.Should().HaveCount(6);
            sudoku.Cols.Should().HaveCount(6);
            sudoku.Blocks.Should().HaveCount(6);
            sudoku.Cells.Should().HaveCount(36);

            foreach (var part in sudoku.AllPartitions)
            {
                part.Name.Should().StartWith("xy_");
                part.Should().HaveCount(6);
            }
            foreach (var cell in sudoku.Cells)
                cell.Name.Should().StartWith("xy_");
        }

        // check total number of unique cells
        // Ids and names must also be unique
        var distinctCells = ms
            .SelectMany(s => s.Cells)
            .Distinct()
            .ToArray();
        distinctCells.Should().HaveCount(156);
        distinctCells.Select(c => c.Id).Distinct().Should().HaveCount(156);
        distinctCells.Select(c => c.Name).Distinct().Should().HaveCount(156);

        // check total number of unique partitions
        var distinctPartitions = ms
            .SelectMany(s => s.AllPartitions)
            .Distinct()
            .ToArray();
        distinctPartitions.Should().HaveCount(86);
        distinctPartitions.Select(p => p.Id).Distinct().Should().HaveCount(86);
        distinctPartitions.Select(p => p.Name).Distinct().Should().HaveCount(86);

        // cell center[1,4] should be the same like topleft[4,4]
        ms["xy_Center"][1, 0] = _symbols['3'];
        ms["xy_TopLeft"][4, 4].Should().Be(_symbols['3']);
    }

    [Theory]
    [InlineData(3, 3)]      // 9x9, single digit coordinates
    [InlineData(4, 4)]      // 16x16, two digit coordinates
    [InlineData(3, 4)]      // 12x12, non-square blocks
    public void TestMultiSudoku_CellsAreInRowMajorOrder(int blockRows, int blockCols)
    {
        RowCol blockSize = (blockRows, blockCols);
        int size = blockSize.Product;
        var ms = new MultiSudoku(ProxyBuilder.BuildStandardMultiSudoku(blockSize),
                                 new SymbolSet(size), "");

        // the cell order of the MultiSudoku (which is the id order and therefore also
        // the order of the string representation) must match the row-by-row order of
        // the individual Sudoku, independent of the number of digits per coordinate
        ms.Cells.Should().HaveCount(size * size);
        for (int row = 0; row < size; row++)
            for (int col = 0; col < size; col++)
            {
                ms.Cells[row * size + col].Name.Should().Be($"{row + 1}-{col + 1}");
                ms.Cells[row * size + col].Should().BeSameAs(ms[0].Cell(row, col));
            }
    }

    [Fact]
    public void TestMultiSudoku_RestoreState()
    {
        var ms = new MultiSudoku(ProxyBuilder.Build5CrossMultiSudoku((3, 2)), _symbols, "");

        ms["Center"][1, 0] = _symbols['3'];
        ms["TopLeft"][4, 4].Should().Be(_symbols['3']);
        var state = ms.GetState();

        ms["Center"][1, 0] = _symbols['4'];
        ms["TopLeft"][4, 4].Should().Be(_symbols['4']);
        ms.RestoreState(state);

        ms["TopLeft"][4, 4].Should().Be(_symbols['3']);
    }
}
