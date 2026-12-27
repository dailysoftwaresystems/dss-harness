using System.Text;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// A compiler that fails, or does not end well, once it was asked: what it answered stands, what it did not is bound to nothing until the next sync asks again,
/// and the sync says so by name, never an answer that chooses too few tests without a word.
/// </summary>
public sealed class TypeScriptEndsTests
{
    private static readonly (string Path, string Text)[] Files =
    [
        ("package.json", """{ "name": "app", "type": "module" }"""),
        ("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [], "strict": true, "target": "es2022" }, "include": ["src"] }"""),
        ("src/one.ts", "export function one() { return 1; }\n"),
        ("src/uses.ts", "import { one } from './one.js';\nexport function uses() { return one(); }\n"),
        ("src/apart.ts", "function kept() { return 1; }\nexport function apart() { return kept(); }\n"),
        ("src/one.test.ts", "import { uses } from './uses.js';\ndeclare function it(name: string, body: () => void): void;\nit('uses', () => { uses(); });\n"),
        ("src/apart.test.ts", "import { apart } from './apart.js';\ndeclare function it(name: string, body: () => void): void;\nit('apart', () => { apart(); });\n"),
    ];

    /// <summary>
    /// A compiler whose end could not end every process of its tree, or whose output could be read no more as it ended, costs the graph nothing it answered: it is a whole build's, and the sync says how it ended.
    /// Red where the end of an answered bind takes each file of the language with it.
    /// </summary>
    [Theory]
    [InlineData("6", "unended")]
    [InlineData("7", "unended")]
    [InlineData("6", "unread")]
    public async Task ACompilerThatDoesNotEndWell_CostsNothingItAnswered(string major, string how)
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        var ending = await MadeAsync(graph, major);
        graph.Write("src/one.ts", "export function one() { return 2; }\n");
        ending.How = how;

        var synced = await graph.SyncAsync();

        ending.How = null;
        var edges = graph.Symbols().Edges;
        await graph.SyncAsync(rebuild: true);
        Assert.Equal(graph.Symbols().Edges.Select(edge => edge.ToString()).Order(StringComparer.Ordinal), edges.Select(edge => edge.ToString()).Order(StringComparer.Ordinal));
        Assert.Contains("did not end well: ", Assert.Single(synced.Notes), StringComparison.Ordinal);
        Assert.Contains(Ending.Why(how), synced.Notes[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// A compiler that breaks off as it is asked, whatever its run raises, costs what it had not answered: what the change does not reach stands, the sync says which compiler failed and why, what the change
    /// asks for says that it is not known, and the next sync is a whole build's again. Red where every file of the language is let go, and where nothing says it.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task ACompilerThatBreaksOff_CostsWhatItHadNotAnswered_AndIsSaid(string major)
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        var ending = await MadeAsync(graph, major);
        graph.Write("src/one.ts", "export function one() { return 2; }\n");
        ending.How = "broken";

        var synced = await graph.SyncAsync();

        Assert.StartsWith($"the codebase graph's view 'base' of run '{graph.Run.Name}': TypeScript {major}.", synced.Notes[0], StringComparison.Ordinal);
        Assert.Contains(Ending.Why("broken"), synced.Notes[0], StringComparison.Ordinal);
        Assert.Contains(graph.Symbols().Edges, edge => edge.From.EndsWith("apart.ts.apart", StringComparison.Ordinal) && edge.To.EndsWith("apart.ts.kept", StringComparison.Ordinal));

        var asked = (await OlderSideTests.AskAsync(graph, "src/one.ts")).Answer;
        Assert.Contains(asked.Lacking, lack => lack.ToString().Contains(Ending.Why("broken"), StringComparison.Ordinal));

        ending.How = null;
        await graph.SyncAsync();
        var healed = graph.Symbols().Edges.Select(edge => edge.ToString()).Order(StringComparer.Ordinal).ToList();
        await graph.SyncAsync(rebuild: true);
        Assert.Equal(graph.Symbols().Edges.Select(edge => edge.ToString()).Order(StringComparer.Ordinal), healed);
    }

    /// <summary>
    /// A compiler that breaks off at its last question, which files git ignores it compiles, costs no file its binding, and the sync says so in those words. The next sync has that told too, so one of them
    /// that declares otherwise since is seen, as by a whole build. Red where the index is kept as if none were ignored, and where the note says that files are bound to nothing.
    /// </summary>
    [Fact]
    public async Task ACompilerThatBreaksOffAtWhatGitIgnores_HasItToldByTheNextSync()
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        var breaking = new BreaksOffAt(graph.Harness.ProcessRunner) { Says = "\"needFileNameList\":true" };
        graph.Own = breaking;
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, "6");
        graph.Exclude("node_modules/", "gen/");
        graph.Write("package.json", """{ "name": "app", "type": "module" }""");
        graph.Write("tsconfig.json", """{ "compilerOptions": { "module": "esnext", "moduleResolution": "bundler", "types": [] }, "include": ["src"] }""");
        graph.Write("src/cart.ts", "export class Cart { total() { return 1; } }\n");
        graph.Write("src/make.ts", "export function make(): Held { return JSON.parse(''); }\n");
        graph.Write("src/use.ts", "import { make } from './make';\nexport function used() { return make().total(); }\n");
        await graph.CommitAsync();
        // In a folder of an included one that holds no file of the graph: nothing but the compiler tells of it.
        graph.Write("src/gen/auto.d.ts", "type Other = 1;\n");

