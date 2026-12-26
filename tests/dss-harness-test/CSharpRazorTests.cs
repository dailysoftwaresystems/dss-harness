using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// Razor files bound by their build's compiler (<see cref="CSharpRazor"/>): each component and each view the class its build
/// compiles it to, every reference of its markup and its code given back on the line of the file that makes it, both ways
/// between C# and Razor, and nothing linked by a name alone. The rows' generator is a stand-in of the SDK's
/// (<see cref="RazorDouble"/>); one row binds the same files by each of the machine's own.
/// </summary>
public sealed class CSharpRazorTests
{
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
                "4 uses ChildContent csharp:/App/App.Shared.Counter.ChildContent",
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

    /// <summary>
    /// The work of binding a page is linear in its tags and its code: twice the page, no more than twice the steps and what a page of none costs. So is that of one tag
    /// which sets as many parameters by their names' texts as its component has, of as many tags that each set one of them, and of as many injected properties.
    /// </summary>
    [Theory]
    [InlineData("tags", false)]
    [InlineData("parameters", true)]
    [InlineData("both", true)]
    [InlineData("injected", true)]
    public async Task BindingAPage_IsLinearInWhatItWrites(string what, bool older)
    {
        var (none, some, twice) = (await StepsAsync(1), await StepsAsync(200), await StepsAsync(400));
        Assert.True(twice - some <= (some - none) * 11 / 10, $"{none}, {some}, {twice} steps");

        async Task<long> StepsAsync(int size)
        {
            using var temp = new TempDirectory();
            using var build = new MsbuildDouble { OlderRazor = older };
            var given = "@code {\n" + CSharpTrees.Each(size, at => $"    [Parameter] public string? P{at} {{ get; set; }}\n") + "}\n";
            var (row, page) = what switch
            {
                "parameters" => (given, "<Row " + CSharpTrees.Each(size, at => $"P{at}=\"b\" ") + "/>\n"),
                "both" => (given, CSharpTrees.Each(size, at => $"<Row P{at}=\"b\" />\n")),
                "injected" => ("<p>row</p>\n", CSharpTrees.Each(size, at => $"@inject App.Row Of{at}\n") + "<p>page</p>\n"),
                _ => ("<p>@Of</p>\n@code { [Parameter] public int Of { get; set; } }\n", CSharpTrees.Each(size, at => $"<Row Of=\"@M{at}()\" />\n") + "@code {\n" + CSharpTrees.Each(size, at => $"    int M{at}() => {at};\n") + "}\n"),
            };
            var entries = CSharpTrees.Write(temp, ("App.csproj", Project([])), ("Row.razor", row), ("Page.razor", page));
            var bound = await CSharpTrees.BindAsync(build, temp, entries);
            Assert.True(bound["Page.razor"].Extract.References.Count >= size);
            return await DssHarness.Core.Work.CountedAsync(() => CSharpTrees.BindAsync(build, temp, entries));
        }
    }

    private const string CounterFile = "App/Shared/Counter.razor", ComeFile = "App/Pages/{Come}.razor";

    /// <summary>The rows' files and one more, and the texts of a version of them: a component's text another, a page come.</summary>
    private static readonly (string Path, string Text)[] Files = [.. App, (ComeFile, "<p>none yet</p>\n")];
    private static readonly (string Path, string Text)[] Texts =
    [
        (CounterFile, App.Single(file => file.Path == CounterFile).Text.Replace("<h1>", "\n<h1>", StringComparison.Ordinal).Replace("n.ToString()", "new Other().Total().ToString()", StringComparison.Ordinal)),
        (ComeFile, "@inject ICart Goods\n<p>@Goods.Total()</p>\n<Counter Count=\"2\" />\n"),
    ];

    /// <summary>What the double's generator binds of the files, and of the version: asked once however many SDKs are held to it.</summary>
    private static readonly Lazy<Task<(IReadOnlyDictionary<string, CodeGraphBoundFile> Files, IReadOnlyDictionary<string, CodeGraphBoundFile> Then)>> Doubled = new(async () =>
        (await BoundAsync(Files), await BoundAsync([.. Files.Where(file => Texts.All(text => text.Path != file.Path)), .. Texts])));

    /// <summary>The oldest SDK 8 of this machine, whose generator says less than each one's after it, binds the rows' files as the double's does (<see cref="SdkBindsAsync"/>).</summary>
    [Fact]
    public Task TheOldestSdk8OfTheMachine_BindsTheRowsFiles_AsTheDoublesDoes() => SdkBindsAsync(8, oldest: true);

