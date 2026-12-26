using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SudokuLib.Tests;

public class TestPOCOsFixture
{
    public Sudoku Sudoku;
    public TestPOCOsFixture() => Sudoku = new Sudoku((3, 3));
}

public class TestPOCOs(TestPOCOsFixture fixture) :IClassFixture<TestPOCOsFixture>
{
    private readonly TestPOCOsFixture _fixture = fixture;


    [Fact]
    public void TestCellPair()
    {
        var s = _fixture.Sudoku;
        var c1 = s.Cell(0, 1);
        var c2 = s.Cell(1, 0);
        var c3 = s.Cell(1, 1);

        var cp1 = new CellPair(c1, c2);
        var cp2 = new CellPair(c2, c1);
        var cp3 = new CellPair(c1, c3);

        cp1.Contains(c1);
        cp1.Contains(c2);
        cp1.Equals(cp2).Should().BeTrue();
        (cp1 == cp2).Should().BeTrue();
        cp1.Equals(cp3).Should().BeFalse();
        (cp1 != cp3).Should().BeTrue();
    }

    [Fact]
    public void TestCellTriple()
    {
        var s = _fixture.Sudoku;
        var c1 = s.Cell(0, 1);
        var c2 = s.Cell(1, 0);
        var c3 = s.Cell(1, 1);
        var c4 = s.Cell(1, 2);

        var ct1 = new CellTriple(c1, c2, c3);
        var ct2 = new CellTriple(c3, c2, c1);
        var ct3 = new CellTriple(c1, c2, c4);

        ct1.Contains(c1);
        ct1.Contains(c2);
        ct1.Contains(c3);
        ct1.Equals(ct2).Should().BeTrue();
        (ct1 == ct2).Should().BeTrue();
        ct1.Equals(ct3).Should().BeFalse();
        (ct1 != ct3).Should().BeTrue();
    }

    [Fact]
    public void TestCellQuadruple()
    {
        var s = _fixture.Sudoku;
        var c1 = s.Cell(0, 1);
        var c2 = s.Cell(1, 0);
        var c3 = s.Cell(1, 1);
        var c4 = s.Cell(1, 2);
        var c5 = s.Cell(2, 2);

        var cq1 = new CellQuadruple(c1, c2, c3, c4);
        var cq2 = new CellQuadruple(c4, c3, c2, c1);
        var cq3 = new CellQuadruple(c1, c2, c4, c5);

        cq1.Contains(c1);
        cq1.Contains(c2);
        cq1.Contains(c3);
        cq1.Contains(c4);
        cq1.Equals(cq2).Should().BeTrue();
        (cq1 == cq2).Should().BeTrue();
        cq1.Equals(cq3).Should().BeFalse();
        (cq1 != cq3).Should().BeTrue();
    }

    [Fact]
    public void TestPartitionPair()
    {
        var s = _fixture.Sudoku;
        var p1 = s.Rows[0];
        var p2 = s.Rows[1];
        var p3 = s.Cols[0];
        
        var partitionPair1 = new PartitionPair(p1, p2);
        var partitionPair2 = new PartitionPair(p2, p1);
        var partitionPair3 = new PartitionPair(p1, p3);

        partitionPair1.Contains(p1);
        partitionPair1.Contains(p2);
        partitionPair1.Equals(partitionPair2).Should().BeTrue();
        (partitionPair1 == partitionPair2).Should().BeTrue();
        partitionPair1.Equals(partitionPair3).Should().BeFalse();
        (partitionPair1 != partitionPair3).Should().BeTrue();
    }


    [Fact]
    public void TestCellSymbolPair()
    {
        var s = _fixture.Sudoku;
        Cell c1 = s.Cell(0, 0);
        Cell c2 = s.Cell(0, 1);
        Cell c3 = s.Cell(1, 0);
        Cell c4 = s.Cell(1, 1);
        Symbol s1 = s.Symbols[1];
        Symbol s2 = s.Symbols[2];
        Symbol s3 = s.Symbols[3];
        Symbol s4 = s.Symbols[4];

        var cellSymbolPair1 = new CellSymbolPair(c1, c2, s1, s2);
        var cellSymbolPair2 = new CellSymbolPair(c2, c1, s2, s1);
        var cellSymbolPair3 = new CellSymbolPair(c1, c3, s1, s3);

        cellSymbolPair1.Contains(c1);
        cellSymbolPair1.Contains(c2);
        cellSymbolPair1.Contains(s1);
        cellSymbolPair1.Contains(s2);
        cellSymbolPair1.Equals(cellSymbolPair2).Should().BeTrue();
        (cellSymbolPair1 == cellSymbolPair2).Should().BeTrue();
        cellSymbolPair1.Equals(cellSymbolPair3).Should().BeFalse();
        (cellSymbolPair1 != cellSymbolPair3).Should().BeTrue();
        (cellSymbolPair1.SymbolPair == cellSymbolPair2.SymbolPair).Should().BeTrue();
        (cellSymbolPair1.CellPair == cellSymbolPair2.CellPair).Should().BeTrue();
        (cellSymbolPair1.SymbolPair != cellSymbolPair3.SymbolPair).Should().BeTrue();
        (cellSymbolPair1.CellPair != cellSymbolPair3.CellPair).Should().BeTrue();
    }

