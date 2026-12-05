using System.Globalization;
using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// A test that runs a built program as a process, which no edge of code reaches: a change that reaches where the program
/// begins reaches the code that reads the key its test project gives a path to it under, and the tests that call that
/// code, and no other; where no key is given, or none that linked code names, that project's tests are in doubt.
/// </summary>
public sealed class CodebaseAffectedProgramTests
{
    private const string Service = "src/App/Service.cs";
    private const string Runner = "tests/App.Tests/App.Tests.csproj";

    /// <summary>The program, what it calls, and two tests of the project that runs it: one calls the code that finds it, one does not.</summary>
    private static readonly (string Path, string Text)[] Program =
    [
        ("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>\n"),
        ("src/App/Program.cs", "public static class Program { public static void Main() { Service.Run(); } }\n"),
        (Service, "public static class Service { public static void Run() { } }\n"),
        ("tests/App.Tests/RunsTests.cs", "public class RunsTests { [Fact] public void Runs() { Runner.Locate(); } }\n"),
        ("tests/App.Tests/OtherTests.cs", "public class OtherTests { [Fact] public void Other() { } }\n"),
    ];

    private static readonly GraphAffecting Run = new(Service) { Id = "csharp:Service.Run()" };

    /// <summary>
    /// Where the test project gives the program's path under a key of its assembly's metadata, a change that reaches
    /// where the program begins reaches the code that names the key, and the test that calls it - not the other test of the
    /// project - with no doubt, by a path that says how.
    /// </summary>
    [Fact]
    public void AProgramItsTestsFindByAKey_ReachesTheTestsThatCallWhatNamesIt_AndNoOther()
    {
        var affected = AffectedTree.Of([.. Program, (Runner, Keyed("AppPath")), Reading("AppPath")]).Affected(Run);
        var test = Assert.Single(affected.Tests);

        Assert.Equal("csharp:RunsTests.Runs()", test.Id);
        Assert.Equal(["csharp:Program.Main()"], affected.Programs);
        Assert.Empty(affected.Doubts);
        Assert.Empty(affected.DoubtTests);
        Assert.Equal(
            [
                "Service.Run changed",
                "Program.Main calls Service.Run",
                "AppPath is given where the program Program.Main begins is built",
                "Runner.Locate uses AppPath",
                "RunsTests.Runs tests Runner.Locate",
            ],
            AffectedTree.Said(affected.PathOf(test)));
    }

    /// <summary>
    /// Where the test project builds the program to run it and gives no key a path to it is found by, which of its tests
    /// run the program is not known: every one of that project is a doubt's, said with why, and none is reached.
    /// </summary>
    [Fact]
    public void AProgramItsTestsFindByNoKey_IsADoubtOfThatProjectsTests()
    {
        var affected = AffectedTree.Of([.. Program, (Runner, Unkeyed), Reading("AppPath")]).Affected(Run);

        Assert.Empty(affected.Tests);
        Assert.Equal(
            [$"program {Runner}: it builds what src/App/App.csproj builds to run it, and gives no key of its own a path to that is found by, so which of its tests run it is not known; msbuild:{Runner}"],
            Doubts(affected));
        Assert.Equal(["csharp:OtherTests.Other()", "csharp:RunsTests.Runs()"], AffectedTree.Named(affected.DoubtTests));
        Assert.Empty(affected.Unbounded);
    }

    /// <summary>A key no linked code names finds nothing the graph sees: the project's tests are a doubt's, which names the key.</summary>
    [Fact]
    public void AProgramItsTestsFindByAKeyNoCodeNames_IsADoubtNamingTheKey()
    {
        var affected = AffectedTree.Of([.. Program, (Runner, Keyed("AppPath")), Reading("OtherPath")]).Affected(Run);

        Assert.Empty(affected.Tests);
        Assert.Equal(
            [$"program {Runner}: it builds what src/App/App.csproj builds to run it, and nothing the graph links names AppPath, a key it gives a path to that under, so which of its tests run it is not known; msbuild:{Runner}"],
            Doubts(affected));
        Assert.Equal(["csharp:OtherTests.Other()", "csharp:RunsTests.Runs()"], AffectedTree.Named(affected.DoubtTests));
    }

