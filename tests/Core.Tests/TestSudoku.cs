using System.Collections.Immutable;

namespace SudokuLib.Tests;

[Collection(ConsoleCollection.Name)]
public class TestSudoku
{
    private readonly SymbolSet _defaultSymbols = new SymbolSet(9);

    /// <summary>
    /// What <paramref name="print"/> writes to the console. The original writer is put back
    /// afterwards, so whatever runs next prints where it expects to.
    /// </summary>
    private static string CaptureConsole(Action print)
    {
        var original = Console.Out;
        var output = new StringWriter();
        Console.SetOut(output);

        try
        {
            print();
        }
        finally
        {
            Console.SetOut(original);
        }

        return output.ToString();
    }

    [Fact]
    public void Constructor_InitializesCorrectly()
    {
        var blockSize = new RowCol(3, 3);
        var sudoku = new Sudoku(blockSize, _defaultSymbols);

        sudoku.Size.Should().Be(9);
        sudoku.BlockSize.Should().Be(blockSize);
        sudoku.Cells.Length.Should().Be(81);
        sudoku.Rows.Length.Should().Be(9);
        sudoku.Cols.Length.Should().Be(9);
        sudoku.Blocks.Length.Should().Be(9);
        sudoku.Symbols.Should().BeSameAs(_defaultSymbols);

        // test cell ids
        var ids = sudoku.Cells.Select(c => c.Id).ToArray();
        ids.Distinct().Should().HaveCount(81);
        ids.Min().Should().Be(0);
        ids.Max().Should().Be(80);

        // test partition ids
        var parts = sudoku.AllPartitions.Select(p => p.Id).ToArray();
        parts.Distinct().Should().HaveCount(27);
        parts.Min().Should().Be(0);
        parts.Max().Should().Be(26);
    }

    [Fact]
    public void Constructor_WithProxy_InitializesCorrectly()
    {
        var proxy = ProxyBuilder.BuildStandardSudoku(new RowCol(3, 3), "Test", "S ");
        var sudoku = new Sudoku(proxy, _defaultSymbols, 13);

        sudoku.Name.Should().Be("Test");
        sudoku.Id.Should().Be(13);
        sudoku.Size.Should().Be(9);
        sudoku.BlockSize.Should().Be(new RowCol(3, 3));
        sudoku.Cells.Length.Should().Be(81);
        sudoku.Rows.Length.Should().Be(9);
        sudoku.Cols.Length.Should().Be(9);
        sudoku.Blocks.Length.Should().Be(9);
        sudoku.Symbols.Should().BeSameAs(_defaultSymbols);
    }

    [Fact]
    public void TestGetRestoreState()
    {
        var s = new Sudoku((2, 2));
        s.Assign(new[] { 
            " 12 ", 
            "3   ", 
            "  1 ", 
            "1  3" 
        });

        var state = s.GetState();

        s[0, 0] = s.Symbols[4];
        s[0, 3] = s.Symbols[3];

        s.RestoreState(state);

        s[0, 0].IsNone.Should().BeTrue();
        s[0, 3].IsNone.Should().BeTrue();
    }

    [Fact]
    public void SolutionState_RecoversAfterConflictIsRemoved()
    {
        var sudoku = new Sudoku(new RowCol(3, 3), _defaultSymbols);

        sudoku.SolutionState.Should().Be(SolutionState.Open);

        // the same symbol twice in one row makes the Sudoku invalid
        sudoku[0, 0] = _defaultSymbols['1'];
        sudoku[0, 1] = _defaultSymbols['1'];
        sudoku.SolutionState.Should().Be(SolutionState.Invalid);

        // removing the conflict must make it solvable again
        sudoku[0, 1] = _defaultSymbols.None;
        sudoku.SolutionState.Should().Be(SolutionState.Open);
    }

    [Fact]
    public void SolutionState_RecoversInAMultiSudoku()
    {
        var sudoku = new Sudoku(new RowCol(3, 3), _defaultSymbols);
        var multi = sudoku.AsMultiSudoku();

        sudoku[0, 0] = _defaultSymbols['1'];
        sudoku[0, 1] = _defaultSymbols['1'];
        multi.SolutionState.Should().Be(SolutionState.Invalid);

        sudoku[0, 1] = _defaultSymbols.None;
        multi.SolutionState.Should().Be(SolutionState.Open);
    }

