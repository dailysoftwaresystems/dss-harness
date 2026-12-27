using System.Reflection;
using DssHarness.Core.Codebase;
using DssHarness.Core.Testing.Affected;
using static DssHarness.Tests.CSharpShapes;

namespace DssHarness.Tests;

/// <summary>
/// The ways a repository lays its C# projects out, as the machine's own .NET SDK reads them, never as the double does (<see cref="MsbuildDouble"/>), which answers by its own rule: each shape in one
/// solution, a class of its own, whose one member changed chooses the one test that calls it. The solutions are in classes of their own, so they are read side by side.
/// </summary>
public sealed class CSharpShapesTests
{
    /// <summary>
    /// Each file is bound, none in part or in error, and a change of what each shape holds chooses its test and none beside it: properties, a source and packages' versions said at two levels
    /// (<c>Directory.Build.props</c>, <c>Directory.Build.targets</c>, <c>Directory.Packages.props</c>); a solution that leaves the tests out; a file linked, one of a shared project, one of a folder beside
    /// the project's, where the project lists its files itself; what a project lets another see of its own, by an item; intermediate files kept elsewhere; a designer's class of a resource, and what the JSON
    /// and interop generators write; and usings no file of a test says.
    /// </summary>
    [Fact]
    public async Task EachWayAProjectTakesItsCodeIn_IsBoundByTheMachinesSdk_AndChoosesItsOwnTest()
        => await EachIsBoundAsync(
            [
                ("Directory.Build.props", $"<Project><PropertyGroup><TargetFramework>{Framework}</TargetFramework><DefineConstants>$(DefineConstants);OUTER</DefineConstants></PropertyGroup></Project>\n"),
                ("Directory.Build.targets", "<Project><ItemGroup Condition=\"'$(MSBuildProjectName)' == 'Lib'\"><Compile Include=\"$(MSBuildThisFileDirectory)common/Common.cs\" /></ItemGroup></Project>\n"),
                ("Directory.Packages.props", "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>\n"),
                ("Shop.slnx", "<Solution><Project Path=\"src/Lib/Lib.csproj\" /></Solution>\n"),
                ("common/Common.cs", Priced("Common")),
                ("shared/Linked.cs", Priced("Linked")),
                ("outside/deep/Outside.cs", Priced("Outside")),
                ("parts/Parts.shproj", "<Project ToolsVersion=\"14.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\"><Import Project=\"Parts.projitems\" Label=\"Shared\" /></Project>\n"),
                ("parts/Parts.projitems", "<Project xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\"><ItemGroup><Compile Include=\"$(MSBuildThisFileDirectory)Shared.cs\" /></ItemGroup></Project>\n"),
                ("parts/Shared.cs", Priced("Shared")),

                ("src/Directory.Build.props", """
                    <Project>
                      <Import Project="$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))" />
                      <PropertyGroup>
                        <DefineConstants>$(DefineConstants);INNER</DefineConstants>
                        <BaseIntermediateOutputPath>$(MSBuildThisFileDirectory)../made/$(MSBuildProjectName)/</BaseIntermediateOutputPath>
                      </PropertyGroup>
                    </Project>
                    """),
                ("src/Directory.Packages.props", $"<Project><Import Project=\"../Directory.Packages.props\" /><ItemGroup><PackageVersion Include=\"xunit.v3\" Version=\"{XunitRelease}\" /></ItemGroup></Project>\n"),

                ("src/Lib/Lib.csproj", """
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup>
                        <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
                        <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
                      </PropertyGroup>
                      <ItemGroup>
                        <Compile Include="*.cs" />
                        <Compile Include="../../shared/Linked.cs" Link="In/Linked.cs" />
                        <Compile Include="../../outside/**/*.cs" />
                        <Compile Update="Words.Designer.cs" DesignTime="True" AutoGen="True" DependentUpon="Words.resx" />
                        <EmbeddedResource Update="Words.resx" Generator="ResXFileCodeGenerator" LastGenOutput="Words.Designer.cs" />
                        <InternalsVisibleTo Include="Shop.Tests" />
                      </ItemGroup>
                      <Import Project="../../parts/Parts.projitems" Label="Shared" />
                    </Project>
                    """),
                ("src/Lib/Levels.cs", $"#if OUTER && INNER\n{Priced("Levels")}#endif\n"),
                ("src/Lib/Friend.cs", Priced("Friend").Replace("public static class", "internal static class", StringComparison.Ordinal)),
                ("src/Lib/Json.cs", """
                    using System.Text.Json.Serialization;

                    namespace Shop;

                    public sealed record Bill(int Cents);

                    [JsonSerializable(typeof(Bill))]
                    public partial class Bills : JsonSerializerContext;

                    public static class Json
                    {
                        public static int Of(int cents) => cents;

                        public static int Apart(int cents) => System.Text.Json.JsonSerializer.Serialize(new Bill(cents), Bills.Default.Bill).Length;
                    }
                    """),
                ("src/Lib/Interop.cs", """
                    namespace Shop;

                    public static partial class Interop
                    {
                        [System.Runtime.InteropServices.LibraryImport("shop")]
                        private static partial int Native(int cents);

                        public static int Of(int cents) => cents;

                        public static int Apart(int cents) => Native(cents);
                    }
                    """),
                ("src/Lib/Words.resx", """
                    <?xml version="1.0" encoding="utf-8"?>
                    <root>
                      <resheader name="resmimetype"><value>text/microsoft-resx</value></resheader>
                      <resheader name="version"><value>2.0</value></resheader>
                      <resheader name="reader"><value>System.Resources.ResXResourceReader, System.Windows.Forms</value></resheader>
                      <resheader name="writer"><value>System.Resources.ResXResourceWriter, System.Windows.Forms</value></resheader>
                      <data name="Hello" xml:space="preserve"><value>hello</value></data>
                    </root>
                    """),
                ("src/Lib/Words.Designer.cs", "namespace Shop;\n\ninternal static class Words\n{\n    internal static string Hello => new System.Resources.ResourceManager(\"Lib.Words\", typeof(Words).Assembly).GetString(\"Hello\")!;\n}\n"),
                ("src/Lib/Resource.cs", Priced("Resource", "Words.Hello.Length")),

                ("src/Tests/Shop.Tests.csproj", """
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup>
                        <OutputType>Exe</OutputType>
                        <ImplicitUsings>enable</ImplicitUsings>
                      </PropertyGroup>
                      <ItemGroup>
                        <PackageReference Include="xunit.v3" />
                        <Using Include="Xunit" />
                        <Using Include="Shop.Common" Alias="Cost" />
                        <ProjectReference Include="../Lib/Lib.csproj" />
                      </ItemGroup>
                    </Project>
                    """),
                ("src/Tests/Usings.cs", "global using Shop;\nglobal using static Shop.Outside;\n"),
                ("src/Tests/Shapes.cs", Tested(
                    ("Common", "Cost"), ("Linked", "Linked"), ("Outside", ""), ("Shared", "Shared"), ("Levels", "Levels"), ("Friend", "Friend"), ("Json", "Json"), ("Interop", "Interop"), ("Resource", "Resource"))),
            ],
            apart: [],
            "OfCommon, OfFriend, OfInterop, OfJson, OfLevels, OfLinked, OfOutside, OfResource, OfShared");
}

