using System.Text.Json;
using System.Xml;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;

namespace DssHarness.Core.Build;

/// <summary>How a tool reads the files of one name it looks for in the directory it starts in and in each above it.</summary>
public enum UpwardReach
{
    /// <summary>
    /// The nearest alone: its search stops at the first file of the name it finds, so one nearer hides every one above - but
    /// one of MSBuild's that imports a file above itself, which makes the name every one above for it (<see cref="UpwardLookup.GoesOn"/>).
    /// </summary>
    Nearest,

    /// <summary>
    /// Every one up to the file system's root, each read and merged, so one nearer hides none above - up to one that says
    /// the search ends at it, where the name has such a word (<see cref="UpwardLookup.GoesOn"/>).
    /// </summary>
    EveryAbove,
}

/// <summary>One name a tool looks for in the directory it starts in and in each above it, and how it reads what it finds.</summary>
/// <param name="Name">The name, by its spelling: a file's name, or its last two parts for one looked for in a directory of its own (<c>.config/dotnet-tools.json</c>).</param>
/// <param name="Reach">Whether the nearest alone is read, or every one above.</param>
/// <param name="OfProject">Whether a build of a project looks for it.</param>
/// <param name="OfSolution">Whether a build of a solution looks for it.</param>
/// <param name="Style">
/// Whether it says how code is written and checked, as an <c>.editorconfig</c> does: a build reads it, and can fail on it,
/// but the codebase graph links no project to it (its own rule of such files).
/// </param>
/// <param name="Imports">
/// Whether its files are MSBuild's own, which may import another of its name above themselves - by
/// <c>GetPathOfFileAbove</c>, as MSBuild's and NuGet's documentation show, or by any other path out of their directory
/// (<see cref="GoesOn"/>).
/// </param>
public sealed record UpwardLookup(string Name, UpwardReach Reach, bool OfProject, bool OfSolution, bool Style = false, bool Imports = false)
{
    /// <summary>
    /// Whether a search for files of this name goes on past a file of it: past every one of a name read every one above, but
    /// one that says the search ends at it - an <c>.editorconfig</c> whose preamble sets <c>root = true</c>, a tool manifest
    /// that says <c>"isRoot": true</c>; and past none of a name read nearest alone, but one of MSBuild's that may import a
    /// file above itself (<see cref="ImportsAbove"/>), which makes the name every one above for it. The one reading of where
    /// a search upward stops.
    /// </summary>
    /// <param name="read">Reads the file's text: called only where the text says whether the search goes on.</param>
    public bool GoesOn(Func<string> read)
    {
        ArgumentNullException.ThrowIfNull(read);

        return Reach == UpwardReach.EveryAbove ? !EndsAt(read()) : Imports && ImportsAbove(read());
    }

    /// <summary>
    /// Whether a file of this name whose text is <paramref name="text"/> says a search for files of its name ends at it: an
    /// <c>.editorconfig</c> whose preamble sets <c>root = true</c>, and a tool manifest that says <c>"isRoot": true</c>. False
    /// for every other name, which has no such word, and for a file that cannot be read as its name's form: the search goes on.
    /// </summary>
    private bool EndsAt(string text) => Name switch
    {
        UpwardLookups.EditorConfig => EditorConfigRoot(text),
        UpwardLookups.ToolManifest => ManifestRoot(text),
        _ => false,
    };

    /// <summary>The property MSBuild gives a file its own directory by, which a path read from there may begin with.</summary>
    private const string OwnDirectory = "$(MSBuildThisFileDirectory)";

