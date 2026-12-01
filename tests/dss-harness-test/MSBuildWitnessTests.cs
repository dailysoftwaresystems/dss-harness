using System.Security;
using System.Xml.Linq;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Text;

namespace DssHarness.Tests;

/// <summary>
/// What a leg's tests prove of its build, by what MSBuild said as it built the leg and as <c>dotnet test</c> ran: each
/// case is what it was measured to say with a real SDK (<see cref="DotnetTestEndToEndTests"/> runs one).
/// </summary>
public sealed class MSBuildWitnessTests
{
    /// <summary>
    /// Tests that ran everything their build made as a test project, and nothing else, are proved: in any order, over a
    /// project that is none, and over one that makes nothing, which is neither made nor run.
    /// </summary>
    [Fact]
    public void TestsThatRanAllTheirBuildMade_AreProved()
    {
        using var leg = new Leg();

        leg.Lists(("T", true), ("U", true), ("Lib", true), ("Nothing", true));
        leg.Built(("Lib", "Lib.dll", false), ("U", "", true), ("U", "net10.0/U.dll", true), ("U", "net11.0/U.dll", true), ("T", "T.dll", true), ("Nothing", "", false));
        leg.Tested("net11.0/U.dll", "T.dll", "net10.0/U.dll");

        Assert.Null(leg.Unproved());

        leg.Tested("net11.0/U.dll", "T.dll", "net10.0/U.dll", "");

        Assert.Null(leg.Unproved());
    }

    /// <summary>
    /// What a build makes outside the leg's directory - an assembly, or the compiler's own files, as its project says where
    /// - is not the leg's alone, for a build from clean leaves it and another leg's makes it again: nothing is proved, and
    /// each is named, whatever the tests ran.
    /// </summary>
    [Theory]
    [InlineData("T.dll", "{build}/obj/T/release/", null)]
    [InlineData("T.dll", "", null)]
    [InlineData("T.dll", "obj/Release/", "T/obj/Release")]
    [InlineData("T.dll", "../build/v2/obj", "build/v2/obj")]
    [InlineData("../../v2/T.dll", "{build}/obj/T", "build/v2/T.dll")]
    [InlineData("../../../T/bin/T.dll", "obj", "T/bin/T.dll, T/obj")]
    public void WhatABuildMakesOutsideTheLegsDirectory_LeavesNothingProved_NamingIt(string output, string objects, string? outside)
    {
        using var leg = new Leg();

        leg.Lists(("T", true));
        leg.Says("T", output, objects: objects.Replace("{build}", leg.BuildDirectory, StringComparison.Ordinal));
        leg.Witness.EndBuild();
        leg.Tested(output);

        var said = outside is null
            ? null
            : $"its build makes {string.Join(", ", outside.Split(", ").Select(leg.Whole))} outside the leg's build directory, where one "
                + "from clean leaves what it finds, and any other build can make it again: whatever sets OutputPath, "
                + "BaseOutputPath, OutDir, IntermediateOutputPath or BaseIntermediateOutputPath is to set it only where "
                + "$(ArtifactsPath) is empty";

        Assert.Equal(said, leg.Witness.NotKept());
        Assert.Equal(said, leg.Unproved());
    }

    /// <summary>
    /// Where two projects, or two frameworks of one, make one assembly or keep their compiler's files in one directory,
    /// what is there is whichever was built last, so nothing is proved, and they are named. One project built for one
    /// framework twice, as another that uses it can have it be, is the same thing twice.
    /// </summary>
    [Theory]
    [InlineData("a/T", "net10.0", "T.dll", "{build}/obj/a", null)]
    [InlineData("b/T", "net10.0", "U.dll", "{build}/obj/b", null)]
    [InlineData("b/T", "net10.0", "T.dll", "{build}/obj/b", "bin/T.dll")]
    [InlineData("a/T", "net11.0", "T.dll", "{build}/obj/b", "bin/T.dll")]
    [InlineData("b/T", "net10.0", "U.dll", "{build}/obj/a/", "obj/a")]
    public void WhatTwoProjectsBothMake_LeavesNothingProved_NamingThem(string project, string framework, string output, string objects, string? shared)
    {
        using var leg = new Leg();

        string Below(string path) => path.Replace("{build}", leg.BuildDirectory, StringComparison.Ordinal);

        leg.Lists(("a/T", true));
        leg.Says("a/T", "T.dll", objects: Below("{build}/obj/a"));
        leg.Says(project, output, framework: framework, objects: Below(objects));
        leg.Witness.EndBuild();
        leg.Tested("T.dll");

        var said = shared is null
            ? null
            : $"its build makes '{Path.GetFullPath(shared, leg.BuildDirectory)}' more than once, for {leg.Project("a/T")} (net10.0), "
                + $"{leg.Project(project)} ({framework}), so what is there is whichever was built last: projects whose files "
                + "have one name are to be renamed, or given an ArtifactsProjectName each, and a path that leaves out the "
                + "framework is to hold it";

        Assert.Equal(said, leg.Witness.NotKept());
        Assert.Equal(said, leg.Unproved());
    }

