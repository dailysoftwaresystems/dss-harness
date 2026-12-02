using System.Xml;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>What an MSBuild project says of other files: the files its items take in, worked out as MSBuild evaluates them, and those it is built and tested with.</summary>
public sealed class MsbuildItemsTests
{
    private const string App = "src/App/App.csproj";

    /// <summary>The root of a project that takes in an SDK.</summary>
    private const string Sdk = "<Project Sdk=\"Microsoft.NET.Sdk\">";

    /// <summary>What the SDK embeds by itself of a project <see cref="App"/> whose root is <see cref="Sdk"/>.</summary>
    private const string Embedded = "1: **/*.resx - bin/**, obj/** = App.{dotted}{name}";

    /// <summary>
    /// An item says of its files, as an attribute or an element of its own, where the project sees them - the directories
    /// its wildcard stands for, the file's name and its extension filled in for each, one from outside below its
    /// <c>LinkBase</c> and one from inside where it stands - whether it copies them - a value that is not seen may - and
    /// where that says otherwise, where it puts the copy; and the name they are embedded by, whatever the type. What is
    /// written by its code begins no metadata and no list of items. A <c>LinkBase</c> is an SDK's, which embeds the
    /// <c>.resx</c> files below the project by itself.
    /// </summary>
    [Fact]
    public void AnItem_SaysWhereItsFilesAreSeen_WhetherTheyAreCopied_AndTheNameTheyAreEmbeddedBy()
        => Assert.Equal(
            [
                Embedded,
                "3: data/a.json, data/b.json copied",
                "4: c.txt copied",
                "5: d.txt copied",
                "6: e.txt",
                "7: f.txt copied",
                "8: ../shared/**/*.json -> shared/{dir}{name}{ext} copied",
                "9: ../other/g.txt -> other/{dir}{name}{ext}",
                "10: h.txt",
                "11: i.txt -> out/i.txt copied",
                "12: j.txt",
                "13: k.txt = App.k.txt",
                "14: l.txt = L",
                "15: m.txt",
                "16: n.txt -> $n.txt",
                "17: o.txt -> %(Filename)@(o)",
            ],
            Items("""
                <ItemGroup>
                  <Content Include="data\a.json;data/b.json" CopyToOutputDirectory="Always" />
                  <None Include="c.txt"><CopyToOutputDirectory> PreserveNewest <!-- kept --></CopyToOutputDirectory></None>
                  <None Include="d.txt" CopyToOutputDirectory="IfDifferent" />
                  <None Include="e.txt" CopyToOutputDirectory="Never" />
                  <None Include="f.txt" CopyToOutputDirectory="$(Unset)" />
                  <None Include="..\shared\**\*.json" Link="shared\%(RecursiveDir)%(None.Filename)%(Extension)" CopyToOutputDirectory="Always" />
                  <None Include="../other/g.txt" LinkBase="other/" />
                  <None Include="h.txt" LinkBase="other" />
                  <None Include="i.txt" Link="seen/i.txt" TargetPath="out\i.txt" CopyToOutputDirectory="Always" />
                  <None Include="j.txt" TargetPath="out/j.txt" />
                  <EmbeddedResource Include="k.txt" LogicalName="App.k.txt" />
                  <AdditionalFiles Include="l.txt"><ManifestResourceName><![CDATA[L]]></ManifestResourceName></AdditionalFiles>
                  <None Include="m.txt" Link="%(Identity)" CopyToOutputDirectory="Always" />
                  <None Include="n.txt" Link="%24n.txt" />
                  <None Include="o.txt" Link="%25(Filename)%40(o)" />
                </ItemGroup>
                """,
                Sdk));

    /// <summary>
    /// A place or a name that nothing is left of, filled, is none, as one that is blank is: the file is seen where it
    /// stands, copied there, and embedded by the name it has by itself; the extract holds no empty one. One that is
    /// longer than any path once filled is not told, so nothing is copied to it or seen under it.
    /// </summary>
    [Fact]
    public void APlaceOrANameFilledWithNothing_IsNone_AndOneLongerThanAnyPathIsNotTold()
    {
        const string Text = """
            <Project>
            <ItemGroup>
              <None Update="b.txt" Link="%(RecursiveDir)" />
              <None Update="c.txt" TargetPath="%(RecursiveDir)" LogicalName="%(RecursiveDir)" CopyToOutputDirectory="Always" />
              <EmbeddedResource Update="d.txt" LogicalName=" %(RecursiveDir) " />
              <None Update="e/f.txt" Link="%(RecursiveDir)" />
              <None Include="g.txt" Link="" LogicalName=" " />
            </ItemGroup>
            </Project>
            """;

        var extract = new MsbuildExtractor().Extract(new CodeFileInput(App, Text));

        Assert.Equal(["3: b.txt", "4: c.txt copied", "5: d.txt = App.{dotted}{name}{ext}", "6: e/f.txt -> e/", "7: g.txt"], ProjectExtracts.Items(extract.Items));
        Assert.Null(extract.WithDigests(Text).Problem("msbuild", 9));

        var deep = string.Join('/', Enumerable.Repeat("d", 100));

        string[] Filled(int times) => Items($"<ItemGroup><None Update=\"{deep}/f.txt\" Link=\"{string.Concat(Enumerable.Repeat("%(RecursiveDir)", times))}x\" CopyToOutputDirectory=\"Always\" /></ItemGroup>");

        Assert.Equal([$"2: {deep}/f.txt -> {string.Concat(Enumerable.Repeat("d/", 16_300))}x copied"], Filled(163));
        Assert.Equal([$"2: {deep}/f.txt"], Filled(164));

        string[] Under(int length) => Items($"<ItemGroup><None Include=\"../g.txt\" LinkBase=\"{new string('a', length)}\" /></ItemGroup>", Sdk);

        Assert.Equal([Embedded, $"2: ../g.txt -> {new string('a', 32_750)}/{{dir}}{{name}}{{ext}}"], Under(32_750));
        Assert.Equal([Embedded, "2: ../g.txt"], Under(32_751));
    }

