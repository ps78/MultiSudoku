namespace SudokuLib.Api.Services;

/// <summary>
/// The geometries the application can build, addressable by a stable string id.
/// <para>
/// A geometry is expensive to build relative to how often it changes — one never changes, though
/// the set of them grows when a shape is composed in the builder — so each one is built once and
/// cached. The <see cref="MultiSudokuProxy"/> it returns is shared: it
/// describes structure only and holds no puzzle state, which is exactly the object
/// <see cref="SimpleMultiSolver"/> wants one of per geometry.
/// </para>
/// </summary>
public class GeometryCatalog
{
    #region Fields

    /// <summary>
    /// One geometry the catalogue offers: how to build it, what family it belongs to, and what to
    /// call it. The name is null for a built-in, whose name is a description of its shape and is
    /// written from the proxy; a stored shape carries the name a person gave it. The abbreviation
    /// is the short form a puzzle listing shows, and is derived from the shape when null.
    /// </summary>
    private record Registration(string Kind, string? Name, string? Abbreviation,
                                Lazy<MultiSudokuProxy> Proxy);

    private readonly Dictionary<string, Registration> _geometries = [];

    /// <summary>Ids in the order they should be offered, which a dictionary does not promise.</summary>
    private readonly List<string> _ids = [];

    /// <summary>
    /// Guards both collections. The catalogue used to be filled once at start and read for ever
    /// after, and is now also written to while the process is serving requests: a shape composed in
    /// the builder becomes available the moment it is saved, without a restart.
    /// </summary>
    private readonly object _gate = new();

    #endregion

    #region Public properties and methods

    /// <summary>
    /// Id of the geometry a client gets when it does not ask for a particular one.
    /// </summary>
    public const string DefaultGeometryId = "standard-9x9";

    /// <summary>
    /// Ids of every known geometry, in the order they should be offered.
    /// </summary>
    public IReadOnlyList<string> Ids
    {
        get { lock (_gate) return [.. _ids]; }
    }

    public GeometryCatalog()
    {
        // Standard single grids. The key is the side length, the value the block shape; a 6x6 grid
        // is conventionally cut into 2 rows of 3 columns
        Register("standard-4x4", "4x4", Data.GeometryFactory.StandardKind,
                 () => ProxyBuilder.BuildStandardMultiSudoku((2, 2), "Sudoku"));
        Register("standard-6x6", "6x6", Data.GeometryFactory.StandardKind,
                 () => ProxyBuilder.BuildStandardMultiSudoku((2, 3), "Sudoku"));
        Register("standard-9x9", "9x9", Data.GeometryFactory.StandardKind,
                 () => ProxyBuilder.BuildStandardMultiSudoku((3, 3), "Sudoku"));
        Register("standard-12x12", "12x12", Data.GeometryFactory.StandardKind,
                 () => ProxyBuilder.BuildStandardMultiSudoku((3, 4), "Sudoku"));
        Register("standard-16x16", "16x16", Data.GeometryFactory.StandardKind,
                 () => ProxyBuilder.BuildStandardMultiSudoku((4, 4), "Sudoku"));

        // Five grids in a cross, each sharing a corner block with the centre one
        Register("cross5-6x6", "+6x6", Data.GeometryFactory.Cross5Kind,
                 () => ProxyBuilder.Build5CrossMultiSudoku((3, 2)));
        Register("cross5-9x9", "+9x9", Data.GeometryFactory.Cross5Kind,
                 () => ProxyBuilder.Build5CrossMultiSudoku((3, 3)));
    }

    /// <summary>
    /// Whether the catalogue knows this id.
    /// </summary>
    public bool Contains(string id)
    {
        lock (_gate) return _geometries.ContainsKey(id);
    }

