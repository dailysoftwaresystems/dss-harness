using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The hidden places on the Windows machine's files searched by machine: small tables of mounts drawn at random - one inside
/// another, one nothing tells, a letter over a folder, links on both sides, two profiles - with places to hide - one that is not there, or a link that leads back to itself, and comes to be there once the command started among them - and trees to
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
        private static readonly string[] Folders = [@"C:\", @"C:\u", @"C:\u\.ssh", @"C:\u\.ssh\old", @"C:\u\app", @"C:\v", @"C:\work", @"C:\work\keys", @"C:\x", @"C:\2024", @"D:\", @"D:\.ssh", @"D:\u", @"D:\2024"];
        private static readonly string[] Files = [@"C:\u\.ssh\id", @"C:\u\.ssh\config", @"C:\u\.ssh\old\id", @"C:\u\app\key", @"C:\u\app\tool", @"C:\u\doc", @"C:\v\key", @"C:\v\doc", @"C:\work\keys\k", @"C:\work\src", @"C:\x\in", @"C:\2024\k", @"C:\key", @"D:\.ssh\id", @"D:\u\doc", @"D:\key", @"D:\doc", @"D:\2024\k", .. Enumerable.Range(0, 14).Select(at => $@"D:\n{at}")];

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

        /// <summary>This user's own that nothing is at as the work starts: in the home, or on a drive.</summary>
        private readonly List<string> _absent = [];

        /// <summary>The Windows machine's user's that nothing is at as the work starts, by every path of each.</summary>
        private readonly List<string> _usersAbsent = [];

        /// <summary>Whether this user's own must be held.</summary>
        private readonly bool _required;

        /// <summary>A path whose look fails once at each start; null for none.</summary>
        private readonly string? _failing;

        /// <summary>The path whose look fails next; null once it did.</summary>
        private string? _fails;

        /// <summary>Whether a place of this user's own came to be on a drive since the work started.</summary>
        private bool _came;

        private readonly Random _later;

        /// <summary>What the home's link leads to that nothing else hides; null for nothing.</summary>
        private string? _ledTo;

        /// <summary>How many arguments there is room for; null where nothing bounds them.</summary>
        private readonly int? _room;

        /// <summary>How many arguments the program's own leave; null where it has none.</summary>
        private readonly int? _left;

        /// <summary>Whether a folder's date says that something was made or removed in it.</summary>
        private readonly bool _dates;

        /// <summary>Whether what was made and removed is dated as what was there.</summary>
        private bool _dated = true;

        /// <summary>A folder of the Windows machine the work has no business in.</summary>
        private readonly string? _idle;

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

            if (Chance(3) && At("/mnt/d/2024") is not null)
            {
                _hidden.Add(@"D:\2024");
                _own.Add(new IsolatedPath("/mnt/d/2024", Directory: true));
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

                // Or a link that leads back to itself, until it is put right.
                if (Chance(2) && _windows.ContainsKey(RealOf(_gone[0])[..RealOf(_gone[0]).LastIndexOf('\\')]))
                {
                    var other = Chance(2) ? "/mnt/c/v/back" : _gone[0];

                    _windows[RealOf(_gone[0])] = new Node(Is.Link, RealOf(_gone[0]), other);

                    if (other != _gone[0])
                    {
                        _windows[RealOf(other)] = new Node(Is.Link, RealOf(other), _gone[0]);
                    }
                }
            }

            // A directory of more names than there is room for, as a folder of tens of thousands is to a command line.
            _room = Chance(2) ? random.Next(140) : null;

            // A drive that keeps links dates its folders.
            _dates = !Chance(2) || _windows.Values.Any(node => node.Kind == Is.Link);
            _left = _room is null && Chance(2) ? random.Next(200) : null;
            _idle = Chance(3) ? new[] { @"C:\u", @"C:\u\app", @"C:\x", @"C:\work" }[random.Next(4)] : null;

            // What time does to it is drawn after all that is there as the work starts.
            _required = Chance(2);
            _failing = Chance(4) ? new[] { "/mnt/c/u", "/mnt/c/u/app", "/mnt/c/work", "/mnt/c/v", "/mnt/c/x" }[random.Next(5)] : null;
            _later = new Random(seed + 1_000_000);

            if (Chance(2))
            {
                if (Chance(2))
                {
                    _linux[$"{Aws}"] = new Node(Is.Directory, "linux:" + Aws);
                    _linux[$"{Aws}/k"] = new Node(Is.File, $"linux:{Aws}/k");
                    _own.Add(new IsolatedPath(Aws, Directory: true));
                }
                else
                {
                    _absent.Add(Aws);
                }

                _hidden.Add($"linux:{Aws}/k");
            }

            if (Chance(2))
            {
                var later = new[] { "/mnt/c/late", "/mnt/c/work/late", "/mnt/c/WORK/late", "/mnt/d/late", "/mnt/d/u/late" }.Where(path => _mounts.Any(mount => Under(mount.Point, path))).ToArray();

                _absent.Add(later[random.Next(later.Length)]);
                _hidden.Add(RealOf(_absent[^1]));
            }

            if (Chance(2))
            {
                _hidden.Add(@"C:\v\late");
                _usersAbsent.AddRange(Table.PathsOf(@"C:\v\late"));
            }

            // One of the home below a directory that may be a link by the next command, there as the work starts or not.
            _turn = (Turn)random.Next(10);

            if (_turn == Turn.TheWay || Chance(4))
            {
                _linux[Way] = new Node(Is.Directory, "linux:" + Way);
                _hidden.Add($"linux:{Way}/gh/k");

                if (Chance(3))
                {
                    _absent.Add($"{Way}/gh");
                }
                else
                {
                    _linux[$"{Way}/gh"] = new Node(Is.Directory, $"linux:{Way}/gh");
                    _linux[$"{Way}/gh/k"] = new Node(Is.File, $"linux:{Way}/gh/k");
                    _own.Add(new IsolatedPath($"{Way}/gh", Directory: true));
                }
            }

            if (_turn == Turn.ComesUnseen && _mounts.Any(mount => mount.Point == "/tmp/win"))
            {
                _absent.Add("/tmp/win/late");
                _hidden.Add(RealOf("/tmp/win/late"));
            }
        }

        private const string Way = "/home/me/.config";

        /// <summary>What turns into a link once between two commands, beside what comes and goes.</summary>
        private enum Turn
        {
            Nothing,

            /// <summary>One of the Windows machine's user's, moved elsewhere on its drive.</summary>
            TheUsers,

            /// <summary>A directory on the way of one of the Windows machine's user's.</summary>
            TheUsersWay,

            /// <summary>A directory on the way of one of the home's.</summary>
            TheWay,

            /// <summary>The home's own is made a link to one of the Windows machine's user's.</summary>
            OwnToTheUsers,

            /// <summary>Nothing, one coming to be on a mount the work does not see.</summary>
            ComesUnseen,

            /// <summary>A directory on the way of one of the home's, that leads back to itself.</summary>
            Round,

            /// <summary>One of the Windows machine's user's, that leads back to itself.</summary>
            TheUsersRound,

            /// <summary>Nothing, a drive of that machine, or a folder of it, mounted at a point more.</summary>
            AMountMore,
        }

        private readonly Turn _turn;

        private bool _turned;

        /// <summary>What turned, as a fault says it.</summary>
        private string Turned => _turned && _turn != Turn.Nothing ? $", {_turn}" : string.Empty;

        /// <summary>What turns into a link, once.</summary>
        private void Turns()
        {
            if (_turned)
            {
                return;
            }

            _turned = true;

            void Moved(string from, string to, params string[] files)
            {
                foreach (var name in _windows.Keys.Where(name => UnderWindows(from, name)).ToList())
                {
                    _windows.Remove(name);
                }

                _windows[to] = new Node(Is.Directory, to);
                _windows[from] = new Node(Is.Link, from, $"/mnt/c/{to[3..].Replace('\\', '/')}");

                foreach (var file in files)
                {
                    _windows[$@"{to}\{file}"] = new Node(Is.File, $@"{to}\{file}");
                    _hidden.Add($@"{to}\{file}");
                }
            }

            switch (_turn)
            {
                case Turn.TheUsers when _hidden.Contains(@"C:\u\.ssh") && !_mounts.Any(mount => UnderWindows(@"C:\u\.ssh", mount.Folder)):
                    Moved(@"C:\u\.ssh", @"C:\work\moved", "id");
                    _hidden.Add(@"C:\work\moved");
                    break;
                case Turn.TheUsersWay when _hidden.Contains(@"C:\u\app\key") && !_mounts.Any(mount => UnderWindows(@"C:\u\app", mount.Folder)) && !_linked.Any(path => RealOf(path) == @"C:\u\app"):
                    Moved(@"C:\u\app", @"C:\work\moved", "key");
                    break;
                case Turn.TheWay:
                    foreach (var name in _linux.Keys.Where(name => Under(Way, name)).ToList())
                    {
                        _linux.Remove(name);
                    }

                    var to = _mounts.Any(mount => mount.Point == "/mnt/d") ? "/mnt/d/u" : "/mnt/c/work";
                    var real = RealOf(to);
                    _linux[Way] = new Node(Is.Link, "linux:" + Way, to);
                    _windows[$@"{real}\gh"] = new Node(Is.Directory, $@"{real}\gh");
                    _windows[$@"{real}\gh\k"] = new Node(Is.File, $@"{real}\gh\k");
                    _hidden.Add($@"{real}\gh");
                    _must.Add($@"{real}\gh");
                    _came = true;
                    break;
                case Turn.OwnToTheUsers when _hidden.Contains(@"C:\u\.ssh") && _ledTo is null && _windows.GetValueOrDefault(@"C:\u\.ssh")?.Kind == Is.Directory:
                    _linux.Remove($"{Aws}/k");
                    _linux[Aws] = new Node(Is.Link, "linux:" + Aws, "/mnt/c/u/.ssh");

                    if (_absent.Contains(Aws) || _own.Any(place => place.Path == Aws))
                    {
                        _must.Add(@"C:\u\.ssh");
                        _came = true;
                    }

                    break;
                case Turn.TheUsersRound when _users.Contains("/mnt/c/u/.ssh") && !_mounts.Any(mount => UnderWindows(@"C:\u\.ssh", mount.Folder)):
                    foreach (var name in _windows.Keys.Where(name => UnderWindows(@"C:\u\.ssh", name)).ToList())
                    {
                        _windows.Remove(name);
                    }

                    _windows[@"C:\u\.ssh"] = new Node(Is.Link, @"C:\u\.ssh", "/mnt/c/u/.ssh");
                    break;
                case Turn.AMountMore:
                    var more = _later.Next(2) == 0 ? @"C:\" : @"C:\u";
                    _mounts.Add(("/mnt/z", more, more));
                    _linux["/mnt/z"] = new Node(Is.Directory, "linux:/mnt/z");
                    _came = true;
                    break;
                case Turn.Round when _linux.ContainsKey(Way):
                    foreach (var name in _linux.Keys.Where(name => Under(Way, name)).ToList())
                    {
                        _linux.Remove(name);
                    }

                    _linux[Way] = new Node(Is.Link, "linux:" + Way, Way);
                    break;
                default:
                    _turned = _turn is Turn.Nothing or Turn.ComesUnseen;
                    break;
            }
        }

        /// <summary>What is hidden for this user's own sake since the work started, on a drive that finds a name in any case.</summary>
        private readonly HashSet<string> _must = new(StringComparer.OrdinalIgnoreCase);

        private const string Aws = "/home/me/.aws";

        /// <summary>
        /// What happens between two commands of the work: a place that was not there comes to be, in the home as a directory or as
        /// a link onto a drive; one that was goes; one of the home, or on a drive, turns into a link that leads elsewhere.
        /// </summary>
        private void Passes()
        {
            bool Chance(int of) => _later.Next(of) == 0;

            foreach (var path in _absent.Concat(_own.Where(place => place.Path == Aws).Select(place => place.Path)).Concat(_usersAbsent.Take(1)).Distinct().Where(_ => !Chance(3)).ToList())
            {
                if (path == Aws && _turned && _turn == Turn.OwnToTheUsers)
                {
                    continue;
                }

                if (path == Aws)
                {
                    _linux.Remove(Aws);
                    _linux.Remove($"{Aws}/k");

                    if (_ledTo is { } before)
                    {
                        _hidden.Remove(before);
                        _ledTo = null;
                    }

                    if (Chance(4))
                    {
                        continue;
                    }

                    if (Chance(2))
                    {
                        var led = new[] { "/mnt/c/x", "/mnt/c/work/keys", "/mnt/c/u/.ssh", "/mnt/c/2024", "/mnt/c/none", "/mnt/d/2024", "/mnt/d/u", Aws }.Where(to => to == Aws || _mounts.Any(mount => Under(mount.Point, to))).ToArray() is var all ? all[_later.Next(all.Length)] : Aws;

                        _linux[Aws] = new Node(Is.Link, "linux:" + Aws, led);

                        if (led != Aws)
                        {
                            _ledTo = _hidden.Add(RealOf(led)) ? RealOf(led) : null;
                            _came = true;
                        }
                    }
                    else
                    {
                        _linux[Aws] = new Node(Is.Directory, "linux:" + Aws);
                        _linux[$"{Aws}/k"] = new Node(Is.File, $"linux:{Aws}/k");
                    }

                    continue;
                }

                if (Under(Way, path))
                {
                    if (_linux.GetValueOrDefault(Way)?.Kind == Is.Directory && !_linux.ContainsKey(path))
                    {
                        _linux[path] = new Node(Is.Directory, "linux:" + path);
                        _linux[$"{path}/k"] = new Node(Is.File, $"linux:{path}/k");
                    }

                    continue;
                }

                var real = RealOf(path);

                if (_windows.ContainsKey(real))
                {
                    _windows.Remove(real);
                    _windows.Remove($@"{real}\k");
                }
                else if (_windows.ContainsKey(real[..real.LastIndexOf('\\')]) || real.LastIndexOf('\\') == 2)
                {
                    _windows[real] = new Node(Is.Directory, real);
                    _windows[$@"{real}\k"] = new Node(Is.File, $@"{real}\k");
                    _came |= !_usersAbsent.Contains(path);
                }
            }

            // This user's own on a drive, of no letters, that turns into a link to what is hidden then.
            if (_own.Any(place => place.Path == "/mnt/c/2024") && Chance(3) && _windows[@"C:\2024"].Kind == Is.Directory)
            {
                _windows.Remove(@"C:\2024\k");
                _windows[@"C:\2024"] = new Node(Is.Link, @"C:\2024", "/mnt/c/work/keys");
                _hidden.Add(@"C:\work\keys");
                _came = true;
            }

            // A place of the home that was there goes, or is there again.
            if (_own.Any(place => place.Path == "/home/me/.kube") && !_mounts.Any(mount => Under("/home/me/.kube", mount.Point)) && Chance(3))
            {
                if (!_linux.Remove("/home/me/.kube"))
                {
                    _linux["/home/me/.kube"] = new Node(Is.Directory, "linux:/home/me/.kube");
                    _linux["/home/me/.kube/config"] = new Node(Is.File, "linux:/home/me/.kube/config");
                }
                else
                {
                    _linux.Remove("/home/me/.kube/config");
                }
            }
        }

        /// <summary>Whether <paramref name="path"/> is in a directory said to be empty.</summary>
        private static bool Emptied(HollowedMounts made, string path) => made.Emptied.Concat(made.Closed).Any(directory => Under(directory.ToUpperInvariant(), path.ToUpperInvariant()));

        /// <summary>The place of the Windows machine <paramref name="path"/> is, whether or not anything is there.</summary>
        private string RealOf(string path) => MountOf(path) is ({ } point, var folder, _) ? (folder.TrimEnd('\\') + path[point.Length..].Replace('/', '\\')).TrimEnd('\\') : path;

        /// <summary>Puts a key at each place that was not there, once the command line is laid.</summary>
        private void ComesToBe()
        {
            foreach (var real in _gone.Select(RealOf))
            {
                _windows[real] = new Node(Is.Directory, real);

                for (var above = real[..real.LastIndexOf('\\')]; above.Length > 2 && !_windows.ContainsKey(above); above = above[..above.LastIndexOf('\\')])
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

        /// <summary>What is wrong of two starts one after the other, which keep what the first listed; between them something is made and something is removed, on a drive whose folders say so by their date or on one whose do not.</summary>
        public IEnumerable<(string Kind, string What)> Faults()
        {
            var listings = new WindowsListings(new Outside(this));

            foreach (var (kind, what) in FaultsOf(listings, commands: 1))
            {
                yield return (kind, what);
            }

            _windows[@"C:\made"] = new Node(Is.File, @"C:\made");
            _windows[@"C:\u\made"] = new Node(Is.Directory, @"C:\u\made");
            _windows[@"C:\u\made\in"] = new Node(Is.File, @"C:\u\made\in");
            _windows.Remove(@"C:\u\doc");
            _dated = !_dates;

            foreach (var (kind, what) in FaultsOf(listings, commands: 3))
            {
                yield return ($"{kind}, at the second start", what);
            }
        }

        private IEnumerable<(string Kind, string What)> FaultsOf(WindowsListings listings, int commands)
        {
            var files = new Outside(this);
            var table = Table;
            var told = new WindowsHostTold("windows", null, null) { Letters = _lettersTold ? _letters : null, LettersWhy = _lettersTold ? null : "no letters" };
            string? OnWindows(WindowsMountTable mounts, string path) => mounts.PlaceOf(path) is not { } there ? null
                : told.Letters is { } letters ? SpeltPath.FromWhatItsLetterStandsFor(there, letters) ?? there
                : throw new DirectoryNotFoundException(told.LettersWhy);
            HollowedMounts Of(IReadOnlyList<string> places, string? late, WindowsMountTable? now = null, WindowsListings? listed = null, HollowedOnce? once = null)
                => HollowedMounts.Of(files, listed ?? listings, now ?? table, places, path => OnWindows(now ?? table, path), _written, _written, point => Under("/tmp", point),
                    new HollowedBounds("bubblewrap", _room, _own.Select(place => place.Path).Concat(_absent).Contains, directory => string.Equals(RealOf(directory), _idle, StringComparison.OrdinalIgnoreCase)), late, once: once);

            _fails = _failing;

            // As the isolation finds them: what is there now, what is not, and what it answers for from here on.
            var there = _own.Where(place => files.DirectoryExists(place.Path) || files.FileExists(place.Path)).ToList();
            var made = Of([.. there.Select(place => place.Path).Concat(_absent).Where(path => table.OnWindows(path) is not null), .. _gone, .. _users], late: null);

            _fails = null;
            var says = string.Join(", ", _mounts.Select(mount => $"{mount.Point}={mount.Spelt}[{mount.Folder}]")) + $"; own {string.Join(' ', _own.Select(place => place.Path))}; users {string.Join(' ', _users)}; gone {string.Join(' ', _gone)}; written {string.Join(' ', _written)}; letters {_lettersTold}; room {_room}; idle {_idle}";

            // Such work is refused, as a link that cannot be held is.
            if (made.Openings.Any(opening => (opening.Why ?? opening.Covered) is not null && _linked.Contains(opening.Place)))
            {
                yield break;
            }

            var profile = new IsolationProfile(
                [.. there.Concat(made.Openings.Where(opening => opening is { Why: null, Ruled: true }).Select(opening => new IsolatedPath(opening.Path, files.DirectoryExists(opening.Path)))).DistinctBy(place => place.Path)],
                [.. _written.Select(tree => new IsolatedWrite(tree, Directory: true, Writable: true))])
            {
                Hollowed = made.Mounts,
                Reads = _written,
                Temp = "/home/me/t",
                Shorter = Shorter(made),
                Watched = [.. _own.Select(place => place.Path).Concat(_absent).Concat(_users).Concat((_usersAbsent.Count == 0 ? [] : Of(_usersAbsent, "late").Openings).Concat(made.Openings.Where(opening => !opening.Ruled)).Select(opening => opening.Path)).Distinct().Except(there.Select(place => place.Path)).Select(path => new IsolatedPath(path, Directory: true))],
                Own = _own.Select(place => place.Path).Concat(_absent).ToHashSet(StringComparer.Ordinal),
                Required = _required,
            };
            var bubblewrap = new Bubblewrap("bwrap", "0.8.0", []);
            var first = made;
            var found = profile.Hidden.Select(place => place.Path).ToHashSet(StringComparer.Ordinal);
            IReadOnlyList<HiddenPlace> credentials = _users.Contains("/mnt/c/u/.ssh") ? [.. Table.PathsOf(@"C:\u\.ssh").Select(path => new HiddenPlace(path, Directory: true) { Readable = [$"{path}/config"] })] : [];
            profile = profile with { Reopened = [.. credentials.Where(credential => files.DirectoryExists(credential.Path)).SelectMany(credential => credential.Readable)] };

            profile = profile with
            {
                Standing = new HiddenStanding(
                    files,
                    bubblewrap,
                    found,
                    profile.Own,
                    made.Openings,
                    _written,
                    () =>
                    {
                        var (now, listed, once) = (Table, listings.ForOneCommand(), new HollowedOnce());

                        return new WindowsNow(now.Mounts.SequenceEqual(table.Mounts), path => now.OnWindows(path) is null ? null : Of([path], "it came to be there once the work had begun", now, listed, once));
                    },
                    credentials,
                    place => table.OnWindows(place.Path) is not null && Path.GetFileName(place.Path).Any(char.IsLetter)).OnACommand,
            };

            // A program of so many arguments of its own that what is made anew may not fit beside them.
            IReadOnlyList<string> own = _left is { } left ? [.. Enumerable.Repeat("a", 9000 - left - bubblewrap.Command(profile with { Hollowed = [] }, "program", []).Arguments.Count)] : [];

            HollowedShorter? ShorterOf(HollowedMounts from, int over)
            {
                var less = from.Within!(from.Taken - over);

                // Nothing is given up of the places a link may lead to, as no isolation is then given.
                if (less.Openings.Any(opening => (opening.Why ?? opening.Covered) is not null && _linked.Contains(opening.Place)))
                {
                    return null;
                }

                made = less;

                return new HollowedShorter(less.Mounts, [], Shorter(less));
            }

            Func<int, HollowedShorter?>? Shorter(HollowedMounts from) => from.Within is null ? null : over => ShorterOf(from, over);

            foreach (var needless in Needless(first, _room))
            {
                yield return (needless.Elsewhere ? "a place is given up needlessly, for a folder on another drive" : "a place is given up needlessly", $"{needless.What}; {says}");
            }

            // The first command, and those after it of the same work, the world gone on between them.
            for (var command = 0; command < commands; command++)
            {
                var when = command == 0 ? string.Empty : ", at a later command";

                if (command > 0)
                {
                    Passes();
                    Turns();
                    when += Turned;
                }

                made = first;

                IReadOnlyList<string> line;
                var said = new List<string>();
                string? refused = null;
                string? raised = null;

                try
                {
                    line = new ProcessIsolation(bubblewrap, profile) { Says = said.Add }.Command("program", own).Arguments;
                }
                catch (ProgramStartException ex)
                {
                    (line, refused) = ([], ex.Message);
                }
                catch (Exception ex) when (ex is ArgumentException or IOException)
                {
                    (line, refused) = ([], null);
                    raised = $"{ex.GetType().Name}: {ex.Message}";
                }

                if (raised is not null)
                {
                    yield return ($"raises{when}", $"{raised}; {says}");
                    yield break;
                }

                if (refused is not null)
                {
                    // Work with a place a link may lead to that cannot be held, or, where they must be, one of this user's own
                    // that came to be where only its own spelling can be; or a program whose own arguments leave no room for one more rule.
                    if (_linked.Count == 0 && !(_required && _came) && !(command > 0 && refused.Contains("arguments of its own", StringComparison.Ordinal)))
                    {
                        yield return ($"does not start{when}", $"{refused}; {says}");
                    }

                    yield break;
                }

                var inside = new Inside(this);

                if (inside.Lay(line) is { } failed)
                {
                    yield return ($"does not start{when}", $"{failed}; {says}");
                    yield break;
                }

                if (_turned && _turn == Turn.TheUsersRound && !said.Any(line => line.StartsWith("the links at '/mnt/c/u/.ssh'", StringComparison.Ordinal)))
                {
                    yield return ($"links that lead round are not said{when}", $"{says}; said {string.Join(" | ", said)}");
                }

                if (command == 0)
                {
                    ComesToBe();
                }

                foreach (var (kind, what) in Seen(inside, made, said))
                {
                    yield return (kind + when, $"{what}; {says}; said {string.Join(" | ", said)}");
                }
            }
        }

        /// <summary>What is wrong of what every path opens inside.</summary>
        private IEnumerable<(string Kind, string What)> Seen(Inside inside, HollowedMounts made, IReadOnlyList<string> said)
        {
            foreach (var path in Paths("/").ToList())
            {
                foreach (var asked in new[] { path, Upper(path) }.Distinct(StringComparer.Ordinal))
                {
                    var outside = Followed(asked, At, last: true) is { } led ? At(led) : null;
                    var at = Followed(asked, inside.At, last: true);
                    var seen = at is null ? null : inside.At(at);

                    // What an empty file lies over is read empty.
                    seen = seen?.Real == "linux:/dev/null" && asked != "/dev/null" ? null : seen;

                    if (outside is null || outside.Kind != Is.File)
                    {
                        continue;
                    }

                    // What is read again in a hidden directory: in another case, or by another way, or where that directory is itself
                    // in a hidden place, either may be.
                    if (outside.Real == @"C:\u\.ssh\config" && _users.Contains("/mnt/c/u/.ssh"))
                    {
                        if (seen is null && asked == "/mnt/c/u/.ssh/config" && !Emptied(made, asked) && !_own.Any(place => Under(place.Path, asked)))
                        {
                            yield return ("what is read again is closed", $"{asked}");
                        }

                        continue;
                    }

                    var hidden = _hidden.FirstOrDefault(place => UnderWindows(place, outside.Real));
                    var needed = _written.Any(tree => Under(tree, asked));

                    if (seen is not null && _required && _must.Any(place => UnderWindows(place, outside.Real)) && !Untold(at!, outside.Real))
                    {
                        yield return ("a place that must be held is open", $"{asked} opens {seen.Real}");
                    }
                    else if (seen is not null && hidden is not null && !Said(made, at!, hidden) && !SaidNow(said, at!, hidden))
                    {
                        yield return (Untold(at!, hidden) ? "a hidden place is open, unsaid, by a mount nothing tells" : "a hidden place is open, unsaid", $"{asked} opens {seen.Real}");
                    }
                    else if (seen is not null && Under("/tmp", at!) && !needed)
                    {
                        yield return ("a mount under the child's own temporary directory is seen", $"{asked}");
                    }
                    else if (hidden is null && needed && seen is not { Written: true })
                    {
                        yield return ("what the work needs is closed, or read alone", $"{asked} is {seen}");
                    }
                    else if (hidden is null && seen is null && asked == path && !Under("/tmp", path) && !Closed(path) && !Emptied(made, path))
                    {
                        yield return ("a file no rule hides is closed", $"{asked} is {outside.Real}");
                    }
                }
            }
        }

        /// <summary>
        /// Whether the command said that <paramref name="path"/> opens <paramref name="hidden"/>: that no rule is at a place it is
        /// in, or that another spelling than the one named reads it.
        /// </summary>
        private bool SaidNow(IReadOnlyList<string> said, string path, string hidden)
            => said.Any(line => line.Split('\'') is { Length: > 1 } parts
                && (line.StartsWith("the agents' work can read '", StringComparison.Ordinal)
                    ? Under(parts[2].ToUpperInvariant(), path.ToUpperInvariant())
                    : parts.Where((_, at) => at > 1).Any(named => named.StartsWith('/') && !Under(named, path) && Under(named.ToUpperInvariant(), path.ToUpperInvariant()))
                        || (Untold(path, hidden) && line.Contains($"'{MountOf(path).Point}'", StringComparison.Ordinal))));

        /// <summary>
        /// Each folder that is not laid name by name for its many names, though beside what is there is room for them: three
        /// arguments a name, four for a mount and at most four for each place's rule.
        /// </summary>
        private IEnumerable<(bool Elsewhere, string What)> Needless(HollowedMounts made, int? within)
        {
            if (within is not { } room)
            {
                yield break;
            }

            var used = made.Mounts.Sum(mount => 4 + (3 * mount.Entries.Count)) + (4 * made.Openings.Count);

            foreach (var opening in made.Openings.Where(opening => (opening.Why ?? opening.Covered)?.Contains(" names", StringComparison.Ordinal) == true))
            {
                var folder = (opening.Why ?? opening.Covered)!.Split('\'')[1];
                var names = Named(folder).Count();

                if (used + 4 + (3 * names) <= room)
                {
                    var own = made.Openings.Any(other => (other.Why ?? other.Covered) is not null && _own.Any(place => place.Path == other.Path) && MountOf(other.Path).Point != MountOf(opening.Path).Point);

                    yield return (own, $"{opening.Path}, though '{folder}' holds {names} names and {used} of {room} are taken");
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
        /// it is on a mount nothing tells, which is the place or in it, where the end of no path could name it. One that a rule of
        /// its own could lie on is hidden at its own spelling, whatever keeps its mount from being made anew.
        /// </summary>
        private bool Said(HollowedMounts made, string path, string hidden)
            => made.Openings.Any(opening => opening.Why is not null && (Untold(opening.Path, hidden) || !Lies(opening.Path)) && Under(opening.Path.ToUpperInvariant(), path.ToUpperInvariant()))
                || made.Openings.Any(opening => opening.Covered is not null && !Under(opening.Path, path) && Under(opening.Path.ToUpperInvariant(), path.ToUpperInvariant()))
                || (Untold(path, hidden) && (UnderWindows(hidden, MountOf(path).Folder.TrimEnd('\\')) || _gone.Any(gone => RealOf(gone) == hidden)) && made.Untold.Any(why => why.Contains($"'{MountOf(path).Point}'", StringComparison.Ordinal)));

        /// <summary>Whether a rule can lie at <paramref name="path"/>: it stood as the work began, no link is there or on its way, and nothing the work needs is in it.</summary>
        private bool Lies(string path)
            => Followed(path, At, last: true) == path && At(path) is { Kind: Is.File or Is.Directory } && !_gone.Any(gone => RealOf(gone).Equals(RealOf(path), StringComparison.OrdinalIgnoreCase)) && !_written.Any(tree => Under(path, tree));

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

            public override PathKind KindOf(string path) => Fails(path) ? throw new IOException("the look failed") : Looked(path, last: false)?.Kind switch
            {
                Is.File => PathKind.File,
                Is.Directory => PathKind.Directory,
                Is.Link => PathKind.Link,
                _ => PathKind.None,
            };

            /// <summary>Whether the look at it fails, this once.</summary>
            private bool Fails(string path)
            {
                if (path != world._fails)
                {
                    return false;
                }

                world._fails = null;

                return true;
            }

            public override bool DirectoryExists(string path) => Looked(path, last: true)?.Kind == Is.Directory;

            public override bool FileExists(string path) => Looked(path, last: true)?.Kind == Is.File;

            public override DateTime DirectoryLastWriteTimeUtc(string path) => DateTime.UnixEpoch.AddDays(world._dated ? 0 : 1);

            public override string? SymbolicLinkTarget(string path) => Looked(path, last: false)?.Target;

            public override string ResolveLinks(string path)
                => Looked(path, last: false) is { Kind: Is.Link, Target: { } led } && led == path ? throw new LinkCycleException(path, path)
                    : Followed(path, world.At, last: true) ?? (Looked(path, last: false)?.Target ?? path);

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
                        case "--dir" when line[at + 1] == Bubblewrap.OwnRuntime:
                            // Made in the device directory bubblewrap lays for the child, whose own names no world here tells.
                            at++;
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
