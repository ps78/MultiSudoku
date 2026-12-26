using System.Text.Json;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace SudokuLib.Data;

/// <summary>
/// The puzzle store.
/// <para>
/// Tables are named after the entities, in the singular, so that the schema in
/// <c>docs/persistence-plan.md</c> and the model in code stay readable as one thing. The few
/// list-shaped and dictionary-shaped properties are kept as JSON text columns: they are small,
/// read whole, and never filtered on from SQL, so a table apiece would buy joins and nothing else.
/// </para>
/// <para>
/// Everything here is authored on the development machine and shipped to the Pi as a file that
/// replaces what is there. What an installation accumulates instead — who plays, and what they have
/// solved — is in <see cref="UserDbContext"/>, in a second file, precisely so that shipping this one
/// cannot destroy it.
/// </para>
/// </summary>
public class PuzzleDbContext(DbContextOptions<PuzzleDbContext> options) : DbContext(options)
{
    #region Fields

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.General);

    // Value converters and their comparers. EF needs the comparer as well as the converter for a
    // mutable collection: without one it compares the *references* of the deserialised list, never
    // sees an in-place edit, and silently declines to save it.
    //
    // Note that these are expression trees, so no collection expressions inside them.

    private static readonly ValueConverter<List<string>, string> _stringListConverter = new(
        v => JsonSerializer.Serialize(v, _json),
        v => JsonSerializer.Deserialize<List<string>>(v, _json) ?? new List<string>());

    private static readonly ValueComparer<List<string>> _stringListComparer = new(
        (a, b) => a != null && b != null ? a.SequenceEqual(b) : a == b,
        v => v.Aggregate(0, (hash, item) => HashCode.Combine(hash, item.GetHashCode())),
        v => v.ToList());

    private static readonly ValueConverter<List<int>, string> _intListConverter = new(
        v => JsonSerializer.Serialize(v, _json),
        v => JsonSerializer.Deserialize<List<int>>(v, _json) ?? new List<int>());

    private static readonly ValueComparer<List<int>> _intListComparer = new(
        (a, b) => a != null && b != null ? a.SequenceEqual(b) : a == b,
        v => v.Aggregate(0, (hash, item) => HashCode.Combine(hash, item)),
        v => v.ToList());

    private static readonly ValueConverter<Dictionary<string, int>, string> _countsConverter = new(
        v => JsonSerializer.Serialize(v, _json),
        v => JsonSerializer.Deserialize<Dictionary<string, int>>(v, _json) ?? new Dictionary<string, int>());

    private static readonly ValueComparer<Dictionary<string, int>> _countsComparer = new(
        (a, b) => a != null && b != null ? a.Count == b.Count && !a.Except(b).Any() : a == b,
        v => v.Aggregate(0, (hash, entry) => HashCode.Combine(hash, entry.Key.GetHashCode(), entry.Value)),
        v => v.ToDictionary(entry => entry.Key, entry => entry.Value));

    #endregion
    #region Public properties and methods

    public DbSet<Geometry> Geometries => Set<Geometry>();

    public DbSet<PuzzleType> PuzzleTypes => Set<PuzzleType>();

    public DbSet<Source> Sources => Set<Source>();

    public DbSet<Puzzle> Puzzles => Set<Puzzle>();

    public DbSet<PuzzleConstraint> PuzzleConstraints => Set<PuzzleConstraint>();

    public DbSet<Rating> Ratings => Set<Rating>();

    public DbSet<Collection> Collections => Set<Collection>();

    public DbSet<CollectionPuzzle> CollectionPuzzles => Set<CollectionPuzzle>();

    #endregion
    #region Private and protected members

    protected override void OnModelCreating(ModelBuilder model)
    {
        ConfigureGeometry(model);
        ConfigurePuzzleType(model);
        ConfigureSource(model);
        ConfigurePuzzle(model);
        ConfigurePuzzleConstraint(model);
        ConfigureRating(model);
        ConfigureCollection(model);
    }

    private static void ConfigureGeometry(ModelBuilder model) =>
        model.Entity<Geometry>(entity =>
        {
            entity.ToTable("Geometry");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(64);
            entity.Property(e => e.Name).HasMaxLength(128);
            entity.Property(e => e.Abbreviation).HasMaxLength(5);
            entity.Property(e => e.Kind).HasMaxLength(32);
            entity.Property(e => e.StructureHash).HasMaxLength(64);
            entity.Property(e => e.Symbols).HasMaxLength(64);
            entity.HasIndex(e => e.Kind);
        });

    private static void ConfigurePuzzleType(ModelBuilder model) =>
        model.Entity<PuzzleType>(entity =>
        {
            entity.ToTable("PuzzleType");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(64);
            entity.Property(e => e.Name).HasMaxLength(128);
            entity.Property(e => e.GeometryId).HasMaxLength(64);

            entity.Property(e => e.Rules)
                  .HasConversion(_stringListConverter, _stringListComparer);

            entity.Property(e => e.ConstraintKinds)
                  .HasConversion(_stringListConverter, _stringListComparer);

            // a geometry with types on it must not be deletable out from under them
            entity.HasOne(e => e.Geometry)
                  .WithMany(g => g.PuzzleTypes)
                  .HasForeignKey(e => e.GeometryId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

    private static void ConfigureSource(ModelBuilder model) =>
        model.Entity<Source>(entity =>
        {
            entity.ToTable("Source");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).HasMaxLength(64);
            entity.Property(e => e.Url).HasMaxLength(512);
            entity.Property(e => e.Licence).HasMaxLength(512);
            entity.HasIndex(e => e.Name).IsUnique();
        });

    private static void ConfigurePuzzle(ModelBuilder model) =>
        model.Entity<Puzzle>(entity =>
        {
            entity.ToTable("Puzzle");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.PublicId).HasMaxLength(16);
            entity.Property(e => e.ContentHash).HasMaxLength(64);
            entity.Property(e => e.PuzzleTypeId).HasMaxLength(64);
            entity.Property(e => e.Name).HasMaxLength(128);
            entity.Property(e => e.Label).HasMaxLength(128);
            entity.Property(e => e.Symbols).HasMaxLength(64);
            entity.Property(e => e.SourceRef).HasMaxLength(256);
            entity.Property(e => e.SourceDifficulty).HasMaxLength(64);

            // the two identities: one for links, one for deduplication
            entity.HasIndex(e => e.PublicId).IsUnique();
            entity.HasIndex(e => e.ContentHash).IsUnique();

            // Ordering by label is the listing's default, so it has to be cheap on a table of three
            // million rows. Filtered to the labelled ones because that is what the ordering reads
            // and what "is anything labelled at all?" asks — an index over three million nulls
            // would be the same question asked expensively.
            entity.HasIndex(e => e.Label).HasFilter("\"Label\" IS NOT NULL");
            entity.HasIndex(e => e.PuzzleTypeId);
            entity.HasIndex(e => e.SourceId);

            entity.HasOne(e => e.PuzzleType)
                  .WithMany(t => t.Puzzles)
                  .HasForeignKey(e => e.PuzzleTypeId)
                  .OnDelete(DeleteBehavior.Restrict);

            // provenance is worth keeping even if the source row goes; the puzzle is not
            entity.HasOne(e => e.Source)
                  .WithMany(s => s.Puzzles)
                  .HasForeignKey(e => e.SourceId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

    private static void ConfigurePuzzleConstraint(ModelBuilder model) =>
        model.Entity<PuzzleConstraint>(entity =>
        {
            entity.ToTable("PuzzleConstraint");
            entity.HasKey(e => new { e.PuzzleId, e.Ordinal });
            entity.Property(e => e.Kind).HasMaxLength(32);

            entity.Property(e => e.Cells)
                  .HasConversion(_intListConverter, _intListComparer);

            entity.HasIndex(e => e.Kind);

            // a constraint has no meaning apart from its puzzle
            entity.HasOne(e => e.Puzzle)
                  .WithMany(p => p.Constraints)
                  .HasForeignKey(e => e.PuzzleId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

    private static void ConfigureRating(ModelBuilder model) =>
        model.Entity<Rating>(entity =>
        {
            entity.ToTable("Rating");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.EngineVersion).HasMaxLength(32);
            entity.Property(e => e.CatalogueHash).HasMaxLength(64);

            // stored as their names rather than their ordinals, so that inserting a level into the
            // enum cannot silently re-label every rating already in the database
            entity.Property(e => e.Level).HasConversion<string>().HasMaxLength(32);
            entity.Property(e => e.MaxLevel).HasConversion<string>().HasMaxLength(32);

            entity.Property(e => e.StrategyCounts)
                  .HasConversion(_countsConverter, _countsComparer);
            // null is "measured before this was kept", which EF never hands to a converter
            entity.Property(e => e.StrategyApplications)
                  .HasConversion((ValueConverter)_countsConverter, _countsComparer);

            // one rating per puzzle per catalogue: re-rating against the same catalogue replaces
            entity.HasIndex(e => new { e.PuzzleId, e.CatalogueHash }).IsUnique();

            // covers the listing query: puzzles at a difficulty, rated by the current catalogue.
            // Level rather than MaxLevel, because the label the filter offers is the combined one
            entity.HasIndex(e => new { e.CatalogueHash, e.Level, e.BacktrackCount, e.PuzzleId })
                  .HasDatabaseName("IX_Rating_Lookup");

            // the rating queue asks for puzzles with no rating from this catalogue *and* metrics
            // definition, so the version has to be reachable from the same lookup
            entity.HasIndex(e => new { e.CatalogueHash, e.MetricsVersion })
                  .HasDatabaseName("IX_Rating_Currency");

            // teaching mode asks which techniques a solve used, and the answer is a bit test that
            // no index can cover. What this index can do is keep the scan off the table: every
            // column the test reads is in the key, and the filter leaves out the rows that have no
            // answer — which today is most of the corpus, and will still be every unfinished solve
            entity.HasIndex(e => new { e.CatalogueHash, e.TechniqueMask, e.PuzzleId })
                  .HasFilter("\"TechniqueMask\" IS NOT NULL")
                  .HasDatabaseName("IX_Rating_Techniques");

            entity.HasOne(e => e.Puzzle)
                  .WithMany(p => p.Ratings)
                  .HasForeignKey(e => e.PuzzleId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

    private static void ConfigureCollection(ModelBuilder model)
    {
        model.Entity<Collection>(entity =>
        {
            entity.ToTable("Collection");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(64);
            entity.Property(e => e.Name).HasMaxLength(128);
            entity.Property(e => e.Description).HasMaxLength(512);
        });

        model.Entity<CollectionPuzzle>(entity =>
        {
            entity.ToTable("CollectionPuzzle");
            entity.HasKey(e => new { e.CollectionId, e.PuzzleId });
            entity.Property(e => e.CollectionId).HasMaxLength(64);
            entity.HasIndex(e => e.PuzzleId);

            entity.HasOne(e => e.Collection)
                  .WithMany(c => c.Puzzles)
                  .HasForeignKey(e => e.CollectionId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Puzzle)
                  .WithMany(p => p.Collections)
                  .HasForeignKey(e => e.PuzzleId)
                  .OnDelete(DeleteBehavior.Cascade);
        });
    }

    #endregion
}
