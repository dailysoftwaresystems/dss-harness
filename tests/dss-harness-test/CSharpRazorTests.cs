using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// Razor files bound by their build's compiler (<see cref="CSharpRazor"/>): each component and each view the class its build
/// compiles it to, every reference of its markup and its code given back on the line of the file that makes it, both ways
/// between C# and Razor, and nothing linked by a name alone. The rows' generator is a stand-in of the SDK's
/// (<see cref="RazorDouble"/>); one row binds the same files by the machine's own.
/// </summary>
public sealed class CSharpRazorTests
{
    /// <summary>The framework this process runs on, whose targeting packs the machine's SDK holds: nothing is downloaded.</summary>
    private static readonly string Framework = $"net{Environment.Version.Major}.{Environment.Version.Minor}";

    private static readonly (string Path, string Text)[] App =
    [
        ("Lib/Lib.csproj", new MsbuildProject().Text),
        ("Lib/Cart.cs", "namespace Lib;\npublic interface ICart { int Total(); }\npublic class Cart : ICart { public int Total() => 1; public string Name = \"x\"; }\npublic class Other { public int Total() => 2; }\n"),
        ("App/App.csproj", Project()),
        ("App/_Imports.razor", "@using Microsoft.AspNetCore.Components\n@using App.Shared\n@using Lib\n"),
        ("App/Shared/BasePage.cs", "using Microsoft.AspNetCore.Components;\nnamespace App.Shared;\npublic abstract class BasePage : ComponentBase { protected int Seed() => 3; protected dynamic D = 1; }\n"),
        ("App/Shared/Counter.razor", "<h1>@Count and @Cart.Total()</h1>\n@if (Count > 2)\n{\n    <p>@Label(Count)</p>\n}\n@code {\n    [Parameter] public int Count { get; set; }\n    [Parameter] public RenderFragment? ChildContent { get; set; }\n    [Parameter] public EventCallback<int> OnAdd { get; set; }\n    void Add() { Count++; Help(); }\n    string Label(int n) => n.ToString();\n}\n@inject ICart Cart\n"),
        ("App/Shared/Counter.razor.cs", "namespace App.Shared;\npublic partial class Counter { void Help() { Add(); } }\n"),
        ("App/Shared/Main.razor", "@inherits LayoutComponentBase\n<main>@Body</main>\n"),
        ("App/Pages/Laid.razor", "@page \"/laid\"\n@layout Main\n<p>laid</p>\n"),
        ("App/Pages/Index.razor", "@page \"/\"\n@inherits BasePage\n@implements IDisposable\n<Counter Count=\"@Seed()\" OnAdd=\"Added\"><b>@D.Foo()</b></Counter>\n<Missing X=\"1\" />\n\n<Counter />\n@{ var other = new Other(); }\n<i class=\"a @other.Total() b\">text</i>\n@code {\n    string _name = \"\";\n    void Added(int n) { _name += n; }\n    public void Dispose() { }\n}\n"),
        ("App/Elsewhere/Missing.razor", "<p>not imported</p>\n"),
        ("App/Uses.cs", "namespace App;\npublic class Uses { public int Of(Shared.Counter counter) => new Shared.Counter().Count + counter.Count; public System.Type Page() => typeof(Pages.Index); }\n"),
        ("App/Tags/MailTagHelper.cs", "using Microsoft.AspNetCore.Razor.TagHelpers;\nnamespace App.Tags;\npublic class MailTagHelper : TagHelper { public string Address { get; set; } = \"\"; }\n"),
        ("App/Views/_ViewImports.cshtml", "@using Lib\n@addTagHelper *, App\n"),
        ("App/Views/Home/Index.cshtml", "@model Cart\n@functions { int Two() => Model.Total() * 2; }\n<h1>@Model.Total() @Two()</h1>\n\n<mail address=\"to\">x</mail>\n"),
    ];

    /// <summary>
    /// A page's references, each on the line that writes it: its base and its interface; each tag of a component, the second
    /// of one name on its own line; each parameter an attribute sets, a handler, a member of its base; code in a block and in an
    /// attribute's value; and the file whose usings reach it. A tag of a name no using brings is of no component, though one of
    /// that name stands elsewhere in the project; a member called through dynamic is of none, marked.
    /// </summary>
    [Fact]
    public async Task APage_NamesWhatTheCompilerBindsOfItsMarkupAndItsCode_OnItsOwnLines()
    {
        var page = (await BoundAsync())["App/Pages/Index.razor"].Extract;

        Assert.Equal(
            [
                "1 references _Imports csharp:/App/App._Imports",
                "2 inherits BasePage csharp:/App/App.Shared.BasePage",
                "4 calls Foo ",
                "4 calls Seed csharp:/App/App.Shared.BasePage.Seed()",
                "4 instantiates Counter csharp:/App/App.Shared.Counter",
                "4 uses Added csharp:/App/App.Pages.Index.Added(int)",
                "4 uses Count csharp:/App/App.Shared.Counter.Count",
                "4 uses D csharp:/App/App.Shared.BasePage.D",
                "4 uses OnAdd csharp:/App/App.Shared.Counter.OnAdd",
                "7 instantiates Counter csharp:/App/App.Shared.Counter",
                "8 instantiates Other csharp:/Lib/Lib.Other",
                "9 calls Total csharp:/Lib/Lib.Other.Total()",
                "12 uses _name csharp:/App/App.Pages.Index._name",
            ],
            Said(page));
        Assert.Equal([".a", ".b"], page.References.Where(reference => reference.Styles).Select(reference => reference.Name));
        Assert.Equal((4, "csharp:/App/App.Pages.Index"), page.Dynamic.Where(mark => mark.Kind != CodeGraphResolverMarks.InError).Select(mark => (mark.Line, mark.Node?.Whole())).Single());
        Assert.Equal(["/ 1"], page.Literals!.Where(literal => literal.Value == "/").Select(literal => $"{literal.Value} {literal.Places.Single().Line}"));
    }

