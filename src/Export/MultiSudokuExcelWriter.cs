using ClosedXML.Excel;
using DocumentFormat.OpenXml.Drawing.Diagrams;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SudokuLib;

public class MultiSudokuExcelWriter
{
    /// <summary>
    /// Worksheet cell that the 0-based topology origin maps onto: row 3 leaves two rows for the
    /// title, column 2 leaves a margin on the left.
    /// </summary>
    private static readonly RowCol _gridOffset = new(3, 2);

    public MultiSudokuExcelWriter() { }

    private IXLWorksheet CreateWorksheet(XLWorkbook workbook, Dictionary<int, RowCol> topology, string worksheetName, string title)
    {
        var worksheet = workbook.Worksheets.Add(worksheetName);

        worksheet.Rows().Height = 24;
        worksheet.Columns().Width = 3.6;
        worksheet.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        worksheet.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        worksheet.ShowGridLines = false;
        worksheet.Style.Font.FontName = "Calibri";
        worksheet.Style.Font.FontSize = 12;
        worksheet.PageSetup.Margins.Top = 0.6;
        worksheet.PageSetup.Margins.Bottom = 0.6;
        worksheet.PageSetup.Margins.Left = 0.2;
        worksheet.PageSetup.Margins.Right = 0.2;

        // set header. Topology columns are 0-based, worksheet columns are 1-based and the grid
        // starts at _gridOffset, hence the +1 on top of the offset
        worksheet.Range(1, 1, 1, topology.Select(x => x.Value.Col).Max() + _gridOffset.Col + 1).Merge();
        worksheet.Cell(1, 1).Value = title;

        return worksheet;
    }

    private void WriteSudokuToWorksheet(IXLWorksheet worksheet, MultiSudoku sudoku, Dictionary<int, RowCol> topology)
    {
        foreach (var cell in sudoku.Cells)
        {
            var (row, col) = _gridOffset + topology[cell.Id];
            worksheet.Cell(row, col).Value = cell.Value.ToString();
        }

        foreach (var block in sudoku.Partitions.Where(p => p.Type == PartitionType.Block))
        {
            // derive the block's bounds from its cells rather than assuming the first one
            // enumerated is the top-left corner
            var positions = block.Select(c => topology[c.Id]).ToArray();
            RowCol TlCell = _gridOffset + new RowCol(positions.Min(p => p.Row), positions.Min(p => p.Col));
            RowCol BrCell = _gridOffset + new RowCol(positions.Max(p => p.Row), positions.Max(p => p.Col));
            var blockCells = worksheet.Range(worksheet.Cell(TlCell.Row, TlCell.Col),
                                             worksheet.Cell(BrCell.Row, BrCell.Col));
            blockCells.Style.Border.SetOutsideBorder(XLBorderStyleValues.Thick);
            blockCells.Style.Border.SetInsideBorder(XLBorderStyleValues.Thin);
        }
    }

    public void ToExcel(MultiSudoku sudoku, string filename, MultiSudoku? solution = null)
    {
        var topology = GetTopology(sudoku);

        using (var workbook = new XLWorkbook())
        {
            var wSudoku = CreateWorksheet(workbook, topology, "Sudoku", sudoku.Name);
            WriteSudokuToWorksheet(wSudoku, sudoku, topology);
            if (solution != null)
            {
                var wSolution = CreateWorksheet(workbook, topology, "Solution", sudoku.Name);
                WriteSudokuToWorksheet(wSolution, solution, topology);
            }
            workbook.SaveAs(filename);
        }
    }

    /// <summary>
    /// The position of every cell, keyed by cell id. The layout comes from the puzzle's proxy,
    /// which is built by <see cref="ProxyBuilder"/> and therefore knows the geometry; this class
    /// only consumes it.
    /// </summary>
    protected Dictionary<int, RowCol> GetTopology(MultiSudoku sudoku) => sudoku.Proxy.TopologyById();
}
