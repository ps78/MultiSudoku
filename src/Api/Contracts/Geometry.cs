namespace SudokuLib.Api.Contracts;

/// <summary>
/// A point in the shared coordinate space of a puzzle, 0-based.
/// </summary>
public record PointDto(int Row, int Col)
{
    public static PointDto From(RowCol rc) => new(rc.Row, rc.Col);
}

/// <summary>
/// Short description of a geometry, enough to populate a picker without shipping the full layout.
/// </summary>
/// <param name="Id">Stable identifier, e.g. <c>standard-9x9</c> or <c>cross5-9x9</c>.</param>
/// <param name="Name">Human readable name.</param>
/// <param name="Abbreviation">
/// Five characters or fewer standing for the shape, e.g. <c>9x9</c> or <c>+9x9</c>. What a puzzle
/// listing shows, where the name does not fit: a row per puzzle has no room for "5-cross 9x9 (3x3
/// blocks)", and a user collection with several shapes in it is exactly where a reader needs to be
/// told which is which.
/// </param>
/// <param name="Kind">
/// Family the geometry belongs to: <c>standard</c>, <c>cross5</c>, or <c>composed</c> for a shape
/// laid out in the builder. A client that offers to change or delete a shape uses this to tell the
/// built-in geometries from the ones somebody made.
/// </param>
/// <param name="Size">Number of symbols, i.e. the number of cells in a partition.</param>
/// <param name="BlockSize">Rows and columns of a single block.</param>
/// <param name="GridCount">Number of overlapping sudokus.</param>
/// <param name="CellCount">Number of distinct cells, counting a shared cell once.</param>
/// <param name="Extent">Rows and columns a renderer must provide.</param>
public record GeometrySummaryDto(
    string Id,
    string Name,
    string Abbreviation,
    string Kind,
    int Size,
    PointDto BlockSize,
    int GridCount,
    int CellCount,
    PointDto Extent);

/// <summary>
/// One of the sudokus a puzzle is made of.
/// </summary>
/// <param name="Id">Id assigned by the core, matching <c>Sudoku.Id</c>.</param>
/// <param name="Origin">Where this grid's own coordinate system starts in the shared space.</param>
public record GridDto(int Id, string Name, PointDto Origin, PointDto BlockSize, int Size);

/// <summary>
/// A cell's identity and place in the shared coordinate space.
/// </summary>
/// <param name="Id">Id assigned by the core, matching <c>Cell.Id</c>; also the index into the flat
/// value string.</param>
/// <param name="Name">The cell's name, which is its identity in the core.</param>
/// <param name="Position">Position in the shared coordinate space.</param>
/// <param name="GridIds">Every grid the cell belongs to. More than one means it sits in an overlap.</param>
/// <param name="BlockId">The block partition the cell belongs to, used to draw block borders.</param>
public record CellLayoutDto(
    int Id,
    string Name,
    PointDto Position,
    IReadOnlyList<int> GridIds,
    int BlockId);

/// <summary>
/// Composing a new shape out of one or more grids, as the shape editor lays it out.
/// <para>
/// The shape is the whole request: there is no puzzle here, and none is created. A composed shape
/// is a geometry — a thing puzzles can later be built on — which is why this is a post to
/// <c>/geometries</c> and not to a collection.
/// </para>
/// </summary>
/// <param name="Name">What to call it. The id is derived from this unless one is given.</param>
/// <param name="Abbreviation">
/// Five characters or fewer for the listings that have room for nothing longer. Derived from the
/// shape when omitted, so that a shape always has one — a blank there would be a puzzle row saying
/// nothing about its shape, which is the thing the column exists to fix.
/// </param>
/// <param name="BlockSize">Rows and columns of one block, the same for every grid.</param>
/// <param name="Origins">
/// Where each grid's top-left cell sits, in cells. Read as a set: they are shifted so the figure
/// starts at the top-left corner and then put in reading order, so that the same figure dragged
/// into place in a different sequence is the same shape rather than a second one. Each row must be
/// a multiple of the block height and each column a multiple of the block width — every overlap
/// has to be a union of whole blocks.
/// </param>
/// <param name="Id">
/// The id to store it under. Derived from the name when omitted, which is the normal case; given
/// only when a caller needs to choose it.
/// </param>
/// <summary>
/// Renaming a shape: its name, its short name, and nothing else.
/// </summary>
/// <param name="Name">What to call it. Required — a shape with no name is one nothing can offer.</param>
/// <param name="Abbreviation">
/// The five characters or fewer a puzzle listing has room for, or null/blank to go back to the one
/// the shape implies.
/// </param>
/// <remarks>
/// Separate from <see cref="ComposedShapeRequestDto"/> because it is the one edit that is allowed on
/// <i>every</i> shape, the built-in ones included. A built-in's figure is what the rest of the
/// solution is tested against and cannot move; what it is called is nobody's business but the
/// user's, and the seed that writes the built-ins leaves these two columns alone once the row
/// exists so that a rename survives the next start.
/// </remarks>
public record GeometryLabelRequestDto(string Name, string? Abbreviation = null);

public record ComposedShapeRequestDto(
    string Name,
    PointDto BlockSize,
    IReadOnlyList<PointDto> Origins,
    string? Id = null,
    string? Abbreviation = null);

/// <summary>
/// How much of the store depends on one shape.
/// </summary>
/// <param name="Id">The geometry this is about.</param>
/// <param name="PuzzleCount">
/// Stored puzzles laid out on it. Zero means the shape can still be changed or deleted: a puzzle is
/// a value string in cell-id order, and moving a grid re-numbers the cells.
/// </param>
public record GeometryUsageDto(string Id, int PuzzleCount);

/// <summary>
/// Everything a renderer needs to draw an empty puzzle of this geometry.
/// </summary>
/// <param name="Recipe">How to build the geometry, for the engine a browser runs: it has no catalogue
/// to look the id up in.</param>
public record GeometryDto(
    GeometrySummaryDto Summary,
    IReadOnlyList<string> Symbols,
    IReadOnlyList<GridDto> Grids,
    IReadOnlyList<CellLayoutDto> Cells,
    GeometryRecipeDto Recipe);

/// <summary>
/// How to build a geometry: what <c>ProxyBuilder.BuildOfKind</c> takes, and exactly what the engine
/// in <c>src/Engine</c> reads as its <c>GeometryRecipe</c>. Building the recipe gives the structure
/// the id names, cell ids included — <c>TestGeometryCatalog</c> holds every geometry to it.
/// </summary>
/// <param name="Origins">Where each grid sits, in the order that names them; only for a
/// <c>composed</c> geometry, null for every other kind.</param>
public record GeometryRecipeDto(string Kind, int BlockRows, int BlockCols, IReadOnlyList<PointDto>? Origins = null);
