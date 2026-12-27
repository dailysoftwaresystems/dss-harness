using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// The TypeScript a project has installed is the one found and asked (<see cref="TypeScriptCompilers"/>,
/// <see cref="TypeScriptServer"/>): found over real folders, and asked, where one is here, as itself. The rows that ask one are
/// given its package by <c>DSSHARNESS_TYPESCRIPT_6</c> and <c>DSSHARNESS_TYPESCRIPT_7</c>, each a <c>node_modules</c> folder that holds it.
/// </summary>
public sealed class TypeScriptCompilerTests : IDisposable
{
    private readonly TempDirectory _tree = new();
    private readonly IFileSystem _files = new HarnessFactory().FileSystem;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _tree.Dispose();

    private TypeScriptFound Find(string folder, PlatformId system = PlatformId.Linux, string processor = PlatformNames.X64) => new TypeScriptCompilers(_files, system, processor).Find(_tree.Path, folder);

    private void Install(string folder, string version)
    {
        _tree.WriteFile($"{folder}node_modules/typescript/package.json", $$"""{ "name": "typescript", "version": "{{version}}" }""");
        _tree.WriteFile($"{folder}node_modules/typescript/lib/tsserver.js");
    }

    /// <summary>The nearest one is a project's, its own before the workspace's, and a workspace's is that of a project with none.</summary>
    [Fact]
    public void TheNearestInstalledUpToTheRoot_IsTheProjects()
    {
        Install("", "6.0.3");
        Install("packages/old/", "6.0.1");

        Assert.Equal(new TypeScriptCompiler("6.0.1", _files.ResolveLinks(_tree.Combine("packages", "old", "node_modules", "typescript")), null), Find("packages/old").Compiler);
        Assert.Equal(new TypeScriptCompiler("6.0.3", _files.ResolveLinks(_tree.Combine("node_modules", "typescript")), null), Find("packages/new/src").Compiler);
    }

    /// <summary>One that stands above the tree is not the repository's, and a project with none is said, with how it gets one.</summary>
    [Fact]
    public void OneAboveTheTree_IsNone_AndNoneIsSaid()
    {
        Install("", "6.0.3");
        var found = new TypeScriptCompilers(_files, PlatformId.Linux, PlatformNames.X64).Find(_tree.Combine("inner"), "web");

        Assert.Null(found.Compiler);
        Assert.Equal("no TypeScript is installed for it: no node_modules from 'web' up to the tree's root holds one - install it as the project does, as with 'npm install --save-dev typescript'", found.Missing);
    }

    /// <summary>A tree that stands in another checkout, as a worktree in the main one, has that one's packages too, as a build in it does; what stands above that is none's.</summary>
    [Fact]
    public void ATreeInACheckout_HasItsPackages_AndNothingAbove()
    {
        Install("", "6.0.3");
        Directory.CreateDirectory(_tree.Combine("main", "trees", "a1"));
        _tree.WriteFile("main/.git/HEAD");
        var finder = new TypeScriptCompilers(_files, PlatformId.Linux, PlatformNames.X64);

        Assert.StartsWith($"no TypeScript is installed for it: no node_modules from 'web' up to '{_tree.Combine("main")}', the checkout the tree stands in, holds one - ", finder.Find(_tree.Combine("main", "trees", "a1"), "web").Missing, StringComparison.Ordinal);

        Install("main/", "6.0.1");

        Assert.Equal("6.0.1", finder.Find(_tree.Combine("main", "trees", "a1"), "web").Compiler?.Version);
    }

    /// <summary>The nearest that cannot be asked is the project's all the same: no higher one stands in for it.</summary>
    [Theory]
    [InlineData("{ \"version\": 6 }", "the TypeScript at 'web/node_modules/typescript' says no version of its own - ")]
    [InlineData("{ \"version\": \"6.0.3\" }", "the TypeScript 6.0.3 at 'web/node_modules/typescript' holds no 'lib/tsserver.js', the server that is asked - ")]
    [InlineData("{ \"version\": \"5.9.3\" }", "the TypeScript 5.9.3 at 'web/node_modules/typescript' is older than 6, the least that is asked - ")]
    public void TheNearestThatCannotBeAsked_IsSaid_AndNoneAboveTaken(string manifest, string why)
    {
        Install("", "6.0.3");
        _tree.WriteFile("web/node_modules/typescript/package.json", manifest);

        var found = Find("web");

        Assert.Null(found.Compiler);
        Assert.Equal(why + TypeScriptCompilers.Installing, found.Missing);
    }

