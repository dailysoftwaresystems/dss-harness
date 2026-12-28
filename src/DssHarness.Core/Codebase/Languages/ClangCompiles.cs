using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>One compile a build runs, as its <c>compile_commands.json</c> says it.</summary>
/// <param name="Directory">The full path of the directory it runs in, which a path of it that is no whole one is of.</param>
/// <param name="File">The full path of the file it compiles.</param>
/// <param name="Command">Its words, its program the first.</param>
internal sealed record ClangCompile(string Directory, string File, IReadOnlyList<string> Command)
{
    /// <summary>
    /// Whether its program takes cl's options: cl itself, and clang's stand-in for it. Told by the program's name, as clang
    /// tells it of its own.
    /// </summary>
    public bool Cl => Path.GetFileNameWithoutExtension(SpeltPath.WindowsForward(Command[0])) is var name
        && (name.Equals("cl", StringComparison.OrdinalIgnoreCase) || name.Equals("clang-cl", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The options that have clang read as the build's own compiler does, beside those the compile writes: the system it
    /// compiles for and the installation whose headers it reads. This tool's own, made of where that compiler stands, and
    /// never of a command's words.
    /// </summary>
    public IReadOnlyList<string> Installation { get; init; } = [];

    /// <summary>
    /// The folder of the headers of the C library's small build beside the embedded gcc that compiles it - <c>&lt;prefix&gt;/&lt;target&gt;/include/newlib-nano</c>, as the gcc's own
    /// <c>nano.specs</c> says it: of the installation the build names, else of the program's, <c>&lt;prefix&gt;/bin/&lt;target&gt;-g++</c>. Null where neither says it.
    /// </summary>
    public string? SmallHeaders { get => field ?? OfProgram(); init; }

    /// <summary>Where a whole path of the compile is read, where that is not where it says: of a build that is another checkout's (<see cref="ClangLent"/>); null where each is.</summary>
    public Func<string, string>? At { get; init; }

    private string? OfProgram()
        => SpeltPath.WindowsForward(Command[0]).Split('/') is [.. { Length: > 0 } prefix, "bin", var name] && Path.GetFileNameWithoutExtension(name) is var program && program.LastIndexOf('-') is > 0 and var end
            ? Small(string.Join('/', prefix), program[..end]) : null;

    private static string Small(string prefix, string target) => $"{prefix}/{target}/include/newlib-nano";

    /// <summary>The options clang reads the file by (<see cref="ClangOptions.Of"/>).</summary>
    public ClangOptions Options() => ClangOptions.Of(Command, Cl, word => ClangCompiles.Whole(word, Directory) == File);

    /// <summary>
    /// What clang's reader is asked of the file, or the word of its command that leaves it unread. The program is said by whose
    /// options it takes alone, never by its path: clang takes options of a file that stands beside the program it is named as.
    /// </summary>
    public (ClangQuestion? Question, string? Refused) Question()
    {
        var options = Options();

        // A C++ compiler reads a file a C name is given as C++, where no option after this says otherwise.
        IReadOnlyList<string> language = !Cl && Path.GetFileNameWithoutExtension(SpeltPath.WindowsForward(Command[0])).EndsWith("++", StringComparison.Ordinal) ? ["-x", "c++"] : [];

        return (options.Refused ?? (SmallHeaders is null ? options.Small : null)) is { } refused ? (null, refused)
            : (new(At?.Invoke(File) ?? File, Directory, Cl, [.. Installation, .. language, .. At is null ? options.Given : ClangOptions.Placed(options.Given, Cl, Placed), .. options.Small is null ? [] : (string[])["-isystem", SmallHeaders!]]) { Charset = options.Charset }, null);
    }

    private string Placed(string word) => ClangCompiles.Whole(word, Directory) is var whole && At!(whole) is var at && at != whole ? at : word;

    /// <summary>The compile <paramref name="compile"/> of a CMake build in <paramref name="buildDirectory"/>, its language said, since a project may give a file another than its name says.</summary>
    /// <param name="compile">The compile, as CMake's file API says it.</param>
    /// <param name="buildDirectory">The build directory, which it runs in.</param>
    public static ClangCompile Of(CMakeCompile compile, string buildDirectory)
    {
        ArgumentNullException.ThrowIfNull(compile);

        var compiler = compile.Compiler;
        IReadOnlyList<string> language = compiler.AsCl ? [compile.Language == "C" ? "/TC" : "/TP"] : ["-x", compile.Language == "C" ? "c" : "c++"];

        return new(buildDirectory, compile.File, [compiler.AsCl ? "cl" : compiler.Path, .. language, .. compile.Options])
        {
            Installation = compiler.Id switch
            {
                "MSVC" => OfVisualStudio(compiler.Path),
                "GNU" => OfGcc(compiler.LinkDirectories),
                _ => [],
            },
            SmallHeaders = compiler.Id == "GNU" && GccOf(compiler.LinkDirectories) is { } gcc ? Small(string.Join('/', gcc[..^4]), gcc[^2]) : null,
        };
    }

    /// <summary>
    /// The toolset <paramref name="compiler"/> is of - <c>&lt;toolset&gt;/bin/Host&lt;host&gt;/&lt;target&gt;/cl.exe</c> - and what it
    /// compiles for: clang would otherwise read the headers of the newest one installed.
    /// </summary>
    private static IReadOnlyList<string> OfVisualStudio(string compiler)
    {
        var parts = SpeltPath.WindowsForward(compiler).Split('/');

        if (parts.Length < 6 || !parts[^3].StartsWith("Host", StringComparison.OrdinalIgnoreCase) || !parts[^4].Equals("bin", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var machine = parts[^2].ToUpperInvariant() switch
        {
            "X64" => "x86_64",
            "X86" => "i686",
            "ARM64" => "aarch64",
            "ARM" => "thumbv7",
            _ => null,
        };

        return machine is null ? [] : [$"--target={machine}-pc-windows-msvc", "/vctoolsdir", string.Join('/', parts[..^4])];
    }

    /// <summary>
    /// What gcc compiles for and which installation it is, by the directory it links its own library from -
    /// <c>lib/gcc/&lt;target&gt;/&lt;version&gt;</c>: a clang made for another system reads that one's headers by itself, as one
    /// for Visual Studio does beside a MinGW, and of several installations it takes the newest. A MinGW's is named by the
    /// folder that holds it whole, any other by that directory.
    /// </summary>
    private static IReadOnlyList<string> OfGcc(IReadOnlyList<string> directories)
        => GccOf(directories) is not { } gcc ? []
            : gcc[^2].Contains("mingw", StringComparison.Ordinal) ? [$"--target={gcc[^2]}", $"--sysroot={string.Join('/', gcc[..^4])}"]

            // For a machine with no system clang takes its own library of C++ where none is named.
            : [$"--target={gcc[^2]}", $"--gcc-install-dir={string.Join('/', gcc)}", "-stdlib=libstdc++"];

    /// <summary>The parts of the path of the first of <paramref name="directories"/> that is one of a gcc's own, <c>lib/gcc/&lt;target&gt;/&lt;version&gt;</c>; null where none is.</summary>
    private static string[]? GccOf(IReadOnlyList<string> directories)
        => directories.Select(directory => SpeltPath.WindowsForward(directory).TrimEnd('/').Split('/'))
            .FirstOrDefault(parts => parts.Length > 4 && parts[^3] == "gcc" && parts[^1].Length > 0 && char.IsAsciiDigit(parts[^1][0]));
}

/// <summary>
/// Reads the compiles of a build directory from the <c>compile_commands.json</c> CMake writes there for Ninja and for
/// Makefiles, as the format clang's own tools read is said: <c>directory</c>, <c>file</c>, and <c>arguments</c> or
/// <c>command</c>.
/// </summary>
internal static class ClangCompiles
{
    /// <summary>The name of the file a build says its compiles in.</summary>
    internal const string FileName = "compile_commands.json";

    /// <summary>
    /// Each compile <paramref name="json"/> says, in its order; or why it does not read, whole: a list some of which is
    /// passed over would leave files unread in silence.
    /// </summary>
    /// <param name="json">The file's text.</param>
    /// <param name="build">The full path of the folder that holds the file: a directory it says that is no full path, as <c>.</c>, or one of no drive on Windows, is taken from there.</param>
    /// <param name="windows">Whether the build ran on Windows, whose programs split their own command line; any other system's is split as its shell does.</param>
    /// <param name="textOf">The text of the file at a full path, or null where none stands: read of each file of words a command names (<c>@includes.rsp</c>).</param>
    public static (IReadOnlyList<ClangCompile> Compiles, string? Problem) Read(string json, string build, bool windows, Func<string, string?> textOf)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(textOf);

        var compiles = new List<ClangCompile>();

        try
        {
            var document = JsonDepth.ParseDocument(json);

            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return ([], "it is no list of compiles");
            }

            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object
                    || Text(entry, "directory") is not { Length: > 0 } directory
                    || Text(entry, "file") is not { Length: > 0 } file
                    || Words(entry, windows) is not { Count: > 0 } words
                    || directory.Contains('\0') || file.Contains('\0'))
                {
                    return ([], string.Create(System.Globalization.CultureInfo.InvariantCulture, $"its compile {compiles.Count + 1} says no directory, file or command"));
                }

                directory = Whole(directory, build);
                compiles.Add(Spelt(new(directory, Whole(file, directory), words), textOf));
            }
        }
        catch (JsonException ex)
        {
            return ([], $"it is no JSON: {ex.Message.TrimEnd('.')}");
        }

        return (compiles, null);
    }

