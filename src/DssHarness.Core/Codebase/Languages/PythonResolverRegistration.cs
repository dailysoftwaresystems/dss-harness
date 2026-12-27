using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>The registration of Python's resolver (<see cref="PythonResolver"/>), found by the one scan of the core.</summary>
public sealed class PythonResolverRegistration : ICodeGraphResolverRegistration
{
    /// <inheritdoc/>
    public string Language => "python";

    /// <inheritdoc/>
    public string? ReadyWhen => null;

    /// <inheritdoc/>
    public string Help
        => "Python is bound by the type checker the project itself has, with its configuration, never by a name: mypy or pyright. A project is the nearest folder at or above a file whose mypy.ini, .mypy.ini, pyrightconfig.json, "
            + "pyproject.toml or setup.cfg configures one, else the tree's root. The one it configures binds it; where it configures both, or neither and both are there, mypy does, which answers of a whole project in one run where pyright "
            + "is asked of each name: configuring pyright alone chooses pyright. mypy is run as a program apart that ends by itself - never its daemon - with its cache in the graph's own place and none in the project, which an agent's first run copies from the main checkout's - a run that begins from nothing is said, with why: the one of the "
            + "environment in the project's folder or in the nearest above it - a .venv, else a venv, else the one folder that is an environment, else, of a tree inside another checkout as an agent's worktree is, the one that checkout has for the same folder, else the one the command is run in - else the one on the PATH, reading that environment's "
            + "packages. The tree's own folders come first on Python's path; where a project installed to be edited is still read from that other checkout, it is said and bound to nothing, and all its tests run. pyright is one language server a project, ended with the sync, asked of the files that changed and of those that reach one by their imports: the one of the nearest node_modules above the project, else the one on the "
            + "PATH, run by Node.js, reading that environment's packages; the package pip installs under its name is none, for it downloads the real one as it runs. Nothing is installed and no network asked: a project whose checker is not "
            + "found is bound to nothing, said with how to get it, and all its tests run. mypy's plugins and the test files pytest loads are the project's own code: over what agents wrote they, and pyright, run inside the isolation agentPolicy.isolation "
            + "asks for, and over a person's own checkout as the person runs them. "
            + "What the checker answers is a link, a type it infers from an assignment as one the code writes: mypy is asked for the bodies of functions with no annotation too, whose errors are not shown. What it does not know is none, and is said at its line: a member of a value of no known type - a "
            + "parameter with no annotation, what getattr gives, a package it finds no types of -, one a class does not declare, and, by mypy, a name of an annotation a function's own import gives. Neither says anywhere what an operator, "
            + "a with or a for runs; mypy says nothing of what super() reaches, nor of which type of a union a member is, where pyright gives each of them: those it says nothing of are no links. A call through a Protocol or a base is a link to the member that declares it, and on to each "
            + "member that stands in its place in a class built on it; a class that only has the shape of a Protocol is reached where the code makes one, and an answer of a member of it says the Protocol it may be reached through. "
            + "A file mypy cannot parse is bound to nothing, said with why, and every other is bound. Where files take one module's name from different folders - two folders of tests each with a helpers.py - mypy is run once for each, "
            + "as Python loads one module of a name in a process, and once more for the modules that have a stub beside them. mypy looks at the code of one platform: a file that asks sys.platform is asked of again for each other one of Windows, "
            + "Linux and macOS, so two runs more over those files; a file that uses such a name and does not ask itself is bound by the machine's alone. pyright is asked of one alone. What a condition on the version of Python, or on a type checker's run (TYPE_CHECKING), leaves out is looked at by neither: bound to nothing, said at its line. "
            + "What a change took away is bound as the checker binds it over the Python files as they were, copied out of the tree with what configures them; where pytest cannot load that copy - a conftest.py that reads a file of another kind -, each file of tests there leads to every fixture it may be given. mypy's records are read as versions 2.5.0 writes them (its option --export-ref-info, which it calls experimental); written otherwise, nothing is read of them, said. pyright's answers "
            + "are read as version 1.1.414 gives them. "
            + "Which fixture a test is given, the project's own pytest says - its environment's, or, of a project with no environment, the one on the PATH: asked with --fixtures-per-test of the test files whose text, conftest.py, configuration or what gives them a fixture "
            + "changed, which loads them and runs no test, read as version 9.0.2 writes it. Where there is none, or it fails, and a test asks for a fixture, that is said and all the project's tests run. A file it cannot collect, or tests of which it leaves out by an option of the project's, is said, and all its tests run where a fixture it may be given changes; pytest is asked of it again where the file, a file its error came through, what one of those imports, its configuration or the packages changed; "
            + "a fixture it names for no test is bound to nothing, said at its line.";

    /// <inheritdoc/>
    public ICodeGraphResolver Make(IProcessRunner runner, IFileSystem fileSystem, OrchestrationStore store, PlatformId system)
        => new PythonResolver(runner, fileSystem, store, () => new PythonInstalls(fileSystem, system == PlatformId.Windows, runner));
}