    /// <summary>
    /// Adds any geometry the database knows about that the constructor did not register, so that a
    /// shape of a kind this build can already materialise becomes available by being a row rather
    /// than by being a deploy.
    /// <para>
    /// <b>The row wins over an id the constructor already registered</b>, labels and recipe alike.
    /// The list in the constructor is what a catalogue starts out knowing — the shapes a store gets
    /// on its first run — rather than a set of definitions a row may not contradict. It has to be
    /// that way round for the shape editor to mean anything: a built-in can be renamed, and while
    /// nothing is laid out on it, rearranged, and neither would survive a restart if this ignored
    /// what the row said.
    /// </para>
    /// <para>
    /// What that gives up is a guard against a row redefining <c>standard-9x9</c> under a running
    /// process. It is not much of a loss, because the guard that matters is a better one and lives
    /// in <see cref="GeometryEditor"/>: a figure cannot be changed while puzzles are written against
    /// it, and that is what actually protects the shapes worth protecting.
    /// </para>
    /// <para>
    /// A row of an unknown kind is skipped rather than throwing — the store is deliberately allowed
    /// to hold puzzles this build cannot draw yet.
    /// </para>
    /// <returns>The ids that were added. Replacing a registered one is not adding it.</returns>
    /// </summary>
    public IReadOnlyList<string> RegisterKnown(IEnumerable<Data.Entities.Geometry> geometries)
    {
        var added = new List<string>();

        foreach (var geometry in geometries)
        {
            try
            {
                if (Contains(geometry.Id))
                {
                    Replace(geometry);
                }
                else
                {
                    Add(geometry);
                    added.Add(geometry.Id);
                }
            }
            catch (Exception ex) when (ex is NotSupportedException or ArgumentException)
            {
                // A geometry this build cannot make is not an error, it is a puzzle family that is
                // stored but not yet drawable. Replace builds the proxy before it touches anything,
                // so a row like that also leaves the registration it was going to replace standing.
            }
        }

        return added;
    }

    /// <summary>
    /// Registers one stored geometry, and reports what a picker should show for it.
    /// <para>
    /// Materialised here and now rather than lazily: a row that cannot be built is a request that
    /// should fail while the caller is still listening, not one that answers 200 and then throws at
    /// whoever opens the shape first.
    /// </para>
    /// </summary>
    /// <exception cref="InvalidOperationException">That id is already registered.</exception>
    /// <exception cref="NotSupportedException">The row names a kind this build cannot materialise.</exception>
    /// <exception cref="ArgumentException">The row's parameters are missing or malformed.</exception>
    public GeometrySummaryDto Add(Data.Entities.Geometry geometry)
    {
        var proxy = Data.GeometryFactory.Build(geometry);

        // asking for the extent is what forces the topology, so a shape that cannot be drawn is
        // refused here as well
        _ = proxy.Extent;

        lock (_gate)
        {
            if (_geometries.ContainsKey(geometry.Id))
                throw new InvalidOperationException($"Geometry '{geometry.Id}' is already registered.");

            _geometries[geometry.Id] = new Registration(
                geometry.Kind, geometry.Name, geometry.Abbreviation,
                new Lazy<MultiSudokuProxy>(() => proxy));
            _ids.Add(geometry.Id);
        }

        return GetSummary(geometry.Id);
    }

    /// <summary>
    /// Swaps one registered geometry for the row as it now stands, keeping its place in the order
    /// geometries are offered in.
    /// <para>
    /// In place rather than remove-then-add, because the order is what a picker shows: a shape
    /// nudged by one block would otherwise jump to the end of the list, which reads as a different
    /// shape having appeared.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">That id is not registered.</exception>
    /// <exception cref="NotSupportedException">The row names a kind this build cannot materialise.</exception>
    /// <exception cref="ArgumentException">The row's parameters are missing or malformed.</exception>
    public GeometrySummaryDto Replace(Data.Entities.Geometry geometry)
    {
        var proxy = Data.GeometryFactory.Build(geometry);

        // as in Add: asking for the extent is what forces the topology, so a shape that cannot be
        // drawn is refused while the caller is still listening
        _ = proxy.Extent;

        lock (_gate)
        {
            if (!_geometries.ContainsKey(geometry.Id))
                throw new KeyNotFoundException($"Geometry '{geometry.Id}' is not registered.");

            _geometries[geometry.Id] = new Registration(
                geometry.Kind, geometry.Name, geometry.Abbreviation,
                new Lazy<MultiSudokuProxy>(() => proxy));
        }

        return GetSummary(geometry.Id);
    }

