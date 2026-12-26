using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>The registration of TypeScript's, JavaScript's and Vue's resolver (<see cref="TypeScriptResolver"/>), found by the one scan of the core.</summary>
public sealed class TypeScriptResolverRegistration : ICodeGraphResolverRegistration
{
    /// <summary>What help says binds TypeScript, JavaScript and Vue, and what of them is bound to nothing.</summary>
    internal const string Bound = "TypeScript and JavaScript are bound by the TypeScript installed for their project - the nearest "
        + "node_modules/typescript from the project's folder up to the tree's root, or to that of the checkout the tree stands in, as a worktree in the main one, version 6 by its own tsserver, which node on the "
        + "PATH runs, version 7 on by its own language server - with the tsconfig.json or jsconfig.json it finds for each file itself; a "
        + "project's folder is the nearest above a file that holds a package.json, a tsconfig.json or a jsconfig.json. A file none of "
        + "those includes is bound by the one other tsconfig.*.json of its folder or above that includes it, and where "
        + "none does, by the project that TypeScript makes for it by itself, as an editor shows it, by what its package.json says; where several do it is "
        + "not bound, which says so with the references entry that settles it - and where it holds a test, every test of its project runs. No plugin a configuration names is loaded, nothing is "
        + "installed or written in the project, and nothing is linked by its spelling. A project with no TypeScript installed, or with one before 6, is bound to "
        + "nothing, said with how to install it, and every test of it runs. A Vue component is bound by the same TypeScript over what the "
        + "project's own Vue tools make of it - @vue/language-core from version 3.2 on, the copy the project's vue-tsc loads, or, with none, the nearest installed or the one beside the "
        + "@vue/typescript-plugin that brings it, run by node as the project's code it is, inside the isolation, with TypeScript 6, "
        + "for no later one loads in node - each name where the component's file writes it, by the configuration those tools say includes it. A "
        + "component a declaration registers for every template (interface GlobalComponents) is bound by that; a tag no import, option or "
        + "declaration names is a mark and no link. With no such tools the project's components are bound to nothing, said with how to "
        + "install them, and every test of it runs.";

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
            + "an untyped literal that only happens to fit an interface is linked to none of its members. An edit has "
            + "the compiler asked again of the file itself and of those whose code takes what the edit moved. What a Vue "
            + "component shows others is not told, so an edit of one asks every file that uses it, and those that use what "
            + "is made of it. What a framework generates and git ignores is followed too, wherever the compiler takes it "
            + "from but an installed package, .next/types, .nuxt and .svelte-kit among them, and so is a configuration there "
            + "that a project's own extends: once either is written again, the next sync binds by it with no edit beside. A new "
            + "folder of generated files that no include of a configuration names is seen at the next edit of its project.";

    /// <inheritdoc/>
    public ICodeGraphResolver Make(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system) => new TypeScriptResolver(runner, fileSystem, store, system);
}
