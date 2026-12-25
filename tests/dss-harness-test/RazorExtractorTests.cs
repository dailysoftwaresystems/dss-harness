using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// A Razor view and a Blazor component as their text alone reads, held to the contract's kit, and the rules of their own the
/// kit does not name. What their code and their markup are bound to is their build's compiler's (<see cref="CSharpRazorTests"/>).
/// </summary>
public sealed class RazorExtractorTests : CodeGraphExtractorContractTests<RazorExtractor>
{
    private const string View = """
        @page "/cart"
        @using Shop.Web
        @model CartModel
        @inject CartService Carts
        <h1>Cart</h1>
        <partial name="_Total" />
        @Html.Partial("_Rows")
        @functions {
            public string Label()
            {
                return "rows";
            }
        }
        """;

    private const string Component = """
        @namespace Shop.Web
        @inject CartService Carts
        <MyButton Text="Go" @onclick="Pay" @bind="Total" />
        @code {
            private int count;

            [Parameter]
            public int Count
            {
                get => count;
                set => count = value;
            }

            private void Pay()
            {
                Carts.Add(Count);
            }
        }
        """;

    private const string Braces = """
        @using static System.Math
        @using Alias = Some.Namespace
        @inject ILogger<Index> Logger
        @* @inject IOld Old <OldWidget /> *@
        <Header @bind-Value="Model.Name" @bind-Value:event="oninput" @onclick:preventDefault @onclick="() => Select(item)" />
        @code
        {
            private string open = "{";
            private string close = "}"; // }

            private void Select(string item)
            {
                var items = new List<Item>();
            }
        }
        <Footer />
        @Html.Partial("_Item", item)
        @await Html.PartialAsync("_Other")
        @code { [Parameter] public string Title { get; set; } }
        """;

