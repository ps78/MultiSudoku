namespace SudokuLib.POCOs;

/// <summary>
/// A tuple of two cells, automatically ordered by Cell.Id
/// </summary>
public readonly struct CellPair : IEquatable<CellPair>, IOrderedCellCollection
{
    public readonly Cell Cell1;

    public readonly Cell Cell2;

    private readonly Cell[] _cells;

    public IReadOnlyList<Cell> Cells => _cells;

    public IEnumerable<Partition> CommonPartitions => Cell1.Partitions.Intersect(Cell2.Partitions);

    public IEnumerable<Partition> Partitions => Cell1.Partitions.Union(Cell2.Partitions);

    public CellPair(Cell cell1, Cell cell2) : this([cell1, cell2]) { }

    public CellPair(IEnumerable<Cell> cells)
    {
        _cells = [.. cells.OrderBy(c => c.Id)];

        if (_cells.Length != 2)
            throw new ArgumentException("Expected 2 cells");

        Cell1 = _cells[0];
        Cell2 = _cells[1];
    }

    public bool Contains(Cell cell) => Cell1 == cell || Cell2 == cell;

    /// <summary>
    /// Finds all partitions of the given type that the cells of this pair and 
    /// the cells of the other pair have in common
    /// </summary>
    public IEnumerable<Partition> ConnectedPartitions(CellPair other, PartitionType partitionType)
    {
        var commonParts = Partitions.Where(p => (p.Type & partitionType) != 0).Intersect(other.Partitions);
        foreach (var part in commonParts) 
            yield return part;
    }

    public override string ToString() => $"({Cell1},{Cell2})";

    public bool Equals(CellPair other) => (Cell1 == other.Cell1 && Cell2 == other.Cell2);

    public override bool Equals(object? obj) => obj is CellPair pair && Equals(pair);

    public override int GetHashCode() => Cell1.GetHashCode() ^ Cell2.GetHashCode();

    public static bool operator ==(CellPair left, CellPair right) => left.Equals(right);

    public static bool operator !=(CellPair left, CellPair right) => !left.Equals(right);

    public static implicit operator ValueTuple<Cell, Cell>(CellPair t) => (t.Cell1, t.Cell2);

    public static implicit operator CellPair(ValueTuple<Cell, Cell> t) => new(t.Item1, t.Item2);

    public void Deconstruct(out Cell cell1, out Cell cell2) => (cell1, cell2) = (Cell1, Cell2);
}