namespace SudokuLib.Data.Entities;

/// <summary>
/// A named set of puzzles.
/// <para>
/// A collection used to be a folder, which meant a puzzle could belong to exactly one and adding a
/// collection meant adding a branch to the code that read them. Membership is a many-to-many
/// relationship here, so the same puzzle can sit in the corpus it was imported from, in a curated
/// set, and in whatever else it earns its way into.
/// </para>
/// </summary>
public class Collection
{
    /// <summary>Stable id used in urls, e.g. <c>cross5</c> or <c>opensudoku-hard</c>.</summary>
    public required string Id { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>
    /// Whether a person may rename this collection, delete it, or save puzzles into it.
    /// <para>
    /// False for anything an importer owns. A corpus collection's name and membership are a
    /// consequence of what was imported, so a rename would either be undone by the next import or
    /// fight with it — and neither is a good way to find out that the name was never yours to
    /// change. Collections made in the app are editable, and that is where new puzzles go.
    /// </para>
    /// </summary>
    public bool Editable { get; set; }

    /// <summary>Order to offer collections in. Ties are broken by <see cref="Id"/>.</summary>
    public int SortOrder { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public List<CollectionPuzzle> Puzzles { get; } = [];

    public override string ToString() => Id;
}
