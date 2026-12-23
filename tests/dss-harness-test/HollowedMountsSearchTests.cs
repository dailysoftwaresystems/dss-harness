using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The hidden places on the Windows machine's files searched by machine: small tables of mounts drawn at random - one inside
/// another, one nothing tells, a letter over a folder, links on both sides, two profiles - with places to hide - one that is not there and comes to be there once the command started among them - and trees to
/// write, each held to a plain model of which real file every path opens inside, read off bubblewrap's command line as the
/// kernel would lay it. The model shares nothing with <see cref="HollowedMounts"/>.
/// </summary>
public sealed class HollowedMountsSearchTests
{
    /// <summary>
    /// The command starts; nothing hidden is open by any path but where that is said; nothing the work needs is closed or read
    /// alone; nothing else is closed; and nothing is open that the rules before a mount was made anew kept out.
    /// </summary>
    [Fact]
    public void NoTableOfMounts_OpensAHiddenPlaceUnsaid_NorClosesWhatTheWorkNeeds()
    {
        var found = new SortedDictionary<string, (int Count, string First)>(StringComparer.Ordinal);

        for (var seed = 1; seed <= 4000; seed++)
        {
            foreach (var (kind, what) in new World(seed).Faults().DistinctBy(fault => fault.Kind))
            {
                found[kind] = found.TryGetValue(kind, out var before) ? (before.Count + 1, before.First) : (1, $"seed {seed}: {what}");
            }
        }

        Assert.True(found.Count == 0, string.Join("\n", found.Select(fault => $"{fault.Key} ({fault.Value.Count}): {fault.Value.First}")));
    }

    private enum Is
    {
        File,
        Directory,
        Link,
    }

    /// <summary>What stands at a path: its kind, the real file it is, and where it leads where it is a link.</summary>
    private sealed record Node(Is Kind, string Real, string? Target = null, bool Written = false);

    private static bool Under(string place, string path) => path == place || path.StartsWith(place.EndsWith('/') ? place : place + "/", StringComparison.Ordinal);