    /// <summary>
    /// Each key a project gives the program's path under is a way to it of its own: code that names one says nothing of
    /// another a test may read by a name its code makes, so each key no linked code names is a doubt of its own, naming it -
    /// beside the tests the named key reaches.
    /// </summary>
    [Fact]
    public void AProgramGivenUnderTwoKeys_OfWhichCodeNamesOne_IsADoubtNamingTheOther()
    {
        var affected = AffectedTree.Of([.. Program, (Runner, Keyed("AppPath", "AppDir")), Reading("AppPath")]).Affected(Run);

        Assert.Equal(["csharp:RunsTests.Runs()"], AffectedTree.Named(affected.Tests));
        Assert.Equal(
            [$"program {Runner}: it builds what src/App/App.csproj builds to run it, and nothing the graph links names AppDir, a key it gives a path to that under, so which of its tests run it is not known; msbuild:{Runner}"],
            Doubts(affected));
    }

    /// <summary>
    /// An MSBuild task that names no target builds what the program's project builds by default, as MSBuild takes it: an
    /// SDK's targets build it, and so do default targets of the project's own that build, so the key it gives the path under
    /// reaches as one of GetTargetPath does; default targets of the project's own that give no path, and ones its file
    /// cannot tell, leave the project's tests in doubt, saying why -
    /// never nothing. The key is still a way to what the task built, so the test that calls the code naming it is reached,
    /// and the doubt adds the project's other tests.
    /// </summary>
    [Fact]
    public void ATaskThatNamesNoTarget_BuildsWhatTheProgramsProjectBuildsByDefault_AndWhereThatCannotBeToldIsADoubt()
    {
        static CodebaseAffected Of(string program)
            => AffectedTree.Of([("src/App/App.csproj", program), .. Program.Skip(1), (Runner, Keyed(targets: null, reference: false, "AppPath")), Reading("AppPath")]).Affected(Run);

        var sdk = Of(Program[0].Text);
        var built = Of("<Project Sdk=\"Microsoft.NET.Sdk\" DefaultTargets=\"Restore;Build\"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>\n");
        var pack = Of("<Project Sdk=\"Microsoft.NET.Sdk\" DefaultTargets=\"Pack\"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>\n");
        var imported = Of("<Project><Import Project=\"../build.targets\" /><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>\n");

        Assert.Equal(["csharp:RunsTests.Runs()"], AffectedTree.Named(sdk.Tests));
        Assert.Empty(sdk.Doubts);
        Assert.Equal(["csharp:RunsTests.Runs()"], AffectedTree.Named(built.Tests));
        Assert.Empty(built.Doubts);
        Assert.Equal(
            [$"program {Runner}: it builds what src/App/App.csproj builds to run it, and its task names no target, and the program's project builds Pack by default, which gives no path of what it builds, so which of its tests run it is not known; msbuild:{Runner}"],
            Doubts(pack));
        Assert.Equal(
            [$"program {Runner}: it builds what src/App/App.csproj builds to run it, and its task names no target, and what the program's project builds by default is not to be told from its file, so which of its tests run it is not known; msbuild:{Runner}"],
            Doubts(imported));
        Assert.Equal(["csharp:RunsTests.Runs()"], AffectedTree.Named(imported.Tests));
        Assert.Equal(["csharp:OtherTests.Other()"], AffectedTree.Named(imported.DoubtTests));
    }

    /// <summary>
    /// A project that builds the program to run it and holds no test - nor does any project built on it - has nothing to run
    /// the program with: its doubt adds nothing and is passed over, so no leg runs whole for it.
    /// </summary>
    [Fact]
    public void AProgramAProjectOfNoTestsBuildsToRun_IsNoDoubt()
    {
        var affected = AffectedTree.Of([.. Program.Take(3), (Runner, Unkeyed)]).Affected(Run);

        Assert.Empty(affected.Doubts);
        Assert.Empty(affected.Unbounded);
        Assert.Equal(["csharp:Program.Main()"], affected.Programs);
    }

    /// <summary>A change that reaches no program reaches nothing of a project that runs one, by any key.</summary>
    [Fact]
    public void AChangeThatReachesNoProgram_ReachesNothingOfTheProjectsThatRunOne()
    {
        var tree = AffectedTree.Of([.. Program, (Runner, Unkeyed), Reading("AppPath"), ("src/App/Alone.cs", "public static class Alone { public static void Be() { } }\n")]);
        var affected = tree.Affected(new GraphAffecting("src/App/Alone.cs") { Id = "csharp:Alone.Be()" });

        Assert.Empty(affected.Tests);
        Assert.Empty(affected.Doubts);
        Assert.Empty(affected.Programs);
    }

