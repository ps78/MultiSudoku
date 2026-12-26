namespace SudokuLib.Api.Tests;

/// <summary>
/// The rule that keeps two boards of one technique from being the same picture. The selection
/// itself is exercised by the stored files, in <see cref="TestTechniquePractice"/>.
/// </summary>
public class TestExampleSelector
{
    private const string Board =
        "000000040902004001070050090003007000040060000690100800320000180850900060000080003";

    [Fact]
    public void TestABoardLooksLikeItself()
    {
        ExampleSelector.LookAlike(Board, Board).Should().BeTrue();
    }

    [Fact]
    public void TestTheNextStepOfTheSameSolveLooksAlike()
    {
        ExampleSelector.LookAlike(Board, Changed(Board, 1)).Should().BeTrue();
    }

    [Fact]
    public void TestTheLineIsAThirdOfTheBoard()
    {
        ExampleSelector.LookAlike(Board, Changed(Board, 26)).Should().BeTrue();
        ExampleSelector.LookAlike(Board, Changed(Board, 27)).Should().BeFalse();
    }

    [Fact]
    public void TestBoardsOfDifferentSizesAreNeverAlike()
    {
        ExampleSelector.LookAlike(Board, Board[..16]).Should().BeFalse();
    }

    /// <summary>The board with its first <paramref name="cells"/> cells holding something else.</summary>
    private static string Changed(string board, int cells)
        => string.Concat(board.Select((c, i) => i < cells ? (c == '0' ? '5' : '0') : c));
}