    /// <summary>
    /// Gives a registered geometry the name and short name a row carries, keeping everything else —
    /// the kind, and above all the proxy that has already been built.
    /// <para>
    /// This is what a rename of a <b>built-in</b> shape goes through. <see cref="Replace"/> cannot
    /// serve one: it rebuilds the proxy from the row, and the built-ins are registered from code
    /// rather than from rows precisely so that a row cannot redefine what <c>standard-9x9</c> is.
    /// A label is the one part of a built-in that is nobody's business but the user's, so it is the
    /// one part a row is allowed to say.
    /// </para>
    /// <para>
    /// Null for either means "whatever the shape implies", which is what an unnamed built-in has
    /// always been and what clearing the box in the editor asks for.
    /// </para>
    /// <returns>False when the catalogue does not have that id.</returns>
    /// </summary>
    public bool Relabel(string id, string? name, string? abbreviation)
    {
        lock (_gate)
        {
            if (!_geometries.TryGetValue(id, out var registration))
                return false;

            _geometries[id] = registration with { Name = name, Abbreviation = abbreviation };
            return true;
        }
    }

    /// <summary>
    /// Forgets a geometry, so that deleting a stored shape takes it out of the picker without a
    /// restart. Returns false when the catalogue did not have it.
    /// </summary>
    public bool Remove(string id)
    {
        lock (_gate)
        {
            _ids.Remove(id);
            return _geometries.Remove(id);
        }
    }

    /// <summary>
    /// The structural proxy for a geometry. The instance is shared between callers and must not be
    /// mutated.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No geometry with that id.</exception>
    public MultiSudokuProxy GetProxy(string id) => Find(id).Proxy.Value;

    /// <summary>
    /// The symbol set a puzzle of this geometry uses.
    /// </summary>
    public SymbolSet GetSymbols(string id) => new(GetProxy(id).Size);

    /// <summary>
    /// Short descriptions of every geometry, for a picker.
    /// <para>
    /// Off one snapshot rather than a lookup per id: the catalogue is written to while requests are
    /// being served now, and a shape deleted half way through the walk would turn a listing into a
    /// 500 over a geometry the caller never asked about.
    /// </para>
    /// </summary>
    public IReadOnlyList<GeometrySummaryDto> GetSummaries()
    {
        List<(string Id, Registration Registration)> snapshot;
        lock (_gate) snapshot = [.. _ids.Select(id => (id, _geometries[id]))];

        return [.. snapshot.Select(entry => Describe(entry.Id, entry.Registration))];
    }

    /// <summary>
    /// Short description of one geometry.
    /// </summary>
    public GeometrySummaryDto GetSummary(string id) => Describe(id, Find(id));

    private static GeometrySummaryDto Describe(string id, Registration registration)
    {
        var proxy = registration.Proxy.Value;
        var blockSize = proxy.Sudokus.First().BlockSize;

        return new GeometrySummaryDto(
            Id: id,
            Name: registration.Name ?? DescribeName(registration.Kind, proxy),
            Abbreviation: Data.GeometryFactory.Abbreviate(
                registration.Abbreviation, registration.Kind, blockSize, proxy.Sudokus.Count),
            Kind: registration.Kind,
            Size: proxy.Size,
            BlockSize: PointDto.From(blockSize),
            GridCount: proxy.Sudokus.Count,
            CellCount: proxy.AllCells.Count(),
            Extent: PointDto.From(proxy.Extent));
    }

