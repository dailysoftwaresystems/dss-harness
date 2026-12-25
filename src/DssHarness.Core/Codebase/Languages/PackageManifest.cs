using System.Buffers;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What a package manager's JSON manifest - a Node package's <c>package.json</c>, a Composer package's
/// <c>composer.json</c> - declares alike: one <c>project</c> node over the whole file, named by the package's <c>name</c>
/// (the file's name where it has none), its header the line that names it, its summary the first sentence of its
/// <c>description</c>; a <c>projectReference</c> to each package its sections of dependencies name, by that package's
/// name, which links where the repository holds a package of that name; an import of each file the package is built or
/// tested with (<see cref="ProjectFiles"/>): what its tools look for by names of their own, and what a script gives one
/// of them by an option; and, where the file is no JSON object, the line it stops at marked dynamic,
/// for what its tools load first is not read. What can be no name
/// (<see cref="ProjectFiles.Name"/>) is none: a package called so is named by its file, and a dependency is no reference.
/// </summary>
internal static class PackageManifest
{
    /// <summary>What no path a manifest writes as one holds: what a pattern, an address, a drive, code and a shell write.</summary>
    private static readonly SearchValues<char> NoPath = SearchValues.Create(" \t*?{}[]()$^|<>\"'`,;:!\\");

    /// <summary>A word of a script's command, or what stands between one command and the next.</summary>
    private static readonly Regex Word = LinearRegex.Compile(@"[;&|]+|[^\s;&|]+");

    /// <summary>The options that name a file a program is configured by, as the programs of both managers' scripts write them.</summary>
    private static readonly HashSet<string> Configurations = new(StringComparer.Ordinal)
    {
        "-b", "--bootstrap", "--build", "-c", "-C", "--config", "--config-file", "--configFile", "--configuration", "--env-file", "--opts", "-p", "--project", "--tsconfig",
    };

    /// <summary>The options a compiler (<see cref="PackageTools.Compilers"/>) is given a project by.</summary>
    private static readonly HashSet<string> Projects = new(StringComparer.Ordinal) { "-b", "--build", "-p", "--project" };

    /// <summary>The file a compiler finds in the directory of a project it is given by that.</summary>
    private const string Project = "tsconfig.json";

    /// <summary>The options that name a module a program loads first.</summary>
    private static readonly HashSet<string> Modules = new(StringComparer.Ordinal) { "-r", "--require", "--import", "--loader", "--experimental-loader" };

    /// <summary>Reads the manifest <paramref name="input"/> as <paramref name="language"/>'s.</summary>
    /// <param name="language">The implementation's name, which prefixes the node's id.</param>
    /// <param name="input">The file.</param>
    /// <param name="sections">The sections that name the package's dependencies.</param>
    /// <param name="depends">Whether a name a section lists is a package's, which a reference is made to.</param>
    /// <param name="tools">The tools the package is built and tested with.</param>
    /// <param name="says">Gathers what the manifest itself says of other files; not called where the file is no JSON object.</param>
    /// <param name="roots">The address roots the package of a name declares, where its manager's imports resolve by them.</param>
    /// <param name="directory">What the manifest says its directory is loaded as by a path that names it (<see cref="FileExtract.DirectoryFiles"/>), where its manager's imports ask one.</param>
    /// <param name="own">What the manifest gives the names of the package's own (<see cref="FileExtract.OwnNames"/>), where its manager's files import by them; a manifest that is no JSON object gives none.</param>
    public static FileExtract Read(
        string language,
        CodeFileInput input,
        IReadOnlyList<string> sections,
        Func<string, bool> depends,
        PackageTools tools,
        Action<JsonOutlineValue, ProjectFiles> says,
        Func<string, JsonOutlineValue, IReadOnlyList<ExtractAddressRoot>>? roots = null,
        Func<JsonOutlineValue, IReadOnlyList<ExtractDirectoryFiles>?>? directory = null,
        Func<JsonOutlineValue, IReadOnlyList<ExtractExport>>? own = null)
    {
        var lines = input.Lines;
        var id = $"{language}:{input.Path}";
        var root = JsonOutline.Load(input.Text, lenient: false, out var stop);

        // The package's name is read only where the file parsed whole: a file that stops reading as JSON part way is no
        // JSON object, and its project is named by its file, nothing in it read.
        var named = stop is null ? root?.Properties!.LastOrDefault(property => property.Name == "name" && ProjectFiles.Name(property.Value.NonEmpty) is not null) : null;
        var name = ProjectFiles.Name(named?.Value.Text);
        var references = new List<ExtractReference>();

        foreach (var section in sections)
        {
            foreach (var dependency in root?[section] is { Kind: JsonValueKind.Object } dependencies ? dependencies.Properties! : [])
            {
                if (ProjectFiles.Name(dependency.Name) is { } package && depends(package))
                {
                    references.Add(new ExtractReference(id, CodeEdgeKinds.ProjectReference, package, FileExtract.LineWithin(dependency.Line, lines.Count)));
                }
            }
        }

        var files = new ProjectFiles(input.Path, lines.Count);

        if (root is not null)
        {
            Scripts(root["scripts"], tools, files);
            says(root, files);
        }

        files.Find(tools.Beside, tools.Above);

        var header = named is not null ? ExtractText.Signature(ExtractText.Flat(lines[FileExtract.LineWithin(named.Line, lines.Count) - 1])) : string.Empty;

        var node = new ExtractNode(id, CodeNodeKinds.Project, name ?? CodeGraphIds.FileName(input.Path), input.Path, 1, Math.Max(lines.Count, 1), header.Length > 0 ? header : CodeGraphIds.FileName(input.Path))
        {
            Summary = root?["description"]?.NonEmpty is { } description && ExtractText.Flat(description) is { Length: > 0 } flat ? ExtractText.Summary(flat) : null,
        };

        return new FileExtract([node])
        {
            References = references,
            Imports = files.Imports,
            AddressRoots = name is not null && roots is not null ? roots(name, root!) : [],
            DirectoryFiles = stop is null && root is not null ? directory?.Invoke(root) : null,
            OwnNames = own is null ? null : stop is null && root is not null ? own(root) : [],
            // Nothing of it read, what its sections have its tools load first - a runner's set-up files, an autoload's files - may be
            // any file of the project: a doubt of every change below it.
            Dynamic = stop is null ? files.Doubts : [new ExtractDynamic(FileExtract.LineWithin(stop.Line, lines.Count), stop.Why, JsonOutline.NotAnObject) { Unread = true }, .. files.Doubts],
            Items = files.Items,
        };
    }

