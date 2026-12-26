namespace SudokuLib.POCOs;

/// <summary>
/// A tuple of 2 partitions, automatically ordered by Partition.Id
/// </summary>
public readonly struct PartitionPair :IEquatable<PartitionPair>, IOrderedPartitionCollection
{
    public readonly Partition Part1;

    public readonly Partition Part2;

    private readonly Partition[] _partitions;

    public IReadOnlyList<Partition> Partitions => _partitions;

    public PartitionPair(Partition part1, Partition part2) : this([part1, part2]) { }

    public PartitionPair(IEnumerable<Partition> partitions)
    {
        _partitions = [.. partitions.OrderBy(p => p.Id)];

        if (_partitions.Length != 2)
            throw new ArgumentException("Expected 2 partitions");

        Part1 = _partitions[0];
        Part2 = _partitions[1];
    }

    public bool Contains(Partition partition) => Part1 == partition || Part2 == partition;

    public override string ToString() => $"({Part1},{Part2})";

    public bool Equals(PartitionPair other) => Part1 == other.Part1 && Part2 == other.Part2;

    public override bool Equals(object? obj) => obj is PartitionPair pair && Equals(pair);

    public static bool operator ==(PartitionPair left, PartitionPair right) => left.Equals(right);

    public static bool operator !=(PartitionPair left, PartitionPair right) => !left.Equals(right);

    public override int GetHashCode() => Part1.GetHashCode() ^ Part2.GetHashCode();

    public static implicit operator ValueTuple<Partition, Partition>(PartitionPair t) => (t.Part1, t.Part2);

    public static implicit operator PartitionPair(ValueTuple<Partition, Partition> t) => new(t.Item1, t.Item2);

    public void Deconstruct(out Partition part1, out Partition part2) => (part1, part2) = (Part1, Part2);
}
