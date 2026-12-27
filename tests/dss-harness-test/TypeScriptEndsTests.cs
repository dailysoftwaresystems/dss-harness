using System.Text;
using DssHarness.Core.Codebase;
using DssHarness.Core.Hosts;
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
