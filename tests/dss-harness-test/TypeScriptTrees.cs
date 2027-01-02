using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// A tree of TypeScript and JavaScript bound as a sync binds it (<see cref="TypeScriptResolver"/>), by the compiler of a
/// <c>node_modules</c> folder the machine names (<c>DSSHARNESS_TYPESCRIPT_6</c>, <c>DSSHARNESS_TYPESCRIPT_7</c>) - or by none, where a row installs none.
/// </summary>
internal sealed class TypeScriptTrees : IDisposable
{
    private readonly HarnessFactory _harness = new();
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);
    private readonly CodeGraphResolvers _resolvers;

    /// <summary>A tree with nothing in it, bound through <paramref name="files"/> where a row counts what is read.</summary>
    public TypeScriptTrees(IFileSystem? files = null, IProcessRunner? runner = null)
        => _resolvers = new CodeGraphResolvers([new TypeScriptResolver(runner ?? _harness.ProcessRunner, files ?? _harness.FileSystem, _harness.OrchestrationStore, TestHost.System)], runner ?? _harness.ProcessRunner);

    /// <summary>The tree.</summary>
    public TempDirectory Tree { get; } = new();

    /// <summary>The tree's folder in it: itself, but where a row binds a worktree a checkout holds.</summary>
    public string At { get; init; } = string.Empty;

    private string Root => At.Length == 0 ? Tree.Path : Tree.Combine([.. At.Split('/')]);

    /// <summary>What the last bind left the graph holding, by path.</summary>
    public Dictionary<string, FileExtract> Held { get; } = new(StringComparer.Ordinal);

    /// <summary>The files the last bind answered.</summary>
    public IReadOnlyDictionary<string, CodeGraphBoundFile> Answered { get; private set; } = new Dictionary<string, CodeGraphBoundFile>();

    private IReadOnlyDictionary<string, CodeGraphFileEntry>? _before;

    public void Dispose() => Tree.Dispose();

    /// <summary>Installs the TypeScript of <paramref name="major"/> in <paramref name="folder"/> of the tree; the row is skipped where the machine names none.</summary>
    public TypeScriptTrees Install(string major, string folder = "")
    {
        InstallIn(Path.Combine([Root, .. folder.Split('/', StringSplitOptions.RemoveEmptyEntries)]), major);
        return this;
    }

    /// <summary>
    /// Installs Vue, its tools and the TypeScript 6 they run in, of the <c>node_modules</c> folder <c>DSSHARNESS_VUE</c> names, in the tree; the row is
    /// skipped where the machine names none.
    /// </summary>
    public TypeScriptTrees InstallVue()
    {
        InstallVueIn(Root);
        return this;
    }

    /// <summary>Installs Vue, its tools and the TypeScript 6 they run in, in <paramref name="directory"/>, a project's own; the row is skipped where the machine names none.</summary>
    public static void InstallVueIn(string directory) => InstallNamed("DSSHARNESS_VUE", "@vue/language-core", directory);

    /// <summary>Installs what mounts a component in a test, beside Vue (<see cref="InstallVueIn"/>), in <paramref name="directory"/>; the row is skipped where the machine names none.</summary>
    public static void InstallVueTestUtilsIn(string directory) => InstallNamed("DSSHARNESS_VUE_TEST_UTILS", "@vue/test-utils", directory);

    private static void InstallNamed(string variable, string package, string directory)
    {
        var modules = Environment.GetEnvironmentVariable(variable);

        if (string.IsNullOrEmpty(modules))
        {
            BuildTools.LacksRunner($"No {package} is named by {variable}, a node_modules folder that holds it.");
        }

        Assert.True(File.Exists(Path.Combine([modules, .. package.Split('/'), "package.json"])), $"{variable} names '{modules}', which holds no {package}.");
        Copy(modules, directory);
    }

    /// <summary>Installs the TypeScript of <paramref name="major"/> in <paramref name="directory"/>, a project's own; the row is skipped where the machine names none.</summary>
    public static void InstallIn(string directory, string major)
    {
        var modules = Environment.GetEnvironmentVariable($"DSSHARNESS_TYPESCRIPT_{major}");

        if (string.IsNullOrEmpty(modules))
        {
            BuildTools.LacksRunner($"No TypeScript {major} is named by DSSHARNESS_TYPESCRIPT_{major}, a node_modules folder that holds it.");
        }

        // A machine that names one is meant to hold it: a folder with another or none in it is a failure, never a skip.
        var package = Path.Combine(modules, "typescript", "package.json");
        Assert.True(
            File.Exists(package) && JsonDocument.Parse(File.ReadAllText(package)).RootElement.GetProperty("version").GetString()!.StartsWith($"{major}.", StringComparison.Ordinal),
            $"DSSHARNESS_TYPESCRIPT_{major} names '{modules}', which holds no TypeScript {major}.");

        Copy(modules, directory);
    }

    /// <summary>Copies the packages of <paramref name="modules"/> into <paramref name="directory"/>'s; one there already stays.</summary>
    private static void Copy(string modules, string directory)
    {
        foreach (var file in Directory.EnumerateFiles(modules, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(directory, "node_modules", Path.GetRelativePath(modules, file));

            if (!File.Exists(copy))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy);
            }
        }
    }

    /// <summary>Writes the file at <paramref name="path"/>; a null text takes it away.</summary>
    public TypeScriptTrees Write(string path, string? text)
    {
        if (text is null)
        {
            _texts.Remove(path);
            File.Delete(Path.Combine([Root, .. path.Split('/')]));
            return this;
        }

        _texts[path] = text.ReplaceLineEndings("\n");
        Tree.WriteFile(At.Length == 0 ? path : $"{At}/{path}", _texts[path]);
        return this;
    }

    /// <summary>The folder a view's graph is kept in, made from the tree's own; null where the tree's own is bound.</summary>
    public string? View { get; set; }

    private string Place => Tree.Combine(View ?? ".resolved");

    private CodeGraphMadeFrom? From => View is null ? null : new(Tree.Combine(".resolved"), Stays: true);

    /// <summary>Whether the tree lists each file read by the blob it was read by still, asked once a bind was made; every one where null.</summary>
    public Func<IReadOnlyList<(string Path, Core.FileSystem.FileStanding? Seen)>, bool>? ListedStill { get; set; }

    /// <summary>Binds the tree: whole, or - where <paramref name="changed"/> names paths - as a sync that follows them does, from what the last bind left.</summary>
    public async Task BindAsync(params string[] changed)
    {
        var entries = _texts.ToDictionary(file => file.Key, file => EntryOf(file.Key, file.Value) is var now && _before?.GetValueOrDefault(file.Key) is { } was && was.Blob == now.Blob ? was : now, StringComparer.Ordinal);
        var tree = new CodeGraphTree(Root, Place, entries)
        {
            MadeFrom = From,
            ListedStillAsync = ListedStill is { } still ? (files, _) => Task.FromResult(still(files)) : null,
        };

        if (changed.Length > 0)
        {
            tree = tree with { Changed = changed.ToHashSet(StringComparer.Ordinal), Since = _before, SinceDigest = CodeGraphLinkedFiles.Of(_before!).DigestFor(_resolvers.All[0].Languages) };
        }

        var binding = await _resolvers.BindAsync(_resolvers.All[0], tree, path => Held.GetValueOrDefault(path), new ResolverPreparation(_harness.ProcessRunner, CSharpTrees.RowEnvironment()), TestContext.Current.CancellationToken);
        Answered = binding.Files;

        foreach (var (path, bound) in Answered)
        {
            Held[path] = bound.Extract;
            entries[path] = entries[path] with { Settings = bound.Tag };
        }

        foreach (var gone in Held.Keys.Where(path => !_texts.ContainsKey(path)).ToList())
        {
            Held.Remove(gone);
        }

        _before = entries;
    }

    /// <summary>The files a version of the last tree bound moves, bound: <paramref name="texts"/> in place of the tree's own, a null one's file in none.</summary>
    public Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(Dictionary<string, string?> texts)
    {
        var tree = new CodeGraphTree(Root, Place, _before!) { MadeFrom = From };
        var side = _before!.Where(file => !texts.ContainsKey(file.Key)).ToDictionary(StringComparer.Ordinal);

        foreach (var (path, text) in texts.Where(file => file.Value is not null))
        {
            side[path] = EntryOf(path, text!);
        }

        return _resolvers.All[0].BindVersionAsync(
            new CodeGraphVersion(tree, tree with { Entries = side }, texts.ToDictionary(file => file.Key, file => file.Value is { } text ? new CodeGraphSideText.Whole(text) : CodeGraphSideText.Nothing, StringComparer.Ordinal), path => Held.GetValueOrDefault(path)),
            TestContext.Current.CancellationToken);
    }

    /// <summary>What <paramref name="path"/> is linked to, one a line: from, by what, to.</summary>
    public string[] LinksOf(string path) => LinksOf(Held[path]);

    /// <summary>What <paramref name="file"/> is linked to, one a line: from, by what, to.</summary>
    public static string[] LinksOf(FileExtract file)
        => [.. file.References.Select(reference => $"{Short(reference.From.Whole())} {reference.Kind}{(reference.MakesNone ? " (type)" : string.Empty)} {string.Join(" | ", (reference.Targets ?? ["?"]).Select(Short))}{(reference.Constructor is { } made ? $" by {string.Join(" | ", made.Select(Short))}" : string.Empty)}")
            .Concat((file.Edges ?? []).Select(edge => $"{Short(edge.From)} {edge.Kind} {Short(edge.To)}"))
            .Distinct().Order(StringComparer.Ordinal)];

    /// <summary>What of <paramref name="path"/> is said to be bound to nothing, one a line: its line, its kind.</summary>
    public string[] MarksOf(string path) => [.. Held[path].Dynamic.Select(mark => $"{mark.Line} {mark.Kind}")];

    private static string Short(string id) => id.Replace("typescript:", string.Empty, StringComparison.Ordinal).Replace("javascript:", string.Empty, StringComparison.Ordinal).Replace("vue:", string.Empty, StringComparison.Ordinal);

    private static CodeGraphFileEntry EntryOf(string path, string text)
    {
        var blob = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..40];

        return Path.GetExtension(path) switch
        {
            ".ts" or ".tsx" or ".mts" or ".cts" => new CodeGraphFileEntry(blob, CodeFileStates.Parsed, text.Length) { Language = "typescript", Extract = blob, Lines = CodeText.Of(text).Lines.Count },
            ".vue" => new CodeGraphFileEntry(blob, CodeFileStates.Parsed, text.Length) { Language = "vue", Extract = blob, Lines = CodeText.Of(text).Lines.Count },
            ".js" or ".jsx" or ".mjs" or ".cjs" => new CodeGraphFileEntry(blob, CodeFileStates.Parsed, text.Length) { Language = "javascript", Extract = blob, Lines = CodeText.Of(text).Lines.Count },
            _ => new CodeGraphFileEntry(blob, CodeFileStates.Listed, text.Length),
        };
    }
}
