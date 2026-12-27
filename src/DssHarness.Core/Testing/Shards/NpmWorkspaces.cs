using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The one reading of which packages of its workspace npm runs its command in, by what its words, its environment and its
/// settings files give its options that choose them (<see cref="WorkspacesSelected"/>), whatever the spelling - <c>-w</c>,
/// <c>--workspace=</c>, <c>npm_config_workspace</c>, <c>--workspaces</c>, <c>-ws</c>, <c>--include-workspace-root</c> -
/// read as npm 11 reads them: its project's root (workspaces/config's loadLocalPrefix, which takes a project above whose
/// <c>workspaces</c> hold the nearest one for its root, that one its workspace where nothing else names any), the packages
/// its root's <c>workspaces</c> name (@npmcli/map-workspaces), and those its filters choose among them
/// (lib/utils/get-workspaces.js: a package's name, its path, or the directory it is in) - the root's own project too where
/// its <c>--include-workspace-root</c> is set. Untold - which no reading tells, so its command is heavy by npm's name - where
/// the tree does not say: a pattern of its packages this reading does not follow, a file that does not read, a filter that
/// chooses none, a word or a variable that may give any of them.
/// </summary>
internal static class NpmWorkspaces
{
    /// <summary>
    /// The characters minimatch reads as a pattern's own, in a pattern of a workspace's packages or a filter - an extglob's
    /// <c>@</c> and <c>+</c> only before a <c>(</c>, so a scope's <c>@</c> is its name's.
    /// </summary>
    private static readonly char[] Magic = ['*', '?', '[', ']', '{', '}', '(', ')', '!', '\\'];

    /// <summary>
    /// The packages <paramref name="selected"/> chooses for npm reading its words in <paramref name="tree"/>'s start, as the
    /// type says: none where npm runs in no workspace - its command run in its project, as with nothing chosen. The root's
    /// own project first where it is added, then each package in the order npm gives them, each once, by the path npm starts
    /// it in (<see cref="NpmRoot.Placed"/>), whose links its process follows or not as its system does.
    /// The root's packages mapped once for a check (<see cref="NpmRoots"/>), each filter looked up among them, and what a list
    /// of filters chooses kept for it (<see cref="NpmRoots.Choosing"/>): linear in the filters and the packages they choose,
    /// however many commands a settings file's list chooses for from one place.
    /// </summary>
    /// <param name="tree">Where npm reads its words, its files and the project it finds (<see cref="RunnerTree.Project"/>).</param>
    /// <param name="selecting">Its options that choose them.</param>
    /// <param name="selected">What its words, its environment and its settings files give them.</param>
    /// <exception cref="UntoldPathException">
    /// Where the links on the way to a project or a package lead cannot be told past a place (<see cref="IFileSystem.ResolveLinks(string)"/>).
    /// </exception>
    internal static WorkspacesChosen Chosen(RunnerTree tree, WorkspaceSelection selecting, WorkspacesSelected selected)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(selecting);
        ArgumentNullException.ThrowIfNull(selected);

        if (selected.Untold is { } unsure)
        {
            return WorkspacesChosen.Unknown(unsure);
        }

        // Its root, by the one reading of it, which names the project as its workspace where nothing else names one.
        var npm = RootOf(tree);

        if ((npm.Untold is { } way ? $"the project it reads cannot be told, for {way}" : npm.Why) is { } why)
        {
            return WorkspacesChosen.Unknown(why);
        }

        var root = npm.Root;

        // No workspace: its command run in its project (npm.js execCommandClass, hasWsConfig).
        if (selected.Named.Count == 0 && npm.Implied is null && selected.All != true)
        {
            return WorkspacesChosen.None;
        }

        var roots = Roots(tree);
        var packages = roots.Packages(tree, root);

