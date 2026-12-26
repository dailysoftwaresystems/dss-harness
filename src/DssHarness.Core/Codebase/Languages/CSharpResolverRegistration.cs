using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The registration of C#'s resolver (<see cref="CSharpResolver"/>), found by the one scan of the core: its language, what
/// shows a project ready for its preparation (<see cref="CSharpPreparation.Ready"/>), and what help says its binding reads -
/// what the models of the members the compiler binds a call to say (<see cref="CSharpLibraries"/>).
/// </summary>
public sealed class CSharpResolverRegistration : ICodeGraphResolverRegistration
{
    /// <inheritdoc/>
    public string Language => CSharpExtractor.Name;

    /// <inheritdoc/>
    public IReadOnlyList<string> Languages => CSharpResolver.Bindings;

    /// <inheritdoc/>
    public string? ReadyWhen => CSharpPreparation.Ready;

    /// <summary>What help says binds C#: the compiler of the SDK a tree's build runs, never the one the tool ships with.</summary>
    internal const string Bound = "C# is bound by the compiler of the SDK the tree's build runs - the SDK dotnet resolves from the tree's root, by "
        + "the nearest global.json, its roll-forward and the folders its sdk.paths names, its folder the one dotnet --info's Base "
        + "Path names - that SDK's own Microsoft.CodeAnalysis, loaded "
        + "once a run beside the graph's C# code - and again, with the tree bound through the new load, as an assembly it reads "
        + "moves -, never the compiler the tool ships with nor a language version guessed; the "
        + "C# resolver's index names the SDK and the compiler's version it bound with. A tree's C# and Razor files and its project "
        + "files' Using names are read by the same compiler, before they are bound. C# is bound from .NET SDK 10 on - the SDK a build runs, never the framework a project targets, "
        + "which may be net8.0 or .NET Framework -: a project whose SDK is older, or that dotnet cannot name, is asked nothing and bound to nothing, saying why, its files read by the compiler the tool ships with where the "
        + "whole tree's is, and a change that comes to it runs every test of it. An SDK whose compiler "
        + "cannot be loaded, or that lacks a type or member the binding calls of it, reads and binds nothing, one outcome however each file was read "
        + "or bound before: every C# and Razor file of the tree - one bound before, one bound to nothing and generated code kept "
        + "out alike - unreadable with why, naming the SDK and what it lacks, and its project files' Using names untold; a "
        + "project whose own build runs another SDK, by a global.json nearer it than the root, is compiled and bound by that "
        + "SDK's compiler, loaded once a run too, and again as an assembly it reads moves: a reference between the two is linked to the declaration it names - one no "
        + "source of the tree declares, as a generator's, to none, marked unplaced naming its project and not read through -, and each "
        + "file of a build that references a project the other binds, and gives the metadata of, is marked bound in part; one whose compiler no SDK holds, or whose SDK's compiler binds nothing, is "
        + "bound to nothing, with why.";

    /// <inheritdoc/>
    public string Help
        => Bound
            + " Razor's views and Blazor's components are bound by it too, over the C# the SDK's own Razor generator writes of them as "
            + "the build runs it, each reference on the line of the .razor or .cshtml file that makes it: C# and a test that use a "
            + "component, a component that uses C#, and one that holds another are linked alike. "
            + "Reflection is a mark, in the declaration its call is part of though a lambda begins on its line: the call is linked to "
            + "the member the compiler binds it to, and what it finds as it runs is no link; which call finds or makes declarations is "
            + "what reflection's model says of that member, never a name the code writes: "
            + CSharpLibraries.ReflectionSaid
            + " - none where it is asked on a type of code outside the repository typeof names, or by a name nameof gives, which links "
            + "what it names; each assembly given to code outside the repository, which may look through its types; and each call of "
            + "a library's scanner, as its model says it by the members the compiler binds - "
            + CSharpLibraries.ScannersSaid
            + ". A type named by typeof, a type argument or nameof is a link to it wherever it is written, and one a container or a "
            + "serializer of code outside is given makes a value of it there. "
            + "Each lambda and each local function is a node of its own, reached from the member that writes it, and a method named as a "
            + "value is a link to it from the member that names it: where a delegate goes and what invokes it is not followed. "
            + "A handler an event's or a delegate's -= takes out is no link of what it runs. "
            + "A deconstruction - var (a, b) = x, a positional pattern - calls x's Deconstruct: a written one, or the one the compiler "
            + "makes of a positional record, which reads each positional property. "
            + "A construction is a link to the constructor the compiler binds it to, said or not in the code, and one that names its "
            + "type alone - as a declaration's type - makes no value of it.";

    /// <inheritdoc/>
    /// <remarks>
    /// The front of C#'s binding (<see cref="CSharpSdkResolver"/>): each tree bound through the compiler of the SDK its build
    /// runs, loaded from that SDK beside this code (<see cref="CSharpCompilers"/>).
    /// </remarks>
    public ICodeGraphResolver Make(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system) => new CSharpSdkResolver(runner, fileSystem, store, system);
}
