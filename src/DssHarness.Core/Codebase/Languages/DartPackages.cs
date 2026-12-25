using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;
using DssHarness.Core.Results;
using DssHarness.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>A package a <c>package_config.json</c> lists.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Folder">Its folder, absolute.</param>
/// <param name="Library">The folder its <c>package:</c> addresses begin at, absolute.</param>
internal sealed record DartListedPackage(string Name, string Folder, string Library);

/// <summary>What pub resolved a package's dependencies to, as its <c>.dart_tool/package_config.json</c> says it.</summary>
/// <param name="File">The file, absolute.</param>
/// <param name="Digest">Its content's digest.</param>
/// <param name="Packages">Each package it lists, by its name.</param>
/// <param name="FlutterRoot">The Flutter it was resolved with; null where it names none.</param>
/// <param name="Cache">Pub's cache, whose packages never change where they stand; null where it does not say.</param>
/// <param name="Given">The text the analyzer is given in its place, where it names a package of the tree by another checkout's copy; null where it is read as it stands.</param>
internal sealed record DartPackageConfig(string File, string Digest, IReadOnlyDictionary<string, DartListedPackage> Packages, string? FlutterRoot, string? Cache, string? Given)
{
    /// <summary>The file the address <paramref name="uri"/> (<c>package:shop/cart.dart</c>) names, absolute; null where it lists no such package.</summary>
    /// <param name="uri">The address.</param>
    /// <param name="of">Whether a package's files are asked of; null for every one's.</param>
    public string? FileOf(string uri, Func<DartListedPackage, bool>? of = null)
        => uri.IndexOf('/', StringComparison.Ordinal) is var slash and > 0 && uri.StartsWith(DartPackageFile.Scheme, StringComparison.Ordinal) && Packages.TryGetValue(uri[DartPackageFile.Scheme.Length..slash], out var package) && of?.Invoke(package) != false
            ? Path.GetFullPath(Path.Combine(package.Library, Uri.UnescapeDataString(uri[(slash + 1)..])))
            : null;
}

/// <summary>A package of the tree, as its files are bound: by which SDK, over which packages, or why by none.</summary>
/// <param name="Folder">Its folder, from the tree's root; empty for the root.</param>
/// <param name="Named">Whether a <c>pubspec.yaml</c> is there; false of what no package holds.</param>
/// <param name="Sdk">The SDK its own build runs; null where it is not bound.</param>
/// <param name="Config">What its dependencies were resolved to; null where it has none.</param>
/// <param name="Lack">What is lacking to bind its files; null where they are bound.</param>
/// <param name="Experiments">The language experiments its <c>analysis_options.yaml</c> turns on, by the path of each such file of it from the tree's root.</param>
/// <param name="State">The digest of all of this and of what stands outside the tree that its binding reads.</param>
internal sealed record DartPackage(string Folder, bool Named, DartSdk? Sdk, DartPackageConfig? Config, ExtractLack? Lack, IReadOnlyDictionary<string, IReadOnlyList<string>> Experiments, string State)
{
    /// <summary>What the tag of every file of it begins with while it stands so.</summary>
    public string Tag => (Lack is null ? DartResolver.BoundTag : DartResolver.UnboundTag) + State + ":";

    /// <summary>Its project's file, from the tree's root.</summary>
    public string Project => CodeGraphIds.In(Folder, DartPackages.Pubspec);
}

/// <summary>
/// The packages a tree's Dart files are of, each told once: the nearest <c>pubspec.yaml</c> of the tree at or above a file. A
/// package whose dependencies were not resolved here is said to be not prepared, with the command that prepares it, and nothing is
/// run: no package is ever fetched for a graph.
/// </summary>
internal sealed class DartPackages
{
    /// <summary>The name of a package's own file.</summary>
    internal const string Pubspec = "pubspec.yaml";

    /// <summary>The name of the analyzer's own configuration, of which only the experiments change what a name is bound to.</summary>
    private const string Options = "analysis_options.yaml";

    private readonly CodeGraphTree _tree;
    private readonly IFileSystem _fileSystem;
    private readonly DartSdks _sdks;
    private readonly string? _cache;
    private readonly Dictionary<string, DartPackage> _packages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _holders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DartPackageConfig?> _configs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _own = new(StringComparer.Ordinal);
    private readonly CodeGraphTreeRoot _root;
    private readonly CodeGraphCheckouts _checkouts;
    private readonly ILookup<string, string> _options;

