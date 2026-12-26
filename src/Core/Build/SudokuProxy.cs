namespace SudokuLib.Build;

/// <summary>
/// A proxy object used to construct a Sudoku or Multi-Sudoku
/// </summary>
/// <param name="name"></param>
/// <param name="blockSize"></param>
public class SudokuProxy(string name, RowCol blockSize) : IEquatable<SudokuProxy>, INamed
{
    public string Name { get; set; } = name;

    public readonly RowCol BlockSize = blockSize;

    public readonly HashSet<PartitionProxy> Partitions = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Position of every cell within this grid, as a 0-based (row, column) pair. Cells are keyed by
    /// reference, not by name, because merging two grids replaces a cell object while keeping the
    /// position it occupied — see <see cref="ProxyBuilder"/>.
    /// <para>
    /// Filled by the builder that knows the geometry. It is empty for a hand-assembled proxy, in
    /// which case <see cref="MultiSudokuProxy.HasTopology"/> reports false and no layout is
    /// available.
    /// </para>
    /// </summary>
    public readonly Dictionary<CellProxy, RowCol> Topology = new(ReferenceEqualityComparer.Instance);

    public IEnumerable<CellProxy> AllCells => Partitions.SelectMany(p => p.Cells).Distinct();

    public SudokuProxy(string name, RowCol blockSize, IEnumerable<PartitionProxy> partitions)
        : this(name, blockSize)
    {
        foreach (var p in partitions) Partitions.Add(p);
    }

    public PartitionProxy PartitionByName(string name) => Partitions.First(p => p.Name == name);

    public CellProxy CellByName(string name) => AllCells.First(c => c.Name == name);

    public MultiSudokuProxy AsMultiSudoku() => new([this]);

    /// <summary>
    /// Two SudokuProxies are equal if they have the same name and block size and describe
    /// the same partitions. The partitions are held in a set, so they are matched by name
    /// and not by the order in which they happen to be enumerated
    /// </summary>
    public bool Equals(SudokuProxy? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (Name != other.Name || !BlockSize.Equals(other.BlockSize)) return false;
        if (Partitions.Count != other.Partitions.Count) return false;

        var otherByName = new Dictionary<string, PartitionProxy>();
        foreach (var partition in other.Partitions)
            if (!otherByName.TryAdd(partition.Name, partition))
                return false;   // duplicate names, the proxy is not well formed

        foreach (var partition in Partitions)
            if (!otherByName.TryGetValue(partition.Name, out var match) || !partition.Equals(match))
                return false;

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as SudokuProxy);

    public override int GetHashCode() => HashCode.Combine(Name, BlockSize);

    public override string ToString() => $"{Name}";
}

public class SudokuProxyComparer : IEqualityComparer<SudokuProxy>
{
    public bool Equals(SudokuProxy? x, SudokuProxy? y)
    {
        if (ReferenceEquals(x, y)) return true;
        if (x is null || y is null) return false;
        return x.Equals(y);
    }

    public int GetHashCode(SudokuProxy obj) => obj.GetHashCode();
}
