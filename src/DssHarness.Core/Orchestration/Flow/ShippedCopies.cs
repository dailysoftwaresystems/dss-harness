using System.Reflection;
using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>How a repository's copy of a shipped workflow's file stands to what this version ships.</summary>
public enum ShippedStanding
{
    /// <summary>It is what this version ships.</summary>
    Current,

    /// <summary>It is, word for word, what an earlier release shipped or wrote, so nobody edited it.</summary>
    Older,

    /// <summary>It is edited, and the repository has not been given this version's of it to compare with.</summary>
    Edited,

    /// <summary>It is edited, over or beside what this version ships: there is nothing newer to compare it with.</summary>
    EditedFromThis,

    /// <summary>A newer version of this tool wrote it, or was the last to: it is that version's to bring on, never this one's to take back.</summary>
    Newer,
}

/// <summary>One file of a shipped workflow, as a repository holds it.</summary>
/// <param name="File">The file, relative to the workflow's directory with forward separators.</param>
/// <param name="Standing">How it stands to what this version ships; of one it does not ship, <see cref="ShippedStanding.Older"/>, <see cref="ShippedStanding.Edited"/> or <see cref="ShippedStanding.Newer"/>.</param>
/// <param name="Ships">Whether this version ships it still.</param>
/// <param name="Digest">The digest of what is there, line endings aside.</param>
/// <param name="By">The version that wrote it, where that is a newer one than this; <see langword="null"/> otherwise.</param>
public sealed record ShippedCopy(string File, ShippedStanding Standing, bool Ships, string Digest, string? By = null);

/// <summary>One line of the record of what was written of a shipped workflow (<see cref="ShippedCopies.RecordName"/>).</summary>
/// <param name="Digest">The digest of what was written (<see cref="ShippedCopies.DigestOf"/>).</param>
/// <param name="Version">The version of this tool that wrote it.</param>
/// <param name="File">The file, relative to the workflow's directory with forward separators.</param>
internal sealed record ShippedLine(string Digest, string Version, string File);

/// <summary>
/// The one owner of how a repository's copies of a shipped workflow's files stand to what this version ships: which are its
/// own, which an earlier release's that nobody edited, and which are edited.
/// </summary>
/// <remarks>
/// A copy nobody edited is told by its digest, line endings aside: one the record beside the workflow holds
/// (<see cref="RecordName"/>), which whatever writes a shipped file writes - <c>init</c>, its update, <c>export-workflow</c>
/// - with the version that wrote it; or, for the releases before that record, v0.6.17 to v0.7.2, one of what they shipped,
/// a list closed for good. A record that is missing, does not read or says what the file is not makes the file edited, and an
/// edited file is never written over: a line lost to a merge costs that and no more.
/// </remarks>
/// <param name="fileSystem">Reads the files and the record, and writes the record.</param>
/// <param name="version">The version of this tool, as its record says it.</param>
public sealed class ShippedCopies(IFileSystem fileSystem, string version)
{
    /// <summary>The record's name, in the workflow's directory: committed, one line a file, in the order of their names.</summary>
    public const string RecordName = "shipped-files.txt";

    /// <summary>The record's first line: what it is, for whoever meets it in a commit or a merge.</summary>
    internal const string RecordHeader = "# The files of this workflow that DssHarness wrote: the SHA-256 of each, the version, its path. Commit it: it tells a file nobody edited. A line lost only makes its file count as edited.";

    /// <summary>What the releases before the record shipped, by the file's path under the workflows directory: each digest, with the first release that shipped it.</summary>
    private static readonly Lazy<ILookup<string, ShippedLine>> ReleasedFiles = Work.Once(() => Parsed(ReleasedText()).ToLookup(line => line.File, StringComparer.Ordinal));

    /// <summary>The version of this tool, as its record and a file put beside an edited one say it.</summary>
    public string Version { get; } = version;

    /// <summary>The version <paramref name="tool"/> is, without the commit its build adds to it.</summary>
    /// <param name="tool">This process' tool.</param>
    public static string VersionOf(IToolIdentityProvider tool)
    {
        ArgumentNullException.ThrowIfNull(tool);

        return tool.Current.Version.Split('+')[0];
    }

