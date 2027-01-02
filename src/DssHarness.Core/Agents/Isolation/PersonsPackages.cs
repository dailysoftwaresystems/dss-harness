using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// The packages of NuGet's the person has and their repository names, laid in the isolation's own package folder before the
/// first work of a write scope that starts <c>dotnet</c>: that folder begins empty, so without them each agent's first build
/// fetches every package again, and one with no source to fetch from fails (NU1101).
/// </summary>
/// <remarks>
/// <para>
/// Laid, and not read where they lie: a restore then finds them as it finds what an earlier one fetched, so
/// <c>$(NuGetPackageRoot)</c> and <c>NUGET_PACKAGES</c> name the folder they are in, and nothing else of a restore is another. As a
/// fallback folder they are not below that root; as a package source they are chosen where the repository's own sources would
/// give another version. Measured with the .NET SDKs 10.0.116 and 11.0.101.
/// </para>
/// <para>
/// One package too many is no harm where the version a project asks for is there too, or floats: that very one is taken, and a floating
/// one asks the sources. Where it is not, the .NET SDK 10 takes the nearer of what the folder and the sources have above it, and one laid can be that (SDK 11
/// asks the sources), so no version of a package is laid of which a project asks for one the person has not. What a package alone asks of another is not
/// held to that: the version it names is seldom there, for a higher one asked beside it took its place, and it is that one which is laid.
/// One too few is fetched, as ever.
/// </para>
/// </remarks>
internal static class PersonsPackages
{
    /// <summary>The variable that names NuGet's package folder, over every configuration.</summary>
    internal const string Variable = "NUGET_PACKAGES";

    /// <summary>What a configuration of NuGet's names it by.</summary>
    private const string Configured = "globalPackagesFolder";

    /// <summary>The file a restore writes of what it resolved.</summary>
    private const string Assets = "project.assets.json";

    /// <summary>The file a repository keeps what a restore is to resolve in.</summary>
    private const string Lock = "packages.lock.json";

    /// <summary>What NuGet writes last of a package it unpacked: one without it is none it takes.</summary>
    private const string Whole = ".nupkg.metadata";

    /// <summary>
    /// The person's folder, as NuGet comes to it for them: the variable's; else the one the nearest configuration at or above
    /// <paramref name="checkout"/> names; else the one their own configuration names; else NuGet's own place. Null where nothing is there.
    /// </summary>
    /// <param name="fileSystem">Looks for it.</param>
    /// <param name="host">This machine.</param>
    /// <param name="variables">Reads the environment.</param>
    /// <param name="checkout">The person's checkout.</param>
    internal static string? Folder(IFileSystem fileSystem, IHostPlatform host, Func<string, string?> variables, string checkout)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(variables);

        var folder = variables(Variable) is { Length: > 0 } moved && Path.IsPathFullyQualified(moved)
            ? moved
            : UpwardLookups.FoldersFrom(Path.GetFullPath(checkout))
                .SelectMany(at => UpwardLookups.NuGetConfigurations.Select(name => Path.Combine(at, name)))
                .Append(DotnetHome.NuGetConfiguration(host, variables))
                .Select(Named)
                .FirstOrDefault(named => named is not null)
                ?? Path.Combine(host.HomeDirectory, ".nuget", "packages");

        return fileSystem.IsDirectoryOrUnlooked(folder) ? folder : null;

