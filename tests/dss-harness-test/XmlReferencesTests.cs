using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>The files an XML file refers to: by what its elements' namespaces define, by what its own format does, and by its document type.</summary>
public sealed class XmlReferencesTests
{
    /// <summary>
    /// The style sheet an instruction names, the schemas an element says it is written by - each after its namespace - and
    /// what an inclusion includes are imports of the files beside this one, on the line of the instruction or the element;
    /// one that begins with a separator is looked for anywhere, where its extension says it is a file. Another host's, an
    /// inclusion of no namespace's and an instruction of another name are none.
    /// </summary>
    [Fact]
    public void AnInstruction_AnInclusion_AndTheSchemasAnElementGives_AreImports()
    {
        var extract = Read("docs/page.xml", """
            <?xml version="1.0"?>
            <?xml-stylesheet type="text/xsl" href='style/page.xsl'?>
            <?other href="never.xsl"?>
            <root xmlns:xi="http://www.w3.org/2001/XInclude"
                  xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
                  xsi:noNamespaceSchemaLocation="root.xsd"
                  xsi:schemaLocation="never a.xsd
                                      urn:b https://example.com/b.xsd urn:c schemas/c.xsd urn:d">
              <xi:include href="part.xml#top" parse="xml" />
              <include href="never.xml" schemaLocation="never.xsd" />
              <xi:include href="/shared/whole.xml" />
              <xi:include href="/route" />
              <xi:include href="" />
            </root>
            """);

        Assert.Equal([("style/page.xsl", 2), ("a.xsd", 4), ("schemas/c.xsd", 4), ("root.xsd", 4), ("part.xml", 9)], Files(extract));
        Assert.Equal([new ExtractPath("shared/whole.xml", 11)], extract.Paths);
    }

    /// <summary>Each element whose namespace makes it refer to another file does so by the one attribute that names it, and one of no namespace by none.</summary>
    [Theory]
    [InlineData("http://www.w3.org/2001/XInclude", "include", "href")]
    [InlineData("http://www.w3.org/2001/XMLSchema", "include", "schemaLocation")]
    [InlineData("http://www.w3.org/2001/XMLSchema", "import", "schemaLocation")]
    [InlineData("http://www.w3.org/2001/XMLSchema", "redefine", "schemaLocation")]
    [InlineData("http://www.w3.org/2001/XMLSchema", "override", "schemaLocation")]
    [InlineData("http://www.w3.org/1999/XSL/Transform", "import", "href")]
    [InlineData("http://www.w3.org/1999/XSL/Transform", "include", "href")]
    [InlineData("http://www.w3.org/1999/XSL/Transform", "import-schema", "schema-location")]
    [InlineData("http://schemas.xmlsoap.org/wsdl/", "import", "location")]
    [InlineData("http://www.w3.org/ns/wsdl", "import", "location")]
    [InlineData("http://www.w3.org/ns/wsdl", "include", "location")]
    [InlineData("http://relaxng.org/ns/structure/1.0", "include", "href")]
    [InlineData("http://relaxng.org/ns/structure/1.0", "externalRef", "href")]
    public void AnElementOfItsNamespace_RefersByTheAttributeThatNamesAFile(string space, string element, string attribute)
    {
        var text = $"<r>\n  <x:{element} xmlns:x=\"{space}\" namespace=\"never.xml\" {attribute}=\"../a/b.xml\" />\n  <{element} {attribute}=\"never.xml\" />\n</r>\n";

        Assert.Equal([("../a/b.xml", 2)], Files(Read("c/doc.xml", text)));
    }

    /// <summary>A PHPUnit configuration names what it loads before its tests: its <c>phpunit</c> element's <c>bootstrap</c>, and no other element's.</summary>
    [Fact]
    public void APhpUnitConfiguration_NamesItsBootstrap()
        => Assert.Equal(
            [("tests/bootstrap.php", 1)],
            Files(Read("phpunit.xml", "<phpunit bootstrap=\"tests/bootstrap.php\" colors=\"true\">\n  <testsuites bootstrap=\"never.php\" />\n</phpunit>\n")));

    /// <summary>
    /// A <c>.config</c> names the file a section is kept in and the one its settings go on in, either separator between
    /// their names; a machine's path, another element's <c>file</c> and those attributes in another file name none.
    /// </summary>
    [Fact]
    public void AConfiguration_NamesTheFilesItsSectionsAreKeptIn()
    {
        const string Text = """
            <configuration>
              <connectionStrings configSource="connections.config" />
              <appSettings file="..\shared\settings.config" />
              <other file="never.config" />
              <logging configSource="C:\never.config" />
              <tracing configSource="\never.config" />
            </configuration>
            """;

        Assert.Equal([("connections.config", 2), ("../shared/settings.config", 3)], Files(Read("web/Web.config", Text)));
        Assert.Null(Read("web/Web.config", Text).Paths);
        Assert.Empty(Files(Read("web/web.xml", Text)));
    }

