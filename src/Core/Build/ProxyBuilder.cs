namespace SudokuLib.Build;

/// <summary>
/// Class that allows constructing proxy objects for Sudokus
/// </summary>
public static class ProxyBuilder
{
    /// <summary>
    /// Prefix used for row partitions
    /// </summary>
    public const string RowPrefix = "Row ";

    /// <summary>
    /// Prefix used for column partitions
    /// </summary>
    public const string ColPrefix = "Column ";

    /// <summary>
    /// Prefix used for block partitions
    /// </summary>
    public const string BlockPrefix = "Block ";

    /// <summary>A single grid, blocks of the given shape.</summary>
    public const string StandardKind = "standard";

    /// <summary>Five grids in a cross, each sharing a corner block with the centre one.</summary>
    public const string Cross5Kind = "cross5";

    /// <summary>
    /// Several grids of one shape at given origins, sharing the blocks they overlap in. The general
    /// case the cross is one instance of.
    /// </summary>
    public const string ComposedKind = "composed";

    /// <summary>
    /// Whether <see cref="BuildOfKind"/> can build a geometry of this kind.
    /// <para>
    /// The one list of kinds. A stored row and the browser's engine both name a geometry by kind,
    /// block shape and origins, and both come here — a second list anywhere else is a list that
    /// goes stale, which is how puzzles of a new kind end up silently skipped.
    /// </para>
    /// </summary>
    public static bool CanBuild(string kind) => kind is StandardKind or Cross5Kind or ComposedKind;

    /// <summary>
    /// Builds a geometry from its recipe: a kind, a block shape and, for a composed one, where
    /// each grid sits.
    /// </summary>
    /// <param name="origins">Ignored by every kind but <see cref="ComposedKind"/>, which derives
    /// nothing from the block shape alone.</param>
    /// <exception cref="NotSupportedException">A kind this build cannot make.</exception>
    /// <exception cref="ArgumentException">A composed geometry without origins, or with origins
    /// <see cref="BuildComposedMultiSudoku"/> refuses.</exception>
    public static MultiSudokuProxy BuildOfKind(string kind, RowCol blockSize, IReadOnlyList<RowCol>? origins = null) =>
        kind switch
        {
            StandardKind => BuildStandardMultiSudoku(blockSize, "Sudoku"),
            Cross5Kind => Build5CrossMultiSudoku(blockSize),
            ComposedKind => BuildComposedMultiSudoku(blockSize, origins
                ?? throw new ArgumentException("A composed geometry needs the origins of its grids.", nameof(origins))),
            _ => throw new NotSupportedException(
                $"'{kind}' is not a kind of geometry this build can make. " +
                $"Known kinds: {StandardKind}, {Cross5Kind}, {ComposedKind}.")
        };