        return packages.Untold is { } untold ? WorkspacesChosen.Unknown(untold) : roots.Choosing(npm, selected, () => Choose(npm, packages, selected));
    }

    /// <summary>
    /// The packages npm runs a command in that nothing has it choose any for: those its globs read in the workspace its root
    /// names the project (<see cref="Choose"/>), where they are more than that project; none where they are not, its command
    /// run there as with nothing chosen. Untold where a project above whose packages cannot be told may be its root, and may
    /// name some beside the project too (<see cref="NpmRoots.Beside"/>).
    /// </summary>
    /// <param name="tree">As of <see cref="Chosen"/>.</param>
    /// <param name="selecting">As of <see cref="Chosen"/>.</param>
    /// <exception cref="UntoldPathException">
    /// As <see cref="Chosen"/> raises it: where the links on the way to the project, to a project above it or to a package
    /// lead cannot be told past a place - never where a way below where npm starts, by which the projects above that may be
    /// its root are asked, leads past one, which may be there, toward heavy (<see cref="NpmRoots.Beside"/>).
    /// </exception>
    internal static WorkspacesChosen Unasked(RunnerTree tree, WorkspaceSelection selecting)
    {
        ArgumentNullException.ThrowIfNull(tree);

        var npm = RootOf(tree);

        // Where the project itself cannot be told, what reads its scripts says so.
        if (npm.Untold is not null)
        {
            return WorkspacesChosen.None;
        }

        if (npm.Unsure is not null)
        {
            return Roots(tree).Beside(tree, npm) is { } why ? WorkspacesChosen.Unknown(why) : WorkspacesChosen.None;
        }

        return Chosen(tree, selecting, new WorkspacesSelected()) is { Directories: not [_] } chosen ? chosen : WorkspacesChosen.None;
    }

    /// <summary>Those of <paramref name="packages"/>, <paramref name="npm"/>'s, that <paramref name="selected"/> chooses (<see cref="Chosen"/>).</summary>
    internal static WorkspacesChosen Choose(NpmRoot npm, NpmPackages packages, WorkspacesSelected selected)
    {
        var (root, implied) = (npm.Root, npm.Implied);

        // Each chosen once, in the order chosen.
        var chosen = new List<string>();
        var taken = new HashSet<string>(StringComparer.Ordinal);

        void Take(string path)
        {
            if (taken.Add(path))
            {
                chosen.Add(npm.Placed(path));
            }
        }

        if (selected.WithRoot == true)
        {
            Take(root);
        }

        var given = selected.Named.Count > 0;

        if (!given && implied is null)
        {
            foreach (var package in packages.Found)
            {
                Work.Step();
                Take(package.Path);
            }
        }

        // The packages of each directory a filter names as theirs taken once, however many filters name it.
        var aboveTaken = new HashSet<string>(StringComparer.Ordinal);

        // Where none is given, the one npm starts in is named to it as a filter is, by its whole path (npm 11.6.2's
        // workspaces/config/lib/index.js, loadLocalPrefix): so its second glob of it, said from the root, is read from there
        // too - never a package in its own directory, whose path from there holds none of the root's names.
        foreach (var filter in given ? selected.Named : implied is null ? [] : [implied])
        {
            Work.Step();

            // An empty filter names no package: npm finds none by it.
            if (filter.Length == 0)
            {
                return WorkspacesChosen.Unknown("its filter '' names no package");
            }

            // A filter given may be a pattern too, as it is written, each of its system's separators a '/' as npm puts one there
            // (get-workspaces.js, globify), so a path of Windows' own is none; any, the one npm names itself among them, as its
            // second glob reads it.
            if (given && IsPattern(filter))
            {
                return WorkspacesChosen.Unknown($"its filter '{filter}' is read by npm as a pattern too, which no reading here follows");
            }

            int? at;

            try
            {
                at = packages.At(npm.Filtered(filter));
            }
            catch (NoPathException)
            {
                return WorkspacesChosen.Unknown($"its filter '{filter}' is no path, so it names no package");
            }

            if (npm.FromRoot(filter) is { } second && Matches(npm, packages, second, dotted: filter.StartsWith("./", StringComparison.Ordinal)))
            {
                return WorkspacesChosen.Unknown($"'{PathContainment.Forward(second)}', as its root names it, is read by npm as a pattern too, which no reading here follows");
            }

            // Its name; its path from there; or the directory it is in, as either of its globs names it.
            var found = new[] { packages.Named(filter), at }.OfType<int>().ToList();
            var names = found.Count > 0;

            foreach (var directory in npm.Holding(filter))
            {
                var under = packages.In(directory).Where(index => !npm.IsFrom(packages.Found[index].Path));

                names |= under.Any();
                found.AddRange(aboveTaken.Add(directory) ? under : []);
            }

            if (!names)
            {
                return WorkspacesChosen.Unknown($"its filter '{filter}' names none of the packages '{Path.Combine(root, "package.json")}' names");
            }

            // In the order npm gives them, whichever way each is chosen.
            found.Sort();

            foreach (var index in found)
            {
                Work.Step();
                Chosen(index);
            }
        }

        void Chosen(int index) => Take(packages.Found[index].Path);

        return chosen.Count == 0
            ? WorkspacesChosen.Unknown($"'{Path.Combine(root, "package.json")}' names no packages for it to run in")
            : new WorkspacesChosen(chosen, null);
    }

    /// <summary>
    /// Whether npm's second glob of <paramref name="path"/>, read as a pattern, may match a package no reading here tells it
    /// matches: one below where npm reads its filters - no name of any other's path from there is one a pattern's characters
    /// read, for that begins with <c>..</c> - or any other of the root's, where the pattern can read that too
    /// (<see cref="ReachesOut"/>).
    /// </summary>
    /// <param name="npm">The root, with where its filters are read from.</param>
    /// <param name="packages">What it names.</param>
    /// <param name="path">What the filter names, said from the root (<see cref="NpmRoot.FromRoot"/>).</param>
    /// <param name="dotted">Whether the filter is written from <c>./</c>, which each package's path then begins with, as no character of a pattern's reads.</param>
    private static bool Matches(NpmRoot npm, NpmPackages packages, string path, bool dotted)
        => ReachesOut(path) ? packages.Found.Count > 1 : !dotted && IsPattern(path) && packages.Below(npm.Filters);

    /// <summary>Whether <paramref name="path"/>, whose names npm puts a <c>/</c> between before it reads it, holds one of minimatch's characters.</summary>
    /// <param name="path">A relative path.</param>
    internal static bool IsPattern(string path) => PathContainment.Forward(path).IndexOfAny(Magic) >= 0;

    /// <summary>
    /// Whether <paramref name="path"/>, read as a pattern with <c>/*</c> after it, can match a path from where npm starts that
    /// begins with <c>..</c> or <c>.</c>, so any package of the root: each path it does not say, where it begins with a
    /// <c>!</c>, or an odd count of them (minimatch 10.0.3's parseNegate); else by what gives it names of its own choosing,
    /// <c>..</c> among them - a brace, a <c>\</c>, which npm turns into a <c>/</c>, or an extglob it begins with, whose
    /// alternative may be <c>..</c> whole (its ast.ts, justDots); or a first name that is a pattern beginning with <c>.</c> or
    /// <c>[.</c>, for minimatch reads a class of one character as that character, so <c>[.][.]</c>, <c>.[.]</c>,
    /// <c>.+(.)</c> or <c>..?(x)</c> can be <c>..</c>, and its guard against dots, which looks at the pattern's own text, never
    /// meets it (its brace-expressions.ts, parseClass; ast.ts).
    /// </summary>
    /// <param name="path">A relative path.</param>
    internal static bool ReachesOut(string path)
    {
        var forward = PathContainment.Forward(path);
        var read = forward.TrimStart('!');
        var first = read.Split('/', 2)[0];

        return (forward.Length - read.Length) % 2 == 1 || read is ['?' or '*' or '+' or '@', '(', ..] || read.IndexOfAny(['{', '\\']) >= 0
            || (IsPattern(first) && (first.StartsWith('.') || first.StartsWith("[.", StringComparison.Ordinal)));
    }

    /// <summary>As <see cref="NpmRoots.UntoldAbove"/> says, for the check <paramref name="tree"/> is read in.</summary>
    /// <param name="tree">Where npm reads its files.</param>
    /// <param name="directory">The directory, whole.</param>
    /// <param name="end">The project that ends the walk; none where none does.</param>
    internal static string? UntoldAbove(RunnerTree tree, string directory, string? end) => Roots(tree).UntoldAbove(tree, directory, end);

    /// <summary>The roots and the packages kept for the check <paramref name="tree"/> is read in; new ones where none keeps any.</summary>
    private static NpmRoots Roots(RunnerTree tree) => tree.Scripts?.NpmRoots ?? new NpmRoots();

    /// <summary>
    /// The root npm takes for the command <paramref name="tree"/> is read for - the one reading of it (npm 11's
    /// workspaces/config/lib/index.js, loadLocalPrefix), asked by what chooses its packages (<see cref="Chosen"/>), which
    /// <c>.npmrc</c> it reads (<see cref="ManagerSettings"/>) and where its install runs (<see cref="RunnerStart"/>'s
    /// workspace of an install): the command's own, worked out once and carried with it (<see cref="RunnerTree.Npm"/>,
    /// <see cref="Execution.CommandPlace.NpmRooted"/>: the directory its words name,
    /// <see cref="NpmRoot.Named(ReadPlace, string, string)"/>; else the one found from where npm starts,
    /// <see cref="RootFrom"/>) - never found again from a place it is read in, which can be a package that starts elsewhere.
    /// </summary>
    /// <param name="tree">Where npm reads its words, and its files.</param>
    /// <exception cref="InvalidOperationException">Where the command's root was not carried to <paramref name="tree"/>: a defect of who made it.</exception>
    /// <exception cref="UntoldPathException">
    /// Where the links on the way to the root, or to a package, lead cannot be told past a place (<see cref="IFileSystem.ResolveLinks(string)"/>).
    /// </exception>
    internal static NpmRoot RootOf(RunnerTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);

        return (tree.Npm ?? throw new InvalidOperationException($"npm's root is asked for in '{tree.Start}', where none was carried for its command.")).Value;
    }

    /// <summary>
    /// The root npm takes where its words name no directory: the project it finds from where it starts itself where they turn
    /// its workspaces off; else the first project above that one whose packages hold it, which then names it as its
    /// workspace - a project above that does not read, or names no packages, passed over, as npm passes it over; else the
    /// project itself. Where the packages of a project above cannot be told, none nearer naming it, the project, with each that
    /// may be the root: the nearest such and why, and the first farther out that is told to name it, the last npm would ask.
    /// Each directory above looked at once, each project there up to that one mapped once.
    /// </summary>
    /// <param name="tree">Where npm starts, and its files.</param>
    /// <param name="above">Whether a project above is looked for: not with its <c>--no-workspaces</c>, on which loadLocalPrefix returns at once.</param>
    /// <exception cref="UntoldPathException">As <see cref="RootOf"/> raises it.</exception>
    internal static NpmRoot RootFrom(RunnerTree tree, bool above)
    {
        ArgumentNullException.ThrowIfNull(tree);

        // Where nothing tells npm's walk on the machine the command runs on, the project where it starts.
        var found = tree.Project?.Invoke(ProjectWalk.Npm) ?? new ReadPlace(tree.Start, null);

        if (found.Path is not { } project)
        {
            return new NpmRoot(tree.Start) { Untold = found.Untold };
        }

        var root = above ? Roots(tree).Of(tree, project) : new NpmRoot(project);

        return root.Started(found.From ?? tree.Start);
    }

    /// <summary>
    /// Whether npm, started in <paramref name="tree"/>'s start, a project, may take for its root one above it that <paramref name="outside"/> tells to be: the one that names it (<see cref="RootFrom"/>), and where the packages of one
    /// nearer cannot be told, one whose patterns may reach it (<see cref="Reaches"/>), up to the first that surely does.
    /// </summary>
    /// <param name="tree">Where npm starts, and its files.</param>
    /// <param name="outside">Whether a directory is outside what is asked about.</param>
    /// <exception cref="UntoldPathException">As <see cref="RootOf"/> raises it.</exception>
    internal static bool MayLeave(RunnerTree tree, Func<string, bool> outside)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(outside);

        var root = RootFrom(tree, above: true);

        if (root.Unsure is null)
        {
            return root.Implied is not null && outside(root.Root);
        }

        for (var at = root.Unsure; at is not null; at = UntoldAbove(tree, at, root.Namer))
        {
            var reached = Reaches(RunnerStart.ProjectIn(tree, at).Patterns ?? [], Path.GetRelativePath(at, root.Root).Split(Path.DirectorySeparatorChar));

            if (outside(at) ? reached != false : reached == true)
            {
                return outside(at);
            }
        }

        return root.Namer is { } namer && outside(namer);
    }

    /// <summary>
    /// Whether <paramref name="patterns"/>, a project's <c>workspaces</c>, reach the directory <paramref name="names"/> lead to from it, as @npmcli/map-workspaces has glob read them: a name, <c>*</c> and <c>**</c> told - neither of the
    /// two a name that begins with a <c>.</c>, and nothing below a <c>node_modules</c> -; null where it cannot be told: a pattern that comes to a name with more than these, or one a negation takes back.
    /// </summary>
    /// <param name="patterns">The patterns, as the file writes them.</param>
    /// <param name="names">The names of the directories, in turn.</param>
    internal static bool? Reaches(IReadOnlyList<string> patterns, IReadOnlyList<string> names)
    {
        bool? reached = false;
        var taken = false;

        foreach (var pattern in names.Contains("node_modules", StringComparer.Ordinal) ? [] : patterns)
        {
            var rest = pattern.TrimStart('!');
            var one = Reached(rest.Split(['/', '\\']).Where(name => name is not ("" or ".")).ToList());

            if ((pattern.Length - rest.Length) % 2 == 1)
            {
                taken |= one != false;
            }
            else if (one != false && reached != true)
            {
                reached = one;
            }
        }

        return reached == true && taken ? null : reached;

        // The places in the pattern the names so far may stand before, a ** gone past or stayed at.
        bool? Reached(List<string> pattern)
        {
            var at = Past([0], pattern);

            foreach (var name in names)
            {
                Work.Step();

                if (at.Any(place => place < pattern.Count && IsUntold(pattern[place])))
                {
                    return null;
                }

                var hidden = name.StartsWith('.');
                at = Past(at.Where(place => place < pattern.Count && (pattern[place] is "*" or "**" ? !hidden : string.Equals(pattern[place], name, PathCase.Compared))).Select(place => pattern[place] == "**" ? place : place + 1), pattern);
            }

            return at.Contains(pattern.Count);
        }

        static SortedSet<int> Past(IEnumerable<int> places, List<string> pattern)
        {
            var all = new SortedSet<int>();

            foreach (var place in places)
            {
                var at = place;

                while (all.Add(at) && at < pattern.Count && pattern[at] == "**")
                {
                    at++;
                }
            }

            return all;
        }

        static bool IsUntold(string name) => name is not ("*" or "**") && (name == ".." || name.IndexOfAny(Magic) >= 0);
    }

    /// <summary>
    /// The packages the project in <paramref name="root"/> names by its <c>workspaces</c>, each by its name - its <c>name</c>,
    /// else its directory's, after its scope's where that is in one (<c>@scope/dir</c>, npm's name-from-folder) - and its
    /// directory as npm gives it, the root's and the names after it, no link followed, as
    /// @npmcli/map-workspaces finds them: each pattern - its leading <c>/</c> and <c>./</c> cut, as its getPatterns cuts them -
    /// a directory each of whose names is a name, or <c>*</c>, any name not starting with a <c>.</c>, never
    /// <c>node_modules</c>, which it ignores; a directory with no <c>package.json</c> passed over; each in the order its
    /// patterns name them, each once. Why they cannot be told: no file there, or one that does not read, a pattern with more
    /// than these (<c>**</c>, a negation, a class), a shape npm refuses, a package's file that does not read, two packages of
    /// one name, which npm refuses (map-workspaces' EDUPLICATEWORKSPACE) - two paths that lead to one by a link among them, for it
    /// compares the paths, no link followed. The patterns' names kept as one tree of them, and each directory walked once, with
    /// the names of it that reach it (<see cref="PatternNames"/>): listed once, each path asked of once, however many patterns
    /// reach it, those in it that a <c>*</c> alone reaches sharing one set of the names after; several names
    /// sought in one directory each looked up among those it holds, where it holds no more than they are, so a family of
    /// patterns costs each directory no more than it holds, whichever of them a <c>*</c> and its own name bring to it; each
    /// package's file and links looked up once.
    /// </summary>
    /// <param name="tree">Where npm reads its files.</param>
    /// <param name="root">The project's directory, whole.</param>
    internal static NpmPackages Packages(RunnerTree tree, string root)
    {
        var json = Path.Combine(root, "package.json");

        if (!tree.Files.IsFileOrUnlooked(json))
        {
            return new NpmPackages($"no package.json at '{root}' names any workspace");
        }

        var file = RunnerStart.ProjectIn(tree, root);

        if ((file.Unread ?? (file.Patterns is null ? $"'{json}' names its packages in a shape npm refuses" : null)) is { } refused)
        {
            return new NpmPackages(refused);
        }

        var packages = new NpmPackages(untold: null);

        // The patterns as one tree of their names, the last name of each knowing the first pattern that ends at it.
        var top = new PatternName();
        var count = 0;

        foreach (var pattern in file.Patterns!)
        {
            Work.Step();

            if (Segments(pattern) is not { } segments)
            {
                return new NpmPackages($"'{json}' names its packages by '{pattern}', which no reading here follows");
            }

            var node = top;

            foreach (var segment in segments)
            {
                Work.Step();
                node = node.Below.TryGetValue(segment, out var below) ? below : node.Below[segment] = new PatternName();
            }

            node.Ends ??= count++;
        }

        // Each directory once, with the names that reach it, the directories of one depth in the order of their names, so each
        // pattern's are; those where a pattern ends by the first that does.
        var ended = Enumerable.Range(0, count).Select(_ => new List<string>()).ToList();
        var walking = new Queue<(string Directory, PatternNames Names)>([(root, new PatternNames(top, []))]);

        while (walking.TryDequeue(out var next))
        {
            Work.Step();

            if (next.Names.Ends is { } first)
            {
                ended[first].Add(next.Directory);
            }

            foreach (var (path, names) in Below(next.Directory, next.Names))
            {
                walking.Enqueue((path, names));
            }
        }

        // The directories of it the names after those that reach it name, in order: each it holds looked up among them, where
        // one of them is '*' or it holds no more than they are - one spelt otherwise there asked of, as the file system may read
        // both as one; else each of them asked of.
        List<(string Path, PatternNames Names)> Below(string directory, PatternNames reach)
        {
            var found = new List<(string Path, PatternNames Names)>();

            if ((reach.Any ? Listed(() => tree.Files.EnumerateDirectories(directory), int.MaxValue) : reach.Count < 2 ? null : Few(() => tree.Files.EnumerateDirectories(directory), reach.Count)) is { } under)
            {
                var held = under.Select(path => Path.GetFileName(path)).ToHashSet(StringComparer.Ordinal);

                foreach (var path in under)
                {
                    Work.Step();

                    if (reach.After(Path.GetFileName(path)) is { } after)
                    {
                        found.Add((path, after));
                    }
                }

                if (reach.Count > 0)
                {
                    Asked(held.Select(name => PathCase.Refusing(name).Text).Distinct(StringComparer.Ordinal)
                        .SelectMany(reach.Alike)
                        .Where(name => !held.Contains(name)));
                }
            }
            else
            {
                Asked(reach.Named);
            }

            return found;

            void Asked(IEnumerable<string> names)
            {
                var at = found.Count;

                foreach (var name in names)
                {
                    Work.Step();

                    if (Path.Combine(directory, name) is var path && tree.Files.DirectoryExists(path))
                    {
                        found.Add((path, reach.After(name)!));
                    }
                }

                if (found.Count > at)
                {
                    found.Sort((one, other) => string.CompareOrdinal(one.Path, other.Path));
                }
            }
        }

        // Each pattern's directories in its order, each once.
        var named = new HashSet<string>(StringComparer.Ordinal);

        foreach (var directory in ended.SelectMany(directories => directories))
        {
            Work.Step();

            if (!tree.Files.IsFileOrUnlooked(Path.Combine(directory, "package.json")))
            {
                continue;
            }

            var package = RunnerStart.ProjectIn(tree, tree.Leads(directory));

            if (package.Unread is { } unread)
            {
                return new NpmPackages(unread);
            }

            var name = package.Name ?? OfFolder(directory);

            if (!named.Add(name))
            {
                return new NpmPackages($"two packages '{json}' names are named '{name}', which npm refuses");
            }

            packages.Add(new NpmPackage(name, directory));
        }

        return packages;

        // npm's name-from-folder: the directory's name, after its scope's where the one it is in is a scope's.
        static string OfFolder(string directory)
            => Path.GetFileName(Path.GetDirectoryName(directory)) is ['@', ..] scope ? $"{scope}/{Path.GetFileName(directory)}" : Path.GetFileName(directory);
    }

    /// <summary>What a directory holds, in order; none where it holds more than that many.</summary>
    /// <param name="held">Lists it.</param>
    /// <param name="most">How many.</param>
    private static List<string>? Listed(Func<IEnumerable<string>> held, int most)
    {
        var under = new List<string>();

        foreach (var path in held())
        {
            Work.Step();

            if (under.Count == most)
            {
                return null;
            }

            under.Add(path);
        }

        under.Sort(StringComparer.Ordinal);
        return under;
    }

    /// <summary>
    /// What a directory holds, for a lookup that is only another way to ask (<see cref="Listed"/>): none too where it cannot
    /// be listed, which may still be gone through, and where the asker lists it not.
    /// </summary>
    /// <param name="held">Lists it; none where the asker lists it not.</param>
    /// <param name="most">How many.</param>
    internal static List<string>? Few(Func<IEnumerable<string>?> held, int most)
    {
        try
        {
            return held() is { } listing ? Listed(() => listing, most) : null;
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            return null;
        }
    }

    /// <summary>The name of a directory npm looks for no package in.</summary>
    private const string Ignored = "node_modules";

    /// <summary>A name of the patterns of a workspace's packages, as one tree of them (<see cref="Packages"/>).</summary>
    private sealed class PatternName
    {
        /// <summary>The names after this one, by each, <c>*</c> among them: whole before the directories they reach are sought.</summary>
        public Dictionary<string, PatternName> Below { get; } = new(StringComparer.Ordinal);

        /// <summary>The first pattern that ends here, by its place among those that end where none before them does; none where none does.</summary>
        public int? Ends { get; set; }

        /// <summary>The names after this one that a directory is sought by, each with those after it: not <c>*</c>, nor the one nothing is sought in.</summary>
        public IEnumerable<KeyValuePair<string, PatternName>> Named => Below.Where(one => one.Key is not ("*" or Ignored));

        /// <summary>The one of them of that name; none where none is.</summary>
        /// <param name="name">The name.</param>
        public PatternName? Spelt(string name) => name is "*" or Ignored ? null : Below.GetValueOrDefault(name);

        /// <summary>How many those are.</summary>
        public int Count => Below.Count - (Below.ContainsKey("*") ? 1 : 0) - (Below.ContainsKey(Ignored) ? 1 : 0);

        /// <summary>Those names, by what those a file system can read as one have alike (<see cref="PathCase.Refusing"/>): made once, whatever directories they reach.</summary>
        public Dictionary<string, List<string>> Alike
            => _alike ??= Work.Each(Named).GroupBy(one => PathCase.Refusing(one.Key).Text, one => one.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);

        private Dictionary<string, List<string>>? _alike;
    }

    /// <summary>
    /// The names of the patterns that reach a directory (<see cref="PatternName"/>), and those after them that reach what it
    /// holds: the one that spells each name of its path, and beside it the sets a <c>*</c> on the way brings, each such a set
    /// itself, made once and shared by every directory it reaches, whatever names those have before it - never copied, nor gone
    /// through, for one of them. Each name of what the directory holds is looked up among its own and among those brought,
    /// whether its own spells it or not: in each of them apart, and put together with the others once as many names were looked for here as that one
    /// has (<see cref="Together"/>) - so names brought to each of many directories cost each what it holds, and many brought
    /// to one cost it one look at each name it holds.
    /// </summary>
    /// <param name="own">The name that spells it, each of the names before it spelt too from where the set begins; none where none does.</param>
    /// <param name="brought">Those a <c>*</c> brings to it, as they reach each directory they are shared by.</param>
    private sealed class PatternNames(PatternName? own, IReadOnlyList<PatternNames> brought)
    {
        private readonly Dictionary<string, PatternNames> _after = new(StringComparer.Ordinal);

        // Of those brought and put together: the names after them, and those alike.
        private readonly HashSet<string> _named = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _alike = new(StringComparer.Ordinal);

        // Those brought and not put together yet, and how many names were looked for among them.
        private List<PatternNames> _apart = [.. Work.Each(brought).Where(names => names.Count > 0)];
        private long _sought;

        // What a '*' after its own name brings, and what one after any of them does, each made once for every directory here.
        private readonly Lazy<PatternNames?> _star = new(() => own?.Below.GetValueOrDefault("*") is { } star ? new(star, []) : null, LazyThreadSafetyMode.None);
        private (PatternNames? Names, bool Made) _starred;

        /// <summary>The first pattern that ends at one of them (<see cref="PatternName.Ends"/>); none where none does.</summary>
        public int? Ends { get; } = brought.Select(names => names.Ends).Append(own?.Ends).Min();

        /// <summary>Whether one of them is followed by any name (<c>*</c>).</summary>
        public bool Any => Starred is not null;

        /// <summary>How many names after them a directory is sought by, one after several of them counted for each.</summary>
        public int Count { get; } = (own?.Count ?? 0) + brought.Sum(names => names.Count);

        /// <summary>Those names, each once.</summary>
        public IEnumerable<string> Named
        {
            get
            {
                Together(long.MaxValue);

                return (own?.Named.Select(one => one.Key) ?? []).Concat(_named).Distinct(StringComparer.Ordinal);
            }
        }

        /// <summary>Those names whose text a file system can read as that of <paramref name="key"/>'s, each once.</summary>
        /// <param name="key">What those have alike (<see cref="PathCase.Refusing"/>).</param>
        public IEnumerable<string> Alike(string key)
        {
            var apart = Apart();
            List<string> alike = [.. own?.Alike.GetValueOrDefault(key) ?? [], .. _alike.GetValueOrDefault(key) ?? [], .. Work.Each(apart).SelectMany(names => names.Alike(key))];

            return alike.Distinct(StringComparer.Ordinal);
        }

        /// <summary>Those that reach <paramref name="name"/> of the directory: by that name, and by <c>*</c> where that reads it; none where none does.</summary>
        /// <param name="name">A name the directory holds.</param>
        public PatternNames? After(string name)
        {
            if (_after.TryGetValue(name, out var known))
            {
                return known;
            }

            var any = name.Length > 0 && name[0] != '.' && name != Ignored;
            var spelt = own?.Spelt(name);
            var named = Brings(name);

            if (spelt is null && !named)
            {
                return any ? Starred : null;
            }

            return _after[name] = Of(spelt, named ? [any ? _star.Value : null, .. Work.Each(brought).Select(names => names.After(name))] : [any ? Starred : null])!;
        }

        private PatternNames? Starred
        {
            get
            {
                if (!_starred.Made)
                {
                    _starred = (Of(null, [_star.Value, .. Work.Each(brought).Select(names => names.Starred)]), true);
                }

                return _starred.Names;
            }
        }

        // That one beside those, as one set: the one of them itself where it stands alone, none where there is none.
        private static PatternNames? Of(PatternName? own, IEnumerable<PatternNames?> brought)
        {
            List<PatternNames> those = [.. brought.OfType<PatternNames>()];

            return own is null && those.Count < 2 ? those.SingleOrDefault() : new(own, those);
        }

        // Whether one of those brought is followed by that name.
        private bool Brings(string name)
        {
            var apart = Apart();

            return _named.Contains(name) || Work.Each(apart).Any(names => names.Seeks(name));
        }

        // Whether one of them, its own or one brought, is followed by that name.
        private bool Seeks(string name) => own?.Spelt(name) is not null || Brings(name);

        // Those to look one name more up in, each apart.
        private List<PatternNames> Apart()
        {
            if (_apart.Count > 0)
            {
                Together(++_sought);
            }

            return _apart;
        }

        // Puts together the names after each brought that has no more of them than that.
        private void Together(long most)
        {
            var apart = new List<PatternNames>();

            foreach (var names in Work.Each(_apart))
            {
                if (names.Count > most)
                {
                    apart.Add(names);
                    continue;
                }

                foreach (var text in Work.Each(names.Named))
                {
                    if (_named.Add(text))
                    {
                        var key = PathCase.Refusing(text).Text;

                        (_alike.TryGetValue(key, out var alike) ? alike : _alike[key] = []).Add(text);
                    }
                }
            }

            _apart = apart;
        }
    }

    /// <summary>
    /// The names of the directories <paramref name="pattern"/> names, in turn, each a name or <c>*</c>, its leading
    /// <c>/</c> and <c>./</c> and its trailing <c>/</c> cut; null where it says more than these, or nothing.
    /// </summary>
    private static string[]? Segments(string pattern)
    {
        var rest = pattern;

        while (rest.StartsWith('/') || rest.StartsWith("./", StringComparison.Ordinal))
        {
            rest = rest[(rest[0] == '/' ? 1 : 2)..];
        }

        var segments = rest.TrimEnd('/').Split('/');

        return rest.Length == 0 || segments.Any(segment => segment is "" or "." or ".." || (segment != "*" && segment.IndexOfAny(Magic) >= 0))
            ? null
            : segments;
    }
}