/// <summary>The ways a C# project references another, as <see cref="CSharpShapesTests"/> reads the ways it takes its code in.</summary>
public sealed class CSharpShapesReferencesTests
{
    /// <summary>
    /// A change of a library chooses the test of what it holds, however the tests' project references it: through another, by a wildcard, by a property, by a condition, for a framework that is not the
    /// nearest; two of the same names told apart by an alias, in the SDK's one output folder, one of which lets the tests see its own by an attribute; a web application, with what the logging
    /// generator writes; and one whose assembly is not referenced chooses none. The libraries of .NET Standard are built against this framework's own pack: the older one's is not on every machine.
    /// </summary>
    [Fact]
    public async Task EachWayAProjectReferencesAnother_IsBoundByTheMachinesSdk_AndChoosesItsOwnTest()
        => await EachIsBoundAsync(
            [
                ("Directory.Build.props", $"<Project><PropertyGroup><TargetFramework>{Framework}</TargetFramework><FirstProject>$(MSBuildThisFileDirectory)twins/First/First.csproj</FirstProject></PropertyGroup></Project>\n"),
                ("src/Lib/Lib.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../Stand*/*.csproj\" /></ItemGroup></Project>\n"),
                ("src/Lib/Linked.cs", Priced("Linked")),

                ("src/Standard/Standard.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>netstandard2.1</TargetFramework><LangVersion>latest</LangVersion></PropertyGroup>{CSharpTrees.WithoutItsPack(Framework)}</Project>\n"),
                ("src/Standard/Standard.cs", Priced("Standard")),

                ("twins/Directory.Build.props", $"<Project><PropertyGroup><TargetFramework>{Framework}</TargetFramework><UseArtifactsOutput>true</UseArtifactsOutput></PropertyGroup></Project>\n"),
                ("twins/First/First.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n"),
                ("twins/First/Twin.cs", "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Shop.Tests\")]\n\n" + Priced("Twin").Replace("public static class", "internal static class", StringComparison.Ordinal)),
                ("twins/Second/Second.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n"),
                ("twins/Second/Twin.cs", Priced("Twin")),

                ("src/Web/Web.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>\n"),
                ("src/Web/Program.cs", "using Shop;\n\nvar app = WebApplication.CreateBuilder(args).Build();\napp.MapGet(\"/\", () => Web.Of(1));\napp.Run();\n"),
                ("src/Web/Web.cs", """
                    namespace Shop;

                    public static partial class Web
                    {
                        [LoggerMessage(1, LogLevel.Information, "{Cents}")]
                        private static partial void Said(ILogger logger, int cents);

                        public static int Of(int cents) => cents;

                        public static int Apart(int cents)
                        {
                            Said(WebApplication.Create().Logger, cents);
                            return cents;
                        }
                    }
                    """),

                ("several/Directory.Build.props", "<Project />\n"),
                ("several/Several.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>netstandard2.1;{Framework}</TargetFrameworks><LangVersion>latest</LangVersion></PropertyGroup>{CSharpTrees.WithoutItsPack(Framework)}<ItemGroup><Compile Remove=\"Several.cs\" Condition=\"'$(TargetFramework)' == '{Framework}'\" /></ItemGroup></Project>\n"),
                ("several/Several.cs", Priced("Several")),
                ("several/Newer.cs", "namespace Shop;\n\npublic static class Newer;\n"),

                ("src/Tool/Tool.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>\n"),
                ("src/Tool/Program.cs", "System.Console.WriteLine(Shop.Linked.Of(1));\n"),
                ("src/Tool/Linked.cs", Priced("Linked")),

                ("src/Tests/Shop.Tests.csproj", $"""
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>
                      <ItemGroup>
                        <PackageReference Include="xunit.v3" Version="{XunitRelease}" />
                        <ProjectReference Include="../Lib/Lib.csproj" />
                        <ProjectReference Include="$(FirstProject)" Aliases="first" />
                        <ProjectReference Include="../../twins/Second/Second.csproj" Aliases="second" />
                        <ProjectReference Include="../Web/Web.csproj" Condition="'$(Configuration)' == 'Debug'" />
                        <ProjectReference Include="../../several/Several.csproj" SetTargetFramework="TargetFramework=netstandard2.1" />
                        <ProjectReference Include="../Tool/Tool.csproj" ReferenceOutputAssembly="false" />
                      </ItemGroup>
                    </Project>
                    """),
                ("src/Tests/Shapes.cs", "extern alias first;\nextern alias second;\n\nusing Shop;\nusing Xunit;\n\n" + Tested(
                    ("Linked", "Linked"), ("Standard", "Standard"), ("Twin", "first::Shop.Twin"), ("Web", "Web"), ("Several", "Several"))
                    .Replace("}\n", "\n    [Fact] public void SecondTwin() => Assert.Equal(1, second::Shop.Twin.Of(1));\n}\n", StringComparison.Ordinal)),
            ],
            // The second of the twins, and the tool's class of the library's name, are not changed: the test of either is none of the first's.
            apart: ["twins/Second/Twin.cs", "src/Tool/Linked.cs"],
            "OfLinked, OfSeveral, OfStandard, OfTwin, OfWeb");
}