    /// <summary>
    /// Builds a standard Sudoku
    /// </summary>
    /// <param name="blockSize">dimension of a block of the Sudoku</param>
    /// <param name="name">name assigned to the Sudoku</param>
    /// <param name="namePrefix">prefix with which to start all names of partitionsa and cell</param>
    /// <returns></returns>
    public static SudokuProxy BuildStandardSudoku(RowCol blockSize, string name = "", string namePrefix = "")
    {
        // create cells
        var cells = new Dictionary<string, CellProxy>();
        for (int row = 1; row <= blockSize.Product; row++)
            for (int col = 1; col <= blockSize.Product; col++)
            {
                string cellName = $"{namePrefix}{row}-{col}";
                cells[cellName] = new CellProxy(cellName);
            }

        // create the row partitions
        var partitions = new List<PartitionProxy>();
        for (int i = 1; i <= blockSize.Product; i++)
        {
            var rowCells = new List<CellProxy>();
            for (int j = 1; j <= blockSize.Product; j++)
                rowCells.Add(cells[$"{namePrefix}{i}-{j}"]);
            partitions.Add(new PartitionProxy($"{namePrefix}{RowPrefix}{i}", PartitionType.Row, rowCells));
        }

        // create column partitions
        for (int i = 1; i <= blockSize.Product; i++)
        {
            var colCells = new List<CellProxy>();
            for (int j = 1; j <= blockSize.Product; j++)
                colCells.Add(cells[$"{namePrefix}{j}-{i}"]);
            partitions.Add(new PartitionProxy($"{namePrefix}{ColPrefix}{i}", PartitionType.Column, colCells));
        }

        // create the block partitions
        for (int blockRow = 1; blockRow <= blockSize.Col; blockRow++)
            for (int blockCol = 1; blockCol <= blockSize.Row; blockCol++)
            {
                var blockCells = new List<CellProxy>();
                for (int r = 1; r <= blockSize.Row; r++)
                    for (int c = 1; c <= blockSize.Col; c++)
                    {
                        (int cellRow, int cellCol) = (
                            (blockRow-1) * blockSize.Row + r, 
                            (blockCol-1) * blockSize.Col + c);
                        string cellName = $"{namePrefix}{cellRow}-{cellCol}";
                        blockCells.Add(cells[cellName]);
                    }
                partitions.Add(new PartitionProxy($"{namePrefix}{BlockPrefix}{blockRow}-{blockCol}", 
                                                  PartitionType.Block, blockCells));
            }

        var sudoku = new SudokuProxy(name, blockSize, partitions);

        // record where every cell sits inside this grid, 0-based. The names carry the same
        // information, but a renderer must not have to parse them back out
        for (int row = 1; row <= blockSize.Product; row++)
            for (int col = 1; col <= blockSize.Product; col++)
                sudoku.Topology[cells[$"{namePrefix}{row}-{col}"]] = new RowCol(row - 1, col - 1);

        return sudoku;
    }

    public static MultiSudokuProxy BuildStandardMultiSudoku(RowCol blockSize, string name = "", string namePrefix = "")
    {
        var s = BuildStandardSudoku(blockSize, name, namePrefix);
        var proxy = new MultiSudokuProxy([s]);
        proxy.SetOrigin(s, new RowCol(0, 0));
        return proxy;
    }

