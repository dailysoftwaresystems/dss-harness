using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Build;

/// <summary>What <c>CMakeCache.txt</c>, in which a build directory records what it was configured with, says of an entry.</summary>
internal static class CMakeCache
{
    /// <summary>The value of each of <paramref name="names"/> in the cache of <paramref name="buildDirectory"/>, in their order: null of one it has not, and of each where there is no cache.</summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="names">The entries' names.</param>
    internal static IReadOnlyList<string?> In(IFileSystem fileSystem, string buildDirectory, params IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(names);

        var cache = Path.Combine(buildDirectory, BuildDirectoryGuard.CMakeCacheFileName);
        var values = new string?[names.Count];

        foreach (var line in fileSystem.IsFileOrUnlooked(cache) ? fileSystem.ReadAllText(cache).Split('\n') : [])
        {
            var text = line.Trim();

            for (var at = 0; at < values.Length; at++)
            {
                values[at] ??= ValueOf(text, names[at]);
            }
        }

        return values;
    }

    /// <summary>
    /// The configuration that is built in <paramref name="buildDirectory"/> where its generator, as the configure recorded it - whoever chose it, the toolchain, the machine or a file of the project's - holds several: the one the harness's last build
    /// there was told (<see cref="BuildRecord.Configuration"/>); where it was told none, the one Ninja Multi-Config builds unasked, which its <c>build.ninja</c> includes the steps of. Null where that is not said, or the generator holds one. Never
    /// what the cache holds for a build type, which a project sets for itself and no such generator reads.
    /// </summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="buildDirectory">The build directory.</param>
    internal static string? BuiltIn(IFileSystem fileSystem, string buildDirectory)
    {
        if (In(fileSystem, buildDirectory, "CMAKE_GENERATOR") is not [var generator] || !CMakeAdapter.HoldsSeveral(generator))
        {
            return null;
        }

        if (BuildRecord.In(fileSystem, buildDirectory)?.Configuration is { } told)
        {
            return told;
        }

        var manifest = Path.Combine(buildDirectory, NinjaDependencyCheck.ManifestFileName);
        List<string> included = CMakeAdapter.IsNinjaOfSeveral(generator) && fileSystem.IsFileOrUnlooked(manifest)
            ? [.. fileSystem.ReadAllText(manifest).Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith(StepsOf, StringComparison.Ordinal) && line.EndsWith(".ninja", StringComparison.Ordinal))]
            : [];

        return included is [var steps] ? steps[StepsOf.Length..^".ninja".Length] : null;
    }

    /// <summary>What the line of a <c>build.ninja</c> of Ninja Multi-Config starts with that includes the steps of a configuration, its name after it.</summary>
    private const string StepsOf = "include CMakeFiles/impl-";

    /// <summary>The value <paramref name="line"/> of the cache, trimmed, gives the entry <paramref name="name"/>; null of a line of any other.</summary>
    internal static string? ValueOf(string line, string name)
    {
        // CMakeCache.txt lines are NAME:TYPE=VALUE. The type is not part of the name, and a line
        // whose name merely starts with this one is a different variable.
        if (!line.StartsWith(name, StringComparison.Ordinal) || line.Length <= name.Length)
        {
            return null;
        }

        var rest = line[name.Length..];

        if (rest[0] is not (':' or '='))
        {
            return null;
        }

        var equals = rest.IndexOf('=', StringComparison.Ordinal);

        return equals < 0 ? null : rest[(equals + 1)..].Trim();
    }
}