/// <summary>A package a project's <c>workspaces</c> name (<see cref="NpmWorkspaces.Packages"/>).</summary>
/// <param name="Name">Its name, as npm reads it.</param>
/// <param name="Path">Its directory as npm gives it, no link in it followed, by which npm places it and tells it from another.</param>
internal readonly record struct NpmPackage(string Name, string Path);

/// <summary>
/// The packages a project's <c>workspaces</c> name, in the order npm gives them, or why they cannot be told: each looked up
/// by its name, by its path and by the directory it is in, kept as it is added, so whatever asks goes through none of them.
/// </summary>
/// <param name="untold">Why they cannot be told, to end a sentence after "and"; <see langword="null"/> where they can be.</param>
internal sealed class NpmPackages(string? untold)
{
    private readonly List<NpmPackage> _found = [];
    private readonly Dictionary<string, int> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _byPath = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<int>> _byAbove = new(StringComparer.Ordinal);
    private readonly HashSet<string> _above = new(StringComparer.Ordinal);

    /// <summary>Why they cannot be told, to end a sentence after "and"; <see langword="null"/> where they can be.</summary>
    public string? Untold { get; } = untold;

    /// <summary>Each package, in order.</summary>
    public IReadOnlyList<NpmPackage> Found => _found;

    /// <summary>Which package has the name <paramref name="name"/>, by its place among them; none where none has.</summary>
    /// <param name="name">The name.</param>
    public int? Named(string name) => _byName.TryGetValue(name, out var index) ? index : null;