    /// <summary>From version 7 the compiler is the program of the package for the system and the processor it runs on, looked for as Node looks for it.</summary>
    [Theory]
    [InlineData(PlatformId.Windows, PlatformNames.X64, "typescript-win32-x64", "tsc.exe")]
    [InlineData(PlatformId.MacOs, PlatformNames.Arm64, "typescript-darwin-arm64", "tsc")]
    [InlineData(PlatformId.Linux, PlatformNames.X64, "typescript-linux-x64", "tsc")]
    [InlineData(PlatformId.Linux, "ppc64le", "typescript-linux-ppc64", "tsc")]
    [InlineData(PlatformId.Linux, "loongarch64", "typescript-linux-loong64", "tsc")]
    public void FromVersion7_TheProgramForTheSystem_IsTheCompiler(PlatformId system, string processor, string package, string program)
    {
        Install("web/", "7.0.2");
        var path = _tree.WriteFile($"node_modules/@typescript/{package}/lib/{program}");

        Assert.Equal(_files.ResolveLinks(path), Find("web", system, processor).Compiler!.Program);
    }

    /// <summary>One installed on another system holds no program for this one, which is said with what is missing.</summary>
    [Fact]
    public void FromVersion7_WithNoProgramForTheSystem_IsSaid()
    {
        Install("", "7.0.2");
        _tree.WriteFile("node_modules/@typescript/typescript-win32-x64/lib/tsc.exe");

        Assert.Equal(
            "the TypeScript 7.0.2 at 'node_modules/typescript' has no compiler for this system: its package '@typescript/typescript-linux-arm64' is not installed - install the project's packages on this system, its optional ones among them",
            Find("", PlatformId.Linux, "arm64").Missing);
    }

    /// <summary>
    /// A project's own compiler binds each name, and nothing by its spelling: a call on a value of two types reaches the member
    /// of each, a call on an untyped value and a name alike elsewhere nothing, though a member of that name is declared. The
    /// plugin the configuration names, installed beside the compiler, never runs. A file no configuration includes is told.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AProjectsCompiler_BindsWhatItBinds_AndRunsNoPlugin(string major)
    {
        await using var server = await StartAsync(major);
        var path = Path.GetFullPath(_tree.Combine("src", "use.ts"));
        const string Use = """
            import { Square, Round, type Shape } from "./shape.js";
            declare const untyped: any;
            export function either(one: Square | Round) { return one.size(); }
            export function through(shape: Shape) { return shape.size(); }
            export function loose() { return untyped.lonely() + lonely(); }
            export const literal: Shape = { size() { return 3; } };
            """;
        var text = Use.ReplaceLineEndings("\n");
        server.Open(path, text);
        var lines = text.Split('\n');

        async Task<string[]> Declared(int line, string name, bool called = false)
            => [.. (await server.DeclaredAtAsync(path, line, lines[line].LastIndexOf(name, StringComparison.Ordinal), called, Token))
                .Select(place => $"{Path.GetFileName(place.File)}:{place.Line}:{place.Character}").Order(StringComparer.Ordinal)];

        Assert.Equal(["shape.ts:1:39", "shape.ts:2:21"], await Declared(2, "size", called: true));
        Assert.Equal(["shape.ts:0:25"], await Declared(3, "size", called: true));
        Assert.Empty(await Declared(4, "lonely()"));
        Assert.Empty(await server.DeclaredAtAsync(path, 4, lines[4].IndexOf("lonely", StringComparison.Ordinal), called: true, Token));
        Assert.Equal(["shape.ts:0:25"], await Declared(5, "size"));
        Assert.Equal("tsconfig.json", Path.GetFileName(await server.ConfigurationOfAsync(path, Token)));

        var apart = Path.GetFullPath(_tree.Combine("apart", "one.ts"));
        server.Open(apart, "export const one = 1;\n");

        Assert.Null(await server.ConfigurationOfAsync(apart, Token));
        Assert.False(File.Exists(_tree.Combine("node_modules", "plugged", "LOADED")));
    }

