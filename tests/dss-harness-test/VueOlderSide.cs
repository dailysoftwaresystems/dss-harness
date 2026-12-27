using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>The older side of a change of a component of Vue's, bound by the project's own Vue tools (<see cref="TypeScriptTrees.InstallVueIn"/>).</summary>
internal sealed class VueOlderSide : OlderSide
{
    private const string Head = "<script lang=\"ts\">\n";
    private const string Other = "export function other() { return 1; }\n";
    private const string Tail = "</script>\n<template><b /></template>\n";

    /// <inheritdoc/>
    public override string Language => "vue";

    /// <inheritdoc/>
    public override IReadOnlyList<(string Path, string Text)> Files =>
    [
        (".gitignore", "node_modules/\n"),
        ("package.json", """{ "name": "app", "type": "module" }"""),
        ("tsconfig.json", VueResolverTests.Configuration),
        ("src/runner.d.ts", "declare function it(name: string, run: () => void): void;\n"),
        (Changed, $"{Head}export function area(side: number) {{ return side * side; }}\n{Other}{Tail}"),
        ("src/area.test.ts", "import { area } from './Area.vue';\nit('measures', () => { area(2); });\n"),
        ("src/other.test.ts", "import { other } from './Area.vue';\nit('is apart', () => { other(); });\n"),
    ];

    /// <inheritdoc/>
    public override string Changed => "src/Area.vue";

    /// <inheritdoc/>
    public override (string Removed, string Renamed, string Retyped) Newer =>
        (Head + Other + Tail, $"{Head}export function surface(side: number) {{ return side * side; }}\n{Other}{Tail}", $"{Head}export class area {{ constructor(readonly side: string) {{ }} }}\n{Other}{Tail}");

    /// <inheritdoc/>
    public override string Test => "src/area.test.ts.'measures'";

    /// <inheritdoc/>
    public override string? Missing => string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DSSHARNESS_VUE")) ? "No Vue tools are named by DSSHARNESS_VUE." : null;

    /// <inheritdoc/>
    public override async Task<CodebaseGraphTree> TreeAsync((string Path, string Text)[] files)
    {
        var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallVueIn(tree.Tree);

        foreach (var (path, text) in files)
        {
            tree.Write(path, text);
        }

        await tree.CommitAsync();
        await tree.SyncAsync();
        return tree;
    }
}
