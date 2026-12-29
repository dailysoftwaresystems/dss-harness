using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The file-based C# apps: a <c>.cs</c> that is its own project, as <c>dotnet run app.cs</c> runs one, with no project file. The one owner of which file is one
/// (<see cref="DirectivesOf"/>), and of the project the SDK makes of it, which is no file of the disk: asked of the SDK itself, by the question its own language
/// server puts (<c>dotnet run-api</c>), and handed to the program C#'s projects are asked of MSBuild through (<see cref="CSharpBuildTool"/>), which evaluates it from its text.
/// </summary>
/// <param name="runner">Starts <c>dotnet</c>.</param>
/// <param name="fileSystem">Looks whether a file stands where the SDK names the project.</param>
/// <param name="environment">The variables every child of C#'s toolchain has.</param>
internal sealed class CSharpApps(IProcessRunner runner, IFileSystem fileSystem, IReadOnlyDictionary<string, string?> environment)
{
    /// <summary>The ending of an app's file.</summary>
    private const string Ending = ".cs";

    /// <summary>The metadata by which the SDK says which app a reference a <c>#:ref</c> line writes is to.</summary>
    private const string Referred = "FileBasedProgramsFromRefDirective";

    /// <summary>The metadata by which the SDK says that a <c>#:include</c> line, of the app's file or of one it includes, names a source.</summary>
    private const string Taken = "FileBasedProgramsFromIncludeDirective";

    /// <summary>The property of an app's project that says where it is built, by the SDK: 11's and later, then 10's.</summary>
    private static readonly string[] Places = ["FileBasedAppArtifactsPath", "ArtifactsPath"];

    /// <summary>The folder of the isolation's caches its apps are built in, where a child may not write the user's own.</summary>
    private const string IsolatedPlace = "dotnet-runfile";

    /// <summary>The home of the .NET CLI the SDK is asked in, below the folder the tool's children write: its first command writes marks there, which the account's own is spared.</summary>
    private const string Home = "dssharness-dotnet-home";

