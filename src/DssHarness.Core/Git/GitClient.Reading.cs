using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Unicode;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// The history a reader is told - a commit's files, the log, a comparison, a file's blame - each asked of git with every
/// value a resolved id or a literal path, never a word a caller spelled, and each answer that may be as large as the
/// repository written by git to a file of the question's own and read from it a piece at a time.
/// </summary>
public sealed partial class GitClient
{
    /// <summary>
    /// The fields of a commit as <see cref="LogAsync"/> and <see cref="ReadCommitAsync"/> ask git for them, each after a
    /// unit separator, which no name, address or date holds: its id, its parents, its author's name and address, its date,
    /// its subject, and its whole message last, so a separator the message holds is the message's. The date is asked as the
    /// seconds and zone a blame gives too (<see cref="CommitDates"/>), and written by the one writer of it
    /// (<see cref="DateOf"/>): git's own ISO 8601 says a zone of naught as <c>Z</c> in one version and in digits in another.
    /// </summary>
    private const string CommitFields = "%H%x1f%P%x1f%an%x1f%ae%x1f%ad%x1f%s%x1f%B";

    /// <summary>A commit asked for by <see cref="CommitFields"/>.</summary>
    private const string CommitFormat = "--format=" + CommitFields;

    /// <summary>
    /// A commit asked for as <see cref="CommitFormat"/> asks, an empty record before it: what tells it from the names of the one before, for no name is empty.
    /// </summary>
    private const string CommitAfterNames = "--format=%x00" + CommitFields;

    /// <summary>How <see cref="CommitFormat"/>'s date is told: its seconds since 1970 and its zone, a space between.</summary>
    private const string CommitDates = "--date=raw";

    /// <summary>What begins each file's part of a diff, the names it is of after it.</summary>
    private const string DiffHeader = "diff --git ";

    /// <summary>How many characters an answer git wrote to a file is read at a time.</summary>
    private const int ReadBlock = 64 * 1024;