    /// <summary>
    /// A program many projects run, each by a key of its own that code of its own names, is reached to each of their tests
    /// that calls that code: the work is linear in the projects - each counted (<see cref="LinearWork.Holds"/>), never a
    /// clock.
    /// </summary>
    [Fact]
    public void AProgramManyProjectsRun_IsFollowedToEach_InWorkLinearInThem()
    {
        static CodebaseAffected Walked(int projects)
        {
            var files = new List<(string Path, string Text)>(Program.Take(3));

            for (var at = 0; at < projects; at++)
            {
                var name = string.Create(CultureInfo.InvariantCulture, $"R{at}");

                files.Add(($"tests/{name}/{name}.csproj", Keyed($"{name}Path")));
                files.Add(($"tests/{name}/{name}Runner.cs", $"public static class {name}Runner {{ public static string Locate() => \"{name}Path\"; }}\n"));
                files.Add(($"tests/{name}/{name}Tests.cs", $"public class {name}Tests {{ [Fact] public void Runs() {{ {name}Runner.Locate(); }} }}\n"));
            }

            return AffectedTree.Of([.. files]).Affected(Run);
        }

        LinearWork.Holds(projects => () => Walked(projects), 40, "a program many projects run, each by a key of its own");

        const int Projects = 300;
        var affected = Walked(Projects);

        Assert.Equal(Projects, affected.Tests.Count);
        Assert.Empty(affected.Doubts);
    }

    /// <summary>
    /// An extract that says its project runs a program under a key it declares no key of, in no scope, is not sound: the
    /// key code finds the program by is a key of the project's own.
    /// </summary>
    [Fact]
    public void AProgramGivenUnderAKeyTheFileDeclaresNot_IsRefused()
    {
        var project = new ExtractNode("msbuild:a.csproj", CodeNodeKinds.Project, "a.csproj", "a.csproj", 1, 2, "<Project>");
        var extract = new FileExtract([project]) { Runs = [new ExtractRun("../b/b.csproj", 2) { Key = "BPath" }] };

        Assert.Equal(
            "the program its project runs on line 2 is given under the key 'BPath', which is none of the keys it declares outside a scope",
            extract.Problem("msbuild", 2));
        Assert.Equal("it lists no program its project runs: where there is none, the list is absent", (extract with { Runs = [] }).Problem("msbuild", 2));
        Assert.Equal("the program its project runs on line 2: '../b/./b.csproj' is no cleaned path of a file", (extract with { Runs = [new ExtractRun("../b/./b.csproj", 2)] }).Problem("msbuild", 2));
        Assert.Null((extract with { Runs = [new ExtractRun("../b/b.csproj", 2)] }).Problem("msbuild", 2));
    }

    /// <summary>A test project that builds the program to run it, and gives the path of what it builds under each of <paramref name="keys"/>.</summary>
    private static string Keyed(params string[] keys) => Keyed("GetTargetPath", reference: true, keys);

    /// <summary>
    /// A test project whose MSBuild task builds the program for <paramref name="targets"/> - none named where null - with a
    /// reference that takes no assembly of it where <paramref name="reference"/> says, and gives the path of what it builds
    /// under each of <paramref name="keys"/>.
    /// </summary>
    private static string Keyed(string? targets, bool reference, params string[] keys) => $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <ItemGroup>
            {(reference ? "<ProjectReference Include=\"../../src/App/App.csproj\" ReferenceOutputAssembly=\"false\" />" : string.Empty)}
          </ItemGroup>
          <Target Name="EmbedAppPath" BeforeTargets="GetAssemblyAttributes">
            <MSBuild Projects="../../src/App/App.csproj"{(targets is null ? string.Empty : $" Targets=\"{targets}\"")}>
              <Output TaskParameter="TargetOutputs" ItemName="_App" />
            </MSBuild>
            <ItemGroup>
              {string.Concat(keys.Select(key => $"<AssemblyAttribute Include=\"System.Reflection.AssemblyMetadataAttribute\"><_Parameter1>{key}</_Parameter1><_Parameter2>@(_App->'%(FullPath)')</_Parameter2></AssemblyAttribute>"))}
            </ItemGroup>
          </Target>
        </Project>

        """;

    /// <summary>A test project that builds the program to run it, and gives no key a path to it is found by.</summary>
    private const string Unkeyed = "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../../src/App/App.csproj\" ReferenceOutputAssembly=\"false\" /></ItemGroup></Project>\n";

    /// <summary>The code of the test project that finds the program by <paramref name="key"/>.</summary>
    private static (string Path, string Text) Reading(string key)
        => ("tests/App.Tests/Runner.cs", $"public static class Runner {{ public static string Locate() => Read(\"{key}\"); private static string Read(string key) => key; }}\n");

    private static IReadOnlyList<string> Doubts(CodebaseAffected affected)
        => [.. affected.Doubts.Select(doubt => $"{doubt.Kind} {doubt.Id ?? doubt.Path}: {doubt.Why}{string.Concat(doubt.Projects.Select(project => $"; {project}"))}")];
}
