using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace DssHarness.Core.Packages;

/// <summary>A lock file that cannot be read for what it holds, and why, as a clause after its name.</summary>
/// <param name="why">Why, as a clause.</param>
/// <param name="file">The file the clause is of, where it is another one than the lock.</param>
internal sealed class PackageLockException(string why, string? file = null) : Exception(why)
{
    /// <summary>The file the clause is of, from the tree's root; null where it is the lock.</summary>
    public string? File { get; } = file;
}

/// <summary>
/// The project's own folders a lock file names - its workspaces and the folder packages it takes (<c>file:</c>, <c>portal:</c>) - which are
/// the ones whose <c>package.json</c> an install goes by. Read from the lock, which says it exactly, never guessed from the tree.
/// </summary>
internal static class PackageLocks
{
    /// <summary>The project's own folders <paramref name="text"/> names, from the lock's directory, as the lock writes them.</summary>
    /// <param name="manager">The manager whose lock it is.</param>
    /// <param name="text">The lock's text.</param>
    /// <exception cref="PackageLockException">It does not read as that manager's lock.</exception>
    public static IReadOnlyList<string> OwnFolders(PackageManager manager, string text)
        => manager == PackageManagers.Npm ? OfNpm(text)
            : manager == PackageManagers.Pnpm ? OfPnpm(text)
            : OfYarn(text);

    /// <summary>npm's: each entry of <c>packages</c> whose path goes through no <c>node_modules</c>, the root's own the empty one.</summary>
    private static List<string> OfNpm(string text)
    {
        JsonNode? root;

        try
        {
            root = JsonDepth.ParseNode(text);
        }
        catch (JsonException ex)
        {
            throw new PackageLockException($"does not read: {ex.Message.TrimEnd('.')}");
        }

        return root?["packages"] is JsonObject packages
            ? [.. packages.Select(entry => entry.Key).Where(path => !path.Split('/').Contains("node_modules", StringComparer.Ordinal)).Select(path => path.Length == 0 ? "." : path)]
            : throw new PackageLockException($"lists no packages by their place, as npm 7 and later write it; '{PackageManagers.Npm.WritesLock}' writes it anew");
    }

    /// <summary>
    /// pnpm's: each importer, and each package taken from a folder. Where the project names its pnpm, pnpm 11 and later write two
    /// documents, the first of which locks pnpm itself and the packages its settings need, so every one is read.
    /// </summary>
    private static List<string> OfPnpm(string text)
    {
        var documents = YamlReading.LoadEach(text, null, out var stop) ?? throw Unread(stop);
        var folders = documents.SelectMany(root => Entries(root, "importers")).Select(entry => entry.Key).ToList();

        foreach (var (_, package) in documents.SelectMany(root => Entries(root, "packages")))
        {
            if (Child(package, "resolution") is { } resolution && Text(resolution, "directory") is { } folder)
            {
                folders.Add(folder);
            }
        }

        return folders.Count > 0 ? folders : throw new PackageLockException("names no importer, which every lock of pnpm 9 and later does");
    }

    /// <summary>
    /// Yarn's: what each entry is resolved to, as <c>web@workspace:packages/web</c> or
    /// <c>lib@file:./lib#./lib::hash=...&amp;locator=app%40workspace%3A.</c>, whose folder is from the workspace its locator names.
    /// </summary>
    private static List<string> OfYarn(string text)
    {
        // Yarn 1's is no YAML, and says itself what it is.
        var root = text.Contains("# yarn lockfile v1", StringComparison.Ordinal) ? null : Yaml(text);

        if (root is null || Child(root, "__metadata") is null)
        {
            throw new PackageLockException("is one of Yarn 1, and prebuild installs with Yarn 2 and later: 'yarn install' with such a one writes it anew");
        }

        var folders = new List<string>();

        foreach (var resolution in root.Children.Values.Select(entry => Text(entry, "resolution")).OfType<string>())
        {
            if (After(resolution, "@workspace:") is { } workspace)
            {
                folders.Add(workspace);
            }
            else if ((After(resolution, "@file:") ?? After(resolution, "@portal:")) is { } named && !IsArchive(named))
            {
                var locator = resolution.Split("locator=") is [_, var written, ..] ? Uri.UnescapeDataString(written.Split('&')[0]) : string.Empty;
                folders.Add($"{After(locator, "@workspace:") ?? "."}/{named}");
            }
        }

        return folders;
    }

    /// <summary>What follows <paramref name="protocol"/> in a resolution, up to what Yarn binds to it; null where it is of another protocol.</summary>
    private static string? After(string resolution, string protocol)
        => resolution.IndexOf(protocol, StringComparison.Ordinal) is var at and >= 0
            ? resolution[(at + protocol.Length)..].Split('#')[0].Split("::")[0]
            : null;

    /// <summary>Whether <paramref name="path"/> is a packed package, whose content the lock holds by its hash, and no folder.</summary>
    private static bool IsArchive(string path) => path.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase);

    private static YamlMappingNode Yaml(string text)
        => YamlReading.Load(text, "a lock file is one document", null, out var stop) ?? throw Unread(stop);

    private static PackageLockException Unread(YamlStop? stop)
        => new(stop is null ? "holds nothing" : stop.Place is { } place ? $"does not read, at {place}: {stop.Why.TrimEnd('.')}" : $"does not read: {stop.Why.TrimEnd('.')}");

    private static IEnumerable<(string Key, YamlNode Value)> Entries(YamlMappingNode root, string key)
        => Child(root, key) is YamlMappingNode entries
            ? entries.Children.Select(entry => (YamlReading.ScalarOf(entry.Key) ?? string.Empty, entry.Value))
            : [];

    private static YamlNode? Child(YamlNode node, string key)
        => node is YamlMappingNode mapping && mapping.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

    private static string? Text(YamlNode node, string key)
        => Child(node, key) is { } value && YamlReading.ScalarOf(value) is { Length: > 0 } scalar ? scalar : null;
}