/// <summary>The applications of Windows, as <see cref="CSharpShapesTests"/> reads a library.</summary>
public sealed class CSharpShapesDesktopTests
{
    /// <summary>
    /// The code Windows Forms' and WPF's own targets write - the application's configuration, a window's fields and its <c>InitializeComponent</c> - is bound on Windows, whose SDK alone holds their
    /// targeting pack: no file is in error, and each window's test is chosen through it.
    /// </summary>
    [Fact]
    public async Task ADesktopApplicationsWindows_AreBoundByTheMachinesSdk_AndChooseTheirOwnTests()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only the .NET SDK of Windows holds the packs of Windows Forms and WPF.");

        await EachIsBoundAsync(
            [
                ("Directory.Build.props", $"<Project><PropertyGroup><TargetFramework>{Framework}-windows</TargetFramework><UseWPF>true</UseWPF><UseWindowsForms>true</UseWindowsForms></PropertyGroup></Project>\n"),
                ("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>WinExe</OutputType><StartupObject>Shop.Program</StartupObject></PropertyGroup></Project>\n"),
                ("App/Program.cs", "namespace Shop;\n\ninternal static class Program\n{\n    [System.STAThread]\n    private static void Main()\n    {\n        ApplicationConfiguration.Initialize();\n        System.Windows.Forms.Application.Run(new Form());\n    }\n}\n"),
                ("App/Costs.cs", Priced("Costs")),
                ("App/Form.cs", "namespace Shop;\n\npublic partial class Form : System.Windows.Forms.Form\n{\n    public Form() => InitializeComponent();\n\n    public int Of(int cents) => cents;\n\n    private void Clicked(object? sender, System.EventArgs e) => Costs.Apart(1);\n}\n"),
                ("App/Form.Designer.cs", "namespace Shop;\n\npartial class Form\n{\n    private void InitializeComponent()\n    {\n        var pay = new System.Windows.Forms.Button();\n        pay.Click += Clicked;\n        Controls.Add(pay);\n    }\n}\n"),
                ("App/Window.xaml", "<Window x:Class=\"Shop.Window\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"><Button x:Name=\"Pay\" Click=\"Clicked\" /></Window>\n"),
                ("App/Window.xaml.cs", "namespace Shop;\n\npublic partial class Window : System.Windows.Window\n{\n    public Window() => InitializeComponent();\n\n    public int Paid() => Pay.IsEnabled ? Costs.Of(1) : 0;\n\n    private void Clicked(object sender, System.Windows.RoutedEventArgs e) => Costs.Apart(1);\n}\n"),
                ("Tests/Shop.Tests.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup><ItemGroup><PackageReference Include=\"xunit.v3\" Version=\"{XunitRelease}\" /><ProjectReference Include=\"../App/App.csproj\" /></ItemGroup></Project>\n"),
                ("Tests/Shapes.cs", "using Xunit;\n\npublic class Shapes\n{\n    [Fact] public void Form() => Assert.Equal(1, new Shop.Form().Of(1));\n\n    [Fact] public void Window() => Assert.Equal(1, new Shop.Window().Paid());\n\n    [Fact] public void Apart() => Assert.Equal(1, Shop.Costs.Apart(1));\n}\n"),
            ],
            apart: [],
            "Form, Window");
    }
}

