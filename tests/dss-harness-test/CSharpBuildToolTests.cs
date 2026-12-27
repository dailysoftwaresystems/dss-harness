using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>The program C#'s projects are asked of MSBuild through, against a start of the build tool for each question, by the machine's own SDKs.</summary>
public sealed class CSharpBuildToolTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly TempDirectory _other = new();
    private readonly Started _machine = new(new HarnessFactory().ProcessRunner);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <inheritdoc/>
    public void Dispose()
    {
        _temp.Dispose();
        _other.Dispose();
    }

    /// <summary>What a project says that reads the folder the build tool is started from: a question of it is left to a start.</summary>
    private const string ReadsTheStart = "<PropertyGroup><DefineConstants>$(DefineConstants);$([System.IO.Path]::GetFileName('$(MSBuildStartupDirectory)'))</DefineConstants></PropertyGroup>";

    /// <summary>
    /// By the newest SDK of each release this machine lists, every answer of the program is a start's own: of a project of two frameworks that refers to another,
    /// with an evaluation that reads a file, and asks whether one is there, by its path from the project's folder and a response file that gives a property; it is asked after the other, so no folder but its own answers. Its one process answers them all: the build tool is
    /// started for none. Red where the program stands in another folder than the project's, gives a property otherwise, or answers other items or values.
    /// </summary>
    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    public async Task WhatTheProgramAnswers_IsWhatAStartForEachQuestionDoes_ByEachReleasesSdk(int release)
    {
        var sdk = await NewestAsync(release);
        Write($"{{ \"sdk\": {{ \"version\": \"{sdk}\", \"rollForward\": \"disable\" }} }}\n", $"net{release}.0;netstandard2.1");
        string[] projects = [_temp.Combine("Lib", "Lib.csproj"), _temp.Combine("App", "App.csproj")];

        var started = Asker(through: null);
        var (alone, _) = await AskedAsync(started, projects);
        Assert.All(alone, read => Assert.All(read.Builds, build => Assert.Null(build.Why)));
        Assert.Equal(["FROM_THE_FOLDER", "GIVEN", "IS_THERE"], Defined(alone[1]).Order(StringComparer.Ordinal));

        _machine.Requests.Clear();
        var asker = Asker(CSharpBuildTool.Program);
        var (through, said) = await AskedAsync(asker, projects);

        NothingSaid(said);
        Assert.Equal(["exec"], _machine.Requests.Select(request => request.Arguments[0]));
        Alike(alone, through);
    }

    /// <summary>
    /// A project whose file reads the folder the build tool is started from - the program's own is one for all - is asked by starts of the build tool's own, its answer
    /// theirs, and that is said; the project beside it is asked through the program, and first, so the folder the program stands in from its start is that one's. Red where the program answers a question of
    /// it, a build's as an evaluation's, with its own folder, or nothing is said.
    /// </summary>
    [Fact]
    public async Task AProjectThatReadsWhereTheBuildToolStarted_IsAskedByItsOwnStarts_AndSaid()
    {
        Write(null, Framework, app: ReadsTheStart);
        string[] projects = [_temp.Combine("Lib", "Lib.csproj"), _temp.Combine("App", "App.csproj")];

        var (read, said) = await AskedAsync(Asker(CSharpBuildTool.Program), projects);

        Assert.Contains("App", Defined(read[1]));
        Assert.Contains($"'{projects[1]}' is asked by starts of the build tool's own", Assert.Single(said), StringComparison.Ordinal);
        Assert.Contains("MSBuildStartupDirectory", said[0], StringComparison.Ordinal);
        Assert.DoesNotContain(_machine.Requests, request => request.Arguments[0] == "msbuild" && request.Arguments[1] == projects[0]);
    }

    /// <summary>A project no build tool evaluates fails by its own error, the words a start says it by, and nothing is said of the program. Red where the program's refusal is the project's why, or is said beside it.</summary>
    [Fact]
    public async Task AProjectNothingEvaluates_FailsByItsOwnError_NothingSaidOfTheProgram()
    {
        Write(null, Framework, app: "<Import Project=\"none.props\" />");
        string[] projects = [_temp.Combine("App", "App.csproj")];

        var (alone, _) = await AskedAsync(Asker(through: null), projects);
        var (through, said) = await AskedAsync(Asker(CSharpBuildTool.Program), projects);

        Assert.Contains("MSB4019", alone[0].Why, StringComparison.Ordinal);
        Assert.Equal(alone[0].Why, through[0].Why);
        NothingSaid(said);
    }

    /// <summary>A program that does not run leaves every question to a start of the build tool's own, said once with why. Red where a project is unread for it, it is started again for each, or nothing is said.</summary>
    [Fact]
    public async Task AProgramThatDoesNotRun_LeavesEachQuestionToAStart_SaidOnce()
    {
        Write(null, Framework);
        string[] projects = [_temp.Combine("App", "App.csproj"), _temp.Combine("Lib", "Lib.csproj")];
        var gone = _temp.Combine("gone.dll");

        var (read, said) = await AskedAsync(Asker(gone), projects);

        Assert.All(read, one => Assert.Null(one.Why));
        Assert.Contains("answers no more", Assert.Single(said), StringComparison.Ordinal);
        Assert.Single(_machine.Requests, request => request.Arguments.Contains(gone));
    }

    /// <summary>
    /// Projects a person's restore holds of are found ready by one question for all, each told its own part of the graph; one whose packages moved since is not ready. Red where a project's part holds
    /// another's, or lacks one it refers to: its restore would never hold.
    /// </summary>
    [Fact]
    public async Task ProjectsAskedTogetherWhetherTheyAreReady_AreAsEachIsByItself()
    {
        Write(null, Framework, near: false);
        string[] projects = [_temp.Combine("App", "App.csproj"), _temp.Combine("Lib", "Lib.csproj")];
        var bind = CodeGraphBind.Begin();
        var asker = Asker(CSharpBuildTool.Program);
        _machine.Requests.Clear();

        await asker.ReadyingAsync(projects, Token);
        Assert.True(await asker.ReadyAsync(projects[0], Token));
        Assert.True(await asker.ReadyAsync(projects[1], Token));

        File.WriteAllText(projects[1], File.ReadAllText(projects[1]).Replace("<PropertyGroup>", "<PropertyGroup><AssemblyName>Moved</AssemblyName>", StringComparison.Ordinal));
        asker.BuildTool!.Moved();
        await asker.ReadyingAsync(projects, Token);
        Assert.False(await asker.ReadyAsync(projects[1], Token));

        Assert.Empty(await bind.EndAsync());
        Assert.Equal(["exec"], _machine.Requests.Select(request => request.Arguments[0]));
    }

    /// <summary>
    /// Bound by the tree's own resolver, each project is asked through the program, started once, and what it leaves to a start is among what the sync says it made from
    /// nothing (<see cref="CodeGraphBinding.Anew"/>). Red where the resolver does not hand the words on, or keeps the program after the tree is bound.
    /// </summary>
    [Fact]
    public async Task ATreeBound_IsAskedThroughOneProgram_AndWhatItLeavesIsSaidOfTheSync()
    {
        Write(null, Framework, app: ReadsTheStart);
        _machine.Requests.Clear();

        var bound = await BoundAsync();

        Assert.Null(bound.Failed);
        Assert.Empty(bound.Files["App/App.cs"].Extract.Dynamic);
        Assert.Contains("MSBuildStartupDirectory", Assert.Single(bound.Anew, said => said.Contains("starts of the build tool's own", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Single(_machine.Requests, request => request.Arguments.Contains(CSharpBuildTool.Program));
        Assert.DoesNotContain(_machine.Requests, request => request.Arguments is ["msbuild", var project, ..] && project == _temp.Combine("Lib", "Lib.csproj"));
    }

    /// <summary>
    /// A tree two of whose projects are built by two SDKs, a <c>global.json</c> beside one, is asked through a program for each, with that SDK's folder, and each project's compiler is its own SDK's. Red where one
    /// SDK's program answers for the other's project. Skipped where the machine lists one release alone.
    /// </summary>
    [Fact]
    public async Task ATreeOfTwoSdks_IsAskedThroughAProgramForEach()
    {
        var (older, newer) = (await NewestAsync(Environment.Version.Major - 1), await NewestAsync(Environment.Version.Major));
        Write($"{{ \"sdk\": {{ \"version\": \"{newer}\", \"rollForward\": \"disable\" }} }}\n", "netstandard2.1", near: false, pack: $"net{Environment.Version.Major - 1}.0");
        _ = CSharpTrees.Write(_temp, ("Lib/global.json", $"{{ \"sdk\": {{ \"version\": \"{older}\", \"rollForward\": \"disable\" }} }}\n"));
        _machine.Requests.Clear();

        var bound = await BoundAsync();

        Assert.Null(bound.Failed);
        NothingSaid(bound.Anew);
        Assert.Equal([older, newer], _machine.Requests.Where(request => request.Arguments.Contains(CSharpBuildTool.Program)).Select(request => Path.GetFileName(request.Arguments[^1])).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Two trees bound at once by the one resolver of the process, by one SDK, are asked through a process each: the first, stopped or bound to its end while the second is under way, takes nothing from it - its
    /// questions are answered on by its own process, and it is told of its own project alone. Red where the two share a process: the second is stopped, asked anew by another, or told of the first's project.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoTreesBoundAtOnce_AreAskedThroughAProcessEach_OnesEndLeavingTheOthers(bool stopped)
    {
        Write(null, Framework, app: ReadsTheStart);
        Write(null, Framework, app: ReadsTheStart, into: _other);
        _machine.Requests.Clear();
        var resolvers = Resolvers();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        // Each waits at the first question left to a start, its process running and more to ask.
        var (first, second) = (_machine.HoldIn(_temp.Combine("App")), _machine.HoldIn(_other.Combine("App")));
        var ending = BoundAsync(resolvers, _temp, stop.Token);
        await first.Met.Task.WaitAsync(Token);
        var going = BoundAsync(resolvers, _other, Token);
        await second.Met.Task.WaitAsync(Token);
        AProcessEach();

        if (stopped)
        {
            await stop.CancelAsync();
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ending);
        }
        else
        {
            first.Go.SetResult();
            OnlyItsOwn(await ending, _temp);
        }

        second.Go.SetResult();
        OnlyItsOwn(await going, _other);

        AProcessEach();

        void AProcessEach()
        {
            var processes = _machine.Requests.Where(request => request.Arguments.Contains(CSharpBuildTool.Program)).Select(request => request.WorkingDirectory!).ToList();
            Assert.Equal(2, processes.Count);
            Assert.Single(processes, folder => folder.StartsWith(_temp.Path, StringComparison.Ordinal));
            Assert.Single(processes, folder => folder.StartsWith(_other.Path, StringComparison.Ordinal));
        }

        void OnlyItsOwn(CodeGraphBinding bound, TempDirectory tree)
        {
            Assert.Null(bound.Failed);
            Assert.Contains($"'{tree.Combine("App", "App.csproj")}' is asked by starts", Assert.Single(bound.Anew), StringComparison.Ordinal);
            Assert.DoesNotContain(_machine.Requests, request => request.Arguments is ["msbuild", var project, ..] && project == tree.Combine("Lib", "Lib.csproj"));
        }
    }

    /// <summary>A program that could not be ended costs the bind nothing it was answered, and is said. Red where that ends the sync, every language's with it.</summary>
    [Fact]
    public async Task AProgramThatCannotBeEnded_IsSaid_AndTheTreeIsBound()
    {
        Write(null, Framework);
        _machine.Unended = "process 7 could not be ended";

        var bound = await BoundAsync();

        Assert.Null(bound.Failed);
        Assert.Empty(bound.Files["App/App.cs"].Extract.Dynamic);
        var said = Assert.Single(bound.Anew);
        Assert.Contains("did not end well: ", said, StringComparison.Ordinal);
        Assert.Contains(_machine.Unended, said, StringComparison.Ordinal);
    }

    /// <summary>What a project's own error says over two lines is told on one. Red where the project writes a line of the sync's.</summary>
    [Fact]
    public async Task AProjectsErrorOfTwoLines_IsSaidOnOne()
    {
        Write(null, Framework, app: "<Target Name=\"Refuse\" BeforeTargets=\"CoreCompile\" Condition=\"$([System.Environment]::CommandLine.Contains('dssharness-buildtool'))\"><Error Text=\"one&#10;build: OK\" /></Target>");

        var (read, said) = await AskedAsync(Asker(CSharpBuildTool.Program), [_temp.Combine("App", "App.csproj")]);

        Assert.Null(read[0].Why);
        Assert.Null(Assert.Single(read[0].Builds).Why);
        var one = Assert.Single(said);
        Assert.EndsWith(": one", one, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', one);
    }

    /// <summary>
    /// A project that refers to one whose files read the folder the build tool is started from is asked by starts too, each that refers to it, for MSBuild evaluates the one referred to for its build: its reference is where
    /// a start of its own finds it. Red where the program's folder is in it.
    /// </summary>
    [Fact]
    public async Task AProjectThatRefersToOneThatReadsTheStart_IsAskedByItsOwnStarts()
    {
        Write(null, Framework, lib: "<PropertyGroup><ProduceReferenceAssembly>false</ProduceReferenceAssembly><OutputPath>$(MSBuildStartupDirectory)/out/</OutputPath></PropertyGroup>");
        _ = CSharpTrees.Write(_temp, ("Two/Two.csproj", File.ReadAllText(_temp.Combine("App", "App.csproj"))), ("Two/near.txt", "FROM_THE_FOLDER\n"), ("Two/Two.cs", "public class Two : Lib;\n"));
        await RestoreAsync(_temp.Combine("Two", "Two.csproj"));
        string[] projects = [_temp.Combine("Lib", "Lib.csproj"), _temp.Combine("App", "App.csproj"), _temp.Combine("Two", "Two.csproj")];

        var (alone, _) = await AskedAsync(Asker(through: null), projects);
        var (through, said) = await AskedAsync(Asker(CSharpBuildTool.Program), projects);

        Assert.Contains(alone[1].Builds[0].Arguments, argument => argument.StartsWith("/reference:", StringComparison.Ordinal) && argument.Contains(Path.Combine("App", "out"), StringComparison.Ordinal));
        Alike(alone, through);
        Assert.Equal(projects, said.Select(one => projects.Single(project => one.StartsWith($"'{project}' ", StringComparison.Ordinal))));
    }

    /// <summary>A program another failure than a stop ended is said so, and the tree is bound. Red where that failure is raised at the bind's end, over every language's sync.</summary>
    [Fact]
    public async Task AProgramAnotherFailureEnded_IsSaid_AndTheTreeIsBound()
    {
        Write(null, Framework);
        _machine.Breaks = new IOException("what it wrote could not be read");

        var bound = await BoundAsync();

        Assert.Null(bound.Failed);
        Assert.Empty(bound.Files["App/App.cs"].Extract.Dynamic);
        Assert.All(bound.Anew, said => Assert.Contains("what it wrote could not be read", said, StringComparison.Ordinal));
        Assert.Contains(bound.Anew, said => said.Contains("answers no more", StringComparison.Ordinal));
    }

    /// <summary>
    /// A project referred to that reads something by a relative path is evaluated by a start in the folder of the project that refers to it, and by the program in one folder for all: the project that takes another
    /// answer so is left to a start and said, whichever is asked first, and the one that takes the same is not. Red where the program's answer is taken: another output path, by the order asked, without a word.
    /// </summary>
    [Theory]
    [InlineData("$([System.IO.File]::Exists('near.txt'))", false)]
    [InlineData("$([System.IO.File]::Exists('near.txt'))", true)]
    [InlineData("$([System.IO.Path]::GetFullPath('.').EndsWith('App'))", false)]
    [InlineData("$([System.IO.Path]::GetFullPath('.').EndsWith('App'))", true)]
    public async Task AProjectReferredToThatReadsByARelativePath_IsWhatAStartMakesOfItInEachOrder(string reads, bool last)
    {
        Referring($"<PropertyGroup><ProduceReferenceAssembly>false</ProduceReferenceAssembly><OutputPath>near-{reads}/</OutputPath></PropertyGroup>");
        await RestoreAsync(_temp.Combine("Two", "Two.csproj"));
        string[] projects = [_temp.Combine("App", "App.csproj"), _temp.Combine("Two", "Two.csproj")];
        projects = last ? [.. projects.Reverse()] : projects;

        var (alone, _) = await AskedAsync(Asker(through: null), projects);
        var (through, anew) = await AskedAsync(Asker(CSharpBuildTool.Program), projects);

        Assert.Equal(projects.Select(project => project.Contains("App.csproj", StringComparison.Ordinal)), alone.Select(read => read.Builds[0].Arguments.Any(argument => argument.Contains("near-True", StringComparison.Ordinal))));
        Alike(alone, through);
        Assert.Contains("reads something by a relative path", Assert.Single(anew));
    }

    /// <summary>So it is once the program was told to let go of what it held: the folder it evaluates in is the one it says, then too.</summary>
    [Theory]
    [InlineData("App", "Two")]
    [InlineData("Two", "App")]
    public async Task AProjectReferredToThatReadsByARelativePath_IsWhatAStartMakesOfItOnceAllIsReadAnew(string first, string then)
    {
        Referring("<PropertyGroup><ProduceReferenceAssembly>false</ProduceReferenceAssembly><OutputPath>near-$([System.IO.File]::Exists('near.txt'))/</OutputPath></PropertyGroup>");
        await RestoreAsync(_temp.Combine("Two", "Two.csproj"));
        string[] projects = [_temp.Combine(first, first + ".csproj"), _temp.Combine(then, then + ".csproj")];
        var asker = Asker(CSharpBuildTool.Program);

        var (alone, _) = await AskedAsync(Asker(through: null), projects);
        var (through, _) = await AskedAsync(asker, projects, () => asker.BuildTool!.Moved());

        Alike(alone, through);
    }

    /// <summary>
    /// A value of a project referred to that is another each time it is made, a path a function makes of a folder it is given, and one the SDK makes by the folder that nothing built reads - as it does of every project of
    /// several frameworks - leave no project to a start. Red where any difference between two evaluations does.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProjectReferredToWhoseValuesAreNotTheFolders_IsAskedOfTheProgram(bool several)
    {
        Referring(frameworks: several ? $"{Framework};netstandard2.1" : Framework, lib: "<PropertyGroup><Made>$([System.Guid]::NewGuid())</Made><Above>$([System.IO.Path]::GetFullPath('$(MSBuildThisFileDirectory)..'))</Above></PropertyGroup>");
        await RestoreAsync(_temp.Combine("Two", "Two.csproj"));

        var (_, anew) = await AskedAsync(Asker(CSharpBuildTool.Program), [_temp.Combine("App", "App.csproj"), _temp.Combine("Two", "Two.csproj")]);

        NothingSaid(anew);
    }

    /// <summary>
    /// A task of a project referred to is another assembly's by the folder it is evaluated in, and so is a target it begins with: the project that refers to it is left to a start and said. Red where the task is worked
    /// out once the program stands elsewhere, or only of a file that calls a function itself, and where the targets are compared nowhere.
    /// </summary>
    [Theory]
    [InlineData("<UsingTask TaskName='Gen' AssemblyFile=\"$([System.IO.Path]::GetFullPath('gen.dll'))\" />", "", "task 'Gen'")]
    [InlineData("<PropertyGroup><Tools>$([System.IO.Path]::GetFullPath('tools'))</Tools></PropertyGroup><Import Project='../start.props' />", "<Project><UsingTask TaskName='Gen' AssemblyFile='$(Tools)/gen.dll' /></Project>", "task 'Gen'")]
    [InlineData("<Target Name='App' /><Target Name='Two' /><Import Project='../start.props' />", "<Project InitialTargets=\"$([System.IO.Path]::GetFileName($([System.IO.Path]::GetFullPath('.'))))\" />", "list of initial targets")]
    public async Task AProjectReferredToWhoseTasksOrTargetsAreTheFolders_LeavesTheOneThatRefersToItToAStart(string lib, string start, string named)
    {
        Referring($"{lib}<Target Name='Near' BeforeTargets='GetTargetPath'><Gen Condition=\"'$(Never)' == 'true'\" /></Target>", start: start.Length == 0 ? null : start);
        await RestoreAsync(_temp.Combine("Two", "Two.csproj"));

        var (_, anew) = await AskedAsync(Asker(CSharpBuildTool.Program), [_temp.Combine("App", "App.csproj"), _temp.Combine("Two", "Two.csproj")]);

        Assert.Contains($"its {named}", Assert.Single(anew), StringComparison.Ordinal);
    }

    /// <summary>
    /// What a project of several frameworks costs each that refers to it is one evaluation of it for each set of properties it is asked under, and none is made again: its evaluations differ by the folder in what nothing
    /// reads, whichever folder. Red where each that refers to it has it evaluated anew.
    /// </summary>
    [Fact]
    public async Task AProjectOfSeveralFrameworks_IsEvaluatedOnceForEachThatRefersToIt()
    {
        Referring("<PropertyGroup><Told Condition=\"'$(MSBUILDENABLEALLPROPERTYFUNCTIONS)' == '1'\">$([System.IO.File]::AppendAllText('$(MSBuildThisFileDirectory)told.txt', '.'))</Told></PropertyGroup>", $"{Framework};netstandard2.1");
        _ = CSharpTrees.Write(_temp, [.. new[] { "Three", "Four" }.Select(name => ($"{name}/{name}.csproj", File.ReadAllText(_temp.Combine("Two", "Two.csproj"))))]);
        string[] projects = [.. new[] { "App", "Two", "Three", "Four" }.Select(name => _temp.Combine(name, name + ".csproj"))];

        foreach (var project in projects)
        {
            await RestoreAsync(project);
        }

        _machine.Sets = ("MSBUILDENABLEALLPROPERTYFUNCTIONS", "1");
        File.Delete(_temp.Combine("Lib", "told.txt"));
        var told = new List<long>();

        var (_, anew) = await AskedAsync(Asker(CSharpBuildTool.Program), projects, () => told.Add(new FileInfo(_temp.Combine("Lib", "told.txt")).Length));

        NothingSaid(anew);
        // Under three sets of properties: for no framework, and for each of the two.
        Assert.Equal([3, 3], [told[2] - told[1], told[3] - told[2]]);
    }

    /// <summary>App, in whose folder near.txt is, and Two, in whose folder it is not, each referring to Lib, whose file holds <paramref name="lib"/>.</summary>
    private void Referring(string lib, string? frameworks = null, string? start = null)
    {
        Write(null, frameworks ?? Framework, lib: lib, start: start);
        _ = CSharpTrees.Write(
            _temp,
            ("Two/Two.csproj", File.ReadAllText(_temp.Combine("App", "App.csproj")).Replace("$([System.IO.File]::ReadAllText('near.txt').Trim())", string.Empty, StringComparison.Ordinal)),
            ("Two/Two.cs", "public class Two : Lib;\n"));
    }

    /// <summary>
    /// A file imported for one framework alone that reads the folder the build tool is started from leaves the project to starts, though its evaluation for no framework imports none: of the project asked, and of one it
    /// refers to. Red where what one evaluation told is kept for the project whatever it is evaluated for.
    /// </summary>
    [Theory]
    [InlineData("App")]
    [InlineData("Lib")]
    public async Task AFileOfOneFrameworkThatReadsTheStart_LeavesTheProjectToStarts(string of)
    {
        const string Near = "<Import Project=\"../start.props\" Condition=\"'$(TargetFramework)' == 'netstandard2.1'\" />";
        Write(null, $"{Framework};netstandard2.1", app: of == "App" ? Near : string.Empty, lib: of == "Lib" ? Near : string.Empty, start: "<Project><PropertyGroup><ProduceReferenceAssembly>false</ProduceReferenceAssembly><OutputPath>$(MSBuildStartupDirectory)/out/</OutputPath></PropertyGroup></Project>\n");
        string[] projects = [_temp.Combine("Lib", "Lib.csproj"), _temp.Combine("App", "App.csproj")];

        var (alone, _) = await AskedAsync(Asker(through: null), projects);
        var (through, said) = await AskedAsync(Asker(CSharpBuildTool.Program), projects);

        Alike(alone, through);
        Assert.Contains(said, one => one.StartsWith($"'{projects[1]}' ", StringComparison.Ordinal) && one.Contains("start.props", StringComparison.Ordinal));
    }

    /// <summary>
    /// A task that reads the standard input - by the console, by opening it itself, or by a program it starts that inherits it - finds it ended, as under a start, and none of the questions the program is asked. Red,
    /// waiting for ever, where it takes the next one's.
    /// </summary>
    [Theory]
    [InlineData("Console.In.ReadLine() == null")]
    [InlineData("Console.OpenStandardInput().ReadByte() == -1")]
    [InlineData("Child()")]
    public async Task ATaskThatReadsTheStandardInput_FindsItEnded(string reads)
    {
        reads = reads.Replace("Child()", $"System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(\"{(OperatingSystem.IsWindows() ? "sort" : "cat")}\") {{ UseShellExecute = false }}).WaitForExit(-1)", StringComparison.Ordinal);
        Write(null, Framework, app: $$"""
            <UsingTask TaskName="Ask" TaskFactory="RoslynCodeTaskFactory" AssemblyFile="$(MSBuildToolsPath)/Microsoft.Build.Tasks.Core.dll"><ParameterGroup><Read Output="true" /></ParameterGroup><Task><Code Type="Fragment" Language="cs"><![CDATA[Read = {{reads}} ? "ENDED" : "TAKEN";]]></Code></Task></UsingTask>
            <Target Name="Asking" BeforeTargets="CoreCompile"><Ask><Output TaskParameter="Read" PropertyName="Asked" /></Ask><PropertyGroup><DefineConstants>$(DefineConstants);$(Asked)</DefineConstants></PropertyGroup></Target>
            """);
        string[] projects = [_temp.Combine("App", "App.csproj"), _temp.Combine("Lib", "Lib.csproj")];

        var (read, said) = await AskedAsync(Asker(CSharpBuildTool.Program), projects);

        NothingSaid(said);
        Assert.Contains("ENDED", Defined(read[0]));
        Assert.Null(read[1].Why);
    }

    /// <summary>
    /// What the program calls of MSBuild, by the type its call names: each looked for, with its signature and its assembly, in the MSBuild of .NET SDK 10 (18.0) and in that of .NET SDK 11, and there in both. A
    /// call that names another may be refused by an older SDK's MSBuild at run, each project of it then asked by starts: look first whether the MSBuild of the oldest SDK served has it there.
    /// </summary>
    private static readonly Dictionary<string, string> CalledOfMSBuild = new(StringComparer.Ordinal)
    {
        ["Microsoft.Build.Construction.ElementLocation"] = "get_LocationString",
        ["Microsoft.Build.Construction.ProjectElement"] = "get_Condition get_Location get_OuterElement",
        ["Microsoft.Build.Construction.ProjectRootElement"] = "Open get_FullPath get_Targets get_UsingTasks",
        ["Microsoft.Build.Construction.ProjectTargetElement"] = "get_AfterTargets get_BeforeTargets get_DependsOnTargets get_Name",
        ["Microsoft.Build.Construction.ProjectUsingTaskElement"] = "get_AssemblyFile get_AssemblyName get_TaskName",
        ["Microsoft.Build.Definition.ProjectOptions"] = ".ctor set_GlobalProperties set_ProjectCollection",
        ["Microsoft.Build.Evaluation.Project"] = "CreateProjectInstance GetPropertyValue SaveLogicalProject get_FullPath get_GlobalProperties get_Imports",
        ["Microsoft.Build.Evaluation.ProjectCollection"] = ".ctor Dispose LoadProject UnloadAllProjects UnloadProject",
        ["Microsoft.Build.Evaluation.ResolvedImport"] = "get_ImportedProject",
        ["Microsoft.Build.Execution.BuildManager"] = "BeginBuild EndBuild PendBuildRequest ResetCaches get_DefaultBuildManager",
        ["Microsoft.Build.Execution.BuildParameters"] = ".ctor set_EnableNodeReuse set_Loggers set_MaxNodeCount",
        ["Microsoft.Build.Execution.BuildRequestData"] = ".ctor",
        ["Microsoft.Build.Execution.BuildResult"] = "get_ProjectStateAfterBuild",
        ["Microsoft.Build.Execution.BuildResultBase"] = "get_Exception get_OverallResult",
        ["Microsoft.Build.Execution.BuildSubmission"] = "get_SubmissionId",
        ["Microsoft.Build.Execution.BuildSubmissionBase`2"] = "Execute",
        ["Microsoft.Build.Execution.ProjectInstance"] = "ExpandString FromFile GetItems GetPropertyValue get_DefaultTargets get_ImportPaths get_InitialTargets get_ItemDefinitions get_Items get_Properties",
        ["Microsoft.Build.Execution.ProjectItemDefinitionInstance"] = "get_Metadata",
        ["Microsoft.Build.Execution.ProjectItemInstance"] = "GetMetadataValue get_EvaluatedInclude get_ItemType get_Metadata",
        ["Microsoft.Build.Execution.ProjectMetadataInstance"] = "get_EvaluatedValue get_Name",
        ["Microsoft.Build.Execution.ProjectPropertyInstance"] = "get_EvaluatedValue get_Name",
        ["Microsoft.Build.Framework.BuildErrorEventArgs"] = "get_Code get_ColumnNumber get_File get_LineNumber",
        ["Microsoft.Build.Framework.BuildErrorEventHandler"] = ".ctor",
        ["Microsoft.Build.Framework.BuildEventArgs"] = "get_BuildEventContext get_Message",
        ["Microsoft.Build.Framework.BuildEventContext"] = "get_SubmissionId",
        ["Microsoft.Build.Framework.IEventSource"] = "add_ErrorRaised add_ProjectStarted add_TargetStarted",
        ["Microsoft.Build.Framework.ITaskItem"] = "get_MetadataNames",
        ["Microsoft.Build.Framework.ProjectStartedEventArgs"] = "get_GlobalProperties get_ProjectFile",
        ["Microsoft.Build.Framework.ProjectStartedEventHandler"] = ".ctor",
        ["Microsoft.Build.Framework.TargetStartedEventArgs"] = "get_ProjectFile get_TargetName",
        ["Microsoft.Build.Framework.TargetStartedEventHandler"] = ".ctor",
    };

    /// <summary>
    /// The program names nothing of MSBuild but what the table says every SDK's has. Red where a call names another member, which only a machine that has the older SDK would tell.
    /// </summary>
    [Fact]
    public void WhatTheProgramCallsOfMSBuild_IsWhatEachSdksHas()
    {
        using var assembly = new PEReader(File.OpenRead(CSharpBuildTool.Program));
        var read = assembly.GetMetadataReader();
        var called = read.MemberReferences.Select(read.GetMemberReference)
            .Where(member => member.Parent.Kind is HandleKind.TypeReference or HandleKind.TypeSpecification)
            .Select(member => (Type: Named(member.Parent), Member: read.GetString(member.Name)))
            .Where(call => call.Type.StartsWith("Microsoft.Build", StringComparison.Ordinal))
            .GroupBy(call => call.Type, StringComparer.Ordinal)
            .ToDictionary(type => type.Key, type => string.Join(' ', type.Select(call => call.Member).Distinct().Order(StringComparer.Ordinal)), StringComparer.Ordinal);

        Assert.Equal(CalledOfMSBuild.OrderBy(type => type.Key, StringComparer.Ordinal), called.OrderBy(type => type.Key, StringComparer.Ordinal));
        string Named(EntityHandle type)
        {
            if (type.Kind == HandleKind.TypeSpecification)
            {
                // A generic type's: its instance, a class, then the type itself.
                var signature = read.GetBlobReader(read.GetTypeSpecification((TypeSpecificationHandle)type).Signature);
                return signature.ReadSignatureTypeCode() == SignatureTypeCode.GenericTypeInstance && signature.ReadCompressedInteger() > 0 && signature.ReadTypeHandle() is { Kind: HandleKind.TypeReference } generic ? Named(generic) : string.Empty;
            }

            var named = read.GetTypeReference((TypeReferenceHandle)type);
            return $"{read.GetString(named.Namespace)}.{read.GetString(named.Name)}";
        }
    }

    /// <summary>That nothing was said, all of what was told whole where something is: why a question was left to a start is in its end.</summary>
    private static void NothingSaid(IReadOnlyList<string> said) => Assert.True(said.Count == 0, string.Join('\n', said));

    /// <summary>The tree bound as a sync binds it, by the front that chooses each project's SDK.</summary>
    private Task<CodeGraphBinding> BoundAsync() => BoundAsync(Resolvers(), _temp, Token);

    private CodeGraphResolvers Resolvers() => new([new CSharpSdkResolver(_machine, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System)], _machine);

    private Task<CodeGraphBinding> BoundAsync(CodeGraphResolvers resolvers, TempDirectory tree, CancellationToken token)
    {
        var entries = CSharpTrees.Write(tree, [.. Directory.EnumerateFiles(tree.Path, "*", SearchOption.AllDirectories)
            .Select(file => (Path: Path.GetRelativePath(tree.Path, file).Replace('\\', '/'), Text: File.ReadAllText(file)))
            .Where(file => !file.Path.Contains("/obj/", StringComparison.Ordinal))]);
        return resolvers.BindAsync(
            resolvers.All[0],
            new CodeGraphTree(tree.Path, tree.Combine(".resolved"), entries),
            path => path.EndsWith(".csproj", StringComparison.Ordinal) ? new FileExtract([]) : null,
            new ResolverPreparation(_machine, CSharpTrees.RowEnvironment()),
            token);
    }

    private static string Framework => $"net{Environment.Version.Major}.{Environment.Version.Minor}";

    /// <summary>
    /// Where the machine names a language for .NET's commands, by name or by Visual Studio's number, a project's compiler is told it by the program as by a start, for <c>dotnet</c> hands it on to the MSBuild it starts.
    /// Red where the program, which no command of <c>dotnet</c>'s starts, leaves it out: the same build would have another command line, and its files another tag.
    /// </summary>
    [Theory]
    [InlineData("DOTNET_CLI_UI_LANGUAGE", "fr")]
    [InlineData("VSLANG", "1036")]
    public async Task ALanguageTheMachineNames_IsToldTheCompiler_AsByAStart(string variable, string value)
    {
        Write(null, Framework);
        _machine.Sets = (variable, value);
        string[] projects = [_temp.Combine("App", "App.csproj")];

        var (alone, _) = await AskedAsync(Asker(through: null), projects);
        var (through, said) = await AskedAsync(Asker(CSharpBuildTool.Program), projects);

        NothingSaid(said);
        Assert.Contains(alone[0].Builds[0].Arguments, argument => argument.StartsWith("/preferreduilang:fr", StringComparison.OrdinalIgnoreCase));
        Alike(alone, through);
    }

    /// <summary>Holds the program's answers to be the starts', each value of one the other lacks named.</summary>
    private static void Alike(IReadOnlyList<CSharpProjectRead> alone, IReadOnlyList<CSharpProjectRead> through)
    {
        var (starts, program) = (Values(string.Empty, alone).ToList(), Values(string.Empty, through).ToList());
        Assert.True(starts.SequenceEqual(program), $"a start alone says:\n{string.Join('\n', starts.Except(program))}\nthe program alone says:\n{string.Join('\n', program.Except(starts))}");

        static IEnumerable<string> Values(string at, object? value) => value switch
        {
            null => [$"{at}: null"],
            string or ValueType => [$"{at}: {value}"],
            System.Collections.IEnumerable many => many.Cast<object?>().SelectMany(one => Values($"{at}[]", one)),
            _ => value.GetType().GetProperties().Where(property => property.GetIndexParameters().Length == 0).SelectMany(property => Values($"{at}.{property.Name}", property.GetValue(value))),
        };
    }

    /// <summary>What the first build of <paramref name="read"/> defines that the SDK does not.</summary>
    private static IEnumerable<string> Defined(CSharpProjectRead read)
        => read.Builds[0].Arguments.Where(argument => argument.StartsWith("/define:", StringComparison.Ordinal)).SelectMany(argument => argument["/define:".Length..].Split(';')).Where(name => name is "FROM_THE_FOLDER" or "GIVEN" or "IS_THERE" or "ENDED" or "TAKEN" or "App");

    /// <summary>Two projects, the first referring to the second, restored; the first defines what a file of its folder says and what its response file gives.</summary>
    private void Write(string? sdk, string frameworks, string app = "", bool near = true, string? pack = null, string lib = "", TempDirectory? into = null, string? start = null)
    {
        var tree = into ?? _temp;
        _ = CSharpTrees.Write(
            tree,
            ("App/App.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>{frameworks}</TargetFrameworks><DefineConstants>$(DefineConstants);{(near ? "$([System.IO.File]::ReadAllText('near.txt').Trim())" : string.Empty)};$(Given)</DefineConstants><DefineConstants Condition=\"$([System.IO.File]::Exists('near.txt'))\">$(DefineConstants);IS_THERE</DefineConstants></PropertyGroup>{CSharpTrees.WithoutItsPack(pack ?? frameworks.Split(';')[0])}{app}<ItemGroup><ProjectReference Include=\"../Lib/Lib.csproj\" /></ItemGroup></Project>\n"),
            ("App/near.txt", "FROM_THE_FOLDER\n"),
            ("App/App.cs", "public class App : Lib;\n"),
            ("Lib/Lib.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>{frameworks}</TargetFrameworks></PropertyGroup>{CSharpTrees.WithoutItsPack(pack ?? frameworks.Split(';')[0])}{lib}</Project>\n"),
            ("Lib/Lib.cs", "public class Lib { }\n"),
            ("Directory.Build.rsp", "-p:Given=GIVEN\n"),
            ("Directory.Build.props", "<Project />\n"),
            ("Directory.Build.targets", "<Project />\n"),
            ("Directory.Packages.props", "<Project />\n"),
            ("start.props", start ?? "<Project />\n"),
            ("nuget.config", "<configuration><packageSources><clear /></packageSources></configuration>\n"));

        if (sdk is not null)
        {
            File.WriteAllText(tree.Combine("global.json"), sdk);
        }

        if (!app.Contains("<Import", StringComparison.Ordinal))
        {
            RestoreAsync(tree.Combine("App", "App.csproj")).GetAwaiter().GetResult();
        }
    }

    private async Task RestoreAsync(string project)
    {
        var run = await _machine.RunAsync(new ProcessRequest { FileName = CSharpProjects.Dotnet, Arguments = ["restore", project, "-nologo"], WorkingDirectory = Path.GetDirectoryName(project), Environment = CSharpProjects.Settings.ToDictionary(set => set.Key, set => (string?)set.Value) }, Token);
        Assert.True(run.Succeeded, run.StandardOutput + run.StandardError);
    }

    /// <summary>What asks of the projects: through the program at <paramref name="through"/>, or by starts of the build tool alone.</summary>
    private CSharpProjects Asker(string? through)
    {
        var asker = new CSharpProjects(_machine, CSharpTrees.Files, TestHost.System);

        if (through is not null)
        {
            asker.AskThrough(through, new CSharpCompilers(_unwatched, CSharpTrees.Files, TestHost.System).SdkFolderAsync);
        }

        return asker;
    }

    private readonly IProcessRunner _unwatched = new HarnessFactory().ProcessRunner;

    private async Task<(IReadOnlyList<CSharpProjectRead> Read, IReadOnlyList<string> Said)> AskedAsync(CSharpProjects asker, IReadOnlyList<string> projects, Action? between = null)
    {
        var bind = CodeGraphBind.Begin();
        var read = new List<CSharpProjectRead>();

        foreach (var project in projects)
        {
            read.Add(await asker.AskAsync(project, CSharpProjectsTests.Intermediate(project), root: _temp.Path, cancellationToken: Token));
            between?.Invoke();
        }

        return (read, await bind.EndAsync());
    }

    /// <summary>The newest SDK of <paramref name="release"/> this machine lists; the row is skipped, naming it, where it lists none.</summary>
    private async Task<string> NewestAsync(int release)
    {
        var listed = await _unwatched.RunAsync(new ProcessRequest { FileName = CSharpProjects.Dotnet, Arguments = ["--list-sdks"] }, Token);
        var newest = listed.StandardOutput.Split('\n').Select(line => line.Split(' ')[0]).Where(version => Version.TryParse(version, out var read) && read.Major == release).MaxBy(Version.Parse);
        Assert.SkipWhen(newest is null, $"This machine lists no SDK of .NET {release}.");
        return newest!;
    }

    /// <summary>The machine's own programs, what was started of them kept.</summary>
    private sealed class Started(IProcessRunner inner) : IProcessRunner
    {
        private readonly Dictionary<string, (TaskCompletionSource Met, TaskCompletionSource Go)> _holds = new(StringComparer.Ordinal);

        public List<ProcessRequest> Requests { get; } = [];

        /// <summary>What a stop of the program could not end; null where it ends all.</summary>
        public string? Unended { get; set; }

        /// <summary>A variable each start finds set, the language's others not; as the machine has them where none is.</summary>
        public (string Name, string Value)? Sets { get; set; }

        /// <summary>What running the program raises; null where nothing does.</summary>
        public Exception? Breaks { get; set; }

        /// <summary>Has the first start of the build tool in <paramref name="folder"/> wait until it is let go on, said once it does.</summary>
        public (TaskCompletionSource Met, TaskCompletionSource Go) HoldIn(string folder)
            => _holds[folder] = (new(TaskCreationOptions.RunContinuationsAsynchronously), new(TaskCreationOptions.RunContinuationsAsynchronously));

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            (TaskCompletionSource Met, TaskCompletionSource Go)? hold = null;

            if (Sets is { } set)
            {
                request = request with { Environment = new Dictionary<string, string?>(request.Environment) { ["DOTNET_CLI_UI_LANGUAGE"] = null, ["VSLANG"] = null, ["PreferredUILang"] = null, [set.Name] = set.Value } };
            }

            // Two trees are bound at once in a row.
            lock (Requests)
            {
                Requests.Add(request);

                if (request.Arguments[0] == "msbuild" && _holds.Remove(request.WorkingDirectory ?? string.Empty, out var held))
                {
                    hold = held;
                }
            }

            if (hold is { } waits)
            {
                waits.Met.SetResult();
                await waits.Go.Task.WaitAsync(cancellationToken);
            }

            if (Breaks is not null && request.Arguments.Contains(CSharpBuildTool.Program))
            {
                throw Breaks;
            }

            try
            {
                return await inner.RunAsync(request, cancellationToken);
            }
            catch (ProcessStoppedException) when (Unended is not null && request.Arguments.Contains(CSharpBuildTool.Program))
            {
                throw new ProcessStoppedException(Unended, cancellationToken);
            }
        }

        public ProgramLocation Locate(string command) => inner.Locate(command);

        public ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }
}
