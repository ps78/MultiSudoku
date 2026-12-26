namespace SudokuLib.POCOs;

/// <summary>
/// An intersection is essentially a PartitionPair that caches the intersected cells
/// Partition1 is guaranteed to have a lower Id than partition 2
/// Intersections of different partition pairs are different, even if the cells are identical 
/// </summary>
public readonly struct Intersection(PartitionPair partitions) 
    : IEquatable<Intersection>, IOrderedPartitionCollection, IOrderedCellCollection
{
    public readonly PartitionPair PartitionPair = partitions;

    private readonly Cell[] _cells = [.. partitions.Part1.Intersect(partitions.Part2)];

    public IReadOnlyList<Cell> Cells => _cells;

    public int Count => _cells.Length;

    public Partition Partition1 => PartitionPair.Part1;

    public Partition Partition2 => PartitionPair.Part2;

    /// <summary>
    /// Returns the partition of the given type if there is any.
    /// Throws an exception if there is no partition of this type
    /// </summary>
    public Partition Get(PartitionType type)
    {
        if ((Partition1.Type & type) != 0)
            return Partition1;
        else if ((Partition2.Type & type) != 0)
            return Partition2;
        else
            throw new InvalidOperationException($"No partition of type {type} in intersection");
    }

    /// <summary>
    /// Returns the block partition of the intersection if there is any
    /// </summary>
    public Partition Block => Get(PartitionType.Block);

    /// <summary>
    /// Returns the row partition of the intersection if there is any
    /// </summary>
    public Partition Row => Get(PartitionType.Row);

    /// <summary>
    /// Returns the column partition of the intersection if there is any
    /// </summary>
    public Partition Col => Get(PartitionType.Column);

    /// <summary>
    /// Returns a row or column type partition if there is any in the intersection
    /// </summary>
    public Partition RowCol => Get(PartitionType.RowColumn);

    public IReadOnlyList<Partition> Partitions => PartitionPair.Partitions;

    public bool Empty => _cells.Length == 0;

    public Intersection(Partition partition1, Partition partition2) : this(new PartitionPair(partition1, partition2)) { }

    public bool Contains(Cell cell) => Cells.Contains(cell);

    /// <summary>
    /// The candidates of the intersection that <paramref name="house"/> — one of its two
    /// partitions — holds nowhere outside it, in the order they first turn up in the intersection's
    /// cells. Those are the locked candidates of the two interaction techniques, and on most
    /// intersections there are none, which this finds out without allocating.
    /// </summary>
    internal Symbol[] ConfinedWithin(Partition house)
    {
        int symbols = house.Symbols.Count;
        Span<bool> outside = symbols < 128 ? stackalloc bool[symbols + 1] : new bool[symbols + 1];

        for (int k = 0; k < house.Count; k++)
        {
            var cell = house[k];
            if (cell.PencilMarks.CountSet == 0 || Array.IndexOf(_cells, cell) >= 0)
                continue;

            var marks = cell.PencilMarks.Marks;
            for (int i = 1; i <= symbols; i++)
                outside[i] |= marks[i];
        }

        List<Symbol>? confined = null;
        foreach (var cell in _cells)
        {
            var marks = cell.PencilMarks.Marks;
            for (int i = 1; i <= symbols; i++)
                if (marks[i] && !outside[i])
                {
                    // taken, so that a symbol in two of the cells is listed once
                    outside[i] = true;
                    (confined ??= []).Add(house.Symbols[i]);
                }
        }

        return confined is null ? [] : [.. confined];
    }

    public bool Contains(Partition partition) => Partition1 == partition || Partition2 == partition;

    public override string ToString() => $"Intersection of partitions {PartitionPair}: {_cells.Length} cells";

    public bool Equals(Intersection other) => PartitionPair.Equals(other.PartitionPair);

    public override bool Equals(object? obj) => obj is Intersection intersection && Equals(intersection);

    public static bool operator ==(Intersection left, Intersection right) => left.Equals(right);

    public static bool operator !=(Intersection left, Intersection right) => !left.Equals(right);

    public override int GetHashCode() => PartitionPair.GetHashCode();

    public static implicit operator ValueTuple<Partition, Partition, Cell[]>(Intersection t) => (t.Partition1, t.Partition2, t._cells);

    public static implicit operator Intersection(ValueTuple<Partition, Partition> t) => new(t.Item1, t.Item2);

    public void Deconstruct(out Partition partition1, out Partition partition2, out Cell[] cells) 
        => (partition1, partition2, cells) = (Partition1, Partition2, _cells);
}