/// <summary>A solution of C# and Visual Basic, as the machine's own .NET SDK reads it.</summary>
public sealed class CSharpShapesVisualBasicTests
{
    /// <summary>
    /// A library a Visual Basic project uses, whose tests are C#: nothing reads that project, so a change of the library runs every test of what is built on it, saying why, and none of a project beside it.
    /// </summary>
    [Fact]
    public async Task AChangeThatComesToAVisualBasicProject_RunsEveryTestBuiltOnIt()
    {
        const string Tests = "<PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>";
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).WithBuildTool();
        tree.Exclude("obj/", "bin/");
        tree.Write("Directory.Build.props", $"<Project><PropertyGroup><TargetFramework>{Framework}</TargetFramework></PropertyGroup></Project>\n");
        tree.Write("Lib/Lib.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
        tree.Write("Lib/Prices.cs", Priced("Prices"));
        tree.Write("Mid/Mid.vbproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../Lib/Lib.csproj\" /></ItemGroup></Project>\n");
        tree.Write("Mid/Mid.vb", "Public Module Costs\n    Public Function [Of](cents As Integer) As Integer\n        Return Shop.Prices.Of(cents)\n    End Function\nEnd Module\n");
        tree.Write("Tests/Tests.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\">{Tests}<ItemGroup><PackageReference Include=\"xunit.v3\" Version=\"{XunitRelease}\" /><ProjectReference Include=\"../Mid/Mid.vbproj\" /></ItemGroup></Project>\n");
        tree.Write("Tests/MidTests.cs", "using Xunit;\n\npublic class MidTests\n{\n    [Fact] public void Through() => Assert.Equal(1, Mid.Costs.Of(1));\n}\n");
        tree.Write("Beside/Beside.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\">{Tests}<ItemGroup><PackageReference Include=\"xunit.v3\" Version=\"{XunitRelease}\" /></ItemGroup></Project>\n");
        tree.Write("Beside/BesideTests.cs", "using Xunit;\n\npublic class BesideTests\n{\n    [Fact] public void Alone() { }\n}\n");
        await CommittedAsync(tree);

        tree.Write("Lib/Prices.cs", Priced("Prices").Replace(Was, "Of(int cents) => cents + 0;", StringComparison.Ordinal));
        var answer = await AskedAsync(tree);

        Assert.Equal(["Through"], answer.Tests.Select(reach => reach.Test.Name));
        Assert.Contains(answer.Doubts, doubt => doubt.Said.Contains("every test of 'Mid/Mid.vbproj' and 'Tests/Tests.csproj' runs: the graph reads no Visual Basic", StringComparison.Ordinal));
    }
}