    /// <summary>The newest SDK 8 of this machine does (<see cref="SdkBindsAsync"/>).</summary>
    [Fact]
    public Task TheNewestSdk8OfTheMachine_BindsTheRowsFiles_AsTheDoublesDoes() => SdkBindsAsync(8);

    /// <summary>The newest SDK 9 of this machine does (<see cref="SdkBindsAsync"/>).</summary>
    [Fact]
    public Task TheNewestSdk9OfTheMachine_BindsTheRowsFiles_AsTheDoublesDoes() => SdkBindsAsync(9);

    /// <summary>The newest SDK 10 of this machine does (<see cref="SdkBindsAsync"/>).</summary>
    [Fact]
    public Task TheNewestSdk10OfTheMachine_BindsTheRowsFiles_AsTheDoublesDoes() => SdkBindsAsync(10);

    /// <summary>The newest SDK 11 of this machine does (<see cref="SdkBindsAsync"/>).</summary>
    [Fact]
    public Task TheNewestSdk11OfTheMachine_BindsTheRowsFiles_AsTheDoublesDoes() => SdkBindsAsync(11);

    /// <summary>
    /// An SDK of this machine writes the C# of the rows' files with its own Razor generator, and binds them by its own compiler as the double's
    /// does: each file's declarations and each reference of the repository's alike, on the same lines. And a version of them no
    /// disk holds - a component's text another, a page come - binds as a tree of those texts does, by its generator run over
    /// copies. Needs the targeting packs of ASP.NET Core, which each SDK holds; no package. Each SDK asked has a row of its own, for each starts its own builds; the
    /// compiler of one not asked is held to by the binder's rows through the older compilers (<see cref="OlderCompilers"/>).
    /// </summary>
    /// <param name="major">The SDK's major version.</param>
    /// <param name="oldest">Whether the oldest of the machine's of it is asked, not the newest.</param>
    private static async Task SdkBindsAsync(int major, bool oldest = false)
    {
        var machine = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create());
        Assert.SkipUnless(machine.Locate(CSharpProjects.Dotnet).Present, "The build tool is not on this machine.");

        var sdks = (await SdksAsync(machine)).Where(sdk => sdk.Major == major).OrderBy(sdk => Version.Parse(sdk.Version.Split('-')[0])).ToList();
        Assert.SkipUnless(sdks.Count > (oldest ? 1 : 0), oldest ? $"This machine holds no two SDKs of .NET {major}." : $"This machine holds no SDK of .NET {major}.");

        var found = oldest ? sdks[0] : sdks[^1];
        var sdk = found.Version;
        var compiler = new CSharpCompilers(machine, CSharpTrees.Files, TestHost.System).Of(new DotnetSdk(sdk, Path.Combine(found.Location, sdk)));
        Assert.Null(compiler.Unbound);

        var (doubled, doubledThen) = await Doubled.Value;
        var otherwise = new List<string>();
        var framework = $"net{major}.0";
        using var temp = new TempDirectory();
        var entries = CSharpTrees.Write(temp,
        [
            ("global.json", $"{{ \"sdk\": {{ \"version\": \"{sdk}\", \"rollForward\": \"disable\" }} }}\n"),
            .. Files.Select(file => file.Path switch
            {
                "App/App.csproj" => (file.Path, $"<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><PropertyGroup><TargetFramework>{framework}</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><AddRazorSupportForMvc>true</AddRazorSupportForMvc></PropertyGroup><ItemGroup><FrameworkReference Include=\"Microsoft.AspNetCore.App\" /><ProjectReference Include=\"../Lib/Lib.csproj\" /></ItemGroup></Project>\n"),
                "Lib/Lib.csproj" => (file.Path, new MsbuildProject { Frameworks = [framework] }.Text),
                _ => file,
            }),
        ]);
        var resolver = compiler.Make!(machine, CSharpTrees.Files, new HarnessFactory().OrchestrationStore);
        var real = await CSharpTrees.BoundByAsync(resolver, machine, temp, entries);

        Assert.Equal(doubled.Keys.Order(StringComparer.Ordinal), real.Keys.Order(StringComparer.Ordinal));
        otherwise.AddRange(real.SelectMany(file => Otherwise($"{sdk}, {file.Key}", doubled[file.Key].Extract, file.Value.Extract)));

        // The tree as a sync leaves it, each file under the tag it was bound with.
        foreach (var (path, bound) in real)
        {
            entries[path] = entries[path] with { Settings = bound.Tag };
        }

        var tree = new CodeGraphTree(temp.Path, temp.Combine(".resolved"), entries);

