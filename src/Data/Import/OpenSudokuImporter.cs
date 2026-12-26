using System.Xml.Linq;

namespace SudokuLib.Data.Import;

/// <summary>
/// The OpenSudoku sets under <c>Resources/opensudoku</c>: four files of a hundred 9x9 puzzles, in
/// the XML format the Android app uses.
/// <para>
/// Each file becomes its own collection, so <c>easy</c> and <c>very hard</c> stay distinguishable
/// after import — but only as <see cref="Puzzle.SourceDifficulty"/>, never as a rating. What that
/// corpus calls hard was measured by something else entirely.
/// </para>
/// </summary>
public class OpenSudokuImporter : CorpusImporter
{
    #region Fields

    private const string _folder = "opensudoku";
    private const string _typeId = "classic-9x9";

    private static readonly (string subset, string name)[] _subsets =
    [
        ("easy",      "OpenSudoku easy"),
        ("medium",    "OpenSudoku medium"),
        ("hard",      "OpenSudoku hard"),
        ("very_hard", "OpenSudoku very hard"),
    ];

    #endregion
    #region Public properties and methods

    public override string Id => "opensudoku";

    public override string Description => "OpenSudoku easy / medium / hard / very hard, 100 each";

    public override SourceInfo Source => new(
        Name: "opensudoku",
        Url: "https://opensudoku.moire.org/#about-puzzles",
        Licence: "See sourceURL in the corpus files");

    public override IReadOnlyList<CollectionInfo> Collections =>
    [
        .. _subsets.Select((entry, index) =>
            new CollectionInfo(CollectionIdOf(entry.subset), entry.name, null, 100 + index * 10))
    ];

    public override bool IsAvailable => _subsets.Any(entry => File.Exists(FileOf(entry.subset)));

    #endregion
    #region Private and protected members

    protected override IEnumerable<ImportCandidate> Read(int limit)
    {
        int taken = 0;

        foreach (var (subset, _) in _subsets)
        {
            string file = FileOf(subset);
            if (!File.Exists(file))
                continue;

            int index = 0;

            foreach (string data in Games(file))
            {
                if (limit >= 0 && taken >= limit)
                    yield break;

                yield return new ImportCandidate(
                    PuzzleTypeId: _typeId,
                    Givens: data,
                    CollectionId: CollectionIdOf(subset),
                    Name: null,
                    SourceRef: $"{subset}.opensudoku:{index}",
                    SourceDifficulty: subset,
                    Ordinal: index);

                index++;
                taken++;
            }
        }
    }

    /// <summary>
    /// The <c>data</c> attribute of every well-formed <c>game</c> element.
    /// </summary>
    private static IEnumerable<string> Games(string file)
    {
        // XDocument.Load reads the whole file, which is fine here: the four sets are 65 KB together.
        // The streaming this base class asks for matters for the corpus that is 389 MB.
        XDocument document;
        try
        {
            document = XDocument.Load(file);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new IOException($"'{file}' is not a readable OpenSudoku file.", ex);
        }

        return document.Descendants("game")
            .Select(game => game.Attribute("data")?.Value)
            .Where(data => !string.IsNullOrEmpty(data))
            .Select(data => data ?? "");
    }

    private static string CollectionIdOf(string subset) => $"opensudoku-{subset.Replace('_', '-')}";

    private static string FileOf(string subset) =>
        ResourceLocator.Exists
            ? ResourceLocator.Combine(_folder, subset + ".opensudoku")
            : "";

    #endregion
}
