namespace SudokuLib.Interfaces;

public interface IOrderedPartitionCollection
{
    // Elements are ordered by Id
    public IReadOnlyList<Partition> Partitions { get; }

    public bool Contains(Partition partition);
}