namespace SudokuLib.Build;

/// <summary>
/// A proxy object for a partition, used to construct a Sudoku
/// </summary>
public class PartitionProxy(string name, PartitionType type) : IEquatable<PartitionProxy>, INamed
{
    public string Name { get; set; } = name;

    public readonly PartitionType Type = type;

    public readonly HashSet<CellProxy> Cells = new(ReferenceEqualityComparer.Instance);

    public PartitionProxy(string name, PartitionType type, IEnumerable<CellProxy> cells)
        : this(name, type)
    {
        foreach (var c in cells) Cells.Add(c);
    }

    public CellProxy CellByName(string name) => Cells.First(c => c.Name == name);

    /// <summary>
    /// Two PartitionProxies are equal if they have the same name and type and contain the
    /// same cells. A partition is a set of cells that must each hold a different symbol, so
    /// the order of the cells carries no meaning and is not compared
    /// </summary>
    public bool Equals(PartitionProxy? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (Name != other.Name || Type != other.Type) return false;
        if (Cells.Count != other.Cells.Count) return false;

        var cellNames = Cells.Select(c => c.Name).ToHashSet();
        if (cellNames.Count != Cells.Count)
            return false;   // duplicate names, the proxy is not well formed

        return cellNames.SetEquals(other.Cells.Select(c => c.Name));
    }

    public override bool Equals(object? obj) => Equals(obj as PartitionProxy);

    public override int GetHashCode() => HashCode.Combine(Name, (int)Type);

    public override string ToString() => $"{Name}";
}

public class PartitionProxyComparer : IEqualityComparer<PartitionProxy>
{
    public bool Equals(PartitionProxy? x, PartitionProxy? y)
    {
        if (ReferenceEquals(x, y)) return true;
        if (x is null || y is null) return false;
        return x.Equals(y);
    }
    public int GetHashCode(PartitionProxy obj) => obj.GetHashCode();
}