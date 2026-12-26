namespace SudokuLib.Tests;

/// <summary>
/// The tests that read what was printed, by swapping <see cref="Console.Out"/> for a writer of
/// their own.
/// <para>
/// <see cref="Console.Out"/> is one writer for the whole process, and xUnit runs test classes in
/// parallel, so anything another class prints while the swap is in place lands in the captured
/// text. FluentAssertions prints its licence notice the first time any test uses it, which is how
/// <c>Print_PrintsCorrectly</c> came to fail on a board that was printed correctly. A collection
/// with parallelisation off runs after every parallel one has finished, and alone.
/// </para>
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class ConsoleCollection
{
    public const string Name = "Console";
}
