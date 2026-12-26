namespace SudokuLib.Data.Seed;

/// <summary>
/// The geometries and puzzle types this build knows how to make, written into the database.
/// <para>
/// The database is meant to be the registry, so this is where the built-in shapes enter it. Until
/// phase 3 swaps <c>GeometryCatalog</c> over, the same list exists in code there as well, and
/// <c>TestGeometryCatalogAgreesWithTheSeed</c> in the Api tests is what stops the two drifting.
/// </para>
/// <para>
/// Idempotent, and deliberately inert on what is already there: this is what a store <i>starts</i>
/// with, not what every start asserts. A row that exists is left exactly as it is — recipe, name and
/// short name — because the shape editor can change all three, and re-writing them here on every
/// start would undo that overnight. Safe to run on every start, and phase 5 does.
/// </para>
/// </summary>
public static class CatalogueSeed
{
    #region Fields

    /// <summary>
    /// The built-in geometries. A 6x6 grid is conventionally cut into 2 rows of 3 columns, and the
    /// 6x6 cross the other way round — that asymmetry is inherited from the code catalogue, not
    /// invented here.
    /// <para>
    /// The abbreviation is what a puzzle listing has room for. The cross ones are written with a
    /// leading <c>+</c> because that is the shape of the figure, and because <c>X9x9</c> reads as a
    /// multiplication that is not there.
    /// </para>
    /// </summary>
    private static readonly (string id, string kind, int blockRows, int blockCols, string abbreviation)[] _geometries =
    [
        ("standard-4x4",   GeometryFactory.StandardKind, 2, 2, "4x4"),
        ("standard-6x6",   GeometryFactory.StandardKind, 2, 3, "6x6"),
        ("standard-9x9",   GeometryFactory.StandardKind, 3, 3, "9x9"),
        ("standard-12x12", GeometryFactory.StandardKind, 3, 4, "12x12"),
        ("standard-16x16", GeometryFactory.StandardKind, 4, 4, "16x16"),
        ("cross5-6x6",     GeometryFactory.Cross5Kind,   3, 2, "+6x6"),
        ("cross5-9x9",     GeometryFactory.Cross5Kind,   3, 3, "+9x9"),
    ];

    /// <summary>
    /// The built-in puzzle types. Each is a geometry with no extra rules, which is why every one of
    /// them is 1:1 with its shape today — the table earns its keep the first time a killer 9x9 and a
    /// classic 9x9 both point at <c>standard-9x9</c>.
    /// </summary>
    private static readonly (string id, string name, string geometryId, int sortOrder)[] _types =
    [
        ("classic-4x4",   "Classic 4x4",   "standard-4x4",   10),
        ("classic-6x6",   "Classic 6x6",   "standard-6x6",   20),
        ("classic-9x9",   "Classic 9x9",   "standard-9x9",   30),
        ("classic-12x12", "Classic 12x12", "standard-12x12", 40),
        ("classic-16x16", "Classic 16x16", "standard-16x16", 50),
        ("cross5-6x6",    "5-cross 6x6",   "cross5-6x6",     60),
        ("cross5-9x9",    "5-cross 9x9",   "cross5-9x9",     70),
    ];

    #endregion
    #region Public properties and methods

    /// <summary>Ids of the geometries this seed writes.</summary>
    public static IReadOnlyList<string> GeometryIds => [.. _geometries.Select(g => g.id)];

    /// <summary>
    /// The abbreviation this seed writes for each built-in geometry, by id. Read by the code
    /// catalogue's test, which is what stops the two lists of built-ins drifting.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Abbreviations =>
        _geometries.ToDictionary(g => g.id, g => g.abbreviation);

    /// <summary>Ids of the puzzle types this seed writes.</summary>
    public static IReadOnlyList<string> PuzzleTypeIds => [.. _types.Select(t => t.id)];

    /// <summary>
    /// Writes every built-in geometry and puzzle type, updating what is already there. Returns how
    /// many rows were added.
    /// </summary>
    public static async Task<int> ApplyAsync(PuzzleDbContext context, CancellationToken cancellationToken = default)
    {
        int added = 0;

        var storedGeometries = await context.Geometries.ToDictionaryAsync(g => g.Id, cancellationToken);

        foreach (var (id, kind, blockRows, blockCols, abbreviation) in _geometries)
        {
            // A row that is already there is left exactly as it is — recipe, labels and all.
            //
            // This seed is what a store *starts* with rather than what every start asserts. The
            // shape editor can rename a built-in and, while nothing is laid out on it, rearrange
            // one; writing this list back over the row on every start would be the "your change was
            // undone by the next run" failure the rest of the store is built to avoid, and it is
            // the reason renaming a built-in did not work before.
            //
            // The cost is real and worth naming: changing anything below — the wording of a name,
            // an abbreviation, or a recipe after a fix to the factory — no longer reaches a
            // database that already has the row. That is the right way round, because one of those
            // is somebody's decision about their own catalogue and the other is ours; a recipe fix
            // that has to propagate needs a migration, which is where a change of that size belongs.
            if (storedGeometries.ContainsKey(id))
                continue;

            // Described only for a row that is actually going in: this materialises the proxy to
            // take its structure hash, which is not work to do seven times a start and throw away.
            context.Geometries.Add(GeometryFactory.Describe(
                id, DescribeName(id, kind, blockRows, blockCols), kind,
                new RowCol(blockRows, blockCols), abbreviation: abbreviation));

            added++;
        }

        await context.SaveChangesAsync(cancellationToken);

        var storedTypes = await context.PuzzleTypes.ToDictionaryAsync(t => t.Id, cancellationToken);

        foreach (var (id, name, geometryId, sortOrder) in _types)
        {
            // Left alone once it exists, for the same reason the geometry above is: a type carries
            // its shape's name for want of one of its own, so renaming a shape writes here too —
            // and putting this list back over it on every start would undo the rename by morning.
            if (storedTypes.ContainsKey(id))
                continue;

            context.PuzzleTypes.Add(new PuzzleType
            {
                Id = id,
                Name = name,
                GeometryId = geometryId,
                Solvable = true,
                SortOrder = sortOrder
            });

            added++;
        }

        await context.SaveChangesAsync(cancellationToken);

        return added;
    }

    #endregion
    #region Private and protected members

    private static string DescribeName(string id, string kind, int blockRows, int blockCols)
    {
        int size = blockRows * blockCols;
        string blocks = $"{blockRows}x{blockCols} blocks";

        return kind == GeometryFactory.Cross5Kind
            ? $"5-cross {size}x{size} ({blocks})"
            : $"Standard {size}x{size} ({blocks})";
    }

    #endregion
}
