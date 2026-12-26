namespace SudokuLib.Build;

/// <summary>
/// Represents a single cell of a Sudoku, used by ProxyBuilder class
/// </summary>
/// <param name="id">The ID of the cell</param>
/// <param name="name">The name of the cell</param>
public class CellProxy(string name) : IEquatable<CellProxy>, INamed
{
    public string Name { get; set; } = name;

    public bool Equals(CellProxy? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return Name == other.Name;
    }

    public override bool Equals(object? obj) => Equals(obj as CellProxy);

    public override int GetHashCode() => HashCode.Combine(Name);

    public override string ToString() => $"{Name}";
}

public class CellProxyComparer : IEqualityComparer<CellProxy>
{
    public bool Equals(CellProxy? x, CellProxy? y)
    {
        if (ReferenceEquals(x, y)) return true;
        if (x is null || y is null) return false;
        return x.Equals(y);
    }
    public int GetHashCode(CellProxy obj) => obj.GetHashCode();
}