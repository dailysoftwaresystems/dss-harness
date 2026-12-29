using System.Xml;
using System.Xml.Linq;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Build;

/// <summary>
/// The commands of a project's own that a build CMake generates for Visual Studio runs, as its project files say them: one <c>CustomBuild</c> each, with what it takes in, what it runs and what it makes,
/// for each configuration by itself; and what runs before and after a build and a link, with the files a link names. What the build compiles is not read here.
/// </summary>
internal static class VisualStudioSteps
{
    /// <summary>The file a step of CMake's own makes, by which each project of the build has CMake configure again.</summary>
    private const string Stamp = "generate.stamp";

    /// <summary>The ending of the file CMake stands in a command's place where it has no source among what it takes in; no file is there.</summary>
    private const string StandsIn = ".rule";

    /// <summary>What a command that CMake has say what it read, only as it ran, holds (<c>DEPFILE</c>).</summary>
    private const string Transforms = "cmake_transform_depfile";

    /// <summary>Whether <paramref name="generator"/> is one of Visual Studio's.</summary>
    /// <param name="generator">The generator, as CMake's cache names it.</param>
    internal static bool Generates(string? generator) => generator?.StartsWith("Visual Studio ", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Each command of the project's own that the build in <paramref name="directory"/> runs, as ninja's manifest would say it (<see cref="OwnSteps.Rule"/>), of every configuration the build has: which of
    /// them a leg builds is no matter for what may be taken in. And the first target whose project is not where CMake writes one of C or C++, by its directory's name - one of another language's, one a project
    /// takes in as it is, or one whose directory has a short name of CMake's - so what its commands are is not told; null where each was read.
    /// </summary>
    /// <param name="fileSystem">Reads what CMake generated.</param>
    /// <param name="directory">A directory CMake generated Visual Studio's projects in, whole.</param>
    /// <exception cref="IOException">What CMake generated could not be read, or is not as it is known to be.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    internal static (IReadOnlyList<NinjaEdge> Edges, string? NotRead) EdgesIn(IFileSystem fileSystem, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var targets = MakeCompiles.TargetsOf(directory);

        if (!fileSystem.IsFileOrUnlooked(targets))
        {
            throw new IOException($"'{targets}' is not there, by which CMake says what the build makes.");
        }

        // CMake names each target's own directory, <where it is built>/CMakeFiles/<target>.dir; its project stands where it is built.
        var edges = new List<NinjaEdge>();
        string? notRead = null;

        foreach (var target in Work.Each(MakeCompiles.TargetsIn(fileSystem, directory)))
        {
            var project = SpeltPath.WholeOrThrow($"../../{Path.GetFileNameWithoutExtension(target)}.vcxproj", target);

            if (fileSystem.IsFileOrUnlooked(project))
            {
                edges.AddRange(StepsOf(project, fileSystem.ReadAllText(project)));
            }
            else
            {
                notRead ??= Path.GetFileNameWithoutExtension(target);
            }
        }

        return (edges, notRead);
    }

