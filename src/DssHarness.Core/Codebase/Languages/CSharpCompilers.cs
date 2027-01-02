using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.Loader;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The compilers a run binds C# with: the compiler of the SDK a tree's build runs - the SDK <c>dotnet</c> itself resolves
/// where the build is run, by the nearest global.json, its roll-forward and its <c>sdk.paths</c>, asked of it
/// (<see cref="SdkAsync"/>) - its <c>Microsoft.CodeAnalysis</c> and <c>Microsoft.CodeAnalysis.CSharp</c> loaded from that
/// SDK's own folder (<c>Roslyn/bincore</c>, the compiler its builds run) into a load context of their own, one a process for
/// each compiler by its assemblies' content and kept until the process ends (<see cref="CompilerContext"/>), and
/// the C# part loaded again there (<see cref="CoreParts.CSharp"/>), so the resolver that binds the tree runs through that
/// SDK's compiler while the core and every other assembly stay the process's own. One load an SDK, kept for the run while
/// the assemblies it read stand as they were (<see cref="Loads"/>): every tree whose build runs that SDK is bound through the
/// one load, as each project of another tree's whose own build runs it is (<see cref="At"/>).
/// The part is built against the compiler package it ships with as a contract; before a load is used, each type and member
/// of the compiler the part names is resolved through the SDK's compiler (<see cref="Lacking"/>): an SDK whose compiler lacks any is said with why, never run - the tree's reading cannot be had, so each of its C# and Razor files is
/// unreadable with that why, one outcome however each was read or bound before.
/// </summary>
/// <param name="runner">Asks <c>dotnet</c> which SDK a build runs.</param>
/// <param name="fileSystem">Reads the part's own metadata and looks for the SDK's compiler.</param>
/// <param name="system">The system this machine is, which a build tool the resolvers it makes ask runs on, as the platform seam says it.</param>
/// <param name="own">The names of the tool's environment, which a child would otherwise inherit; the process's own where none are given.</param>
internal sealed class CSharpCompilers(IProcessRunner runner, IFileSystem fileSystem, PlatformId system, IEnumerable<string>? own = null) : ICompilerLoader
{
    /// <summary>The compiler's assemblies loaded from an SDK, each by its name: every other is the process's own.</summary>
    internal static readonly IReadOnlyList<string> CompilerAssemblies = ["Microsoft.CodeAnalysis", "Microsoft.CodeAnalysis.CSharp"];

    /// <summary>
    /// The path of each assembly a load of the compiler at <paramref name="folder"/> reads (<see cref="CompilerAssemblies"/>):
    /// what decides whether it loads, so what a project's key watches of the compiler its build runs.
    /// </summary>
    /// <param name="folder">The compiler's folder.</param>
    internal static IEnumerable<string> AssembliesAt(string folder) => CompilerAssemblies.Select(name => Path.Combine(folder, name + ".dll"));

    /// <summary>The folder below an SDK's its builds name the compiler's targets by (<c>$(RoslynTargetsPath)</c>).</summary>
    internal const string Targets = "Roslyn";

    /// <summary>
    /// The folder that holds the compiler a build runs, below the one it names the compiler's targets by
    /// (<c>$(RoslynTargetsPath)/bincore</c>): the one owner of where a compiler is, whether a project's evaluation names its
    /// targets (<see cref="CSharpProjects"/>) or an SDK's folder is known (<see cref="Of"/>).
    /// </summary>
    /// <param name="targets">The folder the build names the compiler's targets by.</param>
    internal static string CompilerBelow(string targets) => Path.Combine(targets, "bincore");

    /// <summary>The environment every child of C#'s toolchain runs with (<see cref="ResolverChildren.Environment"/>).</summary>
    private readonly Dictionary<string, string?> _environment = ResolverChildren.Environment(own, CSharpProjects.Settings);

    /// <summary>
    /// The oldest .NET SDK C# is bound with. It is the SDK a build runs, never the framework a project is built for: a project of <c>net8.0</c> or .NET Framework is bound as any
    /// other where an SDK from this one on builds it.
    /// </summary>
    internal const int OldestSdk = 10;

    /// <summary>Why nothing whose build runs SDK <paramref name="version"/> is bound, the one owner of the rule (<see cref="OldestSdk"/>); null where it is one C# is bound with.</summary>
    /// <param name="version">An SDK's version, as <c>dotnet --version</c> says it.</param>
    internal static string? TooOld(string version)
        => int.TryParse(version.AsSpan(0, Math.Max(version.IndexOf('.', StringComparison.Ordinal), 0)), NumberStyles.None, CultureInfo.InvariantCulture, out var major) && major >= OldestSdk
            ? null
            : $"its build runs .NET SDK {version}, and C# is bound from .NET SDK {OldestSdk} on: install .NET SDK {OldestSdk} or later and have its global.json name that one - the frameworks it targets may stay as they are";

    /// <summary>The label of the line of <c>dotnet --info</c> that names the folder of the SDK it runs (<see cref="SdkAsync"/>).</summary>
    internal const string BasePath = "Base Path:";

    /// <summary>
    /// The variable that tells <c>dotnet</c> the language it speaks in: <c>--info</c> is asked in English, so the line that
    /// names the SDK's folder reads alike on every machine (<see cref="SdkAsync"/>).
    /// </summary>
    internal const string UiLanguage = "DOTNET_CLI_UI_LANGUAGE";