/// <summary>What the rows of the shapes of C# solutions share: what each file of one holds, and how one is read and asked.</summary>
internal static class CSharpShapes
{
    /// <summary>The framework this process runs on, whose targeting packs the machine's SDK holds.</summary>
    internal static readonly string Framework = $"net{Environment.Version.Major}.{Environment.Version.Minor}";

    internal const string Was = "Of(int cents) => cents;";

    internal static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The release of xUnit's packages these rows are built with, which the machine's package folder therefore holds.</summary>
    internal static string XunitRelease => typeof(FactAttribute).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// <summary>Commits <paramref name="tree"/> as a repository of the harness, and syncs its graph.</summary>
    internal static async Task CommittedAsync(CodebaseGraphTree tree)
    {
        var initialised = await tree.Harness.InitService.InitializeAsync(tree.Tree, Token);
        Assert.True(initialised.Succeeded, initialised.Message);
        await tree.CommitAsync();
        await tree.SyncAsync();
    }

    /// <summary>What the uncommitted changes of <paramref name="tree"/> choose.</summary>
    internal static async Task<AffectedAnswer> AskedAsync(CodebaseGraphTree tree)
        => (await new CheckoutAffected(tree.Harness.ContextLoader, tree.Service, tree.Harness.GitClient, tree.Harness.FileSystem, tree.Harness.FilePermissions, tree.Harness.Platform, tree.Harness.Output)
            .AskAsync(tree.Tree, new AffectedSince("HEAD"), programs: false, Token)).Ask.Answer;

