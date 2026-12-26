namespace SudokuLib.Data.Import;

/// <summary>
/// The importers this build knows about, and running them.
/// <para>
/// The players-forum corpus is not in <see cref="Default"/>: it is 3.1 million puzzles, absent from
/// a fresh clone, and importing it is a decision rather than a default. Naming it explicitly is what
/// asks for it.
/// </para>
/// </summary>
public static class CorpusCatalogue
{
    #region Public properties and methods

    /// <summary>Every importer, whether or not its corpus is present.</summary>
    public static IReadOnlyList<CorpusImporter> All =>
    [
        new CrossPuzzleImporter(),
        new OpenSudokuImporter(),
        new MagicTourImporter(),
        new PlayersForumImporter(),
    ];

    /// <summary>The importers run when none is named.</summary>
    public static IReadOnlyList<CorpusImporter> Default =>
        [.. All.Where(importer => importer.Id != "playersforum")];

    /// <summary>
    /// The importer with this id.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No importer has that id.</exception>
    public static CorpusImporter Find(string id) =>
        All.FirstOrDefault(importer => string.Equals(importer.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? throw new KeyNotFoundException(
            $"Unknown corpus '{id}'. Known corpora: {string.Join(", ", All.Select(i => i.Id))}.");

    /// <summary>
    /// Seeds the catalogue and runs the given importers against the database, in order.
    /// </summary>
    public static async Task<IReadOnlyList<ImportReport>> ImportAsync(
        PuzzleDbContext context,
        IEnumerable<CorpusImporter> importers,
        int limit = -1,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        // a puzzle needs a type, and a type needs a geometry, so the catalogue goes in first
        await Seed.CatalogueSeed.ApplyAsync(context, cancellationToken);

        var reports = new List<ImportReport>();

        foreach (var importer in importers)
        {
            progress?.Report($"{importer.Id}: reading");

            var report = await importer.ImportAsync(
                context,
                limit,
                CorpusImporter.DefaultBatchSize,
                progress is null ? null : new Progress<int>(read => progress.Report($"{importer.Id}: {read} read")),
                cancellationToken);

            reports.Add(report);
        }

        return reports;
    }

    #endregion
}
