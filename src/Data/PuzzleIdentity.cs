namespace SudokuLib.Data;

/// <summary>
/// Puts a puzzle into the form the store keeps, and gives it the identity that follows from its
/// content.
/// <para>
/// One implementation on purpose: both the one-at-a-time path through
/// <see cref="Repositories.IPuzzleRepository.UpsertAsync"/> and the batched path an importer takes
/// go through here, and two puzzles that differ only in which route they arrived by would otherwise
/// be able to end up with different hashes — which is deduplication failing silently.
/// </para>
/// </summary>
public static class PuzzleIdentity
{
    /// <summary>
    /// Normalises the value strings, derives the given count, numbers the constraints if they need
    /// it, and computes <see cref="Puzzle.ContentHash"/> and <see cref="Puzzle.PublicId"/>.
    /// </summary>
    public static void Apply(Puzzle puzzle)
    {
        puzzle.Givens = ValueStrings.Normalise(puzzle.Givens);
        puzzle.GivenCount = ValueStrings.CountGivens(puzzle.Givens);

        if (puzzle.Solution is { } solution)
            puzzle.Solution = ValueStrings.Normalise(solution);

        // Ordinals are part of the primary key, so they have to be distinct. A caller that set them
        // deliberately keeps them; one that left them all at zero gets list order.
        var ordinals = puzzle.Constraints.Select(c => c.Ordinal).ToList();
        if (ordinals.Count != ordinals.Distinct().Count())
        {
            for (int i = 0; i < puzzle.Constraints.Count; i++)
                puzzle.Constraints[i].Ordinal = i;
        }

        puzzle.ContentHash = PuzzleContentHash.Compute(puzzle);
        puzzle.PublicId = PuzzleContentHash.PublicIdFor(puzzle.ContentHash);
    }
}
