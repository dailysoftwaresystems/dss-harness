using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// Trees of C and C++ files on disk, bound as a sync binds them: their resolver, through the service's rules of binding
/// (<see cref="CodeGraphResolvers"/>), over a real libclang. A row that asks for one is skipped, by name, on a machine without.
/// </summary>
internal static class ClangTrees
{
    /// <summary>The build directory whose list of compiles a tree is written with.</summary>
    public const string Build = "build/tree";

    /// <summary>Whether <paramref name="path"/> is a file of C or C++, by its name.</summary>
    public static bool Is(string path) => Path.GetExtension(path) is var ending && (ending is ".c" or ".h" || CFamilyReading.CppSources.Contains(ending) || CFamilyReading.CppHeaders.Contains(ending));

    /// <summary>Whether a build compiles <paramref name="path"/> itself, and no file that includes it alone.</summary>
    public static bool IsCompiled(string path) => Path.GetExtension(path) is ".c" or ".cc" or ".cpp" or ".cxx";

    /// <summary>The resolver over <paramref name="clang"/>, its children started by <paramref name="runner"/>; <paramref name="asking"/> told each file clang is asked for; what a missing clang says is of <paramref name="system"/>, or of this machine's.</summary>
    public static ClangResolver Resolver(ClangInstall? clang, IProcessRunner? runner = null, Action<IEnumerable<string>>? asking = null, Action<string, string, long>? touching = null, Func<IDisposable>? hold = null, PlatformId? system = null)
    {
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var platform = new HostPlatform();
        return new(ClangReadersTests.Readers(runner), _ => Task.FromResult(clang), new CMakeToolchainReader(files, platform), files, system ?? platform.Current, (_, _) => Task.FromResult(hold?.Invoke() ?? new MemoryStream())) { Asking = asking ?? (_ => { }), Touching = touching ?? ((_, _, _) => { }) };
    }

    /// <summary>The list of compiles a build of the tree at <paramref name="root"/> writes, of <paramref name="files"/>, each with its options.</summary>
    public static string CompilesOf(string root, params IEnumerable<(string File, string[] Options)> files)
        => JsonSerializer.Serialize(files.Select(file => new
        {
            directory = root,
            file = Path.Combine(root, file.File),
            arguments = (string[])[file.File.EndsWith(".c", StringComparison.Ordinal) ? "clang" : "clang++", .. file.Options, "-c", Path.Combine(root, file.File)],
        }));

    /// <summary>
    /// What the resolver makes of each C and C++ file of <paramref name="files"/>, by its path, each source compiled by one build
    /// with the stand-ins of the frameworks' headers (<see cref="ClangFrameworks"/>) on its include path, C++ as of 2017 whatever a clang takes by itself. Refused where clang
    /// cannot read one, with its words, as a fixture is what it is of alone; skipped where the machine's clang is too old for its own toolset's headers, and no other is named.
    /// </summary>
    public static IReadOnlyDictionary<string, FileExtract> Extracts(IReadOnlyList<(string Path, string Text)> files, Func<string, FileExtract> read)
    {
        var token = TestContext.Current.CancellationToken;
        var clang = ClangReadersTests.ClangAsync().GetAwaiter().GetResult();
        using var temp = new TempDirectory();
        using var frameworks = new TempDirectory();
        var entries = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal);

        foreach (var (path, text) in files)
        {
            Write(temp.Path, path, text);
            var blob = FileContentHash.OfText(text)[..40];
            entries[path] = Is(path)
                ? new CodeGraphFileEntry(blob, CodeFileStates.Parsed, text.Length) { Language = CodeGraphExtractors.OfThisBuild.Route(path, text).Extractor!.Language, Extract = "x", Lines = CodeText.Of(text).Lines.Count }
                : new CodeGraphFileEntry(blob, CodeFileStates.Listed, text.Length);
        }

        foreach (var (path, text) in ClangFrameworks.Headers)
        {
            Write(frameworks.Path, path, text);
        }

        Write(temp.Path, $"{Build}/{ClangCompiles.FileName}", CompilesOf(temp.Path, files.Where(file => IsCompiled(file.Path)).Select(file => (file.Path, (string[])[.. file.Path.EndsWith(".c", StringComparison.Ordinal) ? [] : (string[])["-std=c++17"], "-isystem", frameworks.Path]))));

        var runner = ClangReadersTests.Runner;
        var resolvers = new CodeGraphResolvers([Resolver(clang)], runner);
        var bound = resolvers.BindAsync(resolvers.All[0], new CodeGraphTree(temp.Path, temp.Combine(".resolved"), entries), path => Is(path) ? read(path) : null, new ResolverPreparation(runner, CSharpTrees.RowEnvironment()), token)
            .GetAwaiter().GetResult().Files;
        var refused = bound.SelectMany(file => file.Value.Extract.Dynamic
                .Where(mark => mark.Kind is CodeGraphResolverMarks.Unbound or CodeGraphResolverMarks.PartlyBound && mark.Why != ClangResolver.NotCompiled)
                .Select(mark => $"{file.Key}: {mark.Why}"))
            .Distinct(StringComparer.Ordinal).ToList();

        // Visual Studio's own headers, read by a clang older than they ask for: the machine's want, as none is, and no fixture's.
        // Where a clang is named for the rows it is meant to read them, so there the row fails.
        Assert.SkipWhen(Environment.GetEnvironmentVariable(ClangReadersTests.Variable) is not { Length: > 0 } && refused.Any(why => why.Contains("error STL1000", StringComparison.Ordinal)), $"the clang of this machine is too old for its toolset's headers, and {ClangReadersTests.Variable} names no other.");

        return refused.Count == 0
            ? bound.ToDictionary(file => file.Key, file => file.Value.Extract, StringComparer.Ordinal)
            : throw new InvalidOperationException($"A bound fixture does not compile: {string.Join("; ", refused)}");
    }

    private static void Write(string root, string path, string text)
    {
        var full = Path.Combine([root, .. path.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }
}
