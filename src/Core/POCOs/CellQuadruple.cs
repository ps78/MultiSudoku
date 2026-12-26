namespace SudokuLib.POCOs;

/// <summary>
/// A tuple of 4 cells, automatically ordered by Cell.Id
/// </summary>
public readonly struct CellQuadruple :IEquatable<CellQuadruple>, IOrderedCellCollection
{
    public readonly Cell Cell1;

    public readonly Cell Cell2;

    public readonly Cell Cell3;

    public readonly Cell Cell4;

    private readonly Cell[] _cells;

    public IReadOnlyList<Cell> Cells => _cells;

    public IEnumerable<Partition> CommonPartitions()
        => Cell1.Partitions.Intersect(Cell2.Partitions).Intersect(Cell3.Partitions).Intersect(Cell4.Partitions);

    public IEnumerable<Partition> AllPartitions()
        => Cell1.Partitions.Union(Cell2.Partitions).Union(Cell3.Partitions).Union(Cell4.Partitions);

    public CellQuadruple(Cell cell1, Cell cell2, Cell cell3, Cell cell4) : this([cell1, cell2, cell3, cell4]) { }

    public CellQuadruple(IEnumerable<Cell> cells)
    {
        _cells = [.. cells.OrderBy(c => c.Id)];

        if (_cells.Length != 4)
            throw new ArgumentException("Expected 4 cells");
        
        Cell1 = _cells[0];
        Cell2 = _cells[1];
        Cell3 = _cells[2];
        Cell4 = _cells[3];
    }

    public bool Contains(Cell cell) => Cell1 == cell || Cell2 == cell || Cell3 == cell || Cell4 == cell;

    public override string ToString() => $"({Cell1},{Cell2},{Cell3},{Cell4})";

    public bool Equals(CellQuadruple other) 
        => Cell1 == other.Cell1 && Cell2 == other.Cell2 && Cell3 == other.Cell3 && Cell4 == other.Cell4;

    public override bool Equals(object? obj) => obj is CellQuadruple quad && Equals(quad);

    public override int GetHashCode()
        => Cell1.GetHashCode() ^ Cell2.GetHashCode() ^ Cell3.GetHashCode() ^ Cell4.GetHashCode();

    public static bool operator ==(CellQuadruple left, CellQuadruple right) => left.Equals(right);

    public static bool operator !=(CellQuadruple left, CellQuadruple right) => !left.Equals(right);

    public static implicit operator ValueTuple<Cell, Cell, Cell, Cell>(CellQuadruple t) 
        => (t.Cell1, t.Cell2, t.Cell3, t.Cell4);

    public static implicit operator CellQuadruple(ValueTuple<Cell, Cell, Cell, Cell> t) 
        => new(t.Item1, t.Item2, t.Item3, t.Item4);

    public void Deconstruct(out Cell cell1, out Cell cell2, out Cell cell3, out Cell cell4) 
        => (cell1, cell2, cell3, cell4) = (Cell1, Cell2, Cell3, Cell4);
}
