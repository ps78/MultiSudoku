using System.Security.Cryptography;
using System.Text;

namespace SudokuLib.Api.Services;

/// <summary>
/// Turns a technique and the evidence it reported into the flat contracts a renderer can draw.
/// </summary>
public static class TechniqueMapper
{
    #region Public properties and methods

    /// <summary>
    /// Describes a technique. <paramref name="exampleCount"/> comes from the example file, which
    /// this mapper does not read.
    /// </summary>
    public static TechniqueDto ToDto(ISolverStrategy strategy, int exampleCount, int practiceCount = 0)
    {
        var info = TechniqueCatalogue.For(strategy);

        return new TechniqueDto(
            Slug: info.Slug,
            Name: strategy.Name,
            Level: strategy.Level.ToString(),
            Priority: strategy.Priority,
            Type: strategy.Type.ToString(),
            RequiresUniqueSolution: strategy.RequiresUniqueSolution,
            Summary: info.Summary,
            Description: info.Description,
            ReferenceUrl: info.ReferenceUrl,
            ExampleCount: exampleCount,
            PracticeCount: practiceCount);
    }

    /// <summary>
    /// The premise of one firing, flattened.
    /// </summary>
    public static AnnotationSetDto ToDto(PatternInstance instance) => new(
        Cells: [.. instance.Cells.Select(n =>
            new CellAnnotationDto(n.Cell.Id, n.Role.ToString(), n.Note))],
        Candidates: [.. instance.Candidates.Select(n =>
            new CandidateAnnotationDto(n.Cell.Id, n.Symbol.ToString(), n.Role.ToString(), n.Note))],
        Partitions: [.. instance.Partitions.Select(n => new PartitionAnnotationDto(
            PartitionId: n.Partition.Id,
            Name: n.Partition.Name,
            Type: n.Partition.Type.ToString(),
            // the cell ids travel so a renderer can outline the house without knowing the geometry
            CellIds: [.. n.Partition.Select(c => c.Id).Order()],
            Role: n.Role.ToString(),
            Note: n.Note))],
        Links: [.. instance.Links.Select(l => new LinkDto(
            l.From.Cell.Id, l.From.Symbol.ToString(),
            l.To.Cell.Id, l.To.Symbol.ToString(),
            l.Kind.ToString()))]);

    /// <summary>
    /// One pattern instance as a firing: the premise and what it proves, together.
    /// </summary>
    public static TechniqueFiringDto ToFiring(PatternInstance instance) => new(
        Annotations: ToDto(instance),
        Eliminations: ToChanges(instance.Eliminations),
        Placements: ToChanges(instance.Placements),
        Note: instance.Note);

    /// <summary>
    /// The changes one firing made, as cell/symbol groups.
    /// </summary>
    public static IReadOnlyList<CellChangeDto> ToChanges(IEnumerable<CellSymbolGroup> groups) =>
        [.. groups.Select(g => new CellChangeDto(
            g.Cell.Id, g.Cell.Name, [.. g.Symbols.Select(s => s.ToString())]))];

    /// <inheritdoc cref="ToChanges(IEnumerable{CellSymbolGroup})"/>
    public static IReadOnlyList<CellChangeDto> ToChanges(IEnumerable<CellSymbol> placements) =>
        [.. placements.Select(p => new CellChangeDto(
            p.Cell.Id, p.Cell.Name, [p.Symbol.ToString()]))];

    /// <summary>
    /// Per-cell candidates for a snapshot, so a position past the singles can be rebuilt.
    /// <para>
    /// Only the cells that have candidates are listed. A filled cell is already in the value
    /// string, and on a mid-solve position that is more than half of them — the file is a checked-in
    /// asset and worth keeping small.
    /// </para>
    /// </summary>
    public static IReadOnlyList<CellStateDto> ToCellDtos(PositionSnapshot snapshot) =>
        [.. snapshot.Candidates
            .Select((candidates, id) => (id, candidates))
            .Where(entry => entry.candidates.Length > 0)
            .Select(entry => new CellStateDto(
                Id: entry.id,
                Value: null,
                // an example is a mid-solve position, so nothing in it is a clue in any useful sense
                Given: false,
                Candidates: [.. entry.candidates.Select(c => c.ToString())]))];

    /// <summary>
    /// A fingerprint of the catalogue's classification — every technique's slug, name, level and
    /// score.
    /// <para>
    /// Stored with the generated examples so that re-rating a technique makes the file visibly
    /// stale instead of silently wrong: the examples were chosen on the basis that nothing cheaper
    /// applied, and moving a score changes what "cheaper" means.
    /// </para>
    /// </summary>
    public static string CatalogueHash()
    {
        var text = string.Join('\n', StrategyFactory.Create()
            .Select(s => $"{TechniqueCatalogue.SlugOf(s)}|{s.Name}|{s.Level}|{s.Priority}"));

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }

    #endregion
}
