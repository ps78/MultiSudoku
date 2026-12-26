namespace SudokuLib.Api.Contracts;

/// <summary>
/// A solving technique together with how it is explained.
/// </summary>
/// <param name="Slug">Stable url-safe id. What a technique page is addressed by.</param>
/// <param name="Summary">One sentence, for a list.</param>
/// <param name="Description">The argument in prose, several paragraphs, blank-line separated.</param>
/// <param name="ReferenceUrl">Where the technique is written up elsewhere.</param>
/// <param name="ExampleCount">How many worked examples ship for it.</param>
/// <param name="PracticeCount">How many practice boards ship for it.</param>
public record TechniqueDto(
    string Slug,
    string Name,
    string Level,
    int Priority,
    string Type,
    bool RequiresUniqueSolution,
    string Summary,
    string Description,
    string? ReferenceUrl,
    int ExampleCount,
    int PracticeCount = 0);

/// <summary>
/// A technique and its worked examples.
/// </summary>
public record TechniqueDetailDto(TechniqueDto Technique, IReadOnlyList<TechniqueExampleDto> Examples);

/// <summary>
/// One worked example: a position, the pattern found in it, and what that pattern proves.
/// </summary>
/// <param name="Minimality">How strong the claim "nothing easier applies here" is for this
/// position. <c>Minimal</c>: no technique with a lower score fires anywhere on the board.
/// <c>Focused</c>: cheaper techniques fire elsewhere, but none of them makes any of these
/// eliminations. <c>Illustrative</c>: a cheaper technique reaches these cells too, and
/// <paramref name="AlsoFires"/> names it.</param>
/// <param name="AlsoFires">Cheaper techniques that also fire in this position. Empty when the
/// example is <c>Minimal</c>.</param>
/// <param name="Values">One character per cell in cell-id order, <c>0</c> for empty.</param>
/// <param name="Cells">Per-cell candidates. A position past the singles cannot be rebuilt from
/// <paramref name="Values"/> alone, so the marks travel with it.</param>
public record TechniqueExampleDto(
    string Id,
    string GeometryId,
    string Minimality,
    IReadOnlyList<string> AlsoFires,
    string Values,
    IReadOnlyList<CellStateDto> Cells,
    AnnotationSetDto Annotations,
    IReadOnlyList<CellChangeDto> Eliminations,
    IReadOnlyList<CellChangeDto> Placements,
    ExampleSourceDto Source,
    string? Note);

/// <summary>
/// The premise, split by what it is attached to. The conclusion is not in here: it is the
/// example's eliminations and placements.
/// </summary>
public record AnnotationSetDto(
    IReadOnlyList<CellAnnotationDto> Cells,
    IReadOnlyList<CandidateAnnotationDto> Candidates,
    IReadOnlyList<PartitionAnnotationDto> Partitions,
    IReadOnlyList<LinkDto> Links);

/// <param name="Role">One of the shared evidence roles: <c>Pattern</c>, <c>SetA</c>, <c>SetB</c>,
/// <c>Pivot</c>, <c>Pincer</c>, <c>Fin</c>, <c>Extra</c>, <c>Target</c>, <c>Placed</c>,
/// <c>Witness</c>. The same vocabulary across every technique, so one legend serves all of them.</param>
public record CellAnnotationDto(int CellId, string Role, string? Note);

/// <inheritdoc cref="CellAnnotationDto"/>
public record CandidateAnnotationDto(int CellId, string Symbol, string Role, string? Note);

/// <summary>
/// A row, column or block that plays a part — usually as an absence claim.
/// </summary>
/// <param name="CellIds">The partition's cells, so a renderer can outline it without needing to
/// know anything about the geometry.</param>
public record PartitionAnnotationDto(
    int PartitionId,
    string Name,
    string Type,
    IReadOnlyList<int> CellIds,
    string Role,
    string? Note);

/// <param name="Kind"><c>Strong</c> (exactly one of the two is true) or <c>Weak</c> (at most one).</param>
public record LinkDto(int FromCellId, string FromSymbol, int ToCellId, string ToSymbol, string Kind);

/// <summary>
/// Where an example came from.
/// </summary>
/// <param name="Kind"><c>mined</c> for a position found in a bundled corpus, <c>handmade</c> for
/// one constructed by hand because no corpus contains the frame.</param>
public record ExampleSourceDto(string Kind, string? Collection, string? Puzzle, int? Step);

/// <summary>
/// The generated example file.
/// </summary>
/// <param name="CatalogueHash">Hash over every technique's slug, name, level and score. When it
/// stops matching the live catalogue the examples are stale and
/// <c>multisudoku mine-examples</c> needs re-running; a test says so rather than the API quietly
/// serving out-of-date pages.</param>
public record TechniqueExampleFileDto(
    int Version,
    string GeneratedUtc,
    string CatalogueHash,
    IReadOnlyList<TechniqueExamplesDto> Techniques);

