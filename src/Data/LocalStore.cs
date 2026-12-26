namespace SudokuLib.Data;

/// <summary>
/// The directory a store lives in when no environment variable names its file.
/// <para>
/// In a working copy that is <c>data/</c> at the repository root, found by walking up from the
/// executing assembly to the solution file. It used to be the assembly's own directory, which made
/// the store a build output: the host and the cli each had a different one, and moving to a new
/// target framework moved the build into a fresh <c>bin/…/net10.0</c> and left every collection
/// behind in <c>net8.0</c>. Outside a working copy — a deployment sets both variables, so this is
/// only a published build run by hand — the assembly's directory is still the answer.
/// </para>
/// </summary>
public static class LocalStore
{
    #region Fields

    /// <summary>The folder at the repository root that holds both stores.</summary>
    public const string FolderName = "data";

    private const string RepositoryMarker = "MultiSudoku.sln";

    #endregion
    #region Public properties and methods

    /// <summary>
    /// The default path for a store file of this name: in <see cref="FolderName"/> at the repository
    /// root, which is created if it is not there yet, else beside the executing assembly.
    /// </summary>
    public static string DefaultPath(string fileName)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (!File.Exists(Path.Combine(dir.FullName, RepositoryMarker)))
                continue;

            string folder = Path.Combine(dir.FullName, FolderName);
            Directory.CreateDirectory(folder);
            return Path.Combine(folder, fileName);
        }

        return Path.Combine(AppContext.BaseDirectory, fileName);
    }

    #endregion
}
