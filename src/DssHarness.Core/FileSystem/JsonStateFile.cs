using System.Globalization;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DssHarness.Core.Output;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The schema a file of state says, read alone: what a reader asks of one a later release may have written before it reads
/// the rest, whose members it may not know - so it says which schema it met, never that a member is unknown. The one owner of
/// how a schema a record does not read is said, and of how the schemas a build reads are said: each named, "4 and 5".
/// </summary>
/// <param name="Schema">The schema.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
internal sealed record SchemaAlone(int Schema)
{
    /// <summary>What is wrong with it for a build that reads <paramref name="reads"/>; null where it is one of them.</summary>
    /// <param name="reads">Each schema the build reads, oldest first.</param>
    public string? Problem(params int[] reads) => Said("its", reads);

    /// <summary>
    /// What is wrong with it, the schema of what is many - a text's blocks - for a build that reads <paramref name="reads"/>;
    /// null where it is one of them.
    /// </summary>
    /// <param name="reads">Each schema the build reads, oldest first.</param>
    public string? TheirProblem(params int[] reads) => Said("their", reads);

    /// <summary>The schemas a build reads, each named, oldest first: "4 and 5".</summary>
    /// <param name="reads">Each schema the build reads, oldest first.</param>
    public static string Reads(params int[] reads) => ReportText.Listed(reads.Select(read => read.ToString(CultureInfo.InvariantCulture)), "and");

    /// <summary>What is wrong with it, whose schema <paramref name="whose"/> says; null where it is one of <paramref name="reads"/>.</summary>
    private string? Said(string whose, int[] reads)
        => reads.Contains(Schema) ? null : $"{whose} schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads {Reads(reads)}";
}

/// <summary>
/// One line of a log as it was read, in one of the two states a line comes to, each made in one way: a record
/// (<see cref="Of"/>); or, last, the torn line that was set aside (<see cref="SetAside"/>). Each says where the log is whole to.
/// </summary>
/// <typeparam name="T">What each line of the log holds.</typeparam>
public sealed record LogRecord<T>
{
    private LogRecord(T? record, LogPlace whole, string? torn) => (Record, Whole, Torn) = (record, whole, torn);

    /// <summary>The record the line holds; none of the torn line.</summary>
    public T? Record { get; }

    /// <summary>Where the log's whole lines end, this record's the last of them: where a later reading goes on from.</summary>
    public LogPlace Whole { get; }

    /// <summary>The line set aside, up to its first NUL and holding it where it holds one; null for a record.</summary>
    public string? Torn { get; }

    /// <summary><paramref name="record"/>, the record of a whole line.</summary>
    /// <param name="record">The record.</param>
    /// <param name="whole">Where its line ends.</param>
    internal static LogRecord<T> Of(T record, LogPlace whole)
    {
        ArgumentNullException.ThrowIfNull(record);
        return new(record, whole, torn: null);
    }

    /// <summary>The line <paramref name="torn"/>, set aside.</summary>
    /// <param name="torn">The line, up to its first NUL and holding it where it holds one.</param>
    /// <param name="whole">Where the whole lines before it end.</param>
    internal static LogRecord<T> SetAside(string torn, LogPlace whole) => new(default, whole, torn);
}

