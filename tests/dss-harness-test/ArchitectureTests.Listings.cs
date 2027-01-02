using DssHarness.Core.FileSystem;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

public sealed partial class ArchitectureTests
{
    /// <summary>
    /// The one owner of the look at a place a reader uses, and the file systems that answer the look itself, by their paths
    /// relative to <c>src</c>.
    /// </summary>
    private static readonly HashSet<string> PlaceLookOwners = new(StringComparer.Ordinal)
    {
        @"DssHarness.Core\FileSystem\LookedFiles.cs",
        @"DssHarness.Core\FileSystem\PhysicalFileSystem.cs",
        @"DssHarness.Core\Agents\Isolation\IsolatedFiles.cs",
    };

    /// <summary>The two looks that answer false for a place they could not look at and for one that is not there alike.</summary>
    private static readonly string[] BareLooks = [nameof(IFileSystem.FileExists), nameof(IFileSystem.DirectoryExists)];

    private const string Written = "a place taken for none is made or written there next, which raises what kept the look at it";

    private const string Programs = "the question is one the program itself asks, as this user, and is answered as it answers itself: a place it may not look at is none to it";

    private const string Again = "a place taken for none is prepared, made or read again, which raises what kept the look or makes what was asked";

    private const string OutOfTheWorks = "the work runs as this user: a place this process may not look at is none the work can reach, and where one could be made is asked by whether its directory is open to be written";

    private const string SameAsFailed = "a place that could not be looked at answers as one that could not be read does, which is as none is answered";

    private const string OfTheCase = "the case names are compared in is asked of the nearest place that can be asked: one that cannot is passed over for the one above it";

    private const string OfTheMachine = "a mark of what this machine or a program on it is: one that cannot be looked at marks nothing";

    private const string MoreRoom = "a copy or a build taken for one not made yet has more room asked for, never less";

    private const string ReadNext = "the file is opened and read next, which raises what kept the look";

    private const string WordsAlone = "the look chooses the words of a message alone, the place the message is about looked at by the one owner";

    private const string Confined = "a place that cannot be looked at is read as both a directory and a file, so every place it could name is asked of the confinement";

    private const string Untold = "a place that cannot be looked at is answered as one this machine could not tell of, saying so";