    /// <summary>
    /// The full layout of one geometry: every grid, every cell and where each sits.
    /// </summary>
    public GeometryDto GetGeometry(string id)
    {
        var proxy = GetProxy(id);
        var symbols = GetSymbols(id);

        // Ids are assigned the same way the MultiSudoku assigns them, so the dtos line up with the
        // cell ids in a puzzle's value string
        var cellIds = proxy.GetIndexMap<CellProxy>();
        var partitionIds = proxy.GetIndexMap<PartitionProxy>();
        var gridIds = proxy.GetIndexMap<SudokuProxy>();
        var topology = proxy.Topology;

        var grids = proxy.Sudokus
            .Select(s => new GridDto(
                Id: gridIds[s.Name],
                Name: s.Name,
                Origin: PointDto.From(proxy.TryGetOrigin(s, out var origin) ? origin : new RowCol(0, 0)),
                BlockSize: PointDto.From(s.BlockSize),
                Size: s.BlockSize.Product))
            .OrderBy(g => g.Id)
            .ToList();

        // which grids and which block each cell belongs to. A cell in an overlap reports several
        // grids but exactly one block, because the overlapping block is a single shared partition
        var gridsByCell = new Dictionary<string, List<int>>();
        var blockByCell = new Dictionary<string, int>();
        foreach (var grid in proxy.Sudokus)
        {
            foreach (var partition in grid.Partitions)
            {
                foreach (var cell in partition.Cells)
                {
                    if (!gridsByCell.TryGetValue(cell.Name, out var list))
                        gridsByCell[cell.Name] = list = [];
                    if (!list.Contains(gridIds[grid.Name]))
                        list.Add(gridIds[grid.Name]);

                    if (partition.Type == PartitionType.Block)
                        blockByCell[cell.Name] = partitionIds[partition.Name];
                }
            }
        }

        var cells = proxy.AllCells
            .Select(c => new CellLayoutDto(
                Id: cellIds[c.Name],
                Name: c.Name,
                Position: PointDto.From(topology[c.Name]),
                GridIds: [.. gridsByCell[c.Name].Order()],
                BlockId: blockByCell[c.Name]))
            .OrderBy(c => c.Id)
            .ToList();

        return new GeometryDto(
            Summary: GetSummary(id),
            Symbols: [.. symbols.Select(s => s.ToString())],
            Grids: grids,
            Cells: cells,
            Recipe: RecipeOf(Find(id).Kind, proxy, grids));
    }

    /// <summary>
    /// How to build a geometry again, from what it is. A composed one's grids are named by their
    /// place in the list of origins, and the grid ids sort by those names, so the grids in id order
    /// are the origins in the order that built them.
    /// </summary>
    private static GeometryRecipeDto RecipeOf(string kind, MultiSudokuProxy proxy, IReadOnlyList<GridDto> grids)
    {
        var blockSize = proxy.Sudokus.First().BlockSize;

        return new GeometryRecipeDto(
            kind, blockSize.Row, blockSize.Col,
            kind == ProxyBuilder.ComposedKind ? [.. grids.Select(g => g.Origin)] : null);
    }

    #endregion

    #region Private and protected members

    private void Register(string id, string abbreviation, string kind, Func<MultiSudokuProxy> build)
    {
        lock (_gate)
        {
            _geometries[id] = new Registration(
                kind, null, abbreviation, new Lazy<MultiSudokuProxy>(build, isThreadSafe: true));
            _ids.Add(id);
        }
    }

    /// <exception cref="KeyNotFoundException">No geometry with that id.</exception>
    private Registration Find(string id)
    {
        lock (_gate)
        {
            if (_geometries.TryGetValue(id, out var registration))
                return registration;

            throw new KeyNotFoundException(
                $"Unknown geometry '{id}'. Known geometries: {string.Join(", ", _ids)}.");
        }
    }

    /// <summary>
    /// What to call a geometry that has no name of its own: a description of the shape. Only the
    /// built-ins reach this, and it has to keep agreeing with <c>CatalogueSeed</c>, which writes the
    /// same description into the row.
    /// </summary>
    private static string DescribeName(string kind, MultiSudokuProxy proxy)
    {
        var blockSize = proxy.Sudokus.First().BlockSize;
        string grid = $"{proxy.Size}x{proxy.Size}";
        string blocks = $"{blockSize.Row}x{blockSize.Col} blocks";

        return kind switch
        {
            Data.GeometryFactory.Cross5Kind => $"5-cross {grid} ({blocks})",
            Data.GeometryFactory.ComposedKind => $"{proxy.Sudokus.Count} x {grid} ({blocks})",
            _ => $"Standard {grid} ({blocks})"
        };
    }

    #endregion
}
