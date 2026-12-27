using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>What a framework generates in a folder git ignores is followed as the compiler takes it in, wherever it lies: the types it adds, and the configuration a project's own extends.</summary>
public sealed class TypeScriptGeneratedTests
{
    private const string Use = "typescript:src/use.ts.used";

    /// <summary>
    /// A generated file that adds to a package's type is followed in each layout frameworks write one: a folder a configuration includes, one that a configuration git ignores itself includes, one only another
    /// generated file names, and one the compiler finds under all it includes. What moves behind it, and what it extends once it is written again with no edit beside, ask who uses the type.
    /// </summary>
    [Theory]
    [InlineData("6", "next")]
    [InlineData("7", "next")]
    [InlineData("6", "nuxt")]
    [InlineData("7", "nuxt")]
    [InlineData("6", "svelte")]
    [InlineData("7", "svelte")]
    [InlineData("6", "all")]
    [InlineData("7", "all")]
    public async Task WhatIsGenerated_IsFollowedWhereverItLies(string major, string layout)
    {
        using var graph = await ShopAsync(major);
        var generated = Lay(graph, layout);
        await graph.CommitAsync();
        Generate("Custom", "custom");
        await graph.SyncAsync();
        Assert.Equal(["typescript:src/custom.ts.Custom.toBeTotal"], Called(graph));

        graph.Write("src/custom.ts", "export interface Under { toBeDeep(): void; toBeTotal(): void }\nexport interface Custom extends Under { }\n");
        await SettledAsync(graph);
        Assert.Equal(["typescript:src/custom.ts.Under.toBeTotal"], Called(graph));

        Generate("Others", "others");
        await SettledAsync(graph);
        Assert.Equal(["typescript:src/others.ts.Others.toBeTotal"], Called(graph));

        graph.Restarted();
        graph.Write("src/others.ts", "export interface Under { toBeTotal(): void }\nexport interface Others extends Under { }\n");
        await SettledAsync(graph);
        Assert.Equal(["typescript:src/others.ts.Under.toBeTotal"], Called(graph));

        void Generate(string type, string from) => Put(graph, generated, Adding(type, $"{string.Concat(Enumerable.Repeat("../", generated.Count(one => one == '/')))}src/{from}"));
    }

    /// <summary>A generated folder a configuration includes that comes after the graph was made binds what was bound to nothing, with no edit beside; and one the compiler alone finds does at the next edit.</summary>
    [Theory]
    [InlineData("6", "next")]
    [InlineData("7", "next")]
    [InlineData("6", "all")]
    [InlineData("7", "all")]
    public async Task WhatIsGeneratedLater_BindsWhatWasBoundToNothing(string major, string layout)
    {
        using var graph = await ShopAsync(major);
        var generated = Lay(graph, layout);
        graph.Write("src/apart.ts", "export function apart() { return 1; }\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Assert.Empty(Called(graph));

        Put(graph, generated, Adding("Custom", $"{(layout == "next" ? "../../" : "../")}src/custom"));

        if (layout == "all")
        {
            graph.Write("src/apart.ts", "export function apart() { return 2; }\n");
        }

        await SettledAsync(graph);
        Assert.Equal(["typescript:src/custom.ts.Custom.toBeTotal"], Called(graph));
    }

    /// <summary>A configuration git ignores that a project's own extends is one the project is compiled by: once it is written again, or comes, the files are bound by what it says now.</summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AGeneratedConfiguration_IsOneTheProjectIsCompiledBy(string major)
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, major);
        graph.Exclude("node_modules/", ".svelte-kit/");
        graph.Write("package.json", """{ "name": "app", "type": "module" }""");
        graph.Write("tsconfig.json", """{ "extends": "./.svelte-kit/tsconfig.json" }""");
        graph.Write("src/lib/cart.ts", "export function total() { return 1; }\n");
        graph.Write("src/other/cart.ts", "export function total() { return 2; }\n");
        graph.Write("src/use.ts", "import { total } from '$lib/cart';\nexport function used() { return total(); }\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Assert.Empty(Called(graph));

        Put(graph, ".svelte-kit/tsconfig.json", Configured("lib"));
        await SettledAsync(graph);
        Assert.Equal(["typescript:src/lib/cart.ts.total"], Called(graph));

        Put(graph, ".svelte-kit/tsconfig.json", Configured("other"));
        await SettledAsync(graph);
        Assert.Equal(["typescript:src/other/cart.ts.total"], Called(graph));

        static string Configured(string folder)
            => $$"""{ "compilerOptions": { "module": "esnext", "moduleResolution": "bundler", "types": [], "paths": { "$lib/*": ["../src/{{folder}}/*"] } }, "include": ["ambient.d.ts", "../src/**/*"] }""";
    }