    /// <summary>
    /// The entries of one element that give their files alike, one after another, are one item, wherever each stands,
    /// with what may be left out of any of its globs: what the element excludes and what is removed after it, which
    /// begins where a glob does or below it, or is a glob that begins above it. What the build makes something of is
    /// apart from what is a file by itself, as a table of resources is from another file; what an update says otherwise
    /// of, or makes one leave out, is another item, and so is what another element says alike.
    /// </summary>
    [Fact]
    public void TheEntriesOfOneElement_AreOneItem_WhereTheyGiveTheirFilesAlike()
    {
        Assert.Equal(
            [
                "3: a/*, b/c.txt, d/** - a/no.txt, d/no/**, e.*, d/old.txt, d/old/**, **/older.txt -> seen/{name}{ext} copied",
                "5: d/old.txt",
                "6: h/* -> h",
                "6: i/*",
                "8: k.proto, m.proto",
                "8: l/*.proto - l/no.proto built",
                "9: n.txt, p/* = App.{dotted}{name}{ext}",
                "9: o.resx, p/*.resx = App.{dotted}{name}",
                "10: q.txt, ../r.txt -> L",
                "11: s.txt, ../t.txt",
                "12: u/v/*, u/**, w/* - u/v/x.txt, u/y.txt",
                "13: x.txt -> L",
                "14: y.txt -> L",
                "15: z1.txt",
                "15: z2.txt",
                "16: 1/* copied",
                "16: 2/* - 2/x.txt copied",
                "16: 3/* copied",
                "17: 2/x.txt",
            ],
            Items("""
                <ItemGroup>
                  <None Include="a/*;b/c.txt;d/**;e.txt" Exclude="a/no.txt;d/no/**;f/no.txt;e.*" Link="seen/%(Filename)%(Extension)" CopyToOutputDirectory="Always" />
                  <None Remove="d/old.txt;f/old.txt;g.txt;d/old/**;**/older.txt" />
                  <None Include="d/old.txt" />
                  <None Include="h/*;i/*" Exclude="j.txt" />
                  <None Update="h/*" Link="h" />
                  <Protobuf Include="k.proto;l/*.proto;m.proto" Exclude="l/no.proto" />
                  <EmbeddedResource Include="n.txt;o.resx;p/*" />
                  <None Include="q.txt;../r.txt" Link="L" />
                  <None Include="s.txt;../t.txt" />
                  <Content Include="u/v/*;u/**;w/*" Exclude="u/v/x.txt;u/y.txt;z.txt" />
                  <Page Update="x.txt" Link="L" />
                  <Page Update="y.txt" Link="L" />
                  <Page Include="z1.txt" /><Page Include="z2.txt" />
                  <Font Include="1/*;2/*;3/*" CopyToOutputDirectory="Always" />
                  <Font Update="2/x.txt" CopyToOutputDirectory="Never" />
                </ItemGroup>
                """));
    }

    /// <summary>
    /// A removal takes files out of every item before it and none after: an update says nothing of one of them, whether
    /// an item named it or the SDK included it, and what it makes an item of leaves out what was removed before it too.
    /// </summary>
    [Fact]
    public void WhatWasRemoved_IsNoItemsThatWasBeforeIt_AndAnUpdateSaysNothingOfIt()
        => Assert.Equal(
            ["4: d.txt -> x", "5: a.txt -> y", "8: e/*", "9: f/* - f/g.txt", "12: h/** - h/i.txt, h/j/k.txt", "14: h/j/* - h/j/k.txt copied"],
            Items("""
                <ItemGroup>
                  <None Remove="a.txt;b/**" />
                  <None Update="a.txt;b/c.txt;d.txt" Link="x" />
                  <None Include="a.txt" />
                  <None Update="a.txt" Link="y" />
                  <None Remove="e/**" />
                  <None Include="e/*" />
                  <Content Include="f/*" />
                  <Content Remove="f/g.txt" />
                  <Content Update="f/g.txt" Link="z" />
                  <Page Include="h/**" />
                  <Page Remove="h/i.txt;h/j/k.txt" />
                  <Page Update="h/j/*" CopyToOutputDirectory="Always" />
                  <Font Include="l.txt" />
                  <Font Remove="l.txt" />
                </ItemGroup>
                """));

    /// <summary>
    /// The <c>RecursiveDir</c> of a file is every directory below the one the wildcards of the list that included it
    /// begin in, whether one of them is a <c>**</c> or what follows it is more than a name: those of a file an update
    /// names are told, and of those a glob of one names, the ones it begins with.
    /// </summary>
    [Fact]
    public void ARecursiveDir_IsEveryDirectoryBelowTheOneTheWildcardsBeginIn()
        => Assert.Equal(
            [
                "3: ../native/*/lib.dll -> {dir}lib.dll copied",
                "4: ../s/**/bin/*.dll -> {dir}{name}{ext}",
                "5: ../s/a/bin/x.dll -> a/bin/{name}{ext} copied",
                "6: ../s/b/bin/y*.dll -> b/bin/{dir}{name}{ext} copied",
                "7: ../native/x64/lib.dll -> x64/lib.dll copied",
            ],
            Items("""
                <ItemGroup>
                  <None Include="..\native\*\lib.dll" Link="%(RecursiveDir)lib.dll" CopyToOutputDirectory="Always" />
                  <None Include="../s/**/bin/*.dll" Link="%(RecursiveDir)%(Filename)%(Extension)" />
                  <None Update="../s/a/bin/x.dll" CopyToOutputDirectory="Always" />
                  <None Update="../s/b/bin/y*.dll" CopyToOutputDirectory="Always" />
                  <None Update="../native/x64/lib.dll" CopyToOutputDirectory="PreserveNewest" />
                </ItemGroup>
                """));

    /// <summary>
    /// A resource with no name of its own is embedded by the project's root namespace - its file's name, a space an
    /// underscore, unless it says another - and where the project sees the file: one named by a link, by that link. A
    /// <c>.resx</c> is by the name its <c>ResourceManager</c> is given, with no <c>.resources</c>, those of a wildcard
    /// that names any file among them. Where the place or the name is not seen, or holds a brace, which a template would
    /// fill, there is no name; and where a copy goes is no part of it.
    /// </summary>
    [Fact]
    public void AResourceWithNoNameOfItsOwn_IsEmbeddedByTheRootNamespaceAndWhereTheProjectSeesIt()
    {
        const string Resources = """
            <ItemGroup>
              <EmbeddedResource Include="Data\a.txt" />
              <EmbeddedResource Include="Strings.resx" />
              <EmbeddedResource Include="Res/**" />
              <EmbeddedResource Include="Pages/p*" />
              <EmbeddedResource Include="../s.sql" Link="Sql/s.sql" />
              <EmbeddedResource Include="t.resx" LogicalName="App.T.resources" />
              <EmbeddedResource Include="u.txt" Link="$(Unset)/u.txt" />
              <EmbeddedResource Include="v.txt" LogicalName="$(Unset).v" />
              <EmbeddedResource Include="w.txt" LogicalName="{w}" />
              <EmbeddedResource Include="x.txt" Link="a/x.txt" TargetPath="b/x.txt" CopyToOutputDirectory="Always" />
            </ItemGroup>
            """;

        Assert.Equal(
            [
                "3: Data/a.txt = My_App.{dotted}{name}{ext}",
                "4: Strings.resx = My_App.{dotted}{name}",
                "5: Res/** = My_App.{dotted}{name}{ext}",
                "5: Res/**/*.resx = My_App.{dotted}{name}",
                "6: Pages/p* = My_App.{dotted}{name}{ext}",
                "6: Pages/p*.resx = My_App.{dotted}{name}",
                "7: ../s.sql -> Sql/s.sql = My_App.{dotted}{name}{ext}",
                "8: t.resx = App.T",
                "9: u.txt",
                "10: v.txt",
                "11: w.txt",
                "12: x.txt -> b/x.txt copied",
                "12: x.txt -> a/x.txt = My_App.{dotted}{name}{ext}",
            ],
            Items(Resources, path: "src/App/My App.csproj"));

        string[] Named(string root) => Items($"<PropertyGroup><RootNamespace>{root}</RootNamespace></PropertyGroup><ItemGroup><EmbeddedResource Include=\"a.txt\" /></ItemGroup>");

        Assert.Equal(["2: a.txt = Acme.App.{dotted}{name}{ext}"], Named("Acme.$(MSBuildProjectName)"));
        Assert.Equal(["2: a.txt = {dotted}{name}{ext}"], Named(""));
        Assert.Equal(["2: a.txt"], Named("$(Unset)"));
        Assert.Equal(["2: a.txt"], Named("{Acme}"));
    }

