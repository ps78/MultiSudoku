namespace SudokuLib.Data.Tests;

public class TestValueStrings
{
    [Fact]
    public void TestLayoutWhitespaceIsRemoved()
    {
        ValueStrings.Normalise("123\r\n456\t789").Should().Be("123456789");
    }

    [Theory]
    [InlineData("1.3")]
    [InlineData("1 3")]
    [InlineData("103")]
    public void TestEveryWayOfWritingAnEmptyCellBecomesZero(string values)
    {
        ValueStrings.Normalise(values).Should().Be("103");
    }

    [Fact]
    public void TestASpaceBecomesAnEmptyCellRatherThanDisappearing()
    {
        // the distinction matters: a space is one of SymbolSet's none characters, so stripping it
        // would shorten the puzzle instead of marking a blank
        ValueStrings.Normalise("1 3").Should().HaveLength(3);
    }

    [Fact]
    public void TestSymbolsBeyondDigitsSurvive()
    {
        ValueStrings.Normalise("A0B.C").Should().Be("A0B0C");
    }

    [Fact]
    public void TestGivensAreCounted()
    {
        ValueStrings.CountGivens("103050").Should().Be(3);
    }

    [Fact]
    public void TestAnEmptyPuzzleHasNoGivens()
    {
        ValueStrings.CountGivens("000000").Should().Be(0);
    }
}