    /// <summary>The parse of an app's first lines, as the SDK reads its directives.</summary>
    private static readonly CSharpParseOptions Reading = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview).WithFeatures([KeyValuePair.Create("FileBasedProgram", "true")]);

    /// <summary>What the SDK last made of each app, by its file's full path.</summary>
    private readonly ConcurrentDictionary<string, CSharpApp> _made = new(StringComparer.Ordinal);

    /// <summary>The same, by the path MSBuild knows its project by.</summary>
    private readonly ConcurrentDictionary<string, CSharpApp> _named = new(StringComparer.Ordinal);

    /// <summary>What was asked of an app and is not taken yet (<see cref="TakeAsync"/>).</summary>
    private readonly ConcurrentDictionary<string, (CSharpApp? App, string? Why)> _asked = new(StringComparer.Ordinal);

    /// <summary>Whether <paramref name="project"/>, the path of a project of a tree, is an app's: a C# file, where every other is a project file.</summary>
    public static bool Is(string project) => project.EndsWith(Ending, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The digest of the lines by which <paramref name="text"/>, a C# file's, says how it is built (<c>#:project</c>, <c>#:package</c>, <c>#:property</c>, <c>#:sdk</c>
    /// and whatever others the SDK takes), where it is an app of its own: it has one before its first word of code, or begins with <c>#!</c>. Null of any other file. The compiler's own reading
    /// of what stands before that word, so none in a comment or a text is taken for one; made of a file alone that has a line of the two forms.
    /// </summary>
    public static string? DirectivesOf(CodeText text)
        => LinesOf(text) is { } lines ? FileContentHash.OfText(string.Join('\n', lines.Select(line => line.Text))) : null;

    /// <summary>Whether one of <paramref name="files"/>, C# files by their full paths, is an app, read in turn up to the first; one that is not there, or cannot be read, is none.</summary>
    public static async Task<bool> AnyAsync(IFileSystem fileSystem, IEnumerable<string> files, CancellationToken cancellationToken)
    {
        foreach (var file in files)
        {
            Work.Step();

            try
            {
                if (fileSystem.StandingOf(file) is not { } standing)
                {
                    continue;
                }

                using var decoded = await CodeFileText.DecodeAsync(fileSystem, file, standing.Length, cancellationToken).ConfigureAwait(false);

                if (decoded.IsRead && DirectivesOf(decoded.Text) is not null)
                {
                    return true;
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
            }
        }

        return false;
    }

    /// <summary>Those lines, each with where it begins in the text; none of an app that begins with <c>#!</c> alone. Null of a file that is no app.</summary>
    private static IReadOnlyList<(int At, string Text)>? LinesOf(CodeText text)
    {
        if (text.Length > int.MaxValue || !Work.Each(text.Lines).Index().Any(line => (line.Index == 0 && line.Item.StartsWith("#!", StringComparison.Ordinal)) || line.Item.AsSpan().TrimStart().StartsWith("#:", StringComparison.Ordinal)))
        {
            return null;
        }

        var leading = SyntaxFactory.CreateTokenParser(new CodeSourceText(text), Reading).ParseLeadingTrivia().Token.LeadingTrivia;
        var said = leading.Where(trivia => trivia.IsKind(SyntaxKind.IgnoredDirectiveTrivia)).Select(trivia => (trivia.SpanStart, trivia.ToFullString().Trim())).ToList();
        return said.Count > 0 || leading.Any(SyntaxKind.ShebangDirectiveTrivia) ? said : null;
    }

    /// <summary>
    /// <paramref name="extract"/>, of the C# file at <paramref name="path"/>, with the project it is of its own where it is an app: a project node of the whole file, whose code is that file alone; each project a
    /// <c>#:project</c> line names, by its file; and an import of each file a build looks for in the app's folder and above it, as a project file's are, but the response file, which <c>dotnet</c> reads for none. One named by its folder is any there, which its build tells.
    /// </summary>
    public static FileExtract Projected(FileExtract extract, string path, CodeText text)
    {
        const string Referring = "#:project";

        if (LinesOf(text) is not { } said)
        {
            return extract;
        }

        var (name, id, lines) = (CodeGraphIds.FileName(path), MsbuildExtractor.ProjectId(path), text.LineIndex);
        var files = new ProjectFiles(path, lines.Count);
        files.Find([], [.. UpwardLookups.AboveProject.Where(file => file != MSBuildResponseFiles.AboveName)]);
        var named = said.Where(line => line.Text.StartsWith(Referring, StringComparison.Ordinal))
            .Select(line => (Line: lines.LineAt(line.At), File: MSBuildPaths.Forward(line.Text[Referring.Length..].Trim()))).ToList();
        var projects = named.Where(project => project.File.EndsWith("proj", StringComparison.OrdinalIgnoreCase)).ToList();

        return extract with
        {
            Nodes = [.. extract.Nodes, new ExtractNode(id, CodeNodeKinds.Project, name, path, 1, Math.Max(lines.Count, 1), name)],
            References = [.. extract.References, .. projects.Select(project => new ExtractReference(id, CodeEdgeKinds.ProjectReference, project.File[(project.File.LastIndexOf('/') + 1)..], project.Line))],
            Imports = [.. extract.Imports, .. files.Imports],
            Code = new ExtractCode([CSharpExtractor.Name], [new ExtractCodeStep([name])]) { Alone = true },
            ProjectsUnseen = projects.Count < named.Count,
        };
    }

    /// <summary>The path MSBuild knows the project at <paramref name="project"/> by: an app's as the SDK last named it, any other's its own.</summary>
    public string Named(string project) => _made.TryGetValue(project, out var app) ? app.Path : project;

    /// <summary>The app whose project MSBuild knows by <paramref name="path"/>; null where it is a file's.</summary>
    public CSharpApp? At(string path) => _named.GetValueOrDefault(path);

    /// <summary>
    /// The names a restore writes the files of the project at <paramref name="project"/> by: its file's, and of an app each an SDK names its project by - which of them its own does no
    /// path says, and a file of another is never there.
    /// </summary>
    public static IReadOnlyList<string> NamesOf(string project)
        => Is(project) ? [.. new[] { project, project[..^Ending.Length] }.Select(named => Path.GetFileName(named) + CSharpResolver.ProjectFileEnding)] : [Path.GetFileName(project)];

    /// <summary>Whether <paramref name="path"/> is one an SDK knows the project of the app at <paramref name="project"/> by (<see cref="NamesOf"/>); never of a project that is a file.</summary>
    public static bool IsProjectOf(string project, string path)
        => Is(project) && NamesOf(project).Contains(Path.GetFileName(path), StringComparer.Ordinal) && Path.GetDirectoryName(path) == Path.GetDirectoryName(project);

    /// <summary>Asks the SDK anew what project the app at <paramref name="file"/> is, kept for the next <see cref="TakeAsync"/>; or why it makes none.</summary>
    public async Task<(CSharpApp? App, string? Why)> AskAsync(string file, CancellationToken cancellationToken)
        => _asked[file] = await MadeAsync(file, cancellationToken).ConfigureAwait(false);

    /// <summary>What was last asked of the app at <paramref name="file"/> (<see cref="AskAsync"/>), once; asked now where nothing was.</summary>
    public async Task<(CSharpApp? App, string? Why)> TakeAsync(string file, CancellationToken cancellationToken)
        => _asked.TryRemove(file, out var asked) ? asked : await MadeAsync(file, cancellationToken).ConfigureAwait(false);

    /// <summary>The project the SDK makes of the app at <paramref name="file"/>, with that of each app it refers to, at any remove, each asked once.</summary>
    private async Task<(CSharpApp? App, string? Why)> MadeAsync(string file, CancellationToken cancellationToken)
    {
        var projects = new List<CSharpAppProject>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { file };
        var open = new Queue<string>([file]);
        IReadOnlyList<string> placed = [];

        while (open.TryDequeue(out var at))
        {
            Work.Step();
            var (project, refers, place, why) = await SaidAsync(at, cancellationToken).ConfigureAwait(false);

            if (project is null)
            {
                _made.TryRemove(file, out _);
                return (null, at == file ? why : $"'{at}', which it refers to: {why}");
            }

            placed = projects.Count == 0 ? place : placed;
            projects.Add(project);

            foreach (var other in refers.Where(seen.Add))
            {
                open.Enqueue(other);
            }
        }

        var app = new CSharpApp(projects) { Placed = placed };
        _made[file] = app;
        _named[app.Path] = app;
        return (app, null);
    }

    /// <summary>What the SDK answers of the one app at <paramref name="file"/>: its project, the apps it refers to, what a restore is given to build it where it is built; or why it answers none.</summary>
    private async Task<(CSharpAppProject? Project, IReadOnlyList<string> Refers, IReadOnlyList<string> Placed, string? Why)> SaidAsync(string file, CancellationToken cancellationToken)
    {
        var (result, failed) = await ResolverChildren.RunAsync(
            runner,
            new ProcessRequest
            {
                FileName = CSharpProjects.Dotnet,
                Arguments = ["run-api"],
                WorkingDirectory = Path.GetDirectoryName(file),
                StandardInput = ChildInput.Of(new JsonObject { ["$type"] = "GetProject", ["EntryPointFileFullPath"] = file }.ToText() + "\n"),
                Environment = new Dictionary<string, string?>(environment) { [DotnetHome.Variable] = Path.Combine(GraphToolchain.WrittenIn(fileSystem).Path, Home), ["DOTNET_NOLOGO"] = "1" },
            },
            cancellationToken).ConfigureAwait(false);

        if (failed is not null || result is null)
        {
            return None($"the SDK did not say which project it is: {failed}");
        }

        try
        {
            var said = JsonDepth.ParseDocument(result.StandardOutput).RootElement;

            if (Text(said, "Message") is { } message)
            {
                return None($"the SDK makes no project of it: {message.TrimEnd('.')}");
            }

            if (Text(said, "Content") is not { } content)
            {
                return None("the SDK's answer names no project");
            }

            // Each is what a build of it stops at, before it compiles anything.
            if (said.TryGetProperty("Diagnostics", out var diagnostics) && diagnostics.ValueKind == JsonValueKind.Array && diagnostics.GetArrayLength() > 0)
            {
                return None($"the SDK builds no project of it: {ReportText.Apart(diagnostics.EnumerateArray().Select(Said).Distinct(StringComparer.Ordinal))}");
            }

            // Before 11 the answer holds no path: the SDK then names the project as the app, without its ending.
            var path = Text(said, "ProjectPath") ?? Path.ChangeExtension(file, CSharpResolver.ProjectFileEnding);

            if (fileSystem.StandsAtNameOrUnlooked(path))
            {
                return None($"the SDK names its project '{Path.GetFileName(path)}', which stands beside it as a file");
            }

            var project = XDocument.Parse(content, LoadOptions.PreserveWhitespace);
            var refers = project.Descendants("ProjectReference").Select(reference => reference.Attribute(Referred)?.Value).OfType<string>().ToList();
            IReadOnlyList<string> placed = [];

            // A child held inside the isolation writes no folder of the user's, where the SDK builds an app: one of the isolation's own then.
            if (GraphToolchain.Current?.Packages?.Isolated is { } isolated
                && Places.SelectMany(name => project.Descendants(name)).FirstOrDefault() is { } place)
            {
                place.Value = Path.Combine(Path.GetDirectoryName(isolated)!, IsolatedPlace, Path.GetFileName(Path.TrimEndingDirectorySeparator(place.Value)));
                placed = [MSBuildResponseFiles.Set(place.Name.LocalName, place.Value)];
            }

            var includes = project.Descendants("Compile").Where(source => source.Attribute(Taken) is not null).Select(source => source.Attribute("Include")?.Value).OfType<string>().ToList();
            return (new CSharpAppProject(file, path, placed.Count == 0 ? content : project.ToString(SaveOptions.DisableFormatting)) { Includes = includes }, refers, placed, null);
        }
        catch (Exception ex) when (ex is JsonException or XmlException)
        {
            return None($"the SDK's answer of its project does not read: {ex.Message.TrimEnd('.')}");
        }

        static (CSharpAppProject?, IReadOnlyList<string>, IReadOnlyList<string>, string?) None(string why) => (null, [], [], why);

        static string? Text(JsonPart of, string name) => of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        // A diagnostic, with the line it is at, counted from 1.
        string Said(JsonPart one)
        {
            var at = one.TryGetProperty("Location", out var location) && location.TryGetProperty("Span", out var span) && span.TryGetProperty("Start", out var start) && start.TryGetProperty("Line", out var line)
                ? $"{Path.GetFileName(Text(location, "Path") ?? file)}({line.GetInt32() + 1}): "
                : string.Empty;
            return at + (Text(one, "Message") ?? "it says no word of why").TrimEnd('.');
        }
    }
}

/// <summary>The project of one app, as the SDK makes it.</summary>
/// <param name="File">The app's file, by its full path.</param>
/// <param name="Path">The path MSBuild knows the project by, where no file stands.</param>
/// <param name="Text">What it says.</param>
internal sealed record CSharpAppProject(string File, string Path, string Text)
{
    /// <summary>Each file its <c>#:include</c> lines name, and those of each file they take in, by its full path, one with a wildcard as it is written.</summary>
    public IReadOnlyList<string> Includes { get; init; } = [];
}

/// <summary>A file-based app as it is asked of MSBuild: its own project first, then each app's it refers to, at any remove.</summary>
/// <param name="Projects">The projects.</param>
internal sealed record CSharpApp(IReadOnlyList<CSharpAppProject> Projects)
{
    /// <summary>The path MSBuild knows its project by.</summary>
    public string Path => Projects[0].Path;

    /// <summary>What a restore of it is given beside, so that it writes where the project says it is built; none where that is where the SDK builds it.</summary>
    public IReadOnlyList<string> Placed { get; init; } = [];

    /// <summary><paramref name="read"/>, which names each project as MSBuild does, naming each app by its file.</summary>
    public CSharpProjectRead Of(CSharpProjectRead read)
    {
        var files = Projects.ToDictionary(project => project.Path, project => project.File, StringComparer.Ordinal);
        string FileOf(string path) => files.GetValueOrDefault(path, path);

        return read with
        {
            Project = FileOf(read.Project),
            Referred = [.. Projects.Skip(1).SelectMany(project => project.Includes.Prepend(project.File)).Distinct(StringComparer.Ordinal)],
            Builds = [.. read.Builds.Select(build => build with
            {
                References = [.. build.References.Select(reference => reference with { Project = reference.Project is { } of ? FileOf(of) : null })],
                ItemFiles = [.. build.ItemFiles.Select(file => new CSharpItemFile(FileOf(file.Path), file.DeclaredIn is { } by ? FileOf(by) : null))],
            })],
        };
    }
}
