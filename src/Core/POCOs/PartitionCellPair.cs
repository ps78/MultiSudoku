namespace SudokuLib.POCOs;

/// <summary>
/// A partition with a pair of cells inside that partition
/// </summary>
public readonly struct PartitionCellPair(Partition partition, CellPair cellPair) 
    : IEquatable<PartitionCellPair>, IOrderedCellCollection, IOrderedPartitionCollection
{
    public readonly Partition Partition = partition;

    public readonly CellPair CellPair = cellPair;

    public Cell Cell1 => CellPair.Cell1;

    public Cell Cell2 => CellPair.Cell2;

    public IReadOnlyList<Cell> Cells => CellPair.Cells;

    public IReadOnlyList<Partition> Partitions => [Partition];

    /// <summary>
    /// Returns the partitions crossing the Partition through the 2 cells.
    /// </summary>
    public PartitionPair GetCrossPartitions()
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

            return new PartitionPair(p1, p2);
        }
    }

    public PartitionCellPair(Partition partition, IEnumerable<Cell> cells) : this(partition, new CellPair(cells)) { }

    public PartitionCellPair(Partition partition, Cell cell1, Cell cell2) : this(partition, new CellPair(cell1, cell2)) { }

    public bool Contains(Cell cell) => CellPair.Contains(cell);

    public bool Contains(Partition partition) => Partition == partition;

    public bool Equals(PartitionCellPair other) => Partition == other.Partition && CellPair == other.CellPair;

    public override string ToString() => $"({Partition},{CellPair})";

    public override bool Equals(object? obj) => obj is PartitionCellPair pair && Equals(pair);

    public static bool operator ==(PartitionCellPair left, PartitionCellPair right) => left.Equals(right);

    public static bool operator !=(PartitionCellPair left, PartitionCellPair right) => !left.Equals(right);

    public override int GetHashCode() => Partition.GetHashCode() ^ CellPair.GetHashCode();

    public static implicit operator ValueTuple<CellPair, Partition>(PartitionCellPair t) => (t.CellPair, t.Partition);

    public static implicit operator ValueTuple<Partition, CellPair>(PartitionCellPair t) => (t.Partition, t.CellPair);

    public static implicit operator PartitionCellPair(ValueTuple<Partition, CellPair> t) => new(t.Item1, t.Item2);

    public static implicit operator PartitionCellPair(ValueTuple<CellPair, Partition> t) => new(t.Item2, t.Item1);

    public void Deconstruct(out CellPair cellPair, out Partition partition) => (partition, cellPair) = (Partition, CellPair);
}
