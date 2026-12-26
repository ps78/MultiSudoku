namespace SudokuLib.Strategies.Beginner;

/// <summary>
/// A symbol with only one place left in a block, found by scanning the rows and columns that
/// cross it. The hidden single a player finds without writing anything down.
/// <para>
/// This is <see cref="HiddenSingleStrategy"/> restricted to blocks, and it exists as a technique
/// of its own because that restriction is the difference between a deduction a beginner can see
/// and one they cannot. The blocking lines run visibly through the block, so the whole argument
/// is one look; the same deduction along a row has its blockers scattered over nine columns and
/// three blocks, and checking it means visiting each empty cell in turn. Measured over the four
/// bundled OpenSudoku collections, this alone finishes 95 of the hundred easy puzzles and 46 of
/// the hundred medium ones, where the unrestricted hidden single finishes 100 and 91.
/// </para>
/// <para>
/// Scored above <see cref="FullHouseStrategy"/> on purpose. A block with one empty cell is also a
/// hidden single in that block, so at a cheaper score this would fire first and take the credit
/// for every full house in a block — and a player who saw "that block has one cell left" did not
/// cross-hatch anything.
/// </para>
/// https://www.ahr-sudoku.de/solving.php/technic/Hidden%20Single
/// </summary>
public class CrossHatchingStrategy() :
    StrategyBase("Cross-hatching", StrategyType.Cell, SolverStrategyLevel.Beginner, 5,
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (var part in sudoku.Partitions.Where(p => p.Type == PartitionType.Block))
            if (part.TryGetFirstHiddenSingle(out var single))
            {
                var (cell, symbol) = single;

                cell.Value = symbol;
                updated.Add(new CellSymbolGroup(cell, []));

                Report(new PatternInstance(this)
                {
                    Cells = [new(cell, EvidenceRole.Placed)],
                    Candidates = [new(cell, symbol, EvidenceRole.Placed)],
                    Partitions = [new(part, EvidenceRole.Witness, "the only place left for the symbol")],
                    Placements = [single],
                    Note = $"{symbol.Value} is blocked out of every other cell of {part.Name}.",
                });
                return;
            }
    }
}
