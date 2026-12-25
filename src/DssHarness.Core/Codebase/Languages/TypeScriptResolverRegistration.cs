using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>The registration of TypeScript's and JavaScript's resolver (<see cref="TypeScriptResolver"/>), found by the one scan of the core.</summary>
public sealed class TypeScriptResolverRegistration : ICodeGraphResolverRegistration
{
    /// <summary>What help says binds TypeScript and JavaScript, and what of them is bound to nothing.</summary>
    internal const string Bound = "TypeScript and JavaScript are bound by the TypeScript installed for their project - the nearest "
        + "node_modules/typescript from the project's folder up to the tree's root, or to that of the checkout the tree stands in, as a worktree in the main one, version 6 and before by its own tsserver, which node on the "
        + "PATH runs, version 7 on by its own language server - with the tsconfig.json or jsconfig.json it finds for each file itself; a "
        + "project's folder is the nearest above a file that holds a package.json, a tsconfig.json or a jsconfig.json. A file none of "
        + "those includes is bound by the one other tsconfig.*.json of its folder or above that includes it; where none or several do it is "
        + "not bound, which says so with the references entry that settles it - and where it holds a test, every test of its project runs. No plugin a configuration names is loaded, nothing is "
        + "installed or written in the project, and nothing is linked by its spelling. A project with no TypeScript installed is bound to "
        + "nothing, said with how to install it, and every test of it runs.";

    /// <inheritdoc/>
    public string Language => TypeScriptExtractor.Name;

    /// <inheritdoc/>
    public IReadOnlyList<string> Languages => TypeScriptResolver.Bound;

    /// <inheritdoc/>
    public string? ReadyWhen => null;

    /// <inheritdoc/>
    public string Help
        => Bound
            + " A member called on a value of any or of no known type is a mark and no link, as is a module whose name finds no "
            + "file, and one a test runner's mock names by a string. A member is linked to what answers it where the code says it "
            + "does: a class that extends or implements, an object literal given where the interface's type is expected; a class or "
            + "an untyped literal that only happens to fit an interface is linked to none of its members.";

    /// <inheritdoc/>
    public ICodeGraphResolver Make(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system) => new TypeScriptResolver(runner, fileSystem, store, system);
}
