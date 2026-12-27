using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Text;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What the generators of a project that compiles Razor files write of a version of the tree's files no disk holds: the build's
/// own compiler run over the build's command line as it runs for the tree (<see cref="CSharpProjects.GenerateAsync"/>), each file
/// the version holds otherwise given by a copy of the version's text, and each the version holds none of left out. A component
/// the version holds and the tree does not is compiled so, and each component whose markup names it binds to it. What the run
/// writes names each file where it stands in the tree, never the copy.
/// </summary>
/// <param name="projects">Runs a build's compiler.</param>
/// <param name="files">Reads the tree's files, and writes the copies.</param>
/// <param name="paths">How the tree's file system compares paths.</param>
/// <param name="texts">Each file of the version, by its full path, with its text; null of one it holds none of.</param>
/// <param name="place">The folder the copies and what the runs wrote are kept in, which no run writes and is its maker's to take away.</param>
/// <param name="running">The folder each run writes in, in a folder of its own.</param>
/// <param name="asGiven">Writes a text's paths of the tree as the tree is given (<see cref="CSharpCompilations.AsGiven"/>).</param>
/// <param name="tree">The tree's root.</param>
internal sealed class CSharpRazorVersion(CSharpProjects projects, IFileSystem files, StringComparer paths, IReadOnlyDictionary<string, string?> texts, string place, ToolFolder running, Func<string, string>? asGiven, string tree)
{
    private const string Additional = "/additionalfile:";

    /// <summary>What an analyzer configuration says of an additional file: the path its build gives it, by which Razor names its class.</summary>
    private const string TargetPath = "build_metadata.AdditionalFiles.TargetPath";

    private static readonly Regex Root = LinearRegex.Compile("^[ \\t]*build_property\\.RootNamespace[ \\t]*=[ \\t]*(?<name>[^\\s]*)[ \\t]*\\r?$", RegexOptions.Multiline);

    /// <summary>Each file of the version a run was given by a copy, with the copy: made once however many runs read it.</summary>
    private readonly Dictionary<string, string> _copies = new(paths);

    /// <summary>The files copied, each at the place its copy's folder is named by.</summary>
    private readonly List<string> _copied = [];

    private int _runs;

    /// <summary>The folder of the copies, each in a folder of its own under its own name, which Razor names a class by.</summary>
    private string Copies => Path.Combine(place, "texts");

