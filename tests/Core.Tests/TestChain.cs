using FluentAssertions.Collections;

namespace SudokuLib.Tests;

public class TestChain
{
    // Sudoku with 17 cells with two candidates used for testing
    public Sudoku S;
    public Cell[] Cells;
    public Cell[] LongChainCells;
    public Symbol[] LongChainLinksOpen;
    public Symbol[] LongChainLinksClosed;

    public TestChain()
    {
        // setup shared test data
        S = new Sudoku((3, 3), "769520038201630759305709002518396274427050396693472581850007903136945827970003015");
        Cells = S.Cells.Where(c => c.PencilMarks.CountSet == 2).ToArray();

        // (0-5)-1-(2-4)-8-(8-4)-6-(6-4)-1-(6-3)-2-(8-3)-8-(4,3)-1-(4,5)-8-(1-5) { -4-(0-5) }
        LongChainCells = [Cells[0], Cells[5], Cells[15], Cells[11], Cells[10], Cells[14], Cells[7], Cells[8], Cells[3]];
        LongChainLinksOpen = [S.Symbols[1], S.Symbols[8], S.Symbols[6], S.Symbols[1], S.Symbols[2], S.Symbols[8], S.Symbols[1], S.Symbols[8]];
        LongChainLinksClosed = LongChainLinksOpen.Concat([S.Symbols[4]]).ToArray();

        /* Cells: (row-col) : marks:
          0  (0-5) : 1,4
          1  (0-6) : 1,4
          2  (1-1) : 4,8
          3  (1-5) : 4,8
          4  (2-1) : 4,8
          5  (2-4) : 1,8
          6  (2-7) : 4,6
          7  (4-3) : 1,8
          8  (4-5) : 1,8
          9  (6-2) : 2,4
         10  (6-3) : 1,2
         11  (6-4) : 1,6
         12  (6-7) : 4,6
         13  (8-2) : 2,4
         14  (8-3) : 2,8
         15  (8-4) : 6,8
         16  (8-6) : 4,6
        */
    }

    [Fact]
    public void TestDefaultConstructor()
    {
        var chain = new DoubleChain();

        chain.Length.Should().Be(0);
        chain.Invoking(c => c.StartCell).Should().Throw<InvalidOperationException>();
        chain.Invoking(c => c.EndCell).Should().Throw<InvalidOperationException>();
        chain.IsClosed.Should().BeFalse();
    }

    [Fact]
    public void TestSingleCellConstructor()
    {
        var cell = Cells[0];
        var chain = new DoubleChain(cell);

        chain.Length.Should().Be(1);
        chain.StartCell.Should().BeSameAs(cell);
        chain.EndCell.Should().BeSameAs(cell);
        chain.Cells.Should().Equal([cell]);
        chain.Links.Should().BeEmpty();
        chain.IsClosed.Should().BeFalse();
    }

    [Fact]
    public void TestCellsConstructor()
    {
        var chain = new DoubleChain(LongChainCells);

        for (int i = 0; i < LongChainCells.Length; i++)
            chain.Cells[i].Should().BeSameAs(LongChainCells[i]);

        for (int i = 0; i < LongChainLinksOpen.Length; i++)
            chain.Links[i].Should().Be(LongChainLinksOpen[i]);
    }

    [Fact]
    public void TestCopyConstructor()
    {
        var origChain = new DoubleChain(LongChainCells[0..^1]);

        var copyChain = new DoubleChain(origChain);
        origChain.TryAppend(LongChainCells[^1], out origChain);

        origChain.Length.Should().Be(9);
        copyChain.Length.Should().Be(8);
    }

    [Fact]
    public void TestAppendSingle()
    {
        Cell start = Cells[0], end = Cells[1];
        var chain = new DoubleChain(start);

        chain.TryAppend(end, out DoubleChain newChainD).Should().BeTrue();
        chain.TryAppend(end, out DoubleChain newChain1, S.Symbols[1]).Should().BeTrue();
        chain.TryAppend(end, out DoubleChain newChain4, S.Symbols[4]).Should().BeTrue();
        chain.TryAppend(Cells[15], out _).Should().BeFalse();

        newChainD.Length.Should().Be(2);
        newChain1.Length.Should().Be(2);
        newChain4.Length.Should().Be(2);

        newChainD.StartCell.Should().BeSameAs(start);
        newChain1.StartCell.Should().BeSameAs(start);
        newChain4.StartCell.Should().BeSameAs(start);
        newChainD.EndCell.Should().BeSameAs(end);
        newChain1.EndCell.Should().BeSameAs(end);
        newChain4.EndCell.Should().BeSameAs(end);

        newChainD.GetLinks(start).Should().Be((S.Symbols.None, S.Symbols[1]));
        newChainD.GetLinks(end).Should().Be((S.Symbols[1], S.Symbols.None));
        newChain1.GetLinks(start).Should().Be((S.Symbols.None, S.Symbols[1]));
        newChain1.GetLinks(end).Should().Be((S.Symbols[1], S.Symbols.None));
        newChain4.GetLinks(start).Should().Be((S.Symbols.None, S.Symbols[4]));
        newChain4.GetLinks(end).Should().Be((S.Symbols[4], S.Symbols.None));
    }

