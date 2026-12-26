namespace SudokuLib.Wasm;

/// <summary>
/// <see cref="PuzzleEngine"/> and <see cref="EngineBenchmark"/>, exported to JavaScript one method
/// for one. Strings in and out: everything here is a recipe, a value string or a JSON document, and
/// a string is what crosses the boundary without marshalling code of its own.
/// <para>
/// One engine for the page. A browser runs this on one thread, which is what
/// <see cref="PuzzleEngine"/> asks of its callers.
/// </para>
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("browser")]
public static partial class Exports
{
    private static readonly PuzzleEngine _engine = new();

    [JSExport]
    public static string Solve(string geometry, string values, int maxSolutions) =>
        _engine.Solve(geometry, values, maxSolutions);

    [JSExport]
    public static int CountSolutions(string geometry, string values) =>
        _engine.CountSolutions(geometry, values);

    [JSExport]
    public static string Candidates(string geometry, string values) =>
        _engine.Candidates(geometry, values);

    [JSExport]
    public static string Hint(string geometry, string request) =>
        _engine.Hint(geometry, request);

    [JSExport]
    public static string Analyze(string geometry, string values) =>
        _engine.Analyze(geometry, values);

    /// <summary>Times one task on one puzzle of the benchmark set. See <see cref="EngineBenchmark"/>.</summary>
    [JSExport]
    public static string Bench(string puzzle, string task) =>
        EngineBenchmark.Run(_engine, puzzle, task);
}