    /// <summary>A page names the layout its <c>@layout</c> says, on that line.</summary>
    [Fact]
    public async Task APage_NamesItsLayout()
        => Assert.Contains("2 references Main csharp:/App/App.Shared.Main", Said((await BoundAsync())["App/Pages/Laid.razor"].Extract));

    /// <summary>
    /// A component and its code-behind are one class, two files of it: each member stands in the file that writes it, on its
    /// lines, and each names the other's; what the generator writes of the component is the class's own. C# that makes one,
    /// reads its parameter or names its type is linked to it as to any class, and a call through an interface it is given to
    /// that interface's member.
    /// </summary>
    [Fact]
    public async Task AComponent_ItsCodeBehind_AndTheCSharpThatUsesIt_AreLinkedBothWays()
    {
        var bound = await BoundAsync();
        var component = bound["App/Shared/Counter.razor"].Extract;

        Assert.Equal(
            [
                "namespace csharp:App.Shared 1-13", "type csharp:/App/App.Shared.Counter 1-13",
                "member csharp:/App/App.Shared.Counter.Count 7-7", "member csharp:/App/App.Shared.Counter.ChildContent 8-8", "member csharp:/App/App.Shared.Counter.OnAdd 9-9",
                "member csharp:/App/App.Shared.Counter.Add() 10-10", "member csharp:/App/App.Shared.Counter.Label(int) 11-11", "member csharp:/App/App.Shared.Counter.Cart 13-13",
            ],
            component.Nodes.Select(node => $"{node.Kind} {node.Id} {node.Start}-{node.End}"));
        Assert.Equal("component", component.Nodes[1].SubKind);
        Assert.Contains("1 calls Total csharp:/Lib/Lib.ICart.Total()", Said(component));
        Assert.Contains("4 calls Label csharp:/App/App.Shared.Counter.Label(int)", Said(component));
        Assert.Equal(["csharp:/App/App.Shared.Counter.Help()"], CSharpTrees.Targets(component, "csharp:/App/App.Shared.Counter.Add()", "Help"));
        Assert.Equal(["csharp:/App/App.Shared.Counter.Add()"], CSharpTrees.Targets(bound["App/Shared/Counter.razor.cs"].Extract, "csharp:/App/App.Shared.Counter.Help()", "Add"));

        var uses = Said(bound["App/Uses.cs"].Extract);
        Assert.Contains("2 instantiates Counter csharp:/App/App.Shared.Counter", uses);
        Assert.Contains("2 uses Count csharp:/App/App.Shared.Counter.Count", uses);
        Assert.Contains("2 references Index csharp:/App/App.Pages.Index", uses);
    }

    /// <summary>
    /// A view is the class its build names by its path: its model's members, its own functions, and each tag helper that runs
    /// on a tag of it, on that tag's line, with the property an attribute sets.
    /// </summary>
    [Fact]
    public async Task AView_NamesItsModelsMembers_AndEachTagHelperThatRunsOnItsTags()
    {
        var view = (await BoundAsync())["App/Views/Home/Index.cshtml"].Extract;

        Assert.Equal(
            [
                "1 references Cart csharp:/Lib/Lib.Cart",
                "1 references _ViewImports csharp:/App/AspNetCoreGeneratedDocument.Views__ViewImports",
                "2 calls Total csharp:/Lib/Lib.Cart.Total()",
                "3 calls Total csharp:/Lib/Lib.Cart.Total()",
                "3 calls Two csharp:/App/AspNetCoreGeneratedDocument.Views_Home_Index.Two()",
                "5 instantiates MailTagHelper csharp:/App/App.Tags.MailTagHelper",
            ],
            Said(view).Where(said => !said.Contains(" Address ", StringComparison.Ordinal)));
        Assert.Contains(view.References, reference => reference.Name == "Address" && reference.Targets is ["csharp:/App/App.Tags.MailTagHelper.Address"]);
    }

    /// <summary>A Razor file no build compiles is bound to nothing, with why, its class and members read of its text; and so is one of a tree whose build tool is not there.</summary>
    [Fact]
    public async Task ARazorFileNoGeneratorWrote_IsBoundToNothing_WithWhy()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        (string, string)[] files = [("App/App.csproj", new MsbuildProject().Text), ("App/Cart.razor", "<p>@Total()</p>\n@code { int Total() => 1; }\n")];
        var plain = (await CSharpTrees.BindAsync(build, temp, CSharpTrees.Write(temp, files)))["App/Cart.razor"].Extract;

