using SudokuLib;

namespace SudokuLib.Tests;

public class TestCell
{
    private readonly SymbolSet _symbols = new SymbolSet(9);

    [Fact]
    public void Cell_ShouldBeEmptyWithName_WhenInitialized()
    {
        var cell = new Cell(1, _symbols, "XY");

        cell.Empty.Should().BeTrue();
        cell.Value.IsNone.Should().BeTrue();
        cell.Name.Should().Be("XY");
        cell.PencilMarks.GetMarksSet().Should().HaveCount(9);
    }

    [Fact]
    public void Cell_ShouldNotBeEmpty_WhenInitializedWithValue()
    {
        var cell = new Cell(1, _symbols[1], _symbols, "XY");

        cell.Empty.Should().BeFalse();
        cell.Value.Should().Be(_symbols[1]);
        cell.Name.Should().Be("XY");
        cell.PencilMarks.GetMarksSet().Should().BeEmpty();
    }

    [Fact]
    public void Cell_ShouldClearPencilMarks_WhenValueIsSet()
    {
        var cell = new Cell(1, _symbols);
        cell.PencilMarks.SetAll();
        cell.Value = _symbols[1];
        cell.PencilMarks.GetMarksSet().Should().BeEmpty();
    }

    [Fact]
    public void Cell_ShouldSetAllPencilMarks_WhenValueIsCleared()
    {
        var cell = new Cell(1, _symbols);
        cell.Value = _symbols[1];
        cell.Value = _symbols.None;
        cell.PencilMarks.GetMarksSet().Should().HaveCount(9);
    }

    [Fact]
    public void Cell_ShouldAttachToPartition()
    {
        var sym = new SymbolSet(2);

        var c1 = new Cell(0, sym);
        var c2 = new Cell(1, sym);
        var c3 = new Cell(2, sym);
        
        var p1 = new Partition(0, PartitionType.Row, [c1, c2], sym);
        var p2 = new Partition(1, PartitionType.Row, [c2, c3], sym);

        c1.Partitions.Should().BeEquivalentTo([p1]);
        c2.Partitions.Should().BeEquivalentTo([p1, p2]);
        c3.Partitions.Should().BeEquivalentTo([p2]);
    }

    [Fact]
    public void Cell_ShouldDetachFromPartition()
    {
        var sym = new SymbolSet(1);
        var cell = new Cell(1, sym);
        var partition = new Partition(1, PartitionType.Row, [cell], sym);
        cell.DetachFromPartition(partition);
        cell.Partitions.Should().NotContain(partition);
    }

    [Fact]
    public void Cell_ShouldReturnCorrectPartitions()
    {
        var sym = new SymbolSet(1);
        var cell = new Cell(1, sym);
        var row = new Partition(1, PartitionType.Row, [cell], sym);
        var col = new Partition(2, PartitionType.Column, [cell], sym);
        var block = new Partition(3, PartitionType.Block, [cell], sym);

        cell.Rows.Should().Contain(row);
        cell.Row(null).Should().BeSameAs(row);
        cell.Partition(PartitionType.Row, null).Should().Contain(row);

        cell.Cols.Should().Contain(col);
        cell.Col(null).Should().BeSameAs(col);
        cell.Partition(PartitionType.Column, null).Should().Contain(col);

        cell.Blocks.Should().Contain(block);
        cell.Block(null).Should().BeSameAs(block);
        cell.Partition(PartitionType.Block, null).Should().Contain(block);
    }

    [Fact]
    public void Cell_ShouldRestoreState()
    {
        var cell = new Cell(0, _symbols[1], _symbols);
        cell.PencilMarks[1] = true;
        cell.PencilMarks[2] = false;
        cell.PencilMarks[3] = true;

        var state = cell.GetState();

        cell.Value = _symbols[3];
        cell.PencilMarks.ClearAll();

        cell.RestoreState(state);

        cell.Value.Should().Be(_symbols[1]);
        cell.PencilMarks[1].Should().BeTrue();
        cell.PencilMarks[2].Should().BeFalse();
        cell.PencilMarks[3].Should().BeTrue();
    }
}
