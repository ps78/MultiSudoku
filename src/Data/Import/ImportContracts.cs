namespace SudokuLib.Data.Import;

/// <summary>
/// Where a corpus came from, as the importer knows it.
/// </summary>
public record SourceInfo(string Name, string? Url = null, string? Licence = null);

/// <summary>
/// A collection an importer fills.
/// </summary>
/// <param name="Editable">
/// Whether the collection is the user's to rename, delete or save into once it has been made.
/// <para>
/// False for a corpus, which is the usual case and the reason the flag exists: the name and the
/// membership of an imported set are a consequence of what was imported, so a change to either
/// would be undone by the next run. True where the "next run" is not something that happens —
/// the bundled 5-cross puzzles are a folder of files in this repository, imported once on a store
/// that wants them, and a household that has played all eighteen and wants the row gone is not
/// fighting an importer for it.
/// </para>
/// <para>
/// It is written on every run, not only on insert, so this is the answer and not the first answer.
/// A collection deleted and then imported again comes back as whatever the importer says it is.
/// </para>
/// </param>
public record CollectionInfo(
    string Id,
    string Name,
    string? Description = null,
    int SortOrder = 0,
    bool Editable = false);

/// <summary>
/// One puzzle as a corpus presents it, before it becomes a row.
/// <para>
/// Deliberately not a <see cref="Puzzle"/>: an importer's job is to say what it read, and the
/// identity, the normalisation and the deduplication are decided in one place afterwards. An
/// importer that built entities itself would be a second place for the content hash to be computed,
/// and two ways of computing it is the one thing this design cannot afford.
/// </para>
/// </summary>
/// <param name="SourceRef">Where in the corpus this came from, e.g. <c>easy.opensudoku:37</c>.</param>
/// <param name="SourceDifficulty">The label the corpus claimed, verbatim and untrusted.</param>
public record ImportCandidate(
    string PuzzleTypeId,
    string Givens,
    string CollectionId,
    string? Name = null,
    string? SourceRef = null,
    string? SourceDifficulty = null,
    int? Ordinal = null,
    IReadOnlyList<PuzzleConstraint>? Constraints = null);

/// <summary>
/// What one importer did.
/// </summary>
/// <param name="Available">
/// False when the corpus files are not present. That is a normal state, not an error: the largest
/// corpus is deliberately not committed, so a fresh clone has three of the four.
/// </param>
/// <param name="Read">Candidates the importer produced.</param>
/// <param name="Added">Puzzles that were new.</param>
/// <param name="AlreadyPresent">
/// Candidates whose content was already stored — a second run of the same import, or the same grid
/// arriving from another corpus.
/// </param>
/// <param name="Rejected">Candidates whose clues did not fit their geometry.</param>
public record ImportReport(
    string Source,
    bool Available,
    int Read,
    int Added,
    int AlreadyPresent,
    int Rejected,
    double ElapsedMs)
{
    public static ImportReport Unavailable(string source) => new(source, false, 0, 0, 0, 0, 0);
}
