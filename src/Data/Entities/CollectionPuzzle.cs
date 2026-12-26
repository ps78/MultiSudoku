namespace SudokuLib.Data.Entities;

/// <summary>
/// Membership of a puzzle in a collection.
/// <para>
/// An explicit join entity rather than a skip navigation, because the relationship carries a
/// payload: <see cref="Ordinal"/> preserves the order the source corpus had, which is the only thing
/// that made "puzzle number 37" mean anything back when a puzzle id was an index into a file.
/// </para>
/// </summary>
public class CollectionPuzzle
{
    public required string CollectionId { get; set; }

    public Collection? Collection { get; set; }

    public int PuzzleId { get; set; }

    public Puzzle? Puzzle { get; set; }

    /// <summary>
    /// Position within the collection, preserving the source order. Null when the collection has no
    /// meaningful order.
    /// </summary>
    public int? Ordinal { get; set; }
}
