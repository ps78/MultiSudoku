using System.Collections;

namespace SudokuLib.Tests;

public class TestExtensions
{
    [Theory]
    [InlineData(3, 2, 3)]
    [InlineData(10, 3, 120)]
    [InlineData(52, 13, 635013559600)]
    public void TestGetCombinationCount(int n, int k, long result)
    {
        Extensions.GetCombinationCount(n, k).Should().Be(result);
    }

    [Fact]
    public void TestCombinationsElements()
    {
        int[] arr = [1, 2, 3];
        int k = 2;
        int[][] comb = [[1, 2], [1, 3], [2, 3]];

        arr.Combinations(k).ToArray().Should().BeEquivalentTo(comb);
    }

    [Fact]
    public void TestToBitString()
    {
        new BitArray([true, false, true, true]).ToBitString().Should().Be("1011");
        new BitArray(3, false).ToBitString().Should().Be("000");
        new BitArray(0).ToBitString().Should().BeEmpty();
    }

    private sealed class NamedItem(string name) : INamed
    {
        public string Name { get; } = name;
    }

    [Theory]
    [InlineData("Row 2", "Row 10")]
    [InlineData("1-2", "1-10")]
    [InlineData("2-1", "10-1")]
    [InlineData("Block 1-9", "Block 1-11")]
    [InlineData("Column 9", "Row 1")]
    [InlineData("C 1-1", "TL 1-1")]
    [InlineData("Row 1", "Row 1 ")]
    public void NaturalNameComparer_OrdersDigitRunsNumerically(string smaller, string larger)
    {
        NaturalNameComparer.Instance.Compare(smaller, larger).Should().BeNegative();
        NaturalNameComparer.Instance.Compare(larger, smaller).Should().BePositive();
        NaturalNameComparer.Instance.Compare(smaller, smaller).Should().Be(0);
    }

    [Fact]
    public void GenerateIds_OrdersNamesNaturally()
    {
        INamed[] items = [new NamedItem("Row 10"), new NamedItem("Row 2"), new NamedItem("Row 1")];

        var ids = items.GenerateIds();

        ids[items[2]].Should().Be(0);   // Row 1
        ids[items[1]].Should().Be(1);   // Row 2
        ids[items[0]].Should().Be(2);   // Row 10
    }
}
