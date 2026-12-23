using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.Execution;
using DssHarness.Core.Projects;

namespace DssHarness.Core.Build;

/// <summary>
/// What a build gives a project's properties beside the files of its tree: what MSBuild hands a project itself - the
/// configuration it builds, what a solution maps it to and says of itself, the framework of an inner build, the project's own
/// name - and what the files a build evaluates beyond the tree define (<see cref="MSBuildBeyond"/>). The one list of them, gone
/// through only where a read of the environment, or a file imported (<see cref="MadeImports"/>), is by a name made of
/// properties (<see cref="MadeVariables.Asks"/>): each such property is of every value told here besides those the tree's files
/// write, and one given a value nothing tells here is none that is told.
/// </summary>
/// <remarks>
/// Read of MSBuild's source (dotnet/msbuild main): a solution's build hands each project <c>Configuration</c> and
/// <c>Platform</c> as it maps them, and its own name and place (src/Build/Construction/Solution/SolutionProjectGenerator.cs),
/// <c>Any CPU</c> as <c>AnyCPU</c> (<c>ProjectConfigurationInSolution.cs</c>); the project of a solution itself is that file's
/// with <c>.metaproj</c> after it; and a project of several <c>TargetFrameworks</c> is built once for each, as its
/// <c>TargetFramework</c> (<c>Microsoft.Common.CrossTargeting.targets</c>), and one whose platform its reference's decides as one
/// of its <c>Platforms</c>.
/// </remarks>
internal static class MSBuildGlobals
{
    /// <summary>The property <c>--configuration</c> sets, over every file's.</summary>
    public const string Configuration = "Configuration";

    /// <summary>The property a solution's platform is handed on as.</summary>
    public const string Platform = "Platform";

    /// <summary>The platform of a solution that a project is handed as <see cref="AnyPlatformOfProjects"/>.</summary>
    private const string AnyPlatform = "Any CPU";

    /// <summary>What a project is handed for <see cref="AnyPlatform"/>.</summary>
    private const string AnyPlatformOfProjects = "AnyCPU";

    /// <summary>The properties MSBuild sets itself whose names do not begin with its own.</summary>
    private static readonly string[] Reserved = ["OS", "RoslynTargetsPath", "VisualStudioVersion"];

    /// <summary>Each property a project is built by each item of another of, with that other.</summary>
    public static IReadOnlyList<(string Name, string List)> Items { get; } = [("TargetFramework", "TargetFrameworks"), (Platform, "Platforms")];