    /// <summary>Which package is at <paramref name="path"/> as npm gives it; none where none is.</summary>
    /// <param name="path">The path, whole.</param>
    public int? At(string path) => _byPath.TryGetValue(path, out var index) ? index : null;

    /// <summary>Those in the directory <paramref name="path"/> itself, as npm gives their paths, in order.</summary>
    /// <param name="path">The directory, whole.</param>
    public IReadOnlyList<int> In(string path) => _byAbove.GetValueOrDefault(path) ?? [];

    /// <summary>Whether one is below <paramref name="path"/>, however far.</summary>
    /// <param name="path">The directory, whole.</param>
    public bool Below(string path) => _above.Contains(path);

    /// <summary>Adds a package after the others: one whose name starts with a <c>.</c> in no directory, as a glob's <c>*</c> reads it.</summary>
    /// <param name="package">The package.</param>
    public void Add(NpmPackage package)
    {
        var index = _found.Count;

        _found.Add(package);
        _byName[package.Name] = index;
        _byPath[package.Path] = index;

        // Up to the first one before it is below too, so each directory is gone through once for them all.
        for (var at = Path.GetDirectoryName(package.Path); at is not null && _above.Add(at); at = Path.GetDirectoryName(at))
        {
            Work.Step();
        }

        if (Path.GetFileName(package.Path) is { Length: > 0 } leaf && leaf[0] != '.' && Path.GetDirectoryName(package.Path) is { } above)
        {
            (_byAbove.TryGetValue(above, out var under) ? under : _byAbove[above] = []).Add(index);
        }
    }
}