    /// <summary>
    /// Creates a MultiSudoku with 5 sudokus arranged in a cross pattern. The center Sudoku shares
    /// one full corner block (with blockSize cells) with each of the other sudokus.
    /// </summary>
    /// <param name="blockSize">Size of a single block in the Sudoku</param>
    /// <param name="namePrefix">Name prefix to assign to all sub-elements (cells, partitions, sudokus)</param>
    /// <returns></returns>
    public static MultiSudokuProxy Build5CrossMultiSudoku(RowCol blockSize, string namePrefix = "")
    {
        var sudokus = new List<SudokuProxy>();

        // Center Sudoku
        var centerSudoku = BuildStandardSudoku(blockSize, $"{namePrefix}Center", $"{namePrefix}C ");
        sudokus.Add(centerSudoku);

        // TopLeft Sudoku
        var topLeftSudoku = BuildStandardSudoku(blockSize, $"{namePrefix}TopLeft", $"{namePrefix}TL ");
        sudokus.Add(topLeftSudoku);

        // TopRight Sudoku
        var topRightSudoku = BuildStandardSudoku(blockSize, $"{namePrefix}TopRight", $"{namePrefix}TR ");
        sudokus.Add(topRightSudoku);

        // BottomLeft Sudoku
        var bottomLeftSudoku = BuildStandardSudoku(blockSize, $"{namePrefix}BottomLeft", $"{namePrefix}BL ");
        sudokus.Add(bottomLeftSudoku);

        // BottomRight Sudoku
        var bottomRightSudoku = BuildStandardSudoku(blockSize, $"{namePrefix}BottomRight", $"{namePrefix}BR ");
        sudokus.Add(bottomRightSudoku);

        // Shared corner blocks
        (string tl, string tr, string bl, string br) = GetCornerBlockNames(blockSize);

        MergePartitions(topLeftSudoku.PartitionByName($"{namePrefix}TL {br}"),
                        centerSudoku, centerSudoku.PartitionByName($"{namePrefix}C {tl}"));
        MergePartitions(topRightSudoku.PartitionByName($"{namePrefix}TR {bl}"),
                        centerSudoku, centerSudoku.PartitionByName($"{namePrefix}C {tr}"));
        MergePartitions(bottomLeftSudoku.PartitionByName($"{namePrefix}BL {tr}"),
                        centerSudoku, centerSudoku.PartitionByName($"{namePrefix}C {bl}"));
        MergePartitions(bottomRightSudoku.PartitionByName($"{namePrefix}BR {tl}"),
                        centerSudoku, centerSudoku.PartitionByName($"{namePrefix}C {br}"));

        var proxy = new MultiSudokuProxy(sudokus);

        // Place the five grids in one coordinate space. The outer grids sit at the corners; the
        // centre one is pulled in by one block in each direction so that each of its corner blocks
        // coincides with a corner block of an outer grid. Sharing a block means the two grids agree
        // on those coordinates, which MultiSudokuProxy.Topology verifies.
        int outerRow = blockSize.Product + (blockSize.Col - 2) * blockSize.Row;
        int outerCol = blockSize.Product + (blockSize.Row - 2) * blockSize.Col;

        proxy.SetOrigin(topLeftSudoku, new RowCol(0, 0));
        proxy.SetOrigin(topRightSudoku, new RowCol(0, outerCol));
        proxy.SetOrigin(bottomLeftSudoku, new RowCol(outerRow, 0));
        proxy.SetOrigin(bottomRightSudoku, new RowCol(outerRow, outerCol));
        proxy.SetOrigin(centerSudoku, new RowCol((blockSize.Col - 1) * blockSize.Row,
                                                 (blockSize.Row - 1) * blockSize.Col));

        return proxy;
    }

    /// <summary>
    /// Creates a MultiSudoku from several standard grids of the same shape, each placed at a given
    /// origin in one shared coordinate space. Grids whose areas overlap share every cell in the
    /// overlap, and a block covered by two grids becomes one partition belonging to both.
    /// <para>
    /// This is the general form of <see cref="Build5CrossMultiSudoku"/>: the cross is five grids at
    /// five particular origins. What it does not generalise is <i>arbitrary</i> placement — an
    /// origin must be a whole number of blocks from the corner, which is what makes every overlap a
    /// union of whole blocks. A grid nudged by a single cell would leave a shared cell sitting in
    /// two different block partitions, and both the deduction "these nine cells hold nine different
    /// symbols" and the block outline a renderer draws from it assume it sits in exactly one.
    /// </para>
    /// </summary>
    /// <param name="blockSize">Size of a single block, the same for every grid.</param>
    /// <param name="origins">
    /// Where each grid's top-left cell sits in the shared space, 0-based. Rows must be multiples of
    /// <c>blockSize.Row</c> and columns multiples of <c>blockSize.Col</c>, those being the height
    /// and the width of one block.
    /// </param>
    /// <param name="namePrefix">Prefix for every name this creates: grids, partitions and cells.</param>
    /// <exception cref="ArgumentException">
    /// No origins, two grids at the same origin, or an origin that is not block-aligned.
    /// </exception>
    public static MultiSudokuProxy BuildComposedMultiSudoku(
        RowCol blockSize, IReadOnlyList<RowCol> origins, string namePrefix = "")
    {
        CheckOrigins(blockSize, origins);

        // Named by position in the list rather than by where they ended up, because the name is the
        // identity the whole engine wires geometry by: it decides cell ids, which decide what a
        // stored value string means. The list order is therefore the thing a caller has to keep
        // stable, and it is the one thing this method does not reorder.
        var sudokus = new List<SudokuProxy>();
        for (int i = 0; i < origins.Count; i++)
            sudokus.Add(BuildStandardSudoku(blockSize, $"{namePrefix}Grid {i + 1}", $"{namePrefix}G{i + 1} "));

        // One cell per place in the shared space: the first grid to claim a place owns the cell
        // there, and every later grid covering it has its own cell replaced by that one
        var owners = new Dictionary<RowCol, CellProxy>();
        for (int i = 0; i < sudokus.Count; i++)
        {
            // the topology is read and written by the merge, so the walk is over a snapshot
            foreach (var (cell, local) in sudokus[i].Topology.ToList())
            {
                RowCol position = origins[i] + local;

                if (owners.TryGetValue(position, out var owner))
                    ReplaceCell(sudokus[i], cell, owner);
                else
                    owners[position] = cell;
            }
        }

        MergeIdenticalPartitions(sudokus);

        var proxy = new MultiSudokuProxy(sudokus);
        for (int i = 0; i < sudokus.Count; i++)
            proxy.SetOrigin(sudokus[i], origins[i]);

        return proxy;
    }

