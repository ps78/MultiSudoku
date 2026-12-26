namespace SudokuLib.POCOs;

/// <summary>
/// A triple of partitions, automatically ordered by PartitionId
/// </summary>
public readonly struct PartitionTriple :IEquatable<PartitionTriple>, IOrderedPartitionCollection
{
    public readonly Partition Part1;

    public readonly Partition Part2;

    public readonly Partition Part3;

    private readonly Partition[] _partitions;

    public IReadOnlyList<Partition> Partitions => _partitions;

    public PartitionTriple(Partition part1, Partition part2, Partition part3) : this([part1, part2, part3]) { }

    public PartitionTriple(IEnumerable<Partition> partitions)
    {
        _partitions = [.. partitions.OrderBy(p => p.Id)];
        
        if (_partitions.Length != 3)
            throw new ArgumentException("Expected 3 partitions");

        Part1 = _partitions[0];
        Part2 = _partitions[1];
        Part3 = _partitions[2];
    }

    public bool Contains(Partition partition) => Part1 == partition || Part2 == partition || Part3 == partition;
    
    public override string ToString() => $"({Part1},{Part2},{Part3})";

    public bool Equals(PartitionTriple other) => Part1 == other.Part1 && Part2 == other.Part2 && Part3 == other.Part3;

    public override bool Equals(object? obj) => obj is PartitionTriple triple && Equals(triple);

    public static bool operator ==(PartitionTriple left, PartitionTriple right) => left.Equals(right);

    public static bool operator !=(PartitionTriple left, PartitionTriple right) => !left.Equals(right);

    public override int GetHashCode() => Part1.GetHashCode() ^ Part2.GetHashCode() ^ Part3.GetHashCode();

    public static implicit operator ValueTuple<Partition, Partition, Partition>(PartitionTriple t) => (t.Part1, t.Part2, t.Part3);

    public static implicit operator PartitionTriple(ValueTuple<Partition, Partition, Partition> t) => new(t.Item1, t.Item2, t.Item3);

    public void Deconstruct(out Partition part1, out Partition part2, out Partition part3) => (part1, part2, part3) = (Part1, Part2, Part3);
}