    /// <summary>
    /// A project that takes in an SDK - by its attribute, an element of its own or an import - embeds the <c>.resx</c>
    /// files below it by itself, but for what it builds into and what it leaves out, unless the project says it does not
    /// whatever the condition; one that takes in none embeds none.
    /// </summary>
    [Fact]
    public void AnSdk_EmbedsTheResxFilesBelowTheProject_UnlessItIsToldNotTo()
    {
        Assert.Equal([Embedded], Items("", Sdk));
        Assert.Equal([Embedded], Items("<Sdk Name=\"Microsoft.NET.Sdk\" />"));
        Assert.Equal([Embedded], Items("<Import Project=\"Sdk.props\" Sdk=\"Microsoft.NET.Sdk\" />"));
        Assert.Empty(Items(""));
        Assert.Empty(Items("<Target Name=\"T\"><Sdk Name=\"x\" /></Target>"));

        string[] Told(string properties) => Items($"<PropertyGroup>{properties}</PropertyGroup>", Sdk);

        Assert.Empty(Told("<EnableDefaultItems>false</EnableDefaultItems>"));
        Assert.Empty(Told("<EnableDefaultEmbeddedResourceItems>False</EnableDefaultEmbeddedResourceItems>"));
        Assert.Equal([Embedded], Told("<EnableDefaultItems Condition=\"'$(A)' == ''\">false</EnableDefaultItems>"));
        Assert.Equal([Embedded], Told("<EnableDefaultItems>false</EnableDefaultItems><EnableDefaultItems>true</EnableDefaultItems>"));
        Assert.Equal([Embedded], Told("<EnableDefaultCompileItems>false</EnableDefaultCompileItems>"));
        Assert.Equal(
            ["1: **/*.resx - bin/**, obj/**, made/** = App.{dotted}{name}"],
            Told("<DefaultItemExcludes>$(DefaultItemExcludes);made/**</DefaultItemExcludes>"));
    }

    /// <summary>
    /// Items are worked out in order: an <c>Include</c> less its <c>Exclude</c>; an <c>Update</c> says more of the items
    /// whose files it names, and of some of a wider one's, the last that names them, as an item of their own, which
    /// leaves out what that one does; one of no item says it of those the SDK includes; a <c>Remove</c> takes files out of
    /// every item before it and none after, but for one under a condition, or by what is said of the files.
    /// </summary>
    [Fact]
    public void Items_AreWorkedOutInOrder_WithEachIncludeUpdateAndRemove()
        => Assert.Equal(
            [
                "3: a.json copied",
                "4: data/** - data/no/**, data/y.txt, data/old/**, data/c.json, data/none.txt",
                "5: data/*.json - data/no/**, data/y.txt, data/old/**, data/c.json, data/none.txt copied",
                "6: data/b.json -> b.json copied",
                "8: d.txt copied",
                "11: f.txt",
                "13: g.txt",
                "16: data/c.json",
            ],
            Items("""
                <ItemGroup>
                  <None Update="a.json" CopyToOutputDirectory="Always" />
                  <Content Include="data/**;data/no/x.txt;data/y.txt" Exclude="data/no/**;data/y.txt" />
                  <Content Update="data/*.json" CopyToOutputDirectory="Always" />
                  <Content Update="data/b.json" Link="b.json" />
                  <Content Remove="data/old/**;data/c.json" />
                  <None Include="d.txt;e.txt" />
                  <None Update="d.txt" CopyToOutputDirectory="Always" />
                  <None Remove="e.*" />
                  <None Include="f.txt" />
                  <None Remove="f.txt" Condition="'$(A)' == ''" />
                  <None Include="g.txt" />
                  <None Remove="g.txt" MatchOnMetadata="Kind" />
                  <Content Remove="data/none.txt" />
                  <Content Include="data/c.json" />
                  <Page Include="sub/deep/*.xaml;sub/p.xaml" />
                  <Page Remove="sub/**" />
                </ItemGroup>
                """));

    /// <summary>
    /// An update that says files are copied no more leaves them out of the item that copies them, but for one under a
    /// condition, whose files may still be; and one of all an item names changes it and every one within it. The
    /// <c>RecursiveDir</c> of a file is from where the list that included it begins - the project's directory, of those
    /// the SDK includes - whatever says more of it.
    /// </summary>
    [Fact]
    public void AnUpdate_LeavesOutWhatIsCopiedNoMore_AndKeepsTheRecursiveDirOfTheInclude()
    {
        Assert.Equal(
            [
                "3: data/** - data/x/** -> all/{dir}{name}{ext} copied",
                "4: data/x/** -> all/x/{dir}{name}{ext}",
                "5: data/y.txt -> all/{name}{ext} copied",
            ],
            Items("""
                <ItemGroup>
                  <Content Include="data/**" CopyToOutputDirectory="Always" />
                  <Content Update="data/x/**" CopyToOutputDirectory="Never" />
                  <Content Update="data/y.txt" CopyToOutputDirectory="Never" Condition="'$(A)' == ''" />
                  <Content Update="data/**" Link="all/%(RecursiveDir)%(Filename)%(Extension)" />
                </ItemGroup>
                """));

        Assert.Equal(
            [
                "3: data/** -> in/data/{dir}{name}{ext}",
                "4: data/sub/a.txt -> in/data/sub/{name}{ext}",
                "5: b.txt -> in/{name}{ext}",
                "6: c/*/d.txt -> in/c/{dir}{name}{ext}",
            ],
            Items("""
                <ItemGroup>
                  <None Update="data/**" Link="in/%(RecursiveDir)%(Filename)%(Extension)" />
                  <None Update="data/sub/a.txt" Link="in/%(RecursiveDir)%(Filename)%(Extension)" />
                  <None Update="b.txt" Link="in/%(RecursiveDir)%(Filename)%(Extension)" />
                  <None Update="c/*/d.txt" Link="in/%(RecursiveDir)%(Filename)%(Extension)" />
                </ItemGroup>
                """));

        Assert.Equal(
            [Embedded, "3: ../out/**", "4: ../out/e/f.txt -> e/{name}{ext} copied"],
            Items("""
                <ItemGroup>
                  <Content Include="../out/**" />
                  <Content Update="../out/e/f.txt" CopyToOutputDirectory="Always" />
                </ItemGroup>
                """,
                Sdk));
    }