    /// <summary>The packages of <paramref name="tree"/>.</summary>
    /// <param name="tree">The tree.</param>
    /// <param name="runner">Finds the SDKs.</param>
    /// <param name="fileSystem">Reads what pub wrote.</param>
    /// <param name="system">The system this machine is.</param>
    /// <param name="checkouts">The checkouts of the tree's repository: a package pub resolved to another one's copy is the tree's own.</param>
    public DartPackages(CodeGraphTree tree, IProcessRunner runner, IFileSystem fileSystem, PlatformId system, CodeGraphCheckouts checkouts)
    {
        _tree = tree;
        _checkouts = checkouts;
        _fileSystem = fileSystem;
        _root = new CodeGraphTreeRoot(tree.Root, () => PathCase.Nearest(fileSystem, tree.Root));
        _sdks = new DartSdks(runner, fileSystem, system);
        _cache = CacheOf(runner.Sees(new Dictionary<string, string?>(StringComparer.Ordinal)), system);

        // The analyzer's configurations by the folder of the package each is in: one look at the tree's files.
        _options = Work.Each(tree.Entries.Keys).Where(path => CodeGraphIds.FileName(path) == Options).ToLookup(HolderOf, StringComparer.Ordinal);
    }

    /// <summary>The program of <paramref name="sdk"/> that starts its tools.</summary>
    /// <param name="sdk">An SDK of a package's.</param>
    public string ProgramOf(DartSdk sdk) => _sdks.ProgramOf(sdk);

    /// <summary>The package the file at <paramref name="path"/> is of.</summary>
    /// <param name="path">A file, from the tree's root.</param>
    public DartPackage Of(string path)
    {
        var folder = HolderOf(path);
        return _packages.TryGetValue(folder, out var held) ? held : _packages[folder] = Read(folder);
    }

    /// <summary>The folder of the nearest package of the tree the file at <paramref name="path"/> stands in; the tree's root where none holds it. Each folder is asked once.</summary>
    private string HolderOf(string path)
    {
        var asked = new List<string>();
        var folder = CodeGraphIds.DirectoryOf(path);
        string? holder;

        while (!_holders.TryGetValue(folder, out holder))
        {
            Work.Step();
            asked.Add(folder);

            if (folder.Length == 0 || _tree.Entries.ContainsKey(CodeGraphIds.In(folder, Pubspec)))
            {
                holder = folder;
                break;
            }

            folder = CodeGraphIds.DirectoryOf(folder);
        }

        foreach (var each in asked)
        {
            _holders[each] = holder;
        }

        return holder;
    }

    /// <summary>The package in <paramref name="folder"/>; one that something of cannot be read is bound to nothing with what kept it, and the others are bound.</summary>
    private DartPackage Read(string folder)
    {
        try
        {
            return Told(folder);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return Lacking(folder, $"its package in '{Whole(folder)}' could not be read: {HarnessException.CauseOf(ex).TrimEnd('.')}");
        }
    }