    /// <summary>
    /// Each string <paramref name="value"/> holds that is not empty, in the order the file writes them: itself, what an
    /// object's properties and an array's items hold - nested any depth, followed on a stack of its own rather than the
    /// call's.
    /// </summary>
    /// <param name="value">A value of the manifest's; none holds none.</param>
    public static IEnumerable<JsonOutlineValue> Strings(JsonOutlineValue? value)
    {
        var pending = new Stack<JsonOutlineValue>();

        if (value is not null)
        {
            pending.Push(value);
        }

        while (pending.TryPop(out var next))
        {
            switch (next.Kind)
            {
                case JsonValueKind.String when next.NonEmpty is not null:
                    yield return next;
                    break;

                // What it holds pushed last first, so the first is read next.
                case JsonValueKind.Object:
                    for (var at = next.Properties!.Count - 1; at >= 0; at--)
                    {
                        pending.Push(next.Properties[at].Value);
                    }

                    break;

                case JsonValueKind.Array:
                    for (var at = next.Items!.Count - 1; at >= 0; at--)
                    {
                        pending.Push(next.Items[at]);
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="text"/> may be the path of one file: it holds nothing a pattern, an address or a command does,
    /// past the disk an absolute path of the machine begins with (<see cref="CodeGraphTreeRoot.IsAbsolute"/>).
    /// </summary>
    /// <param name="text">A text the manifest writes where a path may stand, its separators forward ones.</param>
    public static bool IsPath(string text)
        => text.Length > 0 && !text.AsSpan(char.IsAsciiLetter(text[0]) && CodeGraphTreeRoot.IsAbsolute(text) ? "C:".Length : 0).ContainsAny(NoPath);

    /// <summary>
    /// The paths a program tries <paramref name="path"/>, a module it loads, as: as written, then with each extension one
    /// may have - never as a directory's index, which is the entry of the code in it.
    /// </summary>
    /// <param name="path">The module's path.</param>
    public static IEnumerable<string> Module(string path) => [path, .. NpmTools.Extensions.Select(extension => path + extension)];

    /// <summary>
    /// Imports each file a command of <paramref name="scripts"/> gives one of the programs of <paramref name="tools"/> by
    /// an option, written in one word with its value (<c>--config=x</c>) or before it (<c>--config x</c>): what a program
    /// is configured by as written, a module as one is looked for, and a compiler's project - every word after the option
    /// to build some that is no option, one of them - as the file it is, or else as the one in the directory it is.
    /// </summary>
    private static void Scripts(JsonOutlineValue? scripts, PackageTools tools, ProjectFiles files)
    {
        foreach (var script in Strings(scripts))
        {
            // Whether the command has named one of the programs, and one that is a compiler; whether that builds projects;
            // and its word before.
            var (named, compiles, builds) = (false, false, false);
            var before = string.Empty;

            foreach (Match match in Word.Matches(script.Text!))
            {
                var word = match.Value.Trim('"', '\'');

                if (match.Value[0] is ';' or '&' or '|')
                {
                    (named, compiles, builds) = (false, false, false);
                    before = string.Empty;
                    continue;
                }

                var equals = word.StartsWith('-') ? word.IndexOf('=', StringComparison.Ordinal) : -1;
                var option = equals < 0 ? before : word[..equals];
                var value = CodeGraphIds.Slashed(word[(equals + 1)..].Trim('"', '\''));

                builds |= compiles && (equals < 0 ? word : option) is "-b" or "--build";

                if (named && !value.StartsWith('-') && IsPath(value))
                {
                    if (compiles && (Projects.Contains(option) || (builds && !word.StartsWith('-'))))
                    {
                        files.Import([value, $"{value}/{Project}"], script.Line);
                    }
                    else if (Configurations.Contains(option))
                    {
                        files.Import([value], script.Line);
                    }
                    else if (Modules.Contains(option))
                    {
                        files.Import(Module(value), script.Line);
                    }
                }

                var program = CodeGraphIds.FileName(value).Split('.')[0];

                named |= tools.Programs.Contains(program);
                compiles |= tools.Compilers.Contains(program);
                before = word;
            }
        }
    }
}
