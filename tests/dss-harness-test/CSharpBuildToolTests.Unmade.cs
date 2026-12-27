using System.Text;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Processes;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>What a project's build makes for its compile before it: the class of a resource, made at a sync too, and what a repository has its build run, which is said and never run.</summary>
public sealed partial class CSharpBuildToolTests
{
    private const string Resource = "<root><resheader name=\"resmimetype\"><value>text/microsoft-resx</value></resheader><resheader name=\"version\"><value>2.0</value></resheader>"
        + "<resheader name=\"reader\"><value>System.Resources.ResXResourceReader, System.Windows.Forms</value></resheader><resheader name=\"writer\"><value>System.Resources.ResXResourceWriter, System.Windows.Forms</value></resheader>"
        + "<data name=\"{0}\"><value>Hello</value></data></root>\n";

    /// <summary>
    /// The class a build makes of a resource is made at a sync, in the graph's folder, by the program and by a start alike: the code that names it is bound, and once the resource names another thing, the class is another, though its file is dated before the class made of what it was.
    /// Nothing is written in the tree. Red where <c>Compile</c> alone is asked, which makes none.
    /// </summary>
    [Fact]
    public async Task TheClassABuildMakesOfAResource_IsMadeAtASync_AndAgainOnceTheResourceMoves()
    {
        Resources("$(IntermediateOutputPath)Words.cs", "Hello");
        await RestoreAsync(_temp.Combine("App", "App.csproj"));
        string[] projects = [_temp.Combine("App", "App.csproj")];

        var (alone, _) = await AskedAsync(Asker(through: null), projects);
        var (through, anew) = await AskedAsync(Asker(CSharpBuildTool.Program), projects);

        Assert.Empty(anew);
        Assert.Empty(alone[0].Builds[0].Unmade);
        Assert.Contains(alone[0].Builds[0].Arguments, argument => argument.EndsWith("Words.cs", StringComparison.Ordinal));
        Alike(alone, through);

        var first = await BoundAsync();
        Assert.Empty(first.Files["App/App.cs"].Extract.Dynamic);

        Resources("$(IntermediateOutputPath)Words.cs", "Goodbye");
        File.SetLastWriteTimeUtc(_temp.Combine("App", "Words.resx"), DateTime.UnixEpoch.AddYears(40));
        var second = await BoundAsync();

        Assert.Empty(second.Files["App/App.cs"].Extract.Dynamic);
        Assert.Empty(Directory.EnumerateFiles(_temp.Combine("App"), "Words.cs", SearchOption.AllDirectories));
    }

    /// <summary>
    /// A class of a resource that is written into the tree is never made at a sync, and is said - but for one that is there and compiled already, as one kept in the tree is. Red where the sync writes it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheClassOfAResourceWrittenIntoTheTree_IsNeverMade_AndSaidWhereNoSourceIsIt(bool kept)
    {
        Resources("Words.cs", "Hello");
        var file = _temp.Combine("App", "Words.cs");

        if (kept)
        {
            File.WriteAllText(file, "// kept\n");
        }

        await RestoreAsync(_temp.Combine("App", "App.csproj"));

        var (read, _) = await AskedAsync(Asker(CSharpBuildTool.Program), [_temp.Combine("App", "App.csproj")]);

        Assert.Equal(kept ? [] : ["the class of 'Words.resx', for its build writes one of a resource's outside its intermediate folder, where a sync writes nothing"], read[0].Builds[0].Unmade);
        Assert.Equal(kept ? "// kept\n" : null, File.Exists(file) ? File.ReadAllText(file) : null);
    }

    /// <summary>
    /// Where the build writes the class of one resource into the tree, one kept there, none is made at a sync, the class of another the build writes in its intermediate folder said: one task makes them all. The kept one is
    /// older than its resource, so a build would write it anew. Red where the kept one, being a source already, counts as none written there.
    /// </summary>
    [Fact]
    public async Task AClassKeptInTheTree_IsNeverWrittenBySomeOther()
    {
        const string Made = "StronglyTypedLanguage='CSharp' StronglyTypedNamespace='Said'";
        Write(null, Framework, near: false, app: $"<ItemGroup><EmbeddedResource Update='Words.resx' {Made} StronglyTypedClassName='Words' StronglyTypedFileName='$(IntermediateOutputPath)Words.cs' /><EmbeddedResource Update='Kept.resx' {Made} StronglyTypedClassName='Kept' StronglyTypedFileName='Kept.cs' /></ItemGroup>");
        _ = CSharpTrees.Write(_temp, [.. new[] { "Words", "Kept" }.Select(name => ($"App/{name}.resx", string.Format(System.Globalization.CultureInfo.InvariantCulture, Resource, name)))]);
        var file = _temp.Combine("App", "Kept.cs");
        File.WriteAllText(file, "// kept\n");
        File.SetLastWriteTimeUtc(file, DateTime.UnixEpoch.AddYears(40));
        await RestoreAsync(_temp.Combine("App", "App.csproj"));

        var (read, _) = await AskedAsync(Asker(CSharpBuildTool.Program), [_temp.Combine("App", "App.csproj")]);

        Assert.Equal(["the class of 'Words.resx', for its build writes one of a resource's outside its intermediate folder, where a sync writes nothing"], read[0].Builds[0].Unmade);
        Assert.Equal("// kept\n", File.ReadAllText(file));
    }

