using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SudokuLib.Data;

/// <summary>
/// Turns a stored <see cref="Entities.Geometry"/> row into the live structure the engine solves
/// against, and back again.
/// <para>
/// This is the hinge of the "row plus kind plus parameters" design: the database owns the registry
/// of what geometries exist, and <c>ProxyBuilder</c> keeps owning the knowledge of how to build one.
/// A row is a name and a recipe, never a serialised object graph — which is why adding the 12x12 to
/// the catalogue is a row rather than a migration, and why a shape composed in the builder is a row
/// somebody wrote at runtime rather than a deploy.
/// </para>
/// <para>
/// The <c>explicit</c> kind, where the row would carry a full cell and partition layout rather than
/// naming a factory, is designed for and not yet built. Jigsaw will be the first thing that needs
/// it.
/// </para>
/// </summary>
public static class GeometryFactory
{
    #region Fields

    /// <inheritdoc cref="ProxyBuilder.StandardKind"/>
    public const string StandardKind = ProxyBuilder.StandardKind;

    /// <inheritdoc cref="ProxyBuilder.Cross5Kind"/>
    public const string Cross5Kind = ProxyBuilder.Cross5Kind;

    /// <summary>
    /// Several grids of one shape at given origins, sharing the blocks they overlap in. The general
    /// case the cross is one instance of, and the kind a shape laid out in the builder is stored as.
    /// </summary>
    public const string ComposedKind = ProxyBuilder.ComposedKind;

    /// <summary>
    /// What the <c>Geometry.Abbreviation</c> column holds. Five is what fits beside a puzzle id in a
    /// listing row without pushing the rating off the end of it.
    /// </summary>
    public const int MaxAbbreviationLength = 5;

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Whether this build can materialise a row of this kind.
    /// <para>
    /// Asked rather than assumed by everything that walks the store: it holds puzzles of families
    /// the engine cannot draw yet, and the honest answer to one of those is to leave it alone. The
    /// list itself is <see cref="ProxyBuilder.CanBuild"/>, beside the switch that builds them,
    /// because a second list of kinds somewhere else is a list that goes stale — which is how
    /// puzzles of a new kind end up silently skipped.
    /// </para>
    /// </summary>
    public static bool CanBuild(Entities.Geometry geometry) => ProxyBuilder.CanBuild(geometry.Kind);

    /// <summary>
    /// The structural proxy for a stored geometry. The result describes structure only and holds no
    /// puzzle state, so one per geometry can be shared between callers.
    /// </summary>
    /// <exception cref="NotSupportedException">The row names a kind this build cannot materialise.</exception>
    /// <exception cref="ArgumentException">The row's parameters are missing or malformed.</exception>
    public static MultiSudokuProxy Build(Entities.Geometry geometry)
    {
        if (!CanBuild(geometry))
            throw new NotSupportedException(
                $"Geometry '{geometry.Id}' is of kind '{geometry.Kind}', which this build cannot " +
                $"materialise. Known kinds: {StandardKind}, {Cross5Kind}, {ComposedKind}.");

        var blockSize = BlockSize(geometry);

        return ProxyBuilder.BuildOfKind(
            geometry.Kind, blockSize, geometry.Kind == ComposedKind ? Origins(geometry) : null);
    }

    /// <summary>
    /// Builds a row for a geometry of a known kind, materialising it once to fill in the summary
    /// columns and the structure hash.
    /// </summary>
    /// <param name="origins">
    /// Where each grid sits, for a <see cref="ComposedKind"/> geometry. Ignored by every other kind,
    /// which derives its layout from the block shape alone.
    /// </param>
    /// <param name="abbreviation">
    /// Five characters or fewer standing for the shape, for the listings that have room for nothing
    /// longer. Derived from the shape when left out.
    /// </param>
    public static Entities.Geometry Describe(string id, string name, string kind, RowCol blockSize,
                                             IReadOnlyList<RowCol>? origins = null,
                                             string? abbreviation = null)
    {
        var geometry = new Entities.Geometry
        {
            Id = id,
            Name = name,
            Abbreviation = Abbreviate(abbreviation, kind, blockSize, origins?.Count ?? 1),
            Kind = kind,
            Parameters = origins is null ? Parameters(blockSize) : Parameters(blockSize, origins),
            StructureHash = "",
            CreatedAt = DateTimeOffset.UtcNow
        };

        var proxy = Build(geometry);

        geometry.Size = proxy.Size;
        geometry.CellCount = proxy.AllCells.Count();
        geometry.GridCount = proxy.Sudokus.Count;
        geometry.ExtentRows = proxy.Extent.Row;
        geometry.ExtentCols = proxy.Extent.Col;
        geometry.StructureHash = StructureHash(proxy);

        return geometry;
    }

    /// <summary>
    /// The block shape a row's parameters describe.
    /// </summary>
    /// <exception cref="ArgumentException">The parameters are not a readable block shape.</exception>
    public static RowCol BlockSize(Entities.Geometry geometry)
    {
        try
        {
            using var document = JsonDocument.Parse(geometry.Parameters);
            var root = document.RootElement;

            if (root.TryGetProperty("blockRows", out var rows) &&
                root.TryGetProperty("blockCols", out var cols))
                return new RowCol(rows.GetInt32(), cols.GetInt32());
        }
        catch (JsonException ex)
        {
            throw new ArgumentException(
                $"Geometry '{geometry.Id}' has unreadable parameters: {geometry.Parameters}", ex);
        }

        throw new ArgumentException(
            $"Geometry '{geometry.Id}' has no block shape in its parameters: {geometry.Parameters}");
    }