        // Null where the configuration is not there, names none, or is none NuGet reads, which a restore says itself.
        string? Named(string configuration)
        {
            if (!fileSystem.IsFileOrUnlooked(configuration)
                || Xml(fileSystem, configuration)?.Elements("config").Elements("add")
                    .LastOrDefault(one => string.Equals(one.Attribute("key")?.Value, Configured, StringComparison.OrdinalIgnoreCase))
                    ?.Attribute("value")?.Value is not { Length: > 0 } value)
            {
                return null;
            }

            return Path.GetFullPath(System.Environment.ExpandEnvironmentVariables(value), Path.GetDirectoryName(configuration)!);
        }
    }

    /// <summary>
    /// Lays in <paramref name="into"/>, the package folder of a write scope, each package of the person's their checkout names,
    /// where the folder is not there yet: made whole beside the caches, where no isolated child writes, and put in place by one
    /// rename, so no child meets a part of it and no write of the harness goes where one may have put a link. Nothing where it is
    /// there already, which a restore or an earlier laying made; and nothing, saying why, where it cannot be made, for the restore then
    /// fetches as ever, and names no full disk where it finds a package nowhere.
    /// </summary>
    /// <param name="fileSystem">Copies the packages.</param>
    /// <param name="git">Lists what the checkout tracks.</param>
    /// <param name="folder">The person's package folder (<see cref="Folder"/>).</param>
    /// <param name="checkout">The person's checkout: read as they left it, never an agent's tree.</param>
    /// <param name="into">The scope's package folder.</param>
    /// <param name="making">A directory not there yet, on the volume of <paramref name="into"/>, to make it in.</param>
    /// <param name="cancellationToken">Stops the copies.</param>
    /// <returns>How many packages were laid; and why none was, as a sentence without its end, where they could not be.</returns>
    internal static async Task<(int Laid, string? Why)> LayAsync(IFileSystem fileSystem, IGitClient git, string folder, string checkout, string into, string making, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(git);

        into = Path.TrimEndingDirectorySeparator(into);

        if (fileSystem.StandsAtNameOrUnlooked(into))
        {
            return (0, null);
        }

        try
        {
            var tracked = (await git.ListIndexAsync(checkout, cancellationToken).ConfigureAwait(false)).Where(entry => entry.Name.IsUtf8).Select(entry => entry.Path).ToList();
            var named = NamedIn(fileSystem, checkout, tracked);
            var laid = Closure(fileSystem, folder, named);

            if (laid.Count == 0)
            {
                return (0, null);
            }

            fileSystem.CreateDirectory(making);
            _ = SideBySide.Each(
                laid,
                package =>
                {
                    Copy(fileSystem, Path.Combine(folder, package.Id, package.Version), Path.Combine(making, package.Id, package.Version), cancellationToken);
                    return true;
                },
                cancellationToken);
            await fileSystem.MoveDirectoryAsync(making, into, cancellationToken).ConfigureAwait(false);

            return (laid.Count, null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || (KnownCauses.Answerable(ex) && ex is HarnessException { GitFailed: true, Untold: null }))
        {
            // Another child of the scope's made the folder meanwhile, which is as good; or the disk is full, or a package went as it was read.
            return (0, fileSystem.StandsAtNameOrUnlooked(into)
                ? null
                : $"the packages in '{folder}' that '{checkout}' names could not be copied for the agents' work, so its restore fetches them or finds none: {HarnessException.CauseOf(ex).TrimEnd('.')}");
        }
        finally
        {
            Remove(fileSystem, making);
        }
    }

    /// <summary>A package, as NuGet's folder names its directories: both in small letters, the version normalized.</summary>
    /// <param name="Id">Its id.</param>
    /// <param name="Version">Its version.</param>
    internal readonly record struct Package(string Id, string Version);

    /// <summary>What a checkout names (<see cref="NamedIn"/>).</summary>
    /// <param name="Packages">Each package it names, at each version.</param>
    /// <param name="Locked">The bytes a lock holds one to, by their hash.</param>
    /// <param name="Asked">Each package a project itself asks for, in small letters, at the lowest version that will do; null where that is none, or not told.</param>
    internal sealed record Names(HashSet<Package> Packages, Dictionary<Package, string> Locked, HashSet<(string Id, string? Version)> Asked);

    /// <summary>
    /// What <paramref name="checkout"/> names: what each restore of its projects resolved, where every project was restored;
    /// what its projects write besides, where one was not. With its tools and the SDKs that are packages, and the bytes its locks hold each to.
    /// </summary>
    /// <param name="fileSystem">Reads the files.</param>
    /// <param name="checkout">The person's checkout.</param>
    /// <param name="tracked">What it tracks, by its paths.</param>
    internal static Names NamedIn(IFileSystem fileSystem, string checkout, IReadOnlyList<string> tracked)
    {
        var packages = new HashSet<Package>();
        var asked = new HashSet<(string Id, string? Version)>();
        var locked = new Dictionary<Package, string>();
        var restored = true;
        var written = new List<XElement>();

        foreach (var path in tracked)
        {
            Work.Step();
            var file = Path.Combine(checkout, path);
            var name = Path.GetFileName(path);

            switch (Path.GetExtension(path).ToUpperInvariant())
            {
                case ".CSPROJ" or ".FSPROJ" or ".VBPROJ":
                    if (AssetsOf(checkout, file).FirstOrDefault(fileSystem.IsFileOrUnlooked) is { } assets && Json(fileSystem, assets) is { } resolved)
                    {
                        Resolved(resolved, packages, asked);
                    }
                    else
                    {
                        restored = false;
                    }

                    Read(file);
                    break;

                case ".PROPS" or ".TARGETS":
                    Read(file);
                    break;

                case ".JSON" when string.Equals(name, Lock, StringComparison.OrdinalIgnoreCase):
                    foreach (var (id, each) in Objects(Json(fileSystem, file)?["dependencies"]).SelectMany(framework => Objects(framework.Value)))
                    {
                        if (Text(each["resolved"]) is { } version && PackageOf(id, version) is { } package)
                        {
                            packages.Add(package);

                            if (Text(each["contentHash"]) is { } hash)
                            {
                                locked[package] = hash;
                            }
                        }
                    }

                    break;

                case ".JSON" when string.Equals(name, "dotnet-tools.json", StringComparison.OrdinalIgnoreCase):
                    Add(Objects(Json(fileSystem, file)?["tools"]).Select(tool => (tool.Name, Text(tool.Value["version"]))));
                    break;

                case ".JSON" when string.Equals(name, "global.json", StringComparison.OrdinalIgnoreCase):
                    Add((Json(fileSystem, file)?["msbuild-sdks"] as JsonObject ?? []).Select(sdk => (sdk.Key, Text(sdk.Value))));
                    break;
            }
        }

        Written(written, restored, packages, asked);

        return new(packages, locked, asked);

        void Read(string file)
        {
            if (Xml(fileSystem, file) is { } root)
            {
                written.Add(root);
            }
        }

        void Add(IEnumerable<(string Id, string? Version)> named)
        {
            foreach (var (id, version) in named)
            {
                if (version is not null && PackageOf(id, version) is { } package)
                {
                    packages.Add(package);
                }
            }
        }
    }

    /// <summary>Where a build puts what it resolved of a project unless the project says otherwise: beside it, or where the SDK gathers a repository's outputs.</summary>
    private static IEnumerable<string> AssetsOf(string checkout, string project)
        => [Path.Combine(Path.GetDirectoryName(project)!, "obj", Assets), Path.Combine(checkout, "artifacts", "obj", Path.GetFileNameWithoutExtension(project), Assets)];

    /// <summary>What a restore resolved, and what it fetched besides: the SDK's own packs.</summary>
    private static void Resolved(JsonObject assets, HashSet<Package> packages, HashSet<(string Id, string? Version)> asked)
    {
        foreach (var (name, library) in Objects(assets["libraries"]))
        {
            if (Text(library["type"]) == "package" && name.Split('/') is [var id, var version] && PackageOf(id, version) is { } package)
            {
                packages.Add(package);
            }
        }

        foreach (var (_, framework) in Objects((assets["project"] as JsonObject)?["frameworks"]))
        {
            foreach (var (id, dependency) in Objects(framework["dependencies"]))
            {
                if (Text(dependency["target"]) == "Package")
                {
                    Ask(id, Text(dependency["version"]), asked);
                }
            }

            foreach (var pack in (framework["downloadDependencies"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (Text(pack["name"]) is { } id && Text(pack["version"]) is { } range && PackageOf(id, range) is { } package)
                {
                    packages.Add(package);
                }
            }
        }
    }

    /// <summary>Keeps that a project asks for <paramref name="id"/> at the lowest version <paramref name="range"/> takes: null where that is none a folder can hold, or not told. A floating one asks the sources, whatever is laid.</summary>
    private static void Ask(string id, string? range, HashSet<(string Id, string? Version)> asked)
    {
        if (range?.Contains('*', StringComparison.Ordinal) != true)
        {
            asked.Add((id.ToLowerInvariant(), range is null ? null : PackageOf(id, range)?.Version));
        }
    }

    /// <summary>
    /// What the project files write: each SDK that is a package, always, for no restore names one; and, where a project was not
    /// restored, each package one refers to, at every version written of it - beside it, or where a repository keeps its versions
    /// together - a property's every value taken for it. What only an evaluation tells is not told here, and is fetched.
    /// </summary>
    private static void Written(List<XElement> files, bool restored, HashSet<Package> packages, HashSet<(string Id, string? Version)> asked)
    {
        var values = files.Elements().Where(group => group.Name.LocalName == "PropertyGroup").Elements()
            .ToLookup(property => property.Name.LocalName, property => property.Value.Trim(), StringComparer.OrdinalIgnoreCase);
        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var versions = new List<(string Id, string Version)>();

        foreach (var element in files.SelectMany(file => file.DescendantsAndSelf()))
        {
            Work.Step();

            switch (element.Name.LocalName)
            {
                case "Project" or "Import" when element.Attribute("Sdk")?.Value is { } sdks:
                    foreach (var sdk in sdks.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        Sdk(sdk.Split('/') is [var name, var version] ? (name, version) : (sdk, element.Attribute("Version")?.Value));
                    }

                    break;

                case "Sdk":
                    Sdk((element.Attribute("Name")?.Value, element.Attribute("Version")?.Value));
                    break;

                case "PackageReference" or "GlobalPackageReference" or "PackageDownload" or "PackageVersion" when !restored
                    && (element.Attribute("Include") ?? element.Attribute("Update"))?.Value is { } ids:
                    foreach (var id in ids.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (element.Name.LocalName != "PackageVersion")
                        {
                            references.Add(id);
                        }

                        versions.AddRange(new[] { "Version", "VersionOverride" }
                            .Select(name => element.Attribute(name)?.Value ?? element.Elements().FirstOrDefault(child => child.Name.LocalName == name)?.Value)
                            .OfType<string>()
                            .SelectMany(version => version.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                            .Select(version => (id, version)));
                    }

                    break;
            }
        }

        // One whose version none of the files writes is asked for at one that is not told.
        foreach (var id in references.Except(versions.Select(one => one.Id), StringComparer.OrdinalIgnoreCase))
        {
            Ask(id, null, asked);
        }

        foreach (var (id, version) in versions.Where(one => references.Contains(one.Id)))
        {
            foreach (var value in version.StartsWith("$(", StringComparison.Ordinal) && version.EndsWith(')') ? values[version[2..^1]].DefaultIfEmpty(version) : [version])
            {
                Ask(id, value, asked);

                if (PackageOf(id, value) is { } package)
                {
                    packages.Add(package);
                }
            }
        }

        void Sdk((string? Id, string? Version) sdk)
        {
            if (sdk is ({ } id, { } version) && PackageOf(id, version) is { } package)
            {
                packages.Add(package);
            }
        }
    }

    /// <summary>
    /// Of <paramref name="named"/>, and of what those need in turn, each at the lowest version that will do, the packages that
    /// are whole in <paramref name="folder"/>: no version of one a project asks for at a version that is not, and never one a lock holds to other bytes, which its restore would refuse (NU1403) where it fetches the right ones.
    /// </summary>
    /// <param name="fileSystem">Reads the packages.</param>
    /// <param name="folder">The person's package folder.</param>
    /// <param name="named">What the checkout names (<see cref="NamedIn"/>).</param>
    internal static IReadOnlyList<Package> Closure(IFileSystem fileSystem, string folder, Names named)
    {
        var seen = new HashSet<Package>(named.Packages);
        var left = new Queue<Package>(named.Packages);
        var whole = new List<Package>();

        while (left.TryDequeue(out var package))
        {
            Work.Step();
            var at = Path.Combine(folder, package.Id, package.Version);

            if (!fileSystem.IsFileOrUnlooked(Path.Combine(at, Whole))
                || (named.Locked.TryGetValue(package, out var hash) && Text(Json(fileSystem, Path.Combine(at, Whole))?["contentHash"]) != hash))
            {
                continue;
            }

            whole.Add(package);

            if (Path.Combine(at, $"{package.Id}.nuspec") is var nuspec && fileSystem.IsFileOrUnlooked(nuspec) && Xml(fileSystem, nuspec) is { } root)
            {
                foreach (var dependency in root.Descendants().Where(element => element.Name.LocalName == "dependency"))
                {
                    if (dependency.Attribute("id")?.Value is { } id && dependency.Attribute("version")?.Value is { } version && PackageOf(id, version) is { } needed && seen.Add(needed))
                    {
                        left.Enqueue(needed);
                    }
                }
            }
        }

        var had = whole.ToHashSet();
        var lacking = named.Asked.Where(one => one.Version is null || !had.Contains(new(one.Id, one.Version))).Select(one => one.Id).ToHashSet(StringComparer.Ordinal);

        return [.. whole.Where(package => !lacking.Contains(package.Id))];
    }

    /// <summary>
    /// The package <paramref name="id"/> at the lowest version <paramref name="range"/> takes, as NuGet's folder names it; null
    /// where the range names none - a floating version, one with no lowest or one that leaves it out -, and where either is no
    /// name of a directory: what a file of the checkout writes never leads out of the folder.
    /// </summary>
    /// <param name="id">The id, in any case.</param>
    /// <param name="range">A version or a range of them, as NuGet reads one.</param>
    internal static Package? PackageOf(string id, string range)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(range);

        var version = range.Trim();

        if (version.StartsWith('['))
        {
            version = version[1..].Split(',')[0].TrimEnd(']').Trim();
        }

        var numbers = version.Split('+')[0];
        var label = numbers.IndexOf('-', StringComparison.Ordinal) is >= 0 and var dash ? numbers[dash..] : string.Empty;
        var parts = numbers[..^label.Length].Split('.');

        if (parts.Length > 4 || !parts.All(part => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out _)) || !Plain(id) || !(label.Length == 0 || Plain(label)))
        {
            return null;
        }

        var whole = parts.Select(part => int.Parse(part, NumberStyles.None, CultureInfo.InvariantCulture)).Concat([0, 0, 0]).Take(Math.Max(3, parts.Length)).ToList();

        if (whole is [.., 0] && whole.Count == 4)
        {
            whole.RemoveAt(3);
        }

        return new(id.ToLowerInvariant(), (string.Join('.', whole.Select(part => part.ToString(CultureInfo.InvariantCulture))) + label).ToLowerInvariant());

        static bool Plain(string text) => text.Length > 0 && text.Trim('.').Length > 0 && text.All(one => char.IsLetterOrDigit(one) || one is '.' or '-' or '_');
    }

    /// <summary>Copies the directory at <paramref name="from"/>, its files and directories, no link followed or made.</summary>
    private static void Copy(IFileSystem fileSystem, string from, string to, CancellationToken cancellationToken)
    {
        fileSystem.CreateDirectory(to);

        foreach (var file in fileSystem.EnumerateFiles(from, recursive: true))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var copy = Path.Combine(to, Path.GetRelativePath(from, file));
            fileSystem.CreateDirectory(Path.GetDirectoryName(copy)!);
            fileSystem.CopyFile(file, copy);
        }
    }

    /// <summary>Removes what a laying left where it was made; what cannot be removed is left for the sweep of its place.</summary>
    private static void Remove(IFileSystem fileSystem, string making)
    {
        try
        {
            if (fileSystem.StandsAtNameOrUnlooked(making))
            {
                fileSystem.DeleteDirectory(making);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Held open by what looks at new files: below the isolation's own directory, which no child reads by name.
        }
    }

    /// <summary>The root of the XML <paramref name="file"/> holds, as MSBuild and NuGet read one; null where it cannot be read, or is none.</summary>
    private static XElement? Xml(IFileSystem fileSystem, string file)
    {
        try
        {
            using var reader = MSBuildXml.Reader(new StringReader(fileSystem.ReadAllText(file)));

            return XDocument.Load(reader).Root;
        }
        catch (Exception ex) when (ex is XmlException || KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>The object <paramref name="file"/> holds; null where it cannot be read, or holds none.</summary>
    private static JsonObject? Json(IFileSystem fileSystem, string file)
    {
        try
        {
            return JsonDepth.ParseNode(fileSystem.ReadAllText(file)) as JsonObject;
        }
        catch (Exception ex) when (ex is JsonException || KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>The members of <paramref name="node"/> that are objects.</summary>
    private static IEnumerable<(string Name, JsonObject Value)> Objects(JsonNode? node)
        => (node as JsonObject ?? []).Where(member => member.Value is JsonObject).Select(member => (member.Key, (JsonObject)member.Value!));

    /// <summary>The text <paramref name="node"/> is; null where it is none.</summary>
    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
