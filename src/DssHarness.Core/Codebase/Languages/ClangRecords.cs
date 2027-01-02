using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>A unit to read: a file as one way of compiling it reads it, however many targets, configurations and build directories compile it so.</summary>
/// <param name="Key">What names it: its question, the clang asked, and what reads the files and its answer, digested.</param>
/// <param name="Question">What clang is asked.</param>
/// <param name="Targets">What it is compiled for, each once: a build directory, a configuration and a target.</param>
internal sealed record ClangUnitAsked(string Key, ClangQuestion Question, IReadOnlySet<string> Targets);

/// <summary>Where what a unit says of one graph file is kept.</summary>
/// <param name="Path">The file.</param>
/// <param name="Share">What names what it says (<see cref="ClangShare"/>), which every unit that reads the file alike shares.</param>
/// <param name="Opens">What names the symbols that leaves open (<see cref="ClangShare.Opens"/>); empty where it leaves none.</param>
/// <param name="Bodies">What names the bodies it holds for units that read the file otherwise (<see cref="ClangShare.Bodies"/>); empty where it holds none.</param>
internal sealed record ClangKeptShare(string Path, string Share, string Opens, string Bodies);

/// <summary>What a unit came to, beside what it says of each file: all that is read of every unit, however many there are.</summary>
/// <param name="Stands">What it was read of, digested; empty of one that stands for nothing, which is asked again at the next sync.</param>
/// <param name="Main">The graph's path of the file it compiles; empty where that is none of the graph's, as one a build writes.</param>
/// <param name="Targets">What it is compiled for.</param>
internal sealed record ClangUnitRecord(string Stands, string Main, IReadOnlySet<string> Targets)
{
    /// <summary>Why it is left out; null of one that is not.</summary>
    public string? Problem { get; init; }

    /// <summary>Why it is, where it is.</summary>
    public ClangFailure Failure { get; init; }

    /// <summary>Each of the graph's files clang read, by its path from the root.</summary>
    public IReadOnlyList<string> Read { get; init; } = [];

    /// <summary>What names the list of every other file it read, whole paths, which units that read the same ones share; empty where it read none.</summary>
    public string Outside { get; init; } = string.Empty;

    /// <summary>What each <c>#include</c> clang found no file for names.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];

    /// <summary>What a graph file it read asks for by <c>__has_include</c>, found or not: a file that comes or goes by that name may have it read another way.</summary>
    public IReadOnlyList<string> Asked { get; init; } = [];

    /// <summary>What any other file it read asks for so: the tree may give it one, as a fetched library asks for the project's own settings.</summary>
    public IReadOnlyList<string> AskedOutside { get; init; } = [];

    /// <summary>Each name it read a graph file by that is not the file's own path, from the root where it is below that, with the file: a link on the way may come to lead to another, and neither file move.</summary>
    public IReadOnlyList<(string Name, string Path)> Links { get; init; } = [];

    /// <summary>The C++20 module its file gives; empty of every other.</summary>
    public string Module { get; init; } = string.Empty;

    /// <summary>Each module its file takes in, with the graph's path of the file that gives it; empty where none is told.</summary>
    public IReadOnlyList<(ClangModuleNamed Named, string Path)> Takes { get; init; } = [];

    /// <summary>What the modules it takes in were read of, digested (<see cref="ClangModules.Through"/>); empty where it takes in none.</summary>
    public string Through { get; init; } = string.Empty;

    /// <summary>Which module it takes in could not be made, and why, where it is left out for that: said of each that takes in what this one gives.</summary>
    public string? Cause { get; init; }

    /// <summary>What it says of each graph file it read.</summary>
    public IReadOnlyList<ClangKeptShare> Shares { get; init; } = [];

    /// <summary>Each body it holds that others may name.</summary>
    public IReadOnlyList<ClangDefines> Defines { get; init; } = [];

    /// <summary>What gives suites their cases in it.</summary>
    public IReadOnlyList<ClangGives> Gives { get; init; } = [];