        // Its side holds each file of the version as the version does, its lines among that.
        var side = new Dictionary<string, CodeGraphFileEntry>(entries, StringComparer.Ordinal);

        foreach (var (path, text) in Texts)
        {
            side[path] = side[path] with { Lines = CodeText.Of(text).Lines.Count };
        }

        var version = await CodeGraphResolvers.BindVersionAsync(
            resolver,
            new CodeGraphVersion(tree, tree with { Entries = side, LinkedFiles = null }, Texts.ToDictionary(text => text.Path, text => (CodeGraphSideText)new CodeGraphSideText.Whole(text.Text), StringComparer.Ordinal), path => real.GetValueOrDefault(path)?.Extract)
            {
                Was = path => real.GetValueOrDefault(path)?.Extract,
            },
            TestContext.Current.CancellationToken);

        otherwise.AddRange(Texts.SelectMany(text => Otherwise($"{sdk}, a version of {text.Path}", doubledThen[text.Path].Extract, version[text.Path])));

        Assert.True(otherwise.Count == 0, string.Join('\n', otherwise));
    }

    /// <summary>
    /// A generator that writes a parameter's name as text, and what a directive names with no line of its own, as the SDK's 8.0.1xx does, binds each of the rows' files as the
    /// later one's: the parameter a tag's attribute sets, a component's content among them, is used on the attribute's line, and a base, a layout and an injected property are the directive's.
    /// </summary>
    [Fact]
    public async Task AnOlderGenerator_NamesTheParametersByText_AndTheDirectivesTypesWithNoLine_AndBindsAlike()
    {
        (string Path, string Text)[] files =
        [
            .. App,
            ("App/Pages/Older.razor", "@inherits BasePage\n@implements IDisposable\n@inject ICart First\n@inject ICart Second\n<Box\n    Title=\"a\"\n    data-x=\"b\"><p>@First.Total()</p></Box>\n<Counter Count=\"1\" />\n@code {\n    public void Dispose() => Second.Total();\n}\n"),
            ("App/Shared/Box.razor", "<div>@ChildContent</div>\n@code {\n    [Parameter] public string? Title { get; set; }\n    [Parameter] public RenderFragment? ChildContent { get; set; }\n    [Parameter(CaptureUnmatchedValues = true)] public IDictionary<string, object>? Rest { get; set; }\n}\n"),
        ];
        var (later, older) = (await BoundAsync(files), await BoundAsync(files, older: true));
        var otherwise = later.SelectMany(file => Otherwise(file.Key, file.Value.Extract, older[file.Key].Extract)).ToList();

        Assert.True(otherwise.Count == 0, string.Join('\n', otherwise));
        var said = Said(older["App/Pages/Older.razor"].Extract);
        Assert.Contains(said, line => line.StartsWith("5 uses ChildContent ", StringComparison.Ordinal) && line.EndsWith(".Box.ChildContent", StringComparison.Ordinal));
        Assert.Contains(said, line => line.StartsWith("6 uses Title ", StringComparison.Ordinal) && line.EndsWith(".Box.Title", StringComparison.Ordinal));
        Assert.Contains(said, line => line.StartsWith("7 uses Rest ", StringComparison.Ordinal) && line.EndsWith(".Box.Rest", StringComparison.Ordinal));
        Assert.Contains(said, line => line.StartsWith("8 uses Count ", StringComparison.Ordinal) && line.EndsWith(".Counter.Count", StringComparison.Ordinal));
        Assert.Contains(said, line => line.StartsWith("10 ", StringComparison.Ordinal) && line.EndsWith(".Older.Second", StringComparison.Ordinal));
        Assert.Contains(said, line => line.StartsWith("7 ", StringComparison.Ordinal) && line.EndsWith(".Older.First", StringComparison.Ordinal));
    }

    /// <summary>What <paramref name="actual"/> declares and references otherwise than <paramref name="expected"/>, each said with <paramref name="of"/>, which reading it is of.</summary>
    private static IEnumerable<string> Otherwise(string of, FileExtract expected, FileExtract actual)
    {
        var (these, those) = (Told(expected), Told(actual));
        return these.Except(those, StringComparer.Ordinal).Select(line => $"{of}: missing {line}").Concat(those.Except(these, StringComparer.Ordinal).Select(line => $"{of}: besides {line}"));

        static IReadOnlyList<string> Told(FileExtract extract) => [.. extract.Nodes.Select(node => $"{node.Id} {node.Start}-{node.End}"), .. Said(extract)];
    }

    /// <summary>Each SDK of this machine, as <paramref name="machine"/>'s build tool lists them.</summary>
    private static async Task<IReadOnlyList<SdkListing>> SdksAsync(ProcessRunner machine)
    {
        var listed = await machine.RunAsync(new ProcessRequest { FileName = CSharpProjects.Dotnet, Arguments = ["--list-sdks"], WorkingDirectory = Path.GetTempPath() }, TestContext.Current.CancellationToken);
        Assert.True(listed.Succeeded, listed.StandardError);
        return HostProbes.ReadSdks(listed.StandardOutput);
    }

    /// <summary>
    /// What a member's code uses and writes no name of - an operator, a conversion, what a <c>foreach</c>, a <c>using</c>, an
    /// <c>await</c>, a deconstruction, a collection, a range, a query or a <c>new()</c> runs - is that member's, whatever another
    /// member of the file uses: of two members alike each names it, in a Razor file as in a C# one.
    /// </summary>
    [Fact]
    public async Task WhatCodeUsesByNoName_IsOfEachMemberThatUsesIt_InRazorAsInCSharp()
    {
        (string Name, string Kept, string Code)[] uses =
        [
            ("Walk", "", "foreach (var x in Bag) { }"),
            ("Operator", "", "_ = Coin + Coin;"),
            ("Unary", "", "_ = -Coin;"),
            ("Compound", "", "var c = Coin; c += Coin;"),
            ("Raise", "", "var c = Coin; c++;"),
            ("Compare", "", "_ = Coin == Coin;"),
            ("Truth", "", "if (Coin) { }"),
            ("Convert", "", "int n = Coin;"),
            ("Cast", "", "_ = (string)Coin;"),
            ("Dispose", "", "using (Hold) { }"),
            ("Declared", "", "using var h = Hold;"),
            ("DisposeLater", "async Task", "await using (Later) { }"),
            ("Wait", "async Task", "await Wait;"),
            ("Apart", "", "var (a, b) = Pair;"),
            ("Pattern", "", "_ = Pair is (1, 2);"),
            ("Collection", "", "Lines l = [1, 2];"),
            ("Built", "", "Stack s = [1, 2];"),
            ("Filled", "", "Lines l = new() { 1 };"),
            ("Made", "", "Order o = new();"),
            ("Given", "", "Take(new());"),
            ("Range", "", "_ = Row[1..2];"),
            ("Last", "", "_ = Row[^1];"),
            ("Query", "", "_ = from x in Asked where x > 1 select x;"),
            ("Copied", "", "_ = Copy with { N = 2 };"),
            ("Told", "", "Log($\"{1} of\");"),
            ("Pinned", "unsafe void", "fixed (int* p = Pin) { }"),
        ];
        const string Values = "    Bag Bag = null!; Coin Coin = null!; Hold Hold = null!; Later Later = null!; Wait Wait = null!; Pair Pair = null!; Row Row = null!; Asked Asked = null!; Copy Copy = null!; Pin Pin = null!;\n    void Take(Order o) { }\n    void Log(Told t) { }\n";
        var members = Values + string.Concat(uses.Select(use => string.Concat(new[] { "A", "B" }.Select(which => $"    {(use.Kept.Length == 0 ? "void" : use.Kept)} {which}{use.Name}() {{ {use.Code} }}\n"))));

        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var bound = await CSharpTrees.BindAsync(build, temp, CSharpTrees.Write(
            temp,
            ("App.csproj", new MsbuildProject { Razor = true }.Text),
            ("Used.cs", Used),
            ("InRazor.razor", $"@using System.Threading.Tasks\n<p>x</p>\n@code {{\n{members}}}\n"),
            ("InCode.cs", $"using System.Threading.Tasks;\nnamespace App;\npublic class InCode\n{{\n{members}}}\n")));

        var (razor, code) = (Uses("InRazor"), Uses("InCode"));
        Assert.All(uses, use =>
        {
            Assert.True(code[$"A{use.Name}"].Count > 0, $"{use.Name} names nothing");
            Assert.Equal((use.Name, string.Join(' ', code[$"A{use.Name}"])), (use.Name, string.Join(' ', code[$"B{use.Name}"])));
            Assert.Equal((use.Name, string.Join(' ', code[$"A{use.Name}"])), (use.Name, string.Join(' ', razor[$"A{use.Name}"])));
            Assert.Equal((use.Name, string.Join(' ', code[$"A{use.Name}"])), (use.Name, string.Join(' ', razor[$"B{use.Name}"])));
        });

        // What each member of the file names of the file of what is used, by the member's name.
        Dictionary<string, List<string>> Uses(string type)
        {
            var extract = bound[$"{type}.{(type == "InCode" ? "cs" : "razor")}"].Extract;
            var types = uses.SelectMany(use => new[] { $"A{use.Name}", $"B{use.Name}" }).ToDictionary(name => name, _ => new SortedSet<string>(StringComparer.Ordinal));

            foreach (var reference in extract.References.Where(reference => reference.Targets is not null))
            {
                if (types.TryGetValue(reference.From.Whole().Split('.', '(')[^(reference.From.Whole().EndsWith(')') ? 2 : 1)], out var its))
                {
                    its.UnionWith([.. (reference.Targets ?? []).Concat(reference.Constructor ?? []).Where(target => !target.Contains(type, StringComparison.Ordinal) && !CodeGraphOutside.Is(target))]);
                }
            }

            return types.ToDictionary(each => each.Key, each => each.Value.ToList());
        }
    }

    /// <summary>What the rows' code uses by no name of it.</summary>
    private const string Used = """
        using System;
        using System.Collections;
        using System.Collections.Generic;
        using System.Runtime.CompilerServices;
        using System.Threading.Tasks;

        namespace App;

        public class Bag { public Walk GetEnumerator() => new(); }

        public class Walk { public int Current => 1; public bool MoveNext() => false; }

        public class Coin
        {
            public static Coin operator +(Coin a, Coin b) => a;
            public static Coin operator -(Coin a) => a;
            public static Coin operator ++(Coin a) => a;
            public static bool operator ==(Coin a, Coin b) => true;
            public static bool operator !=(Coin a, Coin b) => false;
            public static bool operator true(Coin a) => true;
            public static bool operator false(Coin a) => false;
            public static implicit operator int(Coin a) => 1;
            public static explicit operator string(Coin a) => "";
            public override bool Equals(object? o) => true;
            public override int GetHashCode() => 1;
        }

        public class Hold : IDisposable { public void Dispose() { } }

        public class Later : IAsyncDisposable { public ValueTask DisposeAsync() => default; }

        public class Wait { public Waiter GetAwaiter() => new(); }

        public class Waiter : INotifyCompletion { public bool IsCompleted => true; public void GetResult() { } public void OnCompleted(Action next) { } }

        public class Pair { public void Deconstruct(out int a, out int b) => (a, b) = (1, 2); }

        public class Lines : IEnumerable<int> { public void Add(int n) { } public IEnumerator<int> GetEnumerator() => null!; IEnumerator IEnumerable.GetEnumerator() => null!; }

        [CollectionBuilder(typeof(Stacks), nameof(Stacks.Of))]
        public class Stack : IEnumerable<int> { public IEnumerator<int> GetEnumerator() => null!; IEnumerator IEnumerable.GetEnumerator() => null!; }

        public static class Stacks { public static Stack Of(ReadOnlySpan<int> all) => new(); }

        public class Order { public Order() { } }

        public class Row { public int Length => 3; public int this[int at] => at; public Row Slice(int from, int count) => this; }

        public class Asked { public Asked Where(Func<int, bool> which) => this; public Asked Select(Func<int, int> what) => this; }

        public record Copy { public int N { get; init; } }

        public class Pin { public ref int GetPinnableReference() => throw new Exception(); }

        [InterpolatedStringHandler]
        public ref struct Told { public Told(int literal, int holes) { } public void AppendLiteral(string s) { } public void AppendFormatted(int n) { } }
        """;

    /// <summary>The project the rows' Razor files are of, which references <paramref name="references"/>, the library beside it where none are given.</summary>
    private static string Project(IReadOnlyList<string>? references = null) => new MsbuildProject { Razor = true, References = references ?? ["../Lib/Lib.csproj"] }.Text;

    private static Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BoundAsync() => BoundAsync(App);

    private static async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BoundAsync((string Path, string Text)[] files, bool older = false)
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble { OlderRazor = older };
        return await CSharpTrees.BindAsync(build, temp, CSharpTrees.Write(temp, files));
    }

    /// <summary>Each reference of <paramref name="extract"/> to a declaration of the repository's, or to none: its line, its kind, its name and what it is to, each once, in order.</summary>
    private static IReadOnlyList<string> Said(FileExtract extract)
        => [.. extract.References.Where(reference => reference.Targets is { } targets && !targets.Any(CodeGraphOutside.Is))
            .Select(reference => (reference.Line, Said: $"{reference.Line} {reference.Kind} {reference.Name} {string.Join(' ', reference.Targets!)}")).Distinct()
            .OrderBy(one => one.Line).ThenBy(one => one.Said, StringComparer.Ordinal).Select(one => one.Said)];
}