        Assert.All(plain.References, reference => Assert.Empty(reference.Targets!));
        Assert.Equal((CodeGraphResolverMarks.Unbound, CSharpResolver.NoRazor), plain.Dynamic.Select(mark => (mark.Kind, mark.Why)).Single());
        Assert.Contains(plain.Nodes, node => node.Name == "Total");

        using var other = new TempDirectory();
        build.Installed = false;
        var none = (await CSharpTrees.BindAsync(build, other, CSharpTrees.Write(other, files)))["App/Cart.razor"].Extract;
        Assert.All(none.References, reference => Assert.Empty(reference.Targets!));
        Assert.NotNull(none.Lack);
    }

    /// <summary>The work of binding a page is linear in its tags and its code: twice the page, no more than twice the steps and what a page of none costs.</summary>
    [Fact]
    public async Task BindingAPage_IsLinearInWhatItWrites()
    {
        var (none, some, twice) = (await StepsAsync(1), await StepsAsync(200), await StepsAsync(400));
        Assert.True(twice - some <= (some - none) * 11 / 10, $"{none}, {some}, {twice} steps");

        static async Task<long> StepsAsync(int size)
        {
            using var temp = new TempDirectory();
            using var build = new MsbuildDouble();
            var entries = CSharpTrees.Write(
                temp,
                ("App.csproj", Project([])),
                ("Row.razor", "<p>@Of</p>\n@code { [Parameter] public int Of { get; set; } }\n"),
                ("Page.razor", CSharpTrees.Each(size, at => $"<Row Of=\"@M{at}()\" />\n") + "@code {\n" + CSharpTrees.Each(size, at => $"    int M{at}() => {at};\n") + "}\n"));
            await CSharpTrees.BindAsync(build, temp, entries);
            return await DssHarness.Core.Work.CountedAsync(() => CSharpTrees.BindAsync(build, temp, entries));
        }
    }

    /// <summary>
    /// The machine's own SDK writes the C# of the rows' files with its own Razor generator, and binds them as the double's
    /// does: each file's declarations and each reference of the repository's alike, on the same lines. Needs the targeting pack
    /// of ASP.NET Core, which the SDK holds; no package.
    /// </summary>
    [Fact]
    public async Task TheMachinesRazorGenerator_BindsTheRowsFiles_AsTheDoublesDoes()
    {
        var machine = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create());
        Assert.SkipUnless(machine.Locate(CSharpProjects.Dotnet).Present, "The build tool is not on this machine.");

        using var temp = new TempDirectory();
        (string Path, string Text)[] files = [.. App.Select(file => file.Path switch
        {
            "App/App.csproj" => (file.Path, $"<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><PropertyGroup><TargetFramework>{Framework}</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><AddRazorSupportForMvc>true</AddRazorSupportForMvc></PropertyGroup><ItemGroup><FrameworkReference Include=\"Microsoft.AspNetCore.App\" /><ProjectReference Include=\"../Lib/Lib.csproj\" /></ItemGroup></Project>\n"),
            "Lib/Lib.csproj" => (file.Path, new MsbuildProject { Frameworks = [Framework] }.Text),
            _ => file,
        })];
        var real = await CSharpTrees.BindAsync(machine, temp, CSharpTrees.Write(temp, files));
        var doubled = await BoundAsync();

        Assert.Equal(doubled.Keys.Order(StringComparer.Ordinal), real.Keys.Order(StringComparer.Ordinal));
        Assert.All(real, file =>
        {
            Assert.Equal(doubled[file.Key].Extract.Nodes.Select(node => $"{node.Id} {node.Start}-{node.End}"), file.Value.Extract.Nodes.Select(node => $"{node.Id} {node.Start}-{node.End}"));
            Assert.Equal(Said(doubled[file.Key].Extract), Said(file.Value.Extract));
        });
    }

    /// <summary>The project the rows' Razor files are of, which references <paramref name="references"/>, the library beside it where none are given.</summary>
    private static string Project(IReadOnlyList<string>? references = null) => new MsbuildProject { Razor = true, References = references ?? ["../Lib/Lib.csproj"] }.Text;

    private static async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BoundAsync()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        return await CSharpTrees.BindAsync(build, temp, CSharpTrees.Write(temp, App));
    }

    /// <summary>Each reference of <paramref name="extract"/> to a declaration of the repository's, or to none: its line, its kind, its name and what it is to, each once, in order.</summary>
    private static IReadOnlyList<string> Said(FileExtract extract)
        => [.. extract.References.Where(reference => reference.Targets is { } targets && !targets.Any(CodeGraphOutside.Is))
            .Select(reference => (reference.Line, Said: $"{reference.Line} {reference.Kind} {reference.Name} {string.Join(' ', reference.Targets!)}")).Distinct()
            .OrderBy(one => one.Line).ThenBy(one => one.Said, StringComparer.Ordinal).Select(one => one.Said)];
}
