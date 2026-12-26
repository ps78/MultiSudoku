using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SudokuLib.Data;

/// <summary>
/// Identity for a puzzle, computed from what the puzzle <i>is</i> rather than from where it happened
/// to be stored.
/// <para>
/// A puzzle id used to be an index into a file, so re-ordering a corpus changed what every link
/// meant and importing the same grid from two corpora produced two puzzles. Hashing the content
/// fixes both: import becomes idempotent, duplicates across corpora collapse into one row, and a
/// link keeps pointing at the same puzzle for good.
/// </para>
/// <para>
/// That only works if equal puzzles reach the hash in an equal form, which is the whole difficulty
/// here. Three things are normalised before hashing:
/// </para>
/// <list type="bullet">
/// <item>the value string, so <c>.</c>, a space and <c>0</c> all mean the same empty cell;</item>
/// <item>the order of the constraints, because two puzzles whose cages are listed in a different
/// order are the same puzzle — <c>Ordinal</c> is a display order, not identity;</item>
/// <item>the cells within a constraint, but only for kinds where order carries no meaning, and the
/// keys of its JSON payload, so <c>{"sum":23}</c> and <c>{ "sum" : 23 }</c> agree.</item>
/// </list>
/// <para>
/// Get any of that wrong and deduplication does not fail loudly — it quietly stops working, or
/// worse, merges two puzzles that differ. Hence <see cref="Canonical"/> being public: the string
/// that gets hashed is inspectable, and the tests assert on it directly.
/// </para>
/// </summary>
public static class PuzzleContentHash
{
    #region Fields

    /// <summary>Separates the fields of one constraint within a canonical line.</summary>
    private const char _fieldSeparator = '|';

    #endregion
    #region Public properties and methods

    /// <summary>
    /// The exact string <see cref="Compute(string, string, string?, IEnumerable{PuzzleConstraint})"/>
    /// hashes. Public because a hash that silently disagrees is the failure mode worth being able to
    /// look at.
    /// </summary>
    public static string Canonical(
        string puzzleTypeId,
        string givens,
        string? symbols,
        IEnumerable<PuzzleConstraint> constraints)
    {
        var lines = new List<string>
        {
            puzzleTypeId,
            ValueStrings.Normalise(givens),

            // an alphabet override changes what the same characters mean, so it is part of identity
            symbols ?? ""
        };

        // sorted, because the order constraints happen to be listed in is presentation, not identity
        var canonicalConstraints = constraints.Select(CanonicalConstraint).ToList();
        canonicalConstraints.Sort(StringComparer.Ordinal);
        lines.AddRange(canonicalConstraints);

        return string.Join('\n', lines);
    }

    /// <summary>
    /// The content hash as lowercase hex, 64 characters of SHA-256.
    /// </summary>
    public static string Compute(
        string puzzleTypeId,
        string givens,
        string? symbols,
        IEnumerable<PuzzleConstraint> constraints)
    {
        string canonical = Canonical(puzzleTypeId, givens, symbols, constraints);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));

        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>
    /// The content hash of a puzzle entity.
    /// </summary>
    public static string Compute(Puzzle puzzle) =>
        Compute(puzzle.PuzzleTypeId, puzzle.Givens, puzzle.Symbols, puzzle.Constraints);

    /// <summary>
    /// The url-facing id derived from a content hash: its first 16 characters, which is 64 bits.
    /// <para>
    /// Short enough to read out, long enough that a collision across a corpus of a few million
    /// puzzles is a rounding error — and because the column is unique, a collision would be a failed
    /// insert rather than one puzzle silently answering to another's link.
    /// </para>
    /// </summary>
    public static string PublicIdFor(string contentHash) => contentHash[..16];

    #endregion
    #region Private and protected members

    /// <summary>
    /// One constraint as <c>kind|cells|anchor|parameters</c>, with the cells sorted when the kind
    /// says their order carries no meaning and both JSON payloads canonicalised.
    /// </summary>
    private static string CanonicalConstraint(PuzzleConstraint constraint)
    {
        var cells = constraint.Cells;
        if (!ConstraintKinds.IsOrdered(constraint.Kind))
        {
            cells = [.. cells];
            cells.Sort();
        }

        return string.Join(_fieldSeparator,
            constraint.Kind,
            string.Join(',', cells),
            CanonicalJson(constraint.Anchor),
            CanonicalJson(constraint.Parameters));
    }

    /// <summary>
    /// A JSON document with its object keys sorted and its whitespace gone, so that two payloads
    /// that say the same thing hash the same. Null and blank both become an empty string.
    /// </summary>
    /// <exception cref="JsonException">The payload is not valid JSON.</exception>
    private static string CanonicalJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return "";

        using var document = JsonDocument.Parse(json);
        var buffer = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
            WriteCanonical(document.RootElement, writer);

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>
    /// Writes an element with every object's properties in ordinal order, recursively. Arrays keep
    /// their order, which is data. Numbers keep the text they arrived as: normalising those means
    /// taking a position on float formatting, and every payload here is written by this codebase.
    /// </summary>
    private static void WriteCanonical(JsonElement element, Utf8JsonWriter writer)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(property.Value, writer);
                }
                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                    WriteCanonical(item, writer);
                writer.WriteEndArray();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }

    #endregion
}