    /// <summary>
    /// Where each grid of a composed geometry sits, in the order the row lists them.
    /// <para>
    /// The order is not cosmetic: it names the grids, the names decide the cell ids, and the cell
    /// ids are what a stored value string means. Re-ordering the list of a geometry that has
    /// puzzles against it re-labels every one of them.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">The parameters carry no readable list of origins.</exception>
    public static IReadOnlyList<RowCol> Origins(Entities.Geometry geometry)
    {
        try
        {
            using var document = JsonDocument.Parse(geometry.Parameters);

            if (document.RootElement.TryGetProperty("origins", out var origins) &&
                origins.ValueKind == JsonValueKind.Array)
                return [.. origins.EnumerateArray().Select(o => new RowCol(
                    o.GetProperty("row").GetInt32(),
                    o.GetProperty("col").GetInt32()))];
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new ArgumentException(
                $"Geometry '{geometry.Id}' has unreadable origins: {geometry.Parameters}", ex);
        }

        throw new ArgumentException(
            $"Geometry '{geometry.Id}' is composed of several grids but says nowhere where they " +
            $"are: {geometry.Parameters}");
    }

    /// <summary>
    /// The abbreviation to store: what the caller asked for, trimmed to
    /// <see cref="MaxAbbreviationLength"/>, or one derived from the shape when they asked for
    /// nothing.
    /// <para>
    /// Derived rather than left empty because the abbreviation is what a puzzle listing shows, and a
    /// blank there is a row that says nothing about its shape — which is the thing this column
    /// exists to fix. <c>9x9</c> for a single grid, <c>3x9x9</c> trimmed to five for a composition,
    /// <c>+9x9</c> for the cross, whose figure is the shape of a plus sign.
    /// </para>
    /// </summary>
    public static string Abbreviate(string? asked, string kind, RowCol blockSize, int gridCount) =>
        Abbreviate(asked, kind, blockSize.Product, gridCount);

    /// <inheritdoc cref="Abbreviate(string?, string, RowCol, int)"/>
    /// <param name="size">
    /// The grid's side, which is all the derived form needs — how the blocks are cut does not
    /// appear in it. Taken directly by the callers that have a stored row rather than a block
    /// shape: renaming a geometry reads <c>Geometry.Size</c> and never has to parse the recipe back
    /// out of the parameters to say what the short name would be if the box were left empty.
    /// </param>
    public static string Abbreviate(string? asked, string kind, int size, int gridCount)
    {
        string trimmed = (asked ?? "").Trim();
        if (trimmed.Length > 0)
            return trimmed[..Math.Min(trimmed.Length, MaxAbbreviationLength)].TrimEnd();

        string derived = kind switch
        {
            Cross5Kind => $"+{size}x{size}",
            ComposedKind when gridCount > 1 => $"{gridCount}x{size}",
            _ => $"{size}x{size}"
        };

        return derived[..Math.Min(derived.Length, MaxAbbreviationLength)];
    }

    /// <summary>The parameters JSON for a block shape.</summary>
    public static string Parameters(RowCol blockSize) =>
        $$"""{"blockRows":{{blockSize.Row}},"blockCols":{{blockSize.Col}}}""";

    /// <summary>The parameters JSON for a block shape and a set of grid origins.</summary>
    public static string Parameters(RowCol blockSize, IReadOnlyList<RowCol> origins)
    {
        string places = string.Join(',', origins.Select(o =>
            $$"""{"row":{{o.Row}},"col":{{o.Col}}}"""));

        return $$"""{"blockRows":{{blockSize.Row}},"blockCols":{{blockSize.Col}},"origins":[{{places}}]}""";
    }

    /// <summary>
    /// A fingerprint of what a proxy actually is: how many cells and grids, where each cell sits,
    /// and which cells each partition ties together.
    /// <para>
    /// The factories live in code and the rows live in the database, so the two can drift — and a
    /// factory that quietly changes shape re-labels every puzzle stored against it, because a value
    /// string only means anything in cell-id order. Storing the hash makes that visible instead.
    /// </para>
    /// </summary>
    public static string StructureHash(MultiSudokuProxy proxy)
    {
        var cellIds = proxy.GetIndexMap<CellProxy>();

        var lines = new List<string>
        {
            $"size={proxy.Size}",
            $"grids={proxy.Sudokus.Count}",
            $"cells={proxy.AllCells.Count()}",
            $"extent={proxy.Extent.Row}x{proxy.Extent.Col}"
        };

        // A partition is a set, and the order partitions are enumerated in is an implementation
        // detail of a HashSet, so both are sorted: what is being fingerprinted is the structure, not
        // the walk over it.
        var partitions = proxy.AllPartitions
            .Select(p => $"{p.Type}:{string.Join(',', p.Cells.Select(c => cellIds[c.Name]).Order())}")
            .ToList();
        partitions.Sort(StringComparer.Ordinal);
        lines.AddRange(partitions);

        lines.AddRange(proxy.TopologyById()
            .OrderBy(entry => entry.Key)
            .Select(entry => $"{entry.Key}@{entry.Value.Row},{entry.Value.Col}"));

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines)));

        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    #endregion
}
