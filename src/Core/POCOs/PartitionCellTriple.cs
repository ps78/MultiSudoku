namespace SudokuLib.POCOs;

/// <summary>
/// A partition with a triple of cells inside that partition
/// </summary>
public readonly struct PartitionCellTriple(Partition partition, CellTriple cellTriple) 
    : IEquatable<PartitionCellTriple>, IOrderedCellCollection, IOrderedPartitionCollection
{
    public readonly Partition Partition = partition;

    public readonly CellTriple CellTriple = cellTriple;

    public Cell Cell1 => CellTriple.Cell1;

    public Cell Cell2 => CellTriple.Cell2;

    public Cell Cell3 => CellTriple.Cell3;

    public IReadOnlyList<Cell> Cells => CellTriple.Cells;

    public IReadOnlyList<Partition> Partitions => [Partition];

    /// <summary>
    /// Returns the partitions crossing the Partition through the 3 cells.
    /// </summary>
    public PartitionTriple GetCrossPartitions()
    {
        if (Partition.Type == PartitionType.Block)
        {
            throw new InvalidOperationException("A block partition does not have a cross partition");
        }
        else
        {
            var part = Partition;
            var p1 = Cell1.Partitions.Where(p => p.Type != part.Type && p.Type != PartitionType.Block).First();
            var p2 = Cell2.Partitions.Where(p => p.Type != part.Type && p.Type != PartitionType.Block).First();
            var p3 = Cell3.Partitions.Where(p => p.Type != part.Type && p.Type != PartitionType.Block).First();

            return new PartitionTriple(p1, p2, p3);
        }
    }

    public PartitionCellTriple(Partition partition, IEnumerable<Cell> cells) : this(partition, new CellTriple(cells)) { }

    public PartitionCellTriple(Partition partition, Cell cell1, Cell cell2, Cell cell3) : this(partition, new CellTriple(cell1, cell2, cell3)) { }
    
    public bool Contains(Cell cell) => CellTriple.Contains(cell);

    public bool Contains(Partition partition) => Partition == partition;

    public bool Equals(PartitionCellTriple other) => Partition == other.Partition && CellTriple == other.CellTriple;

    public override string ToString() => $"({Partition},{CellTriple})";

    public override bool Equals(object? obj) => obj is PartitionCellTriple triple && Equals(triple);

    public static bool operator ==(PartitionCellTriple left, PartitionCellTriple right) => left.Equals(right);

    public static bool operator !=(PartitionCellTriple left, PartitionCellTriple right) => !left.Equals(right);

    public override int GetHashCode() => Partition.GetHashCode() ^ CellTriple.GetHashCode();

    public static implicit operator ValueTuple<CellTriple, Partition>(PartitionCellTriple t) => (t.CellTriple, t.Partition);

    public static implicit operator ValueTuple<Partition, CellTriple>(PartitionCellTriple t) => (t.Partition, t.CellTriple);

    public static implicit operator PartitionCellTriple(ValueTuple<Partition, CellTriple> t) => new(t.Item1, t.Item2);

    public static implicit operator PartitionCellTriple(ValueTuple<CellTriple, Partition> t) => new(t.Item2, t.Item1);

    public void Deconstruct(out CellTriple cellTriple, out Partition partition) => (partition, cellTriple) = (Partition, CellTriple);
}