    [Fact]
    public void TestAppendMultiple()
    {
        var chain = new DoubleChain();

        chain.TryAppend(LongChainCells, out DoubleChain newChain).Should().BeTrue();

        newChain.Length.Should().Be(9);
        newChain.IsClosed.Should().BeFalse();
        newChain.StartCell.Should().BeSameAs(LongChainCells[0]);
        newChain.EndCell.Should().BeSameAs(LongChainCells[^1]);
        newChain.Cells.Should().Equal(LongChainCells);
        newChain.Links.Should().Equal(LongChainLinksOpen);
    }

    [Fact]
    public void TestContains()
    {
        var chain = new DoubleChain(LongChainCells);

        foreach (var cell in Cells)
            chain.Contains(cell).Should().Be(LongChainCells.Contains(cell));
    }

    [Fact]
    public void TestIndex()
    {
        var chain = new DoubleChain(LongChainCells);

        for (int i = 0; i < LongChainCells.Length; i++)
            chain.GetIndex(LongChainCells[i]).Should().Be(i);

        foreach (var cell in Cells.Where(c => !LongChainCells.Contains(c)))
            chain.GetIndex(cell).Should().Be(-1);
    }

    [Fact]
    public void TestGetLinks()
    {
        // (0-5)-1-(2-4)-8-(8-4)-6-(6-4)-1-(6-3)-2-(8-3)-8-(4,3)-1-(4,5)-8-(1-5)
        var chain = new DoubleChain(LongChainCells);

        chain.GetLinks(LongChainCells[0]).Should().Be((S.Symbols.None, S.Symbols[1]));
        chain.GetLinks(LongChainCells[1]).Should().Be((S.Symbols[1], S.Symbols[8]));
        chain.GetLinks(LongChainCells[2]).Should().Be((S.Symbols[8], S.Symbols[6]));
        chain.GetLinks(LongChainCells[3]).Should().Be((S.Symbols[6], S.Symbols[1]));
        chain.GetLinks(LongChainCells[4]).Should().Be((S.Symbols[1], S.Symbols[2]));
        chain.GetLinks(LongChainCells[5]).Should().Be((S.Symbols[2], S.Symbols[8]));
        chain.GetLinks(LongChainCells[6]).Should().Be((S.Symbols[8], S.Symbols[1]));
        chain.GetLinks(LongChainCells[7]).Should().Be((S.Symbols[1], S.Symbols[8]));
        chain.GetLinks(LongChainCells[8]).Should().Be((S.Symbols[8], S.Symbols.None));
    }

    [Fact]
    public void TestTryClose()
    {
        // (0-5)-1-(2-4)-8-(8-4)-6-(6-4)-1-(6-3)-2-(8-3)-8-(4,3)-1-(4,5)-8-(1-5) { -4-(0-5) }
        var chain = new DoubleChain(LongChainCells);

        chain.TryClose(out DoubleChain closedChain).Should().BeTrue();

        closedChain.Length.Should().Be(LongChainCells.Length);
        closedChain.IsClosed.Should().BeTrue();
        closedChain.GetLinks(LongChainCells[0]).Should().Be((S.Symbols[4], S.Symbols[1]));
        closedChain.GetLinks(LongChainCells[^1]).Should().Be((S.Symbols[8], S.Symbols[4]));
    }

    [Fact]
    public void TestCreateClosedChains()
    {
        // (0-5)-1-(2-4)-8-(8-4)-6-(6-4)-1-(6-3)-2-(8-3)-8-(4,3)-1-(4,5)-8-(1-5) { -4-(0-5) }
        var chain = new DoubleChain(LongChainCells);

        var closedChains = chain.CreateClosedChains().ToArray();

        // TODO: add better test case that creates more than one closed chain

        closedChains.Length.Should().Be(1);
    }

    [Fact]
    public void TestEqualsForwardClosed()
    {
        var chain1 = new DoubleChain(new[] { Cells[0], Cells[5], Cells[15], Cells[11], Cells[10], Cells[14], Cells[7], Cells[8], Cells[3] });
        chain1.TryClose(out chain1);

        var chain2 = new DoubleChain(new[] { Cells[8], Cells[3], Cells[0], Cells[5], Cells[15], Cells[11], Cells[10], Cells[14], Cells[7] });
        chain2.TryClose(out chain2);

        chain1.Equals(chain2).Should().BeTrue();
    }

    [Fact]
    public void TestEqualsForwardOpen()
    {
        var chain1 = new DoubleChain(new[] { Cells[0], Cells[5], Cells[15], Cells[11] });

        var chain2 = new DoubleChain(new[] { Cells[0], Cells[5], Cells[15], Cells[11] });

        chain1.Equals(chain2).Should().BeTrue();
    }

    [Fact]
    public void TestEqualsBackwardsClosed()
    {
        var chain1 = new DoubleChain(new[] { Cells[0], Cells[5], Cells[15], Cells[11], Cells[10], Cells[14], Cells[7], Cells[8], Cells[3] });
        chain1.TryClose(out chain1);

        var chain2 = new DoubleChain(new[] { Cells[7], Cells[14], Cells[10], Cells[11], Cells[15], Cells[5], Cells[0], Cells[3], Cells[8] });
        chain2.TryClose(out chain2);

        chain1.Equals(chain2).Should().BeTrue();
    }

    [Fact]
    public void TestEqualsBackwardsOpen()
    {
        var chain1 = new DoubleChain(new[] { Cells[0], Cells[5], Cells[15], Cells[11] });

        var chain2 = new DoubleChain(new[] { Cells[11], Cells[15], Cells[5], Cells[0] });

        chain1.Equals(chain2).Should().BeTrue();
    }
}