    /// <summary>
    /// Where a build made a thing of one project that an earlier one there made of another, MSBuild can take what is there
    /// for its own: nothing is proved, both are named, and the next build starts from clean. So it is whether the earlier
    /// build was of the same solution, or of another that is built beside it, though that came to nothing or has made
    /// something else since. What each makes of one project, for whichever framework, is that project's.
    /// </summary>
    [Theory]
    [InlineData("App.slnx", "b/T", "T.dll", "other", true, true)]
    [InlineData("Other.slnx", "b/T", "T.dll", "other", true, true)]
    [InlineData("Other.slnx", "b/T", "U.dll", "obj/a/", true, true)]
    [InlineData("App.slnx", "b/T", "T.dll", "other", true, false)]
    [InlineData("Other.slnx", "b/T", "U.dll", "obj/a/", true, false)]
    [InlineData("App.slnx", "a/T", "T.dll", "obj/a/", false, true)]
    [InlineData("Other.slnx", "a/T", "T.dll", "obj/a/", false, false)]
    [InlineData("Other.slnx", "b/T", "U.dll", "other", false, true)]
    public void WhatAnEarlierBuildMadeOfAnotherProject_LeavesNothingProved_NamingBoth(string earlier, string project, string output, string objects, bool shared, bool ended)
    {
        using var leg = new Leg();
        var before = leg.Beside(earlier);

        void Says(MSBuildWitness by, string made, string name, string below, string framework = "net10.0")
            => leg.Says(made, name, MSBuildWords.In(leg.BuildDirectory, by.MadeArgument), framework: framework, objects: Path.Combine(leg.BuildDirectory, below));

        void Expect(bool said)
        {
            var place = objects == "other" ? leg.Output("T.dll") : Path.Combine(leg.BuildDirectory, "obj", "a");
            var why = said
                ? $"one thing made of more than one project: '{place}' was made of {leg.Project("a/T")}, {leg.Project("b/T")} since "
                    + "this directory was last started, and MSBuild can take what it made of one for another's"
                : null;

            Assert.Equal(why, leg.Witness.MadeOfAnother());

            why = why is null
                ? null
                : why + "; the next build starts from clean, and where more than one of them is still built, all but one are to "
                    + "be renamed, or given an ArtifactsProjectName each";

            Assert.Equal(why, leg.Witness.NotKept());
            Assert.Equal(why, leg.Unproved());
        }

        before.BeginBuild();

        if (ended)
        {
            Says(before, project, output, objects, "net9.0");
        }
        else
        {
            leg.Makes(project, output, MSBuildWords.In(leg.BuildDirectory, before.MadeArgument), objects);
        }

        leg.Witness.BeginBuild();
        leg.Makes("a/T", "T.dll", leg.MadeIn, "obj/a");
        leg.Lists(("a/T", true));
        Says(leg.Witness, "a/T", "T.dll", "obj/a");
        leg.Witness.EndBuild();
        leg.Tested("T.dll");
        Expect(shared);

        // Built since, of something else: what it made before is still there.
        before = leg.Beside("Other.slnx");
        before.BeginBuild();
        Says(before, "c/V", "V.dll", "obj/V");
        before.BeginBuild();
        Expect(shared);

        leg.Witness.BeginBuild();
        leg.Lists(("a/T", true));
        Says(leg.Witness, "a/T", "T.dll", "obj/a");
        leg.Witness.EndBuild();
        leg.Tested("T.dll");
        Expect(shared);
    }

    /// <summary>
    /// What a project that only began in a build makes can be there too, so where another made the same in that build,
    /// nothing is proved, both are named, and the next build starts from clean.
    /// </summary>
    [Fact]
    public void WhatAProjectThatOnlyBeganMakes_IsMadeOfItToo()
    {
        using var leg = new Leg();

        leg.Witness.BeginBuild();
        leg.Makes("b/T", "T.dll", leg.MadeIn, "obj/b");
        leg.Makes("a/T", "T.dll", leg.MadeIn, "obj/a");
        leg.Lists(("a/T", true));
        leg.Built(("a/T", "T.dll", true));
        leg.Tested("T.dll");

        var said = $"one thing made of more than one project: '{leg.Output("T.dll")}' was made of {leg.Project("a/T")}, {leg.Project("b/T")} "
            + "since this directory was last started, and MSBuild can take what it made of one for another's";

        Assert.Equal(said, leg.Witness.MadeOfAnother());
        Assert.StartsWith(said + "; ", leg.Unproved(), StringComparison.Ordinal);
    }

    /// <summary>
    /// What WPF has MSBuild make beside a project, by another name at each build, makes what it does as that project: one
    /// thing is no more made of two for it. One whose own name is like it is a project.
    /// </summary>
    [Theory]
    [InlineData("T/T_k2v1x0qz_wpftmp.csproj", false)]
    [InlineData("T/T_wpftmp.more.csproj", true)]
    public void WhatABuildMakesBesideAProject_MakesWhatItDoesAsThatOne(string beside, bool another)
    {
        using var leg = new Leg();

        foreach (var _ in new[] { 1, 2 })
        {
            leg.Witness.BeginBuild();
            leg.Lists(("T", true));
            leg.Makes("T", "T.dll", leg.MadeIn, "obj/T");
            leg.Makes(beside, "T.dll", leg.MadeIn, "obj/T");
            leg.Built(("T", "T.dll", true));
        }

        leg.Tested("T.dll");
        Assert.Equal(another, leg.Witness.MadeOfAnother() is not null);
    }

    /// <summary>
    /// What a build made that was stopped as it was said is not known, and no more is what something else than a project
    /// said, as one that says no whole path. So what any build after it made can be what that one left: nothing is proved,
    /// and the next build starts from clean, whatever is said since, until what was said is forgotten with what was made.
    /// </summary>
    [Theory]
    [InlineData("cut.txt", "tests true\nframework", false)]
    [InlineData("cut.makes", "project T.csproj\npath T.dll", false)]
    [InlineData("cut.makes", "project T.csproj\npath T.dll\nobjects obj", true)]
    [InlineData("cut.makes", "project T.csproj\npath T.dll\nobjects obj\n", true)]
    [InlineData("cut.makes", "project {tree}/T.csproj\npath T\0.dll\nobjects obj\n", false)]
    public void WhatABuildThatWasStoppedMade_IsNotKnown_UntilOneStartsFromClean(string said, string cut, bool forgotten)
    {
        using var leg = new Leg();

        leg.Witness.BeginBuild();
        File.WriteAllText(Path.Combine(leg.MadeIn, said), cut.Replace("{tree}", leg.Whole("."), StringComparison.Ordinal));

        foreach (var _ in new[] { 1, 2 })
        {
            leg.Witness.BeginBuild();
            leg.Lists(("T", true));
            leg.Built(("T", "T.dll", true));
            leg.Tested("T.dll");

            const string Why = "what MSBuild said of its build and its tests could not be read: a build that was stopped did not say all it made";

            Assert.Equal((Why, Why, Why), (leg.Witness.MadeOfAnother(), leg.Witness.NotKept(), leg.Unproved()));
        }

        if (forgotten)
        {
            MSBuildWitness.Forget(new HarnessFactory().FileSystem, leg.Whole("."), leg.BuildDirectory);
        }
        else
        {
            Directory.Delete(leg.BuildDirectory, recursive: true);
        }

        leg.Witness.BeginBuild();
        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Tested("T.dll");
        Assert.Equal((null, null, null), (leg.Witness.MadeOfAnother(), leg.Witness.NotKept(), leg.Unproved()));
    }

