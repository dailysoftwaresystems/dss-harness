using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>MSBuild's projects and solutions, held to the contract's kit, and the rules of their own the kit does not name.</summary>
public sealed class MsbuildExtractorTests : CodeGraphExtractorContractTests<MsbuildExtractor>
{
    private const string Shapes = """
        <Project Sdk="Microsoft.NET.Sdk">

          <PropertyGroup>
            <Description>Shapes on a plane. Drawn and measured.</Description>
          </PropertyGroup>

          <ItemGroup>
            <ProjectReference Include="..\Geometry\Geometry.csproj" />
            <ProjectReference Include="../../tests/Shapes.Tests/Shapes.Tests.csproj;$(Root)\src\App\App.csproj"
                              Condition="'$(Configuration)' == 'Debug'" />
            <ProjectReference Include="..\**\*.csproj" />
          </ItemGroup>

        </Project>
        """;

    private const string Geometry = """
        <Project Sdk="Microsoft.NET.Sdk" />
        """;

    private const string Tests = """
        <?xml version="1.0" encoding="utf-8"?>
        <!-- The tests. -->
        <Project Sdk="Microsoft.NET.Sdk">
          <ItemGroup>
            <ProjectReference Include="../../src/Shapes/Shapes.csproj" />
          </ItemGroup>
        </Project>
        """;