    [Fact]
    public void TestCellSymbolGroup()
    {
        var s = _fixture.Sudoku;
        Cell c1 = s.Cell(0, 0);
        Cell c2 = s.Cell(0, 1);
        Cell c3 = s.Cell(1, 0);
        Symbol s1 = s.Symbols[1];
        Symbol s2 = s.Symbols[2];
        Symbol s3 = s.Symbols[3];

        var cellSymbolGroup1 = new CellSymbolGroup(c1, [ s1, s2 ]);
        var cellSymbolGroup2 = new CellSymbolGroup(c1, [ s2, s1 ]);
        var cellSymbolGroup3 = new CellSymbolGroup(c2, [ s1, s3 ]);

        cellSymbolGroup1.Contains(c1).Should().BeTrue();
        cellSymbolGroup1.Contains(s1).Should().BeTrue();
        cellSymbolGroup1.Contains(s2).Should().BeTrue();
        cellSymbolGroup1.Equals(cellSymbolGroup2).Should().BeTrue();
        (cellSymbolGroup1 == cellSymbolGroup2).Should().BeTrue();
        cellSymbolGroup1.Equals(cellSymbolGroup3).Should().BeFalse();
        (cellSymbolGroup1 != cellSymbolGroup3).Should().BeTrue();
    }

    [Fact]
    public void TestSingleSymbolCellPair()
    {
        var s = _fixture.Sudoku;
        CellPair cp1 = new([s.Cell(0, 0), s.Cell(1, 1)]);
        CellPair cp2 = new([s.Cell(1, 1), s.Cell(0, 0)]);
        CellPair cp3 = new([s.Cell(1, 0), s.Cell(1, 1)]);

        Symbol s1 = s.Symbols[1];
        Symbol s2 = s.Symbols[2];

        var scp1 = new SingleSymbolCellPair(s1, cp1);
        var scp2 = new SingleSymbolCellPair(s1, cp2);
        var scp3 = new SingleSymbolCellPair(s2, cp2);

        scp1.Contains(cp1.Cell1).Should().BeTrue();
        scp1.Contains(cp1.Cell2).Should().BeTrue();
        scp1.Contains(s1).Should().BeTrue();
        scp1.Equals(scp2).Should().BeTrue();
        (scp1 == scp2).Should().BeTrue();
        scp1.Equals(scp3).Should().BeFalse();
        (scp1 != scp3).Should().BeTrue();
    }

    [Fact]
    public void TestIntersection()
    {
        var s = _fixture.Sudoku;
        Cell c1 = s.Cell(0, 0);
        Cell c2 = s.Cell(0, 1);
        Cell c3 = s.Cell(1, 0);
        Cell c4 = s.Cell(1, 1);
        Partition p1 = new(1, PartitionType.Row, [c1, c2], new SymbolSet(2));
        Partition p2 = new(2, PartitionType.Row, [c2, c3], new SymbolSet(2));
        Partition p3 = new(3, PartitionType.Row, [c4, c1, c2], new SymbolSet(3));

        Intersection i1 = new(p1, p2);
        Intersection i2 = new(p2, p1);
        Intersection i3 = new(p2, p3);

        i1.Equals(i2).Should().BeTrue();
        (i1 == i2).Should().BeTrue();
        i1.Equals(i3).Should().BeFalse();
        (i1 != i3).Should().BeTrue();

        i1.Cells.Should().BeEquivalentTo([c2]);
        i2.Cells.Should().BeEquivalentTo([c2]);
        i3.Cells.Should().BeEquivalentTo([c2]);
        (i2.Partition1 == p1).Should().BeTrue();
        (i2.Partition2 == p2).Should().BeTrue();
    }
}
