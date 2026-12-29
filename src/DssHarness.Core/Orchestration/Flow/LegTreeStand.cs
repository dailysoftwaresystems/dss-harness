using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What a tree held as legs ran in it: the commit its HEAD named, and each file that was not as that commit holds it - changed,
/// staged, new or gone; what git ignores is no part of it. Kept beside the ledger of the legs, so a green run is told to be of
/// the tree as it is now, or of one that was edited since - by what the files hold, never by a clock.
/// </summary>
/// <param name="Head">The commit HEAD named.</param>
/// <param name="Files">Each file not as HEAD holds it, by its path: the id git would store it as; empty where it was not there.</param>
/// <param name="Left">Each file the legs' own run changed and git does not ignore, by its path, as it was before the run and as the run left it: no edit of the tree.</param>
public sealed record LegTreeStand(string Head, IReadOnlyDictionary<string, string> Files, IReadOnlyDictionary<string, LegTreeLeft> Left)
{
    private const string Gone = "";

    /// <summary>Whether a tree that holds this holds what one that held <paramref name="other"/> did.</summary>
    /// <param name="other">What it held at another time; null where that could not be told, which nothing is the same as.</param>
    internal bool HoldsAs(LegTreeStand? other)
        => other is not null && Head == other.Head && Files.Count == other.Files.Count && Files.All(file => other.Files.TryGetValue(file.Key, out var held) && held == file.Value);

    /// <summary>Why what they stood on is no one tree, as a clause; null where it is one.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Untold { get; init; }

    /// <summary>What <paramref name="tree"/> holds now; null where git cannot say - no work tree of git's, no commit yet, or a file it could not read.</summary>
    /// <param name="git">Reads the tree.</param>
    /// <param name="tree">The tree's top.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static async Task<LegTreeStand?> OfAsync(IGitClient git, string tree, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);