    /// <summary>
    /// The looks kept bare, each by its file, its member and the look as it is spelt - its argument, or its name alone where
    /// it is handed on whole - with why a look that failed is never taken there for a place that is not.
    /// </summary>
    private static readonly Dictionary<string, string> BareLooksKept = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\Agents\ClaudeCode\ClaudeCodeClient.cs|Launch.RunAsync: FileExists(own.StateFile)"] = Written,
        [@"DssHarness.Core\Agents\ClaudeCode\ClaudeCodeClient.cs|Launch.RunAsync: DirectoryExists(own.StateFile)"] = Written,
        [@"DssHarness.Core\Agents\ClaudeCode\NpmClient.cs|NpmClient.BesideCmdAsync: FileExists(installed)"] = Programs,
        [@"DssHarness.Core\Agents\ClaudeCode\NpmClient.cs|NpmClient.BesideCmdAsync: FileExists(own)"] = Programs,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.Built: FileExists(target)"] = OutOfTheWorks,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.Built: DirectoryExists(target)"] = OutOfTheWorks,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.Built: DirectoryExists"] = OutOfTheWorks,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.GitOfAsync: DirectoryExists"] = OutOfTheWorks,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.GitOfAsync: DirectoryExists(place)"] = Programs,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.GitOfAsync: FileExists(place)"] = Programs,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.Kept: DirectoryExists(path)"] = OutOfTheWorks,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.Kept: FileExists(path)"] = OutOfTheWorks,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.LinkOnTheWay: FileExists(at)"] = OutOfTheWorks,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.OthersLocks: DirectoryExists(locks)"] = OutOfTheWorks,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.LinkOnTheWay: DirectoryExists(at)"] = OutOfTheWorks,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.FoldsCase: DirectoryExists(other)"] = OutOfTheWorks,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.FoldsCase: FileExists(other)"] = OutOfTheWorks,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.Built: DirectoryExists(opening.Path)"] = OutOfTheWorks,
        [@"DssHarness.Core\Agents\Policy\ProgramFiles.cs|ProgramFiles.FileOf: FileExists"] = Programs,
        [@"DssHarness.Core\Agents\Policy\ProgramFiles.cs|ProgramFiles.FileOf: FileExists(file)"] = Programs,
        [@"DssHarness.Core\Agents\Runtime\ConfinedPaths.cs|ConfinedPaths.FinalOf: DirectoryExists(real)"] = SameAsFailed,
        [@"DssHarness.Core\Agents\Runtime\KeptResults.cs|KeptResults.Hand: FileExists(kept)"] = Written,
        [@"DssHarness.Core\Agents\StoredStream.cs|StoredStream.Open: FileExists(path)"] = Written,
        [@"DssHarness.Core\Build\CMakeToolchainReader.cs|CMakeToolchainReader.Ask: FileExists(query)"] = Written,
        [@"DssHarness.Core\Build\IncludeSearch.cs|IncludeSearch.Leads: FileExists(beside)"] = Programs,
        [@"DssHarness.Core\Build\IncludeSearch.cs|IncludeSearch.DirectoriesIn: DirectoryExists(whole)"] = Programs,
        [@"DssHarness.Core\Build\IncludeSearch.cs|IncludeSearch.OfTheSystems: DirectoryExists"] = Programs,
        [@"DssHarness.Core\Build\IncludeSearch.cs|IncludeSearch.OfTheSystems: FileExists(Path.Combine(one.Directory,name))"] = Programs,
        [@"DssHarness.Core\Build\MSBuildResponseFiles.cs|MSBuildResponseFiles.NamesAPath: DirectoryExists(Path.Combine(startedIn,argument[..first]))"] = Programs,
        [@"DssHarness.Core\Build\MSBuildResponseFiles.cs|MSBuildResponseFiles.NamesAPath: FileExists(argument)"] = Programs,
        [@"DssHarness.Core\Build\MSBuildResponseFiles.cs|MSBuildResponseFiles.NamesAPath: DirectoryExists(argument)"] = Programs,
        [@"DssHarness.Core\Build\MSBuildWitness.cs|MSBuildWitness.Ignored: FileExists(ignore)"] = Written,
        [@"DssHarness.Core\Build\MSBuildWitness.Settings.cs|MSBuildWitness.AsItWas: FileExists(file)"] = SameAsFailed,
        [@"DssHarness.Core\Codebase\Languages\ClangInstalls.cs|ClangInstalls.Newest: FileExists"] = OfTheMachine,
        [@"DssHarness.Core\Codebase\Languages\ClangInstalls.cs|ClangInstalls.Newest: DirectoryExists(Path.Combine(headers,""include""))"] = OfTheMachine,
        [@"DssHarness.Core\Codebase\Languages\ClangInstalls.cs|ClangInstalls.SdkOf: DirectoryExists"] = OfTheMachine,
        [@"DssHarness.Core\Codebase\Languages\ClangInstalls.cs|ClangInstalls.Versions: DirectoryExists(directory)"] = OfTheMachine,
        [@"DssHarness.Core\Codebase\Languages\ClangModules.cs|ClangModuleFiles.Refused: FileExists(clang.Program)"] = OfTheMachine,
        [@"DssHarness.Core\Codebase\Languages\CSharpListingProbes.cs|CSharpListingProbes.Expand: FileExists(candidate)"] = Programs,
        [@"DssHarness.Core\Codebase\Languages\CSharpPreparation.cs|CSharpPreparation.StandingAsync: FileExists(file)"] = Again,
        [@"DssHarness.Core\Codebase\Languages\CSharpPreparation.cs|CSharpPreparation.IsRestored: FileExists(assets)"] = Again,
        [@"DssHarness.Core\Codebase\Languages\CSharpPreparation.cs|CSharpPreparation.IsCurrent: FileExists(written.Props)"] = Again,
        [@"DssHarness.Core\Codebase\Languages\CSharpPreparation.cs|CSharpPreparation.IsCurrent: FileExists(written.Targets)"] = Again,
        [@"DssHarness.Core\Codebase\Languages\CSharpPreparation.cs|CSharpPreparation.IsCurrent: FileExists"] = Again,
        [@"DssHarness.Core\Codebase\Languages\CSharpPreparation.cs|CSharpPreparation.Configuration: FileExists(Path.Combine(folder,name))"] = Programs,
        [@"DssHarness.Core\Codebase\Languages\CSharpProjects.cs|CSharpProjects.Stops: FileExists(Path.GetFullPath(path,directory))"] = Again,
        [@"DssHarness.Core\Codebase\Languages\CSharpResolver.cs|Generation.GeneratedAsync: FileExists"] = Again,
        [@"DssHarness.Core\Codebase\Languages\CSharpResolver.cs|Generation.MetadataOf: FileExists(kept.File)"] = Again,
        [@"DssHarness.Core\Commands\InitService.cs|InitService.EnsureDirectory: DirectoryExists(path)"] = Written,
        [@"DssHarness.Core\Commands\InitService.cs|InitService.EnsurePlaceholderDirectory: FileExists(placeholder)"] = Written,
        [@"DssHarness.Core\Execution\RecordedSystems.cs|BesideRecord.MakeDirectoryOf: FileExists(IgnoreFileOf(record))"] = Written,
        [@"DssHarness.Core\FileSystem\PathCase.cs|PathCase.NearestDirectory: DirectoryExists(at)"] = OfTheCase,
        [@"DssHarness.Core\FileSystem\PathCase.cs|PathCase.AskedAbove: DirectoryExists(otherCase)"] = OfTheCase,
        [@"DssHarness.Core\Git\GitClient.History.cs|GitClient.PlaceAsync: FileExists(own+IndexSuffix)"] = Written,
        [@"DssHarness.Core\Git\GitClient.History.cs|GitClient.PlaceAsync: FileExists(own+PackSuffix)"] = Written,
        [@"DssHarness.Core\Git\GitClient.Merge.cs|GitClient.UnpackingAsync: DirectoryExists(repository)"] = Written,
        [@"DssHarness.Core\Git\GitMirrors.cs|GitMirrors.MeetingAsync: DirectoryExists"] = Programs,
        [@"DssHarness.Core\Hosts\OwnBuild.cs|RunningPackageReader.Read: FileExists"] = OfTheMachine,
        [@"DssHarness.Core\Hosts\ToolIdentity.cs|ToolPackage.HostsPackage: FileExists(Path.Combine(directory,Assembly))"] = OfTheMachine,
        [@"DssHarness.Core\Hosts\ToolIdentity.cs|ToolPackage.HostsPackage: DirectoryExists(Path.Combine([directory,..Store]))"] = OfTheMachine,
        [@"DssHarness.Core\Hosts\WslDiskImages.cs|WslKernel.Says: FileExists(InteropMarker)"] = OfTheMachine,
        [@"DssHarness.Core\Hosts\WslDiskImages.cs|WslKernel.Says: FileExists(LateInteropMarker)"] = OfTheMachine,
        [@"DssHarness.Core\Hosts\WslDiskImages.cs|WslKernel.Says: DirectoryExists(StateDirectory)"] = OfTheMachine,
        [@"DssHarness.Core\Mutations\ArmVerdictRecord.cs|ArmVerdictRecord.Merge: FileExists(file)"] = Written,
        [@"DssHarness.Core\Mutations\ArmVerdictRecord.cs|ArmVerdictRecord.Appendable: FileExists(_layout.MutationRecordIgnoreFile)"] = Written,
        [@"DssHarness.Core\Mutations\MutationLegRunner.cs|Sweep.PlanAsync: DirectoryExists(Worker(number))"] = MoreRoom,
        [@"DssHarness.Core\Mutations\MutationLegRunner.cs|Sweep.PlanAsync: DirectoryExists(worker)"] = MoreRoom,
        [@"DssHarness.Core\Mutations\MutationLegRunner.cs|Sweep.PlanAsync: DirectoryExists(build)"] = MoreRoom,
        [@"DssHarness.Core\Orchestration\AgentsWork.cs|AgentsWork.Put: FileExists(layout.AgentsWorkIgnoreFile)"] = Written,
        [@"DssHarness.Core\Orchestration\Flow\FlowStepGraph.cs|FlowStepGraph.MapOfAsync: FileExists(layout.GraphMapFileOf(reads))"] = Again,
        [@"DssHarness.Core\Agents\SideTasks\SideTaskGraph.cs|SideTaskGraph.MapPageAsync: FileExists(layout.AsGraph.GraphMapFile)"] = Again,
        [@"DssHarness.Core\Processes\DotnetFirstCommand.cs|DotnetFirstCommand.Ran: FileExists(NuGetConfiguration)"] = Programs,
        [@"DssHarness.Core\Processes\DotnetFirstCommand.cs|DotnetFirstCommand.Ran: FileExists(Path.Combine(Marks,$""{sdk}.dotnetFirstUseSentinel""))"] = Programs,
        [@"DssHarness.Core\Processes\ProgramTable.cs|ProjectWalk.Marks: FileExists(Path.Combine(directory,name))"] = Programs,
        [@"DssHarness.Core\Processes\ProgramTable.cs|ProjectWalk.Marks: DirectoryExists(Path.Combine(directory,name))"] = Programs,
        [@"DssHarness.Core\Repository\CommittedHarness.cs|CommittedHarness.MaterializeAsync: DirectoryExists(root)"] = Written,
        [@"DssHarness.Core\Repository\CommittedHarness.cs|CommittedHarness.WhollyThere: DirectoryExists(root)"] = Again,
        [@"DssHarness.Core\Repository\CommittedHarness.cs|CommittedHarness.WhollyThere: FileExists(Under(root,place.At))"] = Again,
        [@"DssHarness.Core\Repository\ManagedIgnoreCheck.cs|ManagedIgnoreCheck.RepositoryAsync: DirectoryExists(Path.Combine(repository,"".git""))"] = Written,
        [@"DssHarness.Core\Results\ResultDigest.cs|ResultDigest.WithInTree: FileExists(Path.Combine(tree.Root,below))"] = Programs,
        [@"DssHarness.Core\Repository\RunRecordsIgnore.cs|RunRecordsIgnore.Keep: FileExists(ignore)"] = Written,
        [@"DssHarness.Core\Secrets\HostSecretsStore.cs|HostSecretsStore.ReadEnvironment: FileExists(layout.SyncedCopyMarkerFile)"] = WordsAlone,
        [@"DssHarness.Core\SetUps\SetUpConfinement.cs|SetUpConfinement.Moved: DirectoryExists(named)"] = Confined,
        [@"DssHarness.Core\SetUps\SetUpConfinement.cs|SetUpConfinement.Moved: FileExists(named)"] = Confined,
        [@"DssHarness.Core\Sync\HostCopies.cs|HostCopyRecord.Look: DirectoryExists(at)"] = Untold,
        [@"DssHarness.Core\Sync\HostCopies.cs|HostCopyRecord.Look: DirectoryExists(holder)"] = Untold,
        [@"DssHarness.Core\Sync\HostCopies.cs|HostCopyRecord.Change: FileExists(layout.HostCopiesIgnoreFile)"] = Written,
        [@"DssHarness.Core\Sync\HostVariantRecord.cs|HostVariantRecord.Used: FileExists(layout.HostCopiesIgnoreFile)"] = Written,
        [@"DssHarness.Core\Sync\LocalSyncTransport.cs|LocalSyncTransport.MarkAsync: FileExists(Home(root))"] = Written,
        [@"DssHarness.Core\Sync\LocalSyncTransport.cs|LocalSyncTransport.OpenedAsync: IsDirectory(path,out_)"] = ReadNext,
        [@"DssHarness.Core\Agents\Isolation\KeptSignIns.cs|KeptSignIns.IsCheckout: IsDirectory(Path.Combine(folder,HarnessLayout.DirectoryName),out_)"] = OutOfTheWorks,
        [@"DssHarness.Core\Agents\Isolation\KeptSignIns.cs|KeptSignIns.Holds: IsDirectory(slot,out_)"] = OutOfTheWorks,
        [@"DssHarness.Core\Agents\Isolation\KeptSignIns.cs|KeptSignIns.Logins: IsDirectory(login.Path,out_)"] = "the work runs as this user: a login's directory this process may not look at is none the work can read either, and one on a disk that did not answer is looked at again by the next start, never recorded as gone",
        [@"DssHarness.Core\Testing\Shards\Catch2Shards.cs|Catch2Shards.ListAsync: FileExists(Path.GetFullPath(target,tests.Start))"] = Programs,
        [@"DssHarness.Core\Testing\Shards\CypressShards.cs|Glob.Led: FileExists(end)"] = Programs,
        [@"DssHarness.Core\Testing\Shards\CypressShards.cs|Glob.Led: DirectoryExists(end)"] = Programs,
        [@"DssHarness.Core\Testing\Shards\CypressShards.cs|Glob.Followed: FileExists(above)"] = Programs,
        [@"DssHarness.Core\Testing\Shards\NpmWorkspaces.cs|NpmWorkspaces.Packages: DirectoryExists(path)"] = Programs,
        [@"DssHarness.Core\Testing\Shards\PytestShards.cs|PytestShards.ConftestsAsync: FileExists(Path.Combine(tests.Start,path))"] = Programs,
        [@"DssHarness.Core\Testing\Shards\PytestShards.cs|PytestShards.Unnamed: FileExists(Path.Combine(tests.Start,entry))"] = Programs,
        [@"DssHarness.Core\Testing\Shards\PytestShards.cs|PytestShards.Unnamed: DirectoryExists(Path.Combine(tests.Start,entry))"] = Programs,
        [@"DssHarness.Core\Testing\Shards\RunnerStart.cs|RunnerStart.OfDart: FileExists(Path.Combine(tree.Start,Test))"] = Programs,
        [@"DssHarness.Core\Testing\Shards\RunnerStart.cs|RunnerStart.PnpmBelongs: FileExists(path)"] = Programs,
        [@"DssHarness.Core\Testing\Shards\RunnerStart.cs|RunnerStart.PnpmBelongs: DirectoryExists(path)"] = Programs,
        [@"DssHarness.Core\Testing\Shards\RunnerStart.cs|RunnerStart.Lifecycle: FileExists(Path.Combine(project.Directory,""binding.gyp""))"] = Programs,
    };

    /// <summary>
    /// No source asks <see cref="IFileSystem.DirectoryExists"/> or <see cref="IFileSystem.FileExists"/> alone: each answers
    /// false for a look the file system would not give, so a place that may be there - holding what was asked - would be taken
    /// for none, and said to be none. Each asks the look's one owner (<see cref="LookedFiles"/>), which uses the place where
    /// the look failed so the use raises what kept it, or raises that itself where no use follows. Read from every source of
    /// the tool by what each name binds to (<see cref="BareLooksIn"/>) - however the file system is named, the place handed
    /// over, or the look itself handed on whole - and one of the owner's looks whose failure is discarded
    /// (<c>out _</c>) is as bare: each is named, unless it stands in <see cref="BareLooksKept"/> with why, and each entry of
    /// the table still stands. Red where any source goes back to asking whether a place exists alone.
    /// </summary>
    [Fact]
    public void ADirectoryAReaderLists_IsLookedAtByItsOneOwner()
    {
        var asked = BareLooksIn(
            ToolCompiled.Value,
            tree => tree.FilePath.StartsWith(Src(), StringComparison.Ordinal) && Path.GetRelativePath(Src(), tree.FilePath).Replace('/', '\\') is var name && !PlaceLookOwners.Contains(name)
                ? name
                : null);

        StandAsTheTableSays(BareLooksKept, asked);
        Assert.Contains(
            Prose.Words(
                "Every reader that reads, lists, moves or removes a place it was told of, or looks in it, uses it where the look at it "
                + "failed, so the use raises what kept it (`LookedFiles.IsDirectoryOrUnlooked`, `LookedFiles.IsFileOrUnlooked`), and "
                + "answers none only where the file system looked and found none"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words(
                "One whose answer is the look alone, with no use after it, raises the failed look itself (`LookedFiles.IsFileOrRaise`, "
                + "`LookedFiles.IsDirectoryOrRaise`) or says it in its own words; and no source asks whether a place exists alone "
                + $"(`ArchitectureTests.{nameof(ADirectoryAReaderLists_IsLookedAtByItsOneOwner)}`) but those one table names, each with why a "
                + $"look that failed is never taken there for none (`ArchitectureTests.{nameof(BareLooksKept)}`)."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A bare look is found however it is written: asked of a file system held by another name or type, handed on whole, in a
    /// field's initialiser, its place the second argument or the first; and one of the owner's whose failure is discarded.
    /// One that keeps the failure, the owner's that use or raise it, and a member of another type by the same name are none.
    /// </summary>
    [Fact]
    public void ABareLook_IsFoundHoweverItIsWritten()
    {
        string[] lines =
        [
            "using DssHarness.Core.FileSystem;",
            "class Shapes(IFileSystem files, PhysicalFileSystem real)",
            "{",
            "    private readonly bool _held = files.FileExists(\"a\"); // found",
            "    private readonly System.Func<string, bool> _whole = files.DirectoryExists; // found",
            "    bool Real() => real.FileExists(\"a\"); // found",
            "    bool Any(string[] each) => each.Any(files.FileExists); // found",
            "    bool Discarded() => files.IsFile(\"a\", out _); // found",
            "    bool Named() => LookedFiles.IsDirectory(files, \"a\", out _); // found",
            "    bool Kept() => files.IsFile(\"a\", out var unlooked) || unlooked is not null;",
            "    bool Owned() => files.IsFileOrUnlooked(\"a\") || files.IsDirectoryOrRaise(\"a\");",
            "    bool FileExists(string path) => path.Length > 0;",
            "    bool Another() => FileExists(\"a\");",
            "    string Name() => nameof(IFileSystem.FileExists);",
            "}",
        ];
        var compilation = Compiled(
            [CSharpSyntaxTree.ParseText(string.Join('\n', lines), AsBuilt, "Control.cs", cancellationToken: TestContext.Current.CancellationToken)],
            typeof(IFileSystem).Assembly.Location);

        Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        Assert.Equal(
            [
                "Control.cs|Shapes.Any: FileExists",
                "Control.cs|Shapes.Discarded: IsFile(\"a\",out_)",
                "Control.cs|Shapes.Named: IsDirectory(files,\"a\",out_)",
                "Control.cs|Shapes.Real: FileExists(\"a\")",
                "Control.cs|Shapes._held: FileExists(\"a\")",
                "Control.cs|Shapes._whole: DirectoryExists",
            ],
            BareLooksIn(compilation, tree => tree.FilePath == "Control.cs" ? tree.FilePath : null).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Each bare look in the sources <paramref name="named"/> names, as <see cref="BareLooksKept"/> writes one: a name that
    /// binds to one of <see cref="BareLooks"/> of <see cref="IFileSystem"/> or of a type that is one, or to a look of
    /// <see cref="LookedFiles"/>'s whose failure is discarded. Each name read once.
    /// </summary>
    /// <param name="compilation">The sources, compiled.</param>
    /// <param name="named">The name of a source to read; null for one not to.</param>
    private static HashSet<string> BareLooksIn(CSharpCompilation compilation, Func<SyntaxTree, string?> named)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        string[] owned = [nameof(LookedFiles.IsFile), nameof(LookedFiles.IsDirectory)];

        foreach (var tree in compilation.SyntaxTrees)
        {
            if (named(tree) is not { } source)
            {
                continue;
            }

            SemanticModel? model = null;

            foreach (var name in tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<IdentifierNameSyntax>()
                .Where(name => BareLooks.Contains(name.Identifier.ValueText, StringComparer.Ordinal) || owned.Contains(name.Identifier.ValueText, StringComparer.Ordinal))
                .Where(name => !name.Ancestors().OfType<InvocationExpressionSyntax>().Any(call => Called(call) == "nameof")))
            {
                model ??= compilation.GetSemanticModel(tree);
                var info = model.GetSymbolInfo(name, TestContext.Current.CancellationToken);

                if ((info.Symbol ?? info.CandidateSymbols.FirstOrDefault()) is not IMethodSymbol look)
                {
                    continue;
                }

                var called = (name.Parent is MemberAccessExpressionSyntax or MemberBindingExpressionSyntax ? name.Parent.Parent : name.Parent) as InvocationExpressionSyntax;
                var bare = BareLooks.Contains(look.Name, StringComparer.Ordinal)
                    ? look.ContainingType.AllInterfaces.Append(look.ContainingType).Any(type => type.Name == nameof(IFileSystem))
                    : look.ContainingType.Name == nameof(LookedFiles) && called?.ArgumentList.Arguments[^1].Expression is IdentifierNameSyntax { Identifier.ValueText: "_" };

                if (bare)
                {
                    var given = called is not null && called.Expression.Span.Contains(name.Span)
                        ? $"({string.Join(',', called.ArgumentList.Arguments.Select(argument => argument.RefKindKeyword.Text + AsSpelt(argument.Expression)))})"
                        : string.Empty;
                    found.Add($"{source}|{TypeOf(name)}.{MemberOf(name)}: {look.Name}{given}");
                }
            }
        }

        return found;
    }

    /// <summary>The looks that tell a link by its end: one that leads to nothing is none there to them.</summary>
    private static readonly string[] LooksThatFollow =
    [
        .. BareLooks,
        nameof(LookedFiles.IsFile),
        nameof(LookedFiles.IsFileOrUnlooked),
        nameof(LookedFiles.IsFileOrRaise),
        nameof(LookedFiles.IsDirectory),
        nameof(LookedFiles.IsDirectoryOrUnlooked),
        nameof(LookedFiles.IsDirectoryOrRaise),
    ];

    /// <summary>What the name of a member that removes or moves aside what it is given begins with.</summary>
    private static readonly string[] Removing = ["Delete", "Remove", "Move", "TakeAway"];

    private const string LinkTold = "what stands at the name is asked before this look, and a link there is dealt with by then";

    /// <summary>
    /// The removals and moves aside a look that follows a link decides, each by its file, its member and the look as it is
    /// spelt, with why a link to nothing there is rightly left by it.
    /// </summary>
    private static readonly Dictionary<string, string> RemovalsWhereALinkLeads = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\Orchestration\OrchestratorService.cs|OrchestratorService.RemoveEmptyGroup: IsDirectoryOrUnlooked(group)"] = "only an empty directory goes: a link there is none of the deleted orchestrator's",
        [@"DssHarness.Core\Runners\RunnerRunService.cs|RunnerRunService.RemoveWorkingSpace: IsDirectoryOrUnlooked(run)"] = "only an empty directory goes: the one the run's own was in",
        [@"DssHarness.Core\Runs\BuildDirectoryRemoval.cs|BuildDirectoryRemoval.Remove: IsDirectoryOrUnlooked(directory)"] = "what goes is the room a build takes, and a link that leads to no directory takes none",
        [@"DssHarness.Core\Runs\LegRunService.cs|LegRunService.ClearAfterRestart: IsDirectoryOrUnlooked(directory)"] = LinkTold,
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|WorktreeService.DeletionAsync: IsDirectoryOrUnlooked(path)"] = LinkTold,
    };

    /// <summary>
    /// No source decides a removal, or a move aside, by a look that follows a link: one that leads to nothing would be taken
    /// for gone, and left standing for what is made there next to fail at. What stands at the name is asked instead
    /// (<see cref="LookedFiles.StandsAtNameOrUnlooked"/>, <see cref="LookedFiles.KindAtName"/>). Read from every source of the
    /// tool (<see cref="RemovalsWhereALinkLeadsIn"/>): each is named, unless it stands in
    /// <see cref="RemovalsWhereALinkLeads"/> with why, and each entry of the table still stands.
    /// </summary>
    [Fact]
    public void ARemoval_IsNeverDecidedByALookThatFollowsALink()
    {
        StandAsTheTableSays(
            RemovalsWhereALinkLeads,
            RemovalsWhereALinkLeadsIn(
                ToolCompiled.Value,
                tree => tree.FilePath.StartsWith(Src(), StringComparison.Ordinal) ? Path.GetRelativePath(Src(), tree.FilePath).Replace('/', '\\') : null));
        Assert.Contains(
            Prose.Words(
                "So a removal, or a move aside, that a condition on its place guards is never decided by a look that follows a link, which tells one that leads to nothing as "
                + $"none there and leaves it standing (`ArchitectureTests.{nameof(ARemoval_IsNeverDecidedByALookThatFollowsALink)}`), but where "
                + $"one table says why that is right (`ArchitectureTests.{nameof(RemovalsWhereALinkLeads)}`)."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A removal a look that follows a link decides is found where the look answers for what it guards and where it answers
    /// against it, the removal after it, past the try the look is in too, and however the look is asked. One of another
    /// place, one a look at the name decides, one made where nothing is there, and what takes a path out of a set are none.
    /// </summary>
    [Fact]
    public void ARemovalWhereALinkLeads_IsFoundHoweverItIsWritten()
    {
        string[] lines =
        [
            "using DssHarness.Core.FileSystem;",
            "class Shapes(IFileSystem files)",
            "{",
            "    void Guarded() { if (files.IsDirectoryOrUnlooked(\"a\")) { files.DeleteDirectory(\"a\"); } } // found",
            "    void After(string at) { if (!files.FileExists(at)) { return; } files.DeleteFile(at); } // found",
            "    void Else(string at) { if (!files.IsFileOrRaise(at)) { return; } else { files.DeleteFile(at); } } // found",
            "    void PastATry(string at) { try { if (at.Length == 0 || !files.IsFileOrUnlooked(at)) { return; } } catch (System.IO.IOException) { return; } files.DeleteFile(at); } // found",
            "    void Owner(string at) { if (LookedFiles.IsDirectory(files, at, out var unlooked) && unlooked is null) { files.DeleteDirectory(at); } } // found",
            "    void AtTheName(string at) { if (files.StandsAtNameOrUnlooked(at)) { files.DeleteFile(at); } }",
            "    void Another(string at) { if (files.FileExists(at)) { files.DeleteFile(\"b\"); } }",
            "    void NoneThere(string at) { if (!files.FileExists(at)) { files.DeleteFile(at); } }",
            "    void OfASet(string at, System.Collections.Generic.HashSet<string> set) { if (files.FileExists(at)) { set.Remove(at); } }",
            "}",
        ];
        var compilation = Compiled(
            [CSharpSyntaxTree.ParseText(string.Join('\n', lines), AsBuilt, "Control.cs", cancellationToken: TestContext.Current.CancellationToken)],
            typeof(IFileSystem).Assembly.Location);

        Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        Assert.Equal(
            [
                "Control.cs|Shapes.After: FileExists(at)",
                "Control.cs|Shapes.Else: IsFileOrRaise(at)",
                "Control.cs|Shapes.Guarded: IsDirectoryOrUnlooked(\"a\")",
                "Control.cs|Shapes.Owner: IsDirectory(at)",
                "Control.cs|Shapes.PastATry: IsFileOrUnlooked(at)",
            ],
            RemovalsWhereALinkLeadsIn(compilation, tree => tree.FilePath == "Control.cs" ? tree.FilePath : null).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Each look of <see cref="LooksThatFollow"/> in a condition of the sources <paramref name="named"/> names that decides a
    /// removal of the place it looks at, as <see cref="RemovalsWhereALinkLeads"/> writes one: a member of the tool's own, by a
    /// name of <see cref="Removing"/>, given the place as the look spells it, in what the condition guards where the look
    /// answers for it, else in what follows it.
    /// </summary>
    /// <param name="compilation">The sources, compiled.</param>
    /// <param name="named">The name of a source to read; null for one not to.</param>
    private static HashSet<string> RemovalsWhereALinkLeadsIn(CSharpCompilation compilation, Func<SyntaxTree, string?> named)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);

        foreach (var tree in compilation.SyntaxTrees)
        {
            if (named(tree) is not { } source)
            {
                continue;
            }

            SemanticModel? model = null;

            foreach (var condition in tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<IfStatementSyntax>())
            {
                foreach (var look in condition.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Where(call => Called(call) is { } name && LooksThatFollow.Contains(name, StringComparer.Ordinal)))
                {
                    model ??= compilation.GetSemanticModel(tree);

                    if (model.GetSymbolInfo(look, TestContext.Current.CancellationToken).Symbol is not IMethodSymbol asked
                        || !(asked.ContainingType.Name == nameof(LookedFiles)
                            || asked.ContainingType.AllInterfaces.Append(asked.ContainingType).Any(type => type.Name == nameof(IFileSystem)))
                        || look.ArgumentList.Arguments.Select(argument => argument.Expression).FirstOrDefault(IsText) is not { } place)
                    {
                        continue;
                    }

                    var spelt = AsSpelt(place);
                    var against = look.Ancestors().TakeWhile(node => node != condition).OfType<PrefixUnaryExpressionSyntax>().Count(not => not.IsKind(SyntaxKind.LogicalNotExpression)) % 2 == 1;

                    if ((against ? Following(condition) : [condition.Statement]).SelectMany(node => node.DescendantNodesAndSelf()).OfType<InvocationExpressionSyntax>().Any(call => Removes(call, spelt)))
                    {
                        found.Add($"{source}|{TypeOf(look)}.{MemberOf(look)}: {asked.Name}({spelt})");
                    }
                }
            }

            bool IsText(ExpressionSyntax given) => model!.GetTypeInfo(given, TestContext.Current.CancellationToken).Type?.SpecialType == SpecialType.System_String;

            bool Removes(InvocationExpressionSyntax call, string place)
                => Called(call) is { } name
                    && Removing.Any(begins => name.StartsWith(begins, StringComparison.Ordinal))
                    && call.ArgumentList.Arguments.Any(argument => AsSpelt(argument.Expression) == place)
                    && model!.GetSymbolInfo(call, TestContext.Current.CancellationToken) is var info
                    && (info.Symbol ?? info.CandidateSymbols.FirstOrDefault())?.ContainingNamespace.ToDisplayString().StartsWith(nameof(DssHarness), StringComparison.Ordinal) == true;
        }

        return found;
    }

    /// <summary>
    /// What runs where the condition of <paramref name="condition"/> does not hold: its else, and the statements after it in
    /// each block it stands in, out to the function it is in.
    /// </summary>
    private static IEnumerable<SyntaxNode> Following(IfStatementSyntax condition)
    {
        if (condition.Else is { } otherwise)
        {
            yield return otherwise.Statement;
        }

        foreach (var node in condition.AncestorsAndSelf().TakeWhile(node => node is not (MemberDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax)))
        {
            var beside = node.Parent switch
            {
                BlockSyntax block => block.Statements,
                SwitchSectionSyntax section => section.Statements,
                _ => default,
            };

            foreach (var statement in beside.SkipWhile(statement => statement != node).Skip(1))
            {
                yield return statement;
            }
        }
    }

    /// <summary>
    /// Every source that reads the process's current directory, and why it does: what each hands to its one reader
    /// (<see cref="DssHarness.Core.Platform.CurrentDirectory"/>), save the property that is the read itself and the one
    /// start that stands where this process does.
    /// </summary>
    private static readonly Dictionary<string, string> CurrentDirectoryReaders = new(StringComparer.Ordinal)
    {
        [@"DssHarness.BuildTool\MSBuildCalls.cs|Session.DepthOf"] = "how deep a folder is as MSBuild, standing in it, is told: past every link",
        [@"DssHarness.Core\Platform\IProcessContext.cs|ProcessContext.CurrentDirectory"] = "the read itself, behind the seam every command's is taken through",
        [@"DssHarness.Core\Application\CommandSession.cs|CommandSession.RunAsync"] = "where a command acts that was given no --directory, or one relative (CommandDirectory.Resolve)",
        [@"DssHarness.Core\Runs\LegRunService.cs|LegRunService.AsOpened"] = "whether a path from the tree's top opens as it is said, where the command was typed there",
        [@"DssHarness.Core\Orchestration\Flow\FlowOutputLogs.cs|FlowOutputLogs.CheckAsync"] = "a relative --output-logs",
        [@"DssHarness.Core\Orchestration\Flow\WorkflowExportService.cs|WorkflowExportService.DestinationOf"] = "a relative --to",
        [@"DssHarness.Core\Execution\SpeltPath.cs|SpeltPath.ByName"] = "a path spelt by something else than this tool, from no directory and not whole",
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.StandsIn"] = "whether the command stands in the worktree its deletion removes",
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|WorktreeService.DescribeHeld"] = "whether what holds the worktree is the command itself",
        [@"DssHarness.Core\Processes\ProcessRunner.cs|ProcessRunner.ThisDirectory"] = "where a child given no directory starts, which a PATH entry that is no whole path is read from",
        [@"DssHarness.Core\Processes\IsolateExec.cs|IsolateExec.RunAsync"] = "where the contained program starts: the directory the tool started this process in for it, read before anything is contained",
    };

    /// <summary>
    /// Each source that reads the process's current directory stands in one table with why: the system's two reads of it
    /// (<see cref="Environment.CurrentDirectory"/>, <see cref="Directory.GetCurrentDirectory"/>) and the seam's, by what each
    /// name binds to. Red where a source reads it that the table does not name, or an entry no longer does; and where a
    /// path's making whole (<see cref="DssHarness.Core.Execution.SpeltPath.ByName"/>) reads it but inside the reader it hands on, which
    /// is asked only for a path that is not whole - read ahead of that, no whole path is made whole in a directory since removed.
    /// </summary>
    [Fact]
    public void TheCurrentDirectory_IsReadOnlyWhereTheTableSaysWhy()
    {
        string[] names = [nameof(Environment.CurrentDirectory), nameof(Directory.GetCurrentDirectory)];
        var read = new HashSet<string>(StringComparer.Ordinal);
        var ahead = new List<string>();

        foreach (var tree in ToolCompiled.Value.SyntaxTrees.Where(tree => tree.FilePath.StartsWith(Src(), StringComparison.Ordinal)))
        {
            SemanticModel? model = null;

            foreach (var name in tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<IdentifierNameSyntax>()
                .Where(name => names.Contains(name.Identifier.ValueText, StringComparer.Ordinal))
                .Where(name => !name.Ancestors().OfType<InvocationExpressionSyntax>().Any(call => Called(call) == "nameof")))
            {
                model ??= ToolCompiled.Value.GetSemanticModel(tree);

                if (model.GetSymbolInfo(name, TestContext.Current.CancellationToken).Symbol is { } symbol and (IPropertySymbol or IMethodSymbol)
                    && (symbol.ContainingType.Name is nameof(Environment) or nameof(Directory)
                        || symbol.ContainingType.AllInterfaces.Append(symbol.ContainingType).Any(type => type.Name == nameof(DssHarness.Core.Platform.IProcessContext))))
                {
                    read.Add($"{Path.GetRelativePath(Src(), tree.FilePath).Replace('/', '\\')}|{TypeOf(name)}.{MemberOf(name)}");

                    if (TypeOf(name) == nameof(DssHarness.Core.Execution.SpeltPath) && !name.Ancestors().OfType<AnonymousFunctionExpressionSyntax>().Any())
                    {
                        ahead.Add(name.GetLocation().GetLineSpan().ToString());
                    }
                }
            }
        }

        StandAsTheTableSays(CurrentDirectoryReaders, read);
        Assert.Equal([], ahead);
        Assert.Contains(
            Prose.Words($"Every source that reads it stands in one table (`ArchitectureTests.{nameof(CurrentDirectoryReaders)}`)."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>The sources that ask the system for its temporary directory, by their paths relative to <c>src</c> and the member that asks, each with why.</summary>
    private static readonly Dictionary<string, string> TemporaryDirectoryReaders = new(StringComparer.Ordinal)
    {
        [@"DssHarness.BuildTool\MSBuildCalls.cs|Session.ApartOf"] = "a program of its own beside the tool, which holds none of its core",
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|PhysicalFileSystem.TemporaryDirectory"] = "the seam's own reading, which every other source asks (IFileSystem.TemporaryDirectory)",
        [@"DssHarness.Core\Processes\ProcessRunner.cs|ProcessRunner.StatusName"] = "a socket this process listens on, held by the system and no file system's: never written, read or listed",
        [@"DssHarness.Core\Processes\ProcessRunner.cs|ProcessRunner.StatusPlaces"] = "where that socket may stand, tried in order",
    };

    /// <summary>
    /// The system's temporary directory is asked of the file system's seam (<see cref="DssHarness.Core.FileSystem.IFileSystem.TemporaryDirectory"/>):
    /// each source that asks the runtime for it, or for a place made in it, stands in one table with why, so what is written
    /// there goes where the file system it is written through keeps it. Red where a source asks that the table does not name,
    /// or an entry no longer does.
    /// </summary>
    [Fact]
    public void TheTemporaryDirectory_IsAskedOfTheSystemOnlyWhereTheTableSaysWhy()
    {
        string[] names = [nameof(Path.GetTempPath), nameof(Path.GetTempFileName), nameof(Directory.CreateTempSubdirectory)];

        StandAsTheTableSays(
            TemporaryDirectoryReaders,
            SourcesUnderSrc()
                .SelectMany(source => CSharpSyntaxTree.ParseText(string.Join('\n', source.Lines)).GetRoot(TestContext.Current.CancellationToken)
                    .DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(call => names.Contains(Called(call), StringComparer.Ordinal))
                    .Select(call => $"{source.Relative}|{TypeOf(call)}.{MemberOf(call)}"))
                .ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>
    /// The places that ask an agent's record where its worktree is (<c>AgentRecord.WorktreePath</c>) and do not find it as a
    /// step of a run finds it (<see cref="Core.Orchestration.AgentWorktrees.WorkedIn"/>), each with why a link on the tree's
    /// way is never followed there, by their paths relative to <c>src</c>.
    /// </summary>
    private static readonly Dictionary<string, string> TreesNotFoundAsAStepFindsThem = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.WorktreeOf"] = "every agent verb asks what stands there of the one rule (AgentWorktrees.StandingAsync) before it reads or writes anything of the tree",
        [@"DssHarness.Core\Orchestration\AgentWorktrees.cs|AgentWorktrees.WorkedIn"] = "the one rule itself",
        [@"DssHarness.Core\Orchestration\Flow\FlowGraphSyncs.cs|FlowGraphSyncs.RequestOfTheRunAsync"] = "a command that is not the run's engine asks what stands there of the one rule (AgentWorktrees.StandingAsync) before its view is synced",
        [@"DssHarness.Core\Orchestration\Flow\FlowOutputLogs.cs|FlowOutputLogs.AddRun"] = "the path is named as left out of the archive, and nothing under it is read",
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.RunFactOf"] = "a template's text that names the place, read by nothing here: a step that works in or reads it finds it by the one rule",
        [@"DssHarness.Core\Orchestration\OrchestratorService.cs|OrchestratorService.InventoryAsync"] = "the listing asks what stands there of the one rule (AgentWorktrees.StandingAsync) before it says anything of the tree",
        [@"DssHarness.Core\Repository\WorktreeStart.cs|WorktreeStart.StandsAtAnAgents"] = "compared with where a command was typed, by what git told of that place, never looked through",
        [@"DssHarness.Core\Space\RunLeftovers.cs|AgentsFreed.Built"] = "what its builds recorded of their sizes is added up for one number of a line, and nothing is written there",
        [@"DssHarness.Core\Space\RunLeftovers.cs|RunLeftovers.AgentsAsync"] = "named in a line; the agent's deletion, its one owner, asks what stands there of the one rule (AgentWorktrees.StandingAsync)",
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|WorktreeService.RefuseALiveAgentsWorktree"] = "compared with the path a deletion was asked of, never looked through",
    };

    /// <summary>
    /// Every step of a run that works in an agent's worktree or reads it - a leg step's legs, an agent's launch, a check's
    /// reading, a graph's sync, what an item changed - finds it by the one rule (<see cref="Core.Orchestration.AgentWorktrees.WorkedIn"/>),
    /// which refuses a tree reached through a link: read from every source of the tool, each place that asks an agent's
    /// record where its worktree is is named, unless it stands in <see cref="TreesNotFoundAsAStepFindsThem"/> with why, and
    /// each entry of the table still stands.
    /// </summary>
    [Fact]
    public void AnAgentsTree_IsFoundByEveryStepByTheOneRule()
    {
        var compilation = ToolCompiled.Value;
        var found = new HashSet<string>(StringComparer.Ordinal);

        foreach (var tree in compilation.SyntaxTrees.Where(tree => tree.FilePath.StartsWith(Src(), StringComparison.Ordinal)))
        {
            SemanticModel? model = null;

            foreach (var call in tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(call => string.Equals(Called(call), nameof(Core.Orchestration.AgentRecord.WorktreePath), StringComparison.Ordinal)))
            {
                model ??= compilation.GetSemanticModel(tree);

                if (model.GetSymbolInfo(call, TestContext.Current.CancellationToken).Symbol is IMethodSymbol { ContainingType.Name: nameof(Core.Orchestration.AgentRecord) })
                {
                    found.Add($"{Path.GetRelativePath(Src(), tree.FilePath).Replace('/', '\\')}|{TypeOf(call)}.{MemberOf(call)}");
                }
            }
        }

        StandAsTheTableSays(TreesNotFoundAsAStepFindsThem, found);
    }

    /// <summary>
    /// Holds the sites found in the sources to the table that names each with why: none it does not name, and no entry of it
    /// no source stands at any more - every one that differs said whole, one to a line.
    /// </summary>
    private static void StandAsTheTableSays(Dictionary<string, string> table, HashSet<string> found)
    {
        var unnamed = found.Where(site => !table.ContainsKey(site)).Order(StringComparer.Ordinal).Select(site => $"not in the table: {site}");
        var gone = table.Keys.Where(site => !found.Contains(site)).Order(StringComparer.Ordinal).Select(site => $"no longer in the sources: {site}");
        List<string> differ = [.. unnamed, .. gone];

        Assert.True(differ.Count == 0, string.Join('\n', differ));
    }

    /// <summary>An expression as it is spelt, its whitespace left out, so the same expression spelt twice reads alike.</summary>
    private static string AsSpelt(ExpressionSyntax expression)
        => string.Concat(expression.DescendantTokens().Select(token => token.Text));
}