    /// <summary>
    /// Syncs a tree of <paramref name="files"/> by the machine's SDK, none of them marked, changes in each but those of <paramref name="apart"/> the member each shape's test calls, and expects the tests
    /// <paramref name="tests"/> chosen, with nothing in doubt.
    /// </summary>
    internal static async Task EachIsBoundAsync((string Path, string Text)[] files, string[] apart, string tests)
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).WithBuildTool();
        tree.Exclude("obj/", "bin/", "made/", "artifacts/");

        foreach (var (path, text) in files)
        {
            tree.Write(path, text);
        }

        await CommittedAsync(tree);

        using (var read = (await tree.ReadOnlyAsync())!)
        {
            SaysNothing(files.Where(file => file.Path.EndsWith(".cs", StringComparison.Ordinal)).SelectMany(file => read.Extract(file.Path) is not { } extract
                ? [$"{file.Path}: not read"]
                : (extract.Lack is { } lack ? new[] { $"{file.Path}: {lack.Why}" } : []).Concat(extract.Dynamic
                    .Where(mark => mark.Kind is CodeGraphResolverMarks.Unbound or CodeGraphResolverMarks.PartlyBound or CodeGraphResolverMarks.InError).Select(mark => $"{file.Path}:{mark.Line}: {mark.Why}"))));
        }

        foreach (var (path, text) in files.Where(file => file.Text.Contains(Was, StringComparison.Ordinal) && !apart.Contains(file.Path)))
        {
            tree.Write(path, text.Replace(Was, "Of(int cents) => cents + 0;", StringComparison.Ordinal));
        }

        var answer = await AskedAsync(tree);
        Assert.Equal(tests, string.Join(", ", answer.Tests.Select(reach => reach.Test.Name).Order(StringComparer.Ordinal)));
        SaysNothing(answer.Doubts.Select(doubt => doubt.Said));
    }

    /// <summary>Expects no line, and shows each there is, whole: what the machine's SDK said is on that machine alone.</summary>
    internal static void SaysNothing(IEnumerable<string> lines)
    {
        var said = string.Join("\n", lines);
        Assert.True(said.Length == 0, said);
    }

    /// <summary>A class of the library's of two members, of which a row changes the first; the second runs <paramref name="apart"/>.</summary>
    internal static string Priced(string name, string apart = "cents")
        => $"namespace Shop;\n\npublic static class {name}\n{{\n    public static int {Was}\n\n    public static int Apart(int cents) => {apart};\n}}\n";

    /// <summary>A class of two tests for each shape: <c>Of</c> and its name, that calls the member a row changes, and <c>Apart</c> and its name, that calls the member beside it, each by what the test's code says before the member's name.</summary>
    internal static string Tested(params (string Name, string Said)[] shapes)
        => "public class Shapes\n{\n" + string.Join("\n", shapes.Select(shape => (shape.Name, Of: shape.Said.Length == 0 ? string.Empty : $"{shape.Said}.")).Select(shape =>
            $"    [Fact] public void Of{shape.Name}() => Assert.Equal(1, {shape.Of}Of(1));\n\n    [Fact] public void Apart{shape.Name}() => Assert.Equal(1, {shape.Of}Apart(1));\n")) + "}\n";
}