    /// <summary>
    /// A <c>.nuspec</c> packs what each of its files' sources matches - each a semicolon parts, the separators it begins
    /// with no part of it - from its own folder, a value NuGet puts in one any text. One such a value begins may begin in
    /// any folder: what follows the value is looked for anywhere, and nothing is where that is no name. A <c>file</c>
    /// elsewhere is none.
    /// </summary>
    [Fact]
    public void APackagesDescription_PacksWhatItsSourcesMatch()
    {
        const string Text = """
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <files>
                <file src="bin\$configuration$\*.dll" target="lib" />
                <file src="..\README.md" />
                <file src="content\**\*.json" exclude="never.json" />
                <file target="never.txt" />
                <file src="$OutputPath$\**" target="lib" />
                <file src="$bin$\**\*.*" /><file src="$id$.dll" />
                <file src="$bin$\Shop.dll" /><file src="\$bin$\lib\*.xml" />
                <file src=" a.txt ; $bin$\b.txt;; docs\$version$\*.md; " />
              </files>
              <metadata><file src="never.txt" /></metadata>
            </package>
            """;

        Assert.Equal(
            [
                new ExtractPath("bin", 3) { Beside = true, Within = "**/*.dll" },
                new ExtractPath("../README.md", 4) { Beside = true },
                new ExtractPath("content", 5) { Beside = true, Within = "**/*.json" },
                new ExtractPath("Shop.dll", 9) { Open = true },
                new ExtractPath("lib", 9) { Open = true, Within = "*.xml" },
                new ExtractPath("a.txt", 10) { Beside = true },
                new ExtractPath("b.txt", 10) { Open = true },
                new ExtractPath("docs", 10) { Beside = true, Within = "**/*.md" },
            ],
            Read("src/shop.nuspec", Text).Paths);
        Assert.Empty(Files(Read("src/shop.nuspec", Text)));
        Assert.Null(Read("src/shop.xml", Text).Paths);
    }

    /// <summary>
    /// A <c>.resx</c> names the file a resource is kept in, in quotes or none, before what it is: its value is all the text
    /// it holds, character data among it, up to where the file stops being read. A text that reads as one, and a machine's
    /// path, name none.
    /// </summary>
    [Fact]
    public void AResource_NamesTheFileItIsKeptIn()
    {
        const string Text = """
            <root>
              <data name="Logo" type="System.Resources.ResXFileRef, System.Windows.Forms">
                <value>..\images\logo.png;System.Drawing.Bitmap, System.Drawing</value>
                <comment>never.png;x</comment>
              </data>
              <data name="Text" type="System.Resources.ResXFileRef">
                <value>"texts\a;b.txt";System.String, mscorlib;utf-8</value>
              </data>
              <data name="Path"><value>never\path.txt;x</value></data>
              <data name="Machine" type="System.Resources.ResXFileRef"><value>C:\never.txt;x</value></data>
              <data name="Whole" type="System.Resources.ResXFileRef"><value><![CDATA[..\images\whole.png;System.Drawing.Bitmap]]></value></data>
              <data name="Mixed" type="System.Resources.ResXFileRef">
                <value>..\images\<![CDATA[mixed.png]]>;System.Drawing.Bitmap</value>
              </data>
            </root>
            """;

        Assert.Equal([("../images/logo.png", 3), ("texts/a;b.txt", 7), ("../images/whole.png", 11), ("../images/mixed.png", 13)], Files(Read("res/Strings.resx", Text)));
        Assert.Empty(Files(Read("res/strings.xml", Text)));
        Assert.Equal([("a.png", 3)], Files(Read("res/Strings.resx", "<root>\n<data name=\"a\" type=\"System.Resources.ResXFileRef\">\n<value>a.png;x</wrong>\n")));
    }

