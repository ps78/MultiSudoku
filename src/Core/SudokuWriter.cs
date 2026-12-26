using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;

namespace SudokuLib;

public class SudokuWriter
{
    private StreamWriter _writer;

    public SudokuWriter(StreamWriter writer) => _writer = writer;

    public SudokuWriter(Stream stream) : this(new StreamWriter(stream)) { }
    
    public SudokuWriter(string FileName) : this(new StreamWriter(FileName)) {}
    
    public void Write(MultiSudoku sudoku)
    {
        new NotImplementedException();
    }
}