    /// <summary>Each suite a test of its files is of, with the file.</summary>
    public IReadOnlyList<(string Suite, string Path)> Suites { get; init; } = [];

    /// <summary>Each of its files that holds what may be a test.</summary>
    public IReadOnlyList<string> Tests { get; init; } = [];

    /// <summary>Each of its files that holds what runs around every test of a program (<see cref="ClangBinding.IsAround"/>).</summary>
    public IReadOnlyList<string> Around { get; init; } = [];

    /// <summary>The graph's files it read, or, of one that read none, the one it compiles.</summary>
    public IEnumerable<string> Files => Shares.Select(share => share.Path).Concat(Problem is null ? [] : Read).Concat(Main.Length > 0 ? [Main] : []).Distinct(StringComparer.Ordinal);
}

/// <summary>
/// What is kept of each unit clang read, in the folder the resolver has of a tree. Each unit has a record of its own, named by its
/// key: what it was read of, why clang left it out, and by name what it says of each file, which is kept once by its content
/// however many units say it. What a record names is written before it is, so whoever stops leaves the record that stood or
/// the new one, whole; and what no record names is taken out. A unit whose files stand as they did is not read again.
/// </summary>
/// <param name="files">Reads and writes them.</param>
/// <param name="tree">The tree.</param>
/// <param name="languages">The languages the resolver binds.</param>
internal sealed class ClangRecords(IFileSystem files, CodeGraphTree tree, IReadOnlyList<string> languages)
{
    private readonly string _units = Path.Combine(tree.Place, "units");
    private readonly string _shares = Path.Combine(tree.Place, "shares");
    private readonly CodeGraphTreeRoot _root = CodeGraphTreeRoot.Of(files, tree.Root);
    private readonly ClangTreeFiles _files = new(files, tree.Root, tree.Entries.Keys);
    private readonly Dictionary<string, string> _standing = new(StringComparer.Ordinal);
    private readonly Lazy<ILookup<string, string>> _named = new(() => Work.Each(tree.Entries.Keys).Order(StringComparer.Ordinal).ToLookup(path => path[(path.LastIndexOf('/') + 1)..], StringComparer.OrdinalIgnoreCase));

    /// <summary>The files the graph links of what clang binds.</summary>
    private readonly IReadOnlySet<string> _linked = tree.Linked(languages);

    /// <summary>What was made and is not written, or was written by this, by its name.</summary>
    private readonly Dictionary<string, byte[]> _made = new(StringComparer.Ordinal);

    /// <summary>Told of each share and list of open symbols read or written, by its name, and of each record: what a test counts the work by.</summary>
    internal Action<string, string, long> Touching { get; init; } = (_, _, _) => { };

    /// <summary>The languages it is of.</summary>
    internal IReadOnlyList<string> Languages { get; } = languages;

    /// <summary>
    /// The path from the tree's root of the file <paramref name="unit"/> compiles, however the build writes it (<see cref="ClangTreeFiles"/>), null of one outside it; and why that could not be told, the path then the
    /// one the build's text says: a problem of that unit alone, never of every other.
    /// </summary>
    internal (string? Path, string? Problem) MainOf(ClangUnitAsked unit)
    {
        try
        {
            return (_files.Of(unit.Question.File).Path, null);
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return (_root.PathOf(unit.Question.File), KnownCauses.Words(ex));
        }
    }

    /// <summary>Every path the build may name the tree's file <paramref name="path"/> by (<see cref="CodeGraphTreeRoot.PathsOf"/>).</summary>
    internal IEnumerable<string> PathsOf(string path) => _root.PathsOf(path);