/// <summary>
/// The packages of the projects npm takes for its roots, and which root it takes for each project a check reads
/// (<see cref="NpmWorkspaces.RootOf"/>), kept for the check (<see cref="ProjectScripts.NpmRoots"/>). Each project's
/// packages are mapped once (<see cref="Packages"/>), its own root's and one above another alike. A project's root is the
/// first above it that names it, sought outward from the nearest, nothing past that one asked; where one whose packages
/// cannot be told stands nearer, that one may be it, and each such up to the one that names it. The nearest project at or
/// above each directory that names packages is found by a walk that keeps what it found for each directory it went through, so a walk that meets one walked before
/// ends there; and the way out past the projects mapped, whose packages are looked up and not gone through, is kept for each
/// of them with the nearest on it that cannot be told, so no later one goes over it again. Of each such that cannot be told,
/// the next such above it and the nearest such whose path down the way to it is a pattern, or reaches out, are kept once,
/// each looked for again only past where it was last asked to end, and shared by every one of a run between two such
/// (<see cref="NpmUntold"/>); the names of the directories on the way down to each nearest such asked of are kept for
/// the check, a directory's once (<see cref="Named"/>), and a walk from where npm starts goes down a step a name, only into
/// the directories, the links and what cannot be looked at, of those names, each told by its own kind
/// (<see cref="MayHoldAWay"/>, <see cref="Reading"/>): linear in the directories, the projects, what each npm starts
/// in holds and the packages, however many projects npm starts in side by side, in whatever order, however the ways of
/// those above part, and however far out the one told to name a project stands. Where npm starts in projects one below
/// another, each walk goes down what stands below the nearer too: work then as the directories below them times the most
/// that stand one below another on one path, an exception to the linear rule the owner named (2026-12-21), as CMake's
/// <c>MadeValues.SpansAcross</c> is. And where projects npm starts in side by side, or one below another, each meet a
/// directory that cannot be listed, or a link below it, each walk asks the projects above from there out by their whole
/// ways again, once a walk - each way one of its own start's, so what one start's walk asked answers none of another's:
/// work then as the starts that meet one times the projects above them whose packages cannot be told, answers exact - the
/// second such exception the owner named (2026-12-21).
/// </summary>
internal sealed class NpmRoots
{
    /// <summary>The nearest project at or above each directory looked at that names packages, by that directory; none where none does.</summary>
    private readonly Dictionary<string, string?> _nearest = new(StringComparer.Ordinal);

    /// <summary>What each project asked of names, by its directory.</summary>
    private readonly Dictionary<string, NpmPackages> _mapped = new(StringComparer.Ordinal);

    /// <summary>The nearest of the projects mapped that names each package, by the package's path as npm gives it.</summary>
    private readonly Dictionary<string, string> _namer = new(StringComparer.Ordinal);

    /// <summary>
    /// Of each project mapped, one above it with only such between them, the farthest a walk went to, none where none is
    /// above; and the nearest whose packages cannot be told from the project itself up to that one, none where each is told.
    /// </summary>
    private readonly Dictionary<string, (string? Next, string? Untold)> _beyond = new(StringComparer.Ordinal);

    /// <summary>The root of each project asked for, by its directory.</summary>
    private readonly Dictionary<string, NpmRoot> _roots = new(StringComparer.Ordinal);

    /// <summary>What each list of filters chose, by the root, with where they are read from, the list itself, and whether the root's own project is added (<see cref="Choosing"/>).</summary>
    private readonly Dictionary<(NpmRoot Npm, IReadOnlyList<string> Named, bool WithRoot), WorkspacesChosen> _choosing = [];

    /// <summary>Why each may run a command in packages beside its project, none where it cannot, by the project with where npm starts (<see cref="Beside"/>).</summary>
    private readonly Dictionary<NpmRoot, string?> _beside = [];

    /// <summary>Each project asked of whose packages cannot be told, with what stands above it, by its directory (<see cref="NpmUntold"/>).</summary>
    private readonly Dictionary<string, NpmUntold> _untold = new(StringComparer.Ordinal);

