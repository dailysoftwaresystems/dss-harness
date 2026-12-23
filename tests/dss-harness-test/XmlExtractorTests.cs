using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>An XML data file, held to the contract's kit, and the rules of its own the kit does not name.</summary>
public sealed class XmlExtractorTests : CodeGraphExtractorContractTests<XmlExtractor>
{
    private const string Props = """
        <Project>
          <PropertyGroup>
            <OutputPath>bin</OutputPath>
            <TargetFramework>net9.0</TargetFramework>
          </PropertyGroup>
          <ItemGroup>
            <Compile Include="src" />
          </ItemGroup>
        </Project>
        """;

    private const string Common = """
        <Project>
          <PropertyGroup>
            <OutputPath>bin</OutputPath>
          </PropertyGroup>
        </Project>
        """;

    private const string Config = """
        <configuration>
          <appSettings>
            <add key="Main" value="one" />
            <add key="Other" value="two" />
          </appSettings>
          <connectionStrings>
            <add name="Orders" connectionString="Server=db;Database=orders" />
          </connectionStrings>
          <mySection>
            <add key="Custom" value="three" />
          </mySection>
        </configuration>
        """;

    private const string Resx = """
        <root>
          <resheader name="resmimetype">
            <value>text/microsoft-resx</value>
          </resheader>
          <data name="Greeting" xml:space="preserve">
            <value>Hello</value>
          </data>
          <data name="Farewell">
            <value>Bye</value>
          </data>
        </root>
        """;

    private const string Xaml = """
        <UserControl x:Class="Shop.Cart"
            xmlns="http://schemas.microsoft.com/winfx/2009/xaml"
            xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
          <StackPanel x:Name="Root">
            <Button x:Name="Checkout" />
          </StackPanel>
        </UserControl>
        """;

    private const string Plain = """<list><item id="one" /><item id="two" note="skipped" /></list>""";

    private const string Manifest = """<assembly manifestVersion="1.0" />""";

    private const string Nuspec = """<package><metadata id="billing" version="1.0" /></package>""";

    private const string Axaml = """<Window xmlns="https://github.com/avaloniaui" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Class="Shop.Main"><Button x:Name="Go" /></Window>""";