    /// <summary>
    /// Tells whether a record's unit may be read another way: it reads one of <paramref name="moved"/>, which hold another text, or a file that bears the name of one of <paramref name="comeOrGone"/>, or
    /// one of its files asks for one of that name, for what comes may be found first, and what goes may have hidden another.
    /// </summary>
    internal Func<ClangUnitRecord, bool> MovedBy(IReadOnlyCollection<string> moved, IEnumerable<string> comeOrGone)
    {
        var paths = moved.ToHashSet(StringComparer.Ordinal);
        var names = comeOrGone.Select(NameOfFile).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return record => record.Read.Concat(record.Files).Any(path => paths.Contains(path) || names.Contains(NameOfFile(path)))
            || record.Missing.Concat(record.Asked).Concat(record.AskedOutside).Any(sought => names.Contains(NameOfFile(sought)))
            || (names.Count > 0 && (OutsideOf(record.Outside) is not { } outside || names.Overlaps(outside.Names)));
    }

    /// <summary>Whether any record is kept.</summary>
    internal bool Any() => files.IsDirectoryOrUnlooked(_units) && files.EnumerateFiles(_units, recursive: false).Any();

    /// <summary>Each record kept, by its unit's key; null for one that does not read.</summary>
    internal IReadOnlyDictionary<string, ClangUnitRecord?> Kept()
    {
        var kept = new Dictionary<string, ClangUnitRecord?>(StringComparer.Ordinal);

        if (files.IsDirectoryOrUnlooked(_units))
        {
            foreach (var path in files.EnumerateFiles(_units, recursive: false))
            {
                Work.Step();
                kept[Path.GetFileNameWithoutExtension(path)] = Of(path, RecordOf);
            }
        }

        return kept;
    }

    /// <summary>Whether all <paramref name="record"/>, kept of <paramref name="unit"/>, was read of stands as it did.</summary>
    internal bool IsStanding(ClangUnitAsked unit, ClangUnitRecord record) => record.Stands.Length > 0 && record.Stands == StandingOf(unit.Question, record);

    /// <summary>
    /// What the file <paramref name="unit"/> compiles says of modules: as <paramref name="record"/> kept it, which stands, where that was read of the file; else by <paramref name="textOf"/>, handed the file's path from the root, null of one outside it. None
    /// of a file of C, of one that does not read, and of one no option of which is let through, which is never read.
    /// </summary>
    internal ClangModuleText ModulesOf(ClangUnitAsked unit, ClangUnitRecord? record, Func<string?, string?> textOf)
    {
        if (record is { Main.Length: > 0 } && record.Read.Contains(record.Main, StringComparer.Ordinal))
        {
            return new(record.Module, [.. record.Takes.Select(taken => taken.Named)]);
        }

        if (unit.Question.File.EndsWith(".c", StringComparison.Ordinal))
        {
            return ClangModuleText.None;
        }

        string? text;

        try
        {
            text = textOf(MainOf(unit).Path);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is LinkCycleException)
        {
            return ClangModuleText.None;
        }

        if (text is null || !(text.Contains("import", StringComparison.Ordinal) || text.Contains("module", StringComparison.Ordinal)))
        {
            return ClangModuleText.None;
        }

        using var code = CodeText.Of(text);
        var said = CFamilyReading.ModulesOf(code);
        return unit.Question.Refused is null ? said : said with { Takes = [] };
    }

    /// <summary>What is kept of a file by the name <paramref name="share"/>; null where nothing whole is, whose units are asked again.</summary>
    internal ClangShare? ShareOf(string share) => Held("read", share, ClangShare.Read);

    /// <summary>The open symbols kept by the name <paramref name="opens"/>; null where nothing whole is.</summary>
    internal IReadOnlyList<string>? OpensOf(string opens) => opens.Length == 0 ? [] : Held("read", opens, ClangShare.Texts);

    /// <summary>The bodies kept by the name <paramref name="bodies"/>; null where nothing whole is.</summary>
    internal IReadOnlyList<(string Symbol, string Node)>? BodiesOf(string bodies) => bodies.Length == 0 ? [] : Held("read", bodies, ClangShare.BodiesOf);