    /// <summary>The keys of the names of each directory on the way down to each nearest such asked of (<see cref="PathCase.Refusing"/>, <see cref="Named"/>).</summary>
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);

    /// <summary>The directories whose names, and the names of each above them, are kept (<see cref="Named"/>).</summary>
    private readonly HashSet<string> _named = new(StringComparer.Ordinal);

    /// <summary>
    /// What <paramref name="selected"/> chooses for <paramref name="npm"/>, worked out once for each list of filters - the one
    /// a settings file gives is the same for every command that reads it - and each place they are read from.
    /// </summary>
    /// <param name="npm">The root, with where its filters are read from.</param>
    /// <param name="selected">What chooses its packages.</param>
    /// <param name="choose">Works it out.</param>
    internal WorkspacesChosen Choosing(NpmRoot npm, WorkspacesSelected selected, Func<WorkspacesChosen> choose)
    {
        Work.Step();

        return _choosing.TryGetValue((npm, selected.Named, selected.WithRoot == true), out var known) ? known : _choosing[(npm, selected.Named, selected.WithRoot == true)] = choose();
    }

    /// <summary>
    /// The root npm takes for <paramref name="project"/>, walking above it (<see cref="NpmWorkspaces.RootOf"/>).
    /// </summary>
    /// <param name="tree">Where npm reads its files.</param>
    /// <param name="project">
    /// The project, whole, as npm finds it from the directory its process finds itself in
    /// (<see cref="FileSystem.LinkPaths.StartedIn(IFileSystem, string, bool)"/>), as npm compares it with the paths it gives a
    /// project's packages: on Linux and macOS, where that has every link followed, a package npm gives by a link is no project
    /// npm starts in; on Windows, which keeps the link, it is.
    /// </param>
    internal NpmRoot Of(RunnerTree tree, string project)
        => _roots.TryGetValue(project, out var known) ? known : _roots[project] = Sought(tree, project);

    /// <summary>
    /// The packages the project in <paramref name="directory"/> names (<see cref="NpmWorkspaces.Packages"/>), mapped once
    /// for the check: untold, saying so, where a file or a directory of them cannot be read.
    /// </summary>
    /// <param name="tree">Where npm reads its files.</param>
    /// <param name="directory">The project's directory, whole.</param>
    internal NpmPackages Packages(RunnerTree tree, string directory)
    {
        if (_mapped.TryGetValue(directory, out var known))
        {
            return known;
        }

        NpmPackages mapped;

        try
        {
            mapped = NpmWorkspaces.Packages(tree, directory);
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            mapped = new NpmPackages($"the packages of the workspace at '{directory}' could not be read: {exception.Message.TrimEnd('.')}");
        }

        _mapped[directory] = mapped;

        // Each that names a package is above it, so the longest is the nearest.
        foreach (var package in mapped.Found)
        {
            Work.Step();

            if (!_namer.TryGetValue(package.Path, out var namer) || namer.Length < directory.Length)
            {
                _namer[package.Path] = directory;
            }
        }

        return mapped;
    }

    /// <summary>
    /// The root of <paramref name="project"/>: the first above that names it, or itself where none does; and where one nearer
    /// cannot be told, itself with the nearest such (<see cref="NpmRoot.Unsure"/>) and the one that names it
    /// (<see cref="NpmRoot.Namer"/>). None past the one that names it asked.
    /// </summary>
    private NpmRoot Sought(RunnerTree tree, string project)
    {
        var at = Above(tree, project);
        string? unsure = null;

        while (true)
        {
            // Past the ones mapped, to the one that names it, or the first not asked of yet.
            var namer = _namer.GetValueOrDefault(project);
            var (next, untold) = Past(tree, at, namer);

            unsure ??= untold;

            if (next is null || next.Length <= namer?.Length)
            {
                return unsure is null
                    ? namer is null ? new NpmRoot(project) : new NpmRoot(namer) { Implied = project }
                    : new NpmRoot(project) { Unsure = unsure, Why = Packages(tree, unsure).Untold, Namer = namer };
            }

            _ = Packages(tree, next);
            at = next;
        }
    }

    /// <summary>
    /// The nearest project above <paramref name="directory"/>, and nearer than <paramref name="end"/>, whose packages cannot be
    /// told; none where each there is told. One not mapped yet is mapped.
    /// </summary>
    /// <param name="tree">Where npm reads its files.</param>
    /// <param name="directory">The directory, whole: the next project above it whose packages cannot be told is asked.</param>
    /// <param name="end">The project that ends the walk, above it; none where none does (<see cref="NpmRoot.Namer"/>).</param>
    internal string? UntoldAbove(RunnerTree tree, string directory, string? end)
    {
        var at = Above(tree, directory);

        while (true)
        {
            var (next, untold) = Past(tree, at, end);

            if (untold is not null || next is null || next.Length <= end?.Length)
            {
                return untold;
            }

            _ = Packages(tree, next);
            at = next;
        }
    }

    /// <summary>
    /// Why npm may run a command in packages beside its project though nothing chooses any: of the projects above that may be
    /// its root, for one whose packages cannot be told, out to the first told to name the project, may name some its second
    /// glob of the project reads (<see cref="Reading"/>), or for that one, told, names some (<see cref="NpmWorkspaces.Choose"/>);
    /// none where none does. Worked out once for each project and each place npm starts in.
    /// </summary>
    /// <param name="tree">Where npm reads its files.</param>
    /// <param name="npm">The project, with those that may be its root (<see cref="NpmRoot.Unsure"/>).</param>
    /// <returns>The reason, to end a sentence after "and": why that one's packages, or those of the nearest, cannot be told.</returns>
    internal string? Beside(RunnerTree tree, NpmRoot npm)
    {
        Work.Step();

        return _beside.TryGetValue(npm, out var known) ? known : _beside[npm] = Why();

        string? Why()
            => npm.Unsure is { } nearest && Reading(tree, npm, nearest) is { } root ? Packages(tree, root).Untold
                : npm.Namer is { } namer && NpmWorkspaces.Choose(npm.Under(namer), Packages(tree, namer), new WorkspacesSelected()) is not { Directories: [_] } ? npm.Why
                : null;
    }

    /// <summary>
    /// Of the projects above <paramref name="npm"/>'s whose packages cannot be told, nearer than the one told to name it, the
    /// nearest that may name one its second glob of the project reads: its path down the way to the project a pattern, where
    /// that can match any of the root's (<see cref="NpmWorkspaces.ReachesOut"/>) or a directory stands where npm starts, below
    /// which the others match - each entry there told by its own kind, never followed, a link or one that cannot be looked at
    /// taken for one (<see cref="MayHoldAWay"/>) -; or that directory itself there (<see cref="NpmRoot.Beside"/>). Asked by a walk down from where
    /// npm starts, a step a name, only into the directories each holds whose names stand on the way down to a nearest such
    /// asked of in the check (<see cref="Named"/>) - each told by its own kind, never followed (<see cref="MayHoldAWay"/>): a
    /// link among them gone to, one that cannot be looked at too, a file that can be holding no way, so it ends no walk -,
    /// each listed once a walk: at each depth it reaches, the one such that many
    /// directories above the nearest is asked by its whole way, once, where it stands nearer than the one found - so a way that
    /// is there is met, whatever other names the walk goes through. One that cannot be listed - where npm starts, or below
    /// it - and a link below it, which is not gone down, so no directory is gone into twice through links that lead round,
    /// end the walk there, and each such from the one at its depth out not asked yet is asked by its whole way, which the look
    /// follows past any link, nearest first, once a walk however many such it meets. A whole way that cannot be looked at, or
    /// that ends at a link which leads past a place that cannot be told, may be there - so may name one, as where it can be,
    /// toward heavy, never a refusal of the check (<see cref="LookedFiles.MayBeADirectory"/>); and where npm starts cannot be
    /// listed, whether a directory stands there cannot be told, so a pattern counts. None where none may.
    /// </summary>
    /// <param name="tree">Where npm reads its files.</param>
    /// <param name="npm">The project.</param>
    /// <param name="nearest">The nearest of them.</param>
    private string? Reading(RunnerTree tree, NpmRoot npm, string nearest)
    {
        var end = npm.Namer;
        var near = Kept(nearest);

        // The nearest found, none at or past the one told to name the project; each asked by its whole way once.
        string? found = null;
        var past = end?.Length ?? 0;
        var asked = new HashSet<string>(StringComparer.Ordinal);
        var swept = 0;
        var path = Path.GetRelativePath(nearest, npm.Root);
        var pattern = NpmWorkspaces.IsPattern(path) ? nearest : Holding(tree, near, end, place => place.Pattern, NpmWorkspaces.IsPattern);

        May(NpmWorkspaces.ReachesOut(path) ? nearest : Holding(tree, near, end, place => place.Out, NpmWorkspaces.ReachesOut));
        Named(nearest);

        // Each directory gone down to, with the project above the nearest by as many directories as it is below where npm starts.
        var down = new Stack<(string Directory, string Above, int Depth)>();

        down.Push((npm.Filters, nearest, 0));

        while (down.TryPop(out var at))
        {
            Work.Step();

            if (at.Above.Length <= past)
            {
                continue;
            }

            // The one rule for a directory that cannot be listed, where npm starts and below it alike, and for a link below it,
            // which is not gone down: the walk stops there, and each project above from the one at its depth out is asked by its
            // whole way, which the look follows; whether a directory stands where npm starts cannot be told then.
            if (Listing(tree, at.Directory, below: at.Depth > 0) is not { } held)
            {
                May(at.Depth == 0 ? pattern : null);
                Out(at.Above);
                continue;
            }

            if (at.Depth == 0 && pattern?.Length > past && Work.Each(held).Any(entry => MayHoldAWay(tree, entry)))
            {
                May(pattern);
            }

            if (Holds(at.Above))
            {
                May(at.Above);
            }

            if (PlatformPaths.DirectoryAbove(at.Above) is not { } above)
            {
                continue;
            }

            foreach (var entry in held)
            {
                Work.Step();

                if (_names.Contains(PathCase.Refusing(Path.GetFileName(entry)).Text) && MayHoldAWay(tree, entry))
                {
                    down.Push((entry, above, at.Depth + 1));
                }
            }
        }

        return found;

        // Whether the project at that place, not asked yet, is one whose packages cannot be told and its whole way is there,
        // or may be: one that cannot be looked at, or that leads past a place that cannot be told, toward heavy.
        bool Holds(string above)
            => asked.Add(above) && Untold(tree, above) && tree.Files.MayBeADirectory(npm.Beside(npm.ImpliedFrom(above)));

        // Each such from that place out, nearest first, to the first whose way is there: each once, none out past where one
        // asked so before began.
        void Out(string from)
        {
            for (string? above = from; above?.Length > past && above.Length > swept; above = Untold(tree, above) ? Next(tree, Kept(above), end)?.At : UntoldAbove(tree, above, end))
            {
                Work.Step();

                if (Holds(above))
                {
                    May(above);
                }
            }

            swept = Math.Max(swept, from.Length);
        }

        void May(string? root)
        {
            if (root?.Length > past)
            {
                (found, past) = (root, root.Length);
            }
        }
    }

    /// <summary>
    /// The names of <paramref name="directory"/> and of each directory above it kept (<see cref="_names"/>): each directory's
    /// once for the check, so a way already kept ends the walk up, for every one above it is kept with it.
    /// </summary>
    /// <param name="directory">The nearest project above one npm starts in whose packages cannot be told, whole.</param>
    private void Named(string directory)
    {
        for (var at = directory; at is not null && _named.Add(at); at = PlatformPaths.DirectoryAbove(at))
        {
            Work.Step();

            if (Path.GetFileName(at) is { Length: > 0 } name)
            {
                _names.Add(PathCase.Refusing(name).Text);
            }
        }
    }

    /// <summary>Whether <paramref name="directory"/> is a project that names packages, which cannot be told: one mapped once.</summary>
    /// <param name="tree">Where npm reads its files.</param>
    /// <param name="directory">The directory, whole.</param>
    private bool Untold(RunnerTree tree, string directory) => Nearest(tree, directory) == directory && Packages(tree, directory).Untold is not null;

    /// <summary>What is kept of the project at <paramref name="directory"/>, whose packages cannot be told; kept from now where it was not.</summary>
    /// <param name="directory">Its directory, whole.</param>
    private NpmUntold Kept(string directory) => _untold.TryGetValue(directory, out var kept) ? kept : _untold[directory] = new NpmUntold(directory);

    /// <summary>
    /// The next project above <paramref name="untold"/>'s whose packages cannot be told, nearer than <paramref name="end"/>; none
    /// where none is. Looked for once, and again only where <paramref name="end"/> stands farther out than the end it was last
    /// looked for within, from where that one ended (<see cref="Past"/>).
    /// </summary>
    /// <param name="tree">Where npm reads its files.</param>
    /// <param name="untold">The project.</param>
    /// <param name="end">The project that ends the walk, above it; none where none does.</param>
    private NpmUntold? Next(RunnerTree tree, NpmUntold untold, string? end)
    {
        Work.Step();

        if (untold.Next is null && (!untold.Looked || (untold.Reached is { } reached && !(end?.Length >= reached.Length))))
        {
            (untold.Looked, untold.Reached) = (true, end);

            if (UntoldAbove(tree, untold.At, end) is { } next)
            {
                untold.Next = Kept(next);
            }
        }

        return untold.Next is { } found && !(found.At.Length <= end?.Length) ? found : null;
    }

    /// <summary>
    /// Of the projects above <paramref name="untold"/>'s whose packages cannot be told, nearer than <paramref name="end"/>, the
    /// nearest whose path down to the next such on the way to it <paramref name="rule"/> holds of; none where none does. Each
    /// such passed kept as answering as the last it led to, so a run of them between two such is gone up once more only past
    /// where it last ended.
    /// </summary>
    /// <param name="tree">Where npm reads its files.</param>
    /// <param name="untold">The project.</param>
    /// <param name="end">The project that ends the walk, above it; none where none does.</param>
    /// <param name="of">What is kept of each for the rule.</param>
    /// <param name="rule">The rule: <see cref="NpmWorkspaces.IsPattern"/> or <see cref="NpmWorkspaces.ReachesOut"/>.</param>
    private string? Holding(RunnerTree tree, NpmUntold untold, string? end, Func<NpmUntold, NpmUntoldRule> of, Func<string, bool> rule)
    {
        var passed = new List<NpmUntoldRule>();
        var at = untold;

        while (of(at).Found is null)
        {
            Work.Step();

            if (of(at).Same is { } same)
            {
                passed.Add(of(at));
                at = same;
            }
            else if (Next(tree, at, end) is not { } next)
            {
                break;
            }
            else if (rule(Path.GetRelativePath(next.At, at.At)))
            {
                of(at).Found = next.At;
            }
            else
            {
                of(at).Same = next;
                passed.Add(of(at));
                at = next;
            }
        }

        foreach (var one in passed)
        {
            Work.Step();
            (one.Found, one.Same) = of(at).Found is { } holds ? (holds, (NpmUntold?)null) : ((string?)null, at);
        }

        return of(at).Found is { } found && !(found.Length <= end?.Length) ? found : null;
    }

    /// <summary>
    /// Whether <paramref name="entry"/>, held where npm starts or met by a walk below it, may hold a way, told by what stands
    /// at its name itself, never followed (<see cref="LookedFiles.KindAtNameOrUnlooked"/>): a directory, a link, and one that
    /// cannot be looked at; not a file, which holds none, nor nothing there. So where a link leads is never looked at here,
    /// nor a place on its way it cannot be told past: where npm starts, one counts as a directory below which a project's
    /// path that is a pattern matches others, toward heavy; below, the walk ends at it (<see cref="Listing"/>), the projects
    /// above asked by their whole ways.
    /// </summary>
    /// <param name="tree">Where npm reads its files.</param>
    /// <param name="entry">The entry, whole.</param>
    private static bool MayHoldAWay(RunnerTree tree, string entry)
        => tree.Files.KindAtNameOrUnlooked(entry) is null or PathKind.Directory or PathKind.Link;

    /// <summary>
    /// What <paramref name="directory"/> holds, its directories and its files, whole; none where it cannot be listed, and
    /// where it is a link below where npm starts - or whether it is one cannot be told -, which a walk does not go down, as
    /// it goes into no directory twice (<see cref="Reading"/>).
    /// </summary>
    /// <param name="tree">Where npm reads its files.</param>
    /// <param name="directory">The directory, whole.</param>
    /// <param name="below">Whether it is below where npm starts.</param>
    private static List<string>? Listing(RunnerTree tree, string directory, bool below)
        => NpmWorkspaces.Few(() => below && tree.Files.IsLink(directory) ? null : tree.Files.EnumerateDirectories(directory).Concat(tree.Files.EnumerateFiles(directory, recursive: false)), int.MaxValue);

    /// <summary>
    /// The first project at or above <paramref name="at"/> that is not mapped yet, going no farther than
    /// <paramref name="end"/> - none where each is - and the nearest of those before it, and nearer than
    /// <paramref name="end"/>, whose packages cannot be told. What it finds kept for each it went past.
    /// </summary>
    private (string? Next, string? Untold) Past(RunnerTree tree, string? at, string? end)
    {
        var passed = new List<(string Project, string? Untold)>();

        while (at is not null && !(at.Length <= end?.Length) && _mapped.TryGetValue(at, out var packages))
        {
            Work.Step();

            var (next, untold) = _beyond.TryGetValue(at, out var beyond) ? beyond : (Above(tree, at), packages.Untold is null ? null : at);

            passed.Add((at, untold));
            at = next;
        }

        string? nearest = null;

        for (var index = passed.Count - 1; index >= 0; index--)
        {
            nearest = passed[index].Untold ?? nearest;
            _beyond[passed[index].Project] = (at, nearest);
        }

        // What was kept may go farther than the end asked now.
        return (at, nearest?.Length <= end?.Length ? null : nearest);
    }

    /// <summary>The nearest project above <paramref name="directory"/> that names packages; none where none does.</summary>
    private string? Above(RunnerTree tree, string directory) => PlatformPaths.DirectoryAbove(directory) is { } above ? Nearest(tree, above) : null;

    /// <summary>
    /// The nearest project at or above <paramref name="directory"/> whose file reads and names packages - one that does
    /// not read, or names none, passed over, as npm passes it over; none where none does. What it finds kept for each
    /// directory it went through.
    /// </summary>
    private string? Nearest(RunnerTree tree, string directory)
    {
        var walked = new List<string>();
        string? found = null;

        for (var at = directory; at is not null; at = PlatformPaths.DirectoryAbove(at))
        {
            Work.Step();

            if (_nearest.TryGetValue(at, out found))
            {
                break;
            }

            walked.Add(at);

            if (tree.Files.IsFileOrUnlooked(Path.Combine(at, "package.json")) && RunnerStart.ProjectIn(tree, at) is { Unread: null, Workspaces: true })
            {
                found = at;
                break;
            }
        }

        foreach (var at in walked)
        {
            _nearest[at] = found;
        }

        return found;
    }
}

