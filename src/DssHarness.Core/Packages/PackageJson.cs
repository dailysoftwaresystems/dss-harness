using System.Text.Json.Nodes;
using DssHarness.Core.Json;

namespace DssHarness.Core.Packages;

/// <summary>
/// What of a <c>package.json</c> an install goes by, and nothing else of it: the kinds of dependencies and what picks among them, and
/// the keys that set a manager. A script, a program of the project's (<c>bin</c>) and every key not listed here install nothing, so a
/// change of one makes nothing due.
/// </summary>
internal static class PackageJson
{
    /// <summary>The file's name.</summary>
    public const string FileName = "package.json";

    /// <summary>The key that names the manager, and its version, a project is installed with.</summary>
    private const string ManagerKey = "packageManager";

    /// <summary>The kinds of dependencies.</summary>
    private static readonly string[] Dependencies = ["dependencies", "devDependencies", "optionalDependencies", "peerDependencies"];

    /// <summary>Every key an install goes by, in the order they are written.</summary>
    private static readonly string[] Keys =
    [
        "name", "version", "private", "type", "workspaces", "engines", "os", "cpu", "libc",
        .. Dependencies, "dependenciesMeta", "peerDependenciesMeta", "bundleDependencies", "bundledDependencies", "overrides", "resolutions",
        "packageExtensions",

        // What sets a manager, by its own page (docs.npmjs.com/cli/configuring-npm/package-json, pnpm.io/package_json,
        // yarnpkg.com/configuration/manifest): one that holds something back is never passed over.
        "devEngines", ManagerKey, "packageManagerMigration", "allowScripts", "gypfile", "installConfig", "preferUnplugged", "extends", "pnpm",
    ];

    /// <summary>The file's object of keys.</summary>
    /// <param name="text">The file's text.</param>
    /// <exception cref="System.Text.Json.JsonException">It is no JSON object, or writes a key twice.</exception>
    public static JsonObject Read(string text)
        => JsonDepth.ParseNode(text) as JsonObject ?? throw new System.Text.Json.JsonException("it is no object of keys");

    /// <summary>What of <paramref name="package"/> an install goes by, as one text.</summary>
    /// <param name="package">The file's object.</param>
    public static string InstalledBy(JsonObject package)
    {
        var kept = new JsonObject();

        foreach (var key in Keys.Where(package.ContainsKey))
        {
            kept[key] = package[key]?.Copy();
        }

        return kept.ToText();
    }

    /// <summary>Whether <paramref name="package"/> names a package it needs.</summary>
    /// <param name="package">The file's object.</param>
    public static bool NeedsPackages(JsonObject package) => Dependencies.Any(kind => package[kind] is JsonObject { Count: > 0 });

    /// <summary>The manager <paramref name="package"/> names, as written (<c>pnpm@9.1.0+sha256...</c>); null where it names none.</summary>
    /// <param name="package">The file's object.</param>
    public static string? ManagerOf(JsonObject package)
        => package[ManagerKey] is JsonValue value && value.TryGetValue<string>(out var named) && named.Length > 0 ? named : null;
}
