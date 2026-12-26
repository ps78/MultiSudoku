namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// Given two crossing partitions (a row and a column) where one specific candidate
/// on these crossing partitions only occurs withing a single block partition but 
/// not at the intersection, plus a exactly once on the row and column outside
/// of the block.
/// In this situation, the candidate at the intersection of the row/column 
/// through the cells of the 'outside block' candidates can be cleared
/// https://www.ahr-sudoku.de/solving.php/technic/Long%20String%20Kite
/// </summary>
public class LongStringKiteStrategy() : 
    StrategyBase("Long string kite", StrategyType.PencilMark, SolverStrategyLevel.Advanced, 155, 
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        // Each row is asked about once for every cell in it, so its groups are kept for the pass:
        // the board does not change until the elimination that ends it.
        var rowGroups = new Dictionary<Partition, SingleSymbolCellGroup[]>();

        foreach (Sudoku subSudoku in sudoku)
            // for all intersection-cells (i.e. all cells)
            foreach (var iCell in subSudoku.Cells)
            {
                // get the cell-groups in every row where a candidate appears at least twice
                var row = iCell.Row(subSudoku);
                if (!rowGroups.TryGetValue(row, out var groups))
                    rowGroups[row] = groups = row.GetCellsBySymbol(minCellCount: 2);

                foreach (var rowGroup in groups)
                {
                    // the candidate must not be present at the intersection cell
                    if (!iCell.PencilMarks[rowGroup.Symbol])
                    {
                        // get all candidates of the corresponding column that appear at least twice
                        var colCells = iCell.Col(subSudoku).Where(c => c.PencilMarks[rowGroup.Symbol]).ToArray();
                        if (colCells.Length >= 2)
                        {
                            // of all the n candidate cells in the column and row, n-2 must be in the same
                            // block and the remaining two must be outside to block on the corresponding
                            // row and column (one on each)
                            var allCells = rowGroup.Cells.Union(colCells).ToArray();
                            var outSideRowCell = allCells.Where(c => c.Block(subSudoku) != iCell.Block(subSudoku) && 
                                                                     c.Row(subSudoku) == iCell.Row(subSudoku)).ToArray();
                            var outSideColCell = allCells.Where(c => c.Block(subSudoku) != iCell.Block(subSudoku) && 
                                                                     c.Col(subSudoku) == iCell.Col(subSudoku)).ToArray();
                            if (outSideColCell.Length == 1 && outSideRowCell.Length == 1)
                            {
                                // we can now clear the candidate the intersection of the perpendicular row/col
                                var targetCell = outSideColCell[0].Row(subSudoku)
                                                    .Intersect(outSideRowCell[0].Col(subSudoku)).First();
                                if (targetCell.PencilMarks[rowGroup.Symbol])
                                {
                                    int mark = updated.Count;
                                    targetCell.PencilMarks.Clear(rowGroup.Symbol);
                                    updated.Add((targetCell, [rowGroup.Symbol]));

                                    var symbol = rowGroup.Symbol;
                                    var inBlock = allCells
                                        .Except(outSideRowCell)
                                        .Except(outSideColCell)
                                        .ToArray();

                                    Report(new PatternInstance(this)
                                    {
                                        Cells =
                                        [
                                            new(iCell, EvidenceRole.Pivot, "the crossing cell"),
                                            .. inBlock.Select(c => new CellNote(c, EvidenceRole.Pattern,
                                                   "confined to the block")),
                                            new(outSideRowCell[0], EvidenceRole.Pincer, "outside, on the row"),
                                            new(outSideColCell[0], EvidenceRole.Pincer, "outside, on the column"),
                                        ],
                                        Candidates =
                                        [
                                            .. inBlock.Select(c => new CandidateNote(c, symbol,
                                                   EvidenceRole.Pattern)),
                                            new(outSideRowCell[0], symbol, EvidenceRole.SetA),
                                            new(outSideColCell[0], symbol, EvidenceRole.SetB),
                                        ],
                                        Partitions =
                                        [
                                            new(iCell.Row(subSudoku), EvidenceRole.SetA),
                                            new(iCell.Col(subSudoku), EvidenceRole.SetB),
                                            new(iCell.Block(subSudoku), EvidenceRole.Witness,
                                                "holds the rest of the candidates"),
                                        ],
                                        Eliminations = [.. updated.Skip(mark)],
                                        Note = $"The block's {symbol.Value} lies on "
                                             + $"{iCell.Row(subSudoku).Name} or {iCell.Col(subSudoku).Name}, "
                                             + $"so one of the two outside candidates is ruled out.",
                                    });
                                    return;
                                }
                            }
                        }
                    }
                }
            }
    }
}
