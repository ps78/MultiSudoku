namespace SudokuLib.POCOs;

/// <summary>
/// A tuple of 3 cells, automatically ordered by Cell.Id
/// </summary>
public readonly struct CellTriple :IEquatable<CellTriple>, IOrderedCellCollection
{
    public readonly Cell Cell1;

    public readonly Cell Cell2;

    public readonly Cell Cell3;

    private readonly Cell[] _cells;

    public IReadOnlyList<Cell> Cells => _cells;

    public IEnumerable<Partition> CommonPartitions() => Cell1.Partitions.Intersect(Cell2.Partitions).Intersect(Cell3.Partitions);

    public IEnumerable<Partition> AllPartitions() => Cell1.Partitions.Union(Cell2.Partitions).Union(Cell3.Partitions);

    public CellTriple(Cell cell1, Cell cell2, Cell cell3) : this([cell1, cell2, cell3]) { }

    public CellTriple(IEnumerable<Cell> cells)
    {
        _cells = [.. cells.OrderBy(c => c.Id)];

        if (_cells.Length != 3)
            throw new ArgumentException("Expected 3 cells");
        
        Cell1 = _cells[0];
        Cell2 = _cells[1];
        Cell3 = _cells[2];
    }

    public bool Contains(Cell cell) => Cell1 == cell || Cell2 == cell || Cell3 == cell;

    public override string ToString() => $"({Cell1},{Cell2},{Cell3})";

    public bool Equals(CellTriple other) => (Cell1 == other.Cell1 && Cell2 == other.Cell2 && Cell3 == other.Cell3);

    public override bool Equals(object? obj) => obj is CellTriple triple && Equals(triple);

    public override int GetHashCode() => Cell1.GetHashCode() ^ Cell2.GetHashCode() ^ Cell3.GetHashCode();

    public static bool operator ==(CellTriple left, CellTriple right) => left.Equals(right);

    public static bool operator !=(CellTriple left, CellTriple right) => !left.Equals(right);

    public static implicit operator ValueTuple<Cell, Cell, Cell>(CellTriple t) => (t.Cell1, t.Cell2, t.Cell3);

    public static implicit operator CellTriple(ValueTuple<Cell, Cell, Cell> t) => new(t.Item1, t.Item2, t.Item3);

    public void Deconstruct(out Cell cell1, out Cell cell2, out Cell cell3) => (cell1, cell2, cell3) = (Cell1, Cell2, Cell3);
}
