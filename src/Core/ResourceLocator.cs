namespace SudokuLib;

/// <summary>
/// Locates the repository's <c>Resources</c> directory at runtime.
/// <para>
/// Every project in the solution runs from a different output directory
/// (<c>src/Cli/bin/…</c>, <c>src/Api.Host/bin/…</c>, <c>tests/Core.Tests/bin/…</c>), so the path to
/// the shared puzzle corpus cannot be a fixed relative string. The directory is found by walking up
/// from the executing assembly until a folder containing <c>Resources</c> is seen, and the result is
/// cached.
/// </para>
/// </summary>
public static class ResourceLocator
{
    #region Fields

    /// <summary>
    /// Environment variable that overrides the automatic lookup. Set it when the resources live
    /// outside the repository, for example in a deployed API host.
    /// </summary>
    public const string OverrideVariable = "MULTISUDOKU_RESOURCES";

    private const string ResourceFolderName = "Resources";

    private static readonly Lazy<string> _resourcePath = new(Locate, isThreadSafe: true);

    #endregion

    #region Public properties and methods

    /// <summary>
    /// Absolute path of the <c>Resources</c> directory.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">
    /// The directory is neither pointed at by <see cref="OverrideVariable"/> nor found above the
    /// executing assembly or the current working directory.
    /// </exception>
    public static string ResourcePath => _resourcePath.Value;

    /// <summary>
    /// Combines <see cref="ResourcePath"/> with the given relative segments.
    /// </summary>
    public static string Combine(params string[] parts) => Path.Combine([ResourcePath, .. parts]);

    /// <summary>
    /// Whether the resources directory can be found. Callers that only need the optional puzzle
    /// corpora should check this instead of catching the exception.
    /// </summary>
    public static bool Exists => TryLocate(out _);

    #endregion

    #region Private and protected members

    private static string Locate()
    {
        if (TryLocate(out string? path))
            return path;

        throw new DirectoryNotFoundException(
            $"Could not locate the '{ResourceFolderName}' directory above " +
            $"'{AppContext.BaseDirectory}' or '{Directory.GetCurrentDirectory()}'. " +
            $"Set the {OverrideVariable} environment variable to point at it.");
    }

    private static bool TryLocate([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? path)
    {
        string? overridden = Environment.GetEnvironmentVariable(OverrideVariable);
        if (!string.IsNullOrWhiteSpace(overridden) && Directory.Exists(overridden))
        {
            path = Path.GetFullPath(overridden);
            return true;
        }

        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, ResourceFolderName);
                if (Directory.Exists(candidate))
                {
                    path = candidate;
                    return true;
                }
                dir = dir.Parent;
            }
        }

        path = null;
        return false;
    }

    #endregion
}
