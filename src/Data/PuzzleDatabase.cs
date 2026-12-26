using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace SudokuLib.Data;

/// <summary>
/// Where the database file lives and how a connection to it is set up.
/// <para>
/// The path comes from the <see cref="PathVariable"/> environment variable, in the same spirit as
/// the existing <c>MULTISUDOKU_RESOURCES</c>: the deployment says where its data is, and nothing in
/// the code assumes a repository-shaped directory above it. On a Raspberry Pi that variable points
/// at a mounted volume, which is also the reason the file is never baked into an image.
/// </para>
/// </summary>
public static class PuzzleDatabase
{
    #region Fields

    /// <summary>Environment variable holding the path to the database file.</summary>
    public const string PathVariable = "MULTISUDOKU_DB";

    /// <summary>File name used when the variable is not set.</summary>
    public const string DefaultFileName = "multisudoku.db";

    #endregion
    #region Public properties and methods

    /// <summary>
    /// The database file to use: <see cref="PathVariable"/> when it is set, otherwise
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
    /// Connection string for a database file.
    /// <para>
    /// Foreign keys are asked for explicitly rather than left to the provider's default, because the
    /// cascade rules the model declares are only real if SQLite is enforcing them — and SQLite's own
    /// default is off.
    /// </para>
    /// </summary>
    public static string ConnectionString(string path) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            Pooling = true
        }.ToString();

    /// <summary>
    /// The interceptors a context over this store needs. A host that builds its own options through
    /// <c>AddDbContext</c> must add these too, or its connections come up without the pragmas.
    /// </summary>
    public static IInterceptor[] Interceptors => [new PragmaInterceptor()];

    /// <summary>
    /// Options for a context against the given file, or against <see cref="ResolvePath"/> when none
    /// is given.
    /// </summary>
    public static DbContextOptions<PuzzleDbContext> Options(string? path = null) =>
        new DbContextOptionsBuilder<PuzzleDbContext>()
            .UseSqlite(ConnectionString(path ?? ResolvePath()))
            .AddInterceptors(Interceptors)
            .Options;

    /// <summary>
    /// Opens a context against the given file, or against <see cref="ResolvePath"/> when none is
    /// given. The caller owns the returned context.
    /// </summary>
    public static PuzzleDbContext Open(string? path = null) => new(Options(path));

    /// <summary>
    /// Closes the pooled connections to one database file, so that the file can be deleted. Works
    /// for either store, since both connect through <see cref="ConnectionString"/> and a pool is
    /// keyed by that string.
    /// <para>
    /// Only that file's pool. <see cref="SqliteConnection.ClearAllPools"/> disposes the idle
    /// connections of every store in the process, including one another thread has just taken out
    /// of its pool and is opening — which is how tests running in parallel used to break each other
    /// with an <see cref="ObjectDisposedException"/>.
    /// </para>
    /// </summary>
    public static void ReleaseConnections(string path)
    {
        using var connection = new SqliteConnection(ConnectionString(path));
        SqliteConnection.ClearPool(connection);
    }

    /// <summary>
    /// Brings a database up to the current schema, creating the file if it is not there.
    /// <para>
    /// Migrating on start is safe here specifically because there is one instance of the host — a
    /// single Pi — and would need rethinking the moment that stops being true.
    /// </para>
    /// </summary>
    public static void Migrate(PuzzleDbContext context) => context.Database.Migrate();

    #endregion
    #region Private and protected members

    /// <summary>
    /// Applies the two pragmas this workload wants to every connection as it opens.
    /// <para>
    /// <c>journal_mode</c> is a property of the file and only has to be set once, but
    /// <c>synchronous</c> is per connection, so both are done here rather than once at startup.
    /// WAL lets readers carry on while the rating job writes; <c>NORMAL</c> is the right trade on a
    /// Pi, where the cost of full synchronous writes lands on flash that wears out.
    /// </para>
    /// </summary>
    private class PragmaInterceptor : DbConnectionInterceptor
    {
        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
        {
            Apply(connection);
            base.ConnectionOpened(connection, eventData);
        }

        public override async Task ConnectionOpenedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            Apply(connection);
            await base.ConnectionOpenedAsync(connection, eventData, cancellationToken);
        }

        private static void Apply(DbConnection connection)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
            command.ExecuteNonQuery();
        }
    }

    #endregion
}
