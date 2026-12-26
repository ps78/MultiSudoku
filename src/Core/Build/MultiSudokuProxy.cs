namespace SudokuLib.Build;

/// <summary>
/// A proxy object for a MultiSudoku consisting of multiple smaller Sudokus
/// </summary>
public class MultiSudokuProxy : IEquatable<MultiSudokuProxy>
{
    /// <summary>
    /// The individual Sudokus that comprise the MultiSudoku
    /// </summary>
    public readonly HashSet<SudokuProxy> Sudokus = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Where each sudoku's local coordinate system starts within the shared coordinate space,
    /// keyed by reference. Set by the builder that knows the geometry.
    /// </summary>
    private readonly Dictionary<SudokuProxy, RowCol> _origins = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Cached result of <see cref="BuildTopology"/>.
    /// </summary>
    private Dictionary<string, RowCol>? _topology;

    public IEnumerable<PartitionProxy> AllPartitions => Sudokus.SelectMany(s => s.Partitions).Distinct();

    public IEnumerable<CellProxy> AllCells => AllPartitions.SelectMany(p => p.Cells).Distinct();

    /// <summary>
    /// Number of symbols / number of cells in a partition
    /// </summary>
    public int Size
    {
        get
        {
            if (Sudokus.Count == 0)
                return 0;
            else
                return Sudokus.First().Partitions.First().Cells.Count;
        }
    }

    /// <summary>
    /// Whether every cell has a position in the shared coordinate space, i.e. whether the puzzle
    /// can be drawn. False for a proxy that was assembled by hand rather than by
    /// <see cref="ProxyBuilder"/>.
    /// </summary>
    public bool HasTopology =>
        Sudokus.Count > 0 &&
        Sudokus.All(s => _origins.ContainsKey(s) && s.Topology.Count == s.AllCells.Count());

    /// <summary>
    /// Position of every cell in a single coordinate space shared by all sudokus, as a 0-based
    /// (row, column) pair keyed by cell name. This is what a renderer needs: one grid of
    /// <see cref="Extent"/> size in which every cell has exactly one place, whether or not it is
    /// shared between several sudokus.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The proxy has no layout (<see cref="HasTopology"/> is false), or two sudokus disagree about
    /// where a shared cell sits.
    /// </exception>
    public IReadOnlyDictionary<string, RowCol> Topology => _topology ??= BuildTopology();

    /// <summary>
    /// Size of the bounding box of <see cref="Topology"/>, i.e. the number of rows and columns a
    /// renderer has to provide.
    /// </summary>
    public RowCol Extent
    {
        get
        {
            var topology = Topology;
            if (topology.Count == 0)
                return new RowCol(0, 0);
            return new RowCol(topology.Values.Max(rc => rc.Row) + 1,
                              topology.Values.Max(rc => rc.Col) + 1);
        }
    }

    /// <summary>
    /// <see cref="Topology"/> keyed by cell id rather than by cell name. Ids are the ones the
    /// <see cref="MultiSudoku"/> built from this proxy assigns to its cells.
    /// </summary>
    public Dictionary<int, RowCol> TopologyById()
    {
        var idByName = GetIndexMap<CellProxy>();
        return Topology.ToDictionary(kv => idByName[kv.Key], kv => kv.Value);
    }

    /// <summary>
    /// Places a sudoku's local coordinate system at the given offset in the shared coordinate
    /// space. Called by the builder while assembling the geometry.
    /// </summary>
    public void SetOrigin(SudokuProxy sudoku, RowCol origin)
    {
        _origins[sudoku] = origin;
        _topology = null;
    }

    /// <summary>
    /// The offset of the given sudoku in the shared coordinate space, if one was set.
    /// </summary>
    public bool TryGetOrigin(SudokuProxy sudoku, out RowCol origin) => _origins.TryGetValue(sudoku, out origin);

    public MultiSudokuProxy() { }

    public MultiSudokuProxy(IEnumerable<SudokuProxy> sudokus) : this()
    {
        foreach (var s in sudokus) Sudokus.Add(s);
    }

    public SudokuProxy SudokuByName(string name) => Sudokus.First(s => s.Name == name);

    public PartitionProxy PartitionByName(string name) => AllPartitions.First(p => p.Name == name);

    public CellProxy CellByName(string name) => AllCells.First(c => c.Name == name);

    /// <summary>
    /// Creates a dictionary of cells, partitions or sudokus, indexed by their name
    /// </summary>    
    public Dictionary<string, int> GetIndexMap<T>()
    {
        var t = typeof(T);
        if (t == typeof(CellProxy) || t == typeof(Cell))
            return AllCells.GenerateIds().Select(x => (x.Key.Name, x.Value)).ToDictionary();
        else if (t == typeof(PartitionProxy) || t == typeof(Partition))
            return AllPartitions.GenerateIds().Select(x => (x.Key.Name, x.Value)).ToDictionary();
        else if (t == typeof(SudokuProxy) || t == typeof(Sudoku))
            return Sudokus.GenerateIds().Select(x => (x.Key.Name, x.Value)).ToDictionary();
        else
            throw new InvalidOperationException($"Unsupported type: {typeof(T)}");
    }

    /// <summary>
    /// Two MultiSudokuProxies are equal if they describe the same structure, i.e. the same
    /// Sudokus by name, each with the same partitions and cells.
    /// The Sudokus are held in a set, so they are matched by name and not by the order in
    /// which they happen to be enumerated
    /// </summary>
    public bool Equals(MultiSudokuProxy? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;

        if (Sudokus.Count != other.Sudokus.Count || Size != other.Size)
            return false;

        var otherByName = new Dictionary<string, SudokuProxy>();
        foreach (var sudoku in other.Sudokus)
            if (!otherByName.TryAdd(sudoku.Name, sudoku))
                return false;   // duplicate names, the proxy is not well formed

        foreach (var sudoku in Sudokus)
            if (!otherByName.TryGetValue(sudoku.Name, out var match) || !sudoku.Equals(match))
                return false;

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as MultiSudokuProxy);

    public override int GetHashCode() => HashCode.Combine(Size);

    /// <summary>
    /// Composes the per-sudoku local topologies into one shared coordinate space by shifting each
    /// by its origin.
    /// <para>
    /// A cell shared by two sudokus is reached through both of them. Both routes must land on the
    /// same coordinate — that is the definition of the grids overlapping rather than merely sharing
    /// constraints — so a disagreement is a bug in the geometry and is reported rather than
    /// silently resolved.
    /// </para>
    /// </summary>
    private Dictionary<string, RowCol> BuildTopology()
    {
        if (!HasTopology)
            throw new InvalidOperationException(
                "This MultiSudokuProxy has no topology. Build it with ProxyBuilder, which knows " +
                "the geometry, or set an origin and a per-cell position for every sudoku.");

        var topology = new Dictionary<string, RowCol>();

        foreach (var sudoku in Sudokus)
        {
            RowCol origin = _origins[sudoku];
            foreach (var (cell, local) in sudoku.Topology)
            {
                RowCol global = origin + local;
                if (topology.TryGetValue(cell.Name, out RowCol existing))
                {
                    if (existing != global)
                        throw new InvalidOperationException(
                            $"Cell '{cell.Name}' is shared between sudokus that place it at " +
                            $"{existing} and at {global}. The geometry is inconsistent.");
                }
                else
                {
                    topology[cell.Name] = global;
                }
            }
        }

        return topology;
    }
}
