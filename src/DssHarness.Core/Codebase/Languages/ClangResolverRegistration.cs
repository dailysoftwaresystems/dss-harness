using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>The registration of C's and C++'s resolver (<see cref="ClangResolver"/>), found by the one scan of the core: its languages, and what help says it binds and reads.</summary>
public sealed class ClangResolverRegistration : ICodeGraphResolverRegistration
{
    /// <inheritdoc/>
    public string Language => "cpp";

    /// <inheritdoc/>
    public IReadOnlyList<string> Languages => ClangResolver.Bound;

    /// <summary>None: a leg's build configures the tree, and nothing of the graph's does.</summary>
    public string? ReadyWhen => null;

    /// <inheritdoc/>
    public string Help
        => "C and C++ are bound by clang itself, through the library of an installed one (libclang) - LLVM's own or Visual Studio's clang on Windows, Xcode's or its "
            + "Command Line Tools' on macOS, /usr/lib/llvm-* on Linux, the newest; never one of the tree's or of the PATH -, whatever compiler builds the project: each file as each "
            + $"build directory under the tree's {VariantKey.BuildRootName}/ compiles it, by CMake's file API or its {ClangCompiles.FileName} - a worktree with no build yet as the main checkout's compiles it, where that is configured from the same files -, with the headers of the "
            + "Visual Studio toolset or the gcc that build uses. A name is linked to the body of what clang says it is, whatever file holds it, else to its declarations; "
            + "a call of a virtual method leads on to what overrides it. What GoogleTest or Boost.Test runs around a whole program, and a main that runs the tests, choose the tests of the programs CMake says their file is built into. A header is bound by each file that includes it. What a file takes in of a C++20 module is bound to the lines of the module's own files: that clang's program makes a file of each module, once, by the options the build compiles its interface with, and keeps it beside the graph. Bound to nothing, and said: a file no build "
            + "compiles, and one clang finds an error in, with its words - where a change comes to that one, every test of each file that includes it runs. A project none of whose builds "
            + "is there, nor one of the main checkout's that can be read for it, a machine without such a clang, a compile with an option this tool does not know to be safe to hand clang, headers made for a clang of another version, and a "
            + "file whose reading ended the process that read it: every test of the project runs, and why is said, with the clang. Clang reads as many files at once as the graph "
            + "reads any, in a process each that ends with them: a file of a large test framework took up to about 460 MB in one, so 16 at once may take 7 GB.";

    /// <inheritdoc/>
    public ICodeGraphResolver Make(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system) => Make(runner, fileSystem, store, system, CodeGraphHeavyWork.Unheld);

    /// <inheritdoc/>
    public ICodeGraphResolver Make(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system, CodeGraphHeavyWork heavy)
    {
        var machine = new HostPlatform();

        return new ClangResolver(
            new ClangReaders(runner, DetachedProcessLauncher.Self()),
            new ClangInstalls(machine, fileSystem, new DeveloperEnvironmentProbe(machine, runner, fileSystem)).FindAsync,
            new CMakeToolchainReader(fileSystem, machine),
            fileSystem,
            system,
            store.HoldGraphResolvedAsync) { Heavy = heavy };
    }
}
