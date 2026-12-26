using System.Xml.Linq;

namespace SudokuLib;

public enum PuzzleSet
{
    OpenSudoku,
    PlayersForumHardest,
    MagicTourTop1465
}

public class SudokuFactory
{
    /// <summary>
    /// Absolute path of the repository's <c>Resources</c> directory, resolved at runtime.
    /// See <see cref="ResourceLocator"/> for how it is found and how to override it.
    /// </summary>
    public static string ResourcePath => ResourceLocator.ResourcePath;

    /// <summary>
    /// The puzzles of a corpus as live <see cref="Sudoku"/> objects.
    /// </summary>
    /// <remarks>
    /// Building one is not free — 81 cells, 27 partitions and their intersections — so anything
    /// that only wants to know how many there are, or wants one of them by index, should ask
    /// <see cref="LoadPuzzleStrings"/> instead and construct what it actually needs.
    /// </remarks>
    public static IEnumerable<Sudoku> LoadPuzzles(PuzzleSet set, string? subset = null, int limit = -1, double minDifficulty = 0)
        => LoadPuzzleStrings(set, subset, limit, minDifficulty).Select(values => new Sudoku((3, 3), values));

    /// <inheritdoc cref="LoadPuzzles"/>
    public static IEnumerable<MultiSudoku> LoadPuzzlesMulti(PuzzleSet set, string? subset = null, int limit = -1, double minDifficulty = 0)
        => LoadPuzzles(set, subset, limit, minDifficulty).Select(s => s.AsMultiSudoku());

    /// <summary>
    /// The puzzles of a corpus as raw value strings, one character per cell with a blank for an
    /// empty one — the form the files hold and the form <see cref="Sudoku"/>'s constructor reads.
    /// </summary>
    /// <remarks>
    /// This is the cheap half of <see cref="LoadPuzzles"/>: reading and parsing the file, without
    /// building a puzzle out of every line. Counting a corpus or fetching its n-th entry needs
    /// only this.
    /// </remarks>
    public static IEnumerable<string> LoadPuzzleStrings(PuzzleSet set, string? subset = null, int limit = -1, double minDifficulty = 0)
    {
        return set switch
        {
            PuzzleSet.OpenSudoku => ReadOpenSudoku(subset ?? "very_hard", limit),
            PuzzleSet.MagicTourTop1465 => ReadMagicTourTop1465(limit),
            PuzzleSet.PlayersForumHardest => ReadPlayersForumHardest(subset ?? "2010", limit, minDifficulty),
            _ => throw new NotImplementedException("Cannot load this set, loader not implemented"),
        };
    }

    private static IEnumerable<string> ReadOpenSudoku(string subset, int limit = -1)
    {
        string file = Path.Combine(ResourcePath, "opensudoku", subset + ".opensudoku");

        if (!File.Exists(file))
            throw new IOException($"OpenSudoku file for subset {subset} not found at: {file}");

        IEnumerable<string> games;
        try
        {
            XDocument xmlDoc = XDocument.Load(file);

            games = xmlDoc.Descendants("game")
                .Select(g => g.Attribute("data")?.Value)
                .Where(g => g != null && g.Length == 81)
                .Select(g => g == null ? "" : g.Replace('0', ' '));

            if (limit != -1)
                games = games.Take(limit);
        }
        catch (Exception ex)
        {
            throw new IOException($"Invalid OpenSudoku file / error while trying to read the file {file}", ex);
        }

        return games;
    }

    private static IEnumerable<string> ReadPlayersForumHardest(string subset = "", int limit = -1, double minDifficulty = 0)
    {
        string file = Path.Combine(ResourcePath, $"playersforum_hardest_{subset}", "01_file1.txt");

        if (!File.Exists(file))
            throw new IOException($"PlayersForumHardest file for subset {subset} not found at: {file}");

        IEnumerable<(string sudoku, double difficulty)> games;
        try
        {
            games = File.ReadAllLines(file)
                .Select(l => l.Split(';')[..2])
                .Select(x => (sudoku: x[0].Replace('.', ' '), difficulty: double.Parse(x[1])));

            if (minDifficulty != 0)
                games = games.Where(x => x.difficulty >= minDifficulty);
            if (limit != -1)
                games = games.Take(limit);
        }
        catch (Exception ex)
        {
            throw new IOException($"Invalid MagicTour Top1465 file / error while trying to read the file {file}", ex);
        }

        return games.Select(x => x.sudoku);
    }

    private static IEnumerable<string> ReadMagicTourTop1465(int limit = -1)
    {
        string file = Path.Combine(ResourcePath, "magictour_top1465", "top1465.txt");

        if (!File.Exists(file))
            throw new IOException($"MagicTour Top1465 file not found at: {file}");

        IEnumerable<string> games;
        try
        {
            games = File.ReadAllLines(file)
                .Where(l => l.Length == 81)
                .Select(l => l.Replace('.', ' '));

            if (limit != -1)
                games = games.Take(limit);
        }
        catch (Exception ex)
        {
            throw new IOException($"Invalid MagicTour Top1465 file / error while trying to read the file {file}", ex);
        }

        return games;
    }

    public static Sudoku Create(RowCol size, SolverStrategyLevel difficulty)
    {
        throw new NotImplementedException();
    }
}