    private const string Order = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
          <xs:include schemaLocation="money.xsd" />
          <xs:element name="order" />
        </xs:schema>
        """;

    private const string Sheet = """
        <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
          <xsl:import href="base.xslt" />
        </xsl:stylesheet>
        """;

    private const string Service = """
        <definitions xmlns="http://schemas.xmlsoap.org/wsdl/" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
          <types><xsd:schema><xsd:import namespace="urn:shop" schemaLocation="../schemas/order.xsd" /></xsd:schema></types>
        </definitions>
        """;

    private const string Installer = """
        <?include Variables.wxi ?>
        <Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">
          <File Source="$(var.Views)\Views\Cart.xaml" />
        </Wix>
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("Directory.Build.props", Props)
        {
            Nodes =
            [
                new("xml:Directory.Build.props#Project", CodeNodeKinds.Section, (1, 9)),
                new("xml:Directory.Build.props#OutputPath", CodeNodeKinds.Member, (3, 3)),
                new("xml:Directory.Build.props#TargetFramework", CodeNodeKinds.Member, (4, 4)),
            ],
        },
        new("common.targets", Common)
        {
            Nodes = [new("xml:common.targets#OutputPath", CodeNodeKinds.Member, (3, 3))],
        },
        new("app.config", Config)
        {
            Nodes =
            [
                new("xml:app.config#appSettings.Main", CodeNodeKinds.Member, (3, 3)),
                new("xml:app.config#appSettings.Other", CodeNodeKinds.Member, (4, 4)),
                new("xml:app.config#connectionStrings.Orders", CodeNodeKinds.Member, (7, 7)),
                new("xml:app.config#configuration/mySection/add/Custom", CodeNodeKinds.Member, (10, 10)),
            ],
        },
        new("Strings.resx", Resx)
        {
            Nodes =
            [
                new("xml:Strings.resx#root/resheader/resmimetype", CodeNodeKinds.Member, (2, 4)),
                new("xml:Strings.resx#Greeting", CodeNodeKinds.Member, (5, 7)),
                new("xml:Strings.resx#Farewell", CodeNodeKinds.Member, (8, 10)),
            ],
        },
        new("Views/Cart.xaml", Xaml)
        {
            Nodes =
            [
                new("xml:Shop.Cart", CodeNodeKinds.Type, (1, 7)),
                new("xml:Shop.Cart.Root", CodeNodeKinds.Member, (4, 6)),
                new("xml:Shop.Cart.Checkout", CodeNodeKinds.Member, (5, 5)),
            ],
        },
        new("list.xml", Plain)
        {
            Nodes =
            [
                new("xml:list.xml#list", CodeNodeKinds.Section, (1, 1)),
                new("xml:list.xml#list/item/one", CodeNodeKinds.Member, (1, 1)),
                new("xml:list.xml#list/item/two", CodeNodeKinds.Member, (1, 1)),
            ],
        },
        new("app.manifest", Manifest),
        new("billing.nuspec", Nuspec),
        new("Views/Main.axaml", Axaml)
        {
            Nodes =
            [
                new("xml:Shop.Main", CodeNodeKinds.Type, (1, 1)),
                new("xml:Shop.Main.Go", CodeNodeKinds.Member, (1, 1)),
            ],
        },
        new("schemas/order.xsd", Order)
        {
            Nodes = [new("xml:schemas/order.xsd#schema/element/order", CodeNodeKinds.Member, (3, 3))],
            Edges = [new("file:schemas/order.xsd", "file:schemas/money.xsd", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact)],
        },
        new("schemas/money.xsd", """<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" />"""),
        new("schemas/order.rng", """<grammar xmlns="http://relaxng.org/ns/structure/1.0"><include href="money.rng" /></grammar>"""),
        new("sheets/order.xsl", Sheet)
        {
            Edges = [new("file:sheets/order.xsl", "file:sheets/base.xslt", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact)],
        },
        new("sheets/base.xslt", """<xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" />"""),
        new("service/shop.wsdl", Service)
        {
            Edges = [new("file:service/shop.wsdl", "file:schemas/order.xsd", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact)],
        },
        new("setup/Product.wxs", Installer)
        {
            Edges =
            [
                new("file:setup/Product.wxs", "file:setup/Variables.wxi", CodeEdgeKinds.Reads, 1, CodeConfidences.Unique),
                new("file:setup/Product.wxs", "file:Views/Cart.xaml", CodeEdgeKinds.Reads, 3, CodeConfidences.Doubted),
            ],
        },
        new("setup/Variables.wxi", """<Include><?define Views = ".." ?></Include>"""),
        new("web.config", Web)
        {
            Nodes = [new("xml:web.config#appSettings[\"Serilog.MinimumLevel\"]", CodeNodeKinds.Member, (3, 3))],
        },
        new("Form1.resx", Form)
        {
            Nodes =
            [
                new("xml:Form1.resx#[\"button1.Text\"]", CodeNodeKinds.Member, (2, 4)),
                new("xml:Form1.resx#[\"Line\\nBreak\"]", CodeNodeKinds.Member, (5, 7)),
            ],
        },
        new("phpunit.xml.dist", "<phpunit bootstrap=\"tests/bootstrap.php\">\n  <testsuites>\n    <testsuite name=\"unit\">\n      <directory>tests</directory>\n    </testsuite>\n  </testsuites>\n</phpunit>\n")
        {
            Nodes = [new("xml:phpunit.xml.dist#phpunit", CodeNodeKinds.Section)],
        },

