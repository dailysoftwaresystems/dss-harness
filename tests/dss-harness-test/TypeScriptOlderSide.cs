using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>The older side of a change of a TypeScript file, bound by a real compiler the machine names (<see cref="TypeScriptTrees.InstallIn"/>).</summary>
internal sealed class TypeScriptOlderSide : ScriptOlderSide
{
    public override string Language => "typescript";

    protected override string Ending => "ts";

    protected override (string Declared, string Renamed, string Retyped) Area =>
        ("export function area(side: number) { return side * side; }\n", "export function surface(side: number) { return side * side; }\n", "export class area { constructor(readonly side: string) { } }\n");
}

/// <summary>The older side of a change of a JavaScript file, bound by the same compiler.</summary>
internal sealed class JavaScriptOlderSide : ScriptOlderSide
{
    public override string Language => "javascript";

    protected override string Ending => "js";

    protected override (string Declared, string Renamed, string Retyped) Area =>
        ("export function area(side) { return side * side; }\n", "export function surface(side) { return side * side; }\n", "export class area { constructor(side) { this.side = side; } }\n");
}

/// <summary>A project of a test that calls what another file declares, and one beside it that reaches something else.</summary>
internal abstract class ScriptOlderSide : OlderSide
{
    private const string Other = "export function other() { return 1; }\n";

    /// <summary>The files' extension.</summary>
    protected abstract string Ending { get; }

    /// <summary>The declaration the test reaches, and it renamed and retyped.</summary>
    protected abstract (string Declared, string Renamed, string Retyped) Area { get; }

    /// <inheritdoc/>
    public override IReadOnlyList<(string Path, string Text)> Files =>
    [
        (".gitignore", "node_modules/\n"),
        ("package.json", """{ "name": "app", "type": "module" }"""),
        ("tsconfig.json", """{ "compilerOptions": { "target": "es2022", "module": "nodenext", "strict": true, "types": [], "allowJs": true }, "include": ["src"] }"""),
        ("src/runner.d.ts", "declare function it(name: string, run: () => void): void;\n"),
        (Changed, Area.Declared + Other),
        ($"src/area.test.{Ending}", "import { area } from './area.js';\nit('measures', () => { area(2); });\n"),
        ($"src/other.test.{Ending}", "import { other } from './area.js';\nit('is apart', () => { other(); });\n"),
    ];

    /// <inheritdoc/>
    public override string Changed => $"src/area.{Ending}";

    /// <inheritdoc/>
    public override (string Removed, string Renamed, string Retyped) Newer => (Other, Area.Renamed + Other, Area.Retyped + Other);

    /// <inheritdoc/>
    public override string Test => $"src/area.test.{Ending}.'measures'";

    /// <inheritdoc/>
    public override string? Missing => string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DSSHARNESS_TYPESCRIPT_6")) ? "No TypeScript 6 is named by DSSHARNESS_TYPESCRIPT_6." : null;

    /// <inheritdoc/>
    public override async Task<CodebaseGraphTree> TreeAsync((string Path, string Text)[] files)
    {
        var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(tree.Tree, "6");

        foreach (var (path, text) in files)
        {
            tree.Write(path, text);
        }

        await tree.CommitAsync();
        await tree.SyncAsync();
        return tree;
    }
}