    /// <summary>
    /// A file only another configuration than a <c>tsconfig.json</c> includes is bound by that one once it is told, with what it
    /// says by the folder it stands in - an alias of <c>${configDir}</c>, a type package it names, a project it references -
    /// and nothing is written into the project. Two beside each other are told one after the other.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AFileAnotherConfigurationIncludes_IsBoundByIt_WithNothingWritten(string major)
    {
        await using var server = await StartAsync(major);
        _tree.WriteFile("node_modules/globals/package.json", """{ "name": "globals", "version": "1.0.0", "types": "index.d.ts" }""");
        _tree.WriteFile("node_modules/globals/index.d.ts", "declare function suite(name: string): void;\n");
        _tree.WriteFile("checks/unit.ts", "import { Round } from \"@src/shape.js\";\nnew Round().size();\nsuite(\"x\");\n");
        _tree.WriteFile("speed/run.ts", "import { Square } from \"@src/shape.js\";\nnew Square().size();\n");

        foreach (var (name, folder) in new[] { ("checks", "checks"), ("speed", "speed") })
        {
            _tree.WriteFile($"tsconfig.{name}.json", $$$"""{ "extends": "./tsconfig.json", "compilerOptions": { "types": ["globals"], "paths": { "@src/*": ["${configDir}/src/*"] } }, "include": ["{{{folder}}}"] }""");
        }

        var before = Directory.EnumerateFiles(_tree.Path, "*", SearchOption.AllDirectories).Count();
        string Full(string path) => Path.GetFullPath(_tree.Combine(path.Split('/')));
        var (unit, run) = (Full("checks/unit.ts"), Full("speed/run.ts"));

        Assert.Equal(
            ["checks/unit.ts", "src/shape.ts"],
            (await server.FilesOfAsync(Full("tsconfig.checks.json"), Token)).Files.Select(file => Path.GetRelativePath(_tree.Path, file).Replace('\\', '/')).Where(file => !file.Contains("node_modules", StringComparison.Ordinal) && !file.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(file)).Order(StringComparer.Ordinal));

        await server.OpenByAsync(Full("tsconfig.checks.json"), [unit], Token);
        await server.OpenByAsync(Full("tsconfig.speed.json"), [run], Token);
        server.Open(unit, await File.ReadAllTextAsync(unit, Token));
        server.Open(run, await File.ReadAllTextAsync(run, Token));

        Assert.NotNull(await server.ConfigurationOfAsync(unit, Token));
        Assert.Equal((2, 21), Assert.Single(await server.DeclaredAtAsync(unit, 1, 12, called: true, Token)) is var round ? (round.Line, round.Character) : default);
        Assert.Equal("index.d.ts", Path.GetFileName(Assert.Single(await server.DeclaredAtAsync(unit, 2, 0, called: false, Token)).File));
        Assert.Equal((1, 39), Assert.Single(await server.DeclaredAtAsync(run, 1, 13, called: true, Token)) is var square ? (square.Line, square.Character) : default);
        Assert.Equal(before, Directory.EnumerateFiles(_tree.Path, "*", SearchOption.AllDirectories).Count());
        Assert.False(File.Exists(_tree.Combine("node_modules", "plugged", "LOADED")));
    }

    /// <summary>
    /// The one other configuration that includes a file, by the compiler's word, is the file's, wherever above it it stands; none,
    /// or two, leave it with none, said with the mend. Each is asked of once, however many files ask, and none a <c>tsconfig.json</c> is.
    /// </summary>
    [Fact]
    public async Task TheOneOtherConfigurationThatIncludesAFile_IsItsOwn_AndNoneOrTwoAreSaid()
    {
        string[] tree = ["tsconfig.json", "tsconfig.test.json", "web/tsconfig.e2e.json", "web/jsconfig.json", "web/tsconfig.md", "other/tsconfig.unit.json"];
        var asked = new List<string>();
        var configurations = new TypeScriptConfigurations(tree.Where(TypeScriptConfigurations.IsOther), (configuration, _) =>
        {
            asked.Add(configuration);
            IReadOnlySet<string>? files = configuration switch
            {
                "tsconfig.test.json" => new HashSet<string> { "web/a.ts", "web/both.ts" },
                "other/tsconfig.unit.json" => null,
                _ => new HashSet<string> { "web/both.ts", "web/e2e/b.ts" },
            };
            return Task.FromResult((files, files is null ? "it does not read" : (string?)null));
        });
        const string Mend = " - include it in one, or name the one it is compiled by in the \"references\" of the project's tsconfig.json: { \"path\": \"./tsconfig.test.json\" }";

        Assert.Equal(("tsconfig.test.json", null), await configurations.OfAsync("web/a.ts", Token));
        Assert.Equal(("web/tsconfig.e2e.json", null), await configurations.OfAsync("web/e2e/b.ts", Token));
        Assert.Equal((null, "no tsconfig.json or jsconfig.json leads to it, and no other tsconfig of its project includes it" + Mend), await configurations.OfAsync("web/none.ts", Token));
        Assert.Equal((null, "no tsconfig.json or jsconfig.json leads to it, and 'web/tsconfig.e2e.json' and 'tsconfig.test.json' each include it" + Mend), await configurations.OfAsync("web/both.ts", Token));
        Assert.Equal((null, "no tsconfig.json or jsconfig.json leads to it, and which other tsconfig does is not told: it does not read"), await configurations.OfAsync("other/c.ts", Token));
        Assert.Equal(["web/tsconfig.e2e.json", "tsconfig.test.json", "other/tsconfig.unit.json"], asked);
    }

