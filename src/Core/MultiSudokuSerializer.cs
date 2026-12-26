using System.Text;

namespace SudokuLib;

/// <summary>
/// Serializes a 5-cross MultiSudoku to/from a string
/// </summary>
public class MultiSudokuStringSerializer : IMultiSudokuSerializer
{
    public string Serialize(MultiSudoku sudoku)
    {
        var sb = new StringBuilder(sudoku.Cells.Count);

        foreach (var cell in sudoku.Cells)
            sb.Append(cell.Value.Value);

        return sb.ToString();
    }

    public MultiSudoku Deserialize(MultiSudokuProxy proxy, string data)
    {
        if (data.Length != proxy.AllCells.Count())
            throw new ArgumentException("Invalid data length");

        MultiSudoku sudoku = new(proxy, new SymbolSet(proxy.Size), "");

        for (int cellIdx = 0; cellIdx < sudoku.Cells.Count; cellIdx++)
        {
            var symbol = sudoku.Symbols[data[cellIdx]];
            if (!symbol.IsNone)
                sudoku.Cells[cellIdx].Value = symbol;
        }

        return sudoku;
    }
}