    private const string ViewImports = """
        @using Shop.Web
        @using Shop.Web.Models
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("Views/Cart.cshtml", View)
        {
            Nodes =
            [
                new("razor:Views.Cart", CodeNodeKinds.Type, (1, 13)),
                new("razor:Views.Cart.Carts", CodeNodeKinds.Member, (4, 4)),
                new("razor:Views.Cart.Label()", CodeNodeKinds.Member, (9, 12)),
            ],
        },
        new("Shared/Cart.razor", Component)
        {
            Nodes =
            [
                new("razor:Shop.Web.Cart", CodeNodeKinds.Type, (1, 18)),
                new("razor:Shop.Web.Cart.Count", CodeNodeKinds.Member),
                new("razor:Shop.Web.Cart.Pay()", CodeNodeKinds.Member, (14, 17)),
            ],
            Edges =
            [
                new("razor:Shop.Web.Cart.Pay()", "razor:Shop.Web.Cart.Count", CodeEdgeKinds.Uses, 16, CodeConfidences.Exact),
            ],
        },
        new("src/my-app/Pages/Index.razor", Braces)
        {
            Nodes =
            [
                new("razor:src.my_app.Pages.Index", CodeNodeKinds.Type, (1, 19)),
                new("razor:src.my_app.Pages.Index.Select(string)", CodeNodeKinds.Member, (11, 14)),
                new("razor:src.my_app.Pages.Index.Title", CodeNodeKinds.Member, (19, 19)),
            ],
        },
        new("App.razor", "@code {\n    private void Start()\n    {\n    }\n}\n")
        {
            Nodes = [new("razor:App", CodeNodeKinds.Type, (1, 5)), new("razor:App.Start()", CodeNodeKinds.Member, (2, 4))],
        },
        new("Views/_ViewImports.cshtml", ViewImports),
        new("Pages/_Imports.razor", "@using Shop.Web\n"),
    ];

    /// <summary>
    /// Razor's version holds C#'s, whose reading reads the C# its views hold and whose lists its extracts carry: a raise of
    /// C#'s raises it, so a Razor extract an older C# reading made is read again as one of an older version.
    /// </summary>
    [Fact]
    public void RazorsVersion_HoldsCSharps_SoARaiseOfCSharpsRaisesIt()
        => Assert.Equal(RazorExtractor.OwnVersion + new CSharpExtractor().Version, new RazorExtractor().Version);

    /// <summary>
    /// A view is the class it compiles to, read by the C# reader with the markup blanked: its <c>@inject</c> a property with the type it is given, its <c>@functions</c> code the
    /// class's own, each declaration on the line it stands on; a <c>&lt;partial name=</c> and an <c>@Html.Partial</c>, which find a view by
    /// its name as they run, name none.
    /// </summary>
    [Fact]
    public void AViewsDirectivesAreRead_AndItsFunctionsCodeCarriesItsLines()
    {
        var extract = Read("Views/Cart.cshtml", View);

        Assert.Equal(
            [("razor:Views", CodeNodeKinds.Namespace, (string?)null), ("razor:Views.Cart", CodeNodeKinds.Type, "view")],
            extract.Nodes.Where(node => node.Kind != CodeNodeKinds.Member).Select(node => (node.Id.Whole(), node.Kind, node.SubKind)));
        Assert.Equal(
            [("razor:Views.Cart.Carts", "CartService", 4)],
            extract.Nodes.Where(node => node.SubKind == "property").Select(node => (node.Id.Whole(), node.ValueType, node.Start)));

        var label = Assert.Single(extract.Nodes, node => node.Name == "Label");

        Assert.Equal(("razor:Views.Cart.Label()", 9, 12), (label.Id, label.Start, label.End));
        Assert.Equal(
            [("CartService", CodeEdgeKinds.References, 4)],
            extract.References.Where(reference => reference.Kind != CodeEdgeKinds.Calls && reference.Kind != CodeEdgeKinds.Uses).Select(reference => (reference.Name, reference.Kind, reference.Line)).OrderBy(reference => reference.Line));
        Assert.Equal([(CodeImportForms.Scope, "Shop.Web", 2)], extract.Imports.Select(import => (import.Form, import.Target, import.Line)));
        Assert.Contains(new LiteralRow("rows", 11, "razor:Views.Cart.Label()"), LiteralRow.Of(extract));
    }

    /// <summary>
    /// A component is a type named by its file and its <c>@namespace</c>, a part of its code-behind partial - the class
    /// its <c>@code</c> block is, read by the C# reader; which component a PascalCase element is, its compiler alone says.
    /// </summary>
    [Fact]
    public void AComponentIsATypePartOfItsCodeBehind_AndItsMarkupRead()
    {
        var extract = Read("Shared/Cart.razor", Component);
        var component = Assert.Single(extract.Nodes, node => node.Kind == CodeNodeKinds.Type);

        Assert.Equal(("razor:Shop.Web.Cart", "Shop.Web.Cart", "component", true, (1, 18)), (component.Id, component.Qualified, component.SubKind, component.Part, (component.Start, component.End)));

        var pay = Assert.Single(extract.Nodes, node => node.Id == "razor:Shop.Web.Cart.Pay()");

        Assert.Equal((14, 17), (pay.Start, pay.End));
        Assert.Equal("razor:Shop.Web.Cart", Assert.Single(extract.Nodes, node => node.Id == "razor:Shop.Web.Cart.Count").Parent);
        Assert.DoesNotContain(extract.References, reference => reference.Name == "MyButton");
    }

    /// <summary>
    /// The C# a Razor file holds binds a value's members as C# does, as the C# reader says of its code, merged with the markup
    /// around it (<see cref="EmbeddedCode.Merged"/>): every node of the class it compiles to, so a call on a value of no type the
    /// code says reaches an instance's member alone, as C# binds it.
    /// </summary>
    [Fact]
    public void ARazorFilesCSharp_BindsAValuesMembersAsCSharpDoes()
    {
        var extract = Read("Shared/Cart.razor", Component);

        Assert.NotEmpty(extract.Nodes);
        Assert.All(extract.Nodes, node => Assert.True(extract.InstancesByValueAt(node.Id), node.Id.Whole()));
    }

    /// <summary>
    /// A code block ends at its own brace as C#'s lexer reads it - a brace a string, a character or a comment holds ends
    /// nothing, and one on the line after the keyword opens it - so the code after a string's brace is read and the markup
    /// after the block is markup; a block on one line keeps its members, and the C# a block holds is never read as markup.
    /// </summary>
    [Fact]
    public void ACodeBlockEndsAtItsOwnBrace_AsCSharpReadsIt()
    {
        var extract = Read("src/my-app/Pages/Index.razor", Braces);

        Assert.Equal(
            [("open", 8), ("close", 9), ("Select", 11), ("Title", 19)],
            extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Member && node.SubKind is "field" or "method" or "property" && node.Name != "Logger").Select(node => (node.Name, node.Start)));
        Assert.Equal(
            [("List`1", 13)],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Instantiates).Select(reference => (reference.Name, reference.Line)).OrderBy(reference => reference.Line));
    }

    /// <summary>
    /// A file whose first line opens its code keeps its class, and a component at the tree's root is in no namespace: one
    /// type, the class its code is, and no namespace node of its own name beside it.
    /// </summary>
    [Fact]
    public void AFileThatBeginsWithItsCode_AtTheRoot_IsOneType()
    {
        var extract = Read("App.razor", "@code {\n    private void Start()\n    {\n    }\n}\n");

        Assert.Equal([("razor:App", CodeNodeKinds.Type, 1, 5), ("razor:App.Start()", CodeNodeKinds.Member, 2, 4)], extract.Nodes.Select(node => (node.Id.Whole(), node.Kind, node.Start, node.End)));
    }

    /// <summary>The namespace a file gives itself is what it names, with the <c>;</c> Razor lets it end with or without.</summary>
    [Fact]
    public void ANamespaceWrittenWithItsSemicolon_IsTheNamespace()
        => Assert.Contains("razor:Shop.Web.Cart", Read("Shared/Cart.razor", "@namespace Shop.Web;\n<p>cart</p>\n").Nodes.Select(node => node.Id.Whole()));

    /// <summary>
    /// The namespace a component's directory gives is made of C# names as Razor makes them, so the class the C# reader
    /// reads and the component are one node, its members in it.
    /// </summary>
    [Fact]
    public void AFoldersNamespace_IsMadeOfCSharpNames()
    {
        var extract = Read("src/my-app/Pages/Index.razor", Braces);

        Assert.Equal(["razor:src.my_app.Pages.Index"], extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Type).Select(node => node.Id.Whole()));
        Assert.Equal("razor:src.my_app.Pages.Index", Assert.Single(extract.Nodes, node => node.Name == "Select").Parent);
        Assert.Contains("razor:_drafts_._2024._Item_", Read("(drafts)/2024/{Item}.razor", Braces).Nodes.Select(node => node.Id.Whole()));
    }

    /// <summary>
    /// A <c>@using</c> is read by the C# reader's own rule - a static one imports its type, an alias names its prefix -
    /// and an <c>@inject</c> is a property of the type it is given, a generic one among them, its reference by the same rule.
    /// </summary>
    [Fact]
    public void UsingsAndInjects_AreReadByTheCSharpReadersRule()
    {
        var extract = Read("src/my-app/Pages/Index.razor", Braces);
        var logger = Assert.Single(extract.Nodes, node => node.Name == "Logger");

        Assert.Equal([("System.Math", null, 1), ("Some.Namespace", "Alias", 2)], extract.Imports.Select(import => (import.Target, import.Prefix, import.Line)));
        Assert.Equal(("property", "razor:src.my_app.Pages.Index", 3), (logger.SubKind, logger.Parent, logger.Start));
        Assert.Equal(["ILogger`1", "Index"], extract.References.Where(reference => reference.Kind == CodeEdgeKinds.References && reference.Line == 3).Select(reference => reference.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What a Razor comment holds is no directive and no markup, and a directive attribute's value is read by the C#
    /// reader by its name and its modifier: <c>@bind-Value</c> what its expression names, an arrow function's call what it calls, and a
    /// modifier that holds no expression nothing.
    /// </summary>
    [Fact]
    public void ACommentsContentIsUnread_AndADirectiveAttributeIsReadWhole()
    {
        var extract = Read("src/my-app/Pages/Index.razor", Braces);

        Assert.DoesNotContain(extract.Nodes, node => node.Name == "Old");
        Assert.DoesNotContain(extract.References, reference => reference.Name is "IOld" or "OldWidget" or "Old");
        Assert.Equal(["Model", "Name", "Select", "item"], extract.References.Where(reference => reference.Line == 5).Select(reference => reference.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Each <c>@using</c> of a <c>_ViewImports.cshtml</c> and of an <c>_Imports.razor</c> is an import of that file, as any
    /// file's is: which files its usings reach is what the build's generator wrote of each, and each names the file it is of.
    /// </summary>
    [Fact]
    public void AViewImportsUsings_AreItsImports()
    {
        var extract = Read("Views/_ViewImports.cshtml", ViewImports);

        Assert.Equal([(CodeImportForms.Scope, "Shop.Web", 1), (CodeImportForms.Scope, "Shop.Web.Models", 2)],
            extract.Imports.Select(import => (import.Form, import.Target, import.Line)));
    }

    /// <summary>
    /// What the C# reader marks dynamic in a code block, and the scopes it declares, are the file's as they are a C# file's
    /// of its own: nothing the reader saw is lost on the way into the component's extract.
    /// </summary>
    [Fact]
    public void ACodeBlocksDynamicCodeAndScopes_AreTheFilesAsACSharpFilesAre()
    {
        var extract = Read("Shared/Go.razor", "@code {\n    void Start() { dynamic value = Get(); value.Run(); }\n}\n");
        var alone = new CSharpExtractor().Extract(new CodeFileInput("Shared/Go.cs", "namespace Shared; partial class Go {\n    void Start() { dynamic value = Get(); value.Run(); }\n}\n"));

        Assert.Equal((2, CSharpExtractor.DynamicCall), (Assert.Single(extract.Dynamic).Line, Assert.Single(extract.Dynamic).Kind));
        CodeGraphContract.Signed(new RazorExtractor(), extract, "Shared/Go.razor");
        Assert.Equal(["csharp:Shared.Go.Start()"], alone.Dynamic.Select(mark => mark.Node?.Whole()));
        Assert.Equal([.. alone.Dynamic.Select(mark => mark with { Node = "razor:Shared.Go.Start()" })], extract.Dynamic);
        Assert.Equal(alone.Scopes, extract.Scopes);
    }

    /// <summary>
    /// An <c>@inject</c> declares a property of the component, of the type it is given - a reference of that type, no use
    /// of it.
    /// </summary>
    [Fact]
    public void AnInjectedService_IsAPropertyOfTheComponent()
    {
        var extract = Read("Shared/Checkout.razor", """
            @inject CartService Carts
            <Summary Total="@Carts.Total" />
            @code {
                private void Pay()
                {
                    Carts.Add(1);
                }
            }
            """);

        var carts = Assert.Single(extract.Nodes, node => node.Id == "razor:Shared.Checkout.Carts");

        Assert.Equal(("property", 1, 1), (carts.SubKind, carts.Start, carts.End));
        Assert.Equal([(CodeEdgeKinds.References, "CartService")], extract.References.Where(reference => reference.From == "razor:Shared.Checkout.Carts").Select(reference => (reference.Kind, reference.Name)));
    }

    /// <summary>
    /// The C# of a <c>@{ }</c> block and of a statement's body is no markup: a type argument, a cast and a comparison
    /// written without spaces open no element, so none is an instantiates and none holds the markup after it; the elements
    /// a statement's body switches to are markup, read where they stand, and what follows reads the member it names.
    /// </summary>
    [Fact]
    public void TheCSharpOfABlockAndOfAStatementsBody_IsNoMarkup()
    {
        var extract = Read("Shared/Taxes.razor", """
            @{
                var items = (IEnumerable<CartItem>)Lines;
            }
            @foreach (var item in items)
            {
                var taxes = new List<Tax>();
                for (var at = 0; at<Count; at++) { }
                <Cell Value="@item" />
            }
            <Cell Value="@context" />
            @code { private string context = ""; private int Count; private object Lines = 1; }
            """);

        Assert.Equal(
            [
                ("IEnumerable`1", CodeEdgeKinds.References, 2), ("CartItem", CodeEdgeKinds.References, 2),
                ("Lines", CodeEdgeKinds.Uses, 2), ("items", CodeEdgeKinds.Uses, 4), ("List`1", CodeEdgeKinds.Instantiates, 6), ("Tax", CodeEdgeKinds.References, 6), ("Count", CodeEdgeKinds.Uses, 7), ("item", CodeEdgeKinds.Uses, 8), ("context", CodeEdgeKinds.Uses, 10),
            ],
            extract.References.Where(reference => reference.From == "razor:Shared.Taxes").Select(reference => (reference.Name, reference.Kind, reference.Line)));
    }

    /// <summary>
    /// An expression written <c>@( )</c> in an attribute's value is read as its bare form is: a directive attribute's an
    /// arrow function's call, another attribute's a use of what it reads.
    /// </summary>
    [Fact]
    public void AnExpressionInAnAttributesValue_IsReadAsItsBareFormIs()
    {
        var extract = Read("Shared/Expr.razor", """
            <button @onclick="() => Pay(1)">a</button>
            <button @onclick="@(() => Pay(2))">b</button>
            <Row Value="@(Total)" />
            <Row Value="@Total" />
            @code {
                private void Pay(int n) {}
                private int Total;
            }
            """);

        Assert.Equal(
            [(CodeEdgeKinds.Calls, "Pay", 1, (int?)1), (CodeEdgeKinds.Calls, "Pay", 2, 1), (CodeEdgeKinds.Uses, "Total", 3, null), (CodeEdgeKinds.Uses, "Total", 4, null)],
            extract.References.Where(reference => reference.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Uses).Select(reference => (reference.Kind, reference.Name, reference.Line, reference.Arity)));
    }

    /// <summary>
    /// A view's expressions are its code - <c>@Model.Name</c> a use of the model's member, in an element's attribute, an
    /// <c>@:</c> line and a statement's markup alike, and a name read by itself one of its own class's - and what is text
    /// is none: an address's <c>@</c>, an <c>@@</c>, <c>&lt;text&gt;</c>'s words; a string its code writes is a literal of
    /// the view's.
    /// </summary>
    [Fact]
    public void AViewsExpressions_AreItsCode_AndItsTextIsNone()
    {
        var extract = Read("Views/Home/Index.cshtml", """
            @model ShopModel
            @{
                ViewData["Title"] = "Home";
            }
            <p>Mail us at sales@example.com or @@handle</p>
            @if (Model.Show)
            {
                <Widget Value="@Model.Name" />
                @:Plain text @Model.Total
                <text>More <b>words</b></text>
            }
            """);

        Assert.Equal(
            [("ViewData", 3), ("Show", 6), ("Model", 6), ("Name", 8), ("Model", 8), ("Total", 9), ("Model", 9)],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Uses).Select(reference => (reference.Name, reference.Line)));
        Assert.Equal([("Title", 3), ("Home", 3)], LiteralRow.Of(extract).Select(literal => (literal.Value, literal.Line)));
    }

    /// <summary>
    /// A page's route is a string its class is given, a layout a type it names, an <c>@attribute</c> an attribute of its
    /// class, and a generic component's class is generic by its <c>@typeparam</c>s - named as the C# reader names a generic
    /// type, by its count of them, so its members are the class's own.
    /// </summary>
    [Fact]
    public void ARouteALayoutAnAttributeAndTypeParameters_AreTheClasss()
    {
        var extract = Read("Shared/Grid.razor", """
            @page "/items/{id:int}"
            @layout MainLayout
            @typeparam TItem where TItem : class
            @attribute [Authorize]
            <p>@Selected</p>
            @code {
                [Parameter] public TItem? Selected { get; set; }
            }
            """);
        var component = Assert.Single(extract.Nodes, node => node.SubKind == "component");

        Assert.Equal(("razor:Shared.Grid`1", "Grid", "Shared.Grid`1"), (component.Id, component.Name, component.Qualified));
        Assert.Equal("razor:Shared.Grid`1", Assert.Single(extract.Nodes, node => node.Name == "Selected").Parent);
        Assert.Equal(
            [(CodeEdgeKinds.References, "AuthorizeAttribute", 4), (CodeEdgeKinds.Uses, "Selected", 5)],
            extract.References.Where(reference => reference.From == component.Id).Select(reference => (reference.Kind, reference.Name, reference.Line)));
        Assert.Equal([("/items/{id:int}", 1, component.Id.Whole())], LiteralRow.Of(extract).Select(literal => (literal.Value, literal.Line, literal.Node)));
    }

    /// <summary>
    /// A file's type is over every line of it - its markup is its code as much as what its blocks declare - and so is the
    /// namespace that holds it: a component's and a view's, whether or not it declares a member.
    /// </summary>
    [Fact]
    public void AFilesType_IsOverEveryLineOfIt()
    {
        Assert.Equal(
            [("razor:Shared", 1, 5, null), ("razor:Shared.Go", 1, 5, "component"), ("razor:Shared.Go.Start()", 3, 3, "method")],
            Nodes("Shared/Go.razor", "<h1>Go</h1>\n@code {\n    void Start() { }\n}\n<p>End</p>\n"));
        Assert.Equal(
            [("razor:Views", 1, 5, null), ("razor:Views.Go", 1, 5, "view"), ("razor:Views.Go.Start()", 3, 3, "method")],
            Nodes("Views/Go.cshtml", "<h1>Go</h1>\n@functions {\n    void Start() { }\n}\n<p>End</p>\n"));
        Assert.Equal(
            [("razor:Views", 1, 2, null), ("razor:Views.Plain", 1, 2, "view")],
            Nodes("Views/Plain.cshtml", "<h1>Plain</h1>\n<p>End</p>\n"));
        Assert.Equal([("razor:Plain", 1, 1, "view")], Nodes("Plain.cshtml", "<h1>Plain</h1>\n"));

        static IEnumerable<(string, int, int, string?)> Nodes(string path, string text)
        {
            var extract = Read(path, text);

            Assert.Null(extract.Problem("razor", CodeFileText.Lines(text).Count));
            return extract.Nodes.Select(node => (node.Id.Whole(), node.Start, node.End, node.SubKind));
        }
    }

    /// <summary>
    /// The help says what renders a view by a convention, and the addresses it does not read, before all else, and what the C#
    /// reader does not see last: every limit of its reading of syntax alone, which is how a view's C# is read - no compiler
    /// binds it, so none of the limits a compiler-bound C# file is spared of is spared here.
    /// </summary>
    [Fact]
    public void TheHelp_SaysWhatRendersAViewByAConvention_AndWhatTheCSharpReaderDoesNotSee()
        => Assert.Equal(
            ["found-views", "other-addresses", "unknown-tags", "dynamic-members", "huge-files", .. CSharpExtractor.CodeUnseen.Select(limit => limit.Name)],
            Extractor.Help.DoesNotSee.Select(limit => limit.Name));

    /// <summary>
    /// Each file an element's address names is a path looked for anywhere - the <c>~</c> Razor takes off its beginning left
    /// out - with what its value's code gives not seen, in either quote: one whose beginning, or a folder of it, code gives
    /// may be a file of its names below any folder, a doubt where it is written; an address whose last name has no extension
    /// is a route and none, but where an element loads or shows what code names, and one of another host is none.
    /// </summary>
    [Fact]
    public void AFileAnAddressNames_IsAPath_WithItsCodeNotSeen()
    {
        const string Text = """
            <link rel="stylesheet" href="~/css/site.css?v=1" />
            <script src="js/site.js"></script>
            <img src="@(Root)/img/logo.png" srcset="~/img/a.png 1x, /img/b.png 2x" />
            <img src="~/img/@name" alt="@name" />
            <script src="@Model.Script"></script>
            <a href="~/files/terms.pdf">Terms</a>
            <a href="/cart/@item">Item</a>
            <a asp-page="/Index" href="/cart">Cart</a>
            <a href="https://example.com/a.pdf">Out</a>
            <a title="@name" href='/@Model.Id/terms.txt'>Quoted</a>
            <img src=/img/plain.png>
            <Picture Source="img/picture.png" />
            """;

        Assert.Equal(Paths("razor:Views.Cart"), Read("Views/Cart.cshtml", Text).Paths);
        Assert.Equal(Paths("razor:Shared.Cart"), Read("Shared/Cart.razor", Text).Paths);

        static ExtractPath[] Paths(string node) =>
        [
            new("css/site.css", 1) { Node = node },
            new("js/site.js", 2) { Node = node },
            new("img/logo.png", 3) { Node = node, Open = true },
            new("img/a.png", 3) { Node = node },
            new("img/b.png", 3) { Node = node },
            new("img", 4) { Node = node, Within = "**" },
            new("files/terms.pdf", 6) { Node = node },
            new("terms.txt", 10) { Node = node, Open = true },
            new("img/plain.png", 11) { Node = node },
        ];
    }

    /// <summary>
    /// A character the markup writes that is a mark to what reads a path's text is none, whether or not code stands beside
    /// it: an address that holds one names no file, and begins nowhere of its own.
    /// </summary>
    [Fact]
    public void ACharacterThatIsAPathsMark_IsNoMarkInAnAddress()
    {
        var extract = Read("Views/Cart.cshtml", """
            <img src="#/a.png" />
            <img src="a/~/a.png" />
            <img src="@name#/b/b.png" />
            <img src="@name/b/~b.png" />
            <img src='/c/~/c.png' alt="@name" />
            <img src="d/~@name/d.png" />
            <img src="e/e.png" />
            """.Replace('#', (char)2).Replace('~', (char)1));

        Assert.Equal([new ExtractPath("e/e.png", 7) { Node = "razor:Views.Cart" }], extract.Paths);
    }

    /// <summary>
    /// The paths a file's code makes are read as the C# reader reads them, on their own lines, after those its markup
    /// names: a member's its own, those of the code its markup holds the view's, each string part of one.
    /// </summary>
    [Fact]
    public void APathTheCodeMakes_IsHeldByTheNodeItsCodeIsOf()
    {
        var extract = Read("Views/Cart.cshtml", """
            @{
                var read = Path.Combine("data", "a.json");
            }
            <img src="~/img/logo.png" />
            <p>@File.ReadAllText("notes/" + name)</p>
            @functions {
                string Made() => "data/" + "b.json";
            }
            """);

        Assert.Equal(
            [
                new ExtractPath("img/logo.png", 4) { Node = "razor:Views.Cart" },
                new ExtractPath("data/a.json", 2) { Node = "razor:Views.Cart" },
                new ExtractPath("notes", 5) { Node = "razor:Views.Cart", Within = "**" },
                new ExtractPath("data/b.json", 7) { Node = "razor:Views.Cart.Made()" },
            ],
            extract.Paths);
        Assert.Equal(
            [("data", true), ("a.json", true), ("notes/", true), ("data/", true), ("b.json", true)],
            (extract.Literals ?? []).SelectMany(literal => literal.Places.Select(place => (literal.Value, place.Joined))));
    }

    /// <summary>
    /// The walk that reads where Razor's code and markup are holds what is open on a stack of its own, so markup nested
    /// deeper than any thread's stack - twenty thousand elements inside a statement's block, read on a thread with a small
    /// stack - is read whole: the expression inside them is the component's code, on its line.
    /// </summary>
    [Fact]
    public void MarkupNestedDeeperThanAStack_IsReadWhole()
    {
        const int Depth = 20_000;
        var text = $"@if (shown)\n{{\n{string.Concat(Enumerable.Repeat("<div>", Depth))}\n<b>@deep</b>\n{string.Concat(Enumerable.Repeat("</div>", Depth))}\n}}\n";
        FileExtract? extract = null;
        var reading = TestThread.Start(() => extract = Read("Shared/Deep.razor", text), 256 * 1024);

        Assert.True(reading.Join(TimeSpan.FromMinutes(2)), "the deep file was not read in two minutes");

        Assert.Equal(
            [("shown", 1), ("deep", 4)],
            extract!.References.Where(reference => reference.Kind == CodeEdgeKinds.Uses).Select(reference => (reference.Name, reference.Line)));
    }

    private static FileExtract Read(string path, string text) => new RazorExtractor().Extract(new CodeFileInput(path, text));
}