/// <summary>
/// The examples for one technique, as stored. The technique's own metadata is not stored with
/// them — it is joined in from the live catalogue at read time, so a re-rated technique never
/// shows a stale level or score.
/// </summary>
public record TechniqueExamplesDto(string Slug, IReadOnlyList<TechniqueExampleDto> Examples);

/// <summary>
/// One place a technique applies on a practice board, and what it proves there.
/// </summary>
/// <param name="Annotations">The premise — which cells, candidates, houses and links make the
/// argument. This is where the pattern is, which is why it only leaves the host once the player
/// has found it or given up.</param>
/// <param name="Eliminations">Candidates this firing removes.</param>
/// <param name="Placements">Values this firing places.</param>
/// <param name="Note">The argument in a sentence, as the technique itself puts it.</param>
public record TechniqueFiringDto(
    AnnotationSetDto Annotations,
    IReadOnlyList<CellChangeDto> Eliminations,
    IReadOnlyList<CellChangeDto> Placements,
    string? Note);

/// <summary>
/// One practice position as it is stored: a board where the technique applies, every place it
/// applies there, and the solution the moves are judged against.
/// </summary>
/// <param name="Id">Derived from the board and its conclusions, so it survives a re-mine that
/// finds the same position again — which is what lets a player's progress outlive one.</param>
/// <param name="Minimality">The same claim as a worked example's, and the same three words.</param>
/// <param name="Solution">One character per cell. Never sent: a move that removes the cell's own
/// answer is told so, which is all of it a client needs.</param>
/// <param name="Firings">Every place the technique applies on this board, not only the one the
/// miner happened to follow. A player who finds the other X-Wing has found an X-Wing.</param>
public record PracticePositionDto(
    string Id,
    string GeometryId,
    string Minimality,
    IReadOnlyList<string> AlsoFires,
    string Values,
    IReadOnlyList<CellStateDto> Cells,
    string Solution,
    IReadOnlyList<TechniqueFiringDto> Firings,
    ExampleSourceDto Source);

/// <summary>
/// The practice positions of one technique, as the generated file holds them. One file per
/// technique, because twenty positions each for forty techniques is megabytes that a regenerated
/// single file would rewrite wholesale every run.
/// </summary>
public record TechniquePracticeFileDto(
    int Version,
    string GeneratedUtc,
    string CatalogueHash,
    string Slug,
    IReadOnlyList<PracticePositionDto> Positions);

/// <summary>
/// A practice position as a player is given it: the board and nothing about the answer.
/// </summary>
/// <param name="Cells">The candidates, which the player gets as their own pencil marks — rubbing
/// one out is the move being practised.</param>
/// <param name="Places">True when the technique places a value rather than removing candidates,
/// so the client can ask for the right kind of move.</param>
public record PracticeBoardDto(
    string Id,
    string GeometryId,
    string Values,
    IReadOnlyList<CellStateDto> Cells,
    bool Places);

/// <summary>
/// A technique and the boards to practise it on.
/// </summary>
public record PracticeSetDto(TechniqueDto Technique, IReadOnlyList<PracticeBoardDto> Boards);

/// <summary>
/// One move on a practice board.
/// </summary>
/// <param name="Kind"><c>eliminate</c> for a candidate rubbed out, <c>place</c> for a value
/// written in.</param>
public record PracticeMoveDto(int CellId, string Symbol, string Kind);

/// <summary>
/// What a move on a practice board amounted to.
/// </summary>
/// <param name="Verdict">
/// <c>Spotted</c>: the move is one the technique makes here, and <paramref name="Firings"/> holds
/// the pattern that justifies it. <c>NotThis</c>: a true move, perhaps, but not one this technique
/// makes on this board. <c>Wrong</c>: the move contradicts the solution — the candidate removed is
/// the cell's answer, or the value placed is not.
/// </param>
/// <param name="Firings">The patterns that make this move, when it was spotted; otherwise empty.</param>
public record PracticeVerdictDto(string Verdict, IReadOnlyList<TechniqueFiringDto> Firings);

/// <summary>
/// Help short of the answer: what the pattern is made of, without what it proves.
/// </summary>
/// <param name="Symbols">The candidates the pattern is about — for a single-digit technique, the
/// one digit to look at.</param>
/// <param name="Shape">The pattern's own cells and candidates, with the houses, links and
/// conclusions left out.</param>
public record PracticeHintDto(IReadOnlyList<string> Symbols, AnnotationSetDto Shape);