        try
        {
            if (await git.ResolveCommitAsync(tree, "HEAD", cancellationToken).ConfigureAwait(false) is not { } head)
            {
                return null;
            }

            var working = await git.ListWorkingFilesAsync(tree, cancellationToken).ConfigureAwait(false);

            // One the index marks as git's not to look at is in no status, and is what the legs ran on all the same.
            var marked = await git.ListMarkedNamesChangedAsync(tree, cancellationToken).ConfigureAwait(false);
            List<string> there = [.. working.Where(file => !file.Gone).Select(file => file.Name.Text).Union(marked.Select(name => name.Text), StringComparer.Ordinal)];
            var ids = await git.HashWorkingFilesAsync(tree, there, cancellationToken).ConfigureAwait(false);
            var files = working.Where(file => file.Gone).ToDictionary(file => file.Name.Text, _ => Gone, StringComparer.Ordinal);

            foreach (var (path, id) in there.Zip(ids))
            {
                files[path] = id ?? Gone;
            }

            return new LegTreeStand(head, files, new Dictionary<string, LegTreeLeft>());
        }
        catch (Exception untold) when (KnownCauses.Answerable(untold) || untold is ProgramStartException)
        {
            return null;
        }
    }

    /// <summary>
    /// Keeps what the legs of <paramref name="records"/> stood on: <paramref name="before"/> they ran, with each file that is not
    /// so in <paramref name="after"/> - written, put back to what HEAD holds, or removed. Where HEAD itself moved while they ran,
    /// or git could not say, what they stood on is no one tree, which is kept with why (<see cref="Untold"/>).
    /// </summary>
    /// <param name="fileSystem">Keeps it.</param>
    /// <param name="git">Reads what HEAD holds of each file they left.</param>
    /// <param name="tree">The tree's top.</param>
    /// <param name="records">The directory their ledger is kept in.</param>
    /// <param name="before">The tree as they began; null where git could not say.</param>
    /// <param name="after">The tree as they ended; null where git could not say.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    internal static async Task KeepAsync(IFileSystem fileSystem, IGitClient git, string tree, string records, LegTreeStand? before, LegTreeStand? after, CancellationToken cancellationToken)
    {
        fileSystem.CreateDirectory(records);

        if (before is null || after is null)
        {
            Keep(fileSystem, records, stand: null);
            return;
        }

        if (before.Head != after.Head)
        {
            Write(NoOneTree("HEAD moved while it ran"));
            return;
        }

        List<string> changed = [.. before.Files.Keys.Union(after.Files.Keys, StringComparer.Ordinal).Where(path => !before.Files.TryGetValue(path, out var was) || !after.Files.TryGetValue(path, out var now) || was != now)];
        IReadOnlyDictionary<string, GitEntry> head;

        try
        {
            head = await git.ListEntriesAtAsync(tree, before.Head, changed, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception untold) when (KnownCauses.Answerable(untold) || untold is ProgramStartException)
        {
            Write(NoOneTree("git could not say what it changed of the tree"));
            return;
        }

        var left = changed.ToDictionary(path => path, path => new LegTreeLeft(HeldBy(before, path, head), HeldBy(after, path, head)), StringComparer.Ordinal);

        Write(before with { Left = left });

        void Write(LegTreeStand stand) => Keep(fileSystem, records, stand);
    }

    /// <summary>Keeps <paramref name="stand"/> in <paramref name="records"/>, for <see cref="Read"/>; where git could not say it, that it is no one tree's (<see cref="Untold"/>).</summary>
    /// <param name="fileSystem">Keeps it.</param>
    /// <param name="records">The directory it is kept in.</param>
    /// <param name="stand">What the tree held; null where git could not say.</param>
    internal static void Keep(IFileSystem fileSystem, string records, LegTreeStand? stand)
        => fileSystem.WriteAllTextAtomic(FileIn(records), JsonSerializer.Serialize(stand ?? NoOneTree("git could not say what the tree held as it ran"), JsonStateFile.Options) + "\n", CancellationToken.None);

    private static LegTreeStand NoOneTree(string why) => new(string.Empty, new Dictionary<string, string>(), new Dictionary<string, LegTreeLeft>()) { Untold = why };

    /// <summary>What the legs whose ledger <paramref name="records"/> keeps stood on; null where nothing was kept, or what was does not read.</summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="records">The directory their ledger is kept in.</param>
    public static LegTreeStand? Read(IFileSystem fileSystem, string records)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var file = FileIn(records);

        if (!fileSystem.IsFileOrUnlooked(file))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<LegTreeStand>(fileSystem.ReadAllText(file), JsonStateFile.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The files that are not now as each of <paramref name="stands"/> held them, in their order: none where the tree is as those
    /// legs ran in it; null where that cannot be told. A file is no edit where runs alone brought it from what those legs held to
    /// what it is: their own run, then each run after it that found the file as the one before left it. Each commit is asked
    /// once, what the tree holds otherwise than it is worked out once, and each stand looks at its own files alone.
    /// </summary>
    /// <param name="git">Reads what each commit holds.</param>
    /// <param name="tree">The tree's top.</param>
    /// <param name="now">The tree as it is; null where git could not say.</param>
    /// <param name="stands">What legs stood on, null for legs that kept none, and when their run was recorded.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static async Task<IReadOnlyList<LegTreeMoved?>> MovedSinceAsync(IGitClient git, string tree, LegTreeStand? now, IReadOnlyList<(LegTreeStand? Stand, DateTime Written)> stands, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(stands);

        var moved = new LegTreeMoved?[stands.Count];

        if (now is null)
        {
            return moved;
        }

        var heads = new Dictionary<string, Since?>(StringComparer.Ordinal);

        foreach (var head in stands.Select(each => each.Stand).OfType<LegTreeStand>().Where(stand => stand.Untold is null).GroupBy(stand => stand.Head, StringComparer.Ordinal))
        {
            try
            {
                IReadOnlyList<string> between = head.Key == now.Head ? []
                    : [.. (await git.ListNamesChangedBetweenAsync(tree, head.Key, now.Head, cancellationToken).ConfigureAwait(false)).Select(name => name.Text)];
                List<string> asked = [.. between.Concat(now.Files.Keys).Concat(head.SelectMany(stand => stand.Files.Keys)).Distinct(StringComparer.Ordinal)];
                var held = await git.ListEntriesAtAsync(tree, now.Head, asked, cancellationToken).ConfigureAwait(false);
                var then = head.Key == now.Head ? held : await git.ListEntriesAtAsync(tree, head.Key, asked, cancellationToken).ConfigureAwait(false);

                heads[head.Key] = new Since(asked.ToDictionary(path => path, path => (Then: Id(then, path), Now: HeldBy(now, path, held)), StringComparer.Ordinal));
            }
            catch (Exception untold) when (KnownCauses.Answerable(untold) || untold is ProgramStartException)
            {
                // A commit this repository no longer holds: what those legs ran on cannot be compared.
                heads[head.Key] = null;
            }
        }

        // Each file by what a commit held it as, with what is compared with that commit: a file led back is asked of those alone.
        var heldAs = heads.Values.OfType<Since>().SelectMany(since => since.Open.Select(file => (Key: file, Since: since))).ToLookup(file => file.Key, file => file.Since);

        // From the newest run back: what each file may have been held as for the runs since to have made it what it is.
        var led = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        foreach (var at in Enumerable.Range(0, stands.Count).Where(at => stands[at].Stand is { Untold: null }).OrderByDescending(at => stands[at].Written))
        {
            var stand = stands[at].Stand!;

            foreach (var (path, left) in stand.Left)
            {
                Work.Step();

                if (led.TryGetValue(path, out var leads) ? leads.Contains(left.After) : heads[stand.Head] is { } known && known.NowOf(path) == left.After)
                {
                    (leads ?? (led[path] = [left.After])).Add(left.Before);

                    foreach (var since in heldAs[(path, left.Before)])
                    {
                        since.Led(path);
                    }
                }
            }

            moved[at] = heads[stand.Head]?.Moved(stand, led);
        }

        return moved;
    }

    /// <summary>What a tree holds now otherwise than a commit did, but for the files runs alone brought from the one to the other.</summary>
    /// <param name="files">Each file asked of, as the commit held it and as the tree holds it.</param>
    private sealed class Since(IReadOnlyDictionary<string, (string Then, string Now)> files)
    {
        private readonly SortedSet<string> _open = new(files.Where(file => file.Value.Then != file.Value.Now).Select(file => file.Key), StringComparer.Ordinal);

        /// <summary>Each file the tree holds otherwise than the commit, with what the commit held it as.</summary>
        public IEnumerable<(string Path, string Then)> Open => files.Where(file => file.Value.Then != file.Value.Now).Select(file => (file.Key, file.Value.Then));

        /// <summary>What the tree holds of <paramref name="path"/>; null for one nothing changed, which is as the commit holds it.</summary>
        public string? NowOf(string path) => files.TryGetValue(path, out var file) ? file.Now : null;

        /// <summary>Takes <paramref name="path"/> for no edit: runs brought it from what the commit held to what it is.</summary>
        public void Led(string path) => _open.Remove(path);

        /// <summary>The files not as <paramref name="stand"/> held them: its own, and those of the commit's it held as they were.</summary>
        public LegTreeMoved Moved(LegTreeStand stand, IReadOnlyDictionary<string, HashSet<string>> led)
        {
            List<string> own = [];
            var held = 0;

            foreach (var (path, id) in stand.Files)
            {
                Work.Step();
                held += _open.Contains(path) ? 1 : 0;

                if (files[path].Now != id && !(led.TryGetValue(path, out var leads) && leads.Contains(id)))
                {
                    own.Add(path);
                }
            }

            // At most as many are passed over as the stand has files of its own.
            var first = _open.FirstOrDefault(path => !stand.Files.ContainsKey(path));

            return new LegTreeMoved(own.Append(first).OfType<string>().Min(StringComparer.Ordinal), own.Count + _open.Count - held);
        }
    }

    private static string HeldBy(LegTreeStand stand, string path, IReadOnlyDictionary<string, GitEntry> head) => stand.Files.TryGetValue(path, out var id) ? id : Id(head, path);

    private static string Id(IReadOnlyDictionary<string, GitEntry> held, string path) => held.TryGetValue(path, out var entry) ? entry.ObjectId : Gone;

    /// <summary>When what is kept in <paramref name="records"/> was written.</summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="records">The directory.</param>
    internal static DateTime WrittenIn(IFileSystem fileSystem, string records) => fileSystem.LastWriteTimeUtc(FileIn(records));

    /// <summary>Where the legs whose ledger is kept in <paramref name="records"/> keep it.</summary>
    /// <param name="records">The directory.</param>
    internal static string FileIn(string records) => Path.Combine(records, OrchestratorLayout.StepTreeFileName);
}

/// <summary>A file a run of legs changed: the id git would store it as before the run and after it, each empty where it was not there.</summary>
/// <param name="Before">As the run found it.</param>
/// <param name="After">As the run left it.</param>
public sealed record LegTreeLeft(string Before, string After);

/// <summary>What was changed of a tree since legs ran in it.</summary>
/// <param name="First">The first file changed, by its path; null where none was.</param>
/// <param name="Count">How many were.</param>
public sealed record LegTreeMoved(string? First, int Count);