    /// <summary>Each project of C or C++ the build in <paramref name="directory"/> has, with its own commands apart from what its link names (<see cref="VisualStudioRecords"/>): of any other nothing is said here (<see cref="EdgesIn"/>).</summary>
    /// <param name="fileSystem">Reads what CMake generated.</param>
    /// <param name="directory">A directory CMake generated Visual Studio's projects in, whole.</param>
    /// <exception cref="IOException">What CMake generated could not be read, or is not as it is known to be.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    internal static IEnumerable<VisualStudioProject> ProjectsIn(IFileSystem fileSystem, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        foreach (var project in Work.Each(MakeCompiles.TargetsIn(fileSystem, directory)).Select(target => SpeltPath.WholeOrThrow($"../../{Path.GetFileNameWithoutExtension(target)}.vcxproj", target)).Where(fileSystem.IsFileOrUnlooked))
        {
            var text = fileSystem.ReadAllText(project);
            var document = Read(project, text);
            var from = Path.GetDirectoryName(project)!;

            // A path of its own is from where it stands, and a step's may stand in another directory than the build's.
            yield return new(
                Path.GetFileNameWithoutExtension(project),
                from,
                [.. StepsOf(project, text, isLinkSaid: true).Select(step => step with { Outputs = Whole(step.Outputs), Inputs = Whole(step.Inputs) })],
                MadeBy(document),
                [.. document.Descendants().Where(element => element.Name.LocalName == "IntDir").Select(element => element.Value.Trim()).Where(value => value.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
                document.Descendants().Any(element => element.Name.LocalName == "ConfigurationType" && element.Value.Trim() == "Application"));

            IReadOnlyList<string> Whole(IReadOnlyList<string> paths) => [.. paths.Select(path => SpeltPath.Whole(path, from) ?? path)];
        }
    }

    private static XDocument Read(string project, string text)
    {
        try
        {
            using var reader = MSBuildXml.Reader(new StringReader(text));
            return XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new IOException($"'{project}' is no project Visual Studio reads: {ex.Message}", ex);
        }
    }

    /// <summary>What a project makes, by each configuration.</summary>
    private static List<string> MadeBy(XDocument document)
        => [.. document.Descendants().Where(element => element.Name.LocalName is "OutDir" or "TargetName" or "TargetExt")
            .GroupBy(element => element.Attribute("Condition")?.Value ?? string.Empty, StringComparer.Ordinal)
            .Select(one => one.ToLookup(element => element.Name.LocalName, element => element.Value.Trim(), StringComparer.Ordinal))
            .Select(one => one["OutDir"].LastOrDefault() is { Length: > 0 } directory && one["TargetName"].LastOrDefault() is { Length: > 0 } name ? directory + name + one["TargetExt"].LastOrDefault() : null)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)];

    /// <summary>The commands of a project; what its link and its library name too, but where <paramref name="isLinkSaid"/>.</summary>
    private static IEnumerable<NinjaEdge> StepsOf(string project, string text, bool isLinkSaid = false)
    {
        var document = Read(project, text);

        // Which what runs beside its link may name and takes in no more for it.
        var makes = MadeBy(document);

        foreach (var step in document.Descendants().Where(element => element.Name.LocalName is "PreBuildEvent" or "PreLinkEvent" or "PostBuildEvent" || (!isLinkSaid && element.Name.LocalName is ("Link" or "Lib"))))
        {
            yield return new NinjaEdge(OwnSteps.Rule, makes, [.. Listed(step, "AdditionalDependencies"), .. Listed(step, "ModuleDefinitionFile")], null, null, CommandOf(step));
        }

        foreach (var step in Work.Each(document.Descendants()).Where(element => element.Name.LocalName == "CustomBuild" && element.Attribute("Include") is not null))
        {
            var outputs = Listed(step, "Outputs");

            if (outputs.Any(output => Path.GetFileName(output) == Stamp))
            {
                continue;
            }

            var source = step.Attribute("Include")!.Value;

            var command = CommandOf(step);

            yield return new NinjaEdge(
                OwnSteps.Rule,
                outputs,
                [.. Listed(step, "AdditionalInputs").Concat(source.EndsWith(StandsIn, StringComparison.OrdinalIgnoreCase) ? [] : [source]).Distinct(StringComparer.Ordinal)],
                source,
                command.Contains(Transforms, StringComparison.Ordinal) ? "msvc" : null,
                command);
        }
    }

    private static string CommandOf(XElement step)
        => string.Join('\n', step.Elements().Where(element => element.Name.LocalName == "Command").Select(element => element.Value).Distinct(StringComparer.Ordinal));

    /// <summary>What every configuration's <paramref name="name"/> of <paramref name="step"/> lists, each once; what it takes over from elsewhere, <c>%(...)</c>, is no path.</summary>
    private static List<string> Listed(XElement step, string name)
        => [.. step.Elements().Where(element => element.Name.LocalName == name)
            .SelectMany(element => element.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(path => !path.StartsWith("%(", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)];
}