    /// <summary>
    /// Whether an MSBuild file whose text is <paramref name="text"/> may import a file above its own directory: one an
    /// <c>Import</c> of which names a project that is not plainly in or below that directory - read from there, with
    /// <see cref="OwnDirectory"/> before it or not - as one that steps out of it (<c>..</c>), is rooted, names none, or is
    /// made of a property or a function, as <c>GetPathOfFileAbove</c> and <c>GetDirectoryNameOfFileAbove</c> are, of an
    /// item, or of anything escaped or metadata (<c>%</c>), which may name any place; and one that cannot be read as XML.
    /// More than MSBuild imports, never fewer.
    /// </summary>
    private static bool ImportsAbove(string text)
    {
        try
        {
            using var reader = MSBuildXml.Reader(new StringReader(text));

            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element
                    && string.Equals(reader.LocalName, "Import", StringComparison.OrdinalIgnoreCase)
                    && OutOfItsDirectory(reader.GetAttribute("Project")?.Trim() ?? string.Empty))
                {
                    return true;
                }
            }
        }
        catch (XmlException)
        {
            return true;
        }

        return false;

        // Whether an Import's project may stand anywhere but in or below the file's own directory.
        static bool OutOfItsDirectory(string project)
        {
            var path = project.StartsWith(OwnDirectory, StringComparison.OrdinalIgnoreCase) ? project[OwnDirectory.Length..].TrimStart('/', '\\') : project;

            return path.Length == 0
                || path.Contains("$(", StringComparison.Ordinal) || path.Contains("@(", StringComparison.Ordinal) || path.Contains('%', StringComparison.Ordinal)
                || path[0] is '/' or '\\' || (path.Length > 1 && path[1] == ':')
                || path.Split('/', '\\').Contains("..", StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Whether an <c>.editorconfig</c> sets <c>root = true</c> in its preamble, before its first section: the one place
    /// EditorConfig's specification reads it, by a key and a value of any letter case, a comment a line of its own.
    /// </summary>
    private static bool EditorConfigRoot(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();

            if (line.StartsWith('['))
            {
                return false;
            }

            var at = line.IndexOf('=', StringComparison.Ordinal);

            if (line.Length == 0 || line[0] is '#' or ';' || at <= 0)
            {
                continue;
            }

            if (string.Equals(line[..at].Trim(), "root", StringComparison.OrdinalIgnoreCase))
            {
                return string.Equals(line[(at + 1)..].Trim(), "true", StringComparison.OrdinalIgnoreCase);
            }
        }

        return false;
    }

    /// <summary>Whether a tool manifest says <c>"isRoot": true</c> at its top; false where it cannot be read as JSON.</summary>
    private static bool ManifestRoot(string text)
    {
        try
        {
            using var document = JsonDepth.ParseDocument(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("isRoot", out var root)
                && root.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

/// <summary>
/// What a build looks for in the directory of a project or a solution and in each above it, by the names the tools give
/// those files: MSBuild's imports and response file, the SDK's version, NuGet's sources - in each spelling it reads where
/// case tells names apart - the tools the repository installs, the settings a test run takes by itself, and how its code
/// is written. So a file of such a name reaches every build below it without any project naming it, and one that is taken
/// away is looked for further up - by the nearest alone, or every one above, as each name's reader does it
/// (<see cref="Lookups"/>). The one owner of those names and of how each is read upward, read by the codebase graph, which
/// links a project to each such file above it, and by the copy a red test is run again in, which a lookup leaving it would
/// read the main tree's file from.
/// </summary>
public static class UpwardLookups
{
    /// <summary>The name of EditorConfig's file.</summary>
    public const string EditorConfig = ".editorconfig";

    /// <summary>The name of the .NET CLI's manifest of a repository's tools.</summary>
    public const string ToolManifest = ".config/dotnet-tools.json";

    /// <summary>The name of the file that says which SDK the .NET CLI runs, and which SDKs a project's <c>Sdk</c> attribute finds.</summary>
    public const string GlobalJson = "global.json";

    /// <summary>
    /// The names a NuGet configuration file is found by, in the order NuGet looks - each spelling it reads where case tells
    /// names apart: the one list of them, which its rows of <see cref="Lookups"/> are made of and a restore's search reads.
    /// </summary>
    public static IReadOnlyList<string> NuGetConfigurations { get; } = ["nuget.config", "NuGet.config", "NuGet.Config"];

    /// <summary>
    /// Each name looked for upward, with how its reader reads it, as that reader's documentation says - the one table of
    /// them, in the order the codebase graph lists them in.
    /// </summary>
    public static IReadOnlyList<UpwardLookup> Lookups { get; } =
    [
        // MSBuild, "Customize your build by folder": it searches upward from the project's directory and imports the first
        // Directory.Build.props, and Directory.Build.targets, it finds, then stops - the file found may import one above it
        // where it says so, as that page shows with GetPathOfFileAbove.
        new("Directory.Build.props", UpwardReach.Nearest, OfProject: true, OfSolution: false, Imports: true),
        new("Directory.Build.targets", UpwardReach.Nearest, OfProject: true, OfSolution: false, Imports: true),

        // NuGet, "Central Package Management": the Directory.Packages.props nearest the project is the one it reads, which
        // may import one above it as Directory.Build.props may.
        new("Directory.Packages.props", UpwardReach.Nearest, OfProject: true, OfSolution: false, Imports: true),

        // MSBuild, "Customize the solution build": found above the solution as Directory.Build.props is above a project.
        new("Directory.Solution.props", UpwardReach.Nearest, OfProject: false, OfSolution: true, Imports: true),
        new("Directory.Solution.targets", UpwardReach.Nearest, OfProject: false, OfSolution: true, Imports: true),

        // MSBuild, "MSBuild response files": the first Directory.Build.rsp in the directory of what it builds or above it.
        new(MSBuildResponseFiles.AboveName, UpwardReach.Nearest, OfProject: true, OfSolution: true),

        // The .NET SDK, "global.json overview": the first global.json in the directory it starts in or above it.
        new(GlobalJson, UpwardReach.Nearest, OfProject: true, OfSolution: true),

        // NuGet, "Common NuGet configurations": every NuGet.Config from the directory of what it restores up to the drive's
        // root, merged - a <clear/> clears one list, never the rest.
        .. NuGetConfigurations.Select(name => new UpwardLookup(name, UpwardReach.EveryAbove, OfProject: true, OfSolution: true)),

        // The .NET CLI, "dotnet tool" local tools: manifests are read from the directory it starts in up, until one says
        // "isRoot": true.
        new(ToolManifest, UpwardReach.EveryAbove, OfProject: true, OfSolution: true),

        // No tool documents one search upward for it - an IDE's detection finds one - so it is read as every one above,
        // which takes the most for reaching a build.
        new(".runsettings", UpwardReach.EveryAbove, OfProject: true, OfSolution: true),

        // EditorConfig's specification, whose files the .NET SDK gives the compiler: every .editorconfig from a source's
        // directory up, until one says root = true.
        new(EditorConfig, UpwardReach.EveryAbove, OfProject: true, OfSolution: false, Style: true),
    ];

    /// <summary>
    /// The folders a name is looked for in upward from <paramref name="folder"/>: that folder, then each that holds it, up to the
    /// root of its file system, ended sooner by what is found: what each look for a file the .NET build tools find by its name
    /// takes, and the C# binding's for the root of a project's tree. Another tool's - a package manager's for its workspace or
    /// its project - and one kept below a tree's root by how the tree spells it walk by themselves. A step each folder looked at.
    /// </summary>
    /// <param name="folder">The folder the look starts in, whole.</param>
    public static IEnumerable<string> FoldersFrom(string folder)
    {
        for (var at = folder; at is not null; at = Path.GetDirectoryName(at))
        {
            Work.Step();
            yield return at;
        }
    }

    /// <summary>What a build of a project looks for in its directory and in each above it, that the codebase graph links it to.</summary>
    public static IReadOnlyList<string> AboveProject { get; } = [.. Lookups.Where(lookup => lookup is { OfProject: true, Style: false }).Select(lookup => lookup.Name)];

    /// <summary>What a build of a solution looks for there, that the codebase graph links it to.</summary>
    public static IReadOnlyList<string> AboveSolution { get; } = [.. Lookups.Where(lookup => lookup is { OfSolution: true, Style: false }).Select(lookup => lookup.Name)];

    /// <summary>
    /// The name a build looks for above what it builds that <paramref name="path"/> is - its file's name, or its last two
    /// parts for one looked for in a directory of its own (<c>.config/dotnet-tools.json</c>) - by its spelling, with how it
    /// is read; null where it is none.
    /// </summary>
    /// <param name="path">A path relative to a tree's root, with forward separators.</param>
    public static UpwardLookup? LookedFor(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        foreach (var lookup in Lookups)
        {
            var name = lookup.Name;

            if (string.Equals(path, name, StringComparison.Ordinal) || (path.EndsWith(name, StringComparison.Ordinal) && path[path.Length - name.Length - 1] == '/'))
            {
                return lookup;
            }
        }

        return null;
    }
}
