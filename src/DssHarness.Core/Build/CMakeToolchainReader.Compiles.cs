using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Build;

/// <summary>A compile of a CMake build, as its file API says it: what every generator answers alike, a Visual Studio one among them, which writes no <c>compile_commands.json</c>.</summary>
/// <param name="Target">The target the file is compiled for, as its <c>CMakeLists.txt</c> names it.</param>
/// <param name="Configuration">The configuration it is compiled for; empty where the build names none.</param>
/// <param name="File">The file, whole.</param>
/// <param name="Language">Its language, as CMake names it: <c>C</c> or <c>CXX</c>.</param>
/// <param name="Compiler">The compiler that compiles it.</param>
/// <param name="Options">Its options, a word each: the ones CMake's fragments write, its defines and its include directories.</param>
public sealed record CMakeCompile(string Target, string Configuration, string File, string Language, CMakeCompiler Compiler, IReadOnlyList<string> Options);

/// <summary>A compiler of a CMake build, as its file API says it.</summary>
/// <param name="Path">The program, as CMake resolved it.</param>
/// <param name="Id">What CMake identified it as: <c>MSVC</c>, <c>GNU</c>, <c>Clang</c>; null where it says none.</param>
/// <param name="AsCl">Whether it takes cl's options.</param>
/// <param name="LinkDirectories">The directories it links from unasked, which name the installation it is of.</param>
public sealed record CMakeCompiler(string Path, string? Id, bool AsCl, IReadOnlyList<string> LinkDirectories);

public sealed partial class CMakeToolchainReader
{
    /// <summary>
    /// Each compile of C and of C++ in <paramref name="buildDirectory"/>, as the last configure that answered says it; or why
    /// that is not told. A step for each file each target compiles.
    /// </summary>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="configuration">The configuration asked for, where the directory holds several and one is named; <see langword="null"/>, and one it holds none of, for every one's.</param>
    public (IReadOnlyList<CMakeCompile> Compiles, string? Untold) Compiles(string buildDirectory, string? configuration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        try
        {
            var model = Answer(buildDirectory, Built);
            var toolchains = Answer(buildDirectory, Toolchains);

            if (model is null || toolchains is null)
            {
                return ([], $"CMake said nothing of how '{buildDirectory}' is compiled: a build of the leg configures it asking");
            }

            var source = model.RootElement.TryGetProperty("paths", out var places) ? Text(places, "source") ?? buildDirectory : buildDirectory;
            var compilers = In(toolchains.RootElement, "toolchains")
                .Where(one => Text(one, "language") is "C" or "CXX")
                .Select(one => (Language: Text(one, "language")!, Compiler: CompilerOf(one)))
                .Where(one => one.Compiler is not null)
                .ToDictionary(one => one.Language, one => one.Compiler!, StringComparer.Ordinal);
            var held = In(model.RootElement, "configurations").ToList();
            var asked = held.Where(one => string.Equals(Text(one, "name"), configuration, StringComparison.OrdinalIgnoreCase)).ToList();
            var compiles = new List<CMakeCompile>();

            foreach (var one in asked.Count > 0 ? asked : held)
            {
                foreach (var file in In(one, "targets").Select(target => Text(target, "jsonFile")).OfType<string>())
                {
                    var target = JsonDepth.ParseDocument(_fileSystem.ReadAllText(Path.Combine(Relative(buildDirectory, ReplyRelativeDirectory), file)));
                    var root = target.RootElement;
                    var sources = In(root, "sources").ToList();

                    foreach (var group in In(root, "compileGroups"))
                    {
                        if (Text(group, "language") is not { } language || !compilers.TryGetValue(language, out var compiler))
                        {
                            continue;
                        }

                        var options = OptionsOf(group, compiler.AsCl);

                        foreach (var at in In(group, "sourceIndexes"))
                        {
                            Work.Step();

                            if (Text(sources[at.GetInt32()], "path") is { } path)
                            {
                                compiles.Add(new(Text(root, "name") ?? string.Empty, Text(one, "name") ?? string.Empty, SpeltPath.WholeOrThrow(path, source), language, compiler, options));
                            }
                        }
                    }
                }
            }

            return (compiles, null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException)
        {
            return ([], $"what CMake says of how '{buildDirectory}' is compiled could not be read: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>What the compilers of <paramref name="buildDirectory"/> link by themselves, as its last configure says it; nothing where it says none.</summary>
    /// <param name="buildDirectory">The build directory.</param>
    public CompilersLibraries Libraries(string buildDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        try
        {
            List<JsonPart> given = Answer(buildDirectory, Toolchains) is { } toolchains
                ? [.. In(toolchains.RootElement, "toolchains").Select(one => one.TryGetProperty("compiler", out var compiler) && compiler.TryGetProperty("implicit", out var held) ? held : (JsonPart?)null).OfType<JsonPart>()]
                : [];

            return new(Of("linkDirectories"), Of("linkLibraries"));

            IReadOnlyList<string> Of(string name)
                => [.. given.SelectMany(one => In(one, name)).Where(one => one.ValueKind == JsonValueKind.String).Select(one => one.GetString()!).Distinct(StringComparer.Ordinal)];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException)
        {
            return new([], []);
        }
    }

    /// <summary>The compiler <paramref name="toolchain"/> names; null where it names no program.</summary>
    private static CMakeCompiler? CompilerOf(JsonPart toolchain)
    {
        if (!toolchain.TryGetProperty("compiler", out var compiler) || Text(compiler, "path") is not { } path)
        {
            return null;
        }

        var id = Text(compiler, "id");
        var name = Path.GetFileNameWithoutExtension(SpeltPath.WindowsForward(path));
        var asCl = id == "MSVC" || name.Equals("clang-cl", StringComparison.OrdinalIgnoreCase);

        return new(path, id, asCl, compiler.TryGetProperty("implicit", out var given)
            ? [.. In(given, "linkDirectories").Where(directory => directory.ValueKind == JsonValueKind.String).Select(directory => directory.GetString()!)]
            : []);
    }

    /// <summary>
    /// The options of <paramref name="group"/>, in the order a compile writes them: the defines and the include directories,
    /// which CMake says as they are, then its fragments, which it says as a command line's text - split as the system the
    /// compile runs on splits it.
    /// </summary>
    private List<string> OptionsOf(JsonPart group, bool asCl)
    {
        var options = new List<string>();

        foreach (var define in In(group, "defines").Select(one => Text(one, "define")).OfType<string>())
        {
            options.AddRange([asCl ? "/D" : "-D", define]);
        }

        foreach (var include in In(group, "includes"))
        {
            if (Text(include, "path") is { } path)
            {
                var system = include.TryGetProperty("isSystem", out var said) && said.ValueKind == JsonValueKind.True;
                options.AddRange([asCl ? system ? "/external:I" : "/I" : system ? "-isystem" : "-I", path]);
            }
        }

        foreach (var fragment in In(group, "compileCommandFragments").Select(one => Text(one, "fragment")).OfType<string>())
        {
            options.AddRange(_platform.Current == Platform.PlatformId.Windows ? NinjaRebuildGraph.CommandLineArguments(fragment) : IncludeSearch.ShellWords(fragment));
        }

        return options;
    }
}