    /// <summary>
    /// An update of a file that many globs of one element hold asks once whether what the element leaves out holds it,
    /// not once for each of those globs, and of the globs that hold it the last that does alone: a thousand updates of
    /// what a thousand globs hold, which leave out a thousand more, are read in work linear in what the file writes, by
    /// counted steps (<see cref="LinearWork"/>), never by a clock.
    /// </summary>
    [Fact]
    public void UpdatesOfWhatManyGlobsOfOneElementHold_AskWhatItLeavesOutOnceEach()
    {
        // Each glob is the name with some of its letters any letter, so every one holds every file updated; each one left
        // out begins with a letter none of them does, so none of them is asked of any file at all.
        static (List<string> Globs, List<string> Excluded, List<string> Updated) Lists(int many)
            => (
                [.. Enumerable.Range(0, many).Select(at => $"d/{string.Concat("abcdefghij".Select((letter, place) => ((at >> place) & 1) == 1 ? '?' : letter))}*.txt")],
                [.. Enumerable.Range(0, many).Select(at => $"d/z{at}*.txt")],
                [.. Enumerable.Range(0, many).Select(at => $"d/abcdefghij{at}.txt")]);

        static string Text((List<string> Globs, List<string> Excluded, List<string> Updated) lists)
            => $"<ItemGroup><None Include=\"{string.Join(';', lists.Globs)}\" Exclude=\"{string.Join(';', lists.Excluded)}\" />{string.Concat(lists.Updated.Select(file => $"<None Update=\"{file}\" CopyToOutputDirectory=\"Always\" />"))}</ItemGroup>";

        LinearWork.Holds(many => () => Items(Text(Lists(many))), 100);

        var (globs, excluded, updated) = Lists(1_000);

        Assert.Equal([$"2: {string.Join(", ", globs)} - {string.Join(", ", excluded)}", $"2: {string.Join(", ", updated)} copied"], Items(Text((globs, excluded, updated))));
    }

    /// <summary>
    /// A project that takes in no SDK sees a file from outside it where nothing says by its name alone, beside itself, as
    /// MSBuild's own targets place one - a glob's and an update's too - and embeds it by that name: the SDK's
    /// <c>LinkBase</c> and <c>RecursiveDir</c> are no part of it. One file a list names is seen so by itself. So does a
    /// project that takes in one, of a type the SDK does not link, or where it is told not to link any.
    /// </summary>
    [Fact]
    public void AProjectWithNoSdk_SeesAFileFromOutsideByItsNameAlone()
    {
        Assert.Equal(
            [Embedded, "3: ../protos/**/*.proto -> {name}{ext} copied built", "4: ../shared/**/*.json -> seen/{dir}{name}{ext} copied"],
            Items(
                """
                <ItemGroup>
                  <Protobuf Include="..\protos\**\*.proto" LinkBase="p" CopyToOutputDirectory="Always" />
                  <None Include="..\shared\**\*.json" LinkBase="seen" CopyToOutputDirectory="Always" />
                </ItemGroup>
                """,
                Sdk));
        Assert.Equal(
            [Embedded, "2: ../shared/**/*.json -> {name}{ext} copied"],
            Items("<PropertyGroup><SetLinkMetadataAutomatically>false</SetLinkMetadataAutomatically></PropertyGroup><ItemGroup><None Include=\"..\\shared\\**\\*.json\" LinkBase=\"seen\" CopyToOutputDirectory=\"Always\" /></ItemGroup>", Sdk));
        Assert.Equal(
            [
                "3: ../Shared/**/*.sql -> {name}{ext} = App.{dotted}{name}{ext}",
                "4: ../Shared/a.txt copied",
                "5: ../out/** -> {name}{ext}",
                "6: ../out/e/f.txt -> {name}{ext} copied",
            ],
            Items(
                """
                <ItemGroup>
                  <EmbeddedResource Include="..\Shared\**\*.sql" />
                  <None Include="..\Shared\a.txt" LinkBase="seen" CopyToOutputDirectory="Always" />
                  <Content Include="../out/**" />
                  <Content Update="../out/e/f.txt" CopyToOutputDirectory="Always" />
                </ItemGroup>
                """,
                "<Project ToolsVersion=\"15.0\">"));
    }

    /// <summary>
    /// Every branch is taken - a condition's, each of a choice, a target's - and what an item definition says holds for
    /// each item of its type that does not say otherwise, wherever the definition stands.
    /// </summary>
    [Fact]
    public void EveryBranchIsTaken_AndAnItemDefinitionHoldsForEachItemThatSaysNothingElse()
    {
        Assert.Equal(
            ["2: a.txt", "3: b.txt", "4: c.txt", "5: d.txt"],
            Items("""
                <ItemGroup Condition="'$(A)' == 'b'"><None Include="a.txt" /></ItemGroup>
                <Choose><When Condition="false"><ItemGroup><None Include="b.txt" /></ItemGroup></When>
                <Otherwise><ItemGroup><None Include="c.txt" /></ItemGroup></Otherwise></Choose>
                <Target Name="T"><ItemGroup><None Include="d.txt" /></ItemGroup></Target>
                """));

        Assert.Equal(
            ["2: a.txt copied", "2: b.txt"],
            Items("""
                <ItemGroup><None Include="a.txt" /><None Include="b.txt" CopyToOutputDirectory="Never" /></ItemGroup>
                <ItemDefinitionGroup><None><CopyToOutputDirectory>Always</CopyToOutputDirectory></None></ItemDefinitionGroup>
                """));
    }

    /// <summary>
    /// Every type's items are files but a reference's, a package's and the SDK's own that name something else, and a
    /// directory is none: code below the project is there already, unless it is copied, one from outside it is seen by
    /// its name alone in a project that takes in no SDK, as MSBuild places such a file, and what the build makes
    /// something of is also what the project is built with, where it is named by its path - as an assembly is that a
    /// reference takes by its path - but never what it only carries along, or only checks code by.
    /// </summary>
    [Fact]
    public void AnItemIsFiles_WhateverItsTypeButAName_AndWhatTheBuildMakesSomethingOfIsImported()
    {
        const string Text = """
            <ItemGroup>
              <Compile Include="In.cs" Link="Seen.cs" />
              <Compile Include="../Shared/**/*.cs" />
              <Compile Include="Copied.cs" CopyToOutputDirectory="Always" />
              <Protobuf Include="a.proto" />
              <AdditionalFiles Include="b.txt;c/*.txt" />
              <MauiImage Include="d.svg" />
              <AvaloniaResource Include="Assets/**" />
              <PackageReference Include="Some.Package" />
              <PackageVersion Include="Some.Other" />
              <Using Include="System.IO" />
              <Reference Include="System.Xml" />
              <Reference Include="Lib" HintPath="..\lib\Lib.dll" />
              <Reference Include="../lib/Other.dll" />
              <ProjectReference Include="../Lib/Lib.csproj" />
              <Folder Include="Empty\" />
              <Content Include="Dir\;." />
              <EditorConfigFiles Include="x.editorconfig" />
            </ItemGroup>
            """;

        Assert.Equal(
            ["4: ../Shared/**/*.cs -> {name}{ext}", "5: Copied.cs copied", "6: a.proto", "7: b.txt", "7: c/*.txt built", "8: d.svg", "9: Assets/**", "19: x.editorconfig"],
            Items(Text));
        Assert.Equal(["14: ../lib/Lib.dll", "15: ../lib/Other.dll", "6: a.proto", "7: b.txt"], Imports(Text));
    }

    /// <summary>
    /// A path is worked out from what the project says: a property by its last declaration under no condition, one under
    /// a condition where it is the only one or made of the same as the one before it, and MSBuild's own of where the
    /// project stands and what it is called, in any letter case; a character by its code, a separator among them;
    /// <c>*.*</c> as every file. A property another file declares, or whose declarations under conditions differ, a
    /// function, an item list, an item's metadata, a wildcard by its code - a character of a name, whatever else the entry
    /// holds - a path from a root or out of the tree, and an address name nothing.
    /// </summary>
    [Fact]
    public void APath_IsWorkedOutFromWhatTheProjectSays_AndNamesNothingWhereItIsNot()
    {
        const string Properties = """
            <PropertyGroup>
              <Data> data </Data>
              <Differs Condition="'$(A)' == ''">one</Differs>
              <Differs Condition="'$(A)' != ''">two</Differs>
              <Same>same</Same>
              <Same Condition="'$(A)' == ''">same</Same>
              <Once Condition="'$(A)' == ''">once</Once>
              <Alike>$(Data)/x</Alike>
              <Alike Condition="'$(A)' == ''">$(Data)/x</Alike>
              <Apart>$(Data)/x</Apart>
              <Apart Condition="'$(A)' == ''">data/x</Apart>
              <Again>x</Again>
              <Again>$(Again)y</Again>
              <Nested><Inner>z</Inner></Nested>
              <List>l1.txt;sub/l2.txt</List>
            </PropertyGroup>
            """;

        string[] Files(string include) => [.. Items($"{Properties}<ItemGroup><None Include=\"{include}\" /></ItemGroup>").SelectMany(item => item[(item.IndexOf(' ', StringComparison.Ordinal) + 1)..].Split(", "))];

        Assert.Equal(["data/a", "same/c", "once/d", "xy/e"], Files("$(Data)/a;$(Differs)b;$(Same)/c;$(Once)/d;$(Again)/e;$(Nested)f;$(Unset)g"));
        Assert.Equal(["data/x/a"], Files("$(Alike)/a;$(Apart)/b"));
        Assert.Equal(["l1.txt", "sub/l2.txt", "h"], Files("$(List);h"));
        Assert.Equal(
            ["a", "b", "c", "App.d", "App.e", "App.f", "App.csproj", "App.g"],
            Files("$(MSBuildThisFileDirectory)a;$(MSBuildProjectDirectory)\\b;$(ProjectDir)c;$(MSBuildProjectName).d;$(AssemblyName).e;$(RootNamespace).f;$(msbuildprojectfile);$(MSBuildProjectFullPath);$(MSBuildThisFileName).g"));
        Assert.Equal(["a;b.txt", "(c).txt", "*", "d/*", "in.txt"], Files("a%3Bb.txt;%28c%29.txt;*.*;d/*.*;../App/in.txt"));
        Assert.Equal(["a/b.txt", "c/d.txt", "%2A"], Files("a%2Fb.txt;c%5cd.txt;%252A"));
        Assert.Empty(Files("%2A;%2a.txt;%3F;e%3f.txt;**/%2A;%3F*"));
        Assert.Empty(Imports("<Import Project=\"a%2A.props\" />"));
        Assert.Empty(Files("x$(ProjectDir)y;@(None);%(None.Identity);$([System.IO.Path]::Combine('a', 'b'));C:\\a;/a;\\a;../../../a;https://a.example/b;a**b/c"));
    }

    /// <summary>
    /// Each entry of a list is its once, however the file writes it and whatever properties make it, the first and the
    /// last of a property's joined by what stands beside its name; and one longer than any path, from the tree's root, is
    /// none, nor is a name.
    /// </summary>
    [Fact]
    public void AnEntryOfAList_StandsInItOnce_AndOneLongerThanAnyPathIsNone()
    {
        var longest = string.Join('/', Enumerable.Repeat("a", 16_384));

        Assert.Equal(["2: a.txt, b.txt"], Items(Doubled("a.txt;b.txt", ";", 10)));
        Assert.Equal(["2: a.txt, b.txtx, xa.txt, b.txt"], Items(Doubled("a.txt;b.txt", "x;x", 1)));
        Assert.Equal(["2: a.proto"], Imports("<ItemGroup><Protobuf Include=\"a.proto; a.proto ;a.proto\" /></ItemGroup>"));
        Assert.Equal([$"2: {longest}"], Items(Doubled("a", "/", 14), path: "App.csproj"));
        Assert.Empty(Items(Doubled("a", "/", 14)));
        Assert.Empty(Items(Doubled("a", "/", 15), path: "App.csproj"));

        string[] Named(int times) => Items($"{Doubling("a", "/", times)}<PropertyGroup><RootNamespace>$(P{times})</RootNamespace></PropertyGroup><ItemGroup><EmbeddedResource Include=\"a.txt\" /></ItemGroup>");

        Assert.Equal([$"2: a.txt = {longest}.{{dotted}}{{name}}{{ext}}"], Named(14));
        Assert.Equal(["2: a.txt"], Named(15));
    }

    /// <summary>
    /// A property that twenty thousand declarations each add an entry to is each entry once, in order, though the whole
    /// of it is longer than any path, and what names it on the way is what it was there.
    /// </summary>
    [Fact]
    public void APropertyThatEachDeclarationAddsTo_IsEachEntryOnce_AndWhatItWasWhereItWasNamed()
    {
        static string Added(int from, int to) => string.Concat(Enumerable.Range(from, to - from + 1).Select(at => $"<L>$(L);{at}.txt</L>"));

        static string Listed(int to) => string.Join(", ", Enumerable.Range(0, to + 1).Select(at => $"{at}.txt"));

        Assert.Equal(
            [$"2: {Listed(10)}", $"2: {Listed(20_000)}"],
            Items($"<PropertyGroup><L>0.txt</L>{Added(1, 10)}<Early>$(L)</Early>{Added(11, 20_000)}</PropertyGroup><ItemGroup><None Include=\"$(Early)\" /><Content Include=\"$(L);5.txt\" /></ItemGroup>"));
    }

    /// <summary>Sixty properties that each say the one before twice - a list, or a path - are worked out, where a text that doubled with each would fill no memory there is.</summary>
    [Fact]
    public void PropertiesThatEachSayTheOneBeforeTwice_NeverGrow()
    {
        Assert.Equal(["2: a.txt, b.txt"], Items(Doubled("a.txt;b.txt", ";", 60)));
        Assert.Empty(Items(Doubled("a", "/", 60)));
    }

    /// <summary>
    /// A project imports what its <c>Import</c> elements name, whatever the condition - each path of a list, from its own
    /// directory, and the nearest file above one that it asks for - and the file each of its settings may name at its
    /// end, one path each: none by a wildcard, of an SDK, replaced under no condition or not told.
    /// </summary>
    [Fact]
    public void AProject_ImportsWhatItsImportsAndItsSettingsName()
        => Assert.Equal(
            [
                "2: ../../build/common.props",
                "3: own.targets",
                "4: a.props",
                "4: b.props",
                "6: Directory.Build.props from ..",
                "7: x.props from .",
                "9: ci.runsettings",
                "13: my.config",
                "14: more.config",
                "15: a;b.config",
            ],
            Imports("""
                <Import Project="..\..\build\common.props" />
                <Import Project="$(MSBuildThisFileDirectory)own.targets" Condition="Exists('own.targets')" />
                <Import Project="*.targets;$(Unset)/x.props;a.props;b.props" />
                <Import Project="Sdk.props" Sdk="Some.Sdk" />
                <ImportGroup><Import Project="$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))" /></ImportGroup>
                <Import Project="$([MSBuild]::GetPathOfFileAbove(x.props))" />
                <PropertyGroup>
                  <RunSettingsFilePath>$(MSBuildProjectDirectory)\ci.runsettings</RunSettingsFilePath>
                  <NuGetLockFilePath>$(Unset)/packages.lock.json</NuGetLockFilePath>
                  <AppConfig>replaced.config</AppConfig>
                  <AppConfig Condition="'$(A)' == ''">replaced.too.config</AppConfig>
                  <AppConfig>my.config</AppConfig>
                  <AppConfig Condition="'$(A)' == ''">more.config</AppConfig>
                  <RestoreConfigFile>a;b.config</RestoreConfigFile>
                </PropertyGroup>
                """));

    /// <summary>
    /// The nearest file above a directory is one import, however many directories are above it, which begins where
    /// MSBuild looks first: the directory of the file that asks, where it names none, and a directory it names from no
    /// other from its project's, which only a project's own file tells. A path in the place of a file's name, which
    /// MSBuild refuses, one that is not told and one out of the tree are none.
    /// </summary>
    [Fact]
    public void TheNearestFileAbove_IsOneImport_FromWhereMsbuildLooksFirst()
    {
        var deep = string.Join('/', Enumerable.Repeat("a", 5_000));

        string[] Asked(string asked) => Imports($"<Import Project=\"$([MSBuild]::GetPathOfFileAbove({asked}))\" />");

        Assert.Equal([$"2: x.props from {deep}"], Asked($"'x.props', '{deep}'"));
        Assert.Equal(["2: x.props from sub"], Asked("x.props, sub\\"));
        Assert.Empty(Asked("'sub/x.props'"));
        Assert.Empty(Asked("'sub\\x.props', '..'"));
        Assert.Empty(Asked("'x.props', '$(Unset)'"));
        Assert.Empty(Asked("'x.props', '../../..'"));

        string[] AskedOfProps(string asked) => ProjectExtracts.Imports(Props("build/more/x.props", $"<Project><Import Project=\"$([MSBuild]::GetPathOfFileAbove({asked}))\" /></Project>").Imports);

        Assert.Equal(["1: y.props from ."], AskedOfProps("'y.props'"));
        Assert.Equal(["1: y.props from .."], AskedOfProps("'y.props', '$(MSBuildThisFileDirectory)..'"));
        Assert.Empty(AskedOfProps("'y.props', 'sub'"));
        Assert.Empty(AskedOfProps("'y.props', '$(MSBuildProjectDirectory)'"));
    }

    /// <summary>
    /// What can be no path and no name is none, whatever project file says it: text longer than any path - of a path,
    /// from the tree's root, and of a directory and a name in it, by their lengths alone - what is a blank, or is one
    /// once it is cleaned, and a project's name over several lines. Half a character is whole text.
    /// </summary>
    [Fact]
    public void WhatCanBeNoPathAndNoName_IsNone()
    {
        var (half, whole) = (((char)0xD800).ToString(), ((char)0xFFFD).ToString());
        var longest = new string('a', ProjectFiles.LongestPath);
        var files = new ProjectFiles("d/p.json", 1);

        files.Import([longest[2..]], 1);
        files.Import([longest[1..]], 1);
        files.Import([longest], 1, CodeImportForms.Address);
        files.Import([longest + "a"], 1, CodeImportForms.Address);
        files.Import(["./ "], 1);
        files.ImportNearest(".", "/ ", 1);
        files.ImportNearest("./ ", "a", 1);
        files.Take(["./ ", "b.txt"], 1, seen: " ", copies: true, embedded: "");
        files.Take([$"c{half}.txt"], 1, seen: half, embedded: half);

        Assert.Equal([$"1: {longest[2..]}", $"1: address {longest}"], ProjectExtracts.Imports(files.Imports));
        Assert.Equal(["1: b.txt copied", $"1: c{whole}.txt -> {whole} = {whole}"], ProjectExtracts.Items(files.Items));
        Assert.Equal(("a/b", $"{longest[2..]}/b", null), (ProjectFiles.Join("a", "b"), ProjectFiles.Join(longest[2..], "b"), ProjectFiles.Join(longest[1..], "b")));
        Assert.Equal(("a b", $"a{whole}", null, null, null), (ProjectFiles.Name("a b"), ProjectFiles.Name($"a{half}"), ProjectFiles.Name(null), ProjectFiles.Name(" "), ProjectFiles.Name("a\nb")));
    }

    /// <summary>
    /// A project imports what MSBuild, NuGet and the runners look for by names of their own: in its own directory - those
    /// named after it, a space an underscore in NuGet's, and after its assembly among them - and in each directory above
    /// it, each name one import of every level however deep it stands; a solution what is looked for above it and beside
    /// it. One whose assembly's name is not told imports none named after it.
    /// </summary>
    [Fact]
    public void WhatTheToolsLookForByNamesOfTheirOwn_IsImported_AtEachLevelWhereTheyLookThere()
    {
        string[] above = ["Directory.Build.rsp", "global.json", "nuget.config", "NuGet.config", "NuGet.Config", ".config/dotnet-tools.json", ".runsettings"];
        string[] beside = ["app.config", "App.config", "runtimeconfig.template.json", "packages.config", "packages.lock.json", "xunit.runner.json", "testconfig.json"];
        string[] project = ["My App.csproj.user", "packages.My_App.config", "packages.My_App.lock.json"];
        string[] aboveProject = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", .. above];

        ProjectExtracts.Found(new MsbuildExtractor(), "a/b/My App.csproj", "<Project />", [.. beside, .. project, "My App.xunit.runner.json", "My App.testconfig.json"], aboveProject);

        // However deep a project stands, each name is one import, its text the name alone.
        ProjectExtracts.Found(
            new MsbuildExtractor(), string.Concat(Enumerable.Repeat("n/", 2_000)) + "My App.csproj", "<Project />",
            [.. beside, .. project, "My App.xunit.runner.json", "My App.testconfig.json"], aboveProject);
        ProjectExtracts.Found(
            new MsbuildExtractor(), "My App.csproj", "<Project><PropertyGroup><AssemblyName>app</AssemblyName></PropertyGroup></Project>",
            [.. beside, .. project, "app.xunit.runner.json", "app.testconfig.json"], aboveProject);
        ProjectExtracts.Found(
            new MsbuildExtractor(), "My App.csproj", "<Project><PropertyGroup><AssemblyName>$(Unset)</AssemblyName></PropertyGroup></Project>", [.. beside, .. project], aboveProject);
        ProjectExtracts.Found(
            new MsbuildExtractor(), "a/All.slnx", "<Solution><Import Project=\"a.props\" /></Solution>",
            ["before.All.slnx.targets", "after.All.slnx.targets"], ["Directory.Solution.props", "Directory.Solution.targets", .. above]);
    }

    /// <summary>
    /// What the program or a test runner reads where the build puts what it builds is imported where an item brings it
    /// there: a file copied beside the assembly as xUnit's configuration by its own name, or as either runner's by the
    /// assembly's - of any assembly in a file projects import - and a None or a Content the build takes for the program's
    /// configuration by its own name, whatever its case, wherever it stands; but not one copied below, nor named after
    /// another assembly, nor the testing platform's by its own name, which it reads in the project's directory alone, nor
    /// one left where it is, nor of another type, nor one only its Link names so, nor the project's own beside it, which
    /// is looked for there. One from outside the project that nothing places is copied by its own name beside the
    /// assembly, as the SDK links it.
    /// </summary>
    [Fact]
    public void WhatTheProgramAndItsTestsReadWhereItIsBuilt_IsImported_WhereverAnItemBringsItFrom()
    {
        const string Text = """
            <ItemGroup>
              <Content Include="..\xunit.runner.json" Link="xunit.runner.json" CopyToOutputDirectory="PreserveNewest" />
              <None Include="..\Shared\runner.json" Link="App.testconfig.json" CopyToOutputDirectory="Always" />
              <None Include="config\testconfig.json" TargetPath="testconfig.json" CopyToOutputDirectory="Always" />
              <None Include="..\Shared\Other.xunit.runner.json" Link="Other.xunit.runner.json" CopyToOutputDirectory="Always" />
              <None Include="..\Shared\deep\xunit.runner.json" Link="deep\xunit.runner.json" CopyToOutputDirectory="Always" />
              <None Include="..\Shared\kept\xunit.runner.json" Link="xunit.runner.json" />
              <Content Include="xunit.runner.json" CopyToOutputDirectory="PreserveNewest" />
              <None Include="Properties\App.config" />
              <Content Include="..\Shared\shared.config" Link="app.config" />
              <EmbeddedResource Include="..\Shared\app.config" />
              <None Include="app.config" />
              <Content Include="..\Shared\APP.CONFIG" Link="settings.config" />
            </ItemGroup>
            """;

        Assert.Equal(["3: ../xunit.runner.json", "4: ../Shared/runner.json", "10: Properties/App.config", "14: ../Shared/APP.CONFIG"], Imports(Text));
        Assert.Equal(
            ["1: xunit.runner.json", "1: Any.testconfig.json", "1: deep/Any.testconfig.json"],
            ProjectExtracts.Imports(Props(
                "tests/Directory.Build.props",
                "<Project><ItemGroup><None Include=\"$(MSBuildThisFileDirectory)xunit.runner.json;$(MSBuildThisFileDirectory)Any.testconfig.json;$(MSBuildThisFileDirectory)deep/Any.testconfig.json\" CopyToOutputDirectory=\"PreserveNewest\" /><None Include=\"$(MSBuildThisFileDirectory)testconfig.json\" /></ItemGroup></Project>").Imports));
    }

    /// <summary>
    /// A file that projects import says what it takes in from its own directory alone: what it names from the project's
    /// is another file for each project. What it names stands outside the project, so its code is taken in, and each file
    /// is seen with the directories its wildcard stands for; its imports are from its own directory, and its root
    /// namespace is the project's unless it declares one.
    /// </summary>
    [Fact]
    public void AFileThatProjectsImport_SaysWhatItTakesInFromItsOwnDirectoryAlone()
    {
        const string Text = """
            <Project>
              <Import Project="more.props" />
              <PropertyGroup><AppConfig>app.config</AppConfig></PropertyGroup>
              <ItemGroup>
                <None Include="a.txt;$(MSBuildProjectDirectory)/b.txt;$(MSBuildProjectName).txt" />
                <None Include="$(MSBuildThisFileDirectory)sub/c.txt" Link="c.txt" CopyToOutputDirectory="Always" />
                <Compile Include="$(MSBuildThisFileDirectory)Shared\**\*.cs" />
                <EmbeddedResource Include="$(MSBuildThisFileDirectory)d.txt" />
                <AdditionalFiles Include="$(MSBuildThisFileDirectory)../e.txt" LinkBase="seen" />
              </ItemGroup>
            </Project>
            """;

        var files = Props("build/common.props", Text);

        Assert.Equal(
            ["6: sub/c.txt -> c.txt copied", "7: Shared/**/*.cs -> {dir}{name}{ext}", "8: d.txt -> {dir}{name}{ext}", "9: ../e.txt -> seen/{dir}{name}{ext}"],
            ProjectExtracts.Items(files.Items));
        Assert.Equal(["2: more.props", "9: ../e.txt"], ProjectExtracts.Imports(files.Imports));
        Assert.Null(Props("a.props", "<Project Sdk=\"Microsoft.NET.Sdk\" />").Items);
        Assert.Equal(
            ["1: d.txt -> {dir}{name}{ext} = Acme.{dotted}{name}{ext}"],
            ProjectExtracts.Items(Props("a.props", "<Project><PropertyGroup><RootNamespace>Acme</RootNamespace></PropertyGroup><ItemGroup><EmbeddedResource Include=\"$(MSBuildThisFileDirectory)d.txt\" /></ItemGroup></Project>").Items));
    }

    /// <summary>
    /// A file that stops parsing says what it does up to its fault, the element the fault is in among it, and a solution
    /// takes nothing in.
    /// </summary>
    [Fact]
    public void AFileThatStopsParsing_SaysWhatItDoesUpToItsFault_AndASolutionTakesNothingIn()
    {
        var broken = new MsbuildExtractor().Extract(new CodeFileInput(App, "<Project>\n<Import Project=\"a.props\" />\n<ItemGroup><None Include=\"a.txt\" Link=\"b.txt\"></Wrong><None Include=\"c.txt\" /></ItemGroup>\n</Project>"));

        Assert.Equal(["3: a.txt -> b.txt"], ProjectExtracts.Items(broken.Items));
        Assert.Equal(["2: a.props"], ProjectExtracts.Imports(broken.Imports.Take(1)));
        Assert.Equal([(3, true)], broken.Dynamic.Select(mark => (mark.Line, mark.Unread)));
        Assert.Null(new MsbuildExtractor().Extract(new CodeFileInput("All.slnx", "<Solution><ItemGroup><None Include=\"a.txt\" /></ItemGroup></Solution>")).Items);
    }

    /// <summary>
    /// Linked, a project imports what it is built with where the tree holds it and includes what it takes in, and one
    /// that names no file of the tree is no edge and no doubt: a reference to a project outside the tree is counted as it
    /// would be with no import, and is found through none.
    /// </summary>
    [Fact]
    public void Linked_AProjectImportsWhatItIsBuiltWith_AndTheImportsFindNoName()
    {
        var linked = NpmExtractorTests.Link(
            ("Directory.Build.props", "<Project />"),
            ("src/Directory.Build.props", "<Project />"),
            ("src/App/data/a.json", "{}"),
            (App, "<Project>\n  <ItemGroup>\n    <ProjectReference Include=\"../Missing/Missing.csproj\" />\n    <None Include=\"data/*.json;missing.txt\" />\n    <Content Include=\"data/a.json\" />\n  </ItemGroup>\n</Project>\n"));

        Assert.Equal(
            [("file:src/App/App.csproj", "file:Directory.Build.props", 1), ("file:src/App/App.csproj", "file:src/Directory.Build.props", 1)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)).OrderBy(edge => edge.To, StringComparer.Ordinal));
        Assert.Contains(new CodeEdge("msbuild:src/App/App.csproj", "file:src/App/data/a.json", CodeEdgeKinds.Includes, 5, CodeConfidences.Exact), linked.Edges);
        Assert.Equal(1, linked.External.Values.Sum());
        Assert.DoesNotContain(CodeGraphLimit.OutsideImport, linked.Signs.Values.SelectMany(signs => signs));
    }

    /// <summary>An item that includes the last of the properties <see cref="Doubling"/> makes.</summary>
    private static string Doubled(string first, string between, int times) => $"{Doubling(first, between, times)}<ItemGroup><None Include=\"$(P{times})\" /></ItemGroup>";

    /// <summary>The property <paramref name="first"/> and <paramref name="times"/> more, each of which says the one before twice.</summary>
    private static string Doubling(string first, string between, int times)
        => $"<PropertyGroup><P0>{first}</P0>{string.Concat(Enumerable.Range(1, times).Select(at => $"<P{at}>$(P{at - 1}){between}$(P{at - 1})</P{at}>"))}</PropertyGroup>";

    private static FileExtract Read(string body, string root, string path)
        => new MsbuildExtractor().Extract(new CodeFileInput(path, $"{root}\n{body}\n</Project>\n"));

    /// <summary>What a project whose root element is <paramref name="root"/>, on its first line, takes in by <paramref name="body"/>, from its second.</summary>
    private static string[] Items(string body, string root = "<Project>", string path = App) => ProjectExtracts.Items(Read(body, root, path).Items);

    /// <summary>What a project imports by <paramref name="body"/>, from its second line.</summary>
    private static string[] Imports(string body) => ProjectExtracts.Written(new MsbuildExtractor(), App, $"<Project>\n{body}\n</Project>\n");

    /// <summary>What the file at <paramref name="path"/>, which is no project, says of other files.</summary>
    private static ProjectFiles Props(string path, string text)
    {
        var files = new ProjectFiles(path, text.Split('\n').Length);
        var items = new MsbuildItems(path, project: false, files);

        using var reader = XmlReader.Create(new StringReader(text));

        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    var empty = reader.IsEmptyElement;
                    items.Open(reader, ((IXmlLineInfo)reader).LineNumber);

                    if (empty)
                    {
                        items.Close();
                    }

                    break;

                case XmlNodeType.Text or XmlNodeType.CDATA:
                    items.Add(reader.Value);
                    break;

                case XmlNodeType.EndElement:
                    items.Close();
                    break;
            }
        }

        items.End();
        return files;
    }
}
