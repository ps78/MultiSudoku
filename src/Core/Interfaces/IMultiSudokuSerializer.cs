namespace SudokuLib.Interfaces;

/// <summary>
/// Reads / Writes a MultiSudoku
/// </summary>
public interface IMultiSudokuSerializer
{
    string Serialize(MultiSudoku sudoku);

    MultiSudoku Deserialize(MultiSudokuProxy proxy, string data);
}