/// <summary>
/// A project whose packages cannot be told, kept for a check (<see cref="NpmRoots"/>): the next such above it, looked for out
/// to where a walk was asked to end, and again only past there; and for each rule of a path down a way, the nearest such above
/// it whose path down to the next such on the way to it the rule holds of - or, where none is found yet, the one above it that
/// answers as it does, the paths between holding no such.
/// </summary>
/// <param name="at">Its directory, whole.</param>
internal sealed class NpmUntold(string at)
{
    /// <summary>Its directory, whole.</summary>
    public string At { get; } = at;

    /// <summary>The next such above it; none where none is found yet.</summary>
    public NpmUntold? Next { get; set; }

    /// <summary>Whether that was looked for.</summary>
    public bool Looked { get; set; }

    /// <summary>The project the last look ended at, none found nearer; none where it went to the top.</summary>
    public string? Reached { get; set; }

    /// <summary>What is kept of it for the rule of a path that is a pattern (<see cref="NpmWorkspaces.IsPattern"/>).</summary>
    public NpmUntoldRule Pattern { get; } = new();

    /// <summary>What is kept of it for the rule of a pattern that can match any of the root's packages (<see cref="NpmWorkspaces.ReachesOut"/>).</summary>
    public NpmUntoldRule Out { get; } = new();
}

/// <summary>What is kept of a project whose packages cannot be told for one rule of a path down a way (<see cref="NpmUntold"/>).</summary>
internal sealed class NpmUntoldRule
{
    /// <summary>The nearest such above it whose path down to the next such on the way to it the rule holds of; none where none is found yet.</summary>
    public string? Found { get; set; }

    /// <summary>The one above it that answers as it does, the paths between holding no such; none where it is the last of its run found yet.</summary>
    public NpmUntold? Same { get; set; }
}

