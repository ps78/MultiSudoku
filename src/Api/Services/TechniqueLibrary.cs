using System.Text.Json;

namespace SudokuLib.Api.Services;

/// <summary>
/// Serves the technique catalogue, the worked examples that go with it, and the practice boards.
///
/// <para>
/// The examples are generated offline by <c>multisudoku mine-examples</c> and committed, because
/// finding them means walking two corpora and verifying every hit — minutes of work that has no
/// business happening in a request. Only the examples come from the file: a technique's level,
/// score and prose are joined in from the live catalogue at read time, so a re-rated technique can
/// never show a stale level. The file's <see cref="TechniqueExampleFileDto.CatalogueHash"/> says
/// whether the examples themselves are still in step; a test reads it, and the API serves them
/// either way rather than going blank on a repository that has not been re-mined yet.
/// </para>
/// <para>
/// A missing file is a normal state, following <see cref="PuzzleLibrary"/>: the techniques are
/// still listed, with no examples.
/// </para>
/// <para>
/// The practice boards come from the same run and are the other half of the bargain: an example is
/// shown with its answer, a practice board is served without one. The pattern, what it proves and
/// the solution stay here, and a move is judged by <see cref="Check"/> — a lookup, nothing solved —
/// so the answer reaches a player's browser only once they have found it or asked for it.
/// </para>
/// </summary>
public class TechniqueLibrary
{
    #region Fields

    private const string Folder = "techniques";
    private const string FileName = "examples.json";

    private static readonly JsonSerializerOptions _json = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// The roles that make up a pattern's shape, as opposed to why it works or what it proves — the
    /// same split as the first stage of an explanation, so a hint shows what that step would.
    /// </summary>
    private static readonly HashSet<string> _shapeRoles =
        ["Pattern", "SetA", "SetB", "Pivot", "Pincer", "Placed"];

    private readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<TechniqueExampleDto>>> _examples;
    private readonly Lazy<string?> _hash;
    private readonly Lazy<IReadOnlyDictionary<string, TechniquePracticeFileDto>> _practice;

    #endregion
    #region Constructors

    public TechniqueLibrary()
    {
        var file = new Lazy<TechniqueExampleFileDto?>(Load);
        _hash = new Lazy<string?>(() => file.Value?.CatalogueHash);
        _examples = new Lazy<IReadOnlyDictionary<string, IReadOnlyList<TechniqueExampleDto>>>(
            () => file.Value?.Techniques.ToDictionary(t => t.Slug, t => t.Examples)
                  ?? new Dictionary<string, IReadOnlyList<TechniqueExampleDto>>());
        _practice = new Lazy<IReadOnlyDictionary<string, TechniquePracticeFileDto>>(LoadPractice);
    }

    #endregion
    #region Public properties and methods

    /// <summary>Path the examples are read from, whether or not it exists.</summary>
    public static string Path => ResourceLocator.Combine(Folder, FileName);

    /// <summary>The folder beside the examples that holds one practice file per technique.</summary>
    public const string PracticeFolder = "practice";

    /// <summary>Folder the practice boards are read from, whether or not it exists.</summary>
    public static string PracticePath => ResourceLocator.Combine(Folder, PracticeFolder);

    /// <summary>
    /// The catalogue hash the examples were generated against, or null when there is no file.
    /// Compare with <see cref="TechniqueMapper.CatalogueHash"/> to find out whether they are stale.
    /// </summary>
    public string? GeneratedAgainst => _hash.Value;

    /// <summary>The catalogue hash each practice file was generated against, by slug.</summary>
    public IReadOnlyDictionary<string, string> PracticeGeneratedAgainst =>
        _practice.Value.ToDictionary(p => p.Key, p => p.Value.CatalogueHash);

    /// <summary>
    /// Every technique, easiest first — the order the solver tries them in.
    /// </summary>
    public IReadOnlyList<TechniqueDto> GetTechniques() =>
        [.. StrategyFactory.Create().Select(s =>
            TechniqueMapper.ToDto(s, ExamplesFor(s).Count, PracticeFor(s).Count))];

    /// <summary>
    /// One technique with its worked examples.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No technique has that slug.</exception>
    public TechniqueDetailDto GetTechnique(string slug)
    {
        var strategy = Find(slug);

        var examples = ExamplesFor(strategy);
        return new TechniqueDetailDto(
            TechniqueMapper.ToDto(strategy, examples.Count, PracticeFor(strategy).Count), examples);
    }

    /// <summary>The stored examples for a technique, empty when there are none.</summary>
    public IReadOnlyList<TechniqueExampleDto> ExamplesFor(ISolverStrategy strategy) =>
        _examples.Value.TryGetValue(TechniqueCatalogue.SlugOf(strategy), out var examples)
            ? examples
            : [];

    /// <summary>The stored practice positions for a technique, answers included.</summary>
    public IReadOnlyList<PracticePositionDto> PracticeFor(ISolverStrategy strategy) =>
        _practice.Value.TryGetValue(TechniqueCatalogue.SlugOf(strategy), out var file)
            ? file.Positions
            : [];

    /// <summary>
    /// A technique and its practice boards, with nothing on them that gives the answer away.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No technique has that slug.</exception>
    public PracticeSetDto GetPractice(string slug)
    {
        var strategy = Find(slug);
        var positions = PracticeFor(strategy);

        return new PracticeSetDto(
            TechniqueMapper.ToDto(strategy, ExamplesFor(strategy).Count, positions.Count),
            [.. positions.Select(p => new PracticeBoardDto(
                Id: p.Id,
                GeometryId: p.GeometryId,
                Values: p.Values,
                Cells: p.Cells,
                Places: strategy.Type == StrategyType.Cell))]);
    }