    /// <summary>
    /// Where making the class of a resource would run a target of the repository's - one hung on what names the resources, or one that depends on - none is made and the target is not run: the class is said with it, once, and what
    /// it adds as any a sync does not run. Red where the targets that make a class are asked with whatever hangs on them.
    /// </summary>
    [Theory]
    [InlineData("BeforeTargets='PrepareResourceNames'", "")]
    [InlineData("AfterTargets='CreateManifestResourceNames'", "")]
    [InlineData("", "<PropertyGroup><PrepareResourceNamesDependsOn>$(PrepareResourceNamesDependsOn);Gen</PrepareResourceNamesDependsOn></PropertyGroup>")]
    public async Task AClassWhoseMakingRunsATargetOfTheRepositorys_IsNotMade_AndTheTargetNotRun(string hangs, string sets)
    {
        Resources("$(IntermediateOutputPath)Words.cs", "Hello");

        // After the SDK's own, which would write what it says over it.
        File.WriteAllText(_temp.Combine("Directory.Build.targets"), $"<Project>{sets}<Target Name='Gen' {hangs}><WriteLinesToFile File='$(MSBuildProjectDirectory)/ran.txt' Lines='ran' /><ItemGroup><Compile Include='$(IntermediateOutputPath)Gen.cs' /></ItemGroup></Target></Project>\n");
        await RestoreAsync(_temp.Combine("App", "App.csproj"));

        var (read, _) = await AskedAsync(Asker(CSharpBuildTool.Program), [_temp.Combine("App", "App.csproj")]);

        var file = _temp.Combine("Directory.Build.targets");
        Assert.Equal(
            [$"what the target 'Gen' of '{file}' adds, which its build runs before it compiles and a sync does not", $"the class of 'Words.resx', for making it runs the target 'Gen' of '{file}' too, which a sync does not"],
            read[0].Builds[0].Unmade);
        Assert.False(File.Exists(_temp.Combine("App", "ran.txt")));
    }

    /// <summary>
    /// A resource given its class by a target the compile runs is one whose making is asked of too: by its metadata's name in the target or in what a task adds, and where nothing the project's files write says so, no class is
    /// made, and that is said. Red where only what stands outside a target is looked at: the target hung on what names the resources would run.
    /// </summary>
    [Theory]
    [InlineData("<ItemGroup><EmbeddedResource StronglyTypedLanguage='CSharp' {0} /></ItemGroup>", true)]
    [InlineData("<ItemGroup><EmbeddedResource {0}><StronglyTypedLanguage>CSharp</StronglyTypedLanguage></EmbeddedResource></ItemGroup>", true)]
    [InlineData("<ItemGroup><EmbeddedResource Remove='Words.resx' /></ItemGroup><CreateItem Include='Words.resx' AdditionalMetadata='StronglyTypedLanguage=CSharp;StronglyTypedClassName=Words;StronglyTypedFileName=$(IntermediateOutputPath)Words.cs'><Output TaskParameter='Include' ItemName='EmbeddedResource' /></CreateItem>", true)]
    [InlineData("<PropertyGroup><Half>StronglyTyped</Half></PropertyGroup><ItemGroup><EmbeddedResource Remove='Words.resx' /></ItemGroup><CreateItem Include='Words.resx' AdditionalMetadata='$(Half)Language=CSharp;StronglyTypedClassName=Words;StronglyTypedFileName=$(IntermediateOutputPath)Words.cs'><Output TaskParameter='Include' ItemName='EmbeddedResource' /></CreateItem>", false)]
    public async Task AClassATargetGivesAResource_IsNotMadeWhereATargetHangsOnItsMaking(string gives, bool told)
    {
        Write(null, Framework, near: false);
        _ = CSharpTrees.Write(_temp, ("App/Words.resx", string.Format(System.Globalization.CultureInfo.InvariantCulture, Resource, "Hello")));
        gives = gives.Replace("{0}", "StronglyTypedClassName='Words' StronglyTypedNamespace='Said' StronglyTypedFileName='$(IntermediateOutputPath)Words.cs'", StringComparison.Ordinal);
        File.WriteAllText(_temp.Combine("Directory.Build.targets"), $"<Project><Target Name='Gives' BeforeTargets='CoreCompile;PrepareResourceNames'>{gives}</Target><Target Name='Gen' BeforeTargets='PrepareResourceNames'><WriteLinesToFile File='$(MSBuildProjectDirectory)/ran.txt' Lines='ran' /></Target></Project>\n");
        await RestoreAsync(_temp.Combine("App", "App.csproj"));

        var (read, _) = await AskedAsync(Asker(CSharpBuildTool.Program), [_temp.Combine("App", "App.csproj")]);

        Assert.Equal(
            [told ? $"the class of 'Words.resx', for making it runs the target 'Gen' of '{_temp.Combine("Directory.Build.targets")}' too, which a sync does not" : "the class of 'Words.resx', which no file of the project's says it has made, so what making it runs is not known"],
            read[0].Builds[0].Unmade);
        Assert.False(File.Exists(_temp.Combine("App", "ran.txt")));
    }