    private T? Held<T>(string what, string name, Func<JsonPart, T?> read)
        where T : class
    {
        Work.Step();

        if (_made.TryGetValue(name, out var made))
        {
            return read(JsonDepth.ParseDocument(Encoding.UTF8.GetString(Inflated(made)!)).RootElement);
        }

        var path = PathOfShare(name);

        try
        {
            var kept = files.ReadAllBytes(path);
            Touching(what, name, kept.Length);
            var bytes = Inflated(kept);

            if (bytes is not null && NameOf(bytes) == name)
            {
                return read(JsonDepth.ParseDocument(Encoding.UTF8.GetString(bytes)).RootElement);
            }

            // Written again once its unit is.
            files.DeleteFile(path);
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || IsUnread(ex))
        {
            return null;
        }
    }

    /// <summary>What <paramref name="read"/> makes of the record at <paramref name="path"/>; null where it does not read, and is written over.</summary>
    private T? Of<T>(string path, Func<JsonPart, T?> read)
        where T : class
    {
        try
        {
            return read(JsonDepth.ParseDocument(files.ReadAllText(path)).RootElement);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || IsUnread(ex))
        {
            return null;
        }
    }

    private static bool IsUnread(Exception ex) => ex is JsonException or FormatException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException;

    /// <summary>
    /// Of each of <paramref name="reads"/>, whether each graph file of it held what the tree lists: clang reads a file by its
    /// path, some time after the tree was listed. A unit that read one otherwise is bound by what clang read and kept as standing for
    /// nothing, so it is read again.
    /// </summary>
    /// <param name="reads">Of each unit, each graph file it read, by its path from the root, and what that held, digested.</param>
    /// <param name="cancellationToken">Stops it.</param>
    internal async Task<IReadOnlyList<bool>> ReadAsListedAsync(IReadOnlyList<IReadOnlyList<(string File, string Content)>> reads, CancellationToken cancellationToken)
    {
        var held = new Dictionary<string, (FileStanding? Seen, string? Content)>(StringComparer.Ordinal);

        foreach (var file in reads.SelectMany(read => read).Select(read => read.File))
        {
            if (!held.ContainsKey(file))
            {
                Work.Step();
                var whole = Path.Combine(tree.Root, file);
                held[file] = (files.StandingOf(whole), await FileContentHash.OfFileAsync(files, whole, cancellationToken).ConfigureAwait(false));
            }
        }

        bool AsRead(IReadOnlyList<(string File, string Content)> read) => read.All(one => held[one.File].Content == one.Content);

        Task<bool> ListedAsync(IEnumerable<string> paths)
            => tree.ListedStillAsync is { } listed
                ? listed([.. paths.Where(tree.Entries.ContainsKey).Select(path => (Path.Combine(tree.Root, path), held[path].Seen))], cancellationToken)
                : Task.FromResult(true);

        // Asked of all of them at once, and of each alone only where one moved meanwhile.
        if (await ListedAsync(held.Keys).ConfigureAwait(false))
        {
            return [.. reads.Select(AsRead)];
        }

        var moved = new HashSet<string>(StringComparer.Ordinal);

        foreach (var path in held.Keys)
        {
            if (!await ListedAsync([path]).ConfigureAwait(false))
            {
                _ = moved.Add(path);
            }
        }

        return [.. reads.Select(read => AsRead(read) && !read.Any(one => moved.Contains(one.File)))];
    }