    [Fact]
    public void Assign_ValuesOnly_AssignsCorrectly()
    {
        var blockSize = new RowCol(3, 3);
        var sudoku = new Sudoku(blockSize);
        var rows = new[]
        {
                "123456789",
                "456789123",
                "789123456",
                "234567891",
                "567891234",
                "891234567",
                "345678912",
                "678912345",
                "912345678"
            };

        sudoku.Assign(rows);

        for (int row = 0; row < 9; row++)
        {
            for (int col = 0; col < 9; col++)
            {
                Assert.Equal(_defaultSymbols[rows[row][col]], sudoku[row, col]);
            }
        }
    }

  

    [Fact]
    public void ResetAllPencilMarks_ResetsCorrectly()
    {
        var blockSize = new RowCol(3, 3);
        var sudoku = new Sudoku(blockSize);
        var rows = new[]
        {
                "123456789",
                "456789123",
                "789123456",
                "234567891",
                "567891234",
                "891234567",
                "345678912",
                "678912345",
                "912345678"
            };

        sudoku.Assign(rows);
        sudoku.ResetAllPencilMarks();

        foreach (var cell in sudoku.Cells)
        {
            if (cell.Empty)
            {
                var expectedMarks = _defaultSymbols.Except(new[] { cell.Value });
                Assert.Equal(expectedMarks, cell.PencilMarks.GetMarksSet());
            }
            else
            {
                Assert.Empty(cell.PencilMarks.GetMarksSet());
            }
        }
    }

    [Fact]
    public void Print_PrintsCorrectly()
    {
        var blockSize = new RowCol(3, 3);
        var sudoku = new Sudoku(blockSize);
        var rows = new[]
        {
                "123456789",
                "456789123",
                "789123456",
                "234567891",
                "567891234",
                "891234567",
                "345678912",
                "678912345",
                "912345678"
            };

        sudoku.Assign(rows);

        string output = CaptureConsole(() => sudoku.Print());

        var expectedOutput = "┌─────────┬─────────┬─────────┐\r\n" +
                             "│ 1  2  3 │ 4  5  6 │ 7  8  9 │\r\n" +
                             "│ 4  5  6 │ 7  8  9 │ 1  2  3 │\r\n" +
                             "│ 7  8  9 │ 1  2  3 │ 4  5  6 │\r\n" +
                             "├─────────┼─────────┼─────────┤\r\n" +
                             "│ 2  3  4 │ 5  6  7 │ 8  9  1 │\r\n" +
                             "│ 5  6  7 │ 8  9  1 │ 2  3  4 │\r\n" +
                             "│ 8  9  1 │ 2  3  4 │ 5  6  7 │\r\n" +
                             "├─────────┼─────────┼─────────┤\r\n" +
                             "│ 3  4  5 │ 6  7  8 │ 9  1  2 │\r\n" +
                             "│ 6  7  8 │ 9  1  2 │ 3  4  5 │\r\n" +
                             "│ 9  1  2 │ 3  4  5 │ 6  7  8 │\r\n" +
                             "└─────────┴─────────┴─────────┘\r\n";

        Assert.Equal(expectedOutput.Replace("\r\n", Environment.NewLine), output);
    }

    [Fact]
    public void FindDifference_FindsDifferencesCorrectly()
    {
        var blockSize = new RowCol(3, 3);
        var sudoku1 = new Sudoku(blockSize);
        var sudoku2 = new Sudoku(blockSize);
        var rows1 = new[]
        {
                "123456789",
                "456789123",
                "789123456",
                "234567891",
                "567891234",
                "891234567",
                "345678912",
                "678912345",
                "912345678"
            };
        var rows2 = new[]
        {
                "123456789",
                "456789123",
                "789123456",
                "234567891",
                "567891234",
                "891234567",
                "345678912",
                "678912345",
                "912345670"
            };

        sudoku1.Assign(rows1);
        sudoku2.Assign(rows2);

        string actualOutput = CaptureConsole(() => sudoku1.FindDifference(sudoku2));

        var expectedOutput = "<< Start Comparison\r\n" +
            "Found different Sudoku solution state\r\n" +
            "Found different cell value at (8,8)\r\n" +
            "Found different pencil mark 8 at (8,8)\r\n" +
            "Found different partition Solution state\r\n" +
            "Different cell count in parition Partition 8 Row (9 cells, 0 empty) for symbol 8\r\n" +
            "Found different partition Solution state\r\n" +
            "Different cell count in parition Partition 17 Column (9 cells, 0 empty) for symbol 8\r\n" +
            "Found different partition Solution state\r\n" +
            "Different cell count in parition Partition 26 Block (9 cells, 0 empty) for symbol 8\r\n" +
            "Finished Comparison >>\r\n";

        Assert.Equal(expectedOutput.Replace("\r\n", Environment.NewLine), actualOutput);
    }