/// <summary>The root npm takes for a command (<see cref="NpmWorkspaces.RootOf"/>), and from where it reads the words that choose among that root's packages.</summary>
/// <param name="Root">
/// The root, whole: where the directory its words name leads, every link followed; else the project it finds, or a project above
/// whose packages hold that one, each as npm spells it from the directory its process finds itself in.
/// </param>
internal sealed record NpmRoot(string Root)
{
    /// <summary>The root as npm's words name it, whole, its links as spelt; the root itself where none names it.</summary>
    private string Spelt { get; init; } = Root;

    /// <summary>The directory npm finds itself in, whole, in the root or not (<see cref="Started"/>).</summary>
    private string Start { get; init; } = Root;

    /// <summary>The directory its filters are read from, whole (<see cref="Started"/>).</summary>
    private string From { get; init; } = Root;

    /// <summary>Why the root cannot be told, to end a sentence after "for"; none where it can be.</summary>
    public string? Untold { get; init; }

    /// <summary>The project, where the root above names it as its workspace; none where the root is the project.</summary>
    public string? Implied { get; init; }

    /// <summary>
    /// The nearest project above whose packages cannot be told, which may be the root, as each such farther out may be, up to
    /// <see cref="Namer"/> (<see cref="NpmRoots.UntoldAbove"/>); none where none is.
    /// </summary>
    public string? Unsure { get; init; }

    /// <summary>
    /// The first project above told to name the project, past <see cref="Unsure"/>: the root where each nearer names it not,
    /// and none past it is; none where none is told to name it, and where none nearer is untold, which leaves it the root.
    /// </summary>
    public string? Namer { get; init; }

    /// <summary>Why <see cref="Unsure"/>'s packages cannot be told, to end a sentence after "and".</summary>
    public string? Why { get; init; }

    /// <summary>The root npm's words name (its <c>--prefix</c>, <c>-C</c>): that directory itself, no walk above it.</summary>
    /// <param name="root">The directory, every link followed, or why it cannot be told.</param>
    /// <param name="spelt">The directory as they name it, whole.</param>
    /// <param name="start">The directory npm finds itself in, whole.</param>
    public static NpmRoot Named(ReadPlace root, string spelt, string start)
        => root.Path is { } whole ? new NpmRoot(whole) { Spelt = spelt }.Started(start) : new NpmRoot(spelt) { Untold = root.Untold };

    /// <summary>
    /// The same, npm started in <paramref name="start"/>: its filters read from there where that lies in the root as its words
    /// name it, else from the root (npm 11's lib/base-cmd.js, setWorkspaces: <c>relative(localPrefix, cwd)</c>).
    /// </summary>
    /// <param name="start">The directory npm finds itself in, whole.</param>
    public NpmRoot Started(string start)
        => this with { Start = start, From = PathContainment.IsInsideOrSame(Spelt, start, PathCase.Compared) ? start : Spelt };

    /// <summary>
    /// The directory <paramref name="filter"/> names, whole, as a package's own path: read from where npm reads its filters
    /// (npm 11.6.2's lib/utils/get-workspaces.js, <c>resolve(relativeFrom, filterArg)</c>), said as its packages are.
    /// </summary>
    /// <param name="filter">The filter.</param>
    /// <exception cref="NoPathException">Its text is no path the system takes.</exception>
    public string Filtered(string filter) => Said(Path.TrimEndingDirectorySeparator(LinkPaths.Whole(filter, From)));

    /// <summary>
    /// Whether the package at <paramref name="path"/> is, or holds, the directory npm reads its filters from: its path from
    /// there is empty, or ends with a <c>..</c>, which no <c>*</c> of its globs matches (<see cref="Holding"/>), so its name
    /// or its own path alone names it.
    /// </summary>
    /// <param name="path">The package's, as its packages are said.</param>
    public bool IsFrom(string path) => PathContainment.IsInsideOrSame(path, Filters, PathCase.Compared);

    /// <summary>
    /// What npm's second glob reads for <paramref name="filter"/>, with <c>/*</c> after it: what the filter names from where
    /// npm starts, said from the root; none for the root itself.
    /// </summary>
    /// <param name="filter">The filter.</param>
    public string? FromRoot(string filter)
        => Path.GetRelativePath(Spelt, Path.TrimEndingDirectorySeparator(LinkPaths.Whole(filter, Start))) is var text && text != "." ? text : null;

    /// <summary>The same for the project, the root here, were <paramref name="above"/> its root, which names it as a filter by its whole path.</summary>
    /// <param name="above">A project above it.</param>
    public string ImpliedFrom(string above) => Path.GetRelativePath(above, Root);

    /// <summary>The same npm, were <paramref name="above"/> its root, which names the project, the root here, as its workspace.</summary>
    /// <param name="above">A project above it.</param>
    public NpmRoot Under(string above) => new NpmRoot(above) { Implied = Root }.Started(Start);

    /// <summary>The directory <paramref name="path"/>, such a text, is of, read from where npm reads its filters: from <c>p</c>, <c>p</c> is <c>p/p</c>.</summary>
    /// <param name="path">The text.</param>
    public string Beside(string path) => Said(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, From)));

    /// <summary>The directory its filters are read from, said as its packages are.</summary>
    public string Filters => Said(From);

    /// <summary>
    /// The directories whose packages <paramref name="filter"/> chooses, said as its packages are: those get-workspaces.js
    /// matches, by their paths from where npm reads its filters, to the filter as it is written with <c>/*</c> after it - and,
    /// but for one written from <c>./</c>, whose paths it begins so too, to what the filter names from where npm starts, said
    /// from the root, with <c>/*</c> after it. Each names a directory where that text is its path from there, as minimatch
    /// compares them name by name: a <c>.</c> written in the filter past its first is a name's, so <c>.</c> itself names none.
    /// Of those packages it chooses each but the one its filters are read from or in (<see cref="IsFrom"/>).
    /// </summary>
    /// <param name="filter">The filter.</param>
    public IEnumerable<string> Holding(string filter)
    {
        var written = filter.StartsWith("./", StringComparison.Ordinal);
        var paths = new List<string>(2);

        if (Written(PathContainment.Forward(written ? filter[2..] : filter)) is { } own)
        {
            paths.Add(own);
        }

        if (!written && FromRoot(filter) is { } second)
        {
            paths.Add(second);
        }

        foreach (var path in paths)
        {
            var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, From));

            if (Path.GetRelativePath(From, directory) == path)
            {
                yield return Said(directory);
            }
        }

        // A relative path as it is written, each '..' after a name taken with it, as minimatch takes a pattern's; none of a rooted one.
        static string? Written(string path)
        {
            if (path.StartsWith('/'))
            {
                return null;
            }

            var names = new List<string>();

            foreach (var name in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                Work.Step();

                if (name == ".")
                {
                    return null;
                }

                if (name == ".." && names.Count > 0 && names[^1] != "..")
                {
                    names.RemoveAt(names.Count - 1);
                }
                else
                {
                    names.Add(name);
                }
            }

            return names.Count == 0 ? "." : string.Join(Path.DirectorySeparatorChar, names);
        }
    }

    /// <summary>The directory <paramref name="path"/>, whole, said as its packages are: one in the root as its words name it, from the root.</summary>
    private string Said(string path)
        => Spelt != Root && PathContainment.IsInsideOrSame(Spelt, path, PathCase.Compared)
            ? Path.TrimEndingDirectorySeparator(Path.Join(Root, path[Spelt.Length..]))
            : path;

    /// <summary>
    /// The directory <paramref name="path"/> - the root, or one of its packages' - as npm starts what it runs there: below the
    /// root as its words name it, whose links its packages' paths keep.
    /// </summary>
    /// <param name="path">The directory, the root's and the names after it.</param>
    public string Placed(string path)
        => Spelt != Root && PathContainment.IsInsideOrSame(Root, path, PathCase.Compared)
            ? Path.TrimEndingDirectorySeparator(Path.Join(Spelt, path[Root.Length..]))
            : path;
}

/// <summary>Which packages of its workspace npm runs its command in (<see cref="NpmWorkspaces.Chosen"/>).</summary>
/// <param name="Directories">Each package's directory, whole, as npm starts what it runs there; <see langword="null"/> where it runs in none, or which is untold.</param>
/// <param name="Untold">Why which cannot be told, to end a sentence after "and"; <see langword="null"/> where it can be.</param>
internal sealed record WorkspacesChosen(IReadOnlyList<string>? Directories, string? Untold)
{
    /// <summary>It runs in no workspace: in its project, as with nothing chosen.</summary>
    public static WorkspacesChosen None { get; } = new(null, null);

    /// <summary>Which it runs in cannot be told, for <paramref name="why"/>.</summary>
    /// <param name="why">Why.</param>
    public static WorkspacesChosen Unknown(string why) => new(null, why);
}