    /// <summary>The package in <paramref name="folder"/>, bound to nothing as <paramref name="why"/> says.</summary>
    private DartPackage Lacking(string folder, string why)
    {
        var named = _tree.Entries.ContainsKey(CodeGraphIds.In(folder, Pubspec));
        var lack = new ExtractLack(DartExtractor.Name, why) { Project = named ? CodeGraphIds.In(folder, Pubspec) : null };
        return new DartPackage(folder, named, null, null, lack, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal), StateOf(why));
    }

    /// <summary>The digest of <paramref name="said"/>, under the resolver's own version.</summary>
    private static string StateOf(string said) => FileContentHash.HalfOf(FileContentHash.OfText(string.Create(CultureInfo.InvariantCulture, $"{DartResolver.Version}\n{said}")));

    private DartPackage Told(string folder)
    {
        var named = _tree.Entries.ContainsKey(CodeGraphIds.In(folder, Pubspec));
        var config = ConfigOf(folder);
        var found = _sdks.Of(_tree.Root, folder, config);
        var experiments = _options[folder].Append(CodeGraphIds.In(folder, Options)).Distinct(StringComparer.Ordinal)
            .ToDictionary(path => path, path => (IReadOnlyList<string>)[.. ExperimentsOf(Whole(Nearest(path)), config, []).Order(StringComparer.Ordinal).Distinct(StringComparer.Ordinal)], StringComparer.Ordinal);
        var why = found.Lacks ?? (named ? Unready(folder, config) : null);

        if (why is not null)
        {
            return Lacking(folder, why);
        }

        var state = new StringBuilder().Append(found.Sdk!.Folder).Append('\n').Append(found.Sdk.Version).Append('\n').Append(config?.Digest).Append('\n');

        foreach (var (path, on) in experiments.OrderBy(each => each.Key, StringComparer.Ordinal).Where(each => each.Value.Count > 0))
        {
            state.Append(path).Append(':').AppendJoin(',', on).Append('\n');
        }

        foreach (var outside in Outside(config))
        {
            state.Append(outside).Append('\n');
        }

        return new DartPackage(folder, named, found.Sdk, config, null, experiments, StateOf(state.ToString()));
    }

    /// <summary>The analyzer's configuration at <paramref name="path"/>, or, where none is there, the nearest in a folder above it up to the tree's root, as the analyzer looks for one; <paramref name="path"/> itself where there is none.</summary>
    private string Nearest(string path)
    {
        for (var folder = CodeGraphIds.DirectoryOf(path); ; folder = CodeGraphIds.DirectoryOf(folder))
        {
            Work.Step();

            if (_fileSystem.IsFileOrUnlooked(Whole(CodeGraphIds.In(folder, Options))))
            {
                return CodeGraphIds.In(folder, Options);
            }

            if (folder.Length == 0)
            {
                return path;
            }
        }
    }

    /// <summary>Why the package in <paramref name="folder"/> is not prepared; null where it is: its dependencies resolved, it among them, each there.</summary>
    private string? Unready(string folder, DartPackageConfig? config)
    {
        var place = Whole(folder);
        var remedy = $"run 'dart pub get', or 'flutter pub get' for a Flutter package, in '{place}'";

        if (config is null)
        {
            return $"its package in '{place}' is not prepared: no .dart_tool/package_config.json is there or in a folder above it up to the tree's root - {remedy}";
        }

        var paths = PathCase.Nearest(_fileSystem, _tree.Root);

        if (!config.Packages.Values.Any(package => paths.Equals(Path.TrimEndingDirectorySeparator(package.Folder), Path.TrimEndingDirectorySeparator(place))))
        {
            return $"its package in '{place}' is not prepared: '{config.File}' does not list it - {remedy}";
        }

        var gone = Work.Each(config.Packages.Values).Where(package => !_fileSystem.IsDirectoryOrRaise(package.Folder)).Select(package => $"'{package.Name}'").Order(StringComparer.Ordinal).ToList();
        return gone.Count == 0 ? null : $"its package in '{place}' is not prepared: '{config.File}' lists {ReportText.Listed(gone, "and")}, whose folder is not there - {remedy}";
    }

    /// <summary>What pub resolved for the package in <paramref name="folder"/>: written beside it, or, for a workspace, beside its root - the nearest at or above it, as Dart's own tools look.</summary>
    private DartPackageConfig? ConfigOf(string folder)
    {
        for (var at = folder; ; at = CodeGraphIds.DirectoryOf(at))
        {
            if (!_configs.TryGetValue(at, out var config))
            {
                _configs[at] = config = ReadConfig(Path.Combine(Whole(at), DartPackageFile.ToolDirectory, DartPackageFile.FileName));
            }

            if (config is not null || at.Length == 0)
            {
                return config;
            }
        }
    }

    private DartPackageConfig? ReadConfig(string file)
    {
        if (!_fileSystem.IsFileOrUnlooked(file))
        {
            return null;
        }

        try
        {
            using var held = new MemoryStream();

            using (var stream = _fileSystem.OpenRead(file))
            {
                stream.CopyTo(held);
            }

            var digest = FileContentHash.HalfOf(FileContentHash.OfText(Encoding.UTF8.GetString(held.GetBuffer(), 0, (int)held.Length)));
            held.Position = 0;
            var read = JsonDepth.ParseStream(held);
            var beside = new Uri(file);
            var packages = new Dictionary<string, DartListedPackage>(StringComparer.Ordinal);
            var moved = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var (name, written, under) in DartPackageFile.Listed(read))
            {
                var root = new Uri(beside, Folder(written));

                // A package of the tree named by another checkout's copy, as pub writes a dependency given by its whole path. What the tree holds none of there is
                // no source of it: a cache kept in that checkout, or an SDK.
                if (_checkouts.Of(Path.Combine(Path.GetFullPath(root.LocalPath), Pubspec)) is { Here: false } stand && _tree.Entries.ContainsKey(stand.Path))
                {
                    moved[name] = Whole(CodeGraphIds.DirectoryOf(stand.Path));
                    root = new Uri(Path.TrimEndingDirectorySeparator(moved[name]) + Path.DirectorySeparatorChar);
                }

                var library = under is null ? root : new Uri(root, Folder(under));
                packages[name] = new DartListedPackage(name, Path.GetFullPath(root.LocalPath), Path.GetFullPath(library.LocalPath));
            }

            // A Flutter package names the Flutter it was resolved with, by a member of its own or as the package it takes from it.
            var flutter = Place("flutterRoot") ?? (packages.TryGetValue("flutter", out var framework) ? Path.GetFullPath(Path.Combine(framework.Folder, "..", "..")) : null);
            var cache = Place("pubCache");

            if (moved.Count == 0)
            {
                return new DartPackageConfig(file, digest, packages, flutter, cache, null);
            }

            DartPackageFile.Moved(read!, moved);
            var given = read!.ToText();
            return new DartPackageConfig(file, FileContentHash.HalfOf(FileContentHash.OfText(given)), packages, flutter, cache, given);

            string? Place(string member) => DartPackageFile.Text((read as JsonObject)?[member]) is { } uri && Uri.TryCreate(uri, UriKind.Absolute, out var place) && place.IsFile ? Path.GetFullPath(place.LocalPath) : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or UriFormatException or ArgumentException)
        {
            // What pub wrote and does not read is what it writes again: not prepared.
            return null;
        }

        static string Folder(string uri) => uri.EndsWith('/') ? uri : uri + "/";
    }

    /// <summary>
    /// How each library file of the packages <paramref name="config"/> takes that are not the tree's own stands, but those that never change
    /// where they are - pub's cache's, and the SDK's own, which its version tells: a package beside the repository, edited there.
    /// </summary>
    private IEnumerable<string> Outside(DartPackageConfig? config)
    {
        if (config is null)
        {
            yield break;
        }

        string?[] still = [config.Cache ?? _cache, config.FlutterRoot];
        var paths = PathCase.ComparisonOf(PathCase.Nearest(_fileSystem, _tree.Root));

        foreach (var package in config.Packages.Values.Where(package => !IsOwn(package) && !still.OfType<string>().Any(folder => Under(package.Folder, folder))).OrderBy(package => package.Name, StringComparer.Ordinal))
        {
            if (!_fileSystem.IsDirectoryOrUnlooked(package.Library))
            {
                continue;
            }

            foreach (var file in _fileSystem.EnumerateFiles(package.Library, recursive: true).Where(file => file.EndsWith(".dart", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
            {
                Work.Step();
                var standing = _fileSystem.StandingOf(file);
                yield return string.Create(CultureInfo.InvariantCulture, $"{file}:{standing?.Length}:{standing?.Written?.Ticks}");
            }
        }

        bool Under(string folder, string of)
            => (Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(of)) + Path.DirectorySeparatorChar, paths);
    }

    /// <summary>
    /// The language experiments the analyzer's configuration at <paramref name="file"/> turns on, itself or by what it includes: all of it
    /// that changes what a name is bound to. What else it says - lints, what is left out, plugins, which would run code of the project's
    /// choosing beside the analyzer - is never handed to it.
    /// </summary>
    private IEnumerable<string> ExperimentsOf(string file, DartPackageConfig? config, HashSet<string> read)
    {
        var asked = new Stack<string>([file]);

        while (asked.TryPop(out var next))
        {
            Work.Step();

            if (!read.Add(next) || !_fileSystem.IsFileOrUnlooked(next))
            {
                continue;
            }

            using var text = new StreamReader(_fileSystem.OpenRead(next));
            var options = YamlReading.Load(text, "the analyzer's configuration is one document", null, out _);

            foreach (var included in Texts(Member(options, "include")))
            {
                if ((included.StartsWith(DartPackageFile.Scheme, StringComparison.Ordinal) ? config?.FileOf(included) : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(next)!, included))) is { } place)
                {
                    asked.Push(place);
                }
            }

            foreach (var experiment in Texts(Member(Member(options, "analyzer") as YamlMappingNode, "enable-experiment")))
            {
                yield return experiment;
            }
        }

        static YamlNode? Member(YamlMappingNode? of, string name) => of?.Children.FirstOrDefault(child => YamlReading.ScalarOf(child.Key) == name).Value;

        static IEnumerable<string> Texts(YamlNode? node) => node switch
        {
            YamlSequenceNode list => list.Children.Select(YamlReading.ScalarOf).OfType<string>(),
            YamlScalarNode { Value: { Length: > 0 } one } => [one],
            _ => [],
        };
    }

    /// <summary>Whether <paramref name="package"/> is one of the tree's own, whose <c>pubspec.yaml</c> it holds: not a cache's or an SDK's that stands in it and no graph links.</summary>
    /// <param name="package">A package a configuration lists.</param>
    public bool IsOwn(DartListedPackage package)
        => _own.TryGetValue(package.Folder, out var own) ? own : _own[package.Folder] = _root.PathOf(Path.Combine(package.Folder, Pubspec)) is { } path && _tree.Entries.ContainsKey(path);

    /// <summary>Where pub keeps what it fetched, as it finds it itself, for a configuration that does not say.</summary>
    private static string? CacheOf(IReadOnlyDictionary<string, string?> sees, PlatformId system)
        => sees.GetValueOrDefault("PUB_CACHE") is { Length: > 0 } named ? named
            : system == PlatformId.Windows ? sees.GetValueOrDefault("LOCALAPPDATA") is { Length: > 0 } local ? Path.Combine(local, "Pub", "Cache") : null
            : sees.GetValueOrDefault("HOME") is { Length: > 0 } home ? Path.Combine(home, ".pub-cache") : null;

    private string Whole(string path) => Path.GetFullPath(Path.Combine(_tree.Root, path.Replace('/', Path.DirectorySeparatorChar)));
}
