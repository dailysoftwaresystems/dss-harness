using System.Collections.Frozen;
using System.Text.RegularExpressions;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// An agent's tree that is the main checkout's, file for file, is bound as that one is: its files hold the binding the main checkout's
/// bind gave them already, so its build tool is asked nothing until something of it is otherwise (<see cref="LentWholeAsync"/>).
/// </summary>
public sealed partial class CSharpResolver
{
    /// <summary>The state of a path at which nothing is, as <see cref="CSharpProbes.State(IFileSystem, string, Func{string, string, string, Platform.RegistryRead}?)"/> says it.</summary>
    private const string NothingThere = "absent";

    /// <summary>What says that an analyzer configuration is the topmost one read (<c>root = true</c>), before its first section.</summary>
    private static readonly Regex Topmost = LinearRegex.Compile(@"\A[^\[]*?^[ \t]*root[ \t]*=[ \t]*true[ \t]*\r?$", RegexOptions.IgnoreCase | RegexOptions.Multiline);

    /// <inheritdoc/>
    public Task<bool> LentAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return Task.FromResult(LentIndex(tree, PathCase.In(fileSystem, tree.Root), out _) is not null);
    }

    /// <summary>
    /// The index the main checkout's last bind left, where it stands for <paramref name="tree"/> too, an agent's of which nothing of its own
    /// is kept: the same files, each by its blob, bound alike. Null where a bind of the tree's own wrote anything, and where the main
    /// checkout's stands for another tree, for none, or holds a failure.
    /// </summary>
    private CSharpIndex? LentIndex(CodeGraphTree tree, StringComparer paths, out OrchestrationStore.JournaledRead? read)
    {
        read = null;

        if (tree.MadeFrom is not { Stays: true } from || HeldOf(tree.Place) is not null
            || fileSystem.IsFileOrUnlooked(IndexFile(tree.Place)) || fileSystem.IsFileOrUnlooked(IndexJournal(tree.Place)))
        {
            return null;
        }

        if (ReadIndex(from.Place, paths, out var theirs) is not { Failing.Count: 0 } index || !StandsFor(index.Tree, tree.DigestFor(Bindings)))
        {
            return null;
        }

        read = theirs;
        return index;
    }

    /// <summary>The tree <paramref name="index"/> is of, the main checkout's, whose records <paramref name="tree"/> is told by where it is lent them: as its projects stand; null where they stand at no one root.</summary>
    private static CodeGraphTree? Lender(CodeGraphTree tree, CSharpIndex index)
    {
        if (index.Snapshot.FirstOrDefault().Value is not { } first || first.Units.Full.Length <= first.Project.Length)
        {
            return null;
        }

        var root = first.Units.Full[..^(first.Project.Length + 1)];
        return index.Snapshot.Values.All(project => project.Units.Full == Full(root, project.Project)) ? tree with { Root = root, Place = tree.MadeFrom!.Place, MadeFrom = null, Main = null } : null;
    }

    /// <summary>
    /// Whether <paramref name="tree"/>, an agent's, is bound as the main checkout is: every file the same (<see cref="LentIndex"/>), and all
    /// that checkout's builds read beside its files as it stood when they were asked - the SDK, the environment, what the machine answers, each
    /// file and folder outside - and, of each path below that checkout, the same at the tree's own: a file git keeps out that only one of the
    /// two holds, or that differs, has the tree asked itself. What a restore writes, the folders it stands in and its names among a folder's
    /// are each tree's own product, made of the same files, and a new worktree holds none of it yet; as the graph's own folders are. A name looked for in every folder above a project is there in none between the tree and the main checkout.
    /// </summary>
    /// <remarks>Reads what the main checkout's bind left, and starts nothing where the machine's answers stand (<see cref="MachineAsync"/>). Linear in what the index holds.</remarks>
    /// <returns>Whether it is; and where it is not, though its files are all that one's, what is otherwise.</returns>
    private async Task<(bool Lent, string? Otherwise)> LentWholeAsync(CodeGraphTree tree, CancellationToken cancellationToken)
    {
        var paths = PathCase.In(fileSystem, tree.Root);

        if (LentIndex(tree, paths, out var read) is not { } index || tree is not { MadeFrom: { } from, Main: { } given })
        {
            return (false, null);
        }

        if (Lender(tree, index) is not { } lender)
        {
            return (false, "the main checkout's projects do not stand at one root");
        }

        var main = Path.TrimEndingDirectorySeparator(Path.GetFullPath(given));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(tree.Root));

        // Below the main checkout, each look upwards from the tree ends where one from the main checkout does.
        if (CSharpBinder.PathOf(main, root, paths) is null || !paths.Equals(Path.TrimEndingDirectorySeparator(lender.Root), main))
        {
            return (false, "it does not stand below the main checkout");
        }

        var theirs = new Listing(main, tree.Entries, paths) { Place = from.Place };
        var here = new Listing(root, tree.Entries, paths) { Place = tree.Place, Main = given };

        // What each tree's own restore writes, by the main checkout's paths, and each folder below that checkout it stands in.
        var restored = new HashSet<string>(paths);
        var restoredIn = new HashSet<string>(paths);

        foreach (var project in here.Projects)
        {
            Work.Step();

            if (!index.Holds(project) || Stored(from.Place, project) is not { } record || Failing(record))
            {
                return (false, $"the main checkout holds no whole answer of '{project}'");
            }

            if (record.Read.Assets is { } assets)
            {
                restored.UnionWith(CSharpPreparation.Outputs(Full(main, project), assets).Select(Path.GetFullPath));

                for (var folder = Path.GetDirectoryName(Path.GetFullPath(assets)); folder is not null && !paths.Equals(folder, main) && CSharpBinder.PathOf(main, folder, paths) is not null && restoredIn.Add(folder); folder = Path.GetDirectoryName(folder))
                {
                    Work.Step();
                }
            }
        }

        if (index.Count != here.Projects.Count || store.GraphResolvedUnread(UnreadMarks(from.Place)).Values.Any())
        {
            return (false, "a bind of the main checkout is under way, or did not end");
        }

        var calls = index.Stamps.Keys.Select(Halves).Where(input => input.Before == MachineInput).Select(input => Halves(input.After)).ToList();
        await MachineAsync(here, calls.Select(call => (call.Before, Here(index.Toolsets.GetValueOrDefault(call.Before) ?? main) ?? root, call.After)), cancellationToken).ConfigureAwait(false);

        // Each name looked for where the main checkout stands, or in each folder above a project.
        var names = new HashSet<string>([.. FoundByName, .. UpwardLookups.AboveProject], paths);

        foreach (var (input, stamp) in index.Stamps)
        {
            Work.Step();
            cancellationToken.ThrowIfCancellationRequested();

            if (!Stands(input, stamp))
            {
                var (kind, of) = Halves(input);
                return (false, $"the {kind} '{Below(of.Replace('\0', ' '))}' its builds read is otherwise than as the main checkout was bound");
            }
        }

        foreach (var project in index.Snapshot.Values)
        {
            foreach (var path in project.Paths)
            {
                if (!path.TrimEnd('/').Contains('/', StringComparison.Ordinal))
                {
                    names.Add(path.TrimEnd('/'));
                }
            }

            if (project.Paths.Select(path => Full(main, path)).Concat(project.Units.Builds.SelectMany(build => build.Sources)).FirstOrDefault(full => !SameAt(full)) is { } apart)
            {
                return (false, $"'{Below(apart)}' is not the same in both");
            }
        }

        foreach (var folder in UpwardLookups.FoldersFrom(Path.GetDirectoryName(root)!).TakeWhile(folder => !paths.Equals(Path.TrimEndingDirectorySeparator(folder), main)))
        {
            if (names.FirstOrDefault(name => here.ProbeOf(fileSystem, Path.Combine(folder, name), registry).State != NothingThere) is { } above)
            {
                return (false, $"'{Below(Path.Combine(folder, above))}' stands above it");
            }
        }

        var otherwise = !EndsAtTheRoot() ? "its analyzer configuration does not end at its root"
            : SourcesOfItsOwn(root, here, index, paths, cancellationToken) ? "a C# file git does not list stands below a project of it"
            : !Still(from.Place, read!) ? "the main checkout was bound meanwhile"
            : null;
        return (otherwise is null, otherwise);

        // A path as the reason says it: from the main checkout's root, where it is below it.
        string Below(string full) => Path.IsPathFullyQualified(full) && CSharpBinder.PathOf(main, full, paths) is { } path ? path : full;

        // The path of the tree at full, one of the main checkout; null of one outside it.
        string? Here(string full) => paths.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(full)), main) ? root : CSharpBinder.PathOf(main, full, paths) is { } path ? Full(root, path) : null;

        bool Own(string full) => paths.Equals(Path.GetFullPath(full), Path.GetFullPath(from.Place)) || CSharpBinder.PathOf(from.Place, full, paths) is not null || restored.Contains(Path.GetFullPath(full));

        bool NamesTheMain(string text) => text.Contains(main, StringComparison.OrdinalIgnoreCase) || text.Contains(PathContainment.Forward(main), StringComparison.OrdinalIgnoreCase);

        // Whether an input outside the files stands as the main checkout's bind read it, and is the same to the tree.
        bool Stands(string input, string stamp)
        {
            var (kind, of) = Halves(input);

            switch (kind)
            {
                case MachineInput:
                    return !NamesTheMain(of) && Stamp(here, input, FrozenSet<string>.Empty) == stamp;

                case AssemblyInput or ContentInput or ProbeInput when Path.IsPathFullyQualified(of):
                    if (Own(of))
                    {
                        return true;
                    }

                    if (kind == ProbeInput && paths.Equals(Path.GetDirectoryName(Path.GetFullPath(of)) ?? string.Empty, main))
                    {
                        names.Add(Path.GetFileName(of));
                    }

                    return Stamp(theirs, input, FrozenSet<string>.Empty) == stamp
                        && (Here(of) is not { } own || (kind == ProbeInput ? AlikeButRestored(of, own) : Stamp(here, Input(kind, own), FrozenSet<string>.Empty) == stamp));

                case GlobalJsonInput:
                    if (Stamp(theirs, input, FrozenSet<string>.Empty) != stamp || GlobalJsonsOf(theirs, of) is not { Why: null } found)
                    {
                        return false;
                    }

                    return Here(of) is not { } folder || (GlobalJsonsOf(here, folder) is { Why: null } mine && mine.Files.SequenceEqual(found.Files.Select(file => file is null ? null : Here(file) ?? file), paths));

                case SdkInput:
                    return Stamp(theirs, input, FrozenSet<string>.Empty) == stamp
                        && (Halves(of).After is not { Length: > 0 } global || (Searched(global).Folders is { } folders && folders.All(folder => Here(folder) is null)));

                case RespondedInput:
                    return Stamp(theirs, input, FrozenSet<string>.Empty) == stamp && !NamesTheMain(stamp) && (Here(of) is not { } project || Stamp(here, Input(kind, project), FrozenSet<string>.Empty) == stamp);

                default:
                    return Stamp(theirs, input, FrozenSet<string>.Empty) == stamp;
            }
        }

        // Whether what stands at full, one of the main checkout's, is what stands at the tree's own path: a file of both by its blob, any other by what is there.
        bool SameAt(string full)
        {
            Work.Step();

            if (Own(full) || theirs.Holds(full) || Here(full) is not { } own)
            {
                return true;
            }

            return AlikeButRestored(full, own)
                && (theirs.ProbeOf(fileSystem, full, registry).State != CSharpProbes.FileState || (theirs.IdOf(fileSystem, full, assembly: false) is { Id: { } id } && here.IdOf(fileSystem, own, assembly: false).Id == id));
        }

        // Whether a look at full, one of the main checkout's, finds what one at the tree's own path does, but for what a restore of each writes: a folder
        // made for it, and its names among those a wildcard takes, which a tree not restored yet lacks.
        bool AlikeButRestored(string full, string own)
        {
            if (theirs.ProbeOf(fileSystem, full, registry).State is not { } there || here.ProbeOf(fileSystem, own, registry).State is not { } mine)
            {
                return false;
            }

            var at = Path.TrimEndingDirectorySeparator(Path.GetFullPath(full));

            return there == mine
                || (there == CSharpProbes.FolderState && mine == NothingThere && restoredIn.Contains(at))
                || (Path.GetDirectoryName(at) is { } folder && restoredIn.Contains(folder) && Unrestored(folder, there) is { } left && Unrestored(folder, mine) is { } held && left.SequenceEqual(held, StringComparer.Ordinal));
        }

        // The names a wildcard found in folder by state, but those a restore writes; null where state is of no wildcard. A folder not there holds none.
        List<string>? Unrestored(string folder, string state)
            => state == NothingThere ? []
                : state.StartsWith(CSharpProbes.Listed, StringComparison.Ordinal)
                    ? [.. state[CSharpProbes.Listed.Length..].Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(name => !(name.EndsWith('/') ? restoredIn : restored).Contains(Path.Combine(folder, name.TrimEnd('/'))))]
                    : null;

        // Whether no analyzer configuration above the tree adds to its own: the one at its root says it is the topmost, or there is none in the main checkout.
        bool EndsAtTheRoot()
            => !tree.Entries.ContainsKey(AnalyzerConfigurations[1])
                && (!tree.Entries.ContainsKey(UpwardLookups.EditorConfig) || Topmost.IsMatch(fileSystem.ReadAllText(Path.Combine(root, UpwardLookups.EditorConfig))));
    }

    /// <summary>
    /// Whether the tree holds a C# file below a project of it that git does not list and that project's globs may take: each folder below one
    /// looked in, but those its builds write to and those whose names begin with a dot.
    /// </summary>
    private bool SourcesOfItsOwn(string root, Listing here, CSharpIndex index, StringComparer paths, CancellationToken cancellationToken)
    {
        var apart = index.Snapshot.Values.SelectMany(project => project.Units.Apart).ToHashSet(paths);
        var seen = new HashSet<string>(paths);
        var folders = new Stack<string>(here.Projects.Where(project => !CSharpApps.Is(project)).Select(project => Path.GetDirectoryName(Full(root, project))!));

        while (folders.TryPop(out var folder))
        {
            Work.Step();
            cancellationToken.ThrowIfCancellationRequested();

            if (!seen.Add(folder))
            {
                continue;
            }

            var (files, below) = fileSystem.ListWritten(folder);

            if (files.Any(file => file.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !here.Holds(file.Path)))
            {
                return true;
            }

            foreach (var directory in below)
            {
                if (!Path.GetFileName(directory).StartsWith('.') && !(here.PathOf(directory) is { } path && apart.Contains(path)))
                {
                    folders.Push(directory);
                }
            }
        }

        return false;
    }
}
