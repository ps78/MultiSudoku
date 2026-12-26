namespace SudokuLib.Data;

/// <summary>
/// Where the user store lives and how a connection to it is set up.
/// <para>
/// Resolved the same way as <see cref="PuzzleDatabase"/> and independently of it: its own
/// environment variable, else its own file in <c>data/</c> at the repository root. Deriving the path from
/// the corpus instead would tie the two together again — pointing the cli at a second corpus with
/// <c>--db</c> would silently pick up a second, empty set of players, and a pulled corpus dropped
/// in a new directory would look like an installation nobody had ever played on.
/// </para>
/// </summary>
public static class UserDatabase
{
    #region Fields

    /// <summary>Environment variable holding the path to the user database file.</summary>
    public const string PathVariable = "MULTISUDOKU_USER_DB";

    /// <summary>File name used when the variable is not set.</summary>
    public const string DefaultFileName = "multisudoku.user.db";

    #endregion
    #region Public properties and methods

    /// <summary>
    /// The user database file to use: <see cref="PathVariable"/> when it is set, otherwise
    /// <see cref="LocalStore.DefaultPath"/> — <c>data/</c> at the repository root.
    /// </summary>
    public static string ResolvePath()
    {
        string? configured = Environment.GetEnvironmentVariable(PathVariable);

        return string.IsNullOrWhiteSpace(configured)
            ? LocalStore.DefaultPath(DefaultFileName)
            : Path.GetFullPath(configured);
    }

    /// <summary>
    /// Options for a context against the given file, or against <see cref="ResolvePath"/> when none
    /// is given. The connection string and the pragmas are the corpus store's, because the engine
    /// underneath is the same one and wants the same treatment.
    /// </summary>
    public static DbContextOptions<UserDbContext> Options(string? path = null) =>
        new DbContextOptionsBuilder<UserDbContext>()
            .UseSqlite(PuzzleDatabase.ConnectionString(path ?? ResolvePath()))
            .AddInterceptors(PuzzleDatabase.Interceptors)
            .Options;

    /// <summary>
    /// Opens a context against the given file, or against <see cref="ResolvePath"/> when none is
    /// given. The caller owns the returned context.
    /// </summary>
    public static UserDbContext Open(string? path = null) => new(Options(path));

    /// <summary>
    /// Brings a user database up to the current schema, creating the file if it is not there.
    /// </summary>
    public static void Migrate(UserDbContext context) => context.Database.Migrate();

    #endregion
}