    [Fact]
    public void ContentEquals_ReturnsCorrectly()
    {
        var blockSize = new RowCol(3, 3);
        var sudoku1 = new Sudoku(blockSize);
        var sudoku2 = new Sudoku(blockSize);
        var rows = new[]
        {
                "123456789",
                "456789123",
                "789123456",
                "234567891",
                "567891234",
                "891234567",
                "345678912",
                "678912345",
                "912345678"
            };

        sudoku1.Assign(rows);
        sudoku2.Assign(rows);

        Assert.True(sudoku1.ContentEquals(sudoku2));
    }

    [Fact]
    public void Assign_WithValidRows_AssignsValuesCorrectly()
    {
        // Arrange
        var blockSize = new RowCol(3, 3);
        var symbols = new SymbolSet(9);
        var sudoku = new Sudoku(blockSize, symbols);
        var rows = new List<string>
            {
                "1 3456789",
                "4 6789123",
                "789123456",
                "234567891",
                "567891234",
                "891234567",
                "345678912",
                "678912345",
                "912345678"
            };

        // Act
        sudoku.Assign(rows);

        // Assert
        for (int row = 0; row < 9; row++)
            for (int col = 0; col < 9; col++)
                sudoku[row, col].Should().Be(symbols[rows[row][col]]);
    }

    [Fact]
    public void Assign_WithValidRowsAndPencilMarks_AssignsValuesCorrectly()
    {
        // Arrange
        var blockSize = new RowCol(3, 3);
        var symbols = new SymbolSet(9);
        var sudoku = new Sudoku(blockSize, symbols);
        var rows = new List<string>
            {
                "1| 26|3|4|5| 26|7|8|9",
                "456789123",
                "7891 3456",
                "234567891",
                "5 7891234",
                "891234567",
                "345678912",
                "67891 345",
                "912345678"
            };

        // Act
        sudoku.Assign(rows);

        // Assert
        var row0entires = rows[0].Split('|');
        for (int col = 0; col < 9; col++)
        {
            sudoku[0, col].Should().Be(symbols[row0entires[col][0]]);
        }

        for (int row = 1; row < 9; row++)
            for (int col = 0; col < 9; col++)
                sudoku[row, col].Should().Be(symbols[rows[row][col]]);
    }

    [Fact]
    public void Assign_WithInvalidRowCount_ThrowsArgumentException()
    {
        // Arrange
        var blockSize = new RowCol(3, 3);
        var symbols = new SymbolSet(9);
        var sudoku = new Sudoku(blockSize, symbols);
        var rows = new List<string>
            {
                "123456789",
                "456789123",
                "789123456",
                "234567891",
                "567891234",
                "891234567",
                "345678912",
                "678912345"
            };

        // Act & Assert
        new Action(() => sudoku.Assign(rows)).Should().ThrowExactly<ArgumentException>();
    }

    [Fact]
    public void Assign_WithInvalidColumnCount_ThrowsArgumentException()
    {
        // Arrange
        var symbols = new SymbolSet(9);
        var sudoku = new Sudoku((3,3), symbols);
        var rows = new List<string>
            {
                "123456789",
                "456789123",
                "789123456",
                "234567891",
                "567891234",
                "891234567",
                "345678912",
                "67891234", // Invalid column count
                "912345678"
            };

        // Act & Assert        
        new Action(() => sudoku.Assign(rows)).Should().ThrowExactly<ArgumentException>();
    }

}