    /// <summary>The digest a copy is told by: of its bytes, each CRLF read as LF, for a checkout's line endings are no edit.</summary>
    /// <param name="contents">The file's bytes.</param>
    public static string DigestOf(ReadOnlySpan<byte> contents)
    {
        if (!contents.Contains((byte)'\r'))
        {
            return FileContentHash.Of(contents);
        }

        var read = new byte[contents.Length];
        var kept = 0;

        for (var at = 0; at < contents.Length; at++)
        {
            if (contents[at] != '\r' || at + 1 == contents.Length || contents[at + 1] != '\n')
            {
                read[kept++] = contents[at];
            }
        }

        return FileContentHash.Of(read.AsSpan(0, kept));
    }

    /// <summary>The digest of what this version ships as <paramref name="file"/> of <paramref name="workflow"/>.</summary>
    internal static string ShippedDigest(string workflow, string file) => DigestOf(Encoding.UTF8.GetBytes(WorkflowTemplates.TextOf(file, workflow)!));

    /// <summary>
    /// Every file in <paramref name="directory"/> that this version ships of <paramref name="workflow"/>, in the order they
    /// are written, then each there that an earlier release shipped and this one does not. A file that is not there is not told.
    /// </summary>
    /// <param name="directory">The workflow's directory.</param>
    /// <param name="workflow">One of <see cref="WorkflowTemplates.ShippedWorkflows"/>.</param>
    public IReadOnlyList<ShippedCopy> Read(string directory, string workflow)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(workflow);

        var recorded = Recorded(directory).ToLookup(line => line.File, StringComparer.Ordinal);
        var ships = WorkflowTemplates.FilesOf(workflow);
        var known = ships.ToHashSet(StringComparer.Ordinal);
        var before = ReleasedFiles.Value.Select(of => of.Key)
            .Where(path => path.StartsWith($"{workflow}/", StringComparison.Ordinal))
            .Select(path => path[(workflow.Length + 1)..])
            .Concat(recorded.Select(of => of.Key))
            .Where(file => !known.Contains(file))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        return
        [
            .. ships.Select(file => Copy(file, ships: true)).OfType<ShippedCopy>(),
            .. before.Select(file => Copy(file, ships: false)).OfType<ShippedCopy>(),
        ];

