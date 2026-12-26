namespace SudokuLib.Data.Import;

/// <summary>
/// The players-forum "hardest" collection: 3.1 million 9x9 puzzles in a 389 MB semicolon-separated
/// file, each with the Sudoku Explainer rating its author measured.
/// <para>
/// The file is git-ignored on purpose and absent from a fresh clone, so this importer normally
/// reports itself unavailable rather than failing. When it is there, it is read a line at a time:
/// the whole point of streaming candidates through the base class is this corpus, and the loader in
/// <c>SudokuFactory</c> — which calls <c>File.ReadAllLines</c> and throws the ratings away — is not
/// usable for an import for either reason.
/// </para>
/// <para>
/// Importing all of it is a deliberate act, and rating all of it is not something to start on a
/// Raspberry Pi. Use <c>--limit</c>.
/// </para>
/// </summary>
public class PlayersForumImporter : CorpusImporter
{
    #region Fields

    private const string _folder = "playersforum_hardest_2010";
    private const string _file = "01_file1.txt";
    private const string _typeId = "classic-9x9";
    private const string _collectionId = "playersforum-2010";

    #endregion
    #region Public properties and methods

    public override string Id => "playersforum";

    public override string Description => "The players-forum hardest collection (3.1M puzzles, not committed)";

    public override SourceInfo Source => new(
        Name: "playersforum-2010",
        Url: "http://forum.enjoysudoku.com/",
        Licence: "See readme2010.txt in the corpus folder");

    public override IReadOnlyList<CollectionInfo> Collections =>
    [
        new(_collectionId, "Players forum hardest",
            "Puzzles collected by the enjoysudoku forum, with their Sudoku Explainer ratings",
            SortOrder: 300)
    ];

    public override bool IsAvailable => File.Exists(Path());

    #endregion
    #region Private and protected members

    /// <summary>
    /// Lines look like
    /// <c>98.7.....7.....6…;11.90;11.90;11.80;GP;champagne dry;1;22;</c> — the puzzle, three
    /// ratings, then attribution. The first rating is the one usually quoted.
    /// </summary>
    protected override IEnumerable<ImportCandidate> Read(int limit)
    {
        string path = Path();
        if (!File.Exists(path))
            yield break;

        int index = 0;

        foreach (string line in File.ReadLines(path))
        {
            if (line.Length == 0)
                continue;

            if (limit >= 0 && index >= limit)
                yield break;

            var fields = line.Split(';');

            yield return new ImportCandidate(
                PuzzleTypeId: _typeId,
                Givens: fields[0].Trim(),
                CollectionId: _collectionId,
                Name: null,
                SourceRef: $"{_file}:{index}",
                SourceDifficulty: fields.Length > 1 && fields[1].Length > 0 ? fields[1] : null,
                Ordinal: index);

            index++;
        }
    }

    private static string Path() =>
        ResourceLocator.Exists ? ResourceLocator.Combine(_folder, _file) : "";

    #endregion
}
