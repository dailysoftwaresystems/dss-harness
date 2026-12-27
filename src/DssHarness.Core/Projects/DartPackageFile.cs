using System.Text.Json.Nodes;

namespace DssHarness.Core.Projects;

/// <summary>What pub resolved a Dart package's dependencies to, as it writes it (<c>.dart_tool/package_config.json</c>): the one reading of its form.</summary>
internal static class DartPackageFile
{
    /// <summary>The directory beside a package pub keeps what it resolved in, the file of it that says the packages, and what begins an address of a package's.</summary>
    internal const string
        ToolDirectory = ".dart_tool",
        FileName = "package_config.json",
        Scheme = "package:";

    /// <summary>
    /// Each package the configuration <paramref name="config"/> lists, as it writes it: its name, its root's reference and that of its
    /// library's folder under the root, null where it names none. One that does not say its name and its root as text is none.
    /// </summary>
    /// <param name="config">The file as read.</param>
    internal static IEnumerable<(string Name, string Root, string? Library)> Listed(JsonNode? config)
    {
        foreach (var package in Work.Each(((config as JsonObject)?["packages"] as JsonArray ?? []).OfType<JsonObject>()))
        {
            if (Text(package["name"]) is { Length: > 0 } name && Text(package["rootUri"]) is { Length: > 0 } root)
            {
                yield return (name, root, Text(package["packageUri"]));
            }
        }
    }

    /// <summary>Writes in <paramref name="config"/> the folder of each package <paramref name="folders"/> names in place of the one it says.</summary>
    /// <param name="config">The file as read.</param>
    /// <param name="folders">Each package's folder, absolute, by its name.</param>
    internal static void Moved(JsonNode config, IReadOnlyDictionary<string, string> folders)
    {
        foreach (var package in Work.Each((config["packages"] as JsonArray ?? []).OfType<JsonObject>()))
        {
            if (Text(package["name"]) is { } name && folders.TryGetValue(name, out var folder))
            {
                package["rootUri"] = new Uri(folder).AbsoluteUri;
            }
        }
    }

    /// <summary>The text <paramref name="node"/> is; null where it is none.</summary>
    /// <param name="node">A member's value.</param>
    internal static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