    /// <summary>
    /// Whether two grids of a composition share any cell.
    /// <para>
    /// Answered from the origins alone, without building anything: two axis-aligned squares of the
    /// same size overlap exactly when they overlap in both directions. Exposed because "do these
    /// grids form one figure or several?" is a question about a shape somebody is still dragging
    /// around, long before it is worth materialising.
    /// </para>
    /// </summary>
    public static bool GridsOverlap(RowCol blockSize, RowCol first, RowCol second)
    {
        int size = blockSize.Product;

        return Math.Abs(first.Row - second.Row) < size && Math.Abs(first.Col - second.Col) < size;
    }

    /// <summary>
    /// Whether every grid of a composition can be reached from the first by stepping between grids
    /// that overlap. False means the origins describe two or more separate puzzles that happen to
    /// be drawn on one sheet.
    /// </summary>
    public static bool IsConnected(RowCol blockSize, IReadOnlyList<RowCol> origins)
    {
        if (origins.Count == 0)
            return false;

        var reached = new HashSet<int> { 0 };
        var pending = new Queue<int>([0]);

        while (pending.Count > 0)
        {
            int current = pending.Dequeue();

            for (int i = 0; i < origins.Count; i++)
                if (!reached.Contains(i) && GridsOverlap(blockSize, origins[current], origins[i]))
                {
                    reached.Add(i);
                    pending.Enqueue(i);
                }
        }

        return reached.Count == origins.Count;
    }

    /// <summary>
    /// Merges the childPartition from childSudoku into the mainPartition of mainSudoku.
    /// This deletes the childPartition and all the cells in it.
    /// </summary>
    /// <param name="mainSudoku"></param>
    /// <param name="mainPartition"></param>
    /// <param name="childSudoku"></param>
    /// <param name="childPartition"></param>
    private static void MergePartitions(PartitionProxy mainPartition,
                                        SudokuProxy childSudoku, PartitionProxy childPartition)
    {
        var map = mainPartition.Cells.Zip(childPartition.Cells).ToArray();

        foreach ( (var mainCell, var childCell) in map)
        {
            // the child cell must be replaced with the main cell
            // in every partition of the childsudoku that contains the cell
            foreach (var part in childSudoku.Partitions)
                if (part.Cells.Remove(childCell))
                    part.Cells.Add(mainCell);

            // the surviving cell inherits the position the replaced one held in the child grid,
            // so the child grid keeps a complete topology under the new cell identity
            if (childSudoku.Topology.Remove(childCell, out RowCol localPosition))
                childSudoku.Topology[mainCell] = localPosition;
        }

        // remove the partition from the child Sudoku incluing all cells and add
        // instead the partition from the main Sudoku
        childSudoku.Partitions.Remove(childPartition);
        childSudoku.Partitions.Add(mainPartition);
    }