    /// <summary>A tree whose one call is bound by what a file git ignores adds to a package's type.</summary>
    private static async Task<CodebaseGraphTree> ShopAsync(string major)
    {
        var graph = await CodebaseGraphTree.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, major);
        graph.Exclude("node_modules/", ".next/", ".nuxt/", ".svelte-kit/", "gen/");
        graph.Write("node_modules/checks/package.json", """{ "name": "checks", "version": "1.0.0", "types": "index.d.ts" }""");
        graph.Write("node_modules/checks/index.d.ts", "export interface Assertion<T> { toBe(other: T): void }\nexport function expect<T>(value: T): Assertion<T>;\n");
        graph.Write("package.json", """{ "name": "app", "type": "module" }""");
        graph.Write("src/custom.ts", "export interface Under { toBeDeep(): void }\nexport interface Custom extends Under { toBeTotal(): void }\n");
        graph.Write("src/others.ts", "export interface Others { toBeTotal(): void }\n");
        graph.Write("src/use.ts", "import { expect } from 'checks';\nexport function used() { expect(1).toBeTotal(); }\n");
        return graph;
    }

    /// <summary>Writes the configurations of <paramref name="layout"/>, and answers the path of the file it generates.</summary>
    private static string Lay(CodebaseGraphTree graph, string layout)
    {
        const string Options = "\"compilerOptions\": { \"module\": \"esnext\", \"moduleResolution\": \"bundler\", \"types\": [] }";

        switch (layout)
        {
            case "next":
                graph.Write("tsconfig.json", $$"""{ {{Options}}, "include": ["src", ".next/types/**/*.ts"] }""");
                return ".next/types/more.d.ts";
            case "nuxt":
                graph.Write("tsconfig.json", """{ "extends": "./.nuxt/tsconfig.json" }""");
                Put(graph, ".nuxt/tsconfig.json", $$"""{ {{Options}}, "include": ["./nuxt.d.ts", "../src/**/*"] }""");
                Put(graph, ".nuxt/nuxt.d.ts", "/// <reference path=\"types/more.d.ts\" />\nexport {};\n");
                return ".nuxt/types/more.d.ts";
            case "svelte":
                graph.Write("tsconfig.json", """{ "extends": "./.svelte-kit/tsconfig.json" }""");
                Put(graph, ".svelte-kit/tsconfig.json", $$"""{ {{Options}}, "include": ["ambient.d.ts", "../src/**/*"] }""");
                return ".svelte-kit/ambient.d.ts";
            default:
                graph.Write("tsconfig.json", $$"""{ {{Options}} }""");
                return "gen/more.d.ts";
        }
    }

    private static string Adding(string type, string from) => $"import type {{ {type} }} from '{(from.StartsWith("..", StringComparison.Ordinal) ? from : $"./{from}")}';\ndeclare module 'checks' {{ interface Assertion<T> extends {type} {{ }} }}\n";

    /// <summary>Writes what git ignores, which no commit holds.</summary>
    private static void Put(CodebaseGraphTree graph, string path, string text)
    {
        var full = Path.Combine([graph.Tree, .. path.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private static string[] Called(CodebaseGraphTree graph)
        => [.. graph.Symbols().Edges.Where(edge => edge.From == Use && edge.Kind == CodeEdgeKinds.Calls).Select(edge => edge.To).Order(StringComparer.Ordinal)];

    /// <summary>Syncs, and holds what the graph is to what a whole build of the same tree makes.</summary>
    private static async Task SettledAsync(CodebaseGraphTree graph)
    {
        await graph.SyncAsync();
        var (edges, digest) = (graph.Symbols().Edges, graph.Manifest().Digest);
        await graph.SyncAsync(rebuild: true);
        Assert.Empty(edges.Except(graph.Symbols().Edges).Select(edge => $"no whole build has {edge}").Concat(graph.Symbols().Edges.Except(edges).Select(edge => $"a whole build has {edge}")));
        Assert.Equal(graph.Manifest().Digest, digest);
    }
}