    /// <summary>
    /// A view names files that begin wherever its framework says, so each is looked for anywhere: a dictionary's, an
    /// image's, a page's and a window's icon, as a path, a pack address or a platform's own - one of an assembly it names
    /// also below a folder of that name. A markup extension, a web address, a name with no extension, one that holds a
    /// control character and any other attribute name none, nor does a view's attribute in another file.
    /// </summary>
    [Theory]
    [InlineData("Views/Shell.xaml")]
    [InlineData("Views/Shell.axaml")]
    public void AView_NamesItsDictionaries_ItsImages_ItsPages_AndItsIcon(string path)
    {
        const string Text = """
            <Window Icon="/Images/app.ico" StartupUri="Main.xaml">
              <ResourceDictionary Source="Themes/Dark.xaml" />
              <ResourceDictionary Source="/Shop.Common;component/Themes/Light.xaml" />
              <ResourceDictionary Source="pack://application:,,,/Shop.Common;v1.0.0.0;component/Themes/Blue.xaml" />
              <ResourceDictionary Source="pack://application:,,,/Themes/Red.xaml" />
              <Image Source="ms-appx:///Assets/logo.png" />
              <Image Source="avares://Shop/Assets/icon.png" />
              <BitmapImage UriSource="../back.jpg" />
              <ImageBrush ImageSource=" front%20page.jpg " />
              <Hyperlink NavigateUri="Pages/Cart.xaml?id=1#top" />
              <Image Source=" {Binding Never.png}" />
              <Image Source="https://example.com/never.png" />
              <Image Source="never" /><Image Source="%01/never.png" /><Image Source="never/%02/never.png" />
              <TextBlock Text="never.png" />
            </Window>
            """;

        Assert.Equal(
            [
                new ExtractPath("Main.xaml", 1), new ExtractPath("Images/app.ico", 1), new ExtractPath("Themes/Dark.xaml", 2), new ExtractPath("Themes/Light.xaml", 3),
                new ExtractPath("Shop.Common/Themes/Light.xaml", 3), new ExtractPath("Themes/Blue.xaml", 4), new ExtractPath("Shop.Common/Themes/Blue.xaml", 4),
                new ExtractPath("Themes/Red.xaml", 5), new ExtractPath("Assets/logo.png", 6), new ExtractPath("Assets/icon.png", 7), new ExtractPath("Shop/Assets/icon.png", 7),
                new ExtractPath("../back.jpg", 8), new ExtractPath("front page.jpg", 9), new ExtractPath("Pages/Cart.xaml", 10),
            ],
            Read(path, Text).Paths);
        Assert.Empty(Files(Read(path, Text)));
        Assert.Null(Read("Views/Shell.xml", Text).Paths);
    }

    /// <summary>
    /// A WiX file names what it puts in a package from wherever its build begins, a value its compiler or its binder puts
    /// there any text, and what it includes by an instruction; a source that is nothing but such a value, and those
    /// attributes in another file, name none.
    /// </summary>
    [Fact]
    public void AnInstaller_NamesItsSources_AndWhatItIncludes()
    {
        const string Text = """
            <?include Variables.wxi ?>
            <Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">
              <File Source="$(var.BinDir)\app.exe" />
              <File Source="docs\!(loc.Language)\guide.pdf" />
              <Icon SourceFile="icons\app.ico" />
              <Merge SourceFile="never.msm" Source="merge.msm" />
              <File Source="img\$(var.Name)" />
              <Files Source="$(var.Never)" />
              <Directory Source="never" />
            </Wix>
            """;
        IReadOnlyList<ExtractPath> named =
        [
            new("Variables.wxi", 1), new("app.exe", 3) { Open = true }, new("docs", 4) { Within = "**/guide.pdf" }, new("icons/app.ico", 5), new("merge.msm", 6),
            new("img", 7) { Within = "**" },
        ];

        Assert.Equal(named, Read("setup/Product.wxs", Text).Paths);
        Assert.Equal(named, Read("setup/Product.wxi", Text).Paths);
        Assert.Null(Read("setup/Product.xml", Text).Paths);
    }

