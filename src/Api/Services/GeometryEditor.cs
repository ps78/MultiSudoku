using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Entities;

namespace SudokuLib.Api.Services;

/// <summary>
/// The write side of the geometry catalogue: composing a new shape out of several grids, and
/// removing one again.
/// <para>
/// A shape is not a puzzle. What is stored here is a <see cref="Geometry"/> row and the
/// <see cref="PuzzleType"/> that goes with it — the recipe for a figure, so that puzzles can be
/// laid out on it afterwards. That is the whole reason the shape editor exists as something apart
/// from the builder: the figure is worth naming and keeping once, and the puzzles on it are worth
/// keeping many.
/// </para>
/// <para>
/// Writing the row is only half of it. The row is a recipe the catalogue has to have read to be
/// able to offer the shape, and the catalogue is filled at start — so a shape saved here is also
/// registered in the running process, which is what makes it selectable in the builder without a
/// restart.
/// </para>
/// </summary>
public class GeometryEditor(PuzzleDbContext context, GeometryCatalog catalog)
{
    #region Fields

    /// <summary>
    /// How many grids one shape may be composed of.
    /// <para>
    /// One, because a plain sudoku is a shape somebody may want to name and keep too: the block
    /// shapes on offer reach 25x25 and the built-in list stops at 16x16, so refusing a single grid
    /// meant the editor could lay out ten 25x25s and not one. Composing a shape the catalogue
    /// already has is still refused — not by this bound, but by the structure hash, which reports
    /// which existing shape it is.
    /// </para>
    /// <para>
    /// Ten at the other end, because the cost of a human solve grows with the whole figure rather
    /// than with one grid of it, and a ten-grid 16x16 is already a puzzle nobody will wait for.
    /// </para>
    /// </summary>
    public const int MinGrids = 1;

    /// <inheritdoc cref="MinGrids"/>
    public const int MaxGrids = 10;

    /// <summary>
    /// Shortest and longest side of a block, so the base grid runs from 4x4 to 25x25. The upper
    /// bound is where the default alphabet and a person's patience both still hold.
    /// </summary>
    public const int MinBlockSide = 2;

    /// <inheritdoc cref="MinBlockSide"/>
    public const int MaxBlockSide = 5;

    /// <summary>Id prefix for a shape somebody composed, so the family is visible in the id.</summary>
    private const string IdPrefix = "composed-";

    /// <summary>What the <c>Geometry.Id</c> column holds.</summary>
    private const int MaxIdLength = 64;

    /// <summary>What the <c>Geometry.Name</c> column holds.</summary>
    private const int MaxNameLength = 128;

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Stores a composed shape and makes it selectable, returning what a picker should show for it.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The name is empty, the block shape or the number of grids is out of range, the grids do not
    /// all touch, or two of them are in the same place.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A geometry with that id already exists, or a different id already describes this same figure.
    /// </exception>
    public async Task<GeometrySummaryDto> ComposeAsync(
        ComposedShapeRequestDto request,
        CancellationToken cancellationToken = default)
    {
        string name = CheckedName(request.Name);
        var blockSize = CheckedBlockSize(request.BlockSize);
        var origins = CheckedOrigins(blockSize, request.Origins);
        string abbreviation = GeometryFactory.Abbreviate(
            request.Abbreviation, GeometryFactory.ComposedKind, blockSize, origins.Count);

        // An id the caller chose is taken as given; one derived from the name carries the family
        // prefix, so that a shape somebody composed reads as one in every listing and every url.
        bool chosen = request.Id is { Length: > 0 };
        string slug = Slugs.From(chosen ? request.Id! : name);

        if (slug.Length == 0)
            throw new ArgumentException(
                $"'{(chosen ? request.Id : request.Name)}' does not produce a usable shape id.");

        // 64 is what the column holds, and the prefix is part of the id rather than decoration on
        // top of it, so it is the slug that gives way
        string id = chosen ? slug : IdPrefix + slug[..Math.Min(slug.Length, MaxIdLength - IdPrefix.Length)];

        if (catalog.Contains(id) || await context.Geometries.AnyAsync(g => g.Id == id, cancellationToken))
            throw new InvalidOperationException(
                $"A geometry '{id}' already exists. Give the shape another name.");

        // Materialising it is also what checks it: the block alignment and the placement rules live
        // in ProxyBuilder, and this is where they get to refuse the request.
        var geometry = GeometryFactory.Describe(
            id, name, GeometryFactory.ComposedKind, blockSize, origins, abbreviation);

        await RefuseATwinAsync(geometry, cancellationToken);

        context.Geometries.Add(geometry);
        context.PuzzleTypes.Add(new PuzzleType
        {
            Id = id,
            Name = name,
            GeometryId = id,
            Solvable = true,
            SortOrder = 900
        });

        await context.SaveChangesAsync(cancellationToken);

        // Registered after the write, so a shape that is offered is a shape that is stored. Should
        // this throw, the row survives and the next start picks it up through RegisterKnown.
        return catalog.Add(geometry);
    }