    /// <summary>
    /// Judges one move on a practice board.
    ///
    /// <para>
    /// The tests run in the order of what a player most needs to hear. A move that contradicts the
    /// solution is <c>Wrong</c> whatever else is true of it; a move the technique makes here is
    /// <c>Spotted</c>, and carries the pattern that makes it; anything else is <c>NotThis</c> —
    /// which includes a true elimination some other technique would make, because the board was
    /// served to practise this one.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such technique or board.</exception>
    /// <exception cref="ArgumentException">The move names a cell that is not empty on the board, or
    /// a kind of move there is not.</exception>
    public PracticeVerdictDto Check(string slug, string id, PracticeMoveDto move)
    {
        var position = FindPosition(slug, id);

        if (move.CellId < 0 || move.CellId >= position.Values.Length ||
            position.Values[move.CellId] != PuzzleMapper.BlankChar)
            throw new ArgumentException($"Cell {move.CellId} is not an empty cell on this board.");

        if (move.Symbol is not { Length: 1 })
            throw new ArgumentException($"'{move.Symbol}' is not one symbol.");

        bool isAnswer = position.Solution[move.CellId] == move.Symbol[0];

        IReadOnlyList<TechniqueFiringDto> making;
        switch (move.Kind)
        {
            case "eliminate":
                if (isAnswer)
                    return new PracticeVerdictDto("Wrong", []);

                making = [.. position.Firings.Where(f => Contains(f.Eliminations, move.CellId, move.Symbol))];
                break;

            case "place":
                if (!isAnswer)
                    return new PracticeVerdictDto("Wrong", []);

                making = [.. position.Firings.Where(f => Contains(f.Placements, move.CellId, move.Symbol))];
                break;

            default:
                throw new ArgumentException($"A move is 'eliminate' or 'place', not '{move.Kind}'.");
        }

        return making.Count > 0
            ? new PracticeVerdictDto("Spotted", making)
            : new PracticeVerdictDto("NotThis", []);
    }

    /// <summary>
    /// Help short of the answer: the digits and the cells of one of the patterns on the board,
    /// without the houses, the links or anything it proves.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such technique or board.</exception>
    public PracticeHintDto Hint(string slug, string id)
    {
        var annotations = FindPosition(slug, id).Firings[0].Annotations;

        var cells = annotations.Cells.Where(n => _shapeRoles.Contains(n.Role)).ToList();
        var candidates = annotations.Candidates.Where(n => _shapeRoles.Contains(n.Role)).ToList();

        return new PracticeHintDto(
            Symbols: [.. candidates.Select(n => n.Symbol).Distinct().Order(StringComparer.Ordinal)],
            Shape: new AnnotationSetDto(cells, candidates, [], []));
    }

    /// <summary>Every place the technique applies on a board: the answer, for "show me".</summary>
    /// <exception cref="KeyNotFoundException">No such technique or board.</exception>
    public IReadOnlyList<TechniqueFiringDto> Answer(string slug, string id)
        => FindPosition(slug, id).Firings;

    #endregion
    #region Private and protected members

    /// <exception cref="KeyNotFoundException">No technique has that slug.</exception>
    private static ISolverStrategy Find(string slug)
        => StrategyFactory.Create().FirstOrDefault(s => TechniqueCatalogue.SlugOf(s) == slug)
           ?? throw new KeyNotFoundException($"No technique '{slug}'.");

    /// <exception cref="KeyNotFoundException">No such technique or board.</exception>
    private PracticePositionDto FindPosition(string slug, string id)
        => PracticeFor(Find(slug)).FirstOrDefault(p => p.Id == id)
           ?? throw new KeyNotFoundException($"No practice board '{id}' for '{slug}'.");

    private static bool Contains(IReadOnlyList<CellChangeDto> changes, int cellId, string symbol)
        => changes.Any(c => c.CellId == cellId && c.Symbols.Contains(symbol));

    private static TechniqueExampleFileDto? Load()
    {
        try
        {
            if (!ResourceLocator.Exists || !File.Exists(Path))
                return null;

            return JsonSerializer.Deserialize<TechniqueExampleFileDto>(File.ReadAllText(Path), _json);
        }
        catch (Exception ex) when (ex is IOException or DirectoryNotFoundException or JsonException)
        {
            // an unreadable file is the same situation as a missing one: the pages lose their
            // examples and keep their prose, rather than the whole endpoint failing
            return null;
        }
    }

    /// <summary>
    /// Every practice file there is, by slug. A missing folder, or a file that will not read, is a
    /// technique with no boards rather than a failure — the same tolerance as the examples.
    /// </summary>
    private static IReadOnlyDictionary<string, TechniquePracticeFileDto> LoadPractice()
    {
        var files = new Dictionary<string, TechniquePracticeFileDto>(StringComparer.Ordinal);

        if (!ResourceLocator.Exists || !Directory.Exists(PracticePath))
            return files;

        foreach (string path in Directory.EnumerateFiles(PracticePath, "*.json"))
        {
            try
            {
                var file = JsonSerializer.Deserialize<TechniquePracticeFileDto>(File.ReadAllText(path), _json);
                if (file is not null)
                    files[file.Slug] = file;
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                // one unreadable file costs one technique its boards, not every technique theirs
            }
        }

        return files;
    }

    #endregion
}
