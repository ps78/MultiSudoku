namespace SudokuLib.Data.Entities;

/// <summary>
/// Where a puzzle came from. Third-party corpora carry licence terms and the project generates its
/// own puzzles, so provenance is worth a row rather than a convention about file names.
/// </summary>
public class Source
{
    public int Id { get; set; }

    /// <summary>
    /// Stable name, e.g. <c>opensudoku</c>, <c>magictour-top1465</c>,
    /// <c>playersforum-2010</c>, <c>generated</c>.
    /// </summary>
    public required string Name { get; set; }

    public string? Url { get; set; }

    /// <summary>
    /// Licence or terms the corpus carries. Recorded because the deployment is public-facing and
    /// "where did this puzzle come from and may I serve it" should be answerable from the data.
    /// </summary>
    public string? Licence { get; set; }

    /// <summary>When the corpus was last imported. Null means it never has been.</summary>
    public DateTimeOffset? ImportedAt { get; set; }

    public List<Puzzle> Puzzles { get; } = [];

    public override string ToString() => Name;
}
