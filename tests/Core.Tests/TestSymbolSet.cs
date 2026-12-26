namespace SudokuLib.Tests;

public class TestSymbolSet
{
    [Fact]
    public void SymbolSet_ShouldConstructWithSizeParameter()
    {
        var s = new SymbolSet(62);
        s.Count.Should().Be(62);
    }

    [Fact]
    public void SymbolSet_ShouldConstructWithStringParameter()
    {
        var s = new SymbolSet("*B^");
        s.Count.Should().Be(3);
    }

    [Fact]
    public void SymbolSet_ShouldFailsConstruction()
    {
        new Action(() => new SymbolSet(500)).Should().ThrowExactly<ArgumentException>();
        new Action(() => new SymbolSet("12 ")).Should().ThrowExactly<ArgumentException>();
        new Action(() => new SymbolSet("12341")).Should().ThrowExactly<ArgumentException>();
    }

    [Fact]
    public void SymbolSet_ShouldHaveSymbolsWithCorrectIndex()
    {
        var s = new SymbolSet(3);
        //s[0].Should().Be(s.None);
        s[1].Value.Should().Be('1');
        s[2].Value.Should().Be('2');
        s[3].Value.Should().Be('3');
       // new Action(() => Console.WriteLine(s[4])).Should().ThrowExactly<IndexOutOfRangeException>();
    }

    [Fact]
    public void SymbolSet_ShouldHaveSymbolsWithCorrectValue()
    {
        var s = new SymbolSet(3);
        s[s.NoneChars[0]].Should().Be(s.None);
        s['1'].Value.Should().Be('1');
        s['2'].Value.Should().Be('2');
        s['3'].Value.Should().Be('3');
        new Action(() => Console.WriteLine(s['4'])).Should().ThrowExactly<IndexOutOfRangeException>();
    }

    [Fact]
    public void SymbolSet_ShouldEnumerateSymbols()
    {
        var s = new SymbolSet("ABCD");
        var lst = new List<Symbol>();
        foreach (var symbol in s)
            lst.Add(symbol);

        lst.Should().BeEquivalentTo(new[] { s['A'], s['B'], s['C'], s['D'] });
    }
}