    /// <summary>What a solution's build hands each project of the solution, by the solution's own path, whole.</summary>
    private static IReadOnlyList<(string Name, Func<string, string> Value)> OfSolution { get; } =
    [
        ("BuildingSolutionFile", _ => "true"),
        ("SolutionDir", solution => Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(solution) ?? string.Empty) + Path.DirectorySeparatorChar),
        ("SolutionExt", solution => Path.GetExtension(solution)),
        ("SolutionFileName", solution => Path.GetFileName(solution)),
        ("SolutionName", solution => Path.GetFileNameWithoutExtension(solution)),
        ("SolutionPath", solution => solution),
    ];

    /// <summary>Whether what the toolset's own targets hand a project of the property <paramref name="name"/> is told here, whatever they write it as.</summary>
    /// <param name="name">The property's name.</param>
    public static bool Handed(string name) => Same(name, Configuration) || Items.Any(item => Same(name, item.Name));

    /// <summary>Whether MSBuild itself gives the property <paramref name="name"/> a value, or can, whatever a file says of it.</summary>
    /// <param name="name">The property's name.</param>
    public static bool IsReserved(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || Reserved.Any(reserved => Same(reserved, name));
    }

    /// <summary>Whether MSBuild itself gives the property <paramref name="name"/> a value nothing here tells: any it does but the project's own place.</summary>
    /// <param name="name">The property's name.</param>
    public static bool IsUntold(string name) => IsReserved(name) && !CSharpPropertyPass.ProjectOwn.Any(own => Same(own.Name, name));

    /// <summary>Whether a build can give the property <paramref name="name"/> a value beside what the tree's files write for it: MSBuild itself, a solution's build or an inner one.</summary>
    /// <param name="name">The property's name.</param>
    public static bool Gives(string name) => IsReserved(name) || Handed(name) || OfSolution.Any(own => Same(own.Name, name));

    /// <summary>Whether a file's text is a solution's that is no XML, which names no property by what stands before an <c>=</c>.</summary>
    /// <param name="text">The file's text.</param>
    public static bool IsSolution(string text)
        => text.AsSpan().TrimStart().StartsWith("Microsoft Visual Studio Solution File", StringComparison.Ordinal);

    /// <summary>
    /// Adds what the text of a solution says each project is built as - each configuration and platform a line of it gives
    /// one, or the solution itself (<c>{project}.Debug|x64.ActiveCfg = Release|Any CPU</c>). Any other text says none, nor does
    /// one of the XML format, whose elements do (<see cref="Mapped"/>). A step a line.
    /// </summary>
    /// <param name="text">The file's text.</param>
    /// <param name="given">What the properties are given.</param>
    public static void Solution(string text, MadeValues given)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(given);

        if (!IsSolution(text))
        {
            return;
        }

        foreach (var line in Work.Each(text.Split('\n')))
        {
            if (line.IndexOf('=', StringComparison.Ordinal) is >= 0 and var at && line[(at + 1)..].Trim().Split('|') is [var configuration, var platform])
            {
                Mapped(given, Configuration, configuration);
                Mapped(given, Platform, platform);
            }
        }
    }

    /// <summary>Adds a configuration or a platform a solution names, as the solution's own project has it and as it is handed to one of its projects.</summary>
    /// <param name="given">What the properties are given.</param>
    /// <param name="name">Which of the two it is.</param>
    /// <param name="value">Its name, as the solution writes it.</param>
    public static void Mapped(MadeValues given, string name, string value)
    {
        ArgumentNullException.ThrowIfNull(given);
        ArgumentNullException.ThrowIfNull(value);

        given.Give(name, new(MadeText.Writes(value)));

        if (name == Platform && Same(value, AnyPlatform))
        {
            given.Give(name, new(MadeText.Writes(AnyPlatformOfProjects)));
        }
    }

    /// <summary>
    /// Adds what a build gives each project of the tree beside what its files do: what its command line and MSBuild hand it,
    /// and what the files it evaluates beyond the tree define (<see cref="MSBuildBeyond.Read"/>). Answers why not all of those
    /// could be read, where so: what they define is then not known, and no property is told.
    /// </summary>
    /// <param name="made">The tree's reads, with what its files give each property.</param>
    /// <param name="handed">Each property the build's command line gives every project, with its value; none of one it gives none.</param>
    /// <param name="isProject">Whether a file is one MSBuild builds, by its name.</param>
    /// <param name="place">Where the build runs.</param>
    public static string? Give(MadeVariables made, IEnumerable<(string Name, string? Value)> handed, Func<string, bool> isProject, MSBuildPlace place)
    {
        ArgumentNullException.ThrowIfNull(made);
        ArgumentNullException.ThrowIfNull(handed);
        ArgumentNullException.ThrowIfNull(isProject);
        ArgumentNullException.ThrowIfNull(place);

        var projects = new List<string>();

        foreach (var (name, value) in handed)
        {
            if (value is { Length: > 0 })
            {
                made.Given.Give(name, new(MadeText.Writes(value)));
            }
        }

        foreach (var file in Work.Each(made.Files.Where(isProject)))
        {
            var solution = SolutionFile.IsSolution(file);

            foreach (var (name, value) in solution ? OfSolution : [])
            {
                made.Given.Give(name, new(MadeText.Writes(value(file))));
            }

            if (solution)
            {
                // The one a solution's own project has where the build is asked for none.
                Mapped(made.Given, Platform, AnyPlatform);
            }
            else
            {
                projects.Add(file);
            }

            foreach (var (name, value) in CSharpPropertyPass.ProjectOwn)
            {
                made.Given.Give(name, new(MadeText.Writes(value(solution ? file + ".metaproj" : file))));
            }
        }

        return MSBuildBeyond.Read(made, projects, place);
    }

    /// <summary>Whether two names are of one property, as MSBuild compares them.</summary>
    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}
