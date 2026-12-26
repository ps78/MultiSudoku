namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// https://www.ahr-sudoku.de/solving.php/technic/Unique%20Rectangle%20Type%202
/// </summary>
public class UniqueRectangleType2Strategy() :
     StrategyBase("Unique rectangle type 2", StrategyType.PencilMark,
                  SolverStrategyLevel.Advanced, 102, true, true)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
        {

        // Get all naked pairs of rows and columns
        var nakedPairs = new Dictionary<PartitionType, CellSymbolPair[]>() 
        {
            { PartitionType.Row, subSudoku.Rows.SelectMany(p => p.GetNakedPairs()).ToArray() },
            { PartitionType.Column, subSudoku.Cols.SelectMany(p => p.GetNakedPairs()).ToArray() }
        };
        
        // extend the dictionary to add for each naked pair the 2 row/column partitions that are 
        // perpendicular to the common column/row of the pair and go through the cells
        var pairs = nakedPairs.Select(p => 
            (p.Key, p.Value.Select(cellPair =>
                    (cellPair, partPair: new PartitionPair(
                        part1: cellPair.Cell1.Partition(p.Key.Perpendicular(), subSudoku),
                        part2: cellPair.Cell2.Partition(p.Key.Perpendicular(), subSudoku))))))
            .ToDictionary();

            // foreach naked pair try to form a rectangle with another cell pair that contains the
            // same two candidates plus one more symbol identical in both cells
            foreach (var partitionType in pairs.Keys)
            {
                foreach (var pair in pairs[partitionType])
                {
                    foreach (var part in subSudoku.GetPartitions(partitionType))
                    {
                        // find the 2 other cells of the rectangle: iCell1, iCell2
                        // these must contain also the 2 symbols of the original naked pair
                        // plus one more identical symbol
                        var iCell1 = part.Intersect(pair.partPair.Part1).First();
                        var iCell2 = part.Intersect(pair.partPair.Part2).First();
                        // swapping the two symbols along the diagonals must leave every
                        // partition unchanged, otherwise the pattern is not deadly and the
                        // uniqueness argument does not hold
                        if (iCell1.PencilMarks.CountSet == 3 &&
                            iCell1.PencilMarks[pair.cellPair.Symbol1] &&
                            iCell1.PencilMarks[pair.cellPair.Symbol2] &&
                            iCell1.PencilMarks.ContentEquals(iCell2.PencilMarks) &&
                            DeadlyPattern.IsDeadly(pair.cellPair.Cell1, iCell2,
                                                   pair.cellPair.Cell2, iCell1))
                        {
                            // the extra candidate is the 3rd symbol in iCell1/iCell2
                            var extra = iCell1.PencilMarks.GetMarksSet().Except(pair.cellPair.Symbols).First();

                            // find all shared partitions of iCell1 and iCell2:
                            // the extra symbol can be cleared there, but not in iCell1/iCell2
                            var commonParts = iCell1.Partitions.Intersect(iCell2.Partitions).ToArray();

                            var targetCells = commonParts
                                                .SelectMany(p => p.Except([iCell1, iCell2]))
                                                .Where(c => c[extra])
                                                .ToArray();
                            if (targetCells.Length > 0)
                            {
                                int mark = updated.Count;

                                foreach (var cell in targetCells)
                                {
                                    cell.PencilMarks[extra] = false;
                                    updated.Add((cell, [extra]));
                                }

                                Report(new PatternInstance(this)
                                {
                                    Cells =
                                    [
                                        new(pair.cellPair.Cell1, EvidenceRole.Pattern, "floor"),
                                        new(pair.cellPair.Cell2, EvidenceRole.Pattern, "floor"),
                                        new(iCell1, EvidenceRole.SetB, "roof"),
                                        new(iCell2, EvidenceRole.SetB, "roof"),
                                    ],
                                    Candidates =
                                    [
                                        .. new[] { pair.cellPair.Cell1, pair.cellPair.Cell2, iCell1, iCell2 }
                                            .SelectMany(c => pair.cellPair.Symbols.Select(s =>
                                                new CandidateNote(c, s, EvidenceRole.Pattern))),
                                        new(iCell1, extra, EvidenceRole.Extra),
                                        new(iCell2, extra, EvidenceRole.Extra),
                                    ],
                                    Partitions = [.. commonParts.Select(p =>
                                        new PartitionNote(p, EvidenceRole.Witness, "sees both roof cells"))],
                                    Eliminations = [.. updated.Skip(mark)],
                                    Note = $"One of the two roof cells must be {extra.Value}, or all four "
                                         + $"corners hold nothing but {pair.cellPair.Symbol1.Value} and "
                                         + $"{pair.cellPair.Symbol2.Value} and the puzzle has two solutions.",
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