    /// <summary>
    /// Renames a shape, and nothing else. Allowed on every shape there is, whatever is laid out on
    /// it.
    /// <para>
    /// <b>Why this is a separate operation from <see cref="UpdateAsync"/>.</b> That one rebuilds the
    /// figure from the request, and a figure is the thing puzzles are written in terms of — so it is
    /// refused the moment anything is stored against the shape. A name is not: it is a label nothing
    /// reads back, the structure hash is untouched, and the id never moves. Splitting the rename off
    /// is what lets the one edit that is always safe stay available on a shape whose figure is
    /// frozen by three million puzzles.
    /// </para>
    /// <para>
    /// What it takes to make a rename <i>stick</i> on a built-in is elsewhere and is load-bearing:
    /// <c>CatalogueSeed</c> leaves a row that already exists alone, and
    /// <c>GeometryCatalog.RegisterKnown</c> takes the row as the definition at start. Without
    /// either, a renamed built-in would go back to its old name on the next restart.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such geometry.</exception>
    /// <exception cref="ArgumentException">The name is empty.</exception>
    public async Task<GeometrySummaryDto> RenameAsync(
        string id,
        GeometryLabelRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var stored = await context.Geometries.FirstOrDefaultAsync(g => g.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException($"No geometry '{id}'.");

        string name = CheckedName(request.Name);

        // Blank means "whatever the shape implies", and the derived form only needs the side and the
        // number of grids — both columns on the row, so the recipe never has to be parsed back out.
        string abbreviation = GeometryFactory.Abbreviate(
            request.Abbreviation, stored.Kind, stored.Size, stored.GridCount);

        stored.Name = name;
        stored.Abbreviation = abbreviation;

        // The type is what a puzzle points at, and it carries the shape's name for want of one of
        // its own. Leaving it behind would put the old name in every listing that reads a type.
        foreach (var type in await context.PuzzleTypes.Where(t => t.GeometryId == id).ToListAsync(cancellationToken))
            type.Name = name;

        await context.SaveChangesAsync(cancellationToken);

        // The labels only: the proxy the catalogue already holds is the shape, and for a built-in
        // it is the one the rest of the solution is tested against. Nothing here rebuilds it.
        catalog.Relabel(id, name, abbreviation);

        return catalog.Contains(id)
            ? catalog.GetSummary(id)

            // A row of a kind this build cannot draw is still a row that can be renamed; it just has
            // nothing in the catalogue to report back, so the stored columns answer for it.
            : new GeometrySummaryDto(
                Id: stored.Id,
                Name: name,
                Abbreviation: abbreviation,
                Kind: stored.Kind,
                Size: stored.Size,
                BlockSize: new PointDto(0, 0),
                GridCount: stored.GridCount,
                CellCount: stored.CellCount,
                Extent: new PointDto(stored.ExtentRows, stored.ExtentCols));
    }

    /// <summary>
    /// Changes a shape: its figure, its name, its short name. The id does not change.
    /// <para>
    /// <b>Puzzles are the only thing that stops this, and they stop the figure alone.</b> A puzzle
    /// is a value string in cell-id order, so moving a grid re-numbers the cells and would silently
    /// turn every stored puzzle of that shape into a different puzzle. A name and a short name are
    /// labels the puzzles never read, which is why <see cref="RenameAsync"/> exists and is never
    /// refused.
    /// </para>
    /// <para>
    /// Where a shape came from is <i>not</i> a reason. A built-in nothing is laid out on is as free
    /// to rearrange as one arranged this morning: what protects <c>standard-9x9</c> is the three
    /// million puzzles written against it, not its kind. A rearranged shape becomes a composed one,
    /// because that is what a figure of several grids is — its id stays put, so every link, type and
    /// puzzle goes on meaning it.
    /// </para>
    /// <para>
    /// The id stays put even when the name changes, the same way renaming a collection keeps its id:
    /// the id is what the catalogue, the puzzle type and any link already say. A shape whose name
    /// and id have drifted apart is a smaller surprise than a link that stops resolving.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such geometry.</exception>
    /// <exception cref="ArgumentException">
    /// The name is empty, or the figure is not one a shape may be.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The figure was moved while puzzles are stored against it, or the new figure is one another
    /// shape already describes.
    /// </exception>
    public async Task<GeometrySummaryDto> UpdateAsync(
        string id,
        ComposedShapeRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var stored = await ShapeAsync(id, cancellationToken);

        string name = CheckedName(request.Name);
        var blockSize = CheckedBlockSize(request.BlockSize);
        var origins = CheckedOrigins(blockSize, request.Origins);
        string abbreviation = GeometryFactory.Abbreviate(
            request.Abbreviation, GeometryFactory.ComposedKind, blockSize, origins.Count);

        // Materialising it is what checks it, exactly as when it was first composed.
        var rebuilt = GeometryFactory.Describe(
            id, name, GeometryFactory.ComposedKind, blockSize, origins, abbreviation);

        // The hash is the honest test of "is this still the same figure?": it is taken over the
        // cells, their places and the partitions tying them together, which is exactly what a stored
        // value string is written in terms of. A rename leaves it alone and so costs a puzzle
        // nothing.
        if (rebuilt.StructureHash != stored.StructureHash)
        {
            int puzzles = await CountPuzzlesAsync(id, cancellationToken);
            if (puzzles > 0)
                throw new InvalidOperationException(
                    $"'{stored.Name}' has {puzzles} puzzle{(puzzles == 1 ? "" : "s")} stored " +
                    "against it, and moving a grid re-numbers every cell. Delete those first, or " +
                    "arrange a new shape instead. Its name and short name can still be changed.");
        }

        await RefuseATwinAsync(rebuilt, cancellationToken);

        stored.Name = rebuilt.Name;
        stored.Abbreviation = rebuilt.Abbreviation;

        // The kind as well, and it is not decoration: GeometryFactory.Build dispatches on it, so a
        // row left saying `standard` while its parameters describe two grids is rebuilt as one grid.
        // It never came up while only composed shapes could be rearranged — they were already
        // composed — and it is the first thing that breaks when a built-in can be.
        stored.Kind = rebuilt.Kind;
        stored.Parameters = rebuilt.Parameters;
        stored.Size = rebuilt.Size;
        stored.CellCount = rebuilt.CellCount;
        stored.GridCount = rebuilt.GridCount;
        stored.ExtentRows = rebuilt.ExtentRows;
        stored.ExtentCols = rebuilt.ExtentCols;
        stored.StructureHash = rebuilt.StructureHash;

        // The type is what a puzzle points at, and it carries the shape's name for want of one of
        // its own. Leaving it behind would put the old name in every listing that reads a type.
        foreach (var type in await context.PuzzleTypes.Where(t => t.GeometryId == id).ToListAsync(cancellationToken))
            type.Name = name;

        await context.SaveChangesAsync(cancellationToken);

        // In place rather than remove-then-add, so an edited shape keeps its position in the picker
        // instead of jumping to the end of it.
        return catalog.Replace(stored);
    }

    /// <summary>
    /// How many puzzles are stored against each composed shape.
    /// <para>
    /// What a client needs before offering to change or delete one, and the honest place to ask it:
    /// the count is a question about the store, and the catalogue that lists the shapes is an
    /// in-memory cache that has never seen a puzzle. Composed shapes only, because they are the only
    /// ones either operation applies to.
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<GeometryUsageDto>> GetUsageAsync(
        CancellationToken cancellationToken = default)
    {
        // Every shape, not only the composed ones. What a shape may have done to it turns on whether
        // puzzles are written against it, so the answer is needed for all of them — and a built-in
        // reporting nothing is a built-in the editor would offer to rearrange.
        var shapes = await context.Geometries.Select(g => g.Id).ToListAsync(cancellationToken);

        var types = await context.PuzzleTypes
            .Select(t => new { t.Id, t.GeometryId })
            .ToListAsync(cancellationToken);

        // One grouped pass over the puzzle table rather than a count per shape. The counts come off
        // the index on PuzzleTypeId either way, but per shape that index is walked once for each of
        // them — nine times over three million entries to answer one question about nine numbers.
        var counts = await context.Puzzles
            .GroupBy(p => p.PuzzleTypeId)
            .Select(group => new { PuzzleTypeId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.PuzzleTypeId, row => row.Count, cancellationToken);

        return [.. shapes.Select(id => new GeometryUsageDto(
            id,
            types.Where(t => t.GeometryId == id).Sum(t => counts.GetValueOrDefault(t.Id))))];
    }

    /// <summary>
    /// Deletes a shape, and stops offering it.
    /// <para>
    /// Puzzles are the only thing that refuses this, for the same reason they refuse a move of the
    /// figure: a puzzle is a value string that means nothing without the shape it is written
    /// against, so deleting one out from under them would leave rows nothing can read. Where the
    /// shape came from is not a reason — a built-in nothing uses is as removable as any other.
    /// </para>
    /// <para>
    /// One thing to know about deleting a <b>built-in</b>: <c>CatalogueSeed</c> puts the built-ins
    /// into a store that is missing them, so one deleted here comes back on the next start. That is
    /// how a fresh database gets its shapes at all, and telling "deleted on purpose" from "never
    /// had it" would take a column that says so.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such geometry.</exception>
    /// <exception cref="InvalidOperationException">Puzzles are stored against it.</exception>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        var geometry = await ShapeAsync(id, cancellationToken);

        var types = await context.PuzzleTypes
            .Where(t => t.GeometryId == id)
            .ToListAsync(cancellationToken);

        int puzzles = await CountPuzzlesAsync(id, cancellationToken);

        // A puzzle is a value string that only means anything against its geometry, so deleting the
        // shape would leave puzzles nothing can read. Deleting them too is not this endpoint's
        // decision to make.
        if (puzzles > 0)
            throw new InvalidOperationException(
                $"'{geometry.Name}' has {puzzles} puzzle{(puzzles == 1 ? "" : "s")} stored against " +
                "it. Delete those first, or keep the shape.");

        context.PuzzleTypes.RemoveRange(types);
        context.Geometries.Remove(geometry);
        await context.SaveChangesAsync(cancellationToken);

        catalog.Remove(id);
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// One composed shape, or a refusal saying why it is not one this editor may touch.
    /// <para>
    /// A built-in is what the rest of the solution is tested against and what the bundled puzzle
    /// files are written for, and the seed would put it straight back on the next start anyway.
    /// </para>
    /// </summary>
    /// <summary>
    /// The stored shape, whatever kind it is.
    /// <para>
    /// This used to refuse anything but a composed shape, on the grounds that the built-ins are what
    /// the rest of the solution is tested against. That was the wrong place to draw the line: what
    /// makes a figure unchangeable is <i>puzzles being written in terms of it</i>, and that is a
    /// question about the shape rather than about where it came from. A built-in nothing is laid out
    /// on is as free as a shape somebody arranged this morning, and <c>standard-9x9</c> is protected
    /// by the three million puzzles on it rather than by its kind.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such geometry.</exception>
    private async Task<Geometry> ShapeAsync(string id, CancellationToken cancellationToken) =>
        await context.Geometries.FirstOrDefaultAsync(g => g.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException($"No geometry '{id}'.");

    /// <summary>How many stored puzzles are laid out on a geometry.</summary>
    private async Task<int> CountPuzzlesAsync(string geometryId, CancellationToken cancellationToken)
    {
        var typeIds = await context.PuzzleTypes
            .Where(t => t.GeometryId == geometryId)
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);

        return await context.Puzzles.CountAsync(p => typeIds.Contains(p.PuzzleTypeId), cancellationToken);
    }

    /// <summary>
    /// Refuses a figure some other shape already is.
    /// <para>
    /// The same figure under a second id would split the puzzles built on it between two geometries
    /// that are the same shape, and no listing would ever bring them back together. A shape compared
    /// with itself is not a twin, which is what lets an edit that changes only the name through.
    /// </para>
    /// </summary>
    private async Task RefuseATwinAsync(Geometry geometry, CancellationToken cancellationToken)
    {
        var twin = await context.Geometries.FirstOrDefaultAsync(
            g => g.StructureHash == geometry.StructureHash && g.Id != geometry.Id, cancellationToken);

        if (twin is not null)
            throw new InvalidOperationException(
                $"This is the same figure as '{twin.Name}' ({twin.Id}), so it is already available.");
    }

    /// <summary>The name as it should be stored, or a refusal when there is none.</summary>
    private static string CheckedName(string? asked)
    {
        string name = (asked ?? "").Trim();

        if (name.Length == 0)
            throw new ArgumentException("A shape needs a name.");

        return name.Length > MaxNameLength ? name[..MaxNameLength].TrimEnd() : name;
    }

    private static RowCol CheckedBlockSize(PointDto blockSize)
    {
        if (blockSize.Row < MinBlockSide || blockSize.Row > MaxBlockSide ||
            blockSize.Col < MinBlockSide || blockSize.Col > MaxBlockSide)
            throw new ArgumentException(
                $"A block is {blockSize.Row}x{blockSize.Col}, and each side has to be between " +
                $"{MinBlockSide} and {MaxBlockSide}.");

        return new RowCol(blockSize.Row, blockSize.Col);
    }

    /// <summary>
    /// The origins as the shape should be stored: shifted so the figure starts at the top-left
    /// corner, then ordered top to bottom and left to right.
    /// <para>
    /// Shifted because where the figure sits on an infinite sheet says nothing about its shape, and
    /// a leading empty row would be drawn. Ordered because the order is not the caller's to choose:
    /// it names the grids, the names decide the cell ids, and the cell ids are what a stored value
    /// string means — so the same figure dragged into place in a different sequence has to come out
    /// as the same shape, or it would be stored twice and no listing would bring the two back
    /// together.
    /// </para>
    /// </summary>
    private static IReadOnlyList<RowCol> CheckedOrigins(RowCol blockSize, IReadOnlyList<PointDto> origins)
    {
        if (origins is null || origins.Count < MinGrids || origins.Count > MaxGrids)
            throw new ArgumentException(
                $"A shape is made of between {MinGrids} and {MaxGrids} grids, not " +
                $"{origins?.Count ?? 0}.");

        int topRow = origins.Min(o => o.Row);
        int leftCol = origins.Min(o => o.Col);

        var placed = origins
            .Select(o => new RowCol(o.Row - topRow, o.Col - leftCol))
            .OrderBy(o => o.Row)
            .ThenBy(o => o.Col)
            .ToList();

        if (!ProxyBuilder.IsConnected(blockSize, placed))
            throw new ArgumentException(
                "These grids do not all touch, so they are two or more separate puzzles rather than " +
                "one figure. Move them until every grid shares at least one block with another.");

        return placed;
    }

    #endregion
}