    /// <summary>The empty tree's id, by each way a repository names its objects.</summary>
    private static readonly IReadOnlyDictionary<string, string> EmptyTrees = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["sha1"] = "4b825dc642cb6eb9a060e54bf8d69288fbee4904",
        ["sha256"] = "6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321",
    };

    public Task ReadBlobsAtCommitAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        Func<string, Stream, CancellationToken, Task> each,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(each);

        var what = $"read {ReportText.Counted(paths.Count, "file")} at {commit}";

        return HandingAsync(what, async scratch =>
        {
            // Each named to git one to a line, as ReadFilesAtCommitAsync names them; a path holding a line break, which no
            // line can carry, by the object the commit's listing gives it.
            var files = paths.Any(HoldsLineBreak) ? await FilesAtCommitAsync(directory, commit, cancellationToken).ConfigureAwait(false) : null;
            var names = paths.Select(path => HoldsLineBreak(path)
                ? files!.GetValueOrDefault(path) ?? throw Unread(path, commit)
                : $"{commit}:{path}");

            // The commit first, in the same process: git answers "missing" for a commit it cannot read exactly as for a file
            // that is not there.
            var answer = Path.Combine(scratch, "answer");
            var result = await RunCoreAsync(
                directory,
                ["cat-file", "--batch"],
                echoOutput: false,
                indexFile: null,
                string.Join('\n', [$"{commit}^{{commit}}", .. names]) + '\n',
                cancellationToken,
                Encoding.Latin1,
                outputLog: answer).ConfigureAwait(false);

            Ensure(result, what);

            // The answer's bytes, one to a character, as the log keeps every character: read back as each file is read, a
            // block at a time, so no file is held whole, however large it is or however many the commit holds.
            using var reader = new StreamReader(_fileSystem.OpenRead(answer), Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
            var answers = new GitBatchAnswers(reader);
            var read = await answers.NextAsync(cancellationToken).ConfigureAwait(false);

            CommitRead(read?.Type, what);
            await answers.SkipAsync(read!.Value.Size, cancellationToken).ConfigureAwait(false);

            foreach (var path in paths)
            {
                if (await answers.NextAsync(cancellationToken).ConfigureAwait(false) is not { Type: "blob" } blob)
                {
                    throw Unread(path, commit);
                }

                await answers.StreamAsync(blob.Size, content => TheirsAsync(() => each(path, content, cancellationToken)), cancellationToken).ConfigureAwait(false);
            }

            return true;
        });
    }

    /// <summary>The refusal of a file a commit's listing names that git could not read.</summary>
    private static HarnessException Unread(string path, string commit)
        => GitFailure.Of($"git lists '{path}' at {commit} but could not read it. Check the repository with 'git fsck'.");

    public Task LogAsync(
        string directory,
        string? from,
        string to,
        IReadOnlyList<string> paths,
        Func<GitCommitEntry, CancellationToken, Task> each,
        CancellationToken cancellationToken = default,
        Func<GitName, bool>? takes = null,
        bool anyCase = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(to);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(each);

        var range = from is null ? to : $"{from}..{to}";
        var what = $"read the log of {range}";

        return HandingAsync(what, async scratch =>
        {
            // No rename followed, whatever log.follow says: the commits that change the paths named, as asked.
            var log = Path.Combine(scratch, "log");
            var result = await RunAsync(
                directory,
                [.. CommitQuestion, .. takes is null ? [] : NamesOfEach, "--no-follow", $"--output={log}", range, "--", .. Included(paths, anyCase)],
                cancellationToken: cancellationToken).ConfigureAwait(false);

            Ensure(result, what);

            // Read as bytes where names are, one to a character, so a file's name is the bytes git holds it by.
            using var reader = new StreamReader(_fileSystem.OpenRead(log), takes is null ? Encoding.UTF8 : Encoding.Latin1, detectEncodingFromByteOrderMarks: false);

            await foreach (var commit in (takes is null ? CommitsAsync(reader, what, cancellationToken) : CommitsTakenAsync(reader, what, takes, cancellationToken)).ConfigureAwait(false))
            {
                await TheirsAsync(() => each(commit, cancellationToken)).ConfigureAwait(false);
            }

            return true;
        });
    }

    /// <summary>
    /// What a log is asked with to name the files each commit changes, whatever the configuration says: against each of its parents in turn, a first commit's
    /// against nothing, no rename paired, a submodule by the commit it records.
    /// </summary>
    private static IReadOnlyList<string> NamesOfEach { get; } =
        [CommitAfterNames, "--root", "--diff-merges=separate", "--no-renames", GitOwnSettings.SubmoduleCommits, "--name-only"];

    /// <summary>Each commit of a log asked for its commits alone (<see cref="CommitQuestion"/>).</summary>
    private static async IAsyncEnumerable<GitCommitEntry> CommitsAsync(TextReader log, string what, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var record in RecordsAsync(log, '\0', cancellationToken).ConfigureAwait(false))
        {
            yield return CommitOf(record, what);
        }
    }

    /// <summary>
    /// Each commit of a log asked for the names it changes too (<see cref="NamesOfEach"/>) that changes a file <paramref name="takes"/> takes: against each of
    /// its parents, where it merged, as git lists a merge of the paths a log is asked of - one that has them as a parent has them changed nothing in them.
    /// <paramref name="takes"/> is asked of every name, a name once for each parent it differs from.
    /// </summary>
    private static async IAsyncEnumerable<GitCommitEntry> CommitsTakenAsync(TextReader log, string what, Func<GitName, bool> takes, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // A merge is told once for each parent it differs from, one telling after another.
        GitCommitEntry? commit = null;
        var differs = 0;
        var begins = false;
        var first = false;
        var taken = false;

        await foreach (var record in RecordsAsync(log, '\0', cancellationToken).ConfigureAwait(false))
        {
            if (record.Length == 0)
            {
                begins = true;
            }
            else if (begins)
            {
                var told = CommitOf(Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(record)), what);

                if (commit is not null && commit.Hash != told.Hash)
                {
                    if (Changes(commit, differs))
                    {
                        yield return commit;
                    }

                    differs = 0;
                }

                (commit, begins, first, taken) = (told, false, true, false);
            }
            else
            {
                // A line feed parts a commit from the first of its names.
                var name = GitName.FromBytes(first && record[0] == '\n' ? record[1..] : record);
                first = false;

                if (takes(name) && !taken)
                {
                    taken = true;
                    differs++;
                }
            }
        }

        if (commit is not null && Changes(commit, differs))
        {
            yield return commit;
        }

        static bool Changes(GitCommitEntry commit, int differs) => differs >= Math.Max(1, commit.Parents.Count);
    }

    public async Task<GitCommitEntry> ReadCommitAsync(string directory, string commit, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        var what = $"read commit {commit}";
        var result = await RunAsync(directory, [.. CommitQuestion, "--no-walk", commit, "--"], cancellationToken: cancellationToken).ConfigureAwait(false);

        Ensure(result, what);

        return CommitOf(result.StandardOutput.TrimEnd('\0'), what);
    }

    public async Task<IReadOnlyList<GitRef>> ListRefsAsync(string directory, CancellationToken cancellationToken = default)
    {
        // A ref's name holds no space and no line break (git check-ref-format), so it ends each line whole; a tag's own
        // object is peeled once to what it names, which is empty for any other.
        var what = "list the repository's refs";
        var result = await RunAsync(
            directory,
            ["--no-optional-locks", "for-each-ref", "--format=%(objectname) %(*objectname) %(refname)"],
            cancellationToken: cancellationToken).ConfigureAwait(false);

        Ensure(result, what);

        var refs = new List<GitRef>();

        foreach (var line in result.StandardOutput.Split('\n'))
        {
            if (line.Length == 0)
            {
                continue;
            }

            var parts = line.Split(' ', 3);

            if (parts.Length != 3 || parts[0].Length == 0 || parts[2].Length == 0)
            {
                throw GitFailure.Of($"Could not {what}: git listed '{line}', which is no object's id and a ref's name");
            }

            refs.Add(new GitRef(parts[2], parts[1].Length > 0 ? parts[1] : parts[0]));
        }

        return refs;
    }

    public async Task<IReadOnlyList<string>> ListCommitsStartingAsync(string directory, string prefix, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(prefix);

        if (!prefix.All(char.IsAsciiHexDigitLower))
        {
            throw new ArgumentException($"'{prefix}' is no run of the hex digits 0-9 and a-f.", nameof(prefix));
        }

        // --disambiguate lists every object whose id begins with the digits, of any kind, and reads no ref's name, so a
        // branch spelled in hex never stands in for an object; fewer digits than git resolves, or more than an id holds,
        // list none.
        var what = $"list the objects whose id begins with {prefix}";
        var listed = await RunAsync(directory, ["rev-parse", "--disambiguate=" + prefix], cancellationToken: cancellationToken).ConfigureAwait(false);

        Ensure(listed, what);

        var objects = listed.OutputLines;

        // Each listed line is an object's whole id as git names one (GitObjectId.IsWhole), beginning with the digits.
        if (objects.FirstOrDefault(line => !line.StartsWith(prefix, StringComparison.Ordinal) || !GitObjectId.IsWhole(line)) is { } stray)
        {
            throw GitFailure.Of($"Could not {what}: git listed '{ReportText.Printable(stray)}', which is no object's id that begins with it");
        }

        if (objects.Count == 0)
        {
            return [];
        }

        // Each listed id is the object's own whole id, which git reads as that object alone; the kind each answers is kept
        // in the order asked, a commit taken and any other kind - a tree, a blob, a tag's own object - left out.
        var kinds = await RunCoreAsync(
                directory,
                ["cat-file", "--batch-check=%(objecttype)"],
                echoOutput: false,
                indexFile: null,
                string.Concat(objects.Select(id => id + "\n")),
                cancellationToken)
            .ConfigureAwait(false);

        Ensure(kinds, $"tell the kind of {ReportText.Counted(objects.Count, "object")} whose id begins with {prefix}");

        var answered = kinds.OutputLines;

        if (answered.Count != objects.Count)
        {
            throw GitFailure.Of(
                $"Could not {what}: git answered {ReportText.Counted(answered.Count, "line")} for the {objects.Count} object(s) it was asked the kind of.");
        }

        var commits = new List<string>();

        for (var at = 0; at < objects.Count; at++)
        {
            if (answered[at] == "commit")
            {
                commits.Add(objects[at]);
            }
        }

        commits.Sort(StringComparer.Ordinal);
        return commits;
    }

    /// <summary>
    /// How a commit is asked of git's log, whatever the configuration says: its fields (<see cref="CommitFormat"/>) each
    /// ended by a NUL, in UTF-8, uncoloured, no signature checked, and nothing written.
    /// </summary>
    private static IReadOnlyList<string> CommitQuestion { get; } =
        ["--no-optional-locks", "log", "-z", "--no-color", "--no-show-signature", "--encoding=UTF-8", CommitDates, CommitFormat];

    public async Task<string> EmptyTreeAsync(string directory, CancellationToken cancellationToken = default)
    {
        var format = await ObjectFormatAsync(directory, cancellationToken).ConfigureAwait(false);

        return EmptyTrees.TryGetValue(format, out var tree)
            ? tree
            : throw GitFailure.Of($"The repository at '{directory}' names its objects by '{format}', which this tool does not know the empty tree of.");
    }

    public async Task<IReadOnlyList<GitChange>> ListChangesAsync(
        string directory,
        string from,
        string? to,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default,
        bool anyCase = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(from);
        ArgumentNullException.ThrowIfNull(paths);

        var what = $"read what changed between {from} and {to ?? "the work tree"}";
        var result = await RunForBytesAsync(
            directory,
            ["--no-optional-locks", "diff", "--name-status", "-z", "--no-renames", from, .. to is null ? Array.Empty<string>() : [to], "--", .. Included(paths, anyCase)],
            cancellationToken).ConfigureAwait(false);

        Ensure(result, what);

        // A status, then its path: two records a change.
        var records = Records(result.StandardOutput);
        var changes = new List<GitChange>();

        for (var at = 0; at + 1 < records.Length; at += 2)
        {
            changes.Add(new GitChange(records[at][0], GitName.FromBytes(records[at + 1])));
        }

        return changes;
    }

    public Task DiffAsync(
        string directory,
        string from,
        string? to,
        IReadOnlyList<string> paths,
        Func<GitName, bool> shows,
        Func<string, CancellationToken, ValueTask> line,
        CancellationToken cancellationToken = default,
        Func<string, Func<CharacterSet?>?>? charsetOf = null,
        bool anyCase = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(from);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(shows);
        ArgumentNullException.ThrowIfNull(line);

        var what = $"compare {from} with {to ?? "the work tree"}";

        return HandingAsync(what, async scratch =>
        {
            // Each part headed 'diff --git a/<name> b/<name>' whatever the configuration says - a submodule's among them - and
            // no rename paired.
            var diff = Path.Combine(scratch, "diff");
            var result = await RunAsync(
                directory,
                [
                    "--no-optional-locks", "diff", "--no-color", "--no-renames", "--submodule=short", "--src-prefix=a/", "--dst-prefix=b/",
                    $"--output={diff}", from, .. to is null ? Array.Empty<string>() : [to], "--", .. Included(paths, anyCase),
                ],
                cancellationToken: cancellationToken).ConfigureAwait(false);

            Ensure(result, what);

            var shown = true;

            await foreach (var (read, text) in DiffedAsync(diff, charsetOf, cancellationToken).ConfigureAwait(false))
            {
                if (read.StartsWith(DiffHeader, StringComparison.Ordinal))
                {
                    shown = shows(DiffedName(read));
                }

                if (shown)
                {
                    await TheirsAsync(async () => await line(text.EndsWith('\r') ? text[..^1] : text, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
                }
            }

            return true;
        });
    }

    /// <summary>
    /// Each line of the diff git wrote to <paramref name="diff"/>, its bytes carried one to a character and as the text it is: UTF-8, but for the lines of a file's side that are not all UTF-8, read in the set
    /// <paramref name="charsetOf"/> gives the file; one that is no text of that is read as UTF-8 all the same. The diff is read through once before, where a set may be given, to tell which sides those are, for a line
    /// alone may be UTF-8 by chance.
    /// </summary>
    private async IAsyncEnumerable<(string Read, string Text)> DiffedAsync(string diff, Func<string, Func<CharacterSet?>?>? charsetOf, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        List<(bool Before, bool After)> others = [];

        if (charsetOf is not null)
        {
            await foreach (var (read, isHeld) in LinesAsync().ConfigureAwait(false))
            {
                if (read.StartsWith(DiffHeader, StringComparison.Ordinal))
                {
                    others.Add(default);
                }
                else if (isHeld && others.Count > 0 && !Utf8.IsValid(Encoding.Latin1.GetBytes(read)))
                {
                    var (before, after) = others[^1];
                    others[^1] = (before || read[0] != '+', after || read[0] != '-');
                }
            }
        }

        var part = -1;
        CharacterSet? set = null;

        await foreach (var (read, isHeld) in LinesAsync().ConfigureAwait(false))
        {
            if (read.StartsWith(DiffHeader, StringComparison.Ordinal))
            {
                part++;
                set = part < others.Count && others[part] != default && NameOf(read).Name is { IsUtf8: true } name ? charsetOf!(name.Text)?.Invoke() : null;
            }

            var bytes = Encoding.Latin1.GetBytes(read);
            var isOther = isHeld && set is not null && read.Length > 0 && (read[0] == '-' ? others[part].Before : read[0] == '+' ? others[part].After : others[part].Before || others[part].After);
            yield return (read, (isOther ? set!.Line(bytes) : null) ?? Encoding.UTF8.GetString(bytes));
        }

        // Read as bytes, one to a character, so a part's name is the bytes git holds it by; and cut at line feeds alone, as
        // git ends each line of a diff, so no character a file holds - a carriage return among them - begins a part. Whether
        // a line is of what the files hold, or heads a part, is told by the part's first stretch.
        async IAsyncEnumerable<(string Read, bool IsHeld)> LinesAsync()
        {
            using var reader = new StreamReader(_fileSystem.OpenRead(diff), Encoding.Latin1, detectEncodingFromByteOrderMarks: false);
            var isHeld = false;

            await foreach (var read in RecordsAsync(reader, '\n', cancellationToken).ConfigureAwait(false))
            {
                Work.Step();
                isHeld = !read.StartsWith(DiffHeader, StringComparison.Ordinal) && (isHeld || read.StartsWith("@@ ", StringComparison.Ordinal));
                yield return (read, isHeld);
            }
        }
    }

    /// <summary>
    /// The name a part of a diff is of, by its header - <c>diff --git a/name b/name</c>, the two names one, as no rename is
    /// paired, each in double quotes where git quotes it - its bytes carried one to a character.
    /// </summary>
    /// <exception cref="HarnessException">The header names two names, or is in a form this build cannot read.</exception>
    private static GitName DiffedName(string header) => NameOf(header) is ({ } name, _) ? name : throw GitFailure.Of(NameOf(header).Why!);

    /// <summary>The name <see cref="DiffedName"/> gives, or why the header gives none: one of a rename names two.</summary>
    private static (GitName? Name, string? Why) NameOf(string header)
    {
        var names = header[DiffHeader.Length..];
        var quoted = names.StartsWith('"');
        var marks = quoted ? "\"a/\" \"b/\"".Length : "a/ b/".Length;
        var name = names.Length >= marks && (names.Length - marks) % 2 == 0 ? names.Substring(quoted ? 3 : 2, (names.Length - marks) / 2) : null;

        if (name is null || !string.Equals(names, quoted ? $"\"a/{name}\" \"b/{name}\"" : $"a/{name} b/{name}", StringComparison.Ordinal))
        {
            return (null, $"git began a part of a diff with a header this build cannot read: '{ReportText.Printable(header)}'.");
        }

        if (!quoted)
        {
            return (GitName.FromBytes(name), null);
        }

        // Quoted: read back by the one reader of git's quoting, its bytes carried one to a character.
        var bytes = Encoding.Latin1.GetBytes($"\"{name}\"");

        return GitName.Unquoted(bytes, out var end) is { } unquoted && end == bytes.Length
            ? (GitName.FromBytes(Encoding.Latin1.GetString(unquoted)), null)
            : (null, $"git began a part of a diff with a name quoted in a form this build cannot read: '{ReportText.Printable(header)}'.");
    }

    public Task BlameAsync(
        string directory,
        string commit,
        string path,
        long? start,
        long? end,
        Func<GitBlameLine, CancellationToken, Task> each,
        CancellationToken cancellationToken = default,
        Func<CharacterSet?>? said = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(each);

        string[] lines = start is null && end is null
            ? []
            : ["-L", $"{start?.ToString(CultureInfo.InvariantCulture)},{end?.ToString(CultureInfo.InvariantCulture)}"];
        var what = $"blame '{path}' at {commit}";

        return HandingAsync(what, async scratch =>
        {
            // Every commit told as it is, whatever the configuration says: none passed over for a file of revisions to
            // ignore. Written to a file of the question's own as git tells it, as blame has no --output of its own.
            var answer = Path.Combine(scratch, "blame");
            // It is written as the bytes it is, for the file's lines among it may be of another character set.
            var written = _fileSystem.OpenToWrite(answer);

            await using (written.ConfigureAwait(false))
            {
                var result = await RunCoreAsync(
                    directory,
                    ["--no-optional-locks", "blame", "--line-porcelain", "--encoding=UTF-8", "--ignore-revs-file=", .. lines, commit, "--", path],
                    echoOutput: false,
                    indexFile: null,
                    standardInput: null,
                    cancellationToken,
                    outputTo: written).ConfigureAwait(false);

                Ensure(result, what);
            }

            CharacterSet? set = null;

            if (said is not null)
            {
                using var once = new StreamReader(_fileSystem.OpenRead(answer), Encoding.Latin1, detectEncodingFromByteOrderMarks: false);

                await foreach (var line in RecordsAsync(once, '\n', cancellationToken).ConfigureAwait(false))
                {
                    Work.Step();

                    if (line.StartsWith('\t') && !Utf8.IsValid(Encoding.Latin1.GetBytes(line)))
                    {
                        set = said();
                        break;
                    }
                }
            }

            // Every line told whole (--line-porcelain): its commit and line, then its commit's fields, then the line after a
            // tab; read back a line at a time and each handed on as it is read, so no blame is held whole.
            using var reader = new StreamReader(_fileSystem.OpenRead(answer), Encoding.Latin1, detectEncodingFromByteOrderMarks: false);
            string? hash = null;
            long number = 0;
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);

            await foreach (var read in RecordsAsync(reader, '\n', cancellationToken).ConfigureAwait(false))
            {
                var bytes = Encoding.Latin1.GetBytes(read);
                var line = (read.StartsWith('\t') ? set?.Line(bytes) : null) ?? Encoding.UTF8.GetString(bytes);

                if (hash is null)
                {
                    if (line.Length == 0)
                    {
                        continue;
                    }

                    var head = line.Split(' ');
                    hash = head[0];
                    number = long.Parse(head[2], NumberStyles.None, CultureInfo.InvariantCulture);
                    fields.Clear();
                }
                else if (line.StartsWith('\t'))
                {
                    var blamed = new GitBlameLine(
                        number,
                        hash,
                        fields.GetValueOrDefault("author", string.Empty),
                        DateOf(fields.GetValueOrDefault("author-time"), fields.GetValueOrDefault("author-tz")),
                        fields.GetValueOrDefault("summary", string.Empty),
                        line.EndsWith('\r') ? line[1..^1] : line[1..]);

                    await TheirsAsync(() => each(blamed, cancellationToken)).ConfigureAwait(false);
                    hash = null;
                }
                else if (line.IndexOf(' ', StringComparison.Ordinal) is > 0 and var space)
                {
                    fields[line[..space]] = line[(space + 1)..];
                }
            }

            return true;
        });
    }

    /// <summary>
    /// A commit's author time and zone, as a log and a blame both give them, as ISO 8601 with its offset in digits; empty
    /// where git gave neither, or a time no calendar holds. The zone is written as it stands, not read as an offset of
    /// .NET's: git takes one past the fourteen hours that holds.
    /// </summary>
    private static string DateOf(string? seconds, string? zone)
    {
        if (!long.TryParse(seconds, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var time)
            || zone is not { Length: >= 5 } || zone[0] is not ('+' or '-')
            || !int.TryParse(zone.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var digits))
        {
            return string.Empty;
        }

        var offset = (((digits / 100) * 60L) + (digits % 100)) * 60 * (zone[0] == '-' ? -1 : 1);
        var (first, last) = (DateTimeOffset.MinValue.ToUnixTimeSeconds(), DateTimeOffset.MaxValue.ToUnixTimeSeconds());

        // Held to the calendar before the zone is added, so the sum is a long's whatever the time says.
        return time < first || time > last || time + offset < first || time + offset > last
            ? string.Empty
            : DateTimeOffset.FromUnixTimeSeconds(time + offset).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + $"{zone[..^2]}:{zone[^2..]}";
    }

    /// <summary>Each of <paramref name="paths"/> as a pathspec git reads literally, from the repository's root, its letters in any case where <paramref name="anyCase"/> says so.</summary>
    private static IEnumerable<string> Included(IReadOnlyList<string> paths, bool anyCase = false) => paths.Select(path => $":(top,literal{(anyCase ? ",icase" : string.Empty)}){path}");

    /// <summary>
    /// Each record of what <paramref name="reader"/> reads, ended by <paramref name="separator"/> - the last as it is where
    /// nothing ends it - read a block at a time, so a record costs its own length and the answer no more.
    /// </summary>
    private static async IAsyncEnumerable<string> RecordsAsync(TextReader reader, char separator, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var block = new char[ReadBlock];
        var record = new StringBuilder();
        int read;

        while ((read = await reader.ReadAsync(block.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
        {
            var rest = block.AsMemory(0, read);

            while (rest.Span.IndexOf(separator) is var at and >= 0)
            {
                record.Append(rest.Span[..at]);
                yield return record.ToString();
                record.Clear();
                rest = rest[(at + 1)..];
            }

            record.Append(rest.Span);
        }

        if (record.Length > 0)
        {
            yield return record.ToString();
        }
    }

    /// <summary>A commit as <see cref="CommitFormat"/> asked git for it.</summary>
    /// <exception cref="HarnessException">The record holds fewer fields than were asked.</exception>
    private static GitCommitEntry CommitOf(string record, string what)
    {
        var fields = record.Split('\u001f', 7);

        if (fields.Length != 7)
        {
            throw GitFailure.Of($"Could not {what}: git answered a commit that does not read: '{ReportText.Printable(record)}'.");
        }

        var date = fields[4].Split(' ');

        return new GitCommitEntry(
            fields[0],
            fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries),
            fields[2],
            fields[3],
            DateOf(date.ElementAtOrDefault(0), date.ElementAtOrDefault(1)),
            fields[5],
            fields[6].TrimEnd('\n'));
    }
}