    /// <summary>Each project says what it makes before its build makes anything, so one that fails has said it, and only where its build is to.</summary>
    [Fact]
    public void WhatAProjectMakes_IsSaidBeforeItIsMade()
    {
        var makes = XElement.Parse(MSBuildWitness.Targets).Elements("Target").Single(target => (string?)target.Attribute("Name") == "_DssHarnessMakes");

        Assert.Equal(("PrepareForBuild", "'$(DssHarnessMade)' != ''"), ((string?)makes.Attribute("BeforeTargets"), (string?)makes.Attribute("Condition")));
        Assert.Equal(
            ["project $([MSBuild]::Escape($(MSBuildProjectFullPath)))", "path $([MSBuild]::Escape($(TargetPath)))", "objects $([MSBuild]::Escape($(IntermediateOutputPath)))"],
            makes.Descendants("_DssHarnessMaking").Select(line => (string?)line.Attribute("Include")));
        Assert.Equal("$(_DssHarnessMakesIn).makes", (string?)makes.Element("WriteLinesToFile")!.Attribute("File"));
        Assert.StartsWith("$(MSBuildThisFileDirectory)$(DssHarnessMade)/", (string)makes.Descendants("_DssHarnessMakesIn").Single(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Each path and each text MSBuild says, it says as it is: escaped, as it would take a <c>;</c> in one for the end of a
    /// line of its own, and a <c>%</c> and two digits for another character.
    /// </summary>
    [Fact]
    public void WhatMSBuildSays_IsSaidAsItIs()
    {
        var says = XElement.Parse(MSBuildWitness.Targets).Elements("Target").Single(target => (string?)target.Attribute("Name") == "_DssHarnessSay");

        Assert.Equal(
            [
                "tests $(_DssHarnessTests)",
                "framework $(TargetFramework)",
                "project $([MSBuild]::Escape($(MSBuildProjectFullPath)))",
                "path $([MSBuild]::Escape($(TargetPath)))",
                "objects $([MSBuild]::Escape($(IntermediateOutputPath)))",
                "command $([MSBuild]::Escape($(_DssHarnessCommand)))",
                "names $(_DssHarnessNamesIt)",
                "designer $([MSBuild]::Escape($(AppDesignerFolder)))",
                "sets $(_DssHarnessSetting)",
                "gives $(_DssHarnessGiving)",
            ],
            says.Descendants("_DssHarnessSaid").Select(line => (string?)line.Attribute("Include")));
        Assert.Equal(
            ["$([MSBuild]::Escape($(CurrentSolutionConfigurationContents)))", "@(_DssHarnessSaid)"],
            says.Elements("WriteLinesToFile").Select(file => (string?)file.Attribute("Lines")));
    }

    /// <summary>
    /// Each file the compile reads and MSBuild compares by its time alone is in the list it is told of: every input the
    /// SDK's own targets give it, but the three lists they keep and what those hold; each culture's resources, and the
    /// template of the settings of its runtime where it is there, which are made again by that list too; and those whose
    /// time MSBuild is not given, which it is given besides.
    /// </summary>
    [Fact]
    public void EachFileACompileReads_ThatMSBuildListsNowhere_IsListed()
    {
        var targets = XElement.Parse(MSBuildWitness.Targets);
        string[] items =
        [
            "Analyzer", "AdditionalFiles", "EditorConfigFiles", "LinkResource", "EmbeddedDocumentation", "EmbeddedFiles",
            "CompiledLicenseFile", "CompileBefore", "CompileAfter", "ManifestNonResxWithNoCultureOnDisk", "EmbeddedResource",
        ];
        string[] properties =
        [
            "ResolvedCodeAnalysisRuleSet", "ApplicationIcon", "Win32Resource", "Win32Manifest", "KeyOriginatorFile", "SourceLink",
            "AssemblyOriginatorKeyFile", "VersionFile", "UseSource", "LoadSource",
            "DirectoryBuildPropsPath", "DirectoryBuildTargetsPath", "DirectoryPackagesPropsPath",
            "UserRuntimeConfig", "CompilerResponseFile", "_DssHarnessAppConfig",
        ];
        var listed = targets.Descendants("_DssHarnessInput").SelectMany(input => ((string)input.Attribute("Include")!).Split(';'));

        string? ConditionOf(string include) => (string?)targets.Descendants("_DssHarnessInput").Single(input => (string?)input.Attribute("Include") == include).Attribute("Condition");

        Assert.Equal(("'%(EmbeddedResource.WithCulture)' == 'true'", "Exists('$(UserRuntimeConfig)')"), (ConditionOf("@(EmbeddedResource)"), ConditionOf("$(UserRuntimeConfig)")));
        Assert.Equal("$(_DssHarnessInputsFile);$(CompilerResponseFile);$(_DssHarnessAppConfig)", (string?)targets.Descendants("CustomAdditionalCompileInputs").Single().Attribute("Include"));

        // The one the SDK's own target gives the compiler, where a property of its own asks for it.
        Assert.Equal(
            [("$(AppConfigForCompiler)", null), ("$(AppConfig)", "'$(AppConfigForCompiler)' == '' and '$(UseAppConfigForCompiler)' == 'true'")],
            targets.Descendants("_DssHarnessAppConfig").Select(one => (one.Value, (string?)one.Attribute("Condition"))));
        Assert.Equal("$(_DssHarnessInputsFile)", (string?)targets.Descendants("GenerateRuntimeConfigurationFilesInputs").Single().Attribute("Include"));

        Assert.Equal(
            items.Select(item => $"@({item})").Concat(properties.Select(property => $"$({property})")).Order(StringComparer.Ordinal),
            listed.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What <c>dotnet test</c> starts is a program beside what was built, or <c>dotnet</c> given what was built. Anything
    /// else, though MSBuild says the project is the one that was built, proves nothing of it, and is named - never what it
    /// is started with, which can hold a secret.
    /// </summary>
    [Theory]
    [InlineData("", "", true)]
    [InlineData("{build}/bin/T.exe", "", true)]
    [InlineData("../build/v/bin/T", "False", true)]
    [InlineData("dotnet", "True", true)]
    [InlineData("/sdk/dotnet.exe", "true", true)]
    [InlineData("mono", "True", true)]
    [InlineData("dotnet", "False", false)]
    [InlineData("T.exe", "True", false)]
    [InlineData("/out/T.exe", "True", false)]
    [InlineData("{build}/bin/publish/T.exe", "", false)]
    public void WhatDotnetTestStarts_IsOfWhatWasBuilt_OrProvesNothing(string command, string names, bool proved)
    {
        using var leg = new Leg();

        command = command.Replace("{build}", leg.BuildDirectory, StringComparison.Ordinal);
        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, command: command, names: names);

        Assert.Equal(
            proved
                ? null
                : $"dotnet test started {(Path.GetFileName(command) == command ? command : leg.Whole(command))}, which is no "
                    + "program of the test project's own that the leg's build made: RunCommand says so, which a project, an "
                    + "option, a variable or a response file set",
            leg.Unproved());
    }

    /// <summary>
    /// Tests that ran what their build did not make prove nothing of it, though they ran all it made too, and each file is
    /// named: what another build left, in another directory or of another configuration.
    /// </summary>
    [Fact]
    public void TestsThatRanAnotherBuild_ProveNothing_NamingEachFile()
    {
        using var leg = new Leg();

        leg.Lists(("T", true));
        leg.Built(("T", "release/T.dll", true));
        leg.Tested("release/T.dll", "elsewhere/T.dll", "debug/T.dll");

        Assert.Equal(
            $"dotnet test ran {leg.Output("debug/T.dll")}, {leg.Output("elsewhere/T.dll")}, which the leg's build did not make: one of "
            + "its options, or a variable or a response file that only one of the two reads, sends it to what another build left",
            leg.Unproved());
    }

    /// <summary>
    /// Tests that ran only some of what their build made prove nothing of it: it names each test project's output they did
    /// not run. Run for one framework, however that is said, they are asked for that framework's alone; where its option
    /// names none, they are asked for each. What stands after -- is the test application's.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(false, "--framework")]
    [InlineData(true, "--framework", "net10.0")]
    [InlineData(true, "--framework:NET10.0")]
    [InlineData(true, "-f=net10.0")]
    [InlineData(true, "-f:net11.0", "-f", "net10.0")]
    [InlineData(false, "--", "--framework", "net11.0")]
    [InlineData(false, "--filter", "--frameworks")]
    public void TestsThatLeftOutWhatTheirBuildMade_ProveNothing_NamingEachFile(bool ofOneFramework, params string[] arguments)
    {
        using var leg = new Leg();

        leg.Lists(("T", true), ("U", true));
        leg.Built(("T", "z.dll", true), ("U", "net10.0/U.dll", true), ("U", "net11.0/U.dll", true));
        leg.Tested("net11.0/U.dll");

        Assert.StartsWith(
            $"dotnet test ran nothing of {leg.Output("net10.0/U.dll")}, {leg.Output("z.dll")}, which the leg's build made as a test project: ",
            leg.Unproved(["test", .. arguments]),
            StringComparison.Ordinal);

        leg.Tested("z.dll", "net10.0/U.dll");

        Assert.Equal(
            ofOneFramework ? null : $"dotnet test ran nothing of {leg.Output("net11.0/U.dll")}",
            leg.Unproved(["test", .. arguments])?.Split(", which")[0]);
    }

    /// <summary>
    /// Tests that dotnet test starts with a launch profile prove nothing, for its arguments can leave tests out: each file
    /// that holds one for a project that was started is named - beside it, or in the directory it keeps its settings in -
    /// unless dotnet test is told to read none. VSTest reads none.
    /// </summary>
    [Theory]
    [InlineData("T/Properties/launchSettings.json", "", true)]
    [InlineData("T/My Project/launchSettings.json", "", true)]
    [InlineData("T/Properties/launchSettings.json", "Properties", true)]
    [InlineData("T/Own/Deep/launchSettings.json", "Own\\Deep", true)]
    [InlineData("T/Properties/launchSettings.json", "Own", false)]
    [InlineData("T/T.run.json", "", true)]
    [InlineData("T/T.run.json", "Own", true)]
    [InlineData("T/launchSettings.json", "", false)]
    [InlineData("U/Properties/launchSettings.json", "", false)]
    [InlineData("Lib/Properties/launchSettings.json", "", false)]
    public void TestsStartedWithALaunchProfile_ProveNothing_NamingItsFile(string file, string designer, bool read)
    {
        using var leg = new Leg();
        var written = leg.Write(file, "{}");

        leg.Lists(("T", true), ("U", true), ("Lib", true));
        leg.Built(("T", "T.dll", true), ("U", "U.dll", true), ("Lib", "Lib.dll", false));
        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, command: "dotnet", names: "True", designer: designer);
        leg.Says("U", "U.dll", leg.TestedIn);

        var said = read
            ? $"dotnet test gives its tests the arguments and variables of the first launch profile in {Path.GetFullPath(written)}, "
                + "which can leave tests out: give it --no-launch-profile"
            : null;

        Assert.Equal(said, leg.Unproved("test"));
        Assert.Equal(said, leg.Unproved("test", "--", "--no-launch-profile"));
        Assert.Null(leg.Unproved("test", "--no-launch-profile"));
    }

    /// <summary>
    /// Tests given a property that can leave some of them out prove nothing where the leg's args do not say it, and each
    /// such property is named, once. One that a project sets is never theirs. One that MSBuild's command line gives is
    /// theirs where they name it or a response file, or have dotnet test give it: by its filter, or by what stands after
    /// --, which says none of the others.
    /// </summary>
    [Theory]
    [InlineData("StartArguments", "", "StartArguments", "--filter", "x", "-p:StartArguments=x", "@more.rsp")]
    [InlineData("VSTestTestCaseFilter StartArguments", "VSTestCLIRunSettings", "StartArguments, VSTestCLIRunSettings, VSTestTestCaseFilter")]
    [InlineData("", "VSTestTestCaseFilter", "VSTestTestCaseFilter", "--filters", "x")]
    [InlineData("", "VSTestTestCaseFilter", "VSTestTestCaseFilter", "--", "--filter", "VSTestTestCaseFilter", "@more.rsp")]
    [InlineData("", "VSTestTestCaseFilter", null, "--filter", "x")]
    [InlineData("", "VSTestTestCaseFilter", null, "--filter=x")]
    [InlineData("", "VSTestTestCaseFilter", null, "--filter:x")]
    [InlineData("", "VSTestTestCaseFilter", null, "-p:vstesttestcasefilter=x")]
    [InlineData("", "VSTestTestCaseFilter", null, "@more.rsp")]
    [InlineData("", "VSTestCLIRunSettings", "VSTestCLIRunSettings", "--filter", "x")]
    [InlineData("", "VSTestCLIRunSettings", null, "--", "x")]
    [InlineData("", "TestingPlatformCommandLineArguments", "TestingPlatformCommandLineArguments", "--filter", "x", "--", "x")]
    [InlineData("", "TestingPlatformCommandLineArguments", null, "-p:TestingPlatformCommandLineArguments=x")]
    public void TestsGivenWhatCanLeaveSomeOut_ProveNothing_UnlessTheLegsArgsSayIt(string sets, string gives, string? named, params string[] arguments)
    {
        using var leg = new Leg();

        leg.Lists(("T", true), ("U", true));
        leg.Built(("T", "T.dll", true), ("U", "U.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, sets: sets, gives: gives);
        leg.Says("U", "U.dll", leg.TestedIn, sets: sets, gives: gives);

        Assert.Equal(
            named is null
                ? null
                : $"dotnet test gives its tests the value of {named}, which can leave tests out, and the leg's args do not say it: a "
                    + "project, a file it imports, a variable or a response file does; remove it there, and give a filter with "
                    + "the leg's args",
            leg.Unproved(["test", .. arguments]));
    }

    /// <summary>
    /// Each property that can leave tests out is cleared as the project is read, which says what the command line gives it,
    /// and has its value back before anything else reads it.
    /// </summary>
    [Fact]
    public void EachPropertyThatCanLeaveTestsOut_IsPutBack()
    {
        var held = XElement.Parse(MSBuildWitness.Targets).Elements("PropertyGroup").Single(group => group.Element("StartArguments") is not null);

        Assert.Equal("'$(DssHarnessTested)' != ''", (string?)held.Attribute("Condition"));
        Assert.Equal(
            [
                ("StartArguments", "_DssHarnessStartArgumentsGiven"),
                ("RunArguments", "_DssHarnessRunArgumentsGiven"),
                ("TestingPlatformCommandLineArguments", "_DssHarnessPlatformArgumentsGiven"),
                ("VSTestTestCaseFilter", "_DssHarnessFilterGiven"),
                ("VSTestCLIRunSettings", "_DssHarnessSettingsGiven"),
            ],
            held.Elements().SkipLast(1).Chunk(4).Select(steps => (steps[1].Name.LocalName, steps[2].Name.LocalName)));
        Assert.All(held.Elements().SkipLast(1).Chunk(4), steps =>
        {
            var property = steps[1].Name.LocalName;

            Assert.Equal(
                [("_DssHarnessHeld", $"$({property})"), (property, string.Empty), (steps[2].Name.LocalName, $"$({property})"), (property, "$(_DssHarnessHeld)")],
                steps.Select(step => (step.Name.LocalName, step.Value)));
        });
        Assert.Equal(("_DssHarnessHeld", string.Empty), (held.Elements().Last().Name.LocalName, held.Elements().Last().Value));
    }

    /// <summary>
    /// What is in the arguments a test application is started with, or in its settings, is a filter by the options that its
    /// frameworks have for one, and not by what only has such a word in it.
    /// </summary>
    [Theory]
    [InlineData("--filter Name=x", true)]
    [InlineData("--report --TREENODE-FILTER /a/b", true)]
    [InlineData("\"--filter\" x", true)]
    [InlineData("--filter-not-class=x", true)]
    [InlineData("-filter x", true)]
    [InlineData("RunConfiguration.TestCaseFilter=x", true)]
    [InlineData("-explicit only", true)]
    [InlineData("--explicit \"only\"", true)]
    [InlineData("--explicit=only", true)]
    [InlineData("--explicit on", false)]
    [InlineData("--results-directory /out/--filtered", false)]
    [InlineData("--output some-filter", false)]
    [InlineData("", false)]
    public void AFilter_IsToldByTheOptionsThereAreForOne(string arguments, bool filters)
    {
        var choice = XElement.Parse(MSBuildWitness.Targets).Descendants("_DssHarnessChoice").Single().Value;

        Assert.Equal(filters, LinearRegex.Compile(choice).IsMatch(arguments));
    }

    /// <summary>
    /// Tests that ran nothing, of a build that made no test project, prove nothing: it is said, with the framework they
    /// were run for.
    /// </summary>
    [Theory]
    [InlineData("dotnet test ran no test project, and what the leg builds holds none")]
    [InlineData("dotnet test ran no test project, and what the leg builds holds none for net9.0", "--framework", "net9.0")]
    public void TestsOfABuildThatMadeNone_ProveNothing(string said, params string[] arguments)
    {
        using var leg = new Leg();

        leg.Lists(("Lib", true));
        leg.Built(("Lib", "Lib.dll", false), ("Nothing", "", false));

        Assert.Equal(said, leg.Unproved(arguments));

        // One that makes nothing is no test that ran.
        leg.Tested("");

        Assert.Equal(said, leg.Unproved(arguments));
    }

    /// <summary>
    /// A solution's tests are those of the projects it builds. One it lists and does not build is not asked for, nor is one
    /// listed with no path, as what is no project's file is, nor one another project uses alone, whose build said so as
    /// well; and tests that ran one of those are proved, as the build made it.
    /// </summary>
    [Fact]
    public void ATestProjectTheSolutionDoesNotBuild_IsNotAskedFor()
    {
        using var leg = new Leg();

        leg.Lists(("T", true), ("Left", false));
        File.WriteAllText(
            Path.Combine(leg.MadeIn, "c.xml"),
            """
            <SolutionConfiguration>
              <ProjectConfiguration BuildProjectInSolution="True">Release|AnyCPU</ProjectConfiguration>
              <ProjectConfiguration AbsolutePath="" BuildProjectInSolution="True">Release|AnyCPU</ProjectConfiguration>
            </SolutionConfiguration>
            """);
        leg.Built(("T", "T.dll", true), ("Used", "Used.dll", true), ("Left", "Left.dll", true));
        leg.Tested("T.dll");

        Assert.Null(leg.Unproved());

        leg.Tested("T.dll", "Used.dll");

        Assert.Null(leg.Unproved());
    }

    /// <summary>
    /// A solution filter's tests are those of the projects it names, from its solution's directory and with either
    /// separator, though MSBuild lists every project of its solution. One whose file says none, or is none, has every one
    /// asked for; and so has a solution, though its file says what a filter's does.
    /// </summary>
    [Fact]
    public void ASolutionFiltersTests_AreOfTheProjectsItNames()
    {
        using var leg = new Leg("filters/Some.slnf");

        leg.Write("filters/Some.slnf", """
            {
              // What it leaves out is built all the same where T uses it.
              "solution": { "path": "..\\App.slnx", "projects": [ "T\\T.csproj", "src/Lib/Lib.csproj", ] },
            }
            """);
        leg.Lists(("T", true), ("U", true), ("src/Lib", true));
        leg.Built(("T", "T.dll", true), ("U", "U.dll", true), ("src/Lib", "Lib.dll", false));
        leg.Tested("U.dll");

        Assert.StartsWith($"dotnet test ran nothing of {leg.Output("T.dll")}, ", leg.Unproved(), StringComparison.Ordinal);

        leg.Tested("T.dll");

        Assert.Null(leg.Unproved());

        foreach (var said in new[]
        {
            "{",
            "{}",
            """{ "solution": { "path": 1 } }""",
            """{ "solution": { "path": null, "projects": [ "T/T.csproj" ] } }""",
            """{ "solution": { "path": "../App.slnx", "projects": [ "T/T.csproj", null ] } }""",
            """{ "solution": { "path": "../App.slnx", "projects": [ "T/T.csproj", "a\u0000" ] } }""",
        })
        {
            leg.Write("filters/Some.slnf", said);

            Assert.StartsWith($"dotnet test ran nothing of {leg.Output("U.dll")}, ", leg.Unproved(), StringComparison.Ordinal);
        }

        using var solution = new Leg();

        solution.Write("App.slnx", """{ "solution": { "path": "App.slnx", "projects": [ "T/T.csproj" ] } }""");
        solution.Lists(("T", true), ("U", true));
        solution.Built(("T", "T.dll", true), ("U", "U.dll", true));
        solution.Tested("T.dll");

        Assert.StartsWith($"dotnet test ran nothing of {solution.Output("U.dll")}, ", solution.Unproved(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A project's tests are its own, and never those of another it uses. Where what is built is no project of a language
    /// whose builds are heard, and no solution, as a file that only builds others, every test project it made is asked for.
    /// </summary>
    [Theory]
    [InlineData("T/T.csproj", false)]
    [InlineData("T/T.FSPROJ", false)]
    [InlineData("dirs.proj", true)]
    public void AProjectsTests_AreItsOwn(string built, bool everyOne)
    {
        using var leg = new Leg(built);

        leg.Built((built, "T.dll", true), ("U", "U.dll", true));
        leg.Tested("T.dll");

        Assert.Equal(everyOne, leg.Unproved() is not null);

        leg.Tested("T.dll", "U.dll");

        Assert.Null(leg.Unproved());
    }

    /// <summary>
    /// What is built of a directory is the one project or solution in it, as MSBuild takes it: a project's tests are then
    /// its own. Where it holds another number of them nothing here says which is, and every test project made is asked for.
    /// </summary>
    [Theory]
    [InlineData(false, "T.csproj")]
    [InlineData(false, "T.csproj", "T.csproj.user", "readme.txt")]
    [InlineData(true, "T.csproj", "Other.proj")]
    [InlineData(true, "T.csproj", "Z.csproj")]
    [InlineData(true, "T.csproj", "All.slnx")]
    [InlineData(true)]
    public void ADirectorysTests_AreThoseOfTheOneProjectInIt(bool everyOne, params string[] holds)
    {
        using var leg = new Leg("some.tests");

        leg.Write("some.tests/below/U.csproj", "<Project />");

        foreach (var name in holds)
        {
            leg.Write("some.tests/" + name, "<Project />");
        }

        leg.Built(("some.tests/T.csproj", "T.dll", true), ("some.tests/below/U.csproj", "U.dll", true));
        leg.Tested("T.dll");

        Assert.Equal(everyOne, leg.Unproved() is not null);

        leg.Tested("T.dll", "U.dll");

        Assert.Null(leg.Unproved());
    }

    /// <summary>
    /// A C#, F# or Visual Basic project that the leg builds and whose build says nothing - as it sets for itself the
    /// property that has it say so - could be a test project nothing runs, so nothing is proved, and it is named. One of
    /// another kind never says, and one the solution does not build was not built. Where none of what is built says
    /// anything, it is named itself, whatever it is.
    /// </summary>
    [Fact]
    public void AProjectWhoseBuildSaidNothing_LeavesNothingProved_NamingIt()
    {
        const string Why = " said nothing, so nothing says which tests it made: a project of it sets CustomAfterDirectoryBuildTargets itself, "
            + "or its MSBuild is older than 17.8, which reads none";

        using (var leg = new Leg())
        {
            leg.Lists(("T", true), ("Native/Native.vcxproj", true), ("Left", false));
            leg.Built(("T", "T.dll", true));
            leg.Tested("T.dll");

            Assert.Null(leg.Unproved());

            leg.Lists(("T", true), ("Silent", true), ("B/B.vbproj", true));

            Assert.Equal($"the build of {leg.Project("B/B.vbproj")}, {leg.Project("Silent")}{Why}", leg.Unproved());
        }

        using (var leg = new Leg("T/T.csproj"))
        {
            leg.Built(("Used", "Used.dll", true));

            Assert.Equal($"the build of {leg.Project("T")}{Why}", leg.Unproved());
        }

        foreach (var built in new[] { "T/T.csproj", "App.slnx", "Some.slnf", "dirs.proj" })
        {
            using var leg = new Leg(built);

            leg.Witness.BeginBuild();
            leg.Witness.EndBuild();
            leg.Tested("T.dll");

            Assert.Equal($"the build of {leg.Project(built)}{Why}", leg.Unproved());
        }
    }

    /// <summary>
    /// Only a build that finished says what its tests are held to. A build that begins says nothing of what the one before
    /// it made, and tests that begin nothing of what an earlier run of them ran; another phase's, and another project's
    /// that shares the directory, are their own.
    /// </summary>
    [Fact]
    public void OnlyABuildThatFinished_SaysWhatItMade()
    {
        using var leg = new Leg();
        var unbuilt = $"no build of '{leg.Project("App.slnx")}' that finished here says what it made, so nothing says what its tests are of; build the leg";

        leg.Witness.BeginBuild();
        Assert.Equal(unbuilt, leg.Unproved());

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Tested("T.dll");
        Assert.Null(leg.Unproved());

        // Another project of the same directory, built and tested between, changes nothing of it.
        var other = leg.Beside("Other.slnx");

        Assert.StartsWith("no build of ", other.Unproved("test", []), StringComparison.Ordinal);
        other.BeginBuild();
        other.EndBuild();
        other.BeginTests("test");
        Assert.Null(leg.Unproved());

        leg.Witness.BeginTests("test-2");
        Assert.Null(leg.Unproved());
        Assert.StartsWith("dotnet test ran nothing of ", leg.Witness.Unproved("test-2", []), StringComparison.Ordinal);

        leg.Witness.BeginTests("test");
        Assert.StartsWith("dotnet test ran nothing of ", leg.Unproved(), StringComparison.Ordinal);

        leg.Tested("T.dll");
        leg.Witness.BeginBuild();
        Assert.Equal(unbuilt, leg.Unproved());
        leg.Witness.EndBuild();
        Assert.NotNull(leg.Unproved());
    }

    /// <summary>What MSBuild said that cannot be read whole proves nothing: a project cut short as it was said, or a list that is none.</summary>
    [Theory]
    [InlineData("cut.txt", "tests true\nframework net10.0\nproject /t/T.csproj", "a project did not say all it is to")]
    [InlineData("cut.txt", "", "a project did not say all it is to")]
    [InlineData("list.xml", "<SolutionConfiguration>", null)]
    public void WhatCannotBeReadWhole_LeavesNothingProved(string file, string text, string? why)
    {
        using var leg = new Leg();

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Tested("T.dll");
        File.WriteAllText(Path.Combine(leg.MadeIn, file), text);

        Assert.StartsWith($"what MSBuild said of its build and its tests could not be read: {why}", leg.Unproved(), StringComparison.Ordinal);
    }

    /// <summary>
    /// While isolated, what MSBuild said that is on another machine names nothing, as isolated work can have written it, so
    /// nothing is proved and nothing is asked of that machine. Where its project keeps its settings is one such, unless
    /// dotnet test reads no launch profile.
    /// </summary>
    [Fact]
    public void WhatIsOnAnotherMachine_NamesNothing_WhileIsolated()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells another machine in a path.");

        const string Elsewhere = @"\\machine.invalid\share";
        const string Unread = "what MSBuild said of its build and its tests could not be read: what is named from ";

        using var leg = new Leg();

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, command: "dotnet", names: "True", designer: Elsewhere);

        using (TestIsolation.Hiding(leg.Whole("secrets")))
        {
            Assert.Null(leg.Unproved("test", "--no-launch-profile"));
            Assert.Equal($"{Unread}'{Path.GetDirectoryName(leg.Project("T"))}' can be no file", leg.Unproved("test"));
        }

        MSBuildWords.Say(leg.MadeIn, leg.Project("U"), Elsewhere + @"\U.dll");
        Assert.StartsWith($@"its build makes {Elsewhere}\U.dll outside the leg's build directory, ", leg.Unproved("test", "--no-launch-profile"), StringComparison.Ordinal);

        using (TestIsolation.Hiding(leg.Whole("secrets")))
        {
            Assert.Equal($"{Unread}'{leg.BuildDirectory}' can be no file", leg.Unproved("test", "--no-launch-profile"));
        }
    }

    /// <summary>What MSBuild said is never read through a link, though one leads to just what it said: nothing is proved.</summary>
    [Fact]
    public void WhatMSBuildSaid_IsNeverReadThroughALink()
    {
        using var leg = new Leg();

        leg.Built(("T", "T.dll", true));

        var said = Directory.EnumerateFiles(leg.MadeIn, "*.txt").Single();

        leg.Lists(("T", true));
        leg.Tested("T.dll");
        Assert.Null(leg.Unproved());

        File.Move(said, leg.Whole("aside.txt"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(said, leg.Whole("aside.txt")));

        var why = leg.Unproved();

        Assert.StartsWith("what MSBuild said of its build and its tests could not be read: '", why, StringComparison.Ordinal);
        Assert.EndsWith(", which the tool never follows in a place an isolated process writes", why, StringComparison.Ordinal);
    }

    /// <summary>
    /// The targets file is the same for every leg and project, and is written only where it is not there as it is: MSBuild
    /// builds again for one that changed. A file that differs is replaced, as is a link put in its place, which is never
    /// written through.
    /// </summary>
    [Fact]
    public void TheTargetsFile_IsWrittenOnlyWhereItIsNotThere()
    {
        using var leg = new Leg();

        leg.Witness.BeginBuild();

        var targets = leg.Witness.Saying(new Dictionary<string, string?>(), [])[MSBuildWitness.Imports]!;
        var written = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        Assert.Equal(MSBuildWitness.Targets, File.ReadAllText(targets));
        Assert.Equal("Project", XDocument.Parse(MSBuildWitness.Targets).Root!.Name.LocalName);

        File.SetLastWriteTimeUtc(targets, written);
        leg.Witness.BeginTests("test");
        leg.Witness.BeginBuild();
        leg.Beside("Other.slnx").BeginBuild();
        Assert.Equal(written, File.GetLastWriteTimeUtc(targets));

        File.WriteAllText(targets, "<Project />");
        leg.Witness.BeginBuild();
        Assert.Equal(MSBuildWitness.Targets, File.ReadAllText(targets));

        var users = leg.Write("users.txt", "the user's own");

        File.Delete(targets);
        TestLinks.OrSkip(() => File.CreateSymbolicLink(targets, users));

        leg.Witness.BeginTests("test");
        Assert.Equal("the user's own", File.ReadAllText(users));
        Assert.Equal((MSBuildWitness.Targets, (FileAttributes)0), (File.ReadAllText(targets), File.GetAttributes(targets) & FileAttributes.ReparsePoint));
    }

    /// <summary>
    /// A process is started with the targets file in the variable MSBuild reads, over what it was started with before:
    /// what that variable named is imported still, but for another leg's file of this one, which this process can be below,
    /// and not for one that only has its name, or is only in a directory of that name; and what the legs build is each
    /// directory whole, for a build alone.
    /// </summary>
    [Fact]
    public void AProcess_IsStartedWithTheTargetsFile_BesideWhatItsVariableNamed()
    {
        using var leg = new Leg();
        var outer = Path.Combine("/outer/build/v", MSBuildWitness.DirectoryName, "witness.targets");

        Dictionary<string, string?> Saying(string? named, params string[] builds)
            => leg.Witness.Saying(new Dictionary<string, string?> { ["Kept"] = "yes", [MSBuildWitness.Imports.ToUpperInvariant()] = named }, builds);

        Assert.Equal("yes", Saying(null)["Kept"]);
        Assert.Equal(Path.Combine(leg.BuildDirectory, MSBuildWitness.DirectoryName, "witness.targets"), Assert.Single(Saying("mine"), set => set.Key.Equals(MSBuildWitness.Imports, StringComparison.OrdinalIgnoreCase)).Value);
        Assert.All(
            new[] { "mine.targets", "/mine/witness.targets", $"/outer/{MSBuildWitness.DirectoryName}/mine.targets" },
            named => Assert.Equal(named, Saying(named)["DssHarnessImports"]));
        Assert.All(new[] { null, "", outer }, named => Assert.DoesNotContain("DssHarnessImports", Saying(named).Keys));
        Assert.DoesNotContain("DssHarnessLegsBuilds", Saying(null).Keys);
        Assert.Equal($"{Path.Combine("a", "**")};{Path.Combine("b", "**")}", Saying(null, "a", "b")["DssHarnessLegsBuilds"]);
    }

    /// <summary>
    /// Where each says it is below the targets file, one argument each, and the same for a file however its path is spelt;
    /// a project's own, and a phase's, whose name is made a directory's.
    /// </summary>
    [Fact]
    public void WhereEachIsSaid_IsItsProjectsOwn_AndItsPhases()
    {
        using var leg = new Leg("src/App.slnx");
        var (made, tested) = (leg.Witness.MadeArgument, MSBuildWitness.TestedArgument(leg.Project("src/App.slnx"), "test"));

        Assert.Matches("^-p:DssHarnessMade=[0-9a-f]{16}/made$", made);
        Assert.Equal(made.Replace("DssHarnessMade", "DssHarnessTested", StringComparison.Ordinal).Replace("/made", "/tested/test", StringComparison.Ordinal), tested);
        Assert.Equal(tested, MSBuildWitness.TestedArgument(leg.Project("src/App.slnx").Replace("App.slnx", "../src/App.slnx", StringComparison.Ordinal), "test"));
        Assert.NotEqual(tested, MSBuildWitness.TestedArgument(leg.Project("App.slnx"), "test"));
        Assert.Matches("/tested/[^/:]+$", MSBuildWitness.TestedArgument(leg.Project("src/App.slnx"), "a/b:c"));
    }

    /// <summary>A leg's build directory, and what MSBuild says there, as its targets file has it say it.</summary>
    private sealed class Leg : IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly IFileSystem _fileSystem = new HarnessFactory().FileSystem;
        private readonly string _built;

        public Leg(string built = "App.slnx")
        {
            _built = Project(built);
            BuildDirectory = _temp.Combine("build", "v");
            Witness = Beside(built);
        }

        public MSBuildWitness Witness { get; }

        public string BuildDirectory { get; }

        /// <summary>Where a build of it says what it made.</summary>
        public string MadeIn => MSBuildWords.In(BuildDirectory, Witness.MadeArgument);

        /// <summary>Where its tests say what they run.</summary>
        public string TestedIn => MSBuildWords.In(BuildDirectory, MSBuildWitness.TestedArgument(_built, "test"));

        /// <summary>A file or directory of its tree, whole.</summary>
        public string Whole(string path) => Path.GetFullPath(path, _temp.Path);

        public MSBuildWitness Beside(string built) => new(_fileSystem, _temp.Path, BuildDirectory, Project(built));

        /// <summary>The file a project is: named, or named by its directory as most are.</summary>
        public string Project(string name)
        {
            var named = Path.HasExtension(name) ? name : $"{name}/{Path.GetFileName(name)}.csproj";

            return Path.GetFullPath(named, _temp.Path);
        }

        public string Output(string name) => Path.GetFullPath($"build/v/bin/{name}", _temp.Path);

        public string Write(string name, string text) => _temp.WriteFile(name.Replace('/', Path.DirectorySeparatorChar), text);

        /// <summary>Has MSBuild list the solution's projects, each built or not, in two lists as several projects can.</summary>
        public void Lists(params (string Project, bool Built)[] projects)
        {
            Directory.CreateDirectory(MadeIn);

            foreach (var old in Directory.EnumerateFiles(MadeIn, "*.xml"))
            {
                File.Delete(old);
            }

            foreach (var name in new[] { "a", "b" })
            {
                File.WriteAllText(
                    Path.Combine(MadeIn, name + ".xml"),
                    "<SolutionConfiguration>\n"
                    + string.Concat(projects.Select(project =>
                        $"  <ProjectConfiguration Project=\"{{{Guid.NewGuid()}}}\" AbsolutePath=\"{SecurityElement.Escape(Path.Combine(Path.GetDirectoryName(Project(project.Project))!, "..", Path.GetFileName(Path.GetDirectoryName(Project(project.Project)))!, Path.GetFileName(Project(project.Project))))}\" BuildProjectInSolution=\"{project.Built}\">Release|AnyCPU</ProjectConfiguration>\n"))
                    + "</SolutionConfiguration>\n");
            }
        }

        /// <summary>Has each project say it was built, its output below the build directory's bin, and the build finish.</summary>
        public void Built(params (string Project, string Output, bool Tests)[] projects)
        {
            foreach (var (project, output, tests) in projects)
            {
                Says(project, output, MadeIn, tests);
            }

            Witness.EndBuild();
        }

        /// <summary>Has dotnet test say it runs each, over what an earlier run of it said.</summary>
        public void Tested(params string[] outputs)
        {
            Witness.BeginTests("test");

            foreach (var output in outputs)
            {
                Says("T", output, TestedIn);
            }
        }

        public string? Unproved(params string[] arguments) => Witness.Unproved("test", arguments);

        /// <summary>Has a project say what it makes, as its build does before it makes anything.</summary>
        public void Makes(string project, string output, string directory, string objects)
            => File.WriteAllText(
                Path.Combine(directory, $"{Guid.NewGuid()}.makes"),
                $"project {Project(project)}\npath {Output(output)}\nobjects {Path.Combine(BuildDirectory, objects)}{Path.DirectorySeparatorChar}\n");

        public void Dispose() => _temp.Dispose();

        /// <summary>
        /// Has a project say one thing it makes, its output below the build directory's bin: for the framework its output's
        /// directory names, or the one given; and where its build does, unless another directory is.
        /// </summary>
        public void Says(
            string project,
            string output,
            string? directory = null,
            bool tests = true,
            string? framework = null,
            string objects = "",
            string command = "",
            string names = "",
            string designer = "",
            string sets = "",
            string gives = "")
            => MSBuildWords.Say(
                directory ?? MadeIn,
                Project(project),
                output.Length == 0 ? string.Empty : Output(output),
                tests,
                framework ?? (output.StartsWith("net", StringComparison.Ordinal) ? output[..output.IndexOf('/', StringComparison.Ordinal)] : "net10.0"),
                objects,
                command,
                names,
                designer,
                sets,
                gives);
    }
}