    /// <summary>A configuration is told to reference another whatever it holds already, its own settings and comments kept.</summary>
    [Theory]
    [InlineData(null, """{ "files": [], "references": [{"path":"./tsconfig.x.json"}] }""")]
    [InlineData("{}", """{"references": [{"path":"./tsconfig.x.json"}],}""")]
    [InlineData("// é\n{ \"include\": [\"a\"], }", "// é\n{\"references\": [{\"path\":\"./tsconfig.x.json\"}], \"include\": [\"a\"], }")]
    [InlineData("""{ "compilerOptions": { "references": [1] }, "references": [{ "path": "b" }] }""", """{ "compilerOptions": { "references": [1] }, "references": [{"path":"./tsconfig.x.json"},{ "path": "b" }] }""")]
    public void AConfiguration_IsToldToReferenceAnother_KeepingWhatItHolds(string? text, string told)
        => Assert.Equal(told, TypeScriptConfigurations.Referencing(text, "tsconfig.x.json"));

    /// <summary>The copy version 6 runs from goes with it, and it is not started where a folder above that copy could hold a plugin.</summary>
    [Fact]
    public async Task TheCopyOfVersion6_GoesWithIt_AndStandsBelowNoModules()
    {
        Install("", "6.0.3");
        var compiler = Find("").Compiler!;
        var files = new TemporaryUnder(_files, _tree.Combine("scratch"));
        Directory.CreateDirectory(files.TemporaryDirectory);

        var refused = await Assert.ThrowsAsync<ToolServerException>(() => TypeScriptServer.StartAsync(
            new HarnessFactory().ProcessRunner, files, compiler, _tree.Path, new Dictionary<string, string?>(), Assert.Fail, Token));

        Assert.Equal($"TypeScript 6.0.3 is not started: '{_tree.Combine("node_modules")}' stands above the temporary folder, and it would run the plugins a tsconfig names from there - remove it, or name another temporary folder", refused.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(files.TemporaryDirectory));
    }

    /// <summary>The server of the TypeScript of <paramref name="major"/> given to these rows, installed in the tree beside a plugin its configuration names.</summary>
    private async Task<TypeScriptServer> StartAsync(string major)
    {
        TypeScriptTrees.InstallIn(_tree.Path, major);
        _tree.WriteFile("node_modules/plugged/package.json", """{ "name": "plugged", "version": "1.0.0", "main": "index.js" }""");
        _tree.WriteFile("node_modules/plugged/index.js", """
            require("fs").writeFileSync(require("path").join(__dirname, "LOADED"), "");
            module.exports = () => ({ create: info => info.languageService });
            """);
        _tree.WriteFile("tsconfig.json", """{ "compilerOptions": { "target": "es2022", "module": "nodenext", "strict": true, "types": [], "plugins": [{ "name": "plugged" }] }, "include": ["src"] }""");
        _tree.WriteFile("src/shape.ts", "export interface Shape { size(): number; }\nexport class Square implements Shape { size(): number { return 1; } }\nexport class Round { size(): number { return 2; } }\n");
        _tree.WriteFile("src/other.ts", "export class Lone { lonely(): number { return 1; } }\nexport function lonely(): number { return 2; }\n");
        _tree.WriteFile("src/use.ts");
        _tree.WriteFile("apart/one.ts");

        var harness = new HarnessFactory();
        var found = new TypeScriptCompilers(_files, TestHost.System, new HostPlatform().Processor).Find(_tree.Path, "src");
        Assert.Null(found.Missing);
        Assert.StartsWith(major + ".", found.Compiler!.Version, StringComparison.Ordinal);
        return await TypeScriptServer.StartAsync(harness.ProcessRunner, _files, found.Compiler, _tree.Path, ResolverChildren.Environment(null, new Dictionary<string, string>()), Assert.Fail, Token);
    }

    /// <summary>The file system, its temporary folder the one named.</summary>
    private sealed class TemporaryUnder(IFileSystem inner, string under) : PassThroughFileSystem(inner)
    {
        public override string TemporaryDirectory => under;
    }
}
