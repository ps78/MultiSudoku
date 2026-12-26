using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SudokuLib;

/// <summary>
/// The state of a partition or a whole Sudoku
/// </summary>
public enum SolutionState : int
{
    /// <summary>
    /// Unspecified state
    /// </summary>
    Unkown,

    /// <summary>
    /// At least one cell is not set and those that are set are consistent
    /// (no double values)
    /// </summary>
    Open,

    /// <summary>
    /// All cells are set and valid
    /// </summary>
    Solved,

    /// <summary>
    /// Some inconsistency exists (e.g. a value is set twice)
    /// </summary>
    Invalid
}

[Flags]
public enum PartitionType
{
    None = 0,
    Row = 1,
    Column = 2,
    RowColumn = 3,
    Block = 4
}

[Flags]
public enum InvalidationFlags
{
    None = 0,
    State = 1,
    PencilMarks = 2,
    All = 3
}