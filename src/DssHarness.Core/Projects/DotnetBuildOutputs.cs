using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Text;

namespace DssHarness.Core.Projects;

/// <summary>
/// The files a .NET build of a solution or project leaves, for <c>init</c> to seed as its build outputs: each project's
/// assembly, where the artifacts layout the build is given puts it (<see cref="DotnetAdapter.AssemblyOutput"/>).
/// </summary>
/// <remarks>
/// <para>
/// Read from the files as written, never by evaluating MSBuild: a project's assembly is its <c>AssemblyName</c>, else its
/// file's name, in <c>bin/&lt;project&gt;/&lt;pivot&gt;/</c>, the pivot as the SDK's <c>Microsoft.NET.DefaultOutputPaths.targets</c>
/// makes it - the configuration, then <c>_&lt;framework&gt;</c> wherever <c>TargetFrameworks</c> is set and a build is of
/// one framework: each it names, or the one <c>TargetFramework</c> names beside it. Each property is the project's own,
/// else the nearest <c>Directory.Build.props</c>'s, the one MSBuild imports. A project whose output only an evaluation
/// could place - one of those set twice, under a condition, or through a property (<c>$(...)</c>); an output path, an
/// artifacts pivot or name, or a runtime of its own; an <c>Import</c> or a <c>Choose</c>, in it or its props; a .NET
/// Framework program, which leaves its <c>.exe</c> alone; a file that does not read - is left out: an output guessed wrong is a build that never passes,
/// where one left out is a witness fewer.
/// </para>
/// <para>
/// A solution names its projects: a <c>.slnx</c> by each <c>Project</c> element's <c>Path</c>, a <c>.sln</c> by each
/// <c>Project(...)</c> line's path. Only C#, F# and Visual Basic projects build an assembly; any other a solution names
/// is passed over.
/// </para>
/// </remarks>
internal static class DotnetBuildOutputs
{
    /// <summary>The project files that build an assembly.</summary>
    private static readonly string[] ProjectExtensions = [".csproj", ".fsproj", ".vbproj"];

    /// <summary>The file of properties MSBuild imports from a project's directory or the nearest above it.</summary>
    private const string BuildProps = "Directory.Build.props";

    /// <summary>A <c>.sln</c>'s line naming a project: its type, its name, and its path.</summary>
    private static readonly Regex SolutionProject = LinearRegex.Compile(@"^Project\(""\{[^}]*\}""\)\s*=\s*""[^""]*""\s*,\s*""(?<path>[^""]+)""");

    /// <summary>
    /// Each assembly a build of <paramref name="marker"/> - a solution or a project file at <paramref name="treeRoot"/> -
    /// leaves, as a build output names it, in the order the solution names its projects.
    /// </summary>
    /// <param name="fileSystem">Reads the files.</param>
    /// <param name="treeRoot">The tree.</param>
    /// <param name="marker">The solution or project file, relative to the tree.</param>
    public static IReadOnlyList<string> Of(IFileSystem fileSystem, string treeRoot, string marker)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(marker);

        var outputs = new List<string>();

        foreach (var project in ProjectsOf(fileSystem, treeRoot, marker))
        {
            outputs.AddRange(OutputsOf(fileSystem, treeRoot, project));
        }

        return [.. outputs.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The project files <paramref name="marker"/> builds, each relative to the tree with forward slashes.</summary>
    private static IEnumerable<string> ProjectsOf(IFileSystem fileSystem, string treeRoot, string marker)
    {
        if (IsProject(marker))
        {
            return [marker];
        }

        var text = Read(fileSystem, Path.Combine(treeRoot, marker));

        if (text is null)
        {
            return [];
        }

        var directory = Path.GetDirectoryName(marker.Replace('\\', '/')) ?? string.Empty;

        IEnumerable<string> named = marker.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)
            ? Elements(text, "Project").Select(element => element.GetValueOrDefault("Path")).OfType<string>()
            : text.Split('\n').Select(line => SolutionProject.Match(line.Trim())).Where(match => match.Success).Select(match => match.Groups["path"].Value);

        // Each as the tree spells it, '..' resolved, so the props looked for above it are the directories it is in; one outside
        // the tree is no part of it to read.
        return named
            .Select(path => Path.GetRelativePath(treeRoot, Path.GetFullPath(Path.Combine(treeRoot, directory, path.Replace('\\', '/')))).Replace('\\', '/'))
            .Where(path => IsProject(path) && !path.StartsWith("../", StringComparison.Ordinal) && path != ".." && !Path.IsPathRooted(path));
    }

    /// <summary>
    /// The properties that put a project's output somewhere other than where its assembly's name, its configuration and its
    /// frameworks say: an artifacts layout of its own, an output path of its own, or a runtime its pivot names after them.
    /// A project setting any is left out, where a guess would be a build that never passes.
    /// </summary>
    private static readonly string[] Placing = ["ArtifactsPivots", "ArtifactsProjectName", "OutputPath", "BaseOutputPath", "RuntimeIdentifier", "UseArtifactsOutput"];

    /// <summary>
    /// The outputs one project's build leaves, as the SDK's artifacts layout names them: its pivot the configuration, then
    /// <c>_&lt;framework&gt;</c> wherever <c>TargetFrameworks</c> is set and the build is of one framework - each of them
    /// for a project building them all, the one <c>TargetFramework</c> names where it names one beside them. None where
    /// any of it cannot be read as written.
    /// </summary>
    private static IEnumerable<string> OutputsOf(IFileSystem fileSystem, string treeRoot, string project)
    {
        var text = Read(fileSystem, Path.Combine(treeRoot, project));

        if (text is null)
        {
            return [];
        }

        // A file only an evaluation could read - one that imports another or chooses between groups - says nothing here.
        if (Properties(text) is not { } own || NearestProps(fileSystem, treeRoot, project) is not { } inherited)
        {
            return [];
        }

        // The project's own setting over the props', as MSBuild evaluates the props first; a value set twice, under a
        // condition, or through another property is one only an evaluation could read.
        bool TryRead(string key, out string? value)
        {
            var found = own.TryGetValue(key, out value) || inherited.TryGetValue(key, out value);

            if (!found)
            {
                value = null;
                return true;
            }

            return value is not null && !value.Contains("$(", StringComparison.Ordinal);
        }

        if (Placing.Any(key => !TryRead(key, out var placed) || (placed is { Length: > 0 } && !(key == "UseArtifactsOutput" && string.Equals(placed, "true", StringComparison.OrdinalIgnoreCase)))))
        {
            return [];
        }

        var name = Path.GetFileNameWithoutExtension(project);

        if (!TryRead("AssemblyName", out var assembly) || !TryRead("TargetFramework", out var framework) || !TryRead("TargetFrameworks", out var frameworks))
        {
            return [];
        }

        assembly = assembly is { Length: > 0 } ? assembly : name;

        // A program built for .NET Framework is its .exe alone, where every other build leaves its .dll: one is left out
        // rather than named by an extension it may not have.
        if (!TryRead("OutputType", out var outputType) || (outputType is { Length: > 0 } && !string.Equals(outputType, "Library", StringComparison.OrdinalIgnoreCase) && FrameworksBuilt(framework, frameworks).Any(IsNetFramework)))
        {
            return [];
        }

        if (frameworks is not { Length: > 0 })
        {
            return [DotnetAdapter.AssemblyOutput(name, assembly, null)];
        }

        if (framework is { Length: > 0 })
        {
            return [DotnetAdapter.AssemblyOutput(name, assembly, framework)];
        }

        return frameworks
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(each => DotnetAdapter.AssemblyOutput(name, assembly, each));
    }

    /// <summary>
    /// The properties of the <c>Directory.Build.props</c> MSBuild imports for <paramref name="project"/>: the nearest in its
    /// directory or one above it, up to the tree's root; none where there is none, and <see langword="null"/> where it
    /// cannot be read as written (<see cref="Properties"/>).
    /// </summary>
    private static IReadOnlyDictionary<string, string?>? NearestProps(IFileSystem fileSystem, string treeRoot, string project)
    {
        for (var directory = Path.GetDirectoryName(project) ?? string.Empty; ; directory = Path.GetDirectoryName(directory) ?? string.Empty)
        {
            var path = Path.Combine(treeRoot, directory, BuildProps);

            if (fileSystem.FileExists(path))
            {
                return Read(fileSystem, path) is { } text ? Properties(text) : null;
            }

            if (directory.Length == 0)
            {
                return new Dictionary<string, string?>();
            }
        }
    }

    /// <summary>
    /// Each property a file sets in a <c>PropertyGroup</c>, by name: its value where it is set once, unconditioned, as
    /// text; <see langword="null"/> where only an evaluation could say what it is - set more than once, under a condition
    /// of its own or its group's, or holding elements. <see langword="null"/> where the file is not one to read so: it
    /// does not read as XML, or it imports another file or chooses between groups (<c>Import</c>, <c>Choose</c>), whose
    /// properties only an evaluation reaches.
    /// </summary>
    private static Dictionary<string, string?>? Properties(string text)
    {
        if (Document(text)?.Root is not { } root || root.Descendants().Any(element => element.Name.LocalName is "Import" or "Choose"))
        {
            return null;
        }

        var properties = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in root.Elements().Where(element => element.Name.LocalName == "PropertyGroup"))
        {
            var conditioned = group.Attributes().Any(attribute => attribute.Name.LocalName == "Condition");

            foreach (var property in group.Elements())
            {
                var key = property.Name.LocalName;
                var plain = !conditioned && !property.HasElements && !property.Attributes().Any(attribute => attribute.Name.LocalName == "Condition");

                properties[key] = properties.ContainsKey(key) || !plain ? null : property.Value.Trim();
            }
        }

        return properties;
    }
    /// <summary>Each element of <paramref name="name"/> in a file, as its attributes; none where it does not read as XML.</summary>
    private static IEnumerable<Dictionary<string, string>> Elements(string text, string name)
        => Document(text)?.Descendants().Where(element => element.Name.LocalName == name).Select(element => element.Attributes()
            .GroupBy(attribute => attribute.Name.LocalName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Value, StringComparer.OrdinalIgnoreCase)) ?? [];

    /// <summary>The frameworks a build of the project builds: the one TargetFramework names, else each of TargetFrameworks.</summary>
    private static IEnumerable<string> FrameworksBuilt(string? framework, string? frameworks)
        => framework is { Length: > 0 } ? [framework] : (frameworks ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Whether <paramref name="framework"/> is a .NET Framework one: <c>net</c> and its version's digits alone, as <c>net48</c>.</summary>
    private static bool IsNetFramework(string framework)
        => framework.Length > 3 && framework.StartsWith("net", StringComparison.OrdinalIgnoreCase) && framework[3..].All(char.IsAsciiDigit);

    /// <summary>A file's XML, or <see langword="null"/> where it does not read as XML.</summary>
    private static XDocument? Document(string text)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), Settings);

            return XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return null;
        }
    }
    /// <summary>A file's text, or <see langword="null"/> where it is not there or cannot be read.</summary>
    private static string? Read(IFileSystem fileSystem, string path)
    {
        try
        {
            return fileSystem.FileExists(path) ? fileSystem.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsProject(string path)
        => ProjectExtensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    /// <summary>Read as MSBuild's files are: no document type, nothing fetched.</summary>
    private static readonly XmlReaderSettings Settings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true };
}