    /// <summary>
    /// Each SDK's compiler loaded this run, by the SDK's folder, with what decides it: the id of each assembly a load of it
    /// reads, as it stood when it was loaded (<see cref="Decides"/>).
    /// </summary>
    private readonly Dictionary<string, (CSharpCompiler Compiler, string Decides)> _loaded = new(StringComparer.Ordinal);

    /// <summary>
    /// The SDK <c>dotnet</c> answered of each choice of one this run asked it of (<see cref="SdkAsync"/>), by what makes the
    /// choice (<see cref="ChoiceOf"/>): one ask a choice, however many trees and syncs make it; none of a choice whose ask
    /// ended naming no SDK.
    /// </summary>
    private readonly Dictionary<string, Lazy<Task<SdkAnswer>>> _chosen = new(StringComparer.Ordinal);

    /// <summary>How many SDKs' compilers this run loaded: one an SDK, however many trees are bound through it - and one more each time the assemblies a load of it reads move.</summary>
    public int Loads { get; private set; }

    /// <summary>
    /// The compiler of the SDK a build run in <paramref name="folder"/> runs, loaded once while its assemblies stand (<see cref="Of"/>); the one that reads and binds nothing (<see cref="Reader"/>) where that SDK is
    /// older than C# is bound with, none is told, or its compiler binds nothing (<see cref="CSharpCompiler.Unbound"/>): each project is then refused by its own folder's answer, which says why (<see cref="SdkFolderAsync"/>).
    /// </summary>
    /// <param name="folder">Where the build is run.</param>
    /// <param name="cancellationToken">Stops the questions.</param>
    public async Task<CSharpCompiler> OfAsync(string folder, CancellationToken cancellationToken)
        => (await SdkAsync(folder, cancellationToken).ConfigureAwait(false)).Sdk is { } sdk && Of(sdk) is { Make: not null } binds ? binds : Reader();

    /// <summary>What the compiler that reads a tree whose root's SDK binds nothing is said to be of (<see cref="Reader"/>).</summary>
    internal const string NoSdk = "none";

    /// <summary>
    /// What reads a tree whose root's build runs an SDK older than C# is bound with (<see cref="TooOld"/>), one <c>dotnet</c> does not tell or one whose compiler binds nothing: the compiler the tool ships with, whose resolver reads what each file declares - so every test of a
    /// project that is refused is known, and runs - and binds nothing itself: a project is refused by its own SDK (<see cref="SdkFolderAsync"/>), and one below that root whose own is new enough is bound by that
    /// SDK's compiler, as another SDK's project of any tree is (<see cref="At"/>).
    /// </summary>
    private CSharpCompiler Reader()
    {
        lock (_loaded)
        {
            var folder = Path.GetDirectoryName(typeof(Microsoft.CodeAnalysis.Compilation).Assembly.Location)!;

            return _reader ??= CSharpCompiler.Fit(
                new DotnetSdk(NoSdk, folder),
                folder,
                CSharpBoundWith.Running(NoSdk),
                (runner, files, store) => CSharpResolver.Bound(runner, files, store, system, NoSdk, folder, this),
                CSharpShare.Unread,
                (files, bind, others) => CSharpShare.Open(files, NoSdk, folder, bind, others));
        }
    }

    private CSharpCompiler? _reader;

    /// <summary>
    /// The SDK a build run in <paramref name="folder"/> runs, as <c>dotnet</c> itself resolves it there - by the nearest
    /// global.json, its roll-forward and the folders its <c>sdk.paths</c> names, over the SDKs installed -, asked of it from
    /// that folder as every build of it is: its version (<c>dotnet --version</c>, whose failure says why none is chosen - a
    /// global.json's SDK not installed among them) and its folder, the one the SDK that answers runs from (the
    /// <see cref="BasePath"/> line of <c>dotnet --info</c>), never a folder guessed from the version; or why it cannot be told.
    /// Asked once a run for each choice (<see cref="ChoiceOf"/>) - the <c>dotnet</c> a build started there runs and the
    /// global.json it finds from there, by its content -, however many trees and syncs make it: a choice whose global.json
    /// changed, or that another <c>dotnet</c> makes, is asked anew. An answer that names no SDK is kept by no one, for what it
    /// lacked - an SDK not installed yet, a <c>dotnet</c> that failed as it ran - no choice shows: it answers those waiting on
    /// it and the rest of the bind it was asked in (<see cref="CodeGraphBind"/>), and the next asks again, until one is named. Nor is an ask a stop ended: the next asks again,
    /// and one waiting on it that was not stopped asks itself. Where the global.json cannot be looked at or read,
    /// <c>dotnet</c> is asked each time, as no choice is known. An SDK installed or removed while the run lasts is read by the projects' own builds,
    /// whose evaluations name the compiler each runs (<see cref="CSharpProjects"/>), never by this answer.
    /// </summary>
    /// <param name="folder">Where the build is run.</param>
    /// <param name="cancellationToken">Stops the questions.</param>
    internal async Task<(DotnetSdk? Sdk, string? Why)> SdkAsync(string folder, CancellationToken cancellationToken) => (await AnswerAsync(folder, cancellationToken).ConfigureAwait(false)).In(folder);