    /// <summary>
    /// The record of <paramref name="unit"/> that came to <paramref name="answer"/>, standing for nothing yet
    /// (<see cref="Stood"/>); what it says of each file, <paramref name="shared"/>, held by its name.
    /// </summary>
    internal ClangUnitRecord Made(ClangUnitAsked unit, ClangAnswer answer, ClangShared? shared)
    {
        var (read, trees) = answer.Unit is { } said ? (said.Files, said.Trees) : (answer.Read, answer.Trees);

        var (path, untold) = MainOf(unit);

        return new(string.Empty, path is { } main && (_linked.Contains(main) || trees.Contains(main)) ? main : string.Empty, unit.Targets)
        {
            Problem = answer.Problem ?? untold,
            Failure = answer.Problem is null && untold is not null ? ClangFailure.Unanswered : answer.Failure,
            Read = [.. trees.Where(own => own.Length > 0)],
            Outside = read.Where((_, file) => trees[file].Length == 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() is { Count: > 0 } outside ? Hold(writer => ClangShare.WriteTexts(writer, outside)) : string.Empty,
            Missing = answer.Missing,
            Asked = answer.Asked,
            AskedOutside = answer.AskedOutside,
            Links = [.. answer.Links.Select(link => (Name: link.Key.StartsWith(tree.Root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? link.Key[(tree.Root.Length + 1)..] : link.Key, link.Value)).OrderBy(link => link.Name, StringComparer.Ordinal)],
            Shares = [.. (shared?.Shares ?? []).Select(share => new ClangKeptShare(share.Path, Hold(share.Share.Write), share.Share.Opens() is { Count: > 0 } opens ? Hold(writer => ClangShare.WriteTexts(writer, opens)) : string.Empty, share.Share.Bodies.Count > 0 ? Hold(share.Share.WriteBodies) : string.Empty))],
            Defines = shared?.Defines ?? [],
            Gives = shared?.Gives ?? [],
            Suites = [.. (shared?.Shares ?? []).SelectMany(share => share.Share.References.SelectMany(reference => reference.Suites).Distinct(StringComparer.Ordinal).Select(suite => (suite, share.Path)))],
            Tests = shared?.Tests ?? [],
            Around = shared?.Around ?? [],
        };
    }

    /// <summary><paramref name="record"/> of <paramref name="unit"/>, standing for all it was read of.</summary>
    internal ClangUnitRecord Stood(ClangUnitAsked unit, ClangUnitRecord record)
        => record with { Stands = record.Links.All(link => LeadsTo(link.Name) == link.Path) ? StandingOf(unit.Question, record) : string.Empty };

    /// <summary>The tree's file <paramref name="name"/> leads to now; where that could not be told, why, which is no file's path.</summary>
    private string LeadsTo(string name)
    {
        try
        {
            return _files.Of(Path.Combine(tree.Root, name)) is { Stands: true, Path: { } path } ? path : string.Empty;
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return KnownCauses.Words(ex);
        }
    }

    /// <summary>Whether any of the tree's files <paramref name="record"/> was read of is no longer what the tree lists: asked once a program read them again.</summary>
    internal async Task<bool> IsMovedAsync(ClangUnitRecord record, CancellationToken cancellationToken)
        => tree.ListedStillAsync is { } listed
            && !await listed([.. record.Read.Where(tree.Entries.ContainsKey).Select(path => Path.Combine(tree.Root, path)).Select(path => (path, files.StandingOf(path)))], cancellationToken).ConfigureAwait(false);

    private string Hold(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();

        using (var writer = new Utf8JsonWriter(stream, JsonDepth.Writer))
        {
            write(writer);
        }

        var bytes = stream.ToArray();
        var name = NameOf(bytes);
        _made[name] = Deflated(bytes);
        return name;
    }

    /// <summary><paramref name="bytes"/> as a share is held and kept, deflated: it says the same names on every line.</summary>
    private static byte[] Deflated(byte[] bytes)
    {
        using var held = new MemoryStream();

        using (var deflating = new GZipStream(held, CompressionLevel.Fastest, leaveOpen: true))
        {
            deflating.Write(bytes);
        }

        return held.ToArray();
    }

    /// <summary>What <paramref name="kept"/> holds (<see cref="Deflated"/>); null where it is not what was deflated.</summary>
    private static byte[]? Inflated(byte[] kept)
    {
        using var inflating = new GZipStream(new MemoryStream(kept), CompressionMode.Decompress);
        using var held = new MemoryStream();

        try
        {
            inflating.CopyTo(held);
        }
        catch (InvalidDataException)
        {
            return null;
        }

        return held.ToArray();
    }

    private static string NameOf(byte[] bytes) => FileContentHash.HalfOf(FileContentHash.Of(bytes));

    /// <summary>
    /// Writes each of <paramref name="records"/> <paramref name="before"/> does not hold as it is, what it names first, and takes out the
    /// record of each unit there is no longer, with what no record names any more: of what is before alone, or, where
    /// <paramref name="whole"/>, of all that stands there.
    /// </summary>
    internal void Write(IReadOnlyDictionary<string, ClangUnitRecord> records, IReadOnlyDictionary<string, ClangUnitRecord?> before, bool whole, CancellationToken cancellationToken)
    {
        var written = records.Where(record => !ReferenceEquals(before.GetValueOrDefault(record.Key), record.Value)).ToList();
        var gone = before.Keys.Where(key => !records.ContainsKey(key)).ToList();

        if (written.Count > 0)
        {
            files.CreateDirectory(_units);
            files.CreateDirectory(_shares);
        }

        WriteShares(written.SelectMany(record => NamesOf(record.Value)).Distinct(StringComparer.Ordinal), cancellationToken);

        foreach (var (key, record) in written)
        {
            Work.Step();
            var length = 0L;
            files.WriteAtomic(
                PathOfRecord(key),
                stream =>
                {
                    using var writer = new Utf8JsonWriter(stream, JsonDepth.Writer);
                    Write(writer, record);
                    writer.Flush();
                    length = writer.BytesCommitted;
                },
                cancellationToken);
            Touching("write", key, length);
        }

        foreach (var key in gone)
        {
            files.DeleteFile(PathOfRecord(key));
        }

        var left = whole ? files.IsDirectoryOrUnlooked(_shares) ? files.EnumerateFiles(_shares, recursive: false).Select(path => Path.GetFileNameWithoutExtension(path)).ToHashSet(StringComparer.Ordinal) : []
            : written.Select(record => record.Key).Concat(gone).Select(before.GetValueOrDefault).OfType<ClangUnitRecord>().SelectMany(NamesOf).ToHashSet(StringComparer.Ordinal);

        if (left.Count == 0)
        {
            return;
        }

        left.ExceptWith(records.Values.SelectMany(NamesOf));

        foreach (var name in left)
        {
            files.DeleteFile(PathOfShare(name));
        }
    }

    /// <summary>Writes what was made of each of <paramref name="names"/> that is not kept yet.</summary>
    private void WriteShares(IEnumerable<string> names, CancellationToken cancellationToken)
    {
        foreach (var name in names)
        {
            Work.Step();

            if (_made.TryGetValue(name, out var bytes) && !files.IsFileOrUnlooked(PathOfShare(name)))
            {
                Touching("write", name, bytes.Length);
                files.WriteAtomic(PathOfShare(name), stream => stream.Write(bytes), cancellationToken);
            }
        }
    }

    private static IEnumerable<string> NamesOf(ClangUnitRecord record) => record.Shares.SelectMany(share => new[] { share.Share, share.Opens, share.Bodies }).Append(record.Outside).Where(name => name.Length > 0);

    private static void Write(Utf8JsonWriter writer, ClangUnitRecord record)
    {
        writer.WriteStartObject();
        writer.WriteString("stands", record.Stands);
        writer.WriteString("main", record.Main);

        if (record.Problem is { } problem)
        {
            writer.WriteString("problem", problem);
            writer.WriteNumber("failure", (int)record.Failure);
        }

        if (record.Cause is { } cause)
        {
            writer.WriteString("cause", cause);
        }

        writer.WriteString("module", record.Module);
        writer.WriteString("through", record.Through);
        ClangUnit.WriteTexts(writer, "targets", record.Targets.Order(StringComparer.Ordinal));
        ClangUnit.WriteTexts(writer, "read", record.Read);
        writer.WriteString("outside", record.Outside);
        ClangUnit.WriteTexts(writer, "missing", record.Missing);
        ClangUnit.WriteTexts(writer, "asked", record.Asked);
        ClangUnit.WriteTexts(writer, "askedOutside", record.AskedOutside);
        ClangUnit.WriteTexts(writer, "tests", record.Tests);
        ClangUnit.WriteTexts(writer, "around", record.Around);
        Rows("links", record.Links.Select(link => new[] { link.Name, link.Path }));
        Rows("takes", record.Takes.Select(taken => new[] { taken.Named.Name, taken.Named.Line.ToString(CultureInfo.InvariantCulture), taken.Path }));
        Rows("shares", record.Shares.Select(share => new[] { share.Path, share.Share, share.Opens, share.Bodies }));
        Rows("defines", record.Defines.Select(defines => new[] { defines.Symbol, defines.Node, defines.Path }));
        Rows("gives", record.Gives.Select(gives => new[] { gives.Suite, gives.Node }));
        Rows("suites", record.Suites.Select(suite => new[] { suite.Suite, suite.Path }));
        writer.WriteEndObject();

        void Rows(string name, IEnumerable<string[]> rows)
        {
            writer.WriteStartArray(name);

            foreach (var row in rows)
            {
                ClangShare.WriteTexts(writer, row);
            }

            writer.WriteEndArray();
        }
    }

    private static ClangUnitRecord RecordOf(JsonPart record)
    {
        return new(ClangShare.Text(record.GetProperty("stands")), ClangShare.Text(record.GetProperty("main")), ClangUnit.TextsOf(record, "targets").ToHashSet(StringComparer.Ordinal))
        {
            Problem = record.TryGetProperty("problem", out var problem) ? ClangShare.Text(problem) : null,
            Failure = record.TryGetProperty("failure", out var failure) ? (ClangFailure)failure.GetInt32() : default,
            Cause = record.TryGetProperty("cause", out var cause) ? ClangShare.Text(cause) : null,
            Module = ClangShare.Text(record.GetProperty("module")),
            Through = ClangShare.Text(record.GetProperty("through")),
            Takes = [.. Rows("takes").Select(row => (new ClangModuleNamed(row[0], int.Parse(row[1], CultureInfo.InvariantCulture)), row[2]))],
            Read = ClangUnit.TextsOf(record, "read"),
            Outside = ClangShare.Text(record.GetProperty("outside")),
            Missing = ClangUnit.TextsOf(record, "missing"),
            Asked = ClangUnit.TextsOf(record, "asked"),
            AskedOutside = ClangUnit.TextsOf(record, "askedOutside"),
            Tests = ClangUnit.TextsOf(record, "tests"),
            Around = ClangUnit.TextsOf(record, "around"),
            Links = [.. Rows("links").Select(row => (row[0], row[1]))],
            Shares = [.. Rows("shares").Select(row => new ClangKeptShare(row[0], row[1], row[2], row[3]))],
            Defines = [.. Rows("defines").Select(row => new ClangDefines(row[0], row[1], row[2]))],
            Gives = [.. Rows("gives").Select(row => new ClangGives(row[0], row[1]))],
            Suites = [.. Rows("suites").Select(row => (row[0], row[1]))],
        };

        IEnumerable<IReadOnlyList<string>> Rows(string name) => record.GetProperty(name).EnumerateArray().Select(ClangShare.Texts);
    }

    /// <summary>
    /// What an answer is of, digested: each file clang read - one of the tree's by its content, its language and whether the graph links it,
    /// since what clang is told of the graph is what it says, any other by how it stands - and,
    /// since a file that comes may be found before one that was read, which files of the tree bear the name of one that was. Of an
    /// <c>#include</c> clang found nothing for, and of what a file asks for by <c>__has_include</c>, the files of the tree that bear that name too, and how the name stands in each
    /// directory clang looks in, by the unit's options and by where it found the others. Empty, as of nothing, where what it read
    /// outside the tree is not kept whole.
    /// </summary>
    private string StandingOf(ClangQuestion question, ClangUnitRecord record)
    {
        if (OutsideOf(record.Outside) is not { } outside)
        {
            return string.Empty;
        }

        List<string> sought = [.. record.Missing.Union(record.Asked, StringComparer.Ordinal)];
        var looked = sought.Count == 0 ? []
            : question.Included().Concat(outside.Directories).Concat(record.Read.Select(file => Path.GetDirectoryName(Path.Combine(tree.Root, file)))).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        return Digest(record.Read.Select(Standing)
            .Append(outside.Stands)
            .Concat(record.Links.Select(link => $"{link.Name}\0{LeadsTo(link.Name)}"))
            .Concat(Bearing(record.Read.Concat(sought).Concat(record.AskedOutside)))
            .Concat(sought.SelectMany(missing => looked.Select(directory => Standing(Path.Combine(directory, missing))))));
    }

    /// <summary>The files of the tree that bear the name of any of <paramref name="files"/>.</summary>
    private IEnumerable<string> Bearing(IEnumerable<string> files) => files.Select(NameOfFile).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).SelectMany(name => _named.Value[name]);

    private static string NameOfFile(string file) => file[(file.LastIndexOfAny(['/', '\\']) + 1)..];

    /// <summary>The first <c>#include</c> of <paramref name="record"/> clang found nothing for, and whether a file of the tree bears that name; null of none.</summary>
    internal (string File, bool Held)? Lacks(ClangUnitRecord record) => record.Missing.Count > 0 ? (record.Missing[0], _named.Value[NameOfFile(record.Missing[0])].Any()) : null;

    /// <summary>Each file that is none of the graph's of the list <paramref name="outside"/> names (<see cref="ClangUnitRecord.Outside"/>), whole; none where it does not read, whose units are asked again.</summary>
    internal IReadOnlyList<string> OutsideFiles(string outside) => OutsideOf(outside)?.Files ?? [];

    /// <summary>How the files outside the tree kept by the name <paramref name="outside"/> stand, and the directories they are in: told once, however many units read them; null where the list is not kept whole.</summary>
    private (string Stands, IReadOnlyList<string> Files, IReadOnlyList<string> Directories, IReadOnlySet<string> Names)? OutsideOf(string outside)
    {
        if (outside.Length == 0)
        {
            return (string.Empty, [], [], new HashSet<string>());
        }

        if (!_outside.TryGetValue(outside, out var told))
        {
            _outside[outside] = told = Held("outside", outside, ClangShare.Texts) is { } read
                ? (Digest(read.Select(Standing).Concat(Bearing(read))), read, [.. read.Select(file => Path.GetDirectoryName(file)).OfType<string>().Distinct(StringComparer.Ordinal)], read.Select(NameOfFile).ToHashSet(StringComparer.OrdinalIgnoreCase))
                : null;
        }

        return told;
    }

    private readonly Dictionary<string, (string Stands, IReadOnlyList<string> Files, IReadOnlyList<string> Directories, IReadOnlySet<string> Names)?> _outside = new(StringComparer.Ordinal);

    private string Standing(string file)
    {
        if (_standing.TryGetValue(file, out var known))
        {
            return known;
        }

        Work.Step();
        var whole = Path.Combine(tree.Root, file);
        var standing = (Path.IsPathRooted(file) ? _root.PathOf(file) : file) is { } path && tree.Entries.TryGetValue(path, out var entry) && entry.Blob is { } blob
            ? $"{path}\0{blob}\0{(_linked.Contains(path) ? entry.Language : null)}"
            : $"{whole}\0{files.StandingOf(whole)}";

        return _standing[file] = standing;
    }

    private string PathOfRecord(string key) => Path.Combine(_units, key + ".json");

    private string PathOfShare(string name) => Path.Combine(_shares, name + ".json");

    /// <summary>One digest of <paramref name="parts"/>, in their order.</summary>
    internal static string Digest(IEnumerable<string> parts)
    {
        using var hash = FileContentHash.Running();

        foreach (var part in parts)
        {
            hash.Append(Encoding.UTF8.GetBytes(part));
            hash.Append([1]);
        }

        return hash.Content();
    }
}