        // A PHPUnit configuration the reader stops in - a DOCTYPE it refuses - so a change of what it says of such a stop is
        // a change of its stored extract.
        new("legacy/phpunit.xml", "<?xml version=\"1.0\"?>\n<!DOCTYPE phpunit>\n<phpunit bootstrap=\"tests/bootstrap.php\">\n</phpunit>\n"),
    ];

    /// <summary>A configuration file whose appSettings hold a key with a dot of its own beside one with a colon of its own.</summary>
    private const string Web = """
        <configuration>
          <appSettings>
            <add key="Serilog.MinimumLevel" value="Information" />
            <add key="webpages:Version" value="3.0.0.0" />
          </appSettings>
        </configuration>
        """;

    /// <summary>A <c>.resx</c> whose names hold a dot and a line break, each as .NET's resources name a string.</summary>
    private const string Form = """
        <root>
          <data name="button1.Text" xml:space="preserve">
            <value>OK</value>
          </data>
          <data name="Line&#10;Break">
            <value>x</value>
          </data>
        </root>
        """;

    /// <summary>
    /// A <c>.props</c> or <c>.targets</c> file's <c>PropertyGroup</c> children are keys named by the property they are,
    /// its <c>Import Project</c> an import of the file it names, and MSBuild's projects keep their own extractor.
    /// </summary>
    [Fact]
    public void APropsPropertyGroupsChildrenAreKeys_AndItsImportNamesAFile()
    {
        var extract = Read("Directory.Build.props", Props);
        var property = Assert.Single(extract.Nodes, node => node.Id == "xml:Directory.Build.props#OutputPath");

        Assert.Equal(("OutputPath", "key", "bin"), (property.Name, property.SubKind, property.Summary));
        Assert.Equal("msbuild", CodeGraphExtractors.OfThisBuild.Route("app.csproj", string.Empty).Extractor?.Language);

        var importing = Read("imports.props", "<Project>\n  <Import Project=\"common.props\" />\n</Project>\n");

        Assert.Equal([("common.props", 2)], importing.Imports.Select(import => (import.Target, import.Line)));
        Assert.All(importing.Imports, import => Assert.Equal(CodeImportForms.Relative, import.Form));
    }

    /// <summary>An element with an id-like attribute - name, key, id, x:Name - is an element node named by it; one with none is no node of its own.</summary>
    [Fact]
    public void AnElementWithAnIdLikeAttributeIsAnElementNode_AndOneWithNoneIsNoNodeOfItsOwn()
    {
        var extract = Read("app.config", Config);
        var custom = Assert.Single(extract.Nodes, node => node.Id == "xml:app.config#configuration/mySection/add/Custom");

        Assert.Equal(("Custom", "element"), (custom.Name, custom.SubKind));
        Assert.Equal("xml:app.config#configuration", custom.Parent!.Whole());
        Assert.DoesNotContain(extract.Nodes, node => node.Name == "appSettings");

        var plain = Read("list.xml", Plain);

        Assert.Equal(3, plain.Nodes.Count);
        Assert.DoesNotContain(plain.Nodes, node => node.Name == "skipped");
    }

    /// <summary>
    /// A <c>.config</c>'s <c>appSettings</c> <c>&lt;add key&gt;</c> and <c>connectionStrings</c> <c>&lt;add name&gt;</c>
    /// are keys named by the key they are, inside the section they are read from, their value or connection string as their
    /// summary - and a string of a key's name, <c>AppSettings["Main"]</c>, is joined to none: no read there binds the file to a
    /// type, and a key is joined to nothing by a name alone.
    /// </summary>
    [Fact]
    public void AConfigsAppSettingsAndConnectionStrings_AreKeys_WhichAStringOfTheirNameIsJoinedToNone()
    {
        var extract = Read("app.config", Config);

        Assert.Equal(
            [
                ("xml:app.config#appSettings.Main", "Main", "appSettings.Main", "one", "xml:app.config#configuration"),
                ("xml:app.config#appSettings.Other", "Other", "appSettings.Other", "two", "xml:app.config#configuration"),
                ("xml:app.config#connectionStrings.Orders", "Orders", "connectionStrings.Orders", "Server=db;Database=orders", "xml:app.config#configuration"),
            ],
            extract.Nodes.Where(node => node.SubKind == CodeSubKinds.Key).Select(node => (node.Id, node.Name, node.Qualified, node.Summary, node.Parent)));

        const string Reader = """
            using System.Configuration;

            namespace Shop;

            public static class Settings
            {
                public static string Main() => ConfigurationManager.AppSettings["Main"];

                public static string Orders() => ConfigurationManager.ConnectionStrings["Orders"].ConnectionString;
            }
            """;
        var code = new CSharpExtractor().Extract(new CodeFileInput("src/Settings.cs", Reader));
        var linked = CodeGraphLinker.Link([new CodeGraphFile("app.config", "xml", extract), new CodeGraphFile("src/Settings.cs", "csharp", code)], TreeRoots.Any);

        Assert.DoesNotContain(linked.Edges, edge => edge.Kind == CodeEdgeKinds.Uses && edge.To.StartsWith("xml:", StringComparison.Ordinal));
    }

    /// <summary>
    /// A <c>.resx</c>'s <c>data name=</c> are keys named by the name they carry, each with the first text it holds as its
    /// summary, character data too; its <c>resheader</c> is an element like any other.
    /// </summary>
    [Fact]
    public void AResxsDataNamesAreKeys()
    {
        var extract = Read("Strings.resx", Resx);
        var greeting = Assert.Single(extract.Nodes, node => node.Id == "xml:Strings.resx#Greeting");

        Assert.Equal(("Greeting", "key", "Hello"), (greeting.Name, greeting.SubKind, greeting.Summary));
        Assert.Equal("resmimetype", Assert.Single(extract.Nodes, node => node.SubKind == "element").Name);
        Assert.Equal("a < b", Read("Strings.resx", "<root><data name=\"a\"><value><![CDATA[a < b]]></value></data></root>").Nodes[^1].Summary);
    }

    /// <summary>
    /// A <c>.xaml</c> root's <c>x:Class</c> makes the root a type marked a part of that C# type, named by it, and each
    /// element it names by <c>x:Name</c> a field of that type, of the element's type - which the code-behind reaches by the
    /// field's name, as it reaches a field of its own; a file with a DTD is refused.
    /// </summary>
    [Fact]
    public void AXamlRootsXClassMakesItAPartOfThatCSharpType_ItsNamedElementsItsFields_AndAFileWithADtdIsRefused()
    {
        var extract = Read("Views/Cart.xaml", Xaml);
        var root = Assert.Single(extract.Nodes, node => node.Id == "xml:Shop.Cart");

        Assert.Equal(("Cart", "Shop.Cart", "view", true), (root.Name, root.Qualified, root.SubKind, root.Part));
        Assert.Equal(
            [
                ("xml:Shop.Cart.Root", "Root", "Shop.Cart.Root", "field", "Shop.Cart", "xml:Shop.Cart", "StackPanel"),
                ("xml:Shop.Cart.Checkout", "Checkout", "Shop.Cart.Checkout", "field", "Shop.Cart", "xml:Shop.Cart", "Button"),
            ],
            extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Member).Select(node => (node.Id.Whole(), node.Name, node.Qualified, node.SubKind, node.Scope, node.Parent, node.ValueType)));

        // A field's names hold its type's as the one before theirs: no more than a dot and its own name each.
        Assert.All(
            extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Member),
            node => Assert.Equal((node.Name.Length + 1, node.Name.Length + 1), (node.Id.Held, node.Qualified.Held)));

        const string CodeBehind = """
            namespace Shop;

            public partial class Cart
            {
                public void Wire()
                {
                    Show(Checkout);
                    this.Root.Focus();
                }

                private static void Show(object shown)
                {
                }
            }
            """;
        var code = new CSharpExtractor().Extract(new CodeFileInput("Views/Cart.xaml.cs", CodeBehind));
        var linked = CodeGraphLinker.Link([new CodeGraphFile("Views/Cart.xaml", "xml", extract), new CodeGraphFile("Views/Cart.xaml.cs", "csharp", code)], TreeRoots.Any);
        var wire = Assert.Single(code.Nodes, node => node.Name == "Wire");

        Assert.Equal(
            [new CodeEdge(wire.Id.Whole(), "xml:Shop.Cart.Checkout", CodeEdgeKinds.Uses, 7, CodeConfidences.Exact), new CodeEdge(wire.Id.Whole(), "xml:Shop.Cart.Root", CodeEdgeKinds.Uses, 8, CodeConfidences.Exact)],
            linked.Edges.Where(edge => edge.From == wire.Id && edge.To.StartsWith("xml:", StringComparison.Ordinal)));

        var refused = Read("doc.xml", "<!DOCTYPE root [<!ENTITY x \"y\">]>\n<root>&x;</root>");

        Assert.Empty(refused.Nodes);
        Assert.Equal([new ExtractDynamic(1, "the file declares a DTD, which is never read, and nothing after it is read", XmlExtractor.RefusedDtd) { Unread = true }], refused.Dynamic);

        // A root whose x:Class names no type - one ending in a dot - is a section, as every other root is.
        Assert.Equal(
            [("xml:Views/Odd.xaml#Window", CodeNodeKinds.Section)],
            Read("Views/Odd.xaml", "<Window x:Class=\"Shop.\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" />").Nodes.Select(node => (node.Id.Whole(), node.Kind)));
    }

    /// <summary>
    /// What a project imports is read as MSBuild reads it: a DTD it declares is read past, the files that names no
    /// reference of it, and a character written by its number is taken; an entity it declares is none, at which MSBuild
    /// loads no more of the file, so the mark there says it stops reading as XML, on the DTD's own line too.
    /// </summary>
    [Theory]
    [InlineData("Directory.Build.props")]
    [InlineData("eng/common.TARGETS")]
    public void AFileAProjectImports_IsReadPastItsDtd(string path)
    {
        const string Declares = "<!DOCTYPE Project SYSTEM \"never.dtd\" [<!ENTITY x \"y\">]>";
        const string Holds = "\n<Project>\n<PropertyGroup><Seen>a&#1;</Seen></PropertyGroup>\n<Import Project=\"more.props\" />\n";
        var whole = Read(path, Declares + Holds + "</Project>");

        Assert.Equal([$"xml:{path}#Project", $"xml:{path}#Seen"], whole.Nodes.Select(node => node.Id.Whole()));
        Assert.Equal(["4: more.props"], ProjectExtracts.Imports(whole.Imports));
        Assert.DoesNotContain(whole.Dynamic, mark => mark.Unread);

        var stopped = Read(path, Declares + Holds + "<Import Project=\"&x;\" />\n<Import Project=\"never.props\" />\n</Project>");

        Assert.Equal(["4: more.props"], ProjectExtracts.Imports(stopped.Imports));
        Assert.Equal([(5, DataNodes.Stop)], stopped.Dynamic.Where(mark => mark.Unread).Select(mark => (mark.Line, mark.Kind)));
        Assert.Equal([(1, DataNodes.Stop)], Read(path, Declares + "<Project>&x;</Project>").Dynamic.Where(mark => mark.Unread).Select(mark => (mark.Line, mark.Kind)));
    }

    /// <summary>
    /// A file that nests a hundred thousand elements deep is read whole, in a moment and on a thread whose stack is a
    /// fraction of what reading it by recursion would take: an element named at the bottom is a node named by its whole
    /// path, and what follows the nesting is read - while an element that names nothing is given no path, so the levels
    /// that name nothing cost no more than their reading.
    /// </summary>
    [Fact]
    public void AFileNestedHoweverDeep_IsReadWhole()
    {
        static string Nested(int depth) => "<root>\n" + string.Concat(Enumerable.Repeat("<a>", depth)) + "<item name=\"inside\" />" + string.Concat(Enumerable.Repeat("</a>", depth)) + "\n<item name=\"after\" />\n</root>\n";

        // Each element read is a step, however deep it nests: linear in the file, never by a clock.
        LinearWork.Holds(depth => () => Read("deep.xml", Nested(depth)), 2_000, "a file nested deep");

        const int Depth = 100_000;
        var text = Nested(Depth);
        var extract = TestThread.Run(() => Read("deep.xml", text), 256 * 1024);

        Assert.Equal(
            ["xml:deep.xml#root", $"xml:deep.xml#root/{string.Join('/', Enumerable.Repeat("a", Depth))}/item/inside", "xml:deep.xml#root/item/after"],
            extract.Nodes.Select(node => node.Id.Whole()));
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>
    /// Every node an XML file gives is one the core holds: an element's long path is whole in its id and in its signature
    /// alike; an id-like attribute of white space names nothing; every element is a node, however many; a line break a
    /// character reference writes is a space in the name of an element, of a view's type and of its fields; and where the
    /// file stops reading as XML, the reader's reason is said, whole whatever of the file it repeats.
    /// </summary>
    [Fact]
    public void EveryNodeAnXmlFileGives_IsOneTheCoreHolds()
    {
        var segment = new string('s', 60);
        var deep = $"<root>{string.Concat(Enumerable.Repeat($"<{segment}>", 5))}<item name=\"x\" /><item name=\"  \" />{string.Concat(Enumerable.Repeat($"</{segment}>", 5))}</root>";
        var extract = Read("long.xml", deep);
        var item = Assert.Single(extract.Nodes, node => node.SubKind == CodeSubKinds.Element);

        Assert.Equal($"root/{string.Join('/', Enumerable.Repeat(segment, 5))}/item/x", item.Qualified);
        Assert.Equal(item.Qualified, item.Signature);
        Assert.Null(extract.WithDigests(deep).Problem("xml", 1));

        var many = $"<root>\n{string.Concat(Enumerable.Range(0, 12_000).Select(at => $"<item name=\"i{at}\" />\n"))}</root>\n";
        var counted = Read("many.xml", many);

        Assert.Equal(["xml:many.xml#root", .. Enumerable.Range(0, 12_000).Select(at => $"xml:many.xml#root/item/i{at}")], counted.Nodes.Select(node => node.Id.Whole()));

        var broken = Read("broken.xml", "<root>\n  <item name=\"a\">\n</root>\n");

        Assert.Equal(["xml:broken.xml#root", "xml:broken.xml#root/item/a"], broken.Nodes.Select(node => node.Id.Whole()));
        Assert.Equal([new ExtractDynamic(3, "the file stops reading as XML here (The 'item' start tag on line 2 position 4 does not match the end tag of 'root'), and nothing after it is read", DataNodes.Stop) { Unread = true }], broken.Dynamic);

        var cut = $"<root>{(char)0xDC00}</root>";
        var unread = Read("cut.xml", cut);

        Assert.Contains($"'{(char)0xFFFD}'", Assert.Single(unread.Dynamic).Why, StringComparison.Ordinal);
        Assert.Null(unread.WithDigests(cut).Problem("xml", 1));

        const string Lines = "<Window x:Class=\"Shop.Ma&#10;in\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"><Button x:Name=\"a&#13;&#10;b\" /></Window>";
        const string Named = "<root><item name=\"a&#10;b\" /></root>";

        Assert.Equal(["xml:Shop.Ma in", "xml:Shop.Ma in.a b"], Read("Views/Main.xaml", Lines).Nodes.Select(node => node.Id.Whole()));
        Assert.Null(Read("Views/Main.xaml", Lines).WithDigests(Lines).Problem("xml", 1));
        Assert.Equal(["xml:named.xml#root", "xml:named.xml#root/item/a b"], Read("named.xml", Named).Nodes.Select(node => node.Id.Whole()));
        Assert.Null(Read("named.xml", Named).WithDigests(Named).Problem("xml", 1));
    }

    /// <summary>
    /// A configuration file's key or a <c>.resx</c>'s name holding a dot is one place of its path, quoted in brackets and
    /// written by the one owner of the join - which the XML reader once bypassed, so <c>Serilog.MinimumLevel</c> under
    /// <c>appSettings</c> read as three places, and a name holding a line break, as .NET's resources write one, made an
    /// extract the core refused. A string reading the key by its name is joined to none, as no read binds the file to a type.
    /// </summary>
    [Fact]
    public void AConfigKeyOrAResxNameHoldingADotOrALineBreak_IsOnePlaceQuotedInBrackets_AndAStringOfItsNameIsJoinedToNone()
    {
        var config = Read("web.config", Web);
        var resx = Read("Form1.resx", Form);

        Assert.Equal(
            [
                ("xml:web.config#appSettings[\"Serilog.MinimumLevel\"]", "Serilog.MinimumLevel", "appSettings[\"Serilog.MinimumLevel\"]", "Information", "xml:web.config#configuration"),
                ("xml:web.config#appSettings.webpages:Version", "webpages:Version", "appSettings.webpages:Version", "3.0.0.0", "xml:web.config#configuration"),
            ],
            config.Nodes.Where(node => node.SubKind == CodeSubKinds.Key).Select(node => (node.Id.Whole(), node.Name, node.Qualified.Whole(), node.Summary, node.Parent?.Whole())));

        Assert.Equal(
            [
                ("xml:Form1.resx#[\"button1.Text\"]", "button1.Text", "[\"button1.Text\"]", "OK"),
                ("xml:Form1.resx#[\"Line\\nBreak\"]", "[\"Line\\nBreak\"]", "[\"Line\\nBreak\"]", "x"),
            ],
            resx.Nodes.Where(node => node.SubKind == CodeSubKinds.Key).Select(node => (node.Id.Whole(), node.Name, node.Qualified.Whole(), node.Summary)));

        Assert.Null(resx.WithDigests(Form).Problem("xml", CodeFileText.Lines(Form).Count));

        const string Logs = """
            using System.Configuration;

            namespace Shop;

            public static class Logs
            {
                public static string Level() => ConfigurationManager.AppSettings["Serilog.MinimumLevel"];

                public static string Ok() => Resources.ResourceManager.GetString("button1.Text");
            }
            """;
        var code = new CSharpExtractor().Extract(new CodeFileInput("src/Logs.cs", Logs));
        var linked = CodeGraphLinker.Link([new CodeGraphFile("web.config", "xml", config), new CodeGraphFile("Form1.resx", "xml", resx), new CodeGraphFile("src/Logs.cs", "csharp", code)], TreeRoots.Any);

        Assert.DoesNotContain(linked.Edges, edge => edge.Kind == CodeEdgeKinds.Uses && edge.To.StartsWith("xml:", StringComparison.Ordinal));
    }

    /// <summary>
    /// The help says the paths a config's keys are named by - the dotted places, and a key whose own name holds a dot
    /// quoted in brackets - so a later wording change to them is held as the extract is.
    /// </summary>
    [Fact]
    public void TheHelp_SaysThePathsAConfigsKeysAreNamedBy()
    {
        Assert.Contains(
            "(appSettings.Timeout, connectionStrings.Main, a key holding a dot quoted in brackets: appSettings[\"Serilog.MinimumLevel\"])",
            new XmlExtractor().Help.Reads,
            StringComparison.Ordinal);
    }

    private static FileExtract Read(string path, string text) => new XmlExtractor().Extract(new CodeFileInput(path, text));
}
