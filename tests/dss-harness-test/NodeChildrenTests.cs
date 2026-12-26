using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>What the tools of TypeScript are started by for the graph leaves nothing of theirs on the machine, and fetches nothing.</summary>
public sealed class NodeChildrenTests
{
    /// <summary>The real tools that turn on Node's cache of compiled code by themselves write none in the machine's temporary folder: it is kept by the path a tool stands at, and nothing removes it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AToolNodeRuns_LeavesNoCompiledCodeInTheTemporaryFolder(bool components)
    {
        using var temporary = new TempDirectory();
        var runner = new WithTemporary(new HarnessFactory().ProcessRunner, temporary.Path);
        using var tree = new TypeScriptTrees(runner: runner);

        if (components)
        {
            tree.InstallVue();
            tree.Write("src/Cart.vue", "<script setup lang=\"ts\">\nimport { total } from './cart';\nconst said = total();\n</script>\n<template><p>{{ said }}</p></template>\n");
        }
        else
        {
            tree.Install("6");
        }

        tree.Write("tsconfig.json", """{ "compilerOptions": { "module": "esnext", "moduleResolution": "bundler", "types": [] }, "include": ["src"] }""");
        tree.Write("package.json", """{ "name": "app", "type": "module" }""");
        tree.Write("src/cart.ts", "export function total() { return 1; }\n");
        tree.Write("src/use.ts", "import { total } from './cart';\nexport function used() { return total(); }\n");
        await tree.BindAsync();

        Assert.Contains("node", runner.Started);
        Assert.Contains(tree.LinksOf(components ? "src/Cart.vue" : "src/use.ts"), link => link.EndsWith("src/cart.ts.total", StringComparison.Ordinal));
        Assert.Empty(Directory.EnumerateDirectories(temporary.Path, "*compile-cache*"));
    }

    /// <summary>
    /// The real compiler of each version, shown JavaScript no configuration includes, fetches no declarations for the packages it takes: an editor's would by npm, into a folder of the person's. None can
    /// be fetched here, whatever it does: its path holds no program.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task ACompilerShownAFileOfNoConfiguration_FetchesNoDeclarations(string major)
    {
        using var temporary = new TempDirectory();
        var heard = new HeardRunner(new WithTemporary(new HarnessFactory().ProcessRunner, temporary.Path, major == "7"));
        using var tree = new TypeScriptTrees(runner: heard);
        tree.Install(major);
        tree.Write("package.json", """{ "name": "app", "dependencies": { "lodash": "4" } }""");
        tree.Write("use.js", "const _ = require('lodash');\nfunction used() { return _.map([], one => one); }\nmodule.exports = { used };\n");
        await tree.BindAsync();

        Assert.True(
            major == "6" ? heard.Started.Contains("--disableAutomaticTypingAcquisition") : heard.Said.ToString().Contains("\"initializationOptions\":{\"userPreferences\":{\"disableAutomaticTypeAcquisition\":true}}", StringComparison.Ordinal),
            string.Join(' ', heard.Started));
        Assert.Empty(Directory.EnumerateFiles(temporary.Path, "package.json", SearchOption.AllDirectories));
    }

    /// <summary>Has each child take <paramref name="temporary"/> for the machine's temporary folder, whichever of its names a system reads, and, where it is to stand <paramref name="alone"/>, for the person's own folders too, with no program on its path.</summary>
    private sealed class WithTemporary(IProcessRunner inner, string temporary, bool alone = false) : IProcessRunner
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Started { get; } = new();

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Started.Enqueue(Path.GetFileNameWithoutExtension(request.FileName));
            var environment = new Dictionary<string, string?>(request.Environment ?? new Dictionary<string, string?>(), StringComparer.Ordinal);

            foreach (var name in (string[])["TEMP", "TMP", "TMPDIR", .. alone ? (string[])["HOME", "USERPROFILE", "LOCALAPPDATA", "APPDATA", "XDG_CACHE_HOME", "PATH"] : []])
            {
                environment[name] = temporary;
            }

            return inner.RunAsync(request with { Environment = environment }, cancellationToken);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }
}