    /// <summary>What <see cref="SdkAsync"/> says of <paramref name="folder"/>, as it is kept.</summary>
    private async Task<SdkAnswer> AnswerAsync(string folder, CancellationToken cancellationToken)
    {
        if (ChoiceOf(folder) is not { } choice)
        {
            return await AskSdkAsync(folder, cancellationToken).ConfigureAwait(false);
        }

        for (; ; )
        {
            Lazy<Task<SdkAnswer>>? held;

            lock (_chosen)
            {
                if (!_chosen.TryGetValue(choice, out held))
                {
                    _chosen[choice] = held = new(() => AskSdkAsync(folder, cancellationToken));
                }
            }

            // Started outside the lock, once: the first to need it starts it, every other waits on it.
            var asked = held.Value;

            try
            {
                var answer = await asked.WaitAsync(cancellationToken).ConfigureAwait(false);

                if (answer is not { Sdk: null, TooOld: false })
                {
                    return answer;
                }

                // None told: it answers every project of the bind it was asked in, and no other.
                var here = CodeGraphBind.Current;

                if (here is null || !ReferenceEquals(answer.Under, here))
                {
                    LetGo(choice, held);
                }

                if (ReferenceEquals(answer.Under, here))
                {
                    return answer;
                }
            }
            catch (UntoldPathException)
            {
                // A place the ask could not see past goes on as it came, to the sync that says it; the ask is let go.
                LetGo(choice, held);
                throw;
            }
            catch (Exception ex) when (asked.IsFaulted || asked.IsCanceled)
            {
                // An ask that ended in an exception answers no one after: it is let go, and asked again by the next.
                LetGo(choice, held);

                // Another's stop ended it: this caller, not stopped, asks again.
                if (!KnownCauses.Stop(ex) || cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
            }
        }
    }

    /// <summary>
    /// What makes the choice of the SDK a build run in <paramref name="folder"/> runs, as it stands: the <c>dotnet</c> a child
    /// started there runs (<see cref="IProcessRunner.Locate(string, string)"/>), and the global.json <c>dotnet</c> finds from
    /// there - the nearest that is a file, as <c>dotnet</c> looks for it (<see cref="DotnetTestPlatform.SettingsFrom"/>) - by its
    /// path and its content, or none; null where that global.json cannot be looked at or read now, never taken for none there.
    /// A step each folder looked at.
    /// </summary>
    /// <param name="folder">Where the build is run.</param>
    private string? ChoiceOf(string folder)
    {
        var dotnet = runner.Locate(CSharpProjects.Dotnet, folder);
        var choice = $"{dotnet.Found}\0{dotnet.Path}\0";

        try
        {
            if (DotnetTestPlatform.SettingsFrom(fileSystem, folder) is not { } file)
            {
                return choice;
            }

            using var stream = fileSystem.OpenRead(file);
            return $"{choice}{file}\0{FileContentHash.OfStream(stream)}";
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>What <c>dotnet</c> answers of the SDK a build run in <paramref name="folder"/> runs (<see cref="SdkAsync"/>), asked now.</summary>
    private async Task<SdkAnswer> AskSdkAsync(string folder, CancellationToken cancellationToken)
    {
        var (version, failed) = await AskAsync(["--version"], folder, _environment, cancellationToken).ConfigureAwait(false);

        if (failed is not null)
        {
            return new(null, at => $"the SDK its build runs in '{at}' cannot be told: '{CSharpProjects.Dotnet} --version' failed: {failed}");
        }

        if (LineSplitter.LinesOf(version!).Select(line => line.Trim()).LastOrDefault(line => line.Length > 0) is not { } asked)
        {
            return new(null, at => $"the SDK its build runs in '{at}' cannot be told: '{CSharpProjects.Dotnet} --version' named no version");
        }

        if (TooOld(asked) is { } old)
        {
            return new(null, _ => old) { TooOld = true };
        }

        var (info, untold) = await AskAsync(["--info"], folder, _environment, cancellationToken).ConfigureAwait(false);

        if (untold is not null)
        {
            return new(null, at => $"where the SDK '{asked}' its build runs in '{at}' is installed cannot be told: '{CSharpProjects.Dotnet} --info' failed: {untold}");
        }

        return BaseOf(info!) is { } sdkFolder
            ? new(new DotnetSdk(asked, sdkFolder), null)
            : new(null, at => $"where the SDK '{asked}' its build runs in '{at}' is installed cannot be told: '{CSharpProjects.Dotnet} --info' names no '{BasePath}'");
    }

    /// <summary>
    /// What <c>dotnet</c> answered of one choice of an SDK (<see cref="SdkAsync"/>): the SDK, or why none is told, said of the
    /// folder each build that makes the choice is run in.
    /// </summary>
    /// <param name="Sdk">The SDK; null where none is told.</param>
    /// <param name="Why">Why none is told, said of a folder; null where one is.</param>
    private sealed record SdkAnswer(DotnetSdk? Sdk, Func<string, string>? Why)
    {
        /// <summary>Whether the SDK is told, and is one C# is not bound with (<see cref="CSharpCompilers.TooOld"/>).</summary>
        public bool TooOld { get; init; }

        /// <summary>The bind it was asked in; null under none.</summary>
        public CodeGraphBind? Under { get; } = CodeGraphBind.Current;

        /// <summary>The answer for a build run in <paramref name="folder"/>.</summary>
        public (DotnetSdk? Sdk, string? Why) In(string folder) => (Sdk, Why?.Invoke(folder));
    }

    /// <summary>The folder the <see cref="BasePath"/> line of <c>dotnet --info</c>'s <paramref name="output"/> names, without its last separator; null where no line names one.</summary>
    /// <param name="output">What <c>dotnet --info</c> wrote.</param>
    internal static string? BaseOf(string output)
        => LineSplitter.LinesOf(output).Select(line => line.Trim())
            .Where(line => line.StartsWith(BasePath, StringComparison.Ordinal))
            .Select(line => Path.TrimEndingDirectorySeparator(line[BasePath.Length..].Trim()))
            .FirstOrDefault(path => path.Length > 0);

    /// <summary>The ask of <paramref name="choice"/> let go where it is still <paramref name="held"/>, so the next to need it asks again; one a later ask took the place of is left.</summary>
    private void LetGo(string choice, Lazy<Task<SdkAnswer>> held)
    {
        lock (_chosen)
        {
            if (_chosen.TryGetValue(choice, out var now) && ReferenceEquals(now, held))
            {
                _chosen.Remove(choice);
            }
        }
    }

    /// <summary>What <c>dotnet</c> answers to <paramref name="arguments"/> in <paramref name="folder"/>, run with <paramref name="environment"/>: its output, or what it said where it failed.</summary>
    private async Task<(string? Output, string? Failed)> AskAsync(IReadOnlyList<string> arguments, string folder, Dictionary<string, string?> environment, CancellationToken cancellationToken)
    {
        var (result, failed) = await ResolverChildren.RunAsync(
            runner,
            new ProcessRequest { FileName = CSharpProjects.Dotnet, Arguments = [.. arguments], WorkingDirectory = folder, Environment = environment },
            cancellationToken).ConfigureAwait(false);

        return failed is null && result is not null ? (result.StandardOutput, null) : (null, failed ?? "it did not run");
    }

    /// <summary>
    /// The compiler of <paramref name="sdk"/>, loaded the first time this run asks it and kept while what decides a load stands
    /// - the id of each assembly a load reads (<see cref="AssembliesAt"/>), read as a project's key, which watches them, reads
    /// them (<see cref="CSharpAssemblyIds.Told"/>): its load context - the process's one for that content (<see cref="CompilerContext.Of"/>) -, the part
    /// loaded in it, the compiler's version, and what it lacks of what the part names (<see cref="Lacking"/>). An SDK that
    /// holds no compiler, or whose compiler needs a newer .NET runtime than this process's (<see cref="NewerRuntime"/>), cannot be loaded, or lacks anything the part names, is kept as such - said, never run:
    /// whatever ends its load but a stop - an assembly or the part's own metadata that cannot be read, a type or member
    /// that cannot be resolved - is its why, naming the SDK and the folder, loaded once however often it is asked; but a place
    /// its files are in that the harness cannot look into, which goes on as it came, no answer kept, to the sync that says it
    /// (<see cref="UntoldPathException"/>), and a stop, which goes on as it came too. One whose assemblies moved since it was loaded -
    /// one gone or come back, rewritten, put right - is loaded again, whatever made it unfit, and one of another content in the
    /// load context of that content: so the run sees the compiler as each project's key sees it, never kept as a load before found it.
    /// </summary>
    /// <param name="sdk">The SDK.</param>
    public CSharpCompiler Of(DotnetSdk sdk)
    {
        ArgumentNullException.ThrowIfNull(sdk);

        var place = CompilerBelow(Path.Combine(sdk.Folder, Targets));

        if (TooOld(sdk.Version) is { } old)
        {
            return CSharpCompiler.Unfit(sdk, place, old);
        }

        // An SDK that stands where agents write - in their tree, by its global.json's sdk.paths - is run in no process of this tool's: asked
        // here whatever this run loaded before for a tree of a person's own, and again of the very bytes loaded (CompilerContext.Of).
        if (GraphToolchain.Current is not null && AssembliesAt(place).Where(fileSystem.IsFileOrUnlooked).Select(KeptOut).FirstOrDefault(why => why is not null) is { } kept)
        {
            return CSharpCompiler.Unfit(sdk, place, $"SDK '{sdk.Version}''s compiler is not loaded to bind C# with: {kept}");
        }

        // Read before the lock is taken: a slow read of one sync's makes no other ask wait, as an agent's read of one file beside it.
        var decides = Decides(place);

        lock (_loaded)
        {
            if (!_loaded.TryGetValue(sdk.Folder, out var loaded) || loaded.Decides != decides)
            {
                Loads++;
                _loaded[sdk.Folder] = loaded = (Load(sdk), decides);
            }

            return loaded.Compiler;
        }
    }

    private string? KeptOut(string path)
    {
        using var opened = fileSystem.OpenRead(path);
        return GraphToolchain.KeptOut(fileSystem, opened, path);
    }

    /// <summary>
    /// What decides a load of the compiler at <paramref name="folder"/>: the id of each assembly it reads, or why it cannot be
    /// read, as a project's key reads them (<see cref="CSharpAssemblyIds.Told"/>) - one line each, in order.
    /// </summary>
    private string Decides(string folder)
        => string.Join('\n', AssembliesAt(folder).Select(path => CSharpAssemblyIds.Told(fileSystem, path, assembly: true)).Select(id => $"{id.Id}\t{id.Unread}"));

    /// <inheritdoc/>
    public async Task<(string? Folder, string? Why)> SdkFolderAsync(string folder, CancellationToken cancellationToken)
    {
        var (sdk, why) = await SdkAsync(folder, cancellationToken).ConfigureAwait(false);
        return sdk is null ? (null, why) : Of(sdk).Unbound is { } unbound ? (null, unbound) : (sdk.Folder, null);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A folder an SDK keeps its compiler in (<see cref="CompilerBelow"/>) is that SDK's, its version its folder's name, loaded
    /// as a tree's own is (<see cref="Of"/>); any other - a compiler a package brings the build - is none's the run loads.
    /// </remarks>
    public CompilerPart At(string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);

        if (Path.GetDirectoryName(Path.GetDirectoryName(folder)) is not { } sdk || Path.GetFileName(sdk) is not { Length: > 0 } version || CompilerBelow(Path.Combine(sdk, Targets)) != folder)
        {
            return CompilerPart.Unfit($"its build runs the compiler at '{folder}', which is no SDK's");
        }

        var compiler = Of(new DotnetSdk(version, sdk));

        return compiler is { Open: { } open, Unread: { } unread, BoundWith: { } boundWith }
            ? CompilerPart.Fit(boundWith.Sdk!, boundWith.Compiler, unread, open)
            : CompilerPart.Unfit(compiler.Unbound!);
    }

    /// <summary>Loads the compiler of <paramref name="sdk"/> and the part beside it (<see cref="Of"/>).</summary>
    private CSharpCompiler Load(DotnetSdk sdk)
    {
        var folder = CompilerBelow(Path.Combine(sdk.Folder, Targets));
        var missing = AssembliesAt(folder).Where(path => !fileSystem.IsFileOrUnlooked(path)).ToList();

        if (missing.Count > 0)
        {
            return CSharpCompiler.Unfit(sdk, folder, $"SDK '{sdk.Version}' holds no compiler at '{folder}': {string.Join(", ", missing.Select(path => $"'{Path.GetFileName(path)}'"))} is not there");
        }

        try
        {
            var context = CompilerContext.Of(fileSystem, folder);

            if (NewerRuntime(context.Assemblies) is { } newer)
            {
                return CSharpCompiler.Unfit(sdk, folder, $"SDK '{sdk.Version}''s compiler at '{folder}' needs the .NET runtime {newer.Major}.{newer.Minor}, and this process runs on {Environment.Version}, so it cannot be loaded to bind C# with - install that .NET runtime, or name in the tree's global.json an SDK whose compiler this process can load");
            }

            var image = typeof(CSharpCompilers).Assembly.Location;
            var part = context.LoadFromAssemblyPath(image);
            var compiler = context.LoadFromAssemblyName(new AssemblyName(CompilerAssemblies[0]));
            var boundWith = new CSharpBoundWith(sdk.Version, ToolIdentity.InformationalVersionOf(compiler));
            var lacking = Lacking(part, image);

            if (lacking.Count > 0)
            {
                return CSharpCompiler.Unfit(
                    sdk,
                    folder,
                    $"C# is bound by the compiler of the SDK its build runs, and SDK '{sdk.Version}''s compiler ({boundWith.Compiler}) lacks what the binding calls of it: {string.Join(", ", lacking.Select(name => $"'{name}'"))}");
            }

            var bound = part.GetType(typeof(CSharpResolver).FullName!, throwOnError: true)!
                .GetMethod(nameof(CSharpResolver.Bound), BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate<Func<IProcessRunner, IFileSystem, OrchestrationStore, PlatformId, string, string, ICompilerLoader, ICodeGraphResolver>>();
            var open = part.GetType(typeof(CSharpShare).FullName!, throwOnError: true)!
                .GetMethod(nameof(CSharpShare.Open), BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate<Func<IFileSystem, string, string, CompilerBind, ICompilerBinds, ICompilerShare>>();
            var unreadBy = part.GetType(typeof(CSharpShare).FullName!, throwOnError: true)!
                .GetMethod(nameof(CSharpShare.Unread), BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate<Func<IReadOnlyList<string>, string, string?>>();

            return CSharpCompiler.Fit(
                sdk,
                folder,
                boundWith,
                (runner, files, store) => bound(runner, files, store, system, sdk.Version, folder, this),
                unreadBy,
                (files, bind, others) => open(files, sdk.Version, folder, bind, others));
        }
        catch (Exception ex) when (ex is not UntoldPathException && !KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex))
        {
            return CSharpCompiler.Unfit(sdk, folder, $"SDK '{sdk.Version}''s compiler at '{folder}' cannot be loaded to bind C# with: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>
    /// The newest .NET runtime an assembly of <paramref name="compiler"/> was built for, where it is newer than the one this process runs on: an SDK's compiler a system's
    /// own packages build names the runtime that SDK ships, which a process of an earlier one never loads. Null where the process's serves each. Read of
    /// what each assembly names, nothing it names loaded.
    /// </summary>
    private static Version? NewerRuntime(IEnumerable<Assembly> compiler)
    {
        var own = new Version(Environment.Version.Major, Environment.Version.Minor);

        return compiler.Where(assembly => CompilerAssemblies.Contains(assembly.GetName().Name, StringComparer.Ordinal))
            .SelectMany(assembly => assembly.GetReferencedAssemblies())
            .Where(named => named is { Name: RuntimeAssembly, Version: not null })
            .Select(named => new Version(named.Version!.Major, named.Version.Minor))
            .Where(version => version > own)
            .Max();
    }

    /// <summary>The assembly every other names the runtime it was built for by: its version is the runtime's.</summary>
    private const string RuntimeAssembly = "System.Runtime";

    /// <summary>
    /// Each type and member of the compiler the part names that the compiler loaded beside <paramref name="part"/> lacks, by
    /// its name, in the order the part's metadata lists them: every type reference and member reference of the part whose
    /// type is the compiler's, resolved through the load context the part is loaded in, as the runtime resolves it where the
    /// code runs - a member of a generic type the part instantiates with a type parameter of its own by the generic type
    /// itself, a member of its name and kind. A step each reference: linear in the part's metadata.
    /// </summary>
    /// <param name="part">The part, loaded in the compiler's load context.</param>
    /// <param name="image">The file the part was loaded from, whose metadata is read.</param>
    internal List<string> Lacking(Assembly part, string image)
    {
        ArgumentNullException.ThrowIfNull(part);

        using var stream = fileSystem.OpenRead(image);
        using var reader = CSharpAssemblyIds.MetadataOf(stream) ?? throw new BadImageFormatException("the part has no metadata");
        var metadata = reader.GetMetadataReader();
        var module = part.ManifestModule;
        var lacking = new List<string>();

        foreach (var handle in metadata.TypeReferences)
        {
            Work.Step();

            if (Outermost(metadata, handle) is { } outer && OfCompiler(metadata, outer))
            {
                try
                {
                    _ = module.ResolveType(MetadataTokens.GetToken(handle));
                }
                catch (TypeLoadException)
                {
                    lacking.Add(NameOf(metadata, handle));
                }
            }
        }

        foreach (var handle in metadata.MemberReferences)
        {
            Work.Step();

            var member = metadata.GetMemberReference(handle);

            if (TypeOf(metadata, member.Parent) is not { } type || Outermost(metadata, type) is not { } outer || !OfCompiler(metadata, outer))
            {
                continue;
            }

            var name = $"{NameOf(metadata, type)}.{metadata.GetString(member.Name)}";

            try
            {
                _ = module.ResolveMember(MetadataTokens.GetToken(handle));
            }
            catch (ArgumentException)
            {
                // A member of a generic type the part instantiates with a type parameter of its own needs that parameter
                // to be resolved: the generic type itself is asked for a member of the name and kind.
                if (!Declares(module.ResolveType(MetadataTokens.GetToken(type)), metadata.GetString(member.Name), member.GetKind()))
                {
                    lacking.Add(name);
                }
            }
            catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
            {
                lacking.Add(name);
            }
        }

        return [.. lacking.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>Whether <paramref name="type"/> declares or inherits a member named <paramref name="name"/> of <paramref name="kind"/>.</summary>
    private static bool Declares(Type type, string name, MemberReferenceKind kind)
        => type.GetMember(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Any(found => kind == MemberReferenceKind.Field ? found.MemberType == MemberTypes.Field : found.MemberType is MemberTypes.Method or MemberTypes.Constructor);

    /// <summary>
    /// The type reference a member reference's parent is of: the reference itself, or the generic type a generic instance
    /// stands for; null for any other parent - a member of the part's own, an array's.
    /// </summary>
    private static TypeReferenceHandle? TypeOf(MetadataReader metadata, EntityHandle parent)
    {
        switch (parent.Kind)
        {
            case HandleKind.TypeReference:
                return (TypeReferenceHandle)parent;

            case HandleKind.TypeSpecification:
                var blob = metadata.GetBlobReader(metadata.GetTypeSpecification((TypeSpecificationHandle)parent).Signature);

                if (blob.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
                {
                    return null;
                }

                // The kind of the generic (class or value type), then the generic type itself.
                _ = blob.ReadByte();
                var generic = blob.ReadTypeHandle();
                return generic.Kind == HandleKind.TypeReference ? (TypeReferenceHandle)generic : null;

            default:
                return null;
        }
    }

    /// <summary>The outermost type a type reference is nested in, itself where it is nested in none; null where it is no type of another assembly's.</summary>
    private static TypeReferenceHandle? Outermost(MetadataReader metadata, TypeReferenceHandle handle)
    {
        for (var at = handle; ;)
        {
            Work.Step();

            var scope = metadata.GetTypeReference(at).ResolutionScope;

            switch (scope.Kind)
            {
                case HandleKind.TypeReference:
                    at = (TypeReferenceHandle)scope;
                    break;

                case HandleKind.AssemblyReference:
                    return at;

                default:
                    return null;
            }
        }
    }

    /// <summary>Whether the outermost type reference <paramref name="outer"/> is of one of the compiler's assemblies (<see cref="CompilerAssemblies"/>).</summary>
    private static bool OfCompiler(MetadataReader metadata, TypeReferenceHandle outer)
    {
        var assembly = metadata.GetAssemblyReference((AssemblyReferenceHandle)metadata.GetTypeReference(outer).ResolutionScope);
        var name = metadata.GetString(assembly.Name);
        return CompilerAssemblies.Contains(name, StringComparer.Ordinal);
    }

    /// <summary>The full name of a type reference, a nested type after its outer one's with a plus.</summary>
    private static string NameOf(MetadataReader metadata, TypeReferenceHandle handle)
    {
        var names = new List<string>();

        for (var at = handle; ;)
        {
            Work.Step();

            var type = metadata.GetTypeReference(at);

            if (type.ResolutionScope.Kind != HandleKind.TypeReference)
            {
                var space = metadata.GetString(type.Namespace);
                names.Add(space.Length == 0 ? metadata.GetString(type.Name) : $"{space}.{metadata.GetString(type.Name)}");
                break;
            }

            names.Add(metadata.GetString(type.Name));
            at = (TypeReferenceHandle)type.ResolutionScope;
        }

        names.Reverse();
        return string.Join('+', names);
    }

    /// <summary>
    /// The load context of one compiler: its <c>Microsoft.CodeAnalysis</c> and <c>Microsoft.CodeAnalysis.CSharp</c> as an SDK's
    /// compiler folder holds them, and every other assembly - the core, the framework, the packages - the process's own, so the
    /// part loaded in it binds through that compiler and hands the core its own types. One a process for each compiler, by the
    /// content of its assemblies (<see cref="Of"/>), and kept until the process ends, however many runs, trees and SDKs' folders
    /// bind with it: what a process keeps is one compiler for each distinct content it met.
    /// Never collectible, for none is let go.
    /// The compiler's assemblies are read whole through the file system and loaded from what was read, so no file of the SDK is
    /// held open while the run binds with it. Each is loaded once and handed back whatever version is asked of it: the part
    /// names the version of the package it is built against, which an older SDK's compiler is below (SDK 10.0.1xx's is
    /// 5.0.0.0), and the runtime, finding the copy the context holds lower than the one asked, asks the context again - a
    /// context's load is repeatable, the one instance each time, found among those the runtime says it holds - so whether the
    /// compiler serves the part is what it holds of what the part calls (<see cref="Lacking"/>), never its version.
    /// </summary>
    internal sealed class CompilerContext : AssemblyLoadContext
    {
        /// <summary>Each compiler's context this process made, by the ids of its assemblies, in order; held while one is looked for, made or given its assemblies.</summary>
        private static readonly Dictionary<string, CompilerContext> Kept = new(StringComparer.Ordinal);

        private CompilerContext(string ids)
            : base($"C# compiler {ids}", isCollectible: false)
        {
        }

        /// <summary>
        /// The context of the compiler at <paramref name="folder"/>, by the content of its assemblies as they are read here: the one the process holds
        /// of that content, or one made of what was read. An assembly that is no assembly the runtime loads fails here each
        /// time it is asked, one context of that content kept all the same, so none is made again.
        /// </summary>
        /// <param name="fileSystem">Reads the assemblies.</param>
        /// <param name="folder">The folder they are read from.</param>
        /// <exception cref="IOException">One of them cannot be read, or stands where agents write (<see cref="GraphToolchain.KeptOut"/>).</exception>
        /// <exception cref="UnauthorizedAccessException">One of them may not be read.</exception>
        /// <exception cref="BadImageFormatException">One of them is no assembly.</exception>
        public static CompilerContext Of(IFileSystem fileSystem, string folder)
        {
            ArgumentNullException.ThrowIfNull(fileSystem);
            ArgumentException.ThrowIfNullOrEmpty(folder);

            var read = AssembliesAt(folder).Select(path => Read(fileSystem, path)).ToList();
            var ids = string.Join(", ", read.Select(CSharpAssemblyIds.Of));

            lock (Kept)
            {
                if (!Kept.TryGetValue(ids, out var context))
                {
                    Kept[ids] = context = new CompilerContext(ids);
                }

                foreach (var (name, image) in CompilerAssemblies.Zip(read))
                {
                    if (context.Held(name) is null)
                    {
                        image.Position = 0;
                        _ = context.LoadFromStream(image);
                    }
                }

                return context;
            }
        }

        /// <inheritdoc/>
        /// <exception cref="FileNotFoundException">It is an assembly of the compiler's the context does not hold: never taken from the process's own compiler in its place.</exception>
        protected override Assembly? Load(AssemblyName assemblyName)
            => assemblyName.Name is { } name && CompilerAssemblies.Contains(name, StringComparer.Ordinal)
                ? Held(name) ?? throw new FileNotFoundException($"the compiler holds no assembly '{name}'")
                : null;

        /// <summary>The assembly <paramref name="name"/> names among those the context holds; null where it holds none.</summary>
        private Assembly? Held(string name) => Assemblies.FirstOrDefault(assembly => assembly.GetName().Name == name);

        /// <summary>The file at <paramref name="path"/>, read whole.</summary>
        private static MemoryStream Read(IFileSystem fileSystem, string path)
        {
            using var stream = fileSystem.OpenRead(path);

            if (GraphToolchain.KeptOut(fileSystem, stream, path) is { } kept)
            {
                throw new IOException(kept);
            }

            var whole = new MemoryStream();
            stream.CopyTo(whole);
            whole.Position = 0;
            return whole;
        }
    }
}

/// <summary>An SDK, as <c>dotnet</c> chooses it where a build is run (<see cref="CSharpCompilers.SdkAsync"/>).</summary>
/// <param name="Version">Its version.</param>
/// <param name="Folder">Its folder.</param>
internal sealed record DotnetSdk(string Version, string Folder);

/// <summary>
/// The compiler of one SDK, as a run loaded it (<see cref="CSharpCompilers.Of"/>): what makes a resolver that binds through
/// it, or why it binds nothing - the SDK holds none, it cannot be loaded, it lacks what the binding calls of it, or it reads
/// a collection expression's <c>with</c> otherwise than the binding does.
/// </summary>
/// <remarks>Made fit (<see cref="Fit"/>) or unfit (<see cref="Unfit"/>) alone: what makes a resolver and why it binds nothing exclude each other.</remarks>
internal sealed record CSharpCompiler
{
    private CSharpCompiler(DotnetSdk sdk, string folder, CSharpBoundWith? boundWith, string? unbound, Func<IProcessRunner, IFileSystem, OrchestrationStore, ICodeGraphResolver>? make, Func<IReadOnlyList<string>, string, string?>? unread, Func<IFileSystem, CompilerBind, ICompilerBinds, ICompilerShare>? open)
        => (Sdk, Folder, BoundWith, Unbound, Make, Unread, Open) = (sdk, folder, boundWith, unbound, make, unread, open);

    /// <summary>The SDK.</summary>
    public DotnetSdk Sdk { get; }

    /// <summary>The folder its compiler was loaded from.</summary>
    public string Folder { get; }

    /// <summary>
    /// What a resolver that binds through it binds with - the SDK and the compiler's own version, read by the one reading of
    /// which build an assembly is (<see cref="ToolIdentity.InformationalVersionOf"/>) -, as its index and each bound file's
    /// key name it; null where it binds nothing.
    /// </summary>
    public CSharpBoundWith? BoundWith { get; }

    /// <summary>Why it binds nothing; null where it binds.</summary>
    public string? Unbound { get; }

    /// <summary>Makes a resolver that binds through it, of what the core gives every resolver; null where it binds nothing.</summary>
    public Func<IProcessRunner, IFileSystem, OrchestrationStore, ICodeGraphResolver>? Make { get; }

    /// <summary>Why it does not read a build's command line, given its arguments and its project's folder (<see cref="CSharpShare.Unread"/>); null where it binds nothing.</summary>
    public Func<IReadOnlyList<string>, string, string?>? Unread { get; }

    /// <summary>Opens its share of a bind of a tree another SDK's compiler binds (<see cref="CSharpShare.Open"/>); null where it binds nothing.</summary>
    public Func<IFileSystem, CompilerBind, ICompilerBinds, ICompilerShare>? Open { get; }

    /// <summary>The compiler of <paramref name="sdk"/> at <paramref name="folder"/>, which binds with <paramref name="boundWith"/> through what <paramref name="make"/> makes, says why it does not read a command line by <paramref name="unread"/>, and binds a share of another's bind through what <paramref name="open"/> opens.</summary>
    public static CSharpCompiler Fit(DotnetSdk sdk, string folder, CSharpBoundWith boundWith, Func<IProcessRunner, IFileSystem, OrchestrationStore, ICodeGraphResolver> make, Func<IReadOnlyList<string>, string, string?> unread, Func<IFileSystem, CompilerBind, ICompilerBinds, ICompilerShare> open)
        => new(sdk, folder, boundWith ?? throw new ArgumentNullException(nameof(boundWith)), null, make ?? throw new ArgumentNullException(nameof(make)), unread ?? throw new ArgumentNullException(nameof(unread)), open ?? throw new ArgumentNullException(nameof(open)));

    /// <summary>The compiler of <paramref name="sdk"/> at <paramref name="folder"/>, which binds nothing for <paramref name="why"/>.</summary>
    public static CSharpCompiler Unfit(DotnetSdk sdk, string folder, string why) => new(sdk, folder, null, why ?? throw new ArgumentNullException(nameof(why)), null, null, null);
}

/// <summary>
/// The compiler a resolver binds C# through, as one value: what it binds with, as its index names it (<see cref="BoundWith"/>),
/// and the folder of the SDK's compiler it runs through - null where it runs through the compiler the tool ships with.
/// </summary>
/// <remarks>
/// Made two ways alone - the compiler the tool ships with (<see cref="Shipped"/>), or an SDK's, loaded beside this code
/// (<see cref="Of"/>) - so what it binds with is always the compiler running this code, never a version said of another.
/// </remarks>
public sealed record CSharpBinding
{
    private CSharpBinding(CSharpBoundWith boundWith, string? folder)
    {
        BoundWith = boundWith;
        Folder = folder;
    }

    /// <summary>What it binds with.</summary>
    public CSharpBoundWith BoundWith { get; }

    /// <summary>The folder of the SDK's compiler; null for the compiler the tool ships with.</summary>
    public string? Folder { get; }

    /// <summary>The compiler loaded beside this code, of no SDK: the one default where none is given.</summary>
    public static CSharpBinding Shipped { get; } = new(CSharpBoundWith.Running(null), null);

    /// <summary>The compiler of SDK <paramref name="sdk"/> at <paramref name="folder"/>, the one loaded beside this code.</summary>
    /// <param name="sdk">The SDK's version.</param>
    /// <param name="folder">The folder of the SDK's compiler.</param>
    public static CSharpBinding Of(string sdk, string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sdk);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        return new(CSharpBoundWith.Running(sdk), folder);
    }
}

/// <summary>What a resolver binds C# with, as its index names it: the SDK whose compiler it runs through, and that compiler's own version.</summary>
/// <param name="Sdk">The SDK's version; null where it binds through the compiler the tool ships with, as a resolver made in the process's own context does.</param>
/// <param name="Compiler">The compiler's own version (<c>Microsoft.CodeAnalysis</c>'s informational version).</param>
public sealed record CSharpBoundWith(string? Sdk, string Compiler)
{
    /// <summary>What the resolver running this code binds with: the compiler loaded beside it, of <paramref name="sdk"/>.</summary>
    /// <param name="sdk">The SDK's version; null for the compiler the tool ships with.</param>
    /// <remarks>
    /// The compiler's version is read by the one reading of which build an assembly is (<see cref="ToolIdentity.InformationalVersionOf"/>),
    /// here and where a run loads an SDK's compiler (<see cref="CSharpCompilers.Of"/>) alike.
    /// </remarks>
    public static CSharpBoundWith Running(string? sdk) => new(sdk, ToolIdentity.InformationalVersionOf(typeof(Microsoft.CodeAnalysis.Compilation).Assembly));
}