/// <summary>
/// How every file of state the harness keeps is written and read: the run lock, a log directory's owner, the record of
/// the copies hosts keep, the record of the heavy legs admitted onto a machine, and what orchestrators and their agents
/// keep. One set of options, so no two of them can come to read their files by different rules.
/// </summary>
/// <remarks>
/// A shape this build does not recognise is a hard failure rather than silent data loss, as it is wherever this tool
/// reads JSON that decides something: a member no type declares is refused, never dropped - one a type declares and never
/// writes (<see cref="Configuration.IgnoredMembers"/>) with it, as what is kept beside a record is; a member written twice is
/// refused rather than read as its last value; and null is refused where the type declares a value, a list's items
/// included, as is a member the type needs a value of that the file leaves out, rather than either being read in as
/// nothing and failing later in whatever trusts it. Written indented, camelCase, without the members that are null, and
/// read so: a member that may be null and is left out is read as null, whatever the record says of it - a constructor's
/// parameter with no default, a required member - so what is written always reads back (<see cref="ReadAsWritten"/>); and
/// with paths and names written as they are rather than escaped - a person reads these files as often as the tool does. An enumeration is written by its name. A record is read and written at any
/// depth (<see cref="Json.JsonDepth"/>): what one holds as JSON of its own - an answer, a schema - nests as deep as it does,
/// and a record refuses only what its own shape cannot hold. Such JSON is written on one line within the record's own indented
/// ones, so a file grows as what it holds, never as the square of its depth; JSON that is the whole file is indented.
/// </remarks>
public static class JsonStateFile
{
    /// <summary>The options a state file is written and read with.</summary>
    public static JsonSerializerOptions Options { get; } = Json.JsonDepth.Serializer(new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { Configuration.IgnoredMembers.Remove, Configuration.NonNullLists.Refuse, ReadAsWritten } },
        NewLine = "\n",
    }, nodesOnOneLine: true);

    /// <summary>
    /// Makes each member of <paramref name="record"/> that may be null one its read does without where it is left out - a
    /// constructor's parameter with no default (<see cref="JsonSerializerOptions.RespectRequiredConstructorParameters"/>) or a
    /// required member, which a read refuses where it is left out otherwise: a write leaves out each member that is null, so
    /// this is the one rule by which what is written reads back, for every record of state - an extract's, a resolver's, a
    /// run's - never a rule of each record's own. A member that may not be null is needed still: left out, it is refused.
    /// </summary>
    /// <param name="record">What the serializer knows of one record.</param>
    private static void ReadAsWritten(JsonTypeInfo record)
    {
        if (record.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        foreach (var member in record.Properties.Where(member => member.IsRequired && member.IsSetNullable))
        {
            member.IsRequired = false;
        }
    }

    /// <summary>
    /// Whether <paramref name="value"/> is told by its enum's names - one of them, or each of its bits one of a flags enum's -
    /// as a record holds it: <see cref="Options"/> read an enum by its number too, so a record whose value no name tells is
    /// refused by its <c>Problem</c> through this, the one test of it, never met by a switch past its door.
    /// </summary>
    /// <typeparam name="TEnum">The enum.</typeparam>
    /// <param name="value">The value a record holds.</param>
    public static bool Named<TEnum>(TEnum value)
        where TEnum : struct, Enum
        => value.ToString() is [var first, ..] && first != '-' && !char.IsAsciiDigit(first);

    /// <summary>The same, one object to a line: a log's entries, each appended whole.</summary>
    public static JsonSerializerOptions LineOptions { get; } = new(Options) { WriteIndented = false };

    /// <summary>The name a record's member is written under (<see cref="Options"/>), of its property's name.</summary>
    /// <param name="property">The property's name, as <c>nameof</c> gives it.</param>
    public static string MemberName(string property)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(property);
        return Options.PropertyNamingPolicy!.ConvertName(property);
    }

    /// <summary>
    /// The text a state file holds as its first member, where that member is <paramref name="name"/> and holds a string: read
    /// from the file's start as far as that value and no further, a little more each time it needs more - what tells which
    /// writing left a record that names it first, by its head alone, whatever the record's length. Null where the file begins
    /// otherwise: with another member, a value of another kind, text that does not decode, no object, or no JSON.
    /// </summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The file.</param>
    /// <param name="name">The member's name, as it is written (<see cref="MemberName"/>).</param>
    /// <exception cref="FileNotFoundException">No file is there.</exception>
    /// <exception cref="IOException">It could not be read.</exception>
    public static string? FirstString(IFileSystem fileSystem, string path, string name)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        using var stream = fileSystem.OpenRead(path);
        var buffer = new byte[64];
        var held = 0;

        while (true)
        {
            held += stream.ReadAtLeast(buffer.AsSpan(held), buffer.Length - held, throwOnEndOfStream: false);
            var final = held < buffer.Length;

            // Read from the start again each time the buffer is full and doubled: the work is linear in what is read.
            var (done, value) = FirstStringOf(buffer.AsSpan(0, held), final, name);

            if (done || final)
            {
                return value;
            }

            Array.Resize(ref buffer, buffer.Length * 2);
        }
    }

    /// <summary>
    /// The first member of the object <paramref name="head"/> begins, where it is <paramref name="name"/> holding a string:
    /// done, with its text, where the head holds it whole; done with none where it begins otherwise; not done where the head
    /// ends before telling, and more of the file follows (not <paramref name="final"/>).
    /// </summary>
    private static (bool Done, string? Value) FirstStringOf(ReadOnlySpan<byte> head, bool final, string name)
    {
        var reader = new Utf8JsonReader(head, isFinalBlock: final, new JsonReaderState(Json.JsonDepth.Reader));

        try
        {
            if (!reader.Read())
            {
                return (false, null);
            }

            if (reader.TokenType != JsonTokenType.StartObject)
            {
                return (true, null);
            }

            if (!reader.Read())
            {
                return (false, null);
            }

            // The member's name is read as its value is, by the one owner of a string of JSON that is no Unicode text
            // (Json.JsonDepth.TextOf): a name that does not decode is a break of the head, which names no member.
            if (reader.TokenType != JsonTokenType.PropertyName || !string.Equals(Json.JsonDepth.TextOf(ref reader), name, StringComparison.Ordinal))
            {
                return (true, null);
            }

            if (!reader.Read())
            {
                return (false, null);
            }

            return (true, reader.TokenType == JsonTokenType.String ? Json.JsonDepth.TextOf(ref reader) : null);
        }
        catch (JsonException)
        {
            // No JSON as far as it goes - a string of it that is no Unicode text among it, bytes that are no UTF-8 or a lone
            // surrogate's escape, as the record's whole read finds such a name or value not reading: no member of it is told.
            return (true, null);
        }
    }

    /// <summary>
    /// Reads a state file, parsed straight from the disk a little at a time, never held as one text, a list's items
    /// included: the serializer reads each list itself (<see cref="Configuration.NonNullLists"/>).
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The file.</param>
    /// <param name="options">Its options; <see cref="Options"/> where none are given, which also read a file of one line.</param>
    /// <returns>The record, or null where the file holds null.</returns>
    /// <exception cref="JsonException">It does not read as the record.</exception>
    public static T? Read<T>(IFileSystem fileSystem, string path, JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        using var stream = fileSystem.OpenRead(path);

        try
        {
            return Parsed<T>(stream, options);
        }
        catch (JsonException ex)
        {
            if (IsZeros(stream))
            {
                throw new ZerosException(ex, stream.Length == 0);
            }

            throw;
        }
    }

    /// <summary>Reads a state file <see cref="WriteDeflated"/> wrote, as <see cref="Read"/> reads one: inflated as it is parsed, never held whole.</summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The file.</param>
    /// <param name="options">Its options; <see cref="Options"/> where none are given.</param>
    /// <param name="hash">What every byte of the file, deflated as it is, is taken into; null where nobody asks what it holds.</param>
    /// <returns>The record, or null where the file holds null.</returns>
    /// <exception cref="JsonException">It does not inflate - cut short, or its bytes not those written -, or does not read as the record.</exception>
    public static T? ReadDeflated<T>(IFileSystem fileSystem, string path, JsonSerializerOptions? options = null, RunningHash? hash = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        using var stream = fileSystem.OpenRead(path);
        using var taken = hash is null ? stream : FileContentHash.Through(stream, hash);

        try
        {
            using var inflated = new GZipStream(taken, CompressionMode.Decompress, leaveOpen: true);
            var record = Parsed<T>(inflated, options);

            if (hash is not null)
            {
                // What stands after what it inflates to is of the file's bytes too.
                taken.CopyTo(Stream.Null);
            }

            return record;
        }
        catch (InvalidDataException ex)
        {
            throw new JsonException($"it does not inflate: {ex.Message.TrimEnd('.')}", ex);
        }
    }

    /// <summary>Whether <paramref name="stream"/>, a record that did not parse, holds zeros alone, or nothing: read again from its start, to its first other byte.</summary>
    private static bool IsZeros(Stream stream)
    {
        if (!stream.CanSeek)
        {
            return false;
        }

        _ = stream.Seek(0, SeekOrigin.Begin);
        var piece = new byte[16 * 1024];

        while (stream.Read(piece) is var read and > 0)
        {
            if (piece.AsSpan(0, read).ContainsAnyExcept((byte)0))
            {
                return false;
            }
        }

        return true;
    }

    private static T? Parsed<T>(Stream stream, JsonSerializerOptions? options)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(stream, options ?? Options);
        }
        catch (JsonException ex)
        {
            if (Placed(ex) is { } said)
            {
                throw Refused(ex, said);
            }

            throw;
        }
    }

    /// <summary>
    /// Reads a state file by its schema: the schema alone first, and then the file as the record, from the one open of it -
    /// so one of another schema is refused by its number, never for a member this build does not know.
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The file.</param>
    /// <param name="schema">The schema this build reads.</param>
    /// <param name="older">What one of a schema only a release up to 0.7.2 wrote is refused with (<see cref="Results.OlderRelease"/>); null for every other.</param>
    /// <returns>The record, or null where the file holds null.</returns>
    /// <exception cref="JsonException">It does not read as the record, or its schema is another.</exception>
    internal static T? ReadOfSchema<T>(IFileSystem fileSystem, string path, int schema, Func<int, string?> older)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(older);

        using var stream = fileSystem.OpenRead(path);

        SchemaAlone? said;

        try
        {
            said = JsonSerializer.Deserialize<SchemaAlone>(stream, Options);
        }
        catch (JsonException ex)
        {
            if (IsZeros(stream))
            {
                throw new ZerosException(ex, stream.Length == 0);
            }

            throw;
        }

        if (said is null)
        {
            return null;
        }

        if ((older(said.Schema) ?? said.Problem(schema)) is { } later)
        {
            throw new JsonException(later);
        }

        _ = stream.Seek(0, SeekOrigin.Begin);

        try
        {
            return JsonSerializer.Deserialize<T>(stream, Options);
        }
        catch (JsonException ex)
        {
            if (Placed(ex) is { } why)
            {
                throw Refused(ex, why);
            }

            throw;
        }
    }

    /// <summary><paramref name="refusal"/> raised again in <paramref name="said"/>, the words <see cref="Placed"/> gives it, standing where it stood.</summary>
    /// <param name="refusal">The refusal, as the serializer raised it.</param>
    /// <param name="said">What it says.</param>
    internal static JsonException Refused(JsonException refusal, string said)
        => new(said, refusal.Path, refusal.LineNumber, refusal.BytePositionInLine, refusal);

    /// <summary>
    /// What <paramref name="refusal"/> - a document read as a record and refused - says, with the place in the document it
    /// was met at, <c>{its words}, at {path}</c>, where the serializer knows the place and the words do not say it: the
    /// serializer says where only in its own words, so one raised by a record's own reading - its constructor's, a
    /// converter's, a member every writer writes left out, a list's null item - would otherwise name nothing a record of
    /// many entries or legs could be searched by. A value of the wrong form, a member nothing reads, one left out, a null and
    /// one written twice are said in the file's own words, never by the .NET type that would have held them
    /// (<see cref="Json.JsonRefusal.Worded"/>). Null where the words say the place already, or no place is known. The
    /// one wording of where such a refusal stands, for every reader of a record that says it.
    /// </summary>
    /// <param name="refusal">The refusal, as the serializer raised it.</param>
    public static string? Placed(JsonException refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);

        var worded = Json.JsonRefusal.Worded(refusal);
        var said = (worded ?? refusal.Message).TrimEnd('.');

        return refusal.Path is { } at && !said.Contains(at, StringComparison.Ordinal) ? $"{said}, at {at}" : worded;
    }

    /// <summary>
    /// Writes a state file whole and atomically, ending with a newline, serialized straight to the disk a little at a
    /// time: never made into one text first. A list of reference items is written whole before any of it reaches the disk,
    /// for the reason <see cref="Read"/> gives; a record that grows with what it describes is kept as lines instead
    /// (<see cref="WriteLines"/>). Its bytes are on the disk before it is in its place (<see cref="WholeFiles.WriteOnDisk"/>), so
    /// a power loss never leaves zeros where it was, which every later run would be refused by.
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="fileSystem">The file system it is written through.</param>
    /// <param name="path">The file.</param>
    /// <param name="record">The record.</param>
    /// <param name="cancellationToken">The stop of the work the record is written for, as <see cref="IFileSystem.WriteAtomic"/> takes it.</param>
    /// <param name="options">Its options; <see cref="Options"/> where none are given.</param>
    public static void Write<T>(IFileSystem fileSystem, string path, T record, CancellationToken cancellationToken, JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        fileSystem.WriteOnDisk(path, stream => Encode(stream, record, options), cancellationToken);
    }

    /// <summary>
    /// Writes a state file as <see cref="Write"/> does, deflated (gzip) as it is serialized: for a record there are thousands of, each larger than what it
    /// describes, that is read by this tool alone (<see cref="ReadDeflated"/>). What it holds is made again where it is lost, so it is the one
    /// record not put on the disk before it is in its place: one a power loss left without its bytes does not inflate.
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="fileSystem">The file system it is written through.</param>
    /// <param name="path">The file.</param>
    /// <param name="record">The record.</param>
    /// <param name="cancellationToken">The stop of the work the record is written for, as <see cref="IFileSystem.WriteAtomic"/> takes it.</param>
    /// <param name="options">Its options; <see cref="Options"/> where none are given.</param>
    /// <returns>The content hash of the file written (<see cref="FileContentHash"/>), as <see cref="ReadDeflated"/> takes it of the same bytes.</returns>
    public static string WriteDeflated<T>(IFileSystem fileSystem, string path, T record, CancellationToken cancellationToken, JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var content = string.Empty;

        fileSystem.WriteAtomic(
            path,
            stream =>
            {
                using var hash = FileContentHash.Running();
                using var taken = FileContentHash.Through(stream, hash);

                using (var deflated = new GZipStream(taken, CompressionLevel.Optimal, leaveOpen: true))
                {
                    Encode(deflated, record, options);
                }

                content = hash.Content();
            },
            cancellationToken);

        return content;
    }

    /// <summary>
    /// Whether the file at <paramref name="path"/> holds, deflated, what <see cref="WriteDeflated"/> would write of <paramref name="record"/>: the record is written once, each piece of it held against
    /// what the file inflates to, and nothing of the file is read as a record. False where the file does not inflate.
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The file.</param>
    /// <param name="record">The record.</param>
    /// <param name="options">Its options; <see cref="Options"/> where none are given.</param>
    public static bool HoldsDeflated<T>(IFileSystem fileSystem, string path, T record, JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        using var stream = fileSystem.OpenRead(path);
        using var inflated = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
        using var held = new HeldAgainst(inflated);

        try
        {
            Encode(held, record, options);
            return held.Same && inflated.ReadByte() < 0;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>Takes what is written to it, held piece by piece against what <paramref name="other"/> gives; nothing more of that is read once a piece is otherwise.</summary>
    private sealed class HeldAgainst(Stream other) : Stream
    {
        private readonly byte[] _read = new byte[16 * 1024];

        /// <summary>Whether all written so far is what the other gave.</summary>
        public bool Same { get; private set; } = true;

        /// <inheritdoc/>
        public override bool CanRead => false;

        /// <inheritdoc/>
        public override bool CanSeek => false;

        /// <inheritdoc/>
        public override bool CanWrite => true;

        /// <inheritdoc/>
        public override long Length => throw new NotSupportedException();

        /// <inheritdoc/>
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        /// <inheritdoc/>
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            while (Same && !buffer.IsEmpty)
            {
                var read = _read.AsSpan(0, Math.Min(buffer.Length, _read.Length));
                Same = other.ReadAtLeast(read, read.Length, throwOnEndOfStream: false) == read.Length && buffer.StartsWith(read);
                buffer = buffer[read.Length..];
            }
        }

        /// <inheritdoc/>
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        /// <inheritdoc/>
        public override void Flush()
        {
        }

        /// <inheritdoc/>
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        /// <inheritdoc/>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        /// <inheritdoc/>
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    /// <summary>
    /// What a state file of <paramref name="record"/> holds, written into <paramref name="stream"/> as <see cref="Write"/>
    /// writes it, ending with a newline: the one form, for a writer that puts the file in place by another way - one never
    /// following a link (<see cref="UnfollowedFiles.Write"/>).
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="stream">Where it is written.</param>
    /// <param name="record">The record.</param>
    /// <param name="options">Its options; <see cref="Options"/> where none are given.</param>
    public static void Encode<T>(Stream stream, T record, JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        JsonSerializer.Serialize(stream, record, options ?? Options);
        stream.WriteByte((byte)'\n');
    }

    /// <summary>Reads a state file of lines (<see cref="JsonLineReader"/>), one line at a time, as <paramref name="read"/> takes them.</summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The file.</param>
    /// <param name="read">Reads the record from the file's lines, each by its number.</param>
    /// <returns>The record.</returns>
    /// <exception cref="JsonException">A line does not read as the record says it is.</exception>
    public static T ReadLines<T>(IFileSystem fileSystem, string path, Func<JsonLineReader, T> read)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(read);

        using var lines = FileLines.Read(fileSystem, path).GetEnumerator();
        return read(new JsonLineReader(lines));
    }

    /// <summary>
    /// The records of a log a writer appends to a line at a time (<see cref="Agents.AppendLog"/>), each whole line one
    /// record read by <see cref="LineOptions"/>, read a line at a time: what is not whole at the log's end, by the one rule of it
    /// (<see cref="LogLines"/>) - half an append, a whole record whose line feed never reached the disk, or what a power loss
    /// left, from its first NUL on - is set aside and given back, never read as a record and never repaired. None where there is
    /// no file.
    /// </summary>
    /// <typeparam name="T">What each line holds.</typeparam>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The log.</param>
    /// <param name="problem">Why a record read does not stand where it does, given the records before it; null where it does.</param>
    /// <param name="refused">The refusal of a whole line that is no record, by its number from 1 and why - where in the line, where the serializer knows it (<see cref="Placed"/>).</param>
    /// <param name="batched">Whether the log's lines are put on the disk a batch at a time (<see cref="Agents.AppendLog.Open(IFileSystem, string, bool)"/>).</param>
    /// <returns>Each record in order, and the torn line set aside where there was one - up to its NUL, and holding it, where a NUL began it.</returns>
    public static (IReadOnlyList<T> Records, string? Torn) ReadLog<T>(IFileSystem fileSystem, string path, Func<T, IReadOnlyList<T>, string?> problem, Func<int, string, Exception> refused, bool batched = false)
    {
        ArgumentNullException.ThrowIfNull(problem);

        var records = new List<T>();

        foreach (var read in EachOfLog<T>(fileSystem, path, refused, batched: batched))
        {
            if (read.Torn is not null)
            {
                return (records, read.Torn);
            }

            if (problem(read.Record!, records) is { } why)
            {
                throw refused(read.Whole.Lines, why);
            }

            records.Add(read.Record!);
        }

        return (records, null);
    }

    /// <summary>
    /// The records of a log one at a time, as they are asked for, each with where its line ends - what <see cref="ReadLog"/>
    /// gives whole - or of a part of it alone: those from <paramref name="from"/> on, which a reader that kept where it
    /// stopped goes on from, and those up to byte <paramref name="through"/>, which the record that names the log says its
    /// lines go to. The rest of the log is not read, a line past <paramref name="through"/> is never told of, and none is
    /// torn before it. A reader that folds the records holds one at a time, however long the log.
    /// </summary>
    /// <typeparam name="T">What each line holds.</typeparam>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The log.</param>
    /// <param name="refused">The refusal of a whole line that is no record, by its number in the log from 1 and why.</param>
    /// <param name="from">Where the reading begins, as an earlier reading gave it; the log's start where none is given.</param>
    /// <param name="through">The byte the last line read ends at; null reads to the log's end.</param>
    /// <param name="batched">Whether the log's lines are put on the disk a batch at a time (<see cref="Agents.AppendLog.Open(IFileSystem, string, bool)"/>).</param>
    /// <param name="given">Takes each piece of the log's bytes as it is read (<see cref="LogLines.Read"/>); null where none does.</param>
    /// <returns>Each record in order; last, where one was set aside, the torn line.</returns>
    /// <exception cref="LogCutException">No line of the log ends at <paramref name="from"/> or at <paramref name="through"/> - or, where either names any of its bytes, it is not there (<see cref="LogCutException.Missing"/>).</exception>
    public static IEnumerable<LogRecord<T>> EachOfLog<T>(IFileSystem fileSystem, string path, Func<int, string, Exception> refused, LogPlace from = default, long? through = null, bool batched = false, LogBytesGiven? given = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(refused);

        // A log that is not there holds nothing; one whose lines are said to be there is refused as gone by its opening.
        return from == default && through is null or 0 && fileSystem.KindOf(path) != PathKind.File
            ? []
            : Records<T>(LogLines.Read(fileSystem, path, from, through, batched, given), refused);
    }

    /// <summary>
    /// The records of the log open in <paramref name="file"/> from its start up to byte <paramref name="through"/>, one at a
    /// time, read through what is open (<see cref="LogLines.ReadOpen"/>), never by a second open of its path.
    /// </summary>
    /// <typeparam name="T">What each line holds.</typeparam>
    /// <param name="file">The log, open.</param>
    /// <param name="path">The log's path, for what a refusal names.</param>
    /// <param name="refused">The refusal of a whole line that is no record, by its number in the log from 1 and why.</param>
    /// <param name="through">The byte the last line read ends at.</param>
    /// <returns>Each record in order.</returns>
    /// <exception cref="LogCutException">No line of the log ends at <paramref name="through"/>.</exception>
    internal static IEnumerable<LogRecord<T>> EachOfOpenLog<T>(IAppendFile file, string path, Func<int, string, Exception> refused, long through)
        => Records<T>(LogLines.ReadOpen(file, path, through), refused);

    /// <summary>The records <paramref name="lines"/> hold, as <see cref="EachOfLog"/> gives them.</summary>
    private static IEnumerable<LogRecord<T>> Records<T>(IEnumerable<LogLine> lines, Func<int, string, Exception> refused)
    {
        // A line at a time: a log grows with what writes it.
        foreach (var line in lines)
        {
            if (line.Kind == LogLineKind.Damaged)
            {
                throw refused(line.Whole.Lines + 1, LogLines.Damage);
            }

            if (line.Kind == LogLineKind.SetAside)
            {
                yield return LogRecord<T>.SetAside(line.Text, line.Whole);
                yield break;
            }

            T? read;

            // A record of many kinds whose line names none, or not first, is no more one than a line that is no JSON; a line
            // its record's own reading refuses says where in it, as a whole record's refusal does (Placed).
            try
            {
                read = JsonSerializer.Deserialize<T>(line.Text.TrimEnd('\r'), LineOptions);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                throw refused(line.Whole.Lines, (ex is JsonException json ? Placed(json) : null) ?? ex.Message.TrimEnd('.'));
            }

            if (read is null)
            {
                throw refused(line.Whole.Lines, "it holds null");
            }

            yield return LogRecord<T>.Of(read, line.Whole);
        }
    }

    /// <summary>Writes a state file as lines (<see cref="JsonLineWriter"/>), whole, atomically and on the disk as <see cref="Write"/> does, as <paramref name="write"/> gives them.</summary>
    /// <param name="fileSystem">The file system it is written through.</param>
    /// <param name="path">The file.</param>
    /// <param name="write">Writes the record's lines, each value on one of its own.</param>
    /// <param name="cancellationToken">The stop of the work the record is written for, as <see cref="IFileSystem.WriteAtomic"/> takes it.</param>
    public static void WriteLines(IFileSystem fileSystem, string path, Action<JsonLineWriter> write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(write);

        fileSystem.WriteOnDisk(path, stream => write(new JsonLineWriter(stream)), cancellationToken);
    }
}

/// <summary>
/// A record that holds nothing but zeros, or no byte at all: a file is in its place before its bytes are on the disk, so that is
/// what a power cut left of one a release before this one wrote (<see cref="WholeFiles.WriteOnDisk"/>), each file system in its way - no record is written empty. Nothing it held can be read back, which
/// is what whoever is told to remove it asks first.
/// </summary>
/// <param name="unread">How its reader refused it.</param>
/// <param name="empty">Whether it holds no byte at all.</param>
internal sealed class ZerosException(JsonException unread, bool empty)
    : JsonException($"{(empty ? "it is empty" : "it holds nothing but zeros")}: a power cut came before what was written had reached the disk, and nothing it held is left to read", unread)
{
    /// <summary>Whether it holds no byte at all.</summary>
    public bool Empty { get; } = empty;
}