    /// <summary>
    /// Rejects a set of origins that cannot describe a composition: none at all, two grids in the
    /// same place, or a grid that does not sit on the block lattice.
    /// </summary>
    private static void CheckOrigins(RowCol blockSize, IReadOnlyList<RowCol> origins)
    {
        if (origins.Count == 0)
            throw new ArgumentException("A composed MultiSudoku needs at least one grid.", nameof(origins));

        for (int i = 0; i < origins.Count; i++)
        {
            if (origins[i].Row % blockSize.Row != 0 || origins[i].Col % blockSize.Col != 0)
                throw new ArgumentException(
                    $"Grid {i + 1} is at {origins[i]}, which is not a whole number of " +
                    $"{blockSize.Row}x{blockSize.Col} blocks from the corner. Every overlap has to " +
                    "be a union of whole blocks, or a shared cell would belong to two of them.",
                    nameof(origins));

            for (int j = 0; j < i; j++)
                if (origins[i] == origins[j])
                    throw new ArgumentException(
                        $"Grids {j + 1} and {i + 1} are both at {origins[i]}. Two grids in the same " +
                        "place are one grid with every constraint stated twice.",
                        nameof(origins));
        }
    }

    /// <summary>
    /// Replaces one cell of a grid with another, everywhere the grid refers to it.
    /// <para>
    /// The survivor inherits the place the replaced cell held, so the grid keeps a complete
    /// topology under the new cell identity — the same bookkeeping <see cref="MergePartitions"/>
    /// does, per cell rather than per partition.
    /// </para>
    /// </summary>
    private static void ReplaceCell(SudokuProxy grid, CellProxy replaced, CellProxy survivor)
    {
        foreach (var partition in grid.Partitions)
            if (partition.Cells.Remove(replaced))
                partition.Cells.Add(survivor);

        if (grid.Topology.Remove(replaced, out RowCol local))
            grid.Topology[survivor] = local;
    }

    /// <summary>
    /// Collapses partitions that ended up holding exactly the same cells into one shared object.
    /// <para>
    /// Two grids sharing a whole block each brought their own block partition to it, and once the
    /// cells are merged the two say the same thing about the same nine cells. Leaving both would
    /// state the constraint twice — one deduction reported as two, and one more house for every
    /// strategy to walk — so the second grid is pointed at the first one's partition instead. This
    /// is what makes a composition of grids sharing a corner block the structure
    /// <see cref="MergePartitions"/> builds for the cross.
    /// </para>
    /// </summary>
    private static void MergeIdenticalPartitions(IReadOnlyList<SudokuProxy> sudokus)
    {
        var survivors = new Dictionary<string, PartitionProxy>();

        foreach (var grid in sudokus)
            foreach (var partition in grid.Partitions.ToList())
            {
                // the cells are shared objects by now, so their names identify the set; sorted,
                // because a partition is a set and the order it enumerates in is a HashSet detail
                string key = $"{partition.Type}:" +
                    string.Join('|', partition.Cells.Select(c => c.Name).Order(StringComparer.Ordinal));

                if (!survivors.TryGetValue(key, out var survivor))
                {
                    survivors[key] = partition;
                }
                else if (!ReferenceEquals(survivor, partition))
                {
                    grid.Partitions.Remove(partition);
                    grid.Partitions.Add(survivor);
                }
            }
    }

    /// <summary>
    /// Returns the names of the corner blocks of a Sudoku
    /// </summary>
    /// <returns></returns>
    private static (string topLeft, string topRight, string bottomLeft, string bottomRight) 
        GetCornerBlockNames(RowCol blockSize, string namePrefix = "")
    {
        return ($"{namePrefix}{BlockPrefix}1-1",
                $"{namePrefix}{BlockPrefix}1-{blockSize.Row}",
                $"{namePrefix}{BlockPrefix}{blockSize.Col}-1",
                $"{namePrefix}{BlockPrefix}{blockSize.Col}-{blockSize.Row}");
    }
}