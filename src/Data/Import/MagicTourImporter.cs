namespace SudokuLib.Data.Import;

/// <summary>
/// The classic "top 1465" list of hard 9x9 puzzles: one 81-character line each, <c>.</c> for an
/// empty cell.
/// <para>
/// The corpus carries no difficulty of its own — being in the list is the claim — so nothing is
/// recorded as <see cref="Puzzle.SourceDifficulty"/> and the rating pass has the last word.
/// </para>
/// </summary>
public class MagicTourImporter : CorpusImporter
{
    #region Fields

    private const string _folder = "magictour_top1465";
    private const string _file = "top1465.txt";
    private const string _typeId = "classic-9x9";
    private const string _collectionId = "magictour-top1465";

    #endregion
    #region Public properties and methods

    public override string Id => "magictour";

    public override string Description => "The magictour top1465 list of hard 9x9 puzzles";

    public override SourceInfo Source => new(
        Name: "magictour-top1465",
        Url: "http://magictour.free.fr/top1465",
        Licence: null);

    public override IReadOnlyList<CollectionInfo> Collections =>
    [
        new(_collectionId, "Top 1465", "The classic list of 1465 hard puzzles", SortOrder: 200)
    ];

    public override bool IsAvailable => File.Exists(Path());

    #endregion
    #region Private and protected members

    protected override IEnumerable<ImportCandidate> Read(int limit)
    {
        string path = Path();
        if (!File.Exists(path))
            yield break;

        int index = 0;

        foreach (string line in File.ReadLines(path))
        {
            string values = line.Trim();
            if (values.Length == 0)
                continue;

            if (limit >= 0 && index >= limit)
                yield break;

            yield return new ImportCandidate(
                PuzzleTypeId: _typeId,
                Givens: values,
                CollectionId: _collectionId,
                Name: null,
                SourceRef: $"{_file}:{index}",
                Ordinal: index);

            index++;
        }
    }

    private static string Path() =>
        ResourceLocator.Exists ? ResourceLocator.Combine(_folder, _file) : "";

    #endregion
}
