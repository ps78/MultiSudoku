using System.Collections;

namespace SudokuLib;

/// <summary>
/// Represents a set of symbols used in a Sudoku.
/// Creates symbols with numbers from 1 to count, without gaps
/// Always contains the None-element with index 0
/// The class is completely immutable class
/// </summary>
public class SymbolSet : IEnumerable<Symbol>, IEquatable<SymbolSet>
{
    #region Properties

    /// <summary>
    /// Characters of all symbols that are not considered None
    /// </summary>
    public readonly string SymbolChars;

    /// <summary>
    /// Characters that will be interpreted as None
    /// </summary>
    public readonly string NoneChars;
    
    /// <summary>
    /// Number of symbols in the set, not counting the None-Symbol
    /// </summary>
    public readonly int Count;

    /// <summary>
    /// The symbol representing None
    /// </summary>
    public readonly Symbol None;

    /// <summary>
    /// Returns the symbol with the given index
    /// Throws an IndexOutOfRangeException if value is not in the set
    /// </summary>
    /// <param name="index">Index in range 0..Count</param>
    public Symbol this[int index]
    {
        get
        {
            if (index < 0 || index > Count)
                throw new IndexOutOfRangeException($"Symbol with index {index} does not exist in symbol set");
            
            return _symbolsWithNone[index];
        }
    }

    /// <summary>
    /// Returns the symbol with the given value. value can also be any
    /// of the NoneChars defined in the set.
    /// Throws an IndexOutOfRangeException if value is not in the set
    /// </summary>
    /// <param name="value">Value of symbol</param>
    public Symbol this[char value]
    {
        get
        {
            if (!_symbolByValue.TryGetValue(value, out Symbol sym))
                throw new IndexOutOfRangeException($"Symbol with value {value} does not exist in symbol set");

            return sym;
        }
    }
    
    #endregion
    #region Public Methods

    /// <summary>
    /// Initializes a SymbolSet with the default symbols 1..9, 0, A-Z, a-z
    /// </summary>
    /// <param name="count">Size of the set</param>
    /// <exception cref="ArgumentException"></exception>
    public SymbolSet(int count, string noneChars = _defaultNoneChars)
    {
        if (count > _defaultSymbolChars.Length)
            throw new ArgumentException(
                $"Only {_defaultSymbolChars.Length} symbols are possible with the standard constructor");

        (Count, SymbolChars, NoneChars, None, _symbolsWithNone, _symbolsWithoutNone, _symbolByValue) = 
            Init(_defaultSymbolChars[..count], noneChars);
    }

    /// <summary>
    /// Initializes the symbol set wit the given symbols
    /// </summary>
    /// <param name="symbols">String for which each character is considered a symbol</param>
    public SymbolSet(string symbols, string noneChars = _defaultNoneChars)
    {
        (Count, SymbolChars, NoneChars, None, _symbolsWithNone, _symbolsWithoutNone, _symbolByValue) =
           Init(symbols, noneChars);
    }

    /// <summary>
    /// Checks if the given character is any of the defined None-symbols of the set
    /// </summary>
    /// <param name="ch">character to check</param>
    /// <returns>True if ch corresponds to a None symbol</returns>
    public bool IsNone(char ch) => NoneChars.Contains(ch);

    /// <summary>
    /// Checks if index is a valid symbol index in the set
    /// </summary>
    public bool Contains(int index) => index >= 0 && index <= Count;

    /// <summary>
    /// Checks if the given character value is valid in the set
    /// </summary>
    public bool Contains(char value) => _symbolByValue.ContainsKey(value);

    /// <summary>
    /// Checks if the given symbol is part of the set
    /// </summary>
    public bool Contains(Symbol symbol)
    {
        if (symbol.IsNone)
            return NoneChars.Contains(symbol.Value);
        else
            return symbol.Index <= Count && symbol.Value == _symbolsWithNone[symbol.Index].Value;
    }

    public override string ToString() => $"Symbolset ({Count} symbols)";
    
    #endregion
    #region Interface Implementations

    public IEnumerator<Symbol> GetEnumerator() => new SymbolEnumerator(_symbolsWithoutNone);

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Equals(SymbolSet? other)
    {
        if (other == null || other.Count != Count) 
            return false;

        return SymbolChars == other.SymbolChars && NoneChars == other.NoneChars;
    }

    public override bool Equals(object? obj) => Equals(obj as SymbolSet);

    public override int GetHashCode() => SymbolChars.GetHashCode() ^ NoneChars.GetHashCode();

    #endregion
    #region Non-public members

    /// <summary>
    /// Symbols used if no symbols are given
    /// </summary>
    private const string _defaultSymbolChars = 
        "123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz$§£%&+*!?<>";

    private const string _defaultNoneChars = " 0.";

    /// <summary>
    /// Contains all symbols plus Symbol.None at index 0. Hence the index of a symbol
    /// within the array is identical to Symbol.Index
    /// </summary>
    private readonly Symbol[] _symbolsWithNone;

    /// <summary>
    /// Contains the actual symbols, used by the enumerator. None is not part of the set
    /// and hence the index of a Symbol within the array differs from Symbol.Index
    /// </summary>
    private readonly Symbol[] _symbolsWithoutNone;

    /// <summary>
    /// Fast lookup to get a symbol based on its character-value.
    /// Contains the None-Symbol potentially multiple times, if there are 
    /// multiple none-characters defined (the symbol will however always be
    /// the same, the one with the default none character)
    /// </summary>
    private readonly Dictionary<char, Symbol> _symbolByValue;

    /// <summary>
    /// Creates the immutable data elements of the SymbolSet, called in the constructors
    /// </summary>
    /// <param name="symbolChars">String-representations of the symbols, must not contain the none-symbol</param>
    /// <param name="noneChars">Characters that will be interpreted as None</param>
    private static (int count, string symbolChars, string nonChars, 
                    Symbol noneSymbol, 
                    Symbol[] symbolsWithNone, Symbol[] symbolsWithoutNone, 
                    Dictionary<char, Symbol> symbolByValue) 
        Init(string symbolChars, string noneChars)
    {
        if (noneChars.Length < 1)
            throw new ArgumentException("NoneChars must contain at least one character");

        if (symbolChars.Intersect(noneChars).Any())
            throw new ArgumentException("SymbolChars must not contain any of the noneChars");

        if (symbolChars.Distinct().Count() != symbolChars.Length)
            throw new ArgumentException("Symbol-letters are not unique");

        var noneSymbol = new Symbol(noneChars[0], 0);

        var symbolsWithoutNone =
            Enumerable.Range(1, symbolChars.Length + 1)
            .Zip(symbolChars)
            .Select(item => new Symbol(item.Second, item.First))
            .ToArray();
        
        int count = symbolsWithoutNone.Length;

        var symbolsWithNone = new[] { noneSymbol }.Concat(symbolsWithoutNone).ToArray();

        var symbolByValue = symbolsWithNone.ToDictionary(s => s.Value);

        // add the none symbol with alternate keys to the dictionary
        for (int i = 1; i < noneChars.Length; i++)
            symbolByValue.Add(noneChars[i], noneSymbol);

        return (count, symbolChars, noneChars, noneSymbol, symbolsWithNone, symbolsWithoutNone, symbolByValue);
    }

    #endregion
}
