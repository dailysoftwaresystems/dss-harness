using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>The registration of Dart's resolver (<see cref="DartResolver"/>), found by the one scan of the core.</summary>
public sealed class DartResolverRegistration : ICodeGraphResolverRegistration
{
    /// <inheritdoc/>
    public string Language => DartExtractor.Name;

    /// <inheritdoc/>
    public string? ReadyWhen => null;

    /// <inheritdoc/>
    public string Help
        => "Dart is bound by the analyzer of the project's own Dart SDK, never by a name alike: the Flutter FVM pins for the package "
            + "(.fvmrc or .fvm/fvm_config.json, in FVM's cache), else the Flutter its packages were resolved with, else the dart or "
            + "flutter on the PATH. Nothing is fetched and nothing of the project is run - no pub get, no build_runner, no analyzer "
            + "plugin -, no telemetry is sent, and what the analyzer keeps, its settings with it, stands in the graph's own folder and never in the user's. The flutter "
            + "program, which may update itself, is never started: the analyzer is the Dart SDK's in it. A package with no .dart_tool/package_config.json that lists it, or whose packages are not "
            + "where that says, is not prepared: its files are bound to nothing, with the dart pub get or flutter pub get that prepares it, "
            + "and so are those of a package whose SDK is not on the machine, with what installs it, or whose .fvmrc pins what is no version's name; the rest of the graph goes on. "
            + "In a worktree, a package of the repository that was resolved to the main checkout's copy is the worktree's own. "
            + "A file the analyzer fails on alone is bound to nothing, and where a change is in it, or in a file it imports at any remove, every test of each file that imports it runs, said with the analyzer's words. "
            + "A call on a value of the type dynamic is bound to nothing and said, and so is where a function's value goes, a call of a "
            + "value whose type declares call, and what dart:mirrors finds. An operator that compares by order (<, >, <=, >=) on a "
            + "dynamic value, and a relational pattern's (case > limit), are bound to nothing and not said. A member an interface, a base or a mixin declares leads to each that answers it. "
            + "A name an import with a condition gives (if (dart.library.io) ...) is bound in each file it may take, by the analyzer asked with each condition. "
            + "What a generator wrote is followed where it is there, though git ignores it; where it is not, the file that names it says what writes it.";

    /// <inheritdoc/>
    public ICodeGraphResolver Make(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system) => new DartResolver(runner, fileSystem, store, system);
}