    private static bool UnderWindows(string place, string real) => real.Equals(place, StringComparison.OrdinalIgnoreCase) || real.StartsWith(place.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>The path <paramref name="path"/> is once every link on its way is followed by what <paramref name="at"/> says stands at each; null where it leads nowhere.</summary>
    private static string? Followed(string path, Func<string, Node?> at, bool last, int depth = 0)
    {
        var names = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var now = string.Empty;

        for (var name = 0; name < names.Length; name++)
        {
            var next = $"{now}/{names[name]}";

            if (at(next) is not { } node)
            {
                return null;
            }

            if (node.Kind == Is.Link && (last || name < names.Length - 1))
            {
                if (depth > 8 || Followed(node.Target!, at, last: true, depth + 1) is not { } led)
                {
                    return null;
                }

                next = led;
            }

            now = next;
        }

        return now.Length == 0 ? "/" : now;
    }

    private sealed class World
    {
        private static readonly string[] Folders = [@"C:\", @"C:\u", @"C:\u\.ssh", @"C:\u\.ssh\old", @"C:\u\app", @"C:\v", @"C:\work", @"C:\work\keys", @"C:\x", @"C:\2024", @"D:\", @"D:\.ssh", @"D:\u"];
        private static readonly string[] Files = [@"C:\u\.ssh\id", @"C:\u\.ssh\old\id", @"C:\u\app\key", @"C:\u\app\tool", @"C:\u\doc", @"C:\v\key", @"C:\v\doc", @"C:\work\keys\k", @"C:\work\src", @"C:\x\in", @"C:\2024\k", @"C:\key", @"D:\.ssh\id", @"D:\u\doc", @"D:\key", @"D:\doc"];

        private readonly Dictionary<string, Node> _windows = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Node> _linux = new(StringComparer.Ordinal);
        private readonly List<(string Point, string Folder, string Spelt)> _mounts = [];
        private readonly WindowsDouble _letters = WindowsDouble.Disks();
        private readonly bool _lettersTold;
        private readonly HashSet<string> _hidden = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _linked = [];
        private readonly List<IsolatedPath> _own = [];
        private readonly List<string> _users = [];
        private readonly List<string> _written = ["/home/me/repo"];

        /// <summary>What a link leads to where nothing is as the work starts, and comes to be there while it runs.</summary>
        private readonly List<string> _gone = [];

        public World(int seed)
        {
            var random = new Random(seed);
            bool Chance(int of) => random.Next(of) == 0;
            string Folder() => Folders[random.Next(Folders.Length)];

            foreach (var folder in Folders)
            {
                _windows[folder.TrimEnd('\\')] = new Node(Is.Directory, folder.TrimEnd('\\'));
            }

            foreach (var file in Files)
            {
                _windows[file] = new Node(Is.File, file);
            }

            if (Chance(3))
            {
                _windows[@"C:\link"] = new Node(Is.Link, @"C:\link", Chance(2) ? "/mnt/c/u" : "/mnt/c/work");
            }

            foreach (var directory in new[] { "/", "/mnt", "/home", "/home/me", "/home/me/t", "/home/me/repo", "/home/me/.kube", "/tmp", "/dev" })
            {
                _linux[directory] = new Node(Is.Directory, "linux:" + directory);
            }

            _linux["/home/me/repo/file"] = new Node(Is.File, "linux:/home/me/repo/file");
            _linux["/home/me/.kube/config"] = new Node(Is.File, "linux:/home/me/.kube/config");
            _linux["/dev/null"] = new Node(Is.File, "linux:/dev/null");

            void Mount(string point, string folder, string? spelt = null)
            {
                _mounts.Add((point, folder, spelt ?? folder));

                // A mount's point stands on what it is mounted over.
                if (!point.StartsWith("/mnt/c/", StringComparison.Ordinal))
                {
                    _linux[point] = new Node(Is.Directory, "linux:" + point);
                }
            }

            Mount("/mnt/c", @"C:\");

            if (Chance(2))
            {
                Mount("/mnt/d", @"D:\");
            }

            if (Chance(3))
            {
                Mount("/mnt/c/x", Folder());
            }

            if (Chance(3))
            {
                Mount("/home/me/repo/win", Folder());
            }

            if (Chance(4))
            {
                Mount("/home/me/.kube/win", Folder());
            }

            if (Chance(4))
            {
                Mount("/tmp/win", Folder());
            }

            if (Chance(3))
            {
                var over = Folder();
                _letters.Devices["S:"] = $@"\??\{over}";
                Mount("/mnt/s", over, @"S:\");
            }

            if (Chance(4))
            {
                Mount("/mnt/n", Folder(), @"\\pc\share");
            }

            _lettersTold = !Chance(4);

            // The Windows user's own, each by every path the table says; this user's by a link, or by a name of no letters.
            foreach (var place in new[] { @"C:\u\.ssh", @"C:\u\app\key", @"C:\v\key" }.Where(_ => !Chance(3)))
            {
                _hidden.Add(place);
                _users.AddRange(Table.PathsOf(place));
            }

            if (Chance(2))
            {
                var links = new[] { "/mnt/c/u/app", "/mnt/c/work/keys", "/mnt/c/x", "/mnt/c/x/keys", "/mnt/c/x/.ssh" }.Where(path => At(path) is { Kind: Is.Directory }).ToArray();
                var led = links[random.Next(links.Length)];
                _hidden.Add(At(led)!.Real);
                _linked.Add(led);
                _own.Add(new IsolatedPath(led, Directory: true));
            }

            if (Chance(3))
            {
                _hidden.Add(@"C:\2024");
                _own.Add(new IsolatedPath("/mnt/c/2024", Directory: true));
            }

            if (Chance(2))
            {
                _own.Insert(random.Next(_own.Count + 1), new IsolatedPath("/home/me/.kube", Directory: true));

                if (Chance(3))
                {
                    _own.Add(new IsolatedPath("/home/me/.kube/config", Directory: false));
                }
            }

            if (Chance(4) && At("/mnt/d/u") is not null)
            {
                _written.Add("/mnt/d/u");
            }

            if (Chance(2))
            {
                var led = new[] { "/mnt/c/gone", "/mnt/c/u/gone", "/mnt/c/none/deep/gone", "/mnt/c/x/gone", "/mnt/d/u/gone" }.Where(path => At(path) is null && _mounts.Any(mount => Under(mount.Point, path))).ToArray();

                _gone.Add(led[random.Next(led.Length)]);
                _hidden.Add(RealOf(_gone[0]));
            }
        }

        /// <summary>The place of the Windows machine <paramref name="path"/> is, whether or not anything is there.</summary>
        private string RealOf(string path) => MountOf(path) is var (point, folder, _) ? (folder.TrimEnd('\\') + path[point.Length..].Replace('/', '\\')).TrimEnd('\\') : path;

        /// <summary>Puts a key at each place that was not there, once the command line is laid.</summary>
        private void ComesToBe()
        {
            foreach (var real in _gone.Select(RealOf))
            {
                for (var above = real; above.Length > 2 && !_windows.ContainsKey(above); above = above[..above.LastIndexOf('\\')])
                {
                    _windows[above] = new Node(Is.Directory, above);
                }

                _windows[$@"{real}\k"] = new Node(Is.File, $@"{real}\k");
            }
        }

        private WindowsMountTable Table => WindowsMountTable.Read("25 1 8:32 / / rw,relatime - ext4 /dev/sdc rw\n"
            + string.Concat(_mounts.Select((mount, at) => $"{50 + at} 25 0:{50 + at} / {mount.Point} rw,noatime - 9p {mount.Spelt.Replace(@"\", @"\134", StringComparison.Ordinal)} rw,aname=drvfs;path={mount.Spelt}\n")));

        /// <summary>What stands at <paramref name="path"/> itself outside, no link before its last name.</summary>
        private Node? At(string path)
        {
            var (point, folder, _) = _mounts.Where(mount => Under(mount.Point, path)).OrderBy(mount => mount.Point.Length).LastOrDefault();

            return point is null
                ? _linux.GetValueOrDefault(path)
                : _windows.GetValueOrDefault((folder.TrimEnd('\\') + path[point.Length..].Replace('/', '\\')).TrimEnd('\\'));
        }

        private IEnumerable<string> Named(string directory)
        {
            var (point, folder, _) = _mounts.Where(mount => Under(mount.Point, directory)).OrderBy(mount => mount.Point.Length).LastOrDefault();

            if (point is null)
            {
                return _linux.Keys.Where(path => path != "/" && path[..Math.Max(1, path.LastIndexOf('/'))] == directory).Select(path => path[(path.LastIndexOf('/') + 1)..]);
            }

            var real = (folder.TrimEnd('\\') + directory[point.Length..].Replace('/', '\\')).TrimEnd('\\') + "\\";

            return _windows.Values.Select(node => node.Real).Where(name => name.StartsWith(real, StringComparison.OrdinalIgnoreCase) && !name[real.Length..].Contains('\\') && name.Length > real.Length).Select(name => name[real.Length..]);
        }

        private IEnumerable<string> Paths(string directory, int depth = 0)
        {
            foreach (var name in Named(directory).Order(StringComparer.Ordinal).ToList())
            {
                var path = $"{directory.TrimEnd('/')}/{name}";

                yield return path;

                if (depth < 8 && At(path)?.Kind == Is.Directory)
                {
                    foreach (var below in Paths(path, depth + 1))
                    {
                        yield return below;
                    }
                }
            }
        }

        public IEnumerable<(string Kind, string What)> Faults()
        {
            var files = new Outside(this);
            var table = Table;
            var told = new WindowsHostTold("windows", null, null) { Letters = _lettersTold ? _letters : null, LettersWhy = _lettersTold ? null : "no letters" };
            string? OnWindows(string path) => table.PlaceOf(path) is not { } there ? null
                : told.Letters is { } letters ? SpeltPath.FromWhatItsLetterStandsFor(there, letters) ?? there
                : throw new DirectoryNotFoundException(told.LettersWhy);
            var made = HollowedMounts.Of(files, table, [.. _own.Select(place => place.Path).Where(path => table.OnWindows(path) is not null), .. _gone, .. _users], OnWindows, _written, _written, point => Under("/tmp", point));
            var says = string.Join(", ", _mounts.Select(mount => $"{mount.Point}={mount.Spelt}[{mount.Folder}]")) + $"; own {string.Join(' ', _own.Select(place => place.Path))}; users {string.Join(' ', _users)}; gone {string.Join(' ', _gone)}; written {string.Join(' ', _written)}; letters {_lettersTold}";

            // Such work is refused, as a link that cannot be held is.
            if (made.Openings.Any(opening => opening.Why is not null && _linked.Contains(opening.Place)))
            {
                yield break;
            }

            var profile = new IsolationProfile(
                [.. _own.Concat(made.Openings.Where(opening => opening is { Why: null, Absent: false }).Select(opening => new IsolatedPath(opening.Path, files.DirectoryExists(opening.Path)))).DistinctBy(place => place.Path)],
                [.. _written.Select(tree => new IsolatedWrite(tree, Directory: true, Writable: true))])
            {
                Hollowed = made.Mounts,
                Reads = _written,
                Temp = "/home/me/t",
            };
            var inside = new Inside(this);

            if (inside.Lay(new Bubblewrap("bwrap", "0.8.0", []).Command(profile, "program", []).Arguments) is { } failed)
            {
                yield return ("does not start", $"{failed}; {says}");
                yield break;
            }

            ComesToBe();

            foreach (var path in Paths("/").ToList())
            {
                foreach (var asked in new[] { path, Upper(path) }.Distinct(StringComparer.Ordinal))
                {
                    var outside = Followed(asked, At, last: true) is { } led ? At(led) : null;
                    var at = Followed(asked, inside.At, last: true);
                    var seen = at is null ? null : inside.At(at);

                    if (outside is null || outside.Kind != Is.File)
                    {
                        continue;
                    }

                    var hidden = _hidden.FirstOrDefault(place => UnderWindows(place, outside.Real));
                    var needed = _written.Any(tree => Under(tree, asked));

                    if (seen is not null && hidden is not null && !Said(made, at!, hidden))
                    {
                        yield return (Untold(at!, hidden) ? "a hidden place is open, unsaid, by a mount nothing tells" : "a hidden place is open, unsaid", $"{asked} opens {seen.Real}; {says}");
                    }
                    else if (seen is not null && Under("/tmp", at!) && !needed)
                    {
                        yield return ("a mount under the child's own temporary directory is seen", $"{asked}; {says}");
                    }
                    else if (hidden is null && needed && seen is not { Written: true })
                    {
                        yield return ("what the work needs is closed, or read alone", $"{asked} is {seen}; {says}");
                    }
                    else if (hidden is null && seen is null && asked == path && !Under("/tmp", path) && !Closed(path))
                    {
                        yield return ("a file no rule hides is closed", $"{asked} is {outside.Real}; {says}");
                    }
                }
            }
        }

        /// <summary>The path in another case below its mount.</summary>
        private string Upper(string path)
            => _mounts.Where(mount => Under(mount.Point, path)).OrderBy(mount => mount.Point.Length).LastOrDefault().Point is { } point ? point + path[point.Length..].ToUpperInvariant() : path;

        private (string Point, string Folder, string Spelt) MountOf(string path) => _mounts.Where(mount => Under(mount.Point, path)).OrderBy(mount => mount.Point.Length).LastOrDefault();

        /// <summary>Whether nothing here tells what the mount of <paramref name="path"/> opens of <paramref name="hidden"/>: a share, or, where that machine told no letters, another drive.</summary>
        private bool Untold(string path, string hidden) => MountOf(path).Spelt is { } spelt && (spelt.StartsWith(@"\\", StringComparison.Ordinal) || (!_lettersTold && spelt[..2] != hidden[..2]));

        /// <summary>
        /// Whether it is said that <paramref name="path"/> opens <paramref name="hidden"/>: its opening is not held and says why, or
        /// it is on a mount nothing tells, which is the place or in it, where the end of no path could name it.
        /// </summary>
        private bool Said(HollowedMounts made, string path, string hidden)
            => made.Openings.Any(opening => opening.Why is not null && Under(opening.Path.ToUpperInvariant(), path.ToUpperInvariant()))
                || (Untold(path, hidden) && (UnderWindows(hidden, MountOf(path).Folder.TrimEnd('\\')) || _gone.Any(gone => RealOf(gone) == hidden)) && made.Untold.Any(why => why.Contains($"'{MountOf(path).Point}'", StringComparison.Ordinal)));

        /// <summary>
        /// Whether <paramref name="path"/>, no hidden file, may be closed: in this user's own hidden directory, or on a mount
        /// nothing tells, at the end of a hidden place's path.
        /// </summary>
        private bool Closed(string path)
            => _own.Any(place => !place.Path.StartsWith("/mnt/", StringComparison.Ordinal) && Under(place.Path, path))
                || _hidden.Any(place => Untold(path, place) && Ends(place).Any(end => Under($"{MountOf(path).Point}/{end}", path)));

        private static IEnumerable<string> Ends(string place)
        {
            var names = place.Split('\\')[1..];

            return names.Select((_, from) => string.Join('/', names[from..]));
        }

        /// <summary>The files as the table's builder asks of them.</summary>
        private sealed class Outside(World world) : PassThroughFileSystem(new HarnessFactory().FileSystem)
        {
            private Node? Looked(string path, bool last) => Followed(path, world.At, last) is { } led ? world.At(led) : null;

            public override PathKind KindOf(string path) => Looked(path, last: false)?.Kind switch
            {
                Is.File => PathKind.File,
                Is.Directory => PathKind.Directory,
                Is.Link => PathKind.Link,
                _ => PathKind.None,
            };

            public override bool DirectoryExists(string path) => Looked(path, last: true)?.Kind == Is.Directory;

            public override bool FileExists(string path) => Looked(path, last: true)?.Kind == Is.File;

            public override string? SymbolicLinkTarget(string path) => Looked(path, last: false)?.Target;

            public override string ResolveLinks(string path) => Followed(path, world.At, last: true) ?? path;

            public override IEnumerable<string> EnumerateFiles(string path, bool recursive) => world.Named(path).Select(name => $"{path}/{name}").Where(entry => !DirectoryExists(entry));

            public override IEnumerable<string> EnumerateDirectories(string path) => world.Named(path).Select(name => $"{path}/{name}").Where(DirectoryExists);
        }

        /// <summary>The file tree a command line of bubblewrap lays, each option as the kernel takes it: the last mount that covers a path is what it opens.</summary>
        private sealed class Inside(World world)
        {
            private readonly List<Mount> _laid = [];

            public string? Lay(IReadOnlyList<string> line)
            {
                for (var at = 0; at < line.Count && line[at] != "--"; at++)
                {
                    var option = line[at];

                    switch (option)
                    {
                        case "--ro-bind" or "--ro-bind-try" or "--bind" or "--bind-try":
                            var (source, to) = (line[at + 1], line[at + 2]);
                            at += 2;

                            if (Followed(source, world.At, last: true) is not { } led)
                            {
                                if (option.EndsWith("-try", StringComparison.Ordinal))
                                {
                                    break;
                                }

                                return $"{option} {source}: no such source";
                            }

                            if (to != "/" && Unmade(to) is { } unmade)
                            {
                                return $"{option} {to}: {unmade}";
                            }

                            _laid.Add(new Mount(to, led, !option.StartsWith("--ro", StringComparison.Ordinal)));
                            break;
                        case "--tmpfs":
                            at++;

                            if (Unmade(line[at]) is { } none)
                            {
                                return $"{option} {line[at]}: {none}";
                            }

                            _laid.Add(new Mount(line[at], null, Written: true));
                            break;
                        case "--dir":
                            at++;

                            if (Unmade(line[at]) is { } not)
                            {
                                return $"{option} {line[at]}: {not}";
                            }

                            break;
                        case "--symlink":
                            var (target, link) = (line[at + 1], line[at + 2]);
                            at += 2;

                            if (_laid.Last(mount => Under(mount.Point, link)) is not { Source: null, Written: true } holder)
                            {
                                return $"{option} {link}: read-only";
                            }

                            holder.Made[link] = new Node(Is.Link, link, target);
                            break;
                        case "--remount-ro":
                            at++;
                            var index = _laid.FindLastIndex(mount => mount.Point == line[at]);
                            _laid[index] = _laid[index] with { Written = false };
                            break;
                        default:
                            break;
                    }
                }

                return null;
            }

            /// <summary>What stands at <paramref name="path"/> itself inside, no link before its last name.</summary>
            public Node? At(string path)
            {
                var mount = _laid.LastOrDefault(mount => Under(mount.Point, path));

                return mount is null ? null
                    : mount.Source is null ? (path == mount.Point ? new Node(Is.Directory, "empty:" + path) : mount.Made.GetValueOrDefault(path))
                    : world.At(mount.Point == mount.Source ? path : mount.Source + path[mount.Point.Length..]) is { } node ? node with { Written = mount.Written } : null;
            }

            /// <summary>Makes what a mount is laid over where nothing is there; why it cannot be, else null.</summary>
            private string? Unmade(string path)
            {
                if (Followed(path, At, last: true) is not null)
                {
                    return null;
                }

                var mount = _laid.Last(mount => Under(mount.Point, path));

                if (!mount.Written)
                {
                    return $"nothing is there, and '{mount.Point}' is read-only";
                }

                for (var above = path; above.Length > mount.Point.Length; above = above[..above.LastIndexOf('/')])
                {
                    mount.Made[above] = new Node(Is.Directory, "made:" + above);
                }

                return null;
            }

            private sealed record Mount(string Point, string? Source, bool Written)
            {
                public Dictionary<string, Node> Made { get; } = new(StringComparer.Ordinal);
            }
        }
    }
}