    /// <summary>
    /// <paramref name="compile"/> with the words of each file its command names in that file's place, as CMake writes the include directories of a MinGW's Makefiles, once a file: each is
    /// let through as a word of the command is. Where a file does not stand or read, or one of the words is not let through, the command stays as it is and the file alone is what is
    /// named, for a build directory an agent's work may have written can name any file, whose words are not to be told.
    /// </summary>
    private static ClangCompile Spelt(ClangCompile compile, Func<string, string?> textOf)
    {
        if (!compile.Command.Any(IsFileOfWords))
        {
            return compile;
        }

        var words = new List<string>();
        var read = new HashSet<string>(StringComparer.Ordinal);
        var left = new Stack<string>(compile.Command.Reverse());

        while (left.TryPop(out var word))
        {
            Work.Step();

            if (!IsFileOfWords(word))
            {
                words.Add(word);
                continue;
            }

            // No path holds a null character: such a word names no file.
            if (word.Contains('\0') || Whole(word[1..], compile.Directory) is not { } file || !read.Add(file) || TextOf(file) is not { } text)
            {
                return compile;
            }

            IEnumerable<string> inside = compile.Cl ? text.Split(['\r', '\n']).SelectMany(NinjaRebuildGraph.CommandLineArguments) : IncludeSearch.ShellWords(text);

            foreach (var inner in inside.Reverse())
            {
                left.Push(inner);
            }
        }

        var spelt = compile with { Command = words };
        return words.Count > 0 && spelt.Options().Refused is null ? spelt : compile;

        static bool IsFileOfWords(string word) => word.Length > 1 && word[0] == '@';

        // One that stands and does not read is as one that does not stand: its own source alone is left unread for it.
        string? TextOf(string file)
        {
            try
            {
                return textOf(file);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is LinkCycleException)
            {
                return null;
            }
        }
    }

    /// <summary><paramref name="path"/> whole, taken from <paramref name="directory"/>, a full path, where it is not - its drive too, where it says none -, its dots gone.</summary>
    internal static string Whole(string path, string directory) => Path.GetFullPath(path, directory);

    private static string? Text(JsonPart entry, string name)
        => entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>The words of a compile: its <c>arguments</c>, which are whole already, before its <c>command</c>.</summary>
    private static List<string>? Words(JsonPart entry, bool windows)
    {
        if (entry.TryGetProperty("arguments", out var arguments))
        {
            return arguments.ValueKind == JsonValueKind.Array && arguments.EnumerateArray().All(word => word.ValueKind == JsonValueKind.String)
                ? [.. arguments.EnumerateArray().Select(word => word.GetString()!)]
                : null;
        }

        return Text(entry, "command") is { } command
            ? windows ? NinjaRebuildGraph.CommandLineArguments(command) : [.. IncludeSearch.ShellWords(command)]
            : null;
    }
}