        ShippedCopy? Copy(string file, bool ships)
        {
            if (DigestAt(directory, file) is not { } digest)
            {
                return null;
            }

            var lines = recorded[file].ToList();
            var current = ships ? ShippedDigest(workflow, file) : null;

            // The last to write it, as far as the record says: a newer version than this one goes on being that.
            var newer = lines.Where(line => IsNewer(line.Version)).Select(line => line.Version).Order(Comparer<string>.Create(Compared)).LastOrDefault();
            var standing = digest == current ? ShippedStanding.Current
                : newer is not null ? ShippedStanding.Newer
                : lines.Concat(ReleasedFiles.Value[$"{workflow}/{file}"]).Any(line => line.Digest == digest) ? ShippedStanding.Older
                : lines.Exists(line => line.Digest == current) ? ShippedStanding.EditedFromThis
                : ShippedStanding.Edited;

            return new ShippedCopy(file, standing, ships, digest, standing == ShippedStanding.Newer ? newer : null);
        }
    }

    /// <summary>The newest version that wrote one of <paramref name="copies"/>, where that is newer than this one; <see langword="null"/> where none is.</summary>
    /// <param name="copies">The files, as <see cref="Read"/> gives them.</param>
    public static string? NewerThanThis(IReadOnlyList<ShippedCopy> copies) => copies.Select(copy => copy.By).OfType<string>().Order(Comparer<string>.Create(Compared)).LastOrDefault();

    private bool IsNewer(string by) => Compared(by, Version) > 0;

    /// <summary>Two versions as they are ordered; one that is none before every other.</summary>
    private static int Compared(string? first, string? second)
        => (SemanticVersion.TryParse(first, out var one), SemanticVersion.TryParse(second, out var other)) switch
        {
            (true, true) => SemanticVersion.Compare(one!, other!),
            (var is1, var is2) => is1.CompareTo(is2),
        };

    /// <summary>The digest of <paramref name="file"/> as it stands in <paramref name="directory"/> now; <see langword="null"/> where it is not there.</summary>
    internal string? DigestAt(string directory, string file)
    {
        var path = PathOf(directory, file);

        return fileSystem.IsFileOrRaise(path) ? DigestOf(fileSystem.ReadAllBytes(path)) : null;
    }

    /// <summary>Where <paramref name="file"/> of a shipped workflow is, under its <paramref name="directory"/>.</summary>
    internal static string PathOf(string directory, string file) => Path.Combine(directory, file.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// Makes the record in <paramref name="directory"/> say what stands there: a line for each file that is this version's, and
    /// the line there was for every other - but for those in <paramref name="given"/>, whose newest shipped version the
    /// repository was given beside its own.
    /// </summary>
    /// <param name="directory">The workflow's directory.</param>
    /// <param name="workflow">One of <see cref="WorkflowTemplates.ShippedWorkflows"/>.</param>
    /// <param name="given">Each edited file this version's of which was put beside it.</param>
    /// <returns>Whether the record was written: false where it said all that already.</returns>
    public bool Record(string directory, string workflow, IReadOnlyCollection<string> given)
    {
        ArgumentNullException.ThrowIfNull(given);

        var recorded = Recorded(directory).ToLookup(line => line.File, StringComparer.Ordinal);
        var lines = new List<ShippedLine>();

        foreach (var copy in Read(directory, workflow))
        {
            var had = recorded[copy.File].ToList();

            if (copy.Ships && (copy.Standing == ShippedStanding.Current || given.Contains(copy.File)))
            {
                var digest = ShippedDigest(workflow, copy.File);

                lines.Add(had.Find(line => line.Digest == digest) ?? new ShippedLine(digest, Version, copy.File));
                lines.AddRange(had.Where(line => line.Digest != digest && IsNewer(line.Version)));
            }
            else
            {
                // Where a merge kept both sides' lines of a file, each may be the one that tells it: all stay.
                lines.AddRange(had);
            }
        }

        var told = string.Concat(lines.OrderBy(line => line.File, StringComparer.Ordinal).ThenBy(line => line.Digest, StringComparer.Ordinal).Select(line => $"{line.Digest} {line.Version} {line.File}\n"));
        var text = $"{RecordHeader}\n{told}";
        var path = Path.Combine(directory, RecordName);

        if (lines.Count == 0 || (fileSystem.IsFileOrRaise(path) && fileSystem.ReadAllText(path).ReplaceLineEndings("\n") == text))
        {
            return false;
        }

        fileSystem.WriteAllTextAtomic(path, text, CancellationToken.None);

        return true;
    }

    /// <summary>
    /// Why <paramref name="files"/> of <paramref name="workflow"/> are not written: its directory, or one of a file, leads out
    /// of the workflows directory, or of the workflow's own, once its links are followed; <see langword="null"/> where none does.
    /// </summary>
    /// <param name="fileSystem">Follows the links.</param>
    /// <param name="workflowsDirectory">The tree's workflows directory.</param>
    /// <param name="workflow">The workflow.</param>
    /// <param name="files">The files, relative to the workflow's directory.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    internal static string? LeadsOut(IFileSystem fileSystem, string workflowsDirectory, string workflow, IEnumerable<string> files, StringComparison comparison)
    {
        var place = $"{HarnessLayout.WorkflowsDirectoryRelative}/{workflow}";

        try
        {
            string Followed(string path) => Path.TrimEndingDirectorySeparator(fileSystem.ResolveLinks(Path.GetFullPath(path)));

            var workflows = Followed(workflowsDirectory);
            var directory = Followed(Path.Combine(workflowsDirectory, workflow));

            if (!PathContainment.IsStrictlyInside(workflows, directory, comparison))
            {
                return $"'{place}' leads to '{directory}', which is outside '{workflows}', and a workflow's files are the repository's own";
            }

            foreach (var folder in files.Select(file => file.LastIndexOf('/') is var at and > 0 ? file[..at] : string.Empty).Where(folder => folder.Length > 0).Distinct(StringComparer.Ordinal))
            {
                if (Followed(PathOf(directory, folder)) is var leads && !PathContainment.IsStrictlyInside(directory, leads, comparison))
                {
                    return $"'{place}/{folder}' leads to '{leads}', which is outside '{directory}', and a workflow's files are in its own directory";
                }
            }

            return null;
        }
        catch (Exception unfollowed) when (KnownCauses.FileFailure(unfollowed))
        {
            throw KnownCauses.UnplacedInOtherWords(unfollowed, why => $"where '{place}' leads could not be told: {ReportText.Sentence(why)} Nothing was written there.");
        }
    }

    /// <summary>The record of a shipped workflow written whole by this version, for a folder that has nothing else of it.</summary>
    internal static string RecordOf(string workflow, IEnumerable<string> files, string version)
        => $"{RecordHeader}\n{string.Concat(files.Order(StringComparer.Ordinal).Select(file => $"{ShippedDigest(workflow, file)} {version} {file}\n"))}";

    /// <summary>
    /// What is said of <paramref name="copies"/> where a newer version of any is to be had: how many are an earlier release's,
    /// how many are edited, and the command; or that a newer version than this one wrote them; <see langword="null"/> where there is neither.
    /// </summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="copies">Its files, as <see cref="Read"/> gives them.</param>
    public string? Told(string workflow, IReadOnlyList<ShippedCopy> copies)
    {
        var place = $"{HarnessLayout.WorkflowsDirectoryRelative}/{workflow}/";

        if (NewerThanThis(copies) is { } newer)
        {
            return $"{place} was written by version {newer}, and this is {Version}: it needs {ToolPackage.Command} {newer} or later, and is left as it is";
        }

        var (older, edited) = Counts(copies);

        return older + edited == 0
            ? null
            : $"{place} is behind what this version ships: {ReportText.Counted(older, "file")} as an earlier release shipped them, "
                + $"{ReportText.Counted(edited, "edited file")}; '{ToolPackage.Command} init --{ShippedCopiesUpdate.UpdateOption}' updates the first and puts this version's beside each of the others";
    }

    /// <summary>How many of <paramref name="copies"/> this version ships a newer one of: those nobody edited, and those edited.</summary>
    /// <param name="copies">The files, as <see cref="Read"/> gives them.</param>
    public static (int Older, int Edited) Counts(IReadOnlyList<ShippedCopy> copies)
        => (copies.Count(copy => copy is { Ships: true, Standing: ShippedStanding.Older }), copies.Count(copy => copy is { Ships: true, Standing: ShippedStanding.Edited }));

    /// <summary>The lines of the record in <paramref name="directory"/>; none where it is not there.</summary>
    private IReadOnlyList<ShippedLine> Recorded(string directory)
    {
        var path = Path.Combine(directory, RecordName);

        return fileSystem.IsFileOrRaise(path) ? Parsed(fileSystem.ReadAllText(path)) : [];
    }

    /// <summary>
    /// The lines of <paramref name="text"/> that say a digest, a version and a file of the workflow's own directory; every
    /// other - a comment, a merge's marks, a path that leads out - says nothing.
    /// </summary>
    private static IReadOnlyList<ShippedLine> Parsed(string text)
        =>
        [
            .. text.Split('\n')
                .Select(line => line.TrimEnd('\r').Split(' ', 3))
                .Where(parts => parts is [var digest, { Length: > 0 }, { Length: > 0 } file]
                    && FileContentHash.Spells(digest)
                    && file != RecordName
                    && !file.Contains('\\', StringComparison.Ordinal)
                    && !file.Contains(':', StringComparison.Ordinal)
                    && file.Split('/').All(part => part is not ("" or "." or "..")))
                .Select(parts => new ShippedLine(parts[0], parts[1], parts[2]))
                .Distinct(),
        ];

    /// <summary>The list of what the releases before the record shipped, as this build embeds it.</summary>
    internal static string ReleasedText()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("DssHarness.Core.ReleasedWorkflowFiles")
            ?? throw new InvalidOperationException("This build embeds no list of the workflow files released before their record.");
        using var reader = new StreamReader(stream);

        return reader.ReadToEnd();
    }
}