        var synced = await graph.SyncAsync();

        Assert.True(breaking.Broke);
        Assert.Contains(" failed as it was asked which files git ignores it compiles, and a file of each of its programs is asked of again by the next sync: ", Assert.Single(synced.Notes), StringComparison.Ordinal);
        Assert.Contains(graph.Symbols().Edges, edge => edge.From == "typescript:src/use.ts.used" && edge.To == "typescript:src/make.ts.make");

        breaking.Says = null;
        graph.Write("src/gen/auto.d.ts", "type Held = import('../cart').Cart;\n");
        NothingSaid(await graph.SyncAsync());
        Assert.Contains(graph.Symbols().Edges, edge => edge.From == "typescript:src/use.ts.used" && edge.To == "typescript:src/cart.ts.Cart.total");
        await AsAWholeBuildAsync(graph);
    }

    /// <summary>
    /// The files of a project that version 7's command line does not list are not taken for none git ignores: every file is bound, the sync names the project and why, and the next has them listed, so one
    /// that declares otherwise since is seen. Red where a listing that failed is an empty one, and nothing says it.
    /// </summary>
    [Fact]
    public async Task AProjectVersion7DoesNotList_IsSaid_AndListedByTheNextSync()
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        var failing = new ListsNothing(graph.Harness.ProcessRunner) { Fails = true };
        graph.Own = failing;
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, "7");
        graph.Exclude("node_modules/", "gen/");
        graph.Write("package.json", """{ "name": "app", "type": "module" }""");
        graph.Write("tsconfig.json", """{ "compilerOptions": { "module": "esnext", "moduleResolution": "bundler", "types": [] }, "include": ["src"] }""");
        graph.Write("src/cart.ts", "export class Cart { total() { return 1; } }\n");
        graph.Write("src/make.ts", "export function make(): Held { return JSON.parse(''); }\n");
        graph.Write("src/use.ts", "import { make } from './make';\nexport function used() { return make().total(); }\n");
        await graph.CommitAsync();
        // In a folder of an included one that holds no file of the graph: nothing but the compiler tells of it.
        graph.Write("src/gen/auto.d.ts", "type Other = 1;\n");

        var synced = await graph.SyncAsync();

        var said = Assert.Single(synced.Notes);
        Assert.Contains("tsconfig.json' compiles, so which of them git ignores is not known, and the next sync asks again: ", said, StringComparison.Ordinal);
        Assert.Contains(ListsNothing.Why, said, StringComparison.Ordinal);
        Assert.Contains(graph.Symbols().Edges, edge => edge.From == "typescript:src/use.ts.used" && edge.To == "typescript:src/make.ts.make");

        failing.Fails = false;
        graph.Write("src/gen/auto.d.ts", "type Held = import('../cart').Cart;\n");
        NothingSaid(await graph.SyncAsync());
        Assert.Contains(graph.Symbols().Edges, edge => edge.From == "typescript:src/use.ts.used" && edge.To == "typescript:src/cart.ts.Cart.total");
        await AsAWholeBuildAsync(graph);
    }

    /// <summary>
    /// A project with code that does not parse, or an option version 7 takes no more, is listed though its command line ends as failed: the sync says the error and not that the files are untold, one that
    /// asks nothing of the project says nothing, and a file git ignores that declares otherwise since is seen. Red where any end but a clean one is a listing that failed.
    /// </summary>
    [Theory]
    [InlineData("export const broken = (;\n", "", "error TS1109: ")]
    [InlineData("export const broken = 1;\n", ", \"baseUrl\": \".\"", "error TS5102: Option 'baseUrl' has been removed")]
    public async Task AProjectWithAnErrorVersion7Lists_IsListed_AndTheErrorSaid(string code, string option, string error)
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        graph.Own = graph.Harness.ProcessRunner;
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, "7");
        graph.Exclude("node_modules/", "gen/");
        graph.Write("package.json", """{ "name": "app", "type": "module" }""");
        graph.Write("tsconfig.json", $"{{ \"compilerOptions\": {{ \"module\": \"esnext\", \"moduleResolution\": \"bundler\", \"types\": []{option} }}, \"include\": [\"src\"] }}");
        graph.Write("src/broken.ts", code);
        graph.Write("src/cart.ts", "export class Cart { total() { return 1; } }\n");
        graph.Write("src/make.ts", "export function make(): Held { return JSON.parse(''); }\n");
        graph.Write("src/use.ts", "import { make } from './make';\nexport function used() { return make().total(); }\n");
        await graph.CommitAsync();
        graph.Write("src/gen/auto.d.ts", "type Other = 1;\n");

        var said = Assert.Single((await graph.SyncAsync()).Notes);

        Assert.Contains("tsconfig.json' compiles, and listed its files all the same: ", said, StringComparison.Ordinal);
        Assert.Contains(error, said, StringComparison.Ordinal);
        NothingSaid(await graph.SyncAsync());

        graph.Write("src/gen/auto.d.ts", "type Held = import('../cart').Cart;\n");
        await graph.SyncAsync();
        Assert.Contains(graph.Symbols().Edges, edge => edge.From == "typescript:src/use.ts.used" && edge.To == "typescript:src/cart.ts.Cart.total");
        await AsAWholeBuildAsync(graph);
    }

    /// <summary>A machine whose TypeScript lists the files of no project while it <see cref="Fails"/>.</summary>
    private sealed class ListsNothing(IProcessRunner machine) : IProcessRunner
    {
        public const string Why = "the machine let go of the listing";

        public bool Fails { get; set; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
            => Fails && request.Arguments.Contains("--listFilesOnly") ? Task.FromResult(new ProcessResult(1, string.Empty, Why + "\n", TimeSpan.Zero, TimedOut: false)) : machine.RunAsync(request, cancellationToken);

        public ProgramLocation Locate(string command) => machine.Locate(command);

        public ProgramLocation Locate(string command, string startsIn) => machine.Locate(command, startsIn);

        public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => machine.Sees(environment);
    }

    /// <summary>
    /// Vue's tools that break off at their last question, which files they read, cost no component its binding; each they made is made again by the next sync, so a plugin of the project's own that changed
    /// since is seen. Red where the components are taken as they were, by a plugin nothing watches.
    /// </summary>
    [Fact]
    public async Task VuesToolsThatBreakOffAtWhatTheyRead_MakeTheirComponentsAgain()
    {
        const string Plugin = "module.exports = () => ({ version: 2.1, resolveEmbeddedCode(name, sfc, code) { if (code.id.startsWith('script_')) { code.content.push('import { one, two } from \"./size\";\\nconst used = one();\\n'); } } });\n";
        using var graph = await CodebaseGraphTree.CreateAsync();
        var breaking = new BreaksOffAt(graph.Harness.ProcessRunner) { Says = "\"command\":\"loaded\"" };
        await VueAsync(graph, breaking, "vue-plugin.cjs");
        graph.Exclude("vue-plugin.cjs");
        graph.Write("vue-plugin.cjs", Plugin);
        graph.Write("src/size.ts", "export function one() { return 1; }\nexport function two() { return 2; }\n");
        graph.Write("src/Item.vue", "<script setup lang=\"ts\">\nconst at = 1;\n</script>\n<template><i>{{ at }}</i></template>\n");
        await graph.CommitAsync();

        var synced = await graph.SyncAsync();

        Assert.True(breaking.Broke);
        Assert.Contains(" failed as they were asked, and which of the project's own files they read is not known, so each component they made is made again by the next sync: ", Assert.Single(synced.Notes), StringComparison.Ordinal);
        Assert.Null((await CodebaseGraphToolTests.QueriesAsync(graph)).ExtractOf("src/Item.vue")!.Lack);
        Assert.Empty(Made());

        breaking.Says = null;
        graph.Write("vue-plugin.cjs", Plugin.Replace("used = one()", "used = two()", StringComparison.Ordinal));
        NothingSaid(await graph.SyncAsync());
        Assert.Contains("const used = two();", Assert.Single(Made()), StringComparison.Ordinal);

        // And from then on, by the plugin the tools said they read.
        graph.Write("vue-plugin.cjs", Plugin);
        await graph.SyncAsync();
        Assert.Contains("const used = one();", Assert.Single(Made()), StringComparison.Ordinal);
        await AsAWholeBuildAsync(graph);

        string[] Made() => [.. Directory.EnumerateFiles(Path.Combine(graph.Run.GraphDirectory, OrchestratorLayout.GraphResolvedDirectoryName), "*.json", SearchOption.AllDirectories).Where(file => Path.GetFileName(Path.GetDirectoryName(file)) == "vue")
            .Select(file => JsonStateFile.Read<VueKept>(graph.Harness.FileSystem, file)!.Text)];
    }

    /// <summary>
    /// Vue's tools that break off as they are asked for a second component cost what they had not made: it says why, the sync names the tools, what is no component stands, and the next sync is a whole build's.
    /// Red where every file of the language is let go, and where nothing says it.
    /// </summary>
    [Fact]
    public async Task VuesToolsThatBreakOffAtASecondComponent_CostWhatTheyHadNotMade()
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        var breaking = new BreaksOffAt(graph.Harness.ProcessRunner) { Says = "\"command\":\"component\"", Time = 2 };
        await VueAsync(graph, breaking);
        graph.Write("src/size.ts", "export function one() { return 1; }\nexport function two() { return one(); }\n");
        graph.Write("src/A.vue", "<script setup lang=\"ts\">\nimport { one } from './size';\nconst at = one();\n</script>\n<template><i>{{ at }}</i></template>\n");
        graph.Write("src/B.vue", "<script setup lang=\"ts\">\nimport { two } from './size';\nconst at = two();\n</script>\n<template><i>{{ at }}</i></template>\n");
        await graph.CommitAsync();

        var synced = await graph.SyncAsync();

        Assert.True(breaking.Broke);
        Assert.Contains(synced.Notes, note => note.Contains("Vue's tools ", StringComparison.Ordinal) && note.Contains(" failed as they were asked, and each component they had not made is bound to nothing until the next sync asks again: ", StringComparison.Ordinal));
        Assert.Contains("could not be asked: ", (await CodebaseGraphToolTests.QueriesAsync(graph)).ExtractOf("src/B.vue")!.Lack!.Why, StringComparison.Ordinal);
        Assert.Contains(graph.Symbols().Edges, edge => edge.From == "typescript:src/size.ts.two" && edge.To == "typescript:src/size.ts.one");

        breaking.Says = null;
        NothingSaid(await graph.SyncAsync());
        Assert.Contains(graph.Symbols().Edges, edge => edge.From.StartsWith("vue:src/B.vue", StringComparison.Ordinal) && edge.To == "typescript:src/size.ts.two");
        await AsAWholeBuildAsync(graph);
    }

    /// <summary>
    /// What was bound from that a disk takes no more of costs no file its binding: the older record goes, the sync says why, and the next binds all of it again, as a whole build. Red where the
    /// language is let go for it, and where the older record is gone on from.
    /// </summary>
    [Fact]
    public async Task AnIndexTheDiskDoesNotTake_IsTakenOut_AndSaid()
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        await MadeAsync(graph, "6");
        var full = new FullDisk(graph.Harness.FileSystem, "index.json");
        graph.WithFiles(full);
        graph.Write("src/uses.ts", "import { one } from './one.js';\nexport function uses() { return one() + one(); }\nexport function more() { return uses(); }\n");
        full.IsFull = true;

        var synced = await graph.SyncAsync();

        Assert.True(full.Refused > 0);
        Assert.Contains($"what TypeScript and JavaScript was bound from could not be kept, so the next sync binds all of it again: {FullDisk.Why}", Assert.Single(synced.Notes), StringComparison.Ordinal);
        Assert.Contains(graph.Symbols().Edges, edge => edge.From == "typescript:src/uses.ts.more" && edge.To == "typescript:src/uses.ts.uses");
        Assert.Empty(full.Standing(graph.Run.GraphDirectory));

        full.IsFull = false;
        graph.Write("src/one.ts", "export function one() { return 2; }\n");
        NothingSaid(await graph.SyncAsync());
        Assert.Single(full.Standing(graph.Run.GraphDirectory));
        await AsAWholeBuildAsync(graph);
    }

    /// <summary>Holds that <paramref name="synced"/> says nothing, a note it does say told whole: what a machine's own end of a tool was is read there alone.</summary>
    private static void NothingSaid(CodebaseGraphSynced synced) => Assert.True(synced.Notes.Count == 0, string.Join('\n', synced.Notes));

    /// <summary>Holds that the graph is a whole build's of the same tree.</summary>
    internal static async Task AsAWholeBuildAsync(CodebaseGraphTree graph)
    {
        var edges = Edges();
        await graph.SyncAsync(rebuild: true);
        Assert.Equal(Edges(), edges);

        List<string> Edges() => [.. graph.Symbols().Edges.Select(edge => edge.ToString()).Order(StringComparer.Ordinal)];
    }

    private static Task VueAsync(CodebaseGraphTree graph, IProcessRunner runner, string? plugin = null)
    {
        graph.Own = runner;
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallVueIn(graph.Tree);
        graph.Exclude("node_modules/");
        graph.Write("package.json", """{ "name": "app", "type": "module" }""");
        graph.Write("tsconfig.json", plugin is null ? VueResolverTests.Configuration : VueResolverTests.Configuration.Replace("{ \"compilerOptions\"", $"{{ \"vueCompilerOptions\": {{ \"plugins\": [\"./{plugin}\"] }}, \"compilerOptions\"", StringComparison.Ordinal));
        return Task.CompletedTask;
    }

    /// <summary>A machine one of whose tools takes nothing more as it is asked, for the <see cref="Time"/>th time, what holds <see cref="Says"/>; none while that is null.</summary>
    private sealed class BreaksOffAt(IProcessRunner machine) : IProcessRunner
    {
        private int _asked;

        public string? Says { get; set; }

        public int Time { get; init; } = 1;

        public bool Broke { get; private set; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
            => machine.RunAsync(request.StandardInput is { } input ? request with { StandardInput = ChildInput.WrittenBy((stream, exited) => input.WriteTo(new Until(stream, this), exited)) } : request, cancellationToken);

        public ProgramLocation Locate(string command) => machine.Locate(command);

        public ProgramLocation Locate(string command, string startsIn) => machine.Locate(command, startsIn);

        public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => machine.Sees(environment);

        private sealed class Until(Stream to, BreaksOffAt breaks) : MemoryStream
        {
            public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                if (breaks.Says is { } says && Encoding.UTF8.GetString(buffer).Contains(says, StringComparison.Ordinal) && Interlocked.Increment(ref breaks._asked) == breaks.Time)
                {
                    breaks.Broke = true;
                    throw new IOException("the pipe is closed");
                }

                to.Write(buffer);
            }

            public override void Flush() => to.Flush();
        }
    }

    private static async Task<Ending> MadeAsync(CodebaseGraphTree graph, string major)
    {
        var ending = new Ending(graph.Harness.ProcessRunner);
        graph.Own = ending;
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, major);
        graph.Exclude("node_modules/");

        foreach (var (path, text) in Files)
        {
            graph.Write(path, text);
        }

        await graph.CommitAsync();
        await graph.SyncAsync();
        return ending;
    }

    /// <summary>Runs each child as it is, and, of one that is asked while it runs, ends the run as <see cref="How"/> says.</summary>
    private sealed class Ending(IProcessRunner inner) : IProcessRunner
    {
        /// <summary>How the run of a server ends: it could not be ended, its output could be read no more as it ended, or it breaks off as it is first written to; null for well.</summary>
        public string? How { get; set; }

        public static string Why(string how) => how switch
        {
            "unended" => "pid 8 could not be ended",
            "unread" => "the pipe is broken",
            _ => "the machine let go of it",
        };

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            if (How is not { } how || request.StandardInput is null)
            {
                return await inner.RunAsync(request, cancellationToken);
            }

            if (how == "broken")
            {
                throw new InvalidOperationException(Why(how));
            }

            try
            {
                return await inner.RunAsync(request, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw how == "unended" ? new ProcessStoppedException(Why(how), cancellationToken) : new IOException(Why(how));
            }
        }

        public ProgramLocation Locate(string command) => inner.Locate(command);

        public ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }
}