    /// <summary>What the generators of <paramref name="build"/>, one of <paramref name="read"/>'s, write of the version.</summary>
    /// <param name="read">The project.</param>
    /// <param name="build">The build.</param>
    /// <param name="line">Its command line, as the compiler's parser read it.</param>
    /// <param name="added">The files the version holds that the build's command line does not name and its project's folder holds, by their full paths.</param>
    /// <param name="given">Each reference the run is given otherwise than the command line says (<see cref="CSharpProjects.GenerateAsync"/>).</param>
    /// <param name="cancellationToken">Stops the compiler.</param>
    public async Task<CSharpGenerated> OfAsync(CSharpProjectRead read, CSharpBuild build, CSharpCommandLineArguments line, IReadOnlyList<string> added, IReadOnlyDictionary<string, string?> given, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(read.Project)!;
        var run = Path.Combine(place, (_runs++).ToString(System.Globalization.CultureInfo.InvariantCulture));
        var named = line.SourceFiles.Select(source => Path.GetFullPath(source.Path)).Concat(line.AdditionalFiles.Select(file => Path.GetFullPath(file.Path))).Where(texts.ContainsKey).ToHashSet(paths);
        var arguments = new List<string>();
        var copied = new List<string>();

        foreach (var argument in build.Arguments)
        {
            Work.Step();
            var additional = argument.StartsWith(Additional, StringComparison.OrdinalIgnoreCase);
            var path = additional || !argument.StartsWith('/') || argument.AsSpan(1).Contains('/') ? FullOf((additional ? argument[Additional.Length..] : argument).Trim('"'), directory) : null;

            if (path is null || !named.Contains(path))
            {
                arguments.Add(argument);
            }
            else if (texts[path] is not null)
            {
                Give(path, additional);
            }
        }

        foreach (var path in added.Where(path => !named.Contains(path) && texts[path] is not null))
        {
            Give(path, CSharpRazor.Is(path));
        }

        files.CreateDirectory(run);

        if (copied.Count > 0)
        {
            var configuration = Path.Combine(run, "version.editorconfig");
            var said = SaidOf(line);
            Write(configuration, "is_global = true\n" + string.Concat(copied.Select(path =>
                $"\n[{Section(PathContainment.Forward(_copies[path]))}]\n{TargetPath} = {said.GetValueOrDefault(path) ?? Convert.ToBase64String(Encoding.UTF8.GetBytes(Path.GetRelativePath(directory, path)))}\n")));
            arguments.Add($"/analyzerconfig:\"{configuration}\"");
        }

        var made = await projects.GenerateAsync(read, build with { Arguments = arguments }, run, running.Below(Path.GetFileName(run)), given, asGiven, tree, cancellationToken).ConfigureAwait(false);

        foreach (var file in made.Files.Where(_ => copied.Count > 0))
        {
            Work.Step();

            if (CSharpCompilations.TextOf(files, file) is { } text && Placed(text) is var placed && placed != text)
            {
                Write(file, placed);
            }
        }

        return made with
        {
            Why = made.Why is { } why ? Placed(why) : null,
            Stopped = made.Stopped is { } stopped ? Placed(stopped) : null,
            Razor = CSharpRazor.SourcesOf(made.Files, file => CSharpCompilations.TextOf(files, file)),
        };

        void Give(string path, bool additional)
        {
            if (!_copies.TryGetValue(path, out var copy))
            {
                _copies[path] = copy = Path.Combine(Copies, _copied.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), Path.GetFileName(path));
                _copied.Add(path);
                Write(copy, texts[path]!);
            }

            // As the build's own compiler task gives one: a source bare, the value of a switch in its quotes.
            arguments.Add(additional ? $"{Additional}\"{copy}\"" : copy);

            if (additional)
            {
                copied.Add(path);
            }
        }
    }

    /// <summary>
    /// The whole name of the class a build of <paramref name="project"/>, whose command line is <paramref name="line"/>, compiles
    /// the Razor file at <paramref name="path"/> into, which none of its records says: as Razor names one, by the build's root
    /// namespace and the file's path from the project's folder.
    /// </summary>
    /// <param name="files">Reads the build's analyzer configurations, which say its root namespace.</param>
    /// <param name="project">The project's file, by its full path.</param>
    /// <param name="line">The command line, as the compiler's parser read it.</param>
    /// <param name="path">The file, by its full path.</param>
    public static string TypeOf(IFileSystem files, string project, CSharpCommandLineArguments line, string path)
    {
        var root = line.AnalyzerConfigPaths.Select(configuration => CSharpCompilations.TextOf(files, configuration)).OfType<string>()
            .Select(text => Root.Match(text)).FirstOrDefault(match => match.Success)?.Groups["name"].Value;
        return RazorExtractor.ClassAt(PathContainment.Forward(Path.GetRelativePath(Path.GetDirectoryName(project)!, path)), root);
    }

    /// <summary>The path the build gives each additional file its analyzer configurations say one of, as they write it, by the file's full path.</summary>
    private Dictionary<string, string> SaidOf(CSharpCommandLineArguments line)
    {
        var said = new Dictionary<string, string>(paths);

        foreach (var configuration in line.AnalyzerConfigPaths)
        {
            string? section = null;

            foreach (var row in (CSharpCompilations.TextOf(files, configuration) ?? string.Empty).Split('\n').Select(row => row.Trim()))
            {
                Work.Step();

                if (row is ['[', .., ']'])
                {
                    var named = Unsectioned(row[1..^1]);
                    section = Path.IsPathRooted(named) ? asGiven?.Invoke(Path.GetFullPath(named)) ?? Path.GetFullPath(named) : null;
                }
                else if (section is not null && row.StartsWith(TargetPath, StringComparison.OrdinalIgnoreCase) && row.IndexOf('=', StringComparison.Ordinal) is var at and > 0)
                {
                    said[section] = row[(at + 1)..].Trim();
                }
            }
        }

        return said;
    }

    /// <summary>
    /// <paramref name="path"/>, with <c>/</c> between, as an analyzer configuration's section names that one file: each
    /// character a section reads as a pattern's written after a <c>\</c>, as the SDK writes it.
    /// </summary>
    internal static string Section(string path)
    {
        var section = new StringBuilder(path.Length);

        foreach (var letter in path)
        {
            section.Append(Patterned.Contains(letter) ? "\\" : string.Empty).Append(letter);
        }

        return section.ToString();
    }

    /// <summary>The path the section <paramref name="section"/> names (<see cref="Section"/>): each character after a <c>\</c> a pattern is written with as it is.</summary>
    internal static string Unsectioned(string section)
    {
        var path = new StringBuilder(section.Length);

        for (var at = 0; at < section.Length; at++)
        {
            at += section[at] == '\\' && at + 1 < section.Length && Patterned.Contains(section[at + 1]) ? 1 : 0;
            path.Append(section[at]);
        }

        return path.ToString();
    }

    /// <summary>The characters a section reads as a pattern's, not as a path's.</summary>
    private const string Patterned = "\\*?{}[],!#;";

    /// <summary><paramref name="text"/>, what a run wrote, each copy it names named as the file it is of: one pass of it.</summary>
    private string Placed(string text)
    {
        var (written, from, start) = (new StringBuilder(), 0, Copies + Path.DirectorySeparatorChar);

        for (var at = text.IndexOf(start, StringComparison.Ordinal); at >= 0; at = text.IndexOf(start, from, StringComparison.Ordinal))
        {
            Work.Step();
            var number = at + start.Length;
            var end = number;

            while (end < text.Length && char.IsAsciiDigit(text[end]))
            {
                end++;
            }

            var path = int.TryParse(text.AsSpan(number, end - number), out var of) && of < _copied.Count ? _copied[of] : null;
            var name = path is null ? 0 : 1 + Path.GetFileName(path).Length;
            written.Append(text, from, at - from).Append(path ?? start);
            from = path is null ? number : end + name;
        }

        return written.Append(text, from, text.Length - from).ToString();
    }

    private void Write(string file, string text)
    {
        files.CreateDirectory(Path.GetDirectoryName(file)!);
        files.WriteAtomic(file, stream => stream.Write(Encoding.UTF8.GetBytes(text)), CancellationToken.None);
    }

    /// <summary>The full path <paramref name="argument"/> names from <paramref name="directory"/>; null where it names none.</summary>
    private static string? FullOf(string argument, string directory) => argument.Length == 0 || argument.Contains('\0') ? null : Path.GetFullPath(argument, directory);
}
