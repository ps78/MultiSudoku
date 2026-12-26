namespace SudokuLib.Tests;

public class TestSymbol
{
    [Fact]
    public void Symbol_ConstructorShouldBeConsistent()
    {
        var s = new Symbol('X', 17);

        s.Value.Should().Be('X');
        s.Index.Should().Be(17);
    }

    [Theory]
    [InlineData('1', 1, '1', 1, true)]
    [InlineData('A', 1, 'B', 1, false)]
    [InlineData('A', 1, 'A', 2, false)]
    [InlineData(' ', 0, '2', 0, false)]
    [InlineData('0', 0, '0', 0, true)]
    public void Symbol_ShouldBeEqualToSymbol(char char1, int index1, char char2, int index2, bool isEqual)
    {
        Symbol s1 = new(char1, index1);
        Symbol s2 = new(char2, index2);

        (s1.Equals(s2)).Should().Be(isEqual);
        (s1 == s2).Should().Be(isEqual);
        (s1 != s2).Should().Be(!isEqual);
    }

    [Theory]
    [InlineData('1', 1, '1', true)]
    [InlineData('A', 1, 'B', false)]
    [InlineData('A', 1, ' ', false)]
    [InlineData(' ', 0, ' ', true)]
    [InlineData('0', 0, '0', true)]
    [InlineData(' ', 0, '9', false)]
    public void Symbol_ShouldBeEqualToChar_WhenCharIsEqual(char char1, int index1, char char2, bool isEqual)
    {
        Symbol s1 = new(char1, index1);

        (s1.Equals(char2)).Should().Be(isEqual);
        (s1 == char2).Should().Be(isEqual);
        (s1 != char2).Should().Be(!isEqual);
    }
    
    [Theory]
    [InlineData('1', 1, 1, true)]
    [InlineData('A', 3, 3, true)]
    [InlineData('A', 1, 2, false)]
    [InlineData(' ', 0, 0, true)]
    [InlineData(' ', 1, 0, false)]
    public void Symbol_ShouldBeEqualToInt_WhenIndexIsEqual(char char1, int index1, int index2, bool isEqual)
    {
        Symbol s1 = new(char1, index1);

        (s1.Equals(index2)).Should().Be(isEqual);
        (s1 == index2).Should().Be(isEqual);
        (s1 != index2).Should().Be(!isEqual);
    }

    [Fact]
    public void Symbol_ShouldCastToInt()
    {
        foreach (int i in new[] { 0, 1, 2, 3 })
        {
            var s = new Symbol('X', i);
            ((int)s).Should().Be(i);
        }
    }

    [Fact]
    public void Symbol_ShouldCastToChar()
    {
        foreach (char ch in new[] { ' ', '0', '1', 'A' })
        {
            var s = new Symbol(ch, 1);
            ((char)s).Should().Be(ch);
        }
    }

    [Theory]
    [InlineData('1', 1, "1")]
    [InlineData('X', 9, "X")]
    [InlineData(' ', 1, " ")]
    [InlineData('0', 1, "0")]
    public void Symbol_ToString_ShouldReturnValue(char symbolChar, int symbolIdx, string str)
    {
        var s = new Symbol(symbolChar, symbolIdx);
        s.ToString().Should().Be(str);
    }

    [Theory]
    [InlineData('A', 1, 'B', 1, false)]
    [InlineData('X', 5, 'X', 5, true)]
    [InlineData(' ', 0, '0', 0, false)]
    [InlineData('3', 0, '3', 1, false)]
    public void Symbol_GetHashCode_ShouldReturnSameForSameSymbol(char ch1, int idx1, char ch2, int idx2, bool sameHashCode)
    {
        var s1code = new Symbol(ch1, idx1).GetHashCode();
        var s2code = new Symbol(ch2, idx2).GetHashCode();

        (s1code == s2code).Should().Be(sameHashCode);
    }

    [Fact]
    public void Symbol_Index0ShouldBeNone()
    {
        new Symbol('X', 0).IsNone.Should().BeTrue();
        new Symbol('X', 1).IsNone.Should().BeFalse();
    }   
}