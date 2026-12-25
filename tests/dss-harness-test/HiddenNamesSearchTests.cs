using System.Text.RegularExpressions;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The hidden places of a home searched by machine under macOS's sandbox, whose rules hold names whether or not anything is there:
/// small homes drawn at random - places declared as files or as directories, there or not, links at a place and on its way, links
/// that lead round, a link that cannot be followed, a directory that may not be looked at, a link to what holds the work's own tree - which change between two commands of the same work, each command held to a plain model of the places the
/// policy denies. Half of them are asked of a mechanism that starts nothing with a rule in a directory that is not there, or at links
/// that lead round, as Windows' container does. The model shares nothing with <see cref="HiddenStanding"/>.
/// </summary>
public sealed partial class HiddenNamesSearchTests
{
    /// <summary>
    /// Every command starts, whatever the links do; nothing below a hidden place's name, or where it leads by then, is read; and
    /// nothing else is closed.
    /// </summary>
    [Fact]
    public void NoChangeOfAHome_OpensAHiddenPlace_NorStopsACommand()
    {
        var found = new SortedDictionary<string, (int Count, string First)>(StringComparer.Ordinal);

        for (var seed = 1; seed <= 6000; seed++)
        {
            foreach (var (kind, what) in new Home(seed).Faults().DistinctBy(fault => fault.Kind))
            {
                found[kind] = found.TryGetValue(kind, out var before) ? (before.Count + 1, before.First) : (1, $"seed {seed}: {what}");
            }
        }

        Assert.True(found.Count == 0, string.Join("\n", found.Select(fault => $"{fault.Key} ({fault.Value.Count}): {fault.Value.First}")));
    }

    [GeneratedRegex("""\(deny file-read\* file-write\* \((?<how>subpath|literal) \(param "(?<name>HIDDEN_\d+)"\)\)\)""")]
    private static partial Regex Denied { get; }

    [GeneratedRegex("""\(allow file-read\* \(subpath \(param "(?<name>REOPENED_\d+)"\)\)\)""")]
    private static partial Regex Allowed { get; }

    /// <summary>A home: each path a file, a directory, or a link and where it leads.</summary>
    private sealed class Home
    {
        private const string File = "file";
        private const string Directory = "directory";

        private const string Tree = "/h/work/repo";
        private const string Aws = "/h/.aws";

        private static readonly string[] Places = ["/h/keys", "/h/.config/gh", "/h/.aws"];

        private readonly Dictionary<string, string> _at = new(StringComparer.Ordinal) { ["/h"] = Directory, ["/h/doc"] = File, ["/h/other"] = Directory, ["/h/other/x"] = File, ["/h/other/gh"] = File, ["/h/more"] = Directory, ["/h/more/gh"] = Directory, ["/h/more/gh/id"] = File, ["/h/other/config"] = File, ["/h/more/config"] = File, ["/h/work"] = Directory, [Tree] = Directory, [$"{Tree}/file"] = File };
        private readonly Random _random;
        private readonly List<IsolatedPath> _declared = [];
        private readonly List<string> _steps = [];

        /// <summary>A directory no name of which, nor its own, may be looked at; null for none.</summary>
        private string? _unlooked;

        /// <summary>A link that cannot be followed; null for none.</summary>
        private string? _unfollowed;

        public Home(int seed)
        {
            _random = new Random(seed);

            foreach (var place in Places.Where(_ => !Chance(4)))
            {
                _declared.Add(new IsolatedPath(place, Directory: Chance(2)));
            }

            foreach (var place in Places)
            {
                Changes(place);
            }
        }

        private bool Chance(int of) => _random.Next(of) == 0;

        /// <summary>Makes something else of a place, or of the directory it is in.</summary>
        private void Changes(string place)
        {
            var at = place == "/h/.config/gh" && Chance(2) ? "/h/.config" : place;
            var above = at[..at.LastIndexOf('/')];

            foreach (var path in _at.Keys.Where(path => path == at || path.StartsWith(at + "/", StringComparison.Ordinal)).ToList())
            {
                _at.Remove(path);
            }

            if (above != "/h" && _at.GetValueOrDefault(above) != Directory)
            {
                if (_at.ContainsKey(above))
                {
                    return;
                }

                _at[above] = Directory;
            }

            var what = _random.Next(5);

            switch (what)
            {
                case 0:
                    break;
                case 1:
                    _at[at] = File;
                    break;
                case 2:
                    _at[at] = Directory;
                    _at[$"{at}/id"] = File;
                    _at[$"{at}/config"] = File;

                    if (at == "/h/.config")
                    {
                        _at[$"{at}/gh"] = Directory;
                        _at[$"{at}/gh/id"] = File;
                    }

                    break;
                case 3:
                    _at[at] = "->" + new[] { "/h/other", "/h/more", "/h/none", "/h/none/deep", "/h/doc", "/h/work" }[_random.Next(6)];
                    break;
                default:
                    _at[at] = "->" + at;
                    break;
            }

            _steps.Add($"{at} {_at.GetValueOrDefault(at) ?? "none"}");
        }

        /// <summary>Where <paramref name="path"/> leads: its last names kept where nothing is there; raised where it leads round.</summary>
        private string Real(string path)
        {
            var left = new Stack<string>(path.Split('/', StringSplitOptions.RemoveEmptyEntries).Reverse());
            var now = string.Empty;
            var steps = 0;

            while (left.TryPop(out var name))
            {
                var next = $"{now}/{name}";

                if (_at.GetValueOrDefault(next) is not { } what || !what.StartsWith("->", StringComparison.Ordinal))
                {
                    now = next;
                    continue;
                }

                if (next == _unfollowed)
                {
                    throw new IOException($"'{next}' cannot be followed");
                }

                if (++steps > 20)
                {
                    throw new LinkCycleException(path, next);
                }

                now = string.Empty;

                foreach (var one in what[2..].Split('/', StringSplitOptions.RemoveEmptyEntries).Reverse())
                {
                    left.Push(one);
                }
            }

            return now;
        }

        private string? RealOrNone(string path)
        {
            try
            {
                return Real(path);
            }
            catch (IOException)
            {
                return null;
            }
        }

        public IEnumerable<(string Kind, string What)> Faults()
        {
            var files = new Files(this);
            IIsolationMechanism sandbox = new SandboxExec("15.3", Real);
            sandbox = Chance(2) ? sandbox : new StartsNothing(sandbox, place => RealOrNone(place) is { } real && _at.GetValueOrDefault(real[..real.LastIndexOf('/')]) == Directory);
            var there = _declared.Where(place => RealOrNone(place.Path) is { } real && _at.ContainsKey(real)).ToList();
            var hidden = there.Select(place => new IsolatedPath(Real(place.Path), _at[Real(place.Path)] == Directory)).DistinctBy(place => place.Path).ToList();
            var found = hidden.Select(place => place.Path).ToHashSet(StringComparer.Ordinal);
            var own = found.Concat(_declared.Select(place => place.Path)).ToHashSet(StringComparer.Ordinal);
            bool HoldsTheTree(string? real) => real is not null && (Tree == real || Tree.StartsWith(real + "/", StringComparison.Ordinal));

            // Such work is refused as it starts.
            if (hidden.Any(place => HoldsTheTree(place.Path)))
            {
                yield break;
            }

            var required = Chance(2);
            IReadOnlyList<HiddenPlace> credentials = _declared.Any(place => place.Path == Aws) ? [new HiddenPlace(Aws, Directory: true) { Readable = [$"{Aws}/config"] }] : [];
            var profile = new IsolationProfile(hidden, [new IsolatedWrite(Tree, Directory: true, Writable: true)])
            {
                Watched = [.. _declared.Where(place => !found.Contains(place.Path))],
                Own = own,
                Reopened = [.. credentials.Select(credential => RealOrNone(credential.Path)).OfType<string>().Where(real => _at.GetValueOrDefault(real) == Directory).Select(real => $"{real}/config")],
                Required = required,
                Standing = new HiddenStanding(files, sandbox, found, own, [], [Tree], () => WindowsNow.None, credentials, _ => true).OnACommand,
            };

            for (var command = 0; command < 3; command++)
            {
                if (command > 0)
                {
                    Changes(Places[_random.Next(Places.Length)]);
                }

                _unlooked = Chance(4) ? new[] { "/h/.config", "/h/keys" }.FirstOrDefault(path => _at.GetValueOrDefault(path) == Directory) : null;

                _unfollowed = Chance(5) ? Places.FirstOrDefault(path => (_unlooked is null || !path.StartsWith(_unlooked, StringComparison.Ordinal)) && _at.GetValueOrDefault(path)?.StartsWith("->", StringComparison.Ordinal) == true) : null;

                var says = $"required {required}; unlooked {_unlooked}; unfollowed {_unfollowed}; declared {string.Join(' ', _declared.Select(place => place.Path + (place.Directory ? "/" : string.Empty)))}; {string.Join(", ", _steps)}; command {command + 1}";
                IReadOnlyList<string> line;
                string? raised = null;
                var said = new List<string>();
                var holding = _declared.Where(place => HoldsTheTree(RealOrNone(place.Path))).ToList();

                try
                {
                    line = new ProcessIsolation(sandbox, profile) { Says = said.Add }.Command("program", []).Arguments;
                }
                catch (ProgramStartException ex) when (required && holding.Any(place => ex.Message.Contains($"'{place.Path}'", StringComparison.Ordinal)))
                {
                    (line, raised) = ([], string.Empty);
                }
                catch (Exception ex) when (ex is IOException or ProgramStartException or ArgumentException)
                {
                    (line, raised) = ([], $"{ex.GetType().Name} {ex.Message}");
                }

                // Refused, as it must be.
                if (raised == string.Empty)
                {
                    yield break;
                }

                if (raised is not null)
                {
                    yield return ("a command does not start", $"{raised}; {says}");
                    yield break;
                }

                var given = line.Where(argument => argument.StartsWith("-D", StringComparison.Ordinal)).Select(argument => argument[2..].Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
                var denied = Denied.Matches(line[1]).Select(rule => (Below: rule.Groups["how"].Value == "subpath", Place: given[rule.Groups["name"].Value])).ToList();
                bool Closed(string real) => denied.Any(rule => real == rule.Place || (rule.Below && real.StartsWith(rule.Place + "/", StringComparison.Ordinal)));
                var opened = Allowed.Matches(line[1]).Select(rule => given[rule.Groups["name"].Value]).ToHashSet(StringComparer.Ordinal);
                var secret = _declared.Select(place => RealOrNone(place.Path)).OfType<string>().Where(real => !HoldsTheTree(real)).ToList();
                var again = credentials.Count > 0 && RealOrNone(Aws) is { } read && _at.GetValueOrDefault(read) == Directory && !HoldsTheTree(read) ? $"{read}/config" : null;

                if (required && holding.Count > 0)
                {
                    yield return ("a command starts with a place that must be held open", $"{holding[0].Path}; {says}");
                }

                foreach (var place in _declared.Where(place => RealOrNone(place.Path) is null || holding.Contains(place)).Where(place => !said.Any(one => one.Contains($"'{place.Path}'", StringComparison.Ordinal))))
                {
                    yield return ("a place with no rule is not said", $"{place.Path}; {says}");
                }

                foreach (var file in _at.Where(path => path.Value == File).Select(path => path.Key).ToList())
                {
                    var isHidden = secret.Any(place => file == place || file.StartsWith(place + "/", StringComparison.Ordinal));

                    if (file == again)
                    {
                        if (!opened.Contains(file))
                        {
                            yield return ("what is read again is closed", $"{file}; {says}");
                        }
                    }
                    else if (isHidden && opened.Contains(file))
                    {
                        yield return ("a file read again before is open", $"{file}; {says}");
                    }
                    else if (isHidden && !Closed(file))
                    {
                        yield return ("a hidden place is open", $"{file}; {says}");
                    }
                    else if (!isHidden && Closed(file) && !found.Any(place => file == place || file.StartsWith(place + "/", StringComparison.Ordinal)))
                    {
                        yield return ("what is not hidden is closed", $"{file}; {says}");
                    }
                }

                // What is made below a name while the command runs.
                foreach (var place in secret.Where(place => !_at.ContainsKey(place) && _at.GetValueOrDefault(place[..place.LastIndexOf('/')]) == Directory && !(Closed(place) && Closed($"{place}/id"))))
                {
                    yield return ("what comes to be at a hidden place is open", $"{place}; {says}");
                }
            }
        }

        private sealed class StartsNothing(IIsolationMechanism inner, Func<string, bool> holds) : IIsolationMechanism
        {
            public string Name => inner.Name;

            public string Version => inner.Version;

            public bool HoldsEveryCase => true;

            public bool Scoped => false;

            public string? Leaves => null;

            public string? AnchorCost => null;

            public bool HoldsAnAbsentFile => true;

            public bool HoldsBelowNothing => false;

            public bool OwnTemp => false;

            public IsolatedCommand Command(IsolationProfile profile, string program, IReadOnlyList<string> arguments)
                => profile.Hidden.FirstOrDefault(place => !holds(place.Path)) is { } place ? throw new ProgramStartException(program, $"no directory for '{place.Path}'") : inner.Command(profile, program, arguments);
        }

        private sealed class Files(Home home) : PassThroughFileSystem(new HarnessFactory().FileSystem)
        {
            private string? At(string path) => home.RealOrNone(path[..Math.Max(1, path.LastIndexOf('/'))]) is { } above ? home._at.GetValueOrDefault(above == "/" ? path : $"{above}/{path[(path.LastIndexOf('/') + 1)..]}") : null;

            public override PathKind KindOf(string path) => home._unlooked is { } unlooked && (path == unlooked || path.StartsWith(unlooked + "/", StringComparison.Ordinal)) ? throw new UnauthorizedAccessException(path) : At(path) switch
            {
                null => path is "/" or "" ? PathKind.Directory : PathKind.None,
                File => PathKind.File,
                Directory => PathKind.Directory,
                _ => PathKind.Link,
            };

            public override bool DirectoryExists(string path) => home.RealOrNone(path) is { } real && home._at.GetValueOrDefault(real) == Directory;

            public override bool FileExists(string path) => home.RealOrNone(path) is { } real && home._at.GetValueOrDefault(real) == File;

            public override string ResolveLinks(string path) => home.Real(path);
        }
    }
}
