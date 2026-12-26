namespace SudokuLib.Api.Tests;

/// <summary>
/// The rule the branched pass picks its puzzles by. The mining itself is exercised by the stored
/// files, in <see cref="TestTechniqueLibrary"/> and <see cref="TestTechniquePractice"/>.
/// </summary>
public class TestExampleMiner
{
    private const string Puzzle =
        "000000040902004001070050090003007000040060000690100800320000180850900060000080003";

    [Fact]
    public void TestAPuzzleIsItsOwnRelative()
    {
        ExampleMiner.Relatives(Puzzle, Puzzle).Should().BeTrue();
    }

    [Fact]
    public void TestAPuzzleAClueApartIsARelative()
    {
        string oneMore = "1" + Puzzle[1..];
        string oneFewer = Puzzle[..7] + "0" + Puzzle[8..];

        ExampleMiner.Relatives(Puzzle, oneMore).Should().BeTrue();
        ExampleMiner.Relatives(Puzzle, oneFewer).Should().BeTrue();
    }

    /// <summary>
    /// Two puzzles laid out on the same pattern of clues agree on every blank cell, which is most of
    /// them, and are still different puzzles.
    /// </summary>
    [Fact]
    public void TestTheSamePatternOfCluesWithOtherDigitsIsNotARelative()
    {
        string relabelled = string.Concat(Puzzle.Select(c => c == '0' ? '0' : (char)('1' + (c - '0') % 9)));

        ExampleMiner.Relatives(Puzzle, relabelled).Should().BeFalse();
    }

    [Fact]
    public void TestPuzzlesOfDifferentSizesAreNeverRelatives()
    {
        ExampleMiner.Relatives(Puzzle, Puzzle[..16]).Should().BeFalse();
    }
}