    /// <summary>
    /// A file with a document type is refused, but for the files that declaration names - its own rest, and each entity's,
    /// the second literal where the first is a public name - each on its line, none of them opened: nothing in a comment,
    /// an instruction, an entity's own text or a notation's public name is one, nor is anything after the declaration, and
    /// one never closed names what it does before its end.
    /// </summary>
    [Fact]
    public void ADocumentType_NamesItsOwnFileAndItsEntities()
    {
        var extract = Read("data/doc.xml", """
            <!DOCTYPE root PUBLIC "-//SHOP//DTD Root//EN" "dtd/root.dtd" [
              <!-- "never.xml" SYSTEM "never.dtd" -->
              <?note SYSTEM "never.pi"?>
              <!ENTITY part SYSTEM "parts/one.xml">
              <!ENTITY % more PUBLIC '-//SHOP//More//EN'
                'more.ent'>
              <!ENTITY logo SYSTEM "logo.gif" NDATA gif>
              <!NOTATION gif PUBLIC "never/gif">
              <!ENTITY text "SYSTEM 'never.txt'">
              <!ENTITY NOSYSTEM "never.txt"> <!ENTITY far SYSTEM "https://example.com/never.ent">
              %more;
            ]>
            <root note=" SYSTEM 'never.xml'"> SYSTEM "never.xml"</root>
            """);

        Assert.Equal([("dtd/root.dtd", 1), ("parts/one.xml", 4), ("more.ent", 6), ("logo.gif", 7)], Files(extract));
        Assert.Equal([new ExtractDynamic(1, "the file declares a DTD, which is never read, and nothing after it is read", XmlExtractor.RefusedDtd) { Unread = true }], extract.Dynamic);
        Assert.Empty(extract.Nodes);

        // It is declared after instructions and comments, whatever they hold, and the mark is on its line.
        var later = Read("doc.xml", "<?xml version=\"1.0\"?> <?note <!DOCTYPE?>\n<!-- <!DOCTYPE root SYSTEM 'never.dtd'>\n--> <!DOCTYPE root SYSTEM 'a.dtd'>\n<root />\n");

        Assert.Equal([("a.dtd", 3)], Files(later));
        Assert.Equal([(3, XmlExtractor.RefusedDtd)], later.Dynamic.Select(mark => (mark.Line, mark.Kind)));
        Assert.Equal([DataNodes.Stop], Read("doc.xml", "<!-- <!DOCTYPE root SYSTEM 'never.dtd'> -->\n").Dynamic.Select(mark => mark.Kind));
        Assert.Equal([("a.ent", 1)], Files(Read("doc.xml", "<!DOCTYPE root [<!ENTITY a SYSTEM 'a.ent'><!ENTITY b SYSTEM 'never")));
        Assert.Empty(Files(Read("doc.xml", "<!DOCTYPE root [<!-- <!ENTITY a SYSTEM 'never.ent'>")));
    }

    /// <summary>
    /// A <c>.props</c> or a <c>.targets</c> says what a project does of what it names from its own directory - the files it
    /// imports, and what its items take in, a property's value and an item's metadata read whole, its character data among
    /// them - up to where it stops being read; another XML file says neither.
    /// </summary>
    [Fact]
    public void AFileProjectsImport_SaysItsImportsAndItsItems_AsAProjectDoes()
    {
        const string Text = """
            <Project>
              <Import Project="$(MSBuildThisFileDirectory)..\more.props" />
              <PropertyGroup><Seen>seen</Seen></PropertyGroup>
              <ItemGroup>
                <None Include="$(MSBuildThisFileDirectory)sub\c.txt"><Link>in/<![CDATA[c]]>.txt</Link></None>
                <None Include="$(MSBuildThisFileDirectory)d.txt" Link="$(Seen).txt" />
              </ItemGroup>
            </Project>
            """;

        foreach (var path in new[] { "build/common.props", "build/common.TARGETS" })
        {
            var extract = Read(path, Text);

            Assert.Equal(["2: ../more.props"], ProjectExtracts.Imports(extract.Imports));
            Assert.Equal(["5: sub/c.txt -> in/c.txt", "6: d.txt -> seen.txt"], ProjectExtracts.Items(extract.Items));
            Assert.Null(extract.Paths);
        }

        Assert.Equal(["3: a.txt -> b.txt"], ProjectExtracts.Items(Read("a.props", "<Project>\n<ItemGroup>\n<None Include=\"$(MSBuildThisFileDirectory)a.txt\" Link=\"b.txt\"></Wrong>\n</ItemGroup></Project>\n").Items));
        Assert.Empty(Read("build/common.xml", Text).Imports);
        Assert.Null(Read("build/common.xml", Text).Items);
    }

    /// <summary>What <paramref name="text"/> is read as, a file at <paramref name="path"/>: a sound extract.</summary>
    private static FileExtract Read(string path, string text)
    {
        var input = new CodeFileInput(path, text);
        var extract = new XmlExtractor().Extract(input);

        Assert.Null(extract.WithDigests(input.Text).Problem("xml", input.Lines.Count));
        return extract;
    }

    /// <summary>The files beside its own an extract names, each with its line.</summary>
    private static IEnumerable<(string, int)> Files(FileExtract extract)
    {
        Assert.All(extract.Imports, import => Assert.Equal(CodeImportForms.Relative, import.Form));
        return extract.Imports.Select(import => (import.Target, import.Line));
    }
}