    /// <summary>
    /// A framework whose build tool answers neither with the classes of its resources nor, asked again, without them is said with why, as one that never answered. Red where the second answer is taken for one.
    /// </summary>
    [Fact]
    public async Task ABuildToolThatEndsAsAClassIsMade_LeavesTheFrameworkSaidWithWhy()
    {
        Resources("$(IntermediateOutputPath)Words.cs", "Hello");
        await RestoreAsync(_temp.Combine("App", "App.csproj"));
        var asked = false;
        var ending = Substitute.For<IProcessRunner>();
        ending.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            asked |= call.Arg<ProcessRequest>().Arguments.Any(argument => argument.StartsWith("-t:PrepareResourceNames", StringComparison.Ordinal));
            return asked ? new ProcessResult(1, "error MSB0001: It is gone.", string.Empty, TimeSpan.Zero, false) : await _machine.RunAsync(call.Arg<ProcessRequest>(), call.Arg<CancellationToken>());
        });

        var (read, _) = await AskedAsync(new CSharpProjects(ending, CSharpTrees.Files, TestHost.System), [_temp.Combine("App", "App.csproj")]);

        Assert.True(asked);
        Assert.Contains("It is gone.", read[0].Why ?? read[0].Builds[0].Why, StringComparison.Ordinal);
    }

    /// <summary>A resource its build tool makes no class of, unreadable, leaves the project read without it, and is said with the build tool's own words.</summary>
    [Fact]
    public async Task AResourceNoClassIsMadeOf_IsSaid_AndTheProjectReadWithoutIt()
    {
        Resources("$(IntermediateOutputPath)Words.cs", "Hello");
        await RestoreAsync(_temp.Combine("App", "App.csproj"));
        File.WriteAllText(_temp.Combine("App", "Words.resx"), "<root>");

        var (read, _) = await AskedAsync(Asker(CSharpBuildTool.Program), [_temp.Combine("App", "App.csproj")]);

        Assert.StartsWith("the class of 'Words.resx', which its build tool did not make: ", Assert.Single(read[0].Builds[0].Unmade), StringComparison.Ordinal);
        Assert.All(read[0].Builds[0].Arguments.Where(argument => argument.EndsWith(".cs", StringComparison.Ordinal)), source => Assert.True(File.Exists(Path.GetFullPath(source, _temp.Combine("App"))), source));
    }

    /// <summary>
    /// What a repository has its build run before it compiles is run by no sync, and a target of its that adds a source there is named with its file and its condition, where the files of its project are bound in part;
    /// one the compile itself runs, one that runs after it and one no build runs are not named. Red where such a source is missing without a word.
    /// </summary>
    [Fact]
    public async Task ATargetThatAddsASourceBeforeTheCompile_IsNamedAndNeverRun()
    {
        const string Adds = "<WriteLinesToFile File='$(MSBuildProjectDirectory)/ran.txt' Lines='$(MSBuildProjectName)' /><ItemGroup><Compile Include='$(IntermediateOutputPath)Made.cs' /></ItemGroup>";
        Write(
            null,
            Framework,
            near: false,
            app: "<PropertyGroup><PreBuildEvent>echo ran&gt;$(MSBuildProjectDirectory)/ran.txt</PreBuildEvent></PropertyGroup><Import Project='../start.props' />"
                + $"<Target Name='Late' AfterTargets='Build'>{Adds}</Target><Target Name='Alone'>{Adds}</Target>"
                + "<Target Name='Within' BeforeTargets='CoreCompile'><ItemGroup><Compile Include='App.cs' KeepDuplicates='false' /></ItemGroup></Target>",
            start: $"<Project><Target Name='Before' BeforeTargets='PrepareResources'>{Adds}</Target></Project>\n");

        // After the SDK's own, which would write what it says over it.
        File.WriteAllText(_temp.Combine("Directory.Build.targets"), $"<Project><PropertyGroup><BuildDependsOn>Early;$(BuildDependsOn)</BuildDependsOn></PropertyGroup><Target Name='Early' Condition=\"'$(Never)' == ''\">{Adds}</Target></Project>\n");
        var bound = await BoundAsync();

        var mark = Assert.Single(bound.Files["App/App.cs"].Extract.Dynamic, one => one.Why.Contains("does not make", StringComparison.Ordinal));
        Assert.Contains("'Early'", mark.Why, StringComparison.Ordinal);
        Assert.Contains("Directory.Build.targets' adds, where '$(Never)' == ''", mark.Why, StringComparison.Ordinal);
        Assert.Contains("'Before'", mark.Why, StringComparison.Ordinal);
        Assert.Contains("start.props' adds, which its build runs before it compiles", mark.Why, StringComparison.Ordinal);
        Assert.DoesNotContain("'Late'", mark.Why, StringComparison.Ordinal);
        Assert.DoesNotContain("'Alone'", mark.Why, StringComparison.Ordinal);
        Assert.DoesNotContain("'Within'", mark.Why, StringComparison.Ordinal);
        Assert.False(File.Exists(_temp.Combine("App", "ran.txt")));
    }

    /// <summary>
    /// The targets run in MSBuild's order - those one depends on, those that come before it, itself, those that come after - each once, the last written of a name the one that runs: one that adds a source is told by
    /// whether it runs before what compiles in a build and does not in a compile alone, however it is named there.
    /// </summary>
    [Theory]
    [InlineData("<Target Name='X' BeforeTargets='Prepare' />", true)]
    [InlineData("<Target Name='X' AfterTargets='prepare' />", true)]
    [InlineData("<Target Name='X' BeforeTargets='CoreCompile' />", false)]
    [InlineData("<Target Name='X' AfterTargets='CoreCompile' />", false)]
    [InlineData("<Target Name='X' AfterTargets='Compile' />", false)]
    [InlineData("<Target Name='X' BeforeTargets='$(Where)' />", true)]
    [InlineData("<Target Name='X' BeforeTargets='Prepare;Compile' />", true)]
    [InlineData("<Target Name='Y' BeforeTargets='Prepare' DependsOnTargets='X' /><Target Name='X' />", true)]
    [InlineData("<Target Name='X' DependsOnTargets='Prepare' BeforeTargets='Prepare' />", true)]
    [InlineData("<Target Name='X' />", false)]
    public void ATargetThatAddsASource_IsToldByWhereItRuns(string targets, bool told)
    {
        targets = targets.Replace("<Target Name='X' />", "<Target Name='X'></Target>", StringComparison.Ordinal);
        var at = targets.IndexOf("<Target Name='X'", StringComparison.Ordinal);
        var end = targets.IndexOf('>', at);
        targets = targets[..end].TrimEnd('/', ' ') + "><ItemGroup><Compile Include='made.cs' /></ItemGroup></Target>" + targets[(end + 1)..].Replace("</Target>", string.Empty, StringComparison.Ordinal);
        var project = "<Project>\n<!--\n====\nC:\\t\\App.csproj\n====\n-->\n<Target Name='Prepare' DependsOnTargets='Gone' /><Target Name='Build' DependsOnTargets='Prepare;Compile' /><Target Name='Compile' DependsOnTargets='CoreCompile' /><Target Name='CoreCompile' />" + targets + "</Project>";

        using var text = new MemoryStream(Encoding.UTF8.GetBytes(project));
        var unrun = CSharpProjects.Preprocessed(text).Targets.Unrun(_ => false, name => name == "Where" ? "Nothing; Prepare" : string.Empty);

        Assert.Equal(told ? ["X"] : [], unrun.Select(target => target.Name));
    }

    /// <summary>App alone, whose build makes the class Words of its resource, naming one thing, at <paramref name="made"/>, and whose code names that thing.</summary>
    private void Resources(string made, string name)
    {
        Write(null, Framework, near: false, app: $"<ItemGroup><EmbeddedResource Update='Words.resx' StronglyTypedLanguage='CSharp' StronglyTypedClassName='Words' StronglyTypedNamespace='Said' StronglyTypedFileName='{made}' /></ItemGroup>");
        _ = CSharpTrees.Write(_temp, ("App/Words.resx", string.Format(System.Globalization.CultureInfo.InvariantCulture, Resource, name)), ("App/App.cs", $"public class App : Lib {{ public string? Says() => Said.Words.{name}; }}\n"));
    }
}
