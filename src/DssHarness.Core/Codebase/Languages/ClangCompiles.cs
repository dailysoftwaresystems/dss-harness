using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.Json;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>One compile a build runs, as its <c>compile_commands.json</c> says it.</summary>
/// <param name="Directory">The directory it runs in, which a path of it that is no whole one is of.</param>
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

        return options.Refused is { } refused ? (null, refused) : (new(File, Directory, Cl, [.. Installation, .. language, .. options.Given]), null);
    }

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
    {
        foreach (var directory in directories)
        {
            var parts = SpeltPath.WindowsForward(directory).TrimEnd('/').Split('/');

            if (parts.Length > 4 && parts[^3] == "gcc" && parts[^1].Length > 0 && char.IsAsciiDigit(parts[^1][0]))
            {
                return [$"--target={parts[^2]}", parts[^2].Contains("mingw", StringComparison.Ordinal) ? $"--sysroot={string.Join('/', parts[..^4])}" : $"--gcc-install-dir={string.Join('/', parts)}"];
            }
        }

        return [];
    }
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
    /// <param name="windows">Whether the build ran on Windows, whose programs split their own command line; any other system's is split as its shell does.</param>
    public static (IReadOnlyList<ClangCompile> Compiles, string? Problem) Read(string json, bool windows)
    {
        ArgumentNullException.ThrowIfNull(json);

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
                    || Words(entry, windows) is not { Count: > 0 } words)
                {
                    return ([], string.Create(System.Globalization.CultureInfo.InvariantCulture, $"its compile {compiles.Count + 1} says no directory, file or command"));
                }

                compiles.Add(new(directory, Whole(file, directory), words));
            }
        }
        catch (JsonException ex)
        {
            return ([], $"it is no JSON: {ex.Message.TrimEnd('.')}");
        }

        return (compiles, null);
    }

    /// <summary><paramref name="path"/> whole, taken from <paramref name="directory"/> where it is not, its dots gone.</summary>
    internal static string Whole(string path, string directory) => Path.GetFullPath(Path.Combine(directory, path));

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