    private const string Assets = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><Data>data</Data></PropertyGroup>
          <ItemGroup>
            <None Include="$(Data)/**;../Geometry/Geometry.csproj" Exclude="$(Data)/no/**" Link="seen\%(RecursiveDir)%(Filename)%(Extension)" CopyToOutputDirectory="Always" />
            <None Update="data/a/*.json"><CopyToOutputDirectory>Never</CopyToOutputDirectory></None>
            <EmbeddedResource Include="Res/*" LogicalName="Res.%(Filename).resources" />
            <EmbeddedResource Remove="Res/old/**;Res/a.txt" />
          </ItemGroup>
        </Project>
        """;

    /// <summary>
    /// A project of no SDK that builds its own target by default, in which an MSBuild task naming no target builds another
    /// project for the path it gives under a key: its stored extract holds what it builds by default and the task's run by
    /// default, so a change of what either answers fails under the same version.
    /// </summary>
    private const string Draw = """
        <Project DefaultTargets="Draw">
          <Target Name="Draw">
            <MSBuild Projects="../../src/Shapes/Shapes.csproj">
              <Output TaskParameter="TargetOutputs" ItemName="_Shapes" />
            </MSBuild>
            <ItemGroup>
              <AssemblyMetadata Include="ShapesPath" Value="@(_Shapes)" />
            </ItemGroup>
          </Target>
        </Project>
        """;

    private const string Solution = """
        <Solution>
          <Folder Name="/src/">
            <Project Path="src/Shapes/Shapes.csproj" />
            <Project Path="src\Geometry\Geometry.csproj" />
          </Folder>
          <Project Path="tests/Shapes.Tests/Shapes.Tests.csproj" />
        </Solution>
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("src/Shapes/Shapes.csproj", Shapes)
        {
            Nodes = [new("msbuild:src/Shapes/Shapes.csproj", CodeNodeKinds.Project, (1, 14))],
            Edges =
            [
                new("msbuild:src/Shapes/Shapes.csproj", "msbuild:src/Geometry/Geometry.csproj", CodeEdgeKinds.ProjectReference, 8, CodeConfidences.Unique),
                new("msbuild:src/Shapes/Shapes.csproj", "msbuild:tests/Shapes.Tests/Shapes.Tests.csproj", CodeEdgeKinds.ProjectReference, 9, CodeConfidences.Unique),
            ],
        },
        new("src/Geometry/Geometry.csproj", Geometry)
        {
            Nodes = [new("msbuild:src/Geometry/Geometry.csproj", CodeNodeKinds.Project, (1, 1))],
        },
        new("tests/Shapes.Tests/Shapes.Tests.csproj", Tests)
        {
            Edges = [new("msbuild:tests/Shapes.Tests/Shapes.Tests.csproj", "msbuild:src/Shapes/Shapes.csproj", CodeEdgeKinds.ProjectReference, 5, CodeConfidences.Unique)],
        },
        new("src/Assets/Assets.csproj", Assets)
        {
            Edges = [new("msbuild:src/Assets/Assets.csproj", "file:src/Geometry/Geometry.csproj", CodeEdgeKinds.Includes, 4, CodeConfidences.Exact)],
        },
        new("tools/Draw/Draw.csproj", Draw)
        {
            Nodes = [new("msbuild:tools/Draw/Draw.csproj", CodeNodeKinds.Project, (1, 10))],
        },
        new("Shapes.slnx", Solution)
        {
            Nodes = [new("msbuild:Shapes.slnx", CodeNodeKinds.Project, (1, 7))],
            Edges =
            [
                new("msbuild:Shapes.slnx", "msbuild:src/Shapes/Shapes.csproj", CodeEdgeKinds.ProjectReference, 3, CodeConfidences.Unique),
                new("msbuild:Shapes.slnx", "msbuild:src/Geometry/Geometry.csproj", CodeEdgeKinds.ProjectReference, 4, CodeConfidences.Unique),
                new("msbuild:Shapes.slnx", "msbuild:tests/Shapes.Tests/Shapes.Tests.csproj", CodeEdgeKinds.ProjectReference, 6, CodeConfidences.Unique),
            ],
        },
    ];

    /// <summary>
    /// A project is named by its file name, so a solution and the project it is named after are two, and a solution alone
    /// is marked as one; its header is its root element's line, and its summary the first sentence of its <c>Description</c>, whose key's summary is its whole
    /// value. A reference by a wildcard names
    /// no project, each project of a list is named, and each <c>$(Name)</c> the file writes - into an attribute as into
    /// an element - is a use of the key of that name.
    /// </summary>
    [Fact]
    public void AProject_IsNamedByItsFileName_WithItsHeader_ItsDescription_AndEachProjectItNames()
    {
        var shapes = Extractor.Extract(new CodeFileInput("src/Shapes/Shapes.csproj", Shapes));
        var tests = Extractor.Extract(new CodeFileInput("tests/Shapes.Tests/Shapes.Tests.csproj", Tests));
        var solution = Extractor.Extract(new CodeFileInput("Shapes.slnx", Solution));

        var project = shapes.Nodes[0];
        Assert.Equal(("Shapes.csproj", "src/Shapes/Shapes.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\">", "Shapes on a plane."), (project.Name, project.Qualified, project.Signature, project.Summary));
        Assert.Equal([("msbuild:src/Shapes/Shapes.csproj#Description", "Shapes on a plane. Drawn and measured.")], shapes.Nodes.Skip(1).Select(node => (node.Id.Whole(), node.Summary)));
        Assert.Equal(
            [
                ("Geometry.csproj", CodeEdgeKinds.ProjectReference, 8),
                ("Shapes.Tests.csproj", CodeEdgeKinds.ProjectReference, 9),
                ("App.csproj", CodeEdgeKinds.ProjectReference, 9),
                ("Root", CodeEdgeKinds.Uses, 9),
                ("Configuration", CodeEdgeKinds.Uses, 10),
            ],
            shapes.References.Select(reference => (reference.Name, reference.Kind, reference.Line)));

        // The declaration and the comment before the root are no header.
        Assert.Equal("<Project Sdk=\"Microsoft.NET.Sdk\">", Assert.Single(tests.Nodes).Signature);
        Assert.Equal(("Shapes.slnx", null, CodeSubKinds.Solution), (Assert.Single(solution.Nodes).Name, solution.Nodes[0].Summary, solution.Nodes[0].SubKind));
        Assert.Null(project.SubKind);

        // A solution's Description is no summary of it: a solution has none, and an element so named is something else's.
        Assert.Null(Assert.Single(Extractor.Extract(new CodeFileInput("All.slnx", "<Solution><Description>Not a summary.</Description></Solution>")).Nodes).Summary);
        Assert.All(solution.References, reference => Assert.Equal(CodeEdgeKinds.ProjectReference, reference.Kind));
    }

    /// <summary>A document type's entities are never resolved: one it declares stops the parse where it is used, and what came before is kept.</summary>
    [Fact]
    public void ADocumentTypesEntities_AreNeverResolved()
    {
        const string Text = """
            <?xml version="1.0"?>
            <!DOCTYPE Project [ <!ENTITY outside SYSTEM "file:///etc/hostname"> <!ENTITY inside "In.csproj"> ]>
            <Project>
              <ItemGroup>
                <ProjectReference Include="a/One.csproj" />
                <ProjectReference Include="&inside;" />
                <ProjectReference Include="&outside;" />
              </ItemGroup>
            </Project>
            """;

        var extract = Extractor.Extract(new CodeFileInput("Entity.csproj", Text));

        Assert.Equal(["One.csproj"], extract.References.Select(reference => reference.Name));
        Assert.Equal([(6, DataNodes.Stop)], extract.Dynamic.Select(mark => (mark.Line, mark.Kind)));
        CodeGraphContract.Signed(Extractor, extract, "Entity.csproj");
    }

    /// <summary>
    /// A file that stops parsing is read up to its fault, and marks it: the references before it are kept, the project is
    /// a node, and the line it stops at is dynamic, saying so - so a reference missing after it is never taken for one the
    /// project does not make. One that reads whole marks nothing.
    /// </summary>
    [Fact]
    public void AFileThatStopsParsing_IsReadUpToItsFault_AndMarksIt()
    {
        const string Text = """
            <Project>
              <ItemGroup>
                <ProjectReference Include="a/One.csproj" />
              </Wrong>
                <ProjectReference Include="b/Two.csproj" />
            </Project>
            """;

        var extract = Extractor.Extract(new CodeFileInput("Broken.csproj", Text));

        Assert.Equal(["One.csproj"], extract.References.Select(reference => reference.Name));
        Assert.Equal(("Broken.csproj", 1, 6), (Assert.Single(extract.Nodes).Name, extract.Nodes[0].Start, extract.Nodes[0].End));
        Assert.Equal([new ExtractDynamic(4, "the file stops reading as XML here (The 'ItemGroup' start tag on line 2 position 4 does not match the end tag of 'Wrong'), and nothing after it is read", DataNodes.Stop) { Unread = true }], extract.Dynamic);
        Assert.Empty(Extractor.Extract(new CodeFileInput("src/Shapes/Shapes.csproj", Shapes)).Dynamic);
    }

    /// <summary>
    /// Each <c>$(Name)</c> is read where the file writes it - an attribute's value over several lines, an element's text
    /// beside an entity, a CDATA section - on the line it stands on, each a use of the key of that name an XML file
    /// declares; one a comment writes is none, and none is read past the place the file stops reading as XML.
    /// </summary>
    [Fact]
    public void EachPropertyIsAUseOfAnXmlKey_ReadWhereTheFileWritesIt_AndNeverInAComment()
    {
        const string Text = """
            <Project>
              <PropertyGroup Label="x"
                Condition="'$(One)' ==
                '$(Two)'">
                <Out>&amp;$(Three) <!-- $(Old) --> $(Four)</Out>
                <Note><![CDATA[
                  $(Five) ]]></Note>
              </PropertyGroup>
            </Project>
            <Late Value="$(Late)" />
            """;

        var extract = Extractor.Extract(new CodeFileInput("Uses.csproj", Text));

        Assert.Equal(
            [("One", 3), ("Two", 4), ("Three", 5), ("Four", 5), ("Five", 7)],
            extract.References.Select(reference => (reference.Name, reference.Line)));
        Assert.All(extract.References, reference => Assert.Equal((CodeEdgeKinds.Uses, new ExtractQualifier(CodeQualifierKinds.Key, "xml")), (reference.Kind, reference.Qualifier)));
        Assert.Equal([(10, DataNodes.Stop)], extract.Dynamic.Select(mark => (mark.Line, mark.Kind)));
        CodeGraphContract.Signed(Extractor, extract, "Uses.csproj");
    }

    /// <summary>
    /// A property the project's own <c>PropertyGroup</c> declares is a key of the project's alone, its value its summary;
    /// a <c>$(Name)</c> read as properties are - in a <c>PropertyGroup</c> - reads what its value may be before it, its own
    /// declaration not among them, and one read once every property is - an item's - reads every one; a name the project
    /// declares none of before it reads the key an XML file declares. No other file reaches the project's own: another
    /// project's <c>$(Name)</c> and a C# literal of its name join none of them.
    /// </summary>
    [Fact]
    public void AProjectsOwnProperties_AreItsKeys_WhichItsUsesRead_AndNoOtherFileReaches()
    {
        const string Text = """
            <Project>
              <PropertyGroup>
                <Version>1.0</Version>
                <DefineConstants>$(DefineConstants);TRACE</DefineConstants>
                <Full>$(Version)-full</Full>
              </PropertyGroup>
              <PropertyGroup Condition="'$(Configuration)' == 'Release'">
                <Version>2.0</Version>
              </PropertyGroup>
              <ItemGroup>
                <None Include="$(Version).txt" />
              </ItemGroup>
            </Project>
            """;
        const string Props = """
            <Project>
              <PropertyGroup>
                <DefineConstants>DEBUG</DefineConstants>
              </PropertyGroup>
            </Project>
            """;

        var extract = Extractor.Extract(new CodeFileInput("App.csproj", Text));

        Assert.Equal(
            [
                ("msbuild:App.csproj#Version", "Version", 3, "1.0"),
                ("msbuild:App.csproj#DefineConstants", "DefineConstants", 4, "$(DefineConstants);TRACE"),
                ("msbuild:App.csproj#Full", "Full", 5, "$(Version)-full"),
                ("msbuild:App.csproj#Version~2", "Version", 8, "2.0"),
            ],
            extract.Nodes.Skip(1).Select(node => (node.Id, node.Name, node.Start, node.Summary)));
        Assert.All(extract.Nodes.Skip(1), node => Assert.Equal((CodeSubKinds.Key, "PropertyGroup", "msbuild:App.csproj"), (node.SubKind, node.Scope, node.Parent)));
        Assert.Equal([new ExtractScope("PropertyGroup", false)], extract.Scopes);
        Assert.Equal(
            [
                ("DefineConstants", 4, new ExtractQualifier(CodeQualifierKinds.Key, "xml")),
                ("Version", 5, new ExtractQualifier(CodeQualifierKinds.Own, "msbuild:App.csproj#Version")),
                ("Configuration", 7, new ExtractQualifier(CodeQualifierKinds.Key, "xml")),
                ("Version", 11, new ExtractQualifier(CodeQualifierKinds.Key, "msbuild")),
            ],
            extract.References.Select(reference => (reference.Name, reference.Line, reference.Qualifier)));

        var other = Extractor.Extract(new CodeFileInput("Other.csproj", "<Project>\n  <ItemGroup>\n    <None Include=\"$(Version)\" />\n  </ItemGroup>\n</Project>\n"));
        var code = new CSharpExtractor().Extract(new CodeFileInput("src/Read.cs", "namespace App;\n\npublic static class Read\n{\n    public static string Name() => \"Version\";\n}\n"));
        var linked = CodeGraphLinkerTests.Stood(CodeGraphLinker.Link(
        [
            new CodeGraphFile("App.csproj", "msbuild", extract),
            new CodeGraphFile("Other.csproj", "msbuild", other),
            new CodeGraphFile("Directory.Build.props", "xml", new XmlExtractor().Extract(new CodeFileInput("Directory.Build.props", Props))),
            new CodeGraphFile("src/Read.cs", "csharp", code),
        ]));

        Assert.Equal(
            [
                ("msbuild:App.csproj", "xml:Directory.Build.props#DefineConstants", 4, CodeConfidences.Exact),
                ("msbuild:App.csproj", "msbuild:App.csproj#Version", 5, CodeConfidences.Exact),
                ("msbuild:App.csproj", "msbuild:App.csproj#Version", 11, CodeConfidences.Candidates),
                ("msbuild:App.csproj", "msbuild:App.csproj#Version~2", 11, CodeConfidences.Candidates),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses).Select(edge => (edge.From, edge.To, edge.Line, edge.Confidence)).OrderBy(edge => edge.Line).ThenBy(edge => edge.To, StringComparer.Ordinal));
    }

    /// <summary>
    /// A use read as properties are reads the last declaration before it under no condition - its own or its group's -
    /// which replaces those before, and each after that one: in a group's own attribute and an import's too. A property
    /// that each of two thousand declarations adds to is two thousand uses, each of the one before.
    /// </summary>
    [Fact]
    public void AUseReadInOrder_ReadsTheLastDeclarationUnderNoCondition_AndEachAfterIt()
    {
        const string Text = """
            <Project>
              <PropertyGroup>
                <A>1</A>
                <A>$(A);2</A>
                <A Condition="'$(X)' == ''">$(A);3</A>
                <B>$(A)</B>
              </PropertyGroup>
              <PropertyGroup Condition="'$(A)' == ''">
                <A>$(A);4</A>
              </PropertyGroup>
              <PropertyGroup>
                <C>$(A)</C>
                <A>$(A);5</A>
              </PropertyGroup>
              <Import Project="$(A).props" />
            </Project>
            """;

        Assert.Equal(
            ["4: #A", "5: #A~2", "6: #A~2 #A~3", "8: #A~2 #A~3", "9: #A~2 #A~3", "12: #A~2 #A~3 #A~4", "13: #A~2 #A~3 #A~4", "15: #A~5"],
            Extractor.Extract(new CodeFileInput("A.csproj", Text)).References
                .Where(reference => reference is { Name: "A", Qualifier: { Kind: CodeQualifierKinds.Own } })
                .GroupBy(reference => reference.Line)
                .Select(uses => $"{uses.Key}: {string.Join(' ', uses.Select(use => use.Qualifier!.Name!.Whole()["msbuild:A.csproj".Length..]))}"));

        var added = Extractor.Extract(new CodeFileInput("A.csproj", $"<Project><PropertyGroup>{string.Concat(Enumerable.Repeat("<A>$(A);x</A>", 2_000))}</PropertyGroup></Project>"));

        Assert.Equal(2_000, added.References.Count);
    }

    /// <summary>
    /// A property whose name holds a dot is one place of its path, quoted in brackets and written by the one owner of the
    /// join, and named as it is - MSBuild itself refuses such a name, and XML holds it, and the reader reads what XML parses.
    /// </summary>
    [Fact]
    public void APropertyWhoseNameHoldsADot_IsOnePlaceQuotedInBrackets_NamedAsItIs()
    {
        const string Text = "<Project>\n  <PropertyGroup>\n    <My.Prop>1</My.Prop>\n    <Plain>2</Plain>\n  </PropertyGroup>\n</Project>\n";
        var extract = Extractor.Extract(new CodeFileInput("Weird.csproj", Text));

        Assert.Equal(
            [("msbuild:Weird.csproj#[\"My.Prop\"]", "My.Prop", "[\"My.Prop\"]", "1"), ("msbuild:Weird.csproj#Plain", "Plain", "Plain", "2")],
            extract.Nodes.Where(node => node.SubKind == CodeSubKinds.Key).Select(node => (node.Id.Whole(), node.Name, node.Qualified.Whole(), node.Summary)));
        Assert.Null(extract.WithDigests(Text).Problem("msbuild", 6));
    }

    /// <summary>
    /// What a project builds to run it, rather than to call its code, is each project a reference takes no assembly of -
    /// said as an attribute or as an element - and each an MSBuild task builds for the path of what it builds, with the key
    /// of the assembly's metadata whose value names the list the task's output is put in; a program a key gives the path of
    /// is run with that key, whatever reference also says it is run. Each key the metadata gives by a name it writes is a
    /// key of the project's in no scope; a reference that takes the assembly runs nothing, and one written through a
    /// property names no program.
    /// </summary>
    [Fact]
    public void WhatAProjectBuildsToRunIt_IsAProgramItRuns_WithTheKeyOfItsMetadataItsPathIsGivenUnder()
    {
        const string Text = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <ProjectReference Include="../Core/Core.csproj" />
                <ProjectReference Include="..\App\App.csproj" ReferenceOutputAssembly="false" />
                <ProjectReference Include="../Tool/Tool.csproj">
                  <ReferenceOutputAssembly>false</ReferenceOutputAssembly>
                </ProjectReference>
                <ProjectReference Include="$(Root)/Other/Other.csproj" ReferenceOutputAssembly="false" />
                <AssemblyMetadata Include="Built" Value="today" />
              </ItemGroup>
              <Target Name="EmbedAppPath" BeforeTargets="GetAssemblyAttributes">
                <MSBuild Projects="../App/App.csproj" Targets="GetTargetPath">
                  <Output TaskParameter="TargetOutputs" ItemName="_App" />
                </MSBuild>
                <ItemGroup>
                  <AssemblyAttribute Include="System.Reflection.AssemblyMetadataAttribute">
                    <_Parameter1>AppPath</_Parameter1>
                    <_Parameter2>@(_App->'%(FullPath)')</_Parameter2>
                  </AssemblyAttribute>
                </ItemGroup>
              </Target>
            </Project>

            """;

        var extract = Extractor.Extract(new CodeFileInput("tests/App.Tests/App.Tests.csproj", Text));

        Assert.Equal(
            [("../App/App.csproj", 16, "AppPath"), ("../Tool/Tool.csproj", 5, null)],
            (extract.Runs ?? []).Select(run => (run.Project, run.Line, run.Key)));
        Assert.Equal(
            [("msbuild:tests/App.Tests/App.Tests.csproj#Built", "Built", 9), ("msbuild:tests/App.Tests/App.Tests.csproj#AppPath", "AppPath", 16)],
            extract.Nodes.Where(node => node.SubKind == CodeSubKinds.Key).Select(node => (node.Id.Whole(), node.Name, node.Start)));
        Assert.All(extract.Nodes.Skip(1), node => Assert.Null(node.Scope));
        Assert.Null(extract.WithDigests(Text).Problem("msbuild", 22));

        // A reference that takes the assembly, and a task that asks for no path, run nothing.
        Assert.Null(Extractor.Extract(new CodeFileInput("A.csproj", "<Project><ItemGroup><ProjectReference Include=\"B.csproj\" ReferenceOutputAssembly=\"true\" /></ItemGroup><Target Name=\"T\"><MSBuild Projects=\"C.csproj\" Targets=\"Restore\"><Output TaskParameter=\"TargetOutputs\" ItemName=\"_C\" /></MSBuild><ItemGroup><AssemblyMetadata Include=\"CPath\" Value=\"@(_C)\" /></ItemGroup></Target></Project>\n")).Runs);

        // A task that names no target builds what the project it builds builds by default, which that project's file says.
        var byDefault = Extractor.Extract(new CodeFileInput("A.csproj", "<Project><Target Name=\"T\"><MSBuild Projects=\"C.csproj\"><Output TaskParameter=\"TargetOutputs\" ItemName=\"_C\" /></MSBuild><ItemGroup><AssemblyMetadata Include=\"CPath\" Value=\"@(_C)\" /></ItemGroup></Target></Project>\n"));

        Assert.Equal([("C.csproj", 1, "CPath", true)], (byDefault.Runs ?? []).Select(run => (run.Project, run.Line, run.Key, run.ByDefault)));
        Assert.All(extract.Runs ?? [], run => Assert.False(run.ByDefault));
    }

    /// <summary>
    /// What a project builds where it is built with no target named, as MSBuild takes it, where that gives no path of what
    /// it builds: its own DefaultTargets; its first target where it imports nothing; and none where its file cannot tell - a
    /// value MSBuild computes, or an import's. Nothing where what it builds by default gives its path - an SDK's targets,
    /// which build, or targets of its own that build or give its path - and for a file that is no project: what reads the
    /// extract asks no rule of MSBuild's.
    /// </summary>
    [Fact]
    public void WhatAProjectBuildsByDefault_IsWhatItsFileSays_AndNoneWhereItCannotTell()
    {
        IReadOnlyList<string>? Defaults(string text) => Extractor.Extract(new CodeFileInput("A.csproj", text)).DefaultTargets;

        Assert.Equal(["Pack", "Test"], Defaults("<Project Sdk=\"Microsoft.NET.Sdk\" DefaultTargets=\" Pack ; Test \" />\n"));
        Assert.Null(Defaults("<Project Sdk=\"Microsoft.NET.Sdk\" DefaultTargets=\"Pack;build\" />\n"));
        Assert.Null(Defaults("<Project><Target Name=\"GetTargetPath\" /><Target Name=\"Other\" /></Project>\n"));
        Assert.Null(Defaults("<Project Sdk=\"Microsoft.NET.Sdk\" />\n"));
        Assert.Null(Defaults("<Project><Sdk Name=\"Microsoft.NET.Sdk\" /></Project>\n"));
        Assert.Null(Defaults("<Project><Import Project=\"Sdk.props\" Sdk=\"Microsoft.NET.Sdk\" /></Project>\n"));
        Assert.Equal(["Make"], Defaults("<Project><Target Name=\"Make\" /><Target Name=\"Other\" /></Project>\n"));
        Assert.Empty(Defaults("<Project><Import Project=\"build.targets\" /><Target Name=\"Make\" /></Project>\n")!);
        Assert.Empty(Defaults("<Project DefaultTargets=\"$(Targets)\" />\n")!);
        Assert.Empty(Defaults("<Project />\n")!);
        Assert.Null(Extractor.Extract(new CodeFileInput("Shapes.slnx", Solution)).DefaultTargets);
    }
}
