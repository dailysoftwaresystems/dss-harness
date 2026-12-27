using System.Security;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Testing;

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
    /// something else since. What each makes of one project, for whichever framework, is that project's. Each earlier build
    /// here ends as the harness ends one, whether it finished or not, which keeps what it said - where its end was never
    /// told, as of a build stopped with the harness that ran it, or one building still, what it made cannot be told: of the
    /// same solution, until the directory starts from clean; of another, for as long as it has not ended, and then as the
    /// same, for it was stopped.
    /// </summary>
    [Theory]
    [InlineData("App.slnx", "b/T", "T.dll", "other", true, true, true)]
    [InlineData("Other.slnx", "b/T", "T.dll", "other", true, true, true)]
    [InlineData("Other.slnx", "b/T", "U.dll", "obj/a/", true, true, true)]
    [InlineData("App.slnx", "b/T", "T.dll", "other", true, false, true)]
    [InlineData("Other.slnx", "b/T", "U.dll", "obj/a/", true, false, true)]
    [InlineData("App.slnx", "a/T", "T.dll", "obj/a/", false, true, true)]
    [InlineData("Other.slnx", "a/T", "T.dll", "obj/a/", false, false, true)]
    [InlineData("Other.slnx", "b/T", "U.dll", "other", false, true, true)]

    // The solution's own earlier build, stopped with the harness before it ended: what it made cannot be told, though what
    // it said makes one thing of two.
    [InlineData("App.slnx", "b/T", "T.dll", "other", true, true, false)]

    // The same, though what it said shares nothing: its end was never told, so nothing says it said all it made.
    [InlineData("App.slnx", "a/T", "T.dll", "obj/a/", false, false, false)]

    // Another solution's build here began and has not ended: what it made cannot be told, though what it said so far shares
    // nothing - and, once it is begun again, it is a build that was stopped.
    [InlineData("Other.slnx", "b/T", "U.dll", "other", false, true, false)]
    public void WhatAnEarlierBuildMadeOfAnotherProject_LeavesNothingProved_NamingBoth(string earlier, string project, string output, string objects, bool shared, bool ended, bool told)
    {
        using var leg = new Leg();
        var before = leg.Beside(earlier);

        void Says(MSBuildWitness by, string made, string name, string below, string framework = "net10.0")
            => leg.Says(made, name, MSBuildWords.In(leg.BuildDirectory, by.MadeArgument), framework: framework, objects: Path.Combine(leg.BuildDirectory, below));

        // What is said where what an earlier build made cannot be told: of one stopped, and of another file's not ended.
        var stopped = told ? null : "a build that was stopped did not say all it made";
        var begun = told || earlier == "App.slnx" ? stopped : $"a build of '{leg.Project(earlier)}' there began and has not ended, so what it made cannot be told";

        void Expect(bool said, string? untold)
        {
            if (untold is not null)
            {
                var unread = $"what MSBuild said of its build and its tests could not be read: {untold}";

                Assert.Equal((unread, unread, unread), (leg.Witness.MadeOfAnother(), leg.Witness.NotKept(), leg.Unproved()));
                return;
            }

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

        // It came to nothing, as the harness ends a build that did not finish.
        if (told)
        {
            before.Ended();
        }

        leg.Witness.BeginBuild();
        leg.Makes("a/T", "T.dll", leg.MadeIn, "obj/a");
        leg.Lists(("a/T", true));
        Says(leg.Witness, "a/T", "T.dll", "obj/a");
        leg.Witness.EndBuild();
        leg.Tested("T.dll");
        Expect(shared, begun);

        // Built since, of something else: what it made before is still there.
        before = leg.Beside("Other.slnx");
        before.BeginBuild();
        Says(before, "c/V", "V.dll", "obj/V");
        before.EndBuild();
        Expect(shared, stopped);

        leg.Witness.BeginBuild();
        leg.Lists(("a/T", true));
        Says(leg.Witness, "a/T", "T.dll", "obj/a");
        leg.Witness.EndBuild();
        leg.Tested("T.dll");
        Expect(shared, stopped);
    }

    /// <summary>
    /// What a project that only began in a build makes can be there too, so where another made the same in that build,
    /// nothing is proved, both are named, and the next build starts from clean. So it stays though a test deletes what that
    /// project said as it began, before a later run that does not build: the harness kept it as the build ended.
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

        foreach (var makes in Directory.EnumerateFiles(leg.BuildDirectory, "*.makes", SearchOption.AllDirectories).ToList())
        {
            File.Delete(makes);
        }

        var again = leg.Beside("App.slnx");

        again.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn);
        again.Reading([], leg.Whole("."), Started());

        Assert.StartsWith(said + "; ", again.Unproved("test", [], Started()), StringComparison.Ordinal);
    }

    /// <summary>
    /// What an earlier version of this tool kept in the build directory of which project each thing there was made of is
    /// read once, as the first build this version keeps it for begins: what it said stays said though it is gone since,
    /// and what it could not tell stays untold.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatAnEarlierVersionKeptOfWhatWasMade_IsReadOnce_AsTheFirstBuildBegins(bool untold)
    {
        using var leg = new Leg();
        var former = Path.Combine(leg.BuildDirectory, MSBuildWitness.DirectoryName, "makers");

        Directory.CreateDirectory(Path.GetDirectoryName(former)!);
        File.WriteAllText(former, untold ? "untold\n" : $"{leg.Output("T.dll")}\n{leg.Project("b/T")}\n");

        leg.Witness.BeginBuild();
        File.Delete(former);
        leg.Lists(("a/T", true));
        leg.Built(("a/T", "T.dll", true));
        leg.Tested("T.dll");

        var said = untold
            ? "what MSBuild said of its build and its tests could not be read: a build that was stopped did not say all it made"
            : $"one thing made of more than one project: '{leg.Output("T.dll")}' was made of {leg.Project("a/T")}, {leg.Project("b/T")} "
                + "since this directory was last started, and MSBuild can take what it made of one for another's";

        Assert.Equal(said, leg.Witness.MadeOfAnother());
    }

    /// <summary>
    /// What the harness keeps of which project each thing was made of, cut as it was written - a thing's place without its
    /// project - tells nothing of what was made, and is said as what a stopped build left is, never raised: nothing is proved
    /// by it, and the next build starts from clean. Red where the lines are taken two by two whatever their count.
    /// </summary>
    [Fact]
    public void WhatIsKeptOfWhatWasMade_CutAsItWasWritten_IsNotKnown_AndNeverRaised()
    {
        using var leg = new Leg();

        leg.Witness.BeginBuild();
        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Tested("T.dll");
        Assert.Null(leg.Witness.MadeOfAnother());
        Assert.Null(leg.Witness.WhyUntold());

        File.AppendAllText(MSBuildWitness.MakersOf(leg.Whole("."), leg.BuildDirectory), $"{leg.Output("U.dll")}\n");

        const string Cut = "a build that was stopped did not say all it made";
        Assert.Equal(Cut, leg.Witness.WhyUntold());
        Assert.Equal($"what MSBuild said of its build and its tests could not be read: {Cut}", leg.Beside("App.slnx").MadeOfAnother());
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
    /// and the next build starts from clean, whatever is said since, until what was said is forgotten with what was made -
    /// by the one owner of that (<see cref="MSBuildWitness.Forget"/>), as a build of the directory starts from clean, and
    /// as the directory is removed.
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
        leg.Witness.Ended();

        foreach (var _ in new[] { 1, 2 })
        {
            leg.Witness.BeginBuild();
            leg.Lists(("T", true));
            leg.Built(("T", "T.dll", true));
            leg.Tested("T.dll");

            const string Why = "what MSBuild said of its build and its tests could not be read: a build that was stopped did not say all it made";

            Assert.Equal((Why, Why, Why), (leg.Witness.MadeOfAnother(), leg.Witness.NotKept(), leg.Unproved()));
        }

        // Forgotten as a build of the directory starts from clean, what it made left; or with the directory, as it is removed.
        if (!forgotten)
        {
            Directory.Delete(leg.BuildDirectory, recursive: true);
        }

        MSBuildWitness.Forget(new HarnessFactory().FileSystem, leg.Whole("."), leg.BuildDirectory);

        leg.Witness.BeginBuild();
        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Tested("T.dll");
        Assert.Equal((null, null, null), (leg.Witness.MadeOfAnother(), leg.Witness.NotKept(), leg.Unproved()));
    }

    /// <summary>
    /// What a build made whose record of it cannot be read is not known either, and that is said as what it is - naming the
    /// record, and why - not as a build that was stopped: of one that finished, a record not whole as the harness saved it
    /// as the build ended; of one that ended unfinished, one that is a link, which is never read through. So it is said by
    /// every build after it, though what they said is whole, until it is forgotten as the directory starts from clean.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatABuildMadeWhoseRecordCannotBeRead_IsNotKnown_NamingTheRecord(bool finished)
    {
        using var leg = new Leg();
        var files = new HarnessFactory().FileSystem;
        var record = Path.Combine(leg.MadeIn, "cut.txt");
        string why;

        leg.Witness.BeginBuild();

        if (finished)
        {
            File.WriteAllText(record, "tests true\nframework");
            leg.Witness.EndBuild();
            record = Path.GetFullPath(Path.Combine(MSBuildWitness.SavedOf(leg.Whole("."), leg.BuildDirectory, leg.Project("App.slnx")), "cut.txt"));
            why = "a project did not say all it is to";
        }
        else
        {
            MSBuildWords.Say(leg.Whole("aside"), leg.Project("T"), leg.Output("T.dll"));
            TestLinks.OrSkip(() => File.CreateSymbolicLink(record, Directory.EnumerateFiles(leg.Whole("aside")).Single()));
            why = Assert.Throws<LinkOnTheWayException>(() => UnfollowedFiles.OpenRead(files, leg.Whole("."), record)).Message;
            leg.Witness.Ended();
        }

        var untold = $"what MSBuild said of its build and its tests could not be read: a build's record of what it made, '{record}', could not be read: {why}";

        foreach (var _ in new[] { 1, 2 })
        {
            leg.Witness.BeginBuild();
            leg.Lists(("T", true));
            leg.Built(("T", "T.dll", true));
            leg.Tested("T.dll");
            Assert.Equal((untold, untold, untold), (leg.Witness.MadeOfAnother(), leg.Witness.NotKept(), leg.Unproved()));
        }

        MSBuildWitness.Forget(files, leg.Whole("."), leg.BuildDirectory);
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
                "platform $(_DssHarnessOnPlatform)",
                "settings $(_DssHarnessSettingsSaid)",
                "hash $(_DssHarnessSettingsHash)",
                "config $(_DssHarnessConfigHash)",
                "variables $([MSBuild]::Escape($(_DssHarnessVariables)))",
                "options $([MSBuild]::Escape($(_DssHarnessOptions)))",
                "starts $([MSBuild]::Escape($(_DssHarnessStarts)))",
                "runs $([MSBuild]::Escape($(_DssHarnessRunsWith)))",
                "base $([MSBuild]::Escape($(_DssHarnessBase)))",
                "named $([MSBuild]::Escape($(_DssHarnessNamedSaid)))",
                "cli $([MSBuild]::Escape($(_DssHarnessCliSettings)$(_DssHarnessCliOptions)))",
                "reports $(_DssHarnessReports)",
                "start $([MSBuild]::Escape($(RunWorkingDirectory)))",
                "calibration $(MSBuildVersion) $(_DssHarnessCalibration)",
                "shown $([MSBuild]::Escape($(_DssHarnessShownSaid)))",
                "hooks $([MSBuild]::Escape($(_DssHarnessHooks)))",
                "built-hooks $([MSBuild]::Escape($(_DssHarnessBuiltHooks)))",
                "built-variables $([MSBuild]::Escape($(_DssHarnessBuiltVariables)))",
                "built-options $([MSBuild]::Escape($(_DssHarnessBuiltOptions)))",
                "built-main $([MSBuild]::Escape($(_DssHarnessBuiltMain)))",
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
    /// theirs where the args typed name it, or have dotnet test give it: by its filter, by its option that lists the tests,
    /// or by what stands after --, which says none of the others; a response file among the args is no argument that names
    /// one. VSTestConsolePath, VSTestTaskAssemblyFile and
    /// VSTestTargets, which run another program, task or targets in place of the SDK's own, are some, as is
    /// TestingPlatformExecutablePath, which has the platform's task start another program. What a test application is
    /// started with is named where its words give it a value of no option, and the run settings VSTest is given on its
    /// command line where one names nothing.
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
    [InlineData("", "VSTestTestCaseFilter", "VSTestTestCaseFilter", "@more.rsp")]
    [InlineData("", "VSTestCLIRunSettings", "VSTestCLIRunSettings", "--filter", "x")]
    [InlineData("", "VSTestCLIRunSettings", null, "--", "x")]
    [InlineData("", "TestingPlatformCommandLineArguments", "TestingPlatformCommandLineArguments", "--filter", "x", "--", "x")]
    [InlineData("", "TestingPlatformCommandLineArguments", null, "-p:TestingPlatformCommandLineArguments=x")]
    [InlineData("VSTestConsolePath", "", "VSTestConsolePath", "-p:VSTestConsolePath=x")]
    [InlineData("", "VSTestConsolePath", "VSTestConsolePath", "--settings", "x")]
    [InlineData("", "VSTestConsolePath", null, "-p:VSTestConsolePath=x")]
    [InlineData("VSTestTaskAssemblyFile", "", "VSTestTaskAssemblyFile", "-p:VSTestTaskAssemblyFile=x")]
    [InlineData("", "VSTestTaskAssemblyFile", null, "-p:VSTestTaskAssemblyFile=x")]
    [InlineData("", "VSTestTargets", "VSTestTargets", "--filter", "x")]
    [InlineData("", "VSTestListTests", null, "--list-tests")]
    [InlineData("", "VSTestListTests", null, "-t")]
    [InlineData("", "VSTestListTests", "VSTestListTests", "--list")]
    [InlineData("", "VSTestListTests", "VSTestListTests", "--", "-t")]
    [InlineData("TestingPlatformExecutablePath", "", "TestingPlatformExecutablePath")]
    [InlineData("", "TestingPlatformExecutablePath", null, "-p:TestingPlatformExecutablePath=x")]
    public void TestsGivenWhatCanLeaveSomeOut_ProveNothing_UnlessTheLegsArgsSayIt(string sets, string gives, string? named, params string[] arguments)
    {
        using var leg = new Leg();

        leg.Lists(("T", true), ("U", true));
        leg.Built(("T", "T.dll", true), ("U", "U.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, sets: sets, gives: gives, options: "_", starts: "_", runs: "_", cli: "_");
        leg.Says("U", "U.dll", leg.TestedIn, sets: sets, gives: gives, options: "_", starts: "_", runs: "_", cli: "_");

        Assert.Equal(named is null ? null : Leaving(named), leg.Unproved(["test", .. arguments]));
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
                ("VSTestSetting", "_DssHarnessSettingFileGiven"),
                ("RunSettingsFilePath", "_DssHarnessRunSettingsFileGiven"),
                ("VSTestConsolePath", "_DssHarnessConsoleGiven"),
                ("VSTestTaskAssemblyFile", "_DssHarnessTaskAssemblyGiven"),
                ("VSTestTargets", "_DssHarnessTestTargetsGiven"),
                ("VSTestListTests", "_DssHarnessListGiven"),
                ("TestingPlatformExecutablePath", "_DssHarnessExecutableGiven"),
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
    /// What a test application is started with, and what VSTest is given on its command line, is counted where a project
    /// gives it: the arguments a project gives a test application, but for what the SDK and the other properties put there,
    /// and a project's run settings for VSTest. VSTest is run by another console program, task or targets where its path
    /// is not the SDK's own, however either is spelt; it lists the tests in place of running them where it is told to so
    /// that its task reads it as true, and the platform's task starts another program where it is told to.
    /// </summary>
    [Fact]
    public void WhatTestsAreStartedWith_IsCountedWhereAProjectGivesIt()
    {
        var chooses = TargetNamed("_DssHarnessChooses");
        var console = chooses.Descendants("_DssHarnessConsole").Single();
        var task = chooses.Descendants("_DssHarnessTaskAssembly").Single();

        Assert.Equal("'$(_DssHarnessOnPlatform)' == 'true' and '$(TestingPlatformCommandLineArguments.Trim())' != ''", GroupHolding(chooses, "TestingPlatformCommandLineArguments"));
        Assert.Equal("'$(_DssHarnessStarted)' != 'true' and '$(VSTestCLIRunSettings.Trim())' != ''", GroupHolding(chooses, "VSTestCLIRunSettings"));
        Assert.Equal("'$(_DssHarnessConsole)' != '' and '$(_DssHarnessConsole)' != '$(_DssHarnessOwnConsole)'", GroupHolding(chooses, "VSTestConsolePath"));
        Assert.Equal(
            "'$(_DssHarnessArguments.Trim())' != '' and '$(_DssHarnessRunArgumentsGiven)' == ''",
            (string?)chooses.Descendants("_DssHarnessSets").Single(item => (string?)item.Attribute("Include") == "RunArguments").Attribute("Condition"));
        Assert.Equal(
            (
                "'$(_DssHarnessOnPlatform)' != 'true' and '$(VSTestConsolePath)' != ''",
                "$([MSBuild]::NormalizePath('$(VSTestConsolePath)'))",
                "$([MSBuild]::NormalizePath('$(MSBuildExtensionsPath)', 'vstest.console.dll'))"),
            ((string?)console.Attribute("Condition"), console.Value, chooses.Descendants("_DssHarnessOwnConsole").Single().Value));
        Assert.Equal("'$(_DssHarnessTaskAssembly)' != '' and '$(_DssHarnessTaskAssembly)' != '$(_DssHarnessOwnTaskAssembly)'", GroupHolding(chooses, "VSTestTaskAssemblyFile"));
        Assert.Equal(
            (
                "'$(_DssHarnessOnPlatform)' != 'true' and '$(VSTestTaskAssemblyFile)' != ''",
                "$([MSBuild]::NormalizePath('$(MSBuildExtensionsPath)', '$(VSTestTaskAssemblyFile)'))",
                "$([MSBuild]::NormalizePath('$(MSBuildExtensionsPath)', 'Microsoft.TestPlatform.Build.dll'))"),
            ((string?)task.Attribute("Condition"), task.Value, chooses.Descendants("_DssHarnessOwnTaskAssembly").Single().Value));
        Assert.Equal("'$(_DssHarnessTestTargets)' != '' and '$(_DssHarnessTestTargets)' != '$(_DssHarnessOwnTestTargets)'", GroupHolding(chooses, "VSTestTargets"));
        Assert.Equal(
            "$([MSBuild]::NormalizePath('$(MSBuildExtensionsPath)', 'Microsoft.TestPlatform.targets'))",
            chooses.Descendants("_DssHarnessOwnTestTargets").Single().Value);
        Assert.Equal("'$(_DssHarnessOnPlatform)' != 'true' and '$(_DssHarnessListsTests)' == 'true'", GroupHolding(chooses, "VSTestListTests"));
        Assert.Equal(
            ("'$(VSTestListTests.Trim())' == 'true' or '$(VSTestListTests.Trim())' == 'on' or '$(VSTestListTests.Trim())' == 'yes' or "
                + "'$(VSTestListTests.Trim())' == '!false' or '$(VSTestListTests.Trim())' == '!off' or '$(VSTestListTests.Trim())' == '!no'", "true"),
            ((string?)chooses.Descendants("_DssHarnessListsTests").Single().Attribute("Condition"), chooses.Descendants("_DssHarnessListsTests").Single().Value));
        Assert.Equal(
            "'$(_DssHarnessOnPlatform)' == 'true' and '$(_DssHarnessStarted)' != 'true' and '$(TestingPlatformExecutablePath)' != ''",
            GroupHolding(chooses, "TestingPlatformExecutablePath"));
        Assert.Equal(
            [
                "$(RunArguments)",
                "$(_DssHarnessArguments.Replace($(TestingPlatformCommandLineArguments), ''))",
                "$(_DssHarnessArguments.Replace($(StartArguments), ''))",
                "$(_DssHarnessArguments.Replace($(_NetCoreRunArguments), ''))",
                "$(_DssHarnessArguments.Replace('\"$(TargetPath)\"', ''))",
            ],
            TargetNamed("_DssHarnessRuns").Descendants("_DssHarnessArguments").Select(step => step.Value));
    }

    /// <summary>
    /// Each property that can leave tests out, and that a project or the command line can give, is told as the one or the
    /// other by whether it holds what the command line alone gives it: a project's where it does not, the command line's
    /// where it does.
    /// </summary>
    [Fact]
    public void WhatTheCommandLineGives_IsToldFromWhatAProjectSets()
    {
        var given = XElement.Parse(MSBuildWitness.Targets).Elements("PropertyGroup").Single(group => group.Element("StartArguments") is not null)
            .Elements().SkipLast(1).Chunk(4).ToDictionary(steps => steps[1].Name.LocalName, steps => steps[2].Name.LocalName, StringComparer.Ordinal);
        var chooses = TargetNamed("_DssHarnessChooses");

        Assert.All(
            new[]
            {
                "TestingPlatformCommandLineArguments", "VSTestTestCaseFilter", "VSTestCLIRunSettings", "VSTestSetting", "RunSettingsFilePath", "VSTestConsolePath",
                "VSTestTaskAssemblyFile", "VSTestTargets", "VSTestListTests", "TestingPlatformExecutablePath",
            },
            property => Assert.Equal(
                [("_DssHarnessSets", $"'$({property})' != '$({given[property]})'"), ("_DssHarnessGives", $"'$({property})' == '$({given[property]})'")],
                chooses.Descendants().Where(item => (string?)item.Attribute("Include") == property).Select(item => (item.Name.LocalName, (string?)item.Attribute("Condition")))));
    }

    /// <summary>
    /// The run settings file is said as the SDK gives VSTest one - the file --settings names, or else the one a project
    /// does - and on VSTest alone, named from the project's directory, with a hash of what it holds where it is there; and
    /// on Microsoft.Testing.Platform the configuration file beside the application, hashed where it is there, and the names
    /// of the variables a project gives the application by either item. A file is hashed where it is one, and what cannot
    /// be hashed is said as not there; each file what the application is started with names is hashed so too, from where
    /// the application starts: where dotnet test starts it, or the project's directory where the platform's own task does.
    /// On Microsoft.Testing.Platform, where that task starts the application, each item of VSTestCLIRunSettings is said as
    /// the arguments are, and each file one names hashed so too; each of those is an item of its own: MSBuild keeps what a
    /// property function returns escaped, so a <c>;</c> in it would keep them all in one, which names no file.
    /// </summary>
    [Fact]
    public void WhatTheTestsRead_IsSaidAsTheSDKGivesIt()
    {
        var chooses = TargetNamed("_DssHarnessChooses");

        (string?, string) Said(string property)
        {
            var said = chooses.Element("PropertyGroup")!.Element(property)!;

            return ((string?)said.Attribute("Condition"), said.Value);
        }

        Assert.Equal(("'$(_DssHarnessOnPlatform)' != 'true'", "$([MSBuild]::ValueOrDefault('$(VSTestSetting)', '$(RunSettingsFilePath)'))"), Said("_DssHarnessSettingsFile"));
        Assert.Equal(("'$(_DssHarnessSettingsFile)' != ''", "$([MSBuild]::NormalizePath('$(MSBuildProjectDirectory)', '$(_DssHarnessSettingsFile)'))"), Said("_DssHarnessSettingsPath"));
        Assert.Equal(("'$(_DssHarnessOnPlatform)' == 'true' and '$(TargetPath)' != ''", "$([System.IO.Path]::ChangeExtension('$(TargetPath)', '.testconfig.json'))"), Said("_DssHarnessConfig"));
        Assert.Equal(("'$(_DssHarnessOnPlatform)' == 'true'", "@(RuntimeEnvironmentVariable, ' ') @(TestingPlatformEnvironmentVariable, ' ')"), Said("_DssHarnessVariables"));
        Assert.Equal(
            ("'$(_DssHarnessStarted)' == 'true'", "$([MSBuild]::NormalizePath('$(MSBuildStartupDirectory)', '$(RunWorkingDirectory)'))"),
            Said("_DssHarnessBase"));
        Assert.Equal(
            ("'$(_DssHarnessStarted)' != 'true' and '$(_DssHarnessOnPlatform)' == 'true'", "$(MSBuildProjectDirectory)"),
            chooses.Element("PropertyGroup")!.Elements("_DssHarnessBase").Skip(1)
                .Select(said => ((string?)said.Attribute("Condition"), said.Value)).Single());
        Assert.Equal(
            ((string?)null, "$(_DssHarnessOptions) $(_DssHarnessStarts) $(_DssHarnessRunsWith) $(_DssHarnessCliOptions)"),
            Said("_DssHarnessNamedIn"));
        Assert.Equal(
            [("_DssHarnessCliItem", "$(VSTestCLIRunSettings)", "'$(VSTestCLIRunSettings)' != ''")],
            chooses.Elements("ItemGroup").First().Elements().Select(item => (item.Name.LocalName, (string?)item.Attribute("Include"), (string?)item.Attribute("Condition"))));
        Assert.Equal(
            [
                ("_DssHarnessNamedPart", "-@(_DssHarnessNamedPart)"),
                ("_DssHarnessNamedPart", MSBuildWitness.EachMatch("$(_DssHarnessNamedIn)", "$(_DssHarnessFiles)")),
                ("_DssHarnessResponsePart", "-@(_DssHarnessResponsePart)"),
                ("_DssHarnessResponsePart", MSBuildWitness.EachMatch("$(_DssHarnessNamedIn)", @"(?<=(?:^|\s)@)\S+")),
                ("_DssHarnessHashedLine", "-@(_DssHarnessHashedLine)"),
                ("_DssHarnessShownLine", "-@(_DssHarnessShownLine)"),
            ],
            chooses.Elements("ItemGroup").Single(group => group.Elements().First().Name.LocalName == "_DssHarnessNamedPart").Elements()
                .Select(item => (item.Name.LocalName, (string?)item.Attribute("Include") ?? $"-{(string?)item.Attribute("Remove")}")));
        Assert.Equal(
            ["@(_DssHarnessNamedPart, ' ')", "@(_DssHarnessResponsePart, ' ')", "$(MSBuildThisFileDirectory)$(DssHarnessTested)/$(_DssHarnessProject)-$(TargetFramework).held/"],
            chooses.Elements("PropertyGroup").SelectMany(group => group.Elements())
                .Where(said => said.Name.LocalName is "_DssHarnessNamedNames" or "_DssHarnessResponseNames" or "_DssHarnessMarks").Select(said => said.Value));

        // Each response file first, each other file a value names after, by the project beside the targets file; the lines
        // it wrote read back, and the directory they and the marks are in made anew before and gone after.
        const string Given = "Base=$([MSBuild]::Escape($(_DssHarnessBase)));Marks=$([MSBuild]::Escape($(_DssHarnessMarks)));Tree=$([MSBuild]::Escape($(_DssHarnessTree)));Packages=$([MSBuild]::Escape($(_DssHarnessPackages)))";
        var steps = chooses.Elements().Where(step => step.Name.LocalName is "RemoveDir" or "MakeDir" or "MSBuild" or "ReadLinesFromFile").Where(step => (string?)step.Attribute("Targets") != "Words").ToList();

        Assert.Equal(
            [
                ("RemoveDir", "$(_DssHarnessMarks)", "'$(_DssHarnessDigests)' == 'true'"),
                ("MakeDir", "$(_DssHarnessMarks)", "'$(_DssHarnessDigests)' == 'true'"),
                ("MSBuild", "Each Names=$([MSBuild]::Escape($(_DssHarnessResponseNames)));Read=true;" + Given, "'$(_DssHarnessResponseNames)' != '' and '$(_DssHarnessDigests)' == 'true'"),
                ("MSBuild", "Each Names=$([MSBuild]::Escape($(_DssHarnessNamedNames)));Read=false;" + Given, "'$(_DssHarnessNamedNames)' != '' and '$(_DssHarnessDigests)' == 'true'"),
                ("ReadLinesFromFile", $"$(_DssHarnessMarks){MSBuildWitness.HashedLines} _DssHarnessHashedLine", $"'$(_DssHarnessDigests)' == 'true' and Exists('$(_DssHarnessMarks){MSBuildWitness.HashedLines}')"),
                ("ReadLinesFromFile", $"$(_DssHarnessMarks){MSBuildWitness.ShownLines} _DssHarnessShownLine", $"'$(_DssHarnessDigests)' == 'true' and Exists('$(_DssHarnessMarks){MSBuildWitness.ShownLines}')"),
                ("RemoveDir", "$(_DssHarnessMarks)", "'$(_DssHarnessDigests)' == 'true'"),
            ],
            steps.Select(step => (
                step.Name.LocalName,
                step.Name.LocalName switch
                {
                    "RemoveDir" or "MakeDir" => (string?)step.Attribute("Directories"),
                    "MSBuild" => $"{(string?)step.Attribute("Targets")} {(string?)step.Attribute("Properties")}",
                    _ => $"{(string?)step.Attribute("File")} {(string?)step.Element("Output")!.Attribute("ItemName")}",
                },
                (string?)step.Attribute("Condition"))));
        Assert.All(steps, step => Assert.Equal("true", (string?)step.Attribute("ContinueOnError")));
        Assert.All(
            steps.Where(step => step.Name.LocalName == "MSBuild"),
            call => Assert.Equal("$(MSBuildThisFileDirectory)witness.responses.proj", (string?)call.Attribute("Projects")));
        Assert.Equal(
            [
                ("$([MSBuild]::Escape($(_DssHarnessSettingsPath)))", "'$(_DssHarnessSettingsPath)' != '' and $([System.IO.File]::Exists('$(_DssHarnessSettingsPath)'))", "Hash", "_DssHarnessSettingsHash"),
                ("$([MSBuild]::Escape($(_DssHarnessConfig)))", "'$(_DssHarnessConfig)' != '' and $([System.IO.File]::Exists('$(_DssHarnessConfig)'))", "Hash", "_DssHarnessConfigHash"),
            ],
            chooses.Elements("GetFileHash").Select(hash => (
                (string?)hash.Attribute("Files"),
                (string?)hash.Attribute("Condition"),
                (string?)hash.Element("Output")!.Attribute("TaskParameter"),
                (string?)hash.Element("Output")!.Attribute("PropertyName") ?? (string?)hash.Element("Output")!.Attribute("ItemName"))));
        Assert.All(chooses.Elements("GetFileHash"), hash => Assert.Equal("true", (string?)hash.Attribute("ContinueOnError")));
        Assert.Equal(
            "@(_DssHarnessHashedLine, '|')",
            chooses.Elements("PropertyGroup").Single(group => group.Element("_DssHarnessNamedSaid") is not null).Element("_DssHarnessNamedSaid")!.Value);
        Assert.Equal("'$(_DssHarnessOnPlatform)' != 'true' and '$(VSTestSetting)' != ''", GroupHolding(chooses, "VSTestSetting"));
        Assert.Equal("'$(_DssHarnessOnPlatform)' != 'true' and '$(VSTestSetting)' == '' and '$(RunSettingsFilePath)' != ''", GroupHolding(chooses, "RunSettingsFilePath"));
    }

    /// <summary>
    /// A run settings file that a project names leaves tests out by what it holds, as VSTest and each adapter read it, its
    /// elements each named and never what they hold: VSTest's filter, by that case alone, wherever its root is, and even
    /// empty; xUnit's explicit tests alone, as its own enumeration parses that, and by that case alone; NUnit's filter, and
    /// MSTest's legacy mode and base classes of other assemblies left out, in any case. Nothing else of it leaves any out.
    /// </summary>
    [Theory]
    [InlineData("<RunSettings><RunConfiguration><TestCaseFilter>Name=x</TestCaseFilter></RunConfiguration></RunSettings>", "RunConfiguration/TestCaseFilter")]
    [InlineData("<RunSettings><RunConfiguration><TestCaseFilter /></RunConfiguration></RunSettings>", "RunConfiguration/TestCaseFilter")]
    [InlineData("<Outer><RunSettings><RunConfiguration><TestCaseFilter>x</TestCaseFilter></RunConfiguration></RunSettings></Outer>", "RunConfiguration/TestCaseFilter")]
    [InlineData("<RunSettings><RunConfiguration><testcasefilter>Name=x</testcasefilter></RunConfiguration></RunSettings>")]
    [InlineData("<RunSettings><TestCaseFilter>x</TestCaseFilter><RunConfiguration><Filter>x</Filter></RunConfiguration></RunSettings>")]
    [InlineData("<RunSettings><Other><RunConfiguration><TestCaseFilter>x</TestCaseFilter></RunConfiguration></Other></RunSettings>")]
    [InlineData("<RunSettings><xUnit><Explicit>only</Explicit></xUnit></RunSettings>", "xUnit/Explicit")]
    [InlineData("<RunSettings><xUnit><Explicit>OFF, Only</Explicit></xUnit></RunSettings>", "xUnit/Explicit")]
    [InlineData("<RunSettings><xUnit><Explicit>2</Explicit></xUnit></RunSettings>", "xUnit/Explicit")]
    [InlineData("<RunSettings><xUnit><Explicit>on,only</Explicit></xUnit></RunSettings>", "xUnit/Explicit")]
    [InlineData("<RunSettings><xUnit><Explicit>on</Explicit></xUnit></RunSettings>")]
    [InlineData("<RunSettings><xUnit><Explicit>sometimes</Explicit></xUnit></RunSettings>")]
    [InlineData("<RunSettings><xunit><Explicit>only</Explicit></xunit></RunSettings>")]
    [InlineData("<RunSettings><nunit><WHERE>cat == x</WHERE></nunit></RunSettings>", "NUnit/Where")]
    [InlineData("<RunSettings><MSTest><ForcedLegacyMode>True</ForcedLegacyMode></MSTest></RunSettings>", "MSTest/ForcedLegacyMode")]
    [InlineData("<RunSettings><MSTest><ForcedLegacyMode>false</ForcedLegacyMode></MSTest></RunSettings>")]
    [InlineData("<RunSettings><MSTestV2><EnableBaseClassTestMethodsFromOtherAssemblies>false</EnableBaseClassTestMethodsFromOtherAssemblies></MSTestV2></RunSettings>", "MSTestV2/EnableBaseClassTestMethodsFromOtherAssemblies")]
    [InlineData("<RunSettings><MSTest><EnableBaseClassTestMethodsFromOtherAssemblies>true</EnableBaseClassTestMethodsFromOtherAssemblies></MSTest></RunSettings>")]
    [InlineData("<?xml version=\"1.0\"?><RunSettings><!-- <TestCaseFilter /> --><RunConfiguration><MaxCpuCount>2</MaxCpuCount></RunConfiguration><LoggerRunSettings /><TestRunParameters><Parameter name=\"TestCaseFilter\" value=\"x\" /></TestRunParameters></RunSettings>")]
    [InlineData("<RunSettings><NUnit><Where>x</Where></NUnit><RunConfiguration><TestCaseFilter>x</TestCaseFilter></RunConfiguration></RunSettings>", "NUnit/Where", "RunConfiguration/TestCaseFilter")]
    public void ARunSettingsFile_LeavesTestsOut_ByWhatItHolds(string held, params string[] leaving)
    {
        using var leg = new Leg();
        var file = leg.Write("T/tests.runsettings", held);

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, sets: "RunSettingsFilePath", settings: "tests.runsettings", hash: Hashed(file));

        Assert.Equal(
            leaving.Length == 0 ? null : Leaving(string.Join(", ", leaving.Select(element => $"RunSettingsFilePath ({element})"))),
            leg.Unproved("test"));
    }

    /// <summary>
    /// A run settings file proves nothing where it cannot be shown to be what VSTest read: it holds something else now than
    /// as the tests began, or was not there then, or is not now; it is no XML, holds a DTD, or holds more than text where a
    /// filter is; or it is read through a link. One outside the tree is read from its volume's root. A file of the old kinds
    /// VSTest never reads, and has MSTest run in its legacy mode.
    /// </summary>
    [Fact]
    public void ARunSettingsFile_ThatCannotBeShownToBeWhatVSTestRead_ProvesNothing()
    {
        using var leg = new Leg();
        using var outside = new TempDirectory();
        const string Filter = "<RunSettings><RunConfiguration><TestCaseFilter>Name=x</TestCaseFilter></RunConfiguration></RunSettings>";
        var file = leg.Write("T/tests.runsettings", "<RunSettings><RunConfiguration><MaxCpuCount>2</MaxCpuCount></RunConfiguration></RunSettings>");
        var unread = NotRead("RunSettingsFilePath");

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));

        void Says(string settings, string hash)
        {
            leg.Witness.BeginTests("test");
            leg.Says("T", "T.dll", leg.TestedIn, sets: "RunSettingsFilePath", settings: settings, hash: hash);
        }

        Says("tests.runsettings", Hashed(file));
        Assert.Null(leg.Unproved("test"));

        Says("tests.runsettings", FileContentHash.Of("<RunSettings />"u8));
        Assert.Equal(unread, leg.Unproved("test"));
        Says("tests.runsettings", string.Empty);
        Assert.Equal(unread, leg.Unproved("test"));
        Says("gone.runsettings", Hashed(file));
        Assert.Equal(unread, leg.Unproved("test"));

        foreach (var held in new[]
        {
            "<RunSettings><RunConfiguration>",
            "<!DOCTYPE RunSettings [<!ENTITY f \"Name=x\">]><RunSettings />",
            "<RunSettings><RunConfiguration><TestCaseFilter><Or>x</Or></TestCaseFilter></RunConfiguration></RunSettings>",
        })
        {
            Says("tests.runsettings", Hashed(leg.Write("T/tests.runsettings", held)));
            Assert.Equal(unread, leg.Unproved("test"));
        }

        Says("tests.testsettings", string.Empty);
        Assert.Equal(Leaving("RunSettingsFilePath (MSTest/ForcedLegacyMode)"), leg.Unproved("test"));

        var far = outside.WriteFile("far.runsettings", Filter);

        Says(far, Hashed(far));
        Assert.Equal(Leaving("RunSettingsFilePath (RunConfiguration/TestCaseFilter)"), leg.Unproved("test"));

        File.Move(far, leg.Whole("aside.runsettings"));
        File.Delete(file);
        TestLinks.OrSkip(() => File.CreateSymbolicLink(file, leg.Whole("aside.runsettings")));
        Says("tests.runsettings", Hashed(file));
        Assert.Equal(unread, leg.Unproved("test"));
    }

    /// <summary>
    /// While isolated, a run settings file in a place the isolation hides is read as one that is not there, though the hash
    /// MSBuild wrote says what it holds: what of it a message named would tell isolated work what it holds.
    /// </summary>
    [Fact]
    public void ARunSettingsFile_TheIsolationHides_IsNotRead()
    {
        using var leg = new Leg();
        var hidden = leg.Write("secrets/tests.runsettings", "<RunSettings><RunConfiguration><TestCaseFilter>Name=x</TestCaseFilter></RunConfiguration></RunSettings>");

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, sets: "RunSettingsFilePath", settings: hidden, hash: Hashed(hidden));

        Assert.Equal(Leaving("RunSettingsFilePath (RunConfiguration/TestCaseFilter)"), leg.Unproved("test"));

        using (TestIsolation.Hiding(leg.Whole("secrets")))
        {
            Assert.Equal(NotRead("RunSettingsFilePath"), leg.Unproved("test"));
        }
    }

    /// <summary>
    /// The run settings file that dotnet test is given is the args' where they name it, by its option or its property; a
    /// response file among them is no argument that names it - one that names the property is the work's, as a
    /// Directory.Build.rsp is, and the property is named with the file - and one that a project sets is never theirs.
    /// </summary>
    [Theory]
    [InlineData(true, "--settings", "x.runsettings")]
    [InlineData(true, "--settings=x.runsettings")]
    [InlineData(true, "-s", "x.runsettings")]
    [InlineData(true, "-s:x.runsettings")]
    [InlineData(true, "-p:VSTestSetting=x.runsettings")]
    [InlineData(false, "@more.rsp")]
    [InlineData(false, "--", "--settings", "x.runsettings")]
    [InlineData(false, "--setting", "x.runsettings")]
    [InlineData(false, "-p:RunSettingsFilePath=x.runsettings")]
    public void ARunSettingsFile_IsTheArgs_WhereTheyNameIt(bool theirs, params string[] arguments)
    {
        using var leg = new Leg();
        var file = leg.Write("T/tests.runsettings", "<RunSettings><RunConfiguration><TestCaseFilter>Name=x</TestCaseFilter></RunConfiguration></RunSettings>");
        var more = leg.Write("more.rsp", "--settings x.runsettings\n");
        var leaving = Leaving("VSTestSetting (RunConfiguration/TestCaseFilter)");

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, gives: "VSTestSetting", settings: "tests.runsettings", hash: Hashed(file));

        Assert.Equal(theirs ? null : arguments[0] == "@more.rsp" ? Leaving($"VSTestSetting (RunConfiguration/TestCaseFilter) in '{more}'") : leaving, leg.Unproved(["test", .. arguments]));

        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, sets: "VSTestSetting", settings: "tests.runsettings", hash: Hashed(file));

        Assert.Equal(leaving, leg.Unproved(["test", .. arguments]));
    }

    /// <summary>
    /// The configuration file beside a test application of Microsoft.Testing.Platform leaves tests out, or passes tests that
    /// failed, by what it holds, each entry named with the file and never what it holds: an option that its command-line
    /// options turn on, but those that leave none out, by names in any case; xUnit's explicit tests alone; MSTest's base
    /// classes of other assemblies left out; and a variable it sets that would. It is read with comments and trailing commas.
    /// </summary>
    [Theory]
    [InlineData("""{ "commandLineOptions": { "filter-uid": ["x"] } }""", "commandLineOptions/filter-uid")]
    [InlineData("""{ "commandLineOptions": { "ignore-exit-code": "2;8" } }""", "commandLineOptions/ignore-exit-code")]
    [InlineData("""{ "commandLineOptions": { "filter-uid": [], "treenode-filter": false, "list-tests": "False" } }""")]
    [InlineData("""{ "CommandLineOptions": { "Results-Directory": "x", "report-trx": true, "coverage": true, "diagnostic-verbosity": "trace", "crashdump": true, "hangdump-timeout": "5m", "no-progress": true, "no-ansi": true, "output": "detailed", "timeout": "1h" } }""")]
    [InlineData("// one\n{ \"xUnit\": { \"Explicit\": \"only\", }, /* two */ }", "xUnit/Explicit")]
    [InlineData("""{ "xunit": { "explicit": "on" }, "mstest": { "enableBaseClassTestMethodsFromOtherAssemblies": true } }""")]
    [InlineData("""{ "mstest": { "enableBaseClassTestMethodsFromOtherAssemblies": false } }""", "mstest/enableBaseClassTestMethodsFromOtherAssemblies")]
    [InlineData("""{ "environmentVariables": { "TESTINGPLATFORM_EXITCODE_IGNORE": "8", "commandLineOptions__filter": "x", "PLAIN": "x", "commandLineOptions__no-ansi": "true" } }""", "environmentVariables/TESTINGPLATFORM_EXITCODE_IGNORE", "environmentVariables/commandLineOptions__filter")]
    [InlineData("""{ "platformOptions": { "filter": "x" }, "commandLineOptions": 5 }""")]
    public void ATestApplicationsConfigurationFile_LeavesTestsOut_ByWhatItHolds(string held, params string[] leaving)
    {
        using var leg = new Leg();
        var config = Path.ChangeExtension(leg.Output("T.dll"), ".testconfig.json");

        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        File.WriteAllText(config, held);
        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, platform: "true", config: Hashed(config));

        Assert.Equal(
            leaving.Length == 0 ? null : Leaving(string.Join(", ", leaving.Select(entry => $"{entry} in '{config}'"))),
            leg.Unproved("test"));
    }

    /// <summary>
    /// The configuration file beside a test application proves nothing where it cannot be shown to be what the application
    /// read: it holds something else now, or was there and is not now, or was not there then and is now; it is no JSON
    /// object; or it is read through a link. Where the args name another, or the tests are VSTest's, it is never read.
    /// </summary>
    [Fact]
    public void ATestApplicationsConfigurationFile_ThatCannotBeShownToBeWhatItRead_ProvesNothing()
    {
        using var leg = new Leg();
        var config = Path.ChangeExtension(leg.Output("T.dll"), ".testconfig.json");
        var unread = NotRead($"'{config}'");

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));

        void Says(string hash, string platform = "true")
        {
            leg.Witness.BeginTests("test");
            leg.Says("T", "T.dll", leg.TestedIn, platform: platform, config: hash);
        }

        Says(string.Empty);
        Assert.Null(leg.Unproved("test"));

        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        File.WriteAllText(config, """{ "commandLineOptions": { "filter-uid": ["x"] } }""");
        Assert.Equal(unread, leg.Unproved("test"));

        Says(FileContentHash.Of("{}"u8));
        Assert.Equal(unread, leg.Unproved("test"));

        Says(Hashed(config));
        Assert.Equal(Leaving($"commandLineOptions/filter-uid in '{config}'"), leg.Unproved("test"));
        Assert.Null(leg.Unproved("test", "--config-file", "x.json"));
        Assert.Null(leg.Unproved("test", "--config-file=x.json"));

        // Named as each application reads what dotnet test hands it: in any case, by one dash after '--', in a response file.
        leg.Write("named.rsp", "\"-CONFIG-FILE\" x.json");
        Assert.Null(leg.Unproved("test", "--CONFIG-FILE:x.json"));
        Assert.Null(leg.Unproved("test", "--", "-Config-File", "x.json"));
        Assert.Null(leg.Unproved("test", "--", "@named.rsp"));

        Says(Hashed(config), platform: string.Empty);
        Assert.Null(leg.Unproved("test"));

        foreach (var held in new[] { "[1]", "{ \"commandLineOptions\": ", "\"x\"" })
        {
            File.WriteAllText(config, held);
            Says(Hashed(config));
            Assert.Equal(unread, leg.Unproved("test"));
        }

        var aside = leg.Whole("aside.json");

        File.Move(config, aside);
        Says(Hashed(aside));
        Assert.Equal(unread, leg.Unproved("test"));

        File.WriteAllText(aside, "{}");
        TestLinks.OrSkip(() => File.CreateSymbolicLink(config, aside));
        Says(Hashed(aside));
        Assert.Equal(unread, leg.Unproved("test"));
    }

    /// <summary>
    /// A variable that dotnet test is started with leaves the tests of Microsoft.Testing.Platform out, or passes those that
    /// failed, by what it holds, as the platform reads its configuration from variables, unless the args name it; it is named
    /// and never what it holds. VSTest reads none of them.
    /// </summary>
    [Theory]
    [InlineData("TESTINGPLATFORM_EXITCODE_IGNORE", "2", true)]
    [InlineData("TESTINGPLATFORM_EXITCODE_IGNORE", "", false)]
    [InlineData("xUnit__explicit", "only", true)]
    [InlineData("XUNIT__EXPLICIT", "2", true)]
    [InlineData("xUnit__explicit", "On", false)]
    [InlineData("mstest__enableBaseClassTestMethodsFromOtherAssemblies", "false", true)]
    [InlineData("mstest__enableBaseClassTestMethodsFromOtherAssemblies", "true", false)]
    [InlineData("commandLineOptions__filter-uid__0", "x", true)]
    [InlineData("commandLineOptions__ignore-exit-code", "8", true)]
    [InlineData("commandLineOptions__list-tests", "false", false)]
    [InlineData("commandLineOptions__results-directory", "x", false)]
    [InlineData("commandLineOptions__results-directory__0", "x", false)]
    [InlineData("commandLineOptions__report-trx", "true", false)]
    [InlineData("TESTINGPLATFORM_TELEMETRY_OPTOUT", "1", false)]
    public void AVariableTheTestsAreStartedWith_LeavesThemOut_ByWhatItHolds(string name, string value, bool leaves)
    {
        using var leg = new Leg();

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, platform: "true");

        Assert.Equal(leaves ? Leaving(name) : null, leg.Witness.Unproved("test", ["test"], Started((name, value))));
        Assert.Null(leg.Witness.Unproved("test", ["test", "-e", $"{name}={value}"], Started((name, value))));

        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn);

        Assert.Null(leg.Witness.Unproved("test", ["test"], Started((name, value))));
    }

    /// <summary>
    /// A variable that a project gives its test application is said by its name alone, and leaves its tests out where one of
    /// that name can, whatever the args say.
    /// </summary>
    [Fact]
    public void AVariableAProjectGivesItsTests_LeavesThemOut_ByItsName()
    {
        using var leg = new Leg();

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, platform: "true", variables: "PLAIN xUnit__explicit TESTINGPLATFORM_EXITCODE_IGNORE commandLineOptions__report-trx");

        Assert.Equal(Leaving("TESTINGPLATFORM_EXITCODE_IGNORE, xUnit__explicit"), leg.Unproved("test"));
        Assert.Equal(Leaving("TESTINGPLATFORM_EXITCODE_IGNORE, xUnit__explicit"), leg.Unproved("test", "-e", "TESTINGPLATFORM_EXITCODE_IGNORE=0", "@more.rsp"));
    }

    /// <summary>
    /// What a test application is started with leaves its tests out option by option, as MSBuild says it: an option that
    /// leaves none out is not counted, by its name in any case and with its values; one that can, or that is not known, is
    /// named with its property, as is a value given to no option, and words that cannot be told apart are counted whole. An
    /// option is a word of one dash or two before any other character, as the platform reads one: one dash alone, two or
    /// three are values, so <c>---config-file</c> names no file and counts as a value no option is given. The arguments a
    /// project gives an application of Microsoft.Testing.Platform, those it starts with, the rest of what dotnet test
    /// starts it with, and, where the platform's own task starts it, each item of VSTestCLIRunSettings that task gives it as
    /// an argument are each read so, by the one rule a configuration file's options are read by.
    /// </summary>
    [Theory]
    [InlineData("TestingPlatformCommandLineArguments", "", null)]
    [InlineData(
        "TestingPlatformCommandLineArguments",
        "--results-directory=out --Report-Trx --report-trx-filename=r.trx --no-progress --no-ansi --output=_ --timeout _ _ --coverage --diagnostic-verbosity=_ --crashdump --hangdump-timeout _",
        null)]
    [InlineData("TestingPlatformCommandLineArguments", "--filter-class=_", "TestingPlatformCommandLineArguments (--filter-class)")]
    [InlineData("TestingPlatformCommandLineArguments", "--no-progress --treenode-filter _ -x", "TestingPlatformCommandLineArguments (--treenode-filter), TestingPlatformCommandLineArguments (-x)")]
    [InlineData("TestingPlatformCommandLineArguments", "--list-tests:_", "TestingPlatformCommandLineArguments (--list-tests)")]
    [InlineData("TestingPlatformCommandLineArguments", "--report-trx --report", "TestingPlatformCommandLineArguments (--report)")]
    [InlineData("TestingPlatformCommandLineArguments", "_ --no-progress", "TestingPlatformCommandLineArguments")]
    [InlineData("TestingPlatformCommandLineArguments", "!", "TestingPlatformCommandLineArguments")]
    [InlineData("TestingPlatformCommandLineArguments", "--timeout \"1h\"", "TestingPlatformCommandLineArguments")]
    [InlineData("TestingPlatformCommandLineArguments", "---config-file x.json", "TestingPlatformCommandLineArguments")]
    [InlineData("TestingPlatformCommandLineArguments", "--timeout - -- ---x", null)]
    [InlineData("StartArguments", "--timeout _ --ignore-exit-code=_", "StartArguments (--ignore-exit-code)")]
    [InlineData("RunArguments", "--no-ansi --maximum-failed-tests _", "RunArguments (--maximum-failed-tests)")]
    [InlineData("VSTestCLIRunSettings", "--no-progress", null)]
    [InlineData("VSTestCLIRunSettings", "--filter-uid _", "VSTestCLIRunSettings (--filter-uid)")]
    [InlineData("VSTestCLIRunSettings", "_ _", "VSTestCLIRunSettings")]
    public void WhatATestApplicationIsStartedWith_LeavesTestsOut_OptionByOption(string property, string words, string? leaving)
    {
        using var leg = new Leg();

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says(
            "T",
            "T.dll",
            leg.TestedIn,
            sets: property,
            platform: "true",
            options: property == "TestingPlatformCommandLineArguments" ? words : "--filter _",
            starts: property == "StartArguments" ? words : "--filter _",
            runs: property == "RunArguments" ? words : "--filter _",
            cli: property == "VSTestCLIRunSettings" ? words : "");

        Assert.Equal(leaving is null ? null : Leaving(leaving), leg.Unproved("test"));
    }

    /// <summary>
    /// A file that what a test application is started with names is read for what it holds, where it holds what it did as
    /// the tests were about to run, through no link, from where the application starts: a response file for the arguments it
    /// holds, read by the words of its lines as the platform reads it, a line that is blank or starts with a <c>#</c> skipped
    /// and a double quote holding a word whole - an option among them read as any is; a run
    /// settings file for each element of it that leaves tests out, and a configuration file for each entry, each named in a
    /// response file too where it was hashed as well. One that cannot be read so has nothing
    /// proved: changed, not there then, hidden by the isolation, read through a link, no XML or JSON as it is to be, named
    /// from where the application starts where that is not said, though a file of that name is beside the project, given
    /// no name, named in a response file alone, or a response file in one.
    /// </summary>
    [Fact]
    public void AFileTheArgumentsName_IsReadAsItWasWhenTheTestsBegan()
    {
        using var leg = new Leg();
        var run = leg.Whole("run");
        var plain = leg.Write("run/plain.rsp", "--no-progress\n  --report-trx --results-directory x");
        var more = leg.Write("run/more.rsp", "--no-progress --filter-uid x");
        var quoted = leg.Write("run/quoted.rsp", "--timeout \"1h\" \"--filter-uid\" x");
        var notes = leg.Write("run/notes.rsp", "--no-progress\r\n# --filter-uid x\r\n\n  --no-ansi  \r\n");
        var nested = leg.Write("run/nested.rsp", "@plain.rsp");
        var naming = leg.Write("run/naming.rsp", "--config-file cfg/x.json");
        var beside = leg.Write("T/plain.rsp", "--no-progress");
        var broken = leg.Write("run/broken.json", "{ \"commandLineOptions\": ");
        var cut = leg.Write("run/cut.runsettings", "<RunSettings><RunConfiguration>");
        var settings = leg.Write("run/a.runsettings", "<RunSettings><RunConfiguration><TestCaseFilter>Name=x</TestCaseFilter></RunConfiguration></RunSettings>");
        var config = leg.Write("run/cfg/x.json", """{ "commandLineOptions": { "filter-uid": ["x"] } }""");
        var unread = NotRead("TestingPlatformCommandLineArguments");

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));

        string? Unproved(string options, string start, params string[] hashed)
        {
            leg.Witness.BeginTests("test");
            leg.Says(
                "T",
                "T.dll",
                leg.TestedIn,
                sets: "TestingPlatformCommandLineArguments",
                platform: "true",
                options: options,
                @base: start,
                named: string.Join('|', hashed));

            return leg.Unproved("test");
        }

        static string Held(string file) => Hashed(file) + file;

        Assert.Null(Unproved("--results-directory=out @plain.rsp", run, Held(plain)));
        Assert.Equal(Leaving("TestingPlatformCommandLineArguments (--filter-uid)"), Unproved("@more.rsp", run, Held(plain), Held(more)));
        Assert.Equal(Leaving("TestingPlatformCommandLineArguments (--filter-uid)"), Unproved("@quoted.rsp", run, Held(quoted)));
        Assert.Null(Unproved("@notes.rsp", run, Held(notes)));
        Assert.Equal(Leaving("TestingPlatformCommandLineArguments (RunConfiguration/TestCaseFilter)"), Unproved("--settings=a.runsettings", run, Held(settings)));
        Assert.Equal(Leaving("TestingPlatformCommandLineArguments (RunConfiguration/TestCaseFilter)"), Unproved("--settings a.runsettings", run, Held(settings)));
        Assert.Equal(Leaving($"commandLineOptions/filter-uid in '{config}'"), Unproved("--config-file:cfg/x.json", run, Held(config)));
        Assert.Equal(Leaving($"commandLineOptions/filter-uid in '{config}'"), Unproved($"--config-file={config}", string.Empty, Held(config)));
        Assert.Equal(Leaving($"commandLineOptions/filter-uid in '{config}'"), Unproved("@naming.rsp", run, Held(naming), Held(config)));

        Assert.Equal(unread, Unproved("@plain.rsp", string.Empty, Held(plain), Held(beside)));
        Assert.Equal(unread, Unproved("@plain.rsp", run));
        Assert.Equal(unread, Unproved("@plain.rsp", run, FileContentHash.Of("--filter-uid x"u8).ToUpperInvariant() + plain));
        Assert.Null(Unproved("@nested.rsp", run, Held(nested), Held(plain)));
        Assert.Equal(unread, Unproved("@nested.rsp", run, Held(nested)));
        Assert.Equal(unread, Unproved("@naming.rsp", run, Held(naming)));
        Assert.Equal(unread, Unproved("--settings", run, Held(settings)));
        Assert.Equal(unread, Unproved("--config-file=broken.json", run, Held(broken)));
        Assert.Equal(unread, Unproved("--settings=cut.runsettings", run, Held(cut)));

        using (TestIsolation.Hiding(run))
        {
            Assert.Equal(unread, Unproved("@more.rsp", run, Held(more)));
        }

        File.Move(more, leg.Whole("aside.rsp"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(more, leg.Whole("aside.rsp")));
        Assert.Equal(unread, Unproved("@more.rsp", run, Held(more)));
    }

    /// <summary>
    /// Where the platform's own task starts a test application, each item of VSTestCLIRunSettings is an argument it is
    /// given, after TestingPlatformCommandLineArguments, and is read as those are: an option that leaves no test out is not
    /// counted, one that can is named with its property, a value no option is given counts, and a run settings file or a
    /// configuration file one names is read for what it holds, from where the application starts; one that cannot be read
    /// has nothing proved. Where dotnet test starts the application itself, the property is VSTest's run settings alone.
    /// </summary>
    [Fact]
    public void AFileTheSettingsItemsName_IsReadAsTheArgumentsAre()
    {
        using var leg = new Leg();
        var run = leg.Whole("run");
        var settings = leg.Write("run/a.runsettings", "<RunSettings><RunConfiguration><TestCaseFilter>Name=x</TestCaseFilter></RunConfiguration></RunSettings>");
        var plain = leg.Write("run/plain.runsettings", "<RunSettings><RunConfiguration><MaxCpuCount>1</MaxCpuCount></RunConfiguration></RunSettings>");
        var config = leg.Write("run/cfg/x.json", """{ "commandLineOptions": { "filter-uid": ["x"] } }""");
        var unread = NotRead("VSTestCLIRunSettings");

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));

        string? Unproved(string cli, params string[] hashed)
        {
            leg.Witness.BeginTests("test");
            leg.Says("T", "T.dll", leg.TestedIn, sets: "VSTestCLIRunSettings", platform: "true", cli: cli, @base: run, named: string.Join('|', hashed));

            return leg.Unproved("test");
        }

        static string Held(string file) => Hashed(file) + file;

        Assert.Null(Unproved("--no-progress"));
        Assert.Equal(Leaving("VSTestCLIRunSettings (--filter-uid)"), Unproved("--filter-uid _"));
        Assert.Equal(Leaving("VSTestCLIRunSettings"), Unproved("_ _"));
        Assert.Equal(Leaving("VSTestCLIRunSettings (RunConfiguration/TestCaseFilter)"), Unproved("--settings a.runsettings", Held(settings)));
        Assert.Null(Unproved("--settings plain.runsettings", Held(plain)));
        Assert.Equal(Leaving($"commandLineOptions/filter-uid in '{config}'"), Unproved($"--config-file={config}", Held(config)));
        Assert.Equal(unread, Unproved("--settings gone.runsettings"));
    }

    /// <summary>
    /// A response file read as dotnet test began is looked up again as the tests end by the one rule MSBuild tells a response
    /// file by - its full path, its case ignored (<see cref="MSBuildResponseFiles.Names"/>) -: named then in another case, it
    /// is that file where the file system finds the name in another case, proved by what it held as the tests began; where
    /// the file system does not, that name is no file there, so the file read then proves nothing, naming it.
    /// </summary>
    [Fact]
    public void AResponseFileReadAsTheTestsBegan_IsLookedUpAgainByItsFullPath_ItsCaseIgnored()
    {
        using var leg = new Leg();
        var startedIn = leg.Whole(".");
        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        var more = leg.Write("More.rsp", "--no-restore\n");
        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, gives: string.Empty);
        var folds = PathCase.In(new HarnessFactory().FileSystem, startedIn).Equals("a", "A");

        leg.Witness.Reading(["test", "{project}", "@More.rsp"], startedIn, Started());

        Assert.Equal(folds ? null : NotRead($"'{more}'"), leg.Witness.Unproved("test", ["test", "{project}", "@more.rsp"], Started()));
    }

    /// <summary>
    /// Every response file MSBuild reads as dotnet test begins is judged by what it names, never what it holds, and a
    /// <c>@</c> among the leg's args excuses nothing by itself: one that gives a property that can leave tests out - the
    /// nearest Directory.Build.rsp above the project, the MSBuild.rsp beside it, one the args name, or one those name - leaves
    /// nothing proved, naming the property and the file. A property the args type is the leg's, as a typed argument wins
    /// over a response file's. A harmless one leaves everything proved. What the targets never see counts too: a variable
    /// a response file gives the application, in either spelling of its option, and on the platform what stands after --;
    /// on VSTest that is VSTest's own,
    /// given as VSTestCLIRunSettings, whose element is named with the file. One that no longer holds what it held when
    /// dotnet test began, or that could not be read then, proves nothing, naming the file; and a property MSBuild's command
    /// line gave that no file names is named alone.
    /// </summary>
    [Fact]
    public void AResponseFile_IsJudgedByWhatItNames_NamingTheFile()
    {
        using var leg = new Leg();
        var startedIn = leg.Whole(".");

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));

        void Says(string platform = "", string gives = "VSTestTestCaseFilter", string cli = "")
        {
            leg.Witness.BeginTests("test");
            leg.Says("T", "T.dll", leg.TestedIn, gives: gives, platform: platform, cli: cli);
        }

        // MSBuild's command line gave the filter, and nothing that can be read says where: named alone - a response file
        // among the args being no argument that names a property, whatever its own name says.
        Says();
        Assert.Equal(Leaving("VSTestTestCaseFilter"), leg.Unproved("test", "{project}"));
        Assert.Equal(Leaving("VSTestTestCaseFilter"), leg.Unproved("test", "{project}", "@VSTestTestCaseFilter.rsp"));

        // The nearest above names it, with no @ among the args and with one, which excuses nothing by itself.
        var above = leg.Write(MSBuildResponseFiles.AboveName, "-p:VSTestTestCaseFilter=Name=s3cret\n");
        leg.Write("args.rsp", "--no-restore\n");
        var named = Leaving($"VSTestTestCaseFilter in '{above}'");

        Assert.Equal(named, leg.Unproved("test", "{project}"));
        Assert.Equal(named, leg.Unproved("test", "{project}", "@args.rsp"));

        // The args typed give it too: they win over a response file's, and it is the leg's.
        Assert.Null(leg.Unproved("test", "{project}", "--filter", "Name=two"));
        Assert.Null(leg.Unproved("test", "{project}", "-p:VSTestTestCaseFilter=Name=two"));

        // One the args name, and one that names: looked for where dotnet test was started, and read only through the args.
        leg.Write(MSBuildResponseFiles.AboveName, "-p:Marked=1\n");
        var nested = leg.Write("nested.rsp", "-p:VSTestTestCaseFilter=Name=s3cret\n");
        leg.Write("args.rsp", "@nested.rsp\n");

        Assert.Equal(Leaving($"VSTestTestCaseFilter in '{nested}'"), leg.Unproved("test", "{project}", "@args.rsp"));
        Assert.Equal(Leaving("VSTestTestCaseFilter"), leg.Unproved("test", "{project}"));

        // The one beside the project.
        leg.Write("args.rsp", "--no-restore\n");
        var beside = leg.Write(MSBuildResponseFiles.BesideName, "-p:VSTestTestCaseFilter=Name=s3cret\n");

        Assert.Equal(Leaving($"VSTestTestCaseFilter in '{beside}'"), leg.Unproved("test", "{project}", "@args.rsp"));

        // Harmless ones: everything is proved.
        leg.Write(MSBuildResponseFiles.BesideName, "-p:Marked=1\n");
        Says(gives: "");
        Assert.Null(leg.Unproved("test", "{project}", "@args.rsp"));
        Assert.Null(leg.Unproved("test", "{project}"));

        // What the targets never see: on the platform a variable a response file gives the application, and what stands after --.
        var unseen = leg.Write(MSBuildResponseFiles.AboveName, "-e TESTINGPLATFORM_EXITCODE_IGNORE=0\n-- --filter-uid x\n");
        Says(platform: "true", gives: "");
        Assert.Equal(Leaving($"-- in '{unseen}', TESTINGPLATFORM_EXITCODE_IGNORE in '{unseen}'"), leg.Unproved("test", "{project}"));

        // The same options with their variable joined to them: -e:NAME=VALUE and --environment=NAME=VALUE.
        var joined = leg.Write(MSBuildResponseFiles.AboveName, "-e:TESTINGPLATFORM_EXITCODE_IGNORE=0\n--environment=xUnit__explicit=only\n--environment:commandLineOptions__filter-uid=x\n");
        Says(platform: "true", gives: "");
        Assert.Equal(
            Leaving($"TESTINGPLATFORM_EXITCODE_IGNORE in '{joined}', commandLineOptions__filter-uid in '{joined}', xUnit__explicit in '{joined}'"),
            leg.Unproved("test", "{project}"));

        // On VSTest what stands after -- is VSTest's own, given as VSTestCLIRunSettings: its element is named with the file.
        var settings = leg.Write(MSBuildResponseFiles.AboveName, "-- RunConfiguration.TestCaseFilter=x\n");
        Says(gives: "VSTestCLIRunSettings", cli: "RunConfiguration.TestCaseFilter=_");
        Assert.Equal(Leaving($"VSTestCLIRunSettings (RunConfiguration/TestCaseFilter) in '{settings}'"), leg.Unproved("test", "{project}"));

        // One that no longer holds what it held when dotnet test began proves nothing, naming the file.
        var kept = leg.Write(MSBuildResponseFiles.AboveName, "-p:Marked=1\n");
        Says(gives: "");
        leg.Witness.Reading(["test", "{project}"], startedIn, Started());
        leg.Write(MSBuildResponseFiles.AboveName, "-p:Marked=2\n");
        Assert.Equal(NotRead($"'{kept}'"), leg.Witness.Unproved("test", ["test", "{project}"], Started()));

        // One that could not be read when dotnet test began: the same.
        Assert.Equal(NotRead($"'{leg.Whole("gone.rsp")}'"), leg.Unproved("test", "{project}", "@gone.rsp"));

        // And one that changed in the other direction: from harmless to naming a property.
        leg.Witness.Reading(["test", "{project}"], startedIn, Started());
        leg.Write(MSBuildResponseFiles.AboveName, "-p:VSTestTestCaseFilter=Name=s3cret\n");
        Assert.Equal(NotRead($"'{above}'"), leg.Witness.Unproved("test", ["test", "{project}"], Started()));
    }

    /// <summary>
    /// The run settings VSTest is given on its command line leave tests out setting by setting, as MSBuild says them: by
    /// each element of a section that leaves tests out where it is in a run settings file - by its case where VSTest or the
    /// adapter reads it so, below its section alone, and below the root alone, as one named deeper makes a node nothing
    /// reads back - by the one rule a file's element is: whatever it is given where its value is never said, and by the form
    /// that is said where one is, as <c>_</c> is none of them; the last value given for a key is the one that counts; and
    /// all of them, where one names nothing or they cannot be told apart. On Microsoft.Testing.Platform they are the
    /// application's, and count whatever they hold.
    /// </summary>
    [Theory]
    [InlineData("", "", null)]
    [InlineData("RunConfiguration.MaxCpuCount=_;MSTest.DeploymentEnabled=_; ;TestRunParameters.Parameter(name=_", "", null)]
    [InlineData("RunConfiguration.TestCaseFilter=_", "", "VSTestCLIRunSettings (RunConfiguration/TestCaseFilter)")]
    [InlineData("runconfiguration.TestCaseFilter=_", "", null)]
    [InlineData(" nunit.WHERE =_;RunConfiguration.MaxCpuCount=_", "", "VSTestCLIRunSettings (NUnit/Where)")]
    [InlineData("xUnit.Explicit=_;MSTestV2.ForcedLegacyMode=_", "", null)]
    [InlineData("xUnit.Explicit=only;MSTestV2.ForcedLegacyMode=true", "", "VSTestCLIRunSettings (MSTestV2/ForcedLegacyMode), VSTestCLIRunSettings (xUnit/Explicit)")]
    [InlineData("xUnit.Explicit=on;MSTestV2.ForcedLegacyMode=false;MSTest.EnableBaseClassTestMethodsFromOtherAssemblies=true", "", null)]
    [InlineData("xUnit.Explicit=OFF, Only;MSTestV2.EnableBaseClassTestMethodsFromOtherAssemblies=false", "", "VSTestCLIRunSettings (MSTestV2/EnableBaseClassTestMethodsFromOtherAssemblies), VSTestCLIRunSettings (xUnit/Explicit)")]
    [InlineData("xUnit.Explicit=3;mstest.FORCEDLEGACYMODE=true", "", "VSTestCLIRunSettings (MSTest/ForcedLegacyMode), VSTestCLIRunSettings (xUnit/Explicit)")]
    [InlineData("xUnit.Explicit=on;xUnit.Explicit=only", "", "VSTestCLIRunSettings (xUnit/Explicit)")]
    [InlineData("xUnit.Explicit=only;xUnit.Explicit=on", "", null)]
    [InlineData("RunConfiguration.TestCaseFilter.Below=_;RunConfiguration=_", "", null)]
    [InlineData("RunSettings.RunConfiguration.TestCaseFilter=_", "", null)]
    [InlineData("A.B.RunConfiguration.TestCaseFilter=_;RunConfiguration.TestCaseFilter=_", "", "VSTestCLIRunSettings (RunConfiguration/TestCaseFilter)")]
    [InlineData("RunConfiguration.MaxCpuCount=_;_", "", "VSTestCLIRunSettings")]
    [InlineData("!", "", "VSTestCLIRunSettings")]
    [InlineData("RunConfiguration.MaxCpuCount=_", "true", "VSTestCLIRunSettings")]
    public void WhatVSTestIsGivenOnItsCommandLine_LeavesTestsOut_SettingBySetting(string cli, string platform, string? leaving)
    {
        using var leg = new Leg();

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, sets: "VSTestCLIRunSettings", platform: platform, cli: cli);

        Assert.Equal(leaving is null ? null : Leaving(leaving), leg.Unproved("test"));
    }

    /// <summary>
    /// The run settings VSTest is given on its command line are said setting by setting and never what one gives: split as
    /// VSTest splits them, at each line's end and each <c>;</c>, each by what it names and its value as <c>_</c>, one that
    /// names nothing as <c>_</c> - but the value of a setting whose leaving tests out depends on it as the form MSBuild is
    /// told of it (<see cref="MSBuildWitness.CommandLineSettingSteps"/>, made of the table a file's elements are judged
    /// by), and as <c>_</c> where it is none of them. Nothing is left to tell apart: a property function sees the value
    /// unescaped, as VSTest's task does (measured with the .NET SDK 11.0.100). On Microsoft.Testing.Platform none is said.
    /// </summary>
    [Theory]
    [InlineData("", "")]
    [InlineData("RunConfiguration.TestCaseFilter=Name=s3cret;RunConfiguration.MaxCpuCount=1", "RunConfiguration.TestCaseFilter=_;RunConfiguration.MaxCpuCount=_")]
    [InlineData("RunConfiguration.TestCaseFilter=x=y", "RunConfiguration.TestCaseFilter=_")]
    [InlineData("s3cret;\n  ;NUnit.Where=cat == s3cret\r\nxUnit.Explicit=", "_;; ;NUnit.Where=_;;xUnit.Explicit=_")]
    [InlineData("Run\tConfiguration .TestCaseFilter = x;=y", "Run Configuration .TestCaseFilter =_;=_")]
    [InlineData("RunConfiguration.ResultsDirectory=%TEMP%", "RunConfiguration.ResultsDirectory=_")]
    [InlineData("xUnit.Explicit=only", "xUnit.Explicit=only")]
    [InlineData("xUnit.Explicit=OFF, Only", "xUnit.Explicit=OFF, Only")]
    [InlineData("xUnit.Explicit=2", "xUnit.Explicit=2")]
    [InlineData("xUnit.Explicit=s3cret", "xUnit.Explicit=_")]
    [InlineData("MSTest.ForcedLegacyMode=True;MSTestV2.EnableBaseClassTestMethodsFromOtherAssemblies=FALSE", "MSTest.ForcedLegacyMode=true;MSTestV2.EnableBaseClassTestMethodsFromOtherAssemblies=false")]
    [InlineData("MSTest.ForcedLegacyMode = yes", "MSTest.ForcedLegacyMode =_")]
    [InlineData("MSTest.ForcedLegacyMode=trueX", "MSTest.ForcedLegacyMode=_")]
    [InlineData("Outer.MSTest.ForcedLegacyMode=true", "Outer.MSTest.ForcedLegacyMode=_")]
    public void WhatVSTestIsGivenOnItsCommandLine_IsSaidSettingBySetting(string given, string said)
    {
        var steps = TargetNamed("_DssHarnessChooses").Element("PropertyGroup")!.Elements("_DssHarnessCliSettings").ToList();

        Assert.Equal("'$(_DssHarnessOnPlatform)' != 'true'", (string?)steps[0].Attribute("Condition"));
        Assert.Equal("$([System.Text.RegularExpressions.Regex]::Replace('$(VSTestCLIRunSettings)', '[\\r\\n]', ';'))", steps[0].Value);
        Assert.Equal(
            MSBuildWitness.CommandLineSettingSteps.Select(step => $"""$([System.Text.RegularExpressions.Regex]::Replace('$(_DssHarnessCliSettings)', '{step.Pattern}', '{step.Said}'))"""),
            steps.Skip(1).Select(step => step.Value));
        Assert.All(steps.Skip(1), step => Assert.Null(step.Attribute("Condition")));

        // As MSBuild takes each step, by .NET's own expressions, on the value as its function sees it: unescaped.
        var words = new[] { (Pattern: "[\r\n]", Said: ";") }.Concat(MSBuildWitness.CommandLineSettingSteps)
            .Aggregate(given, (text, step) => Regex.Replace(text, step.Pattern, step.Said));

        Assert.Equal(said, words);
    }

    /// <summary>
    /// A test application of Microsoft.Testing.Platform reads the configuration file that what it is started with names, by
    /// --config-file, in place of the one beside it, whoever gives it that and however: the arguments a project gives it,
    /// those it starts with or the rest, or a response file they name; and the one beside it is read where that cannot be
    /// told, as of words that cannot be told apart or a response file that cannot be read, and where they name a run
    /// settings file alone.
    /// </summary>
    [Fact]
    public void ATestApplicationsConfigurationFile_IsTheOneWhatItIsStartedWithNames()
    {
        using var leg = new Leg();
        var config = Path.ChangeExtension(leg.Output("T.dll"), ".testconfig.json");
        var run = leg.Whole("run");
        var named = leg.Write("run/x.json", """{ "commandLineOptions": { "no-progress": true } }""");
        var more = leg.Write("run/more.rsp", "--config-file x.json");
        var settings = leg.Write("run/a.runsettings", "<RunSettings />");
        var beside = Leaving($"commandLineOptions/filter-uid in '{config}'");

        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        File.WriteAllText(config, """{ "commandLineOptions": { "filter-uid": ["x"] } }""");
        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));

        string? Unproved(string sets, string gives, string options, string starts, string runs, params string[] arguments)
        {
            leg.Witness.BeginTests("test");
            leg.Says(
                "T",
                "T.dll",
                leg.TestedIn,
                sets: sets,
                gives: gives,
                platform: "true",
                config: Hashed(config),
                options: options,
                starts: starts,
                runs: runs,
                @base: run,
                named: string.Join('|', new[] { named, more, settings }.Select(file => Hashed(file) + file)));

            return leg.Unproved(["test", .. arguments]);
        }

        Assert.Equal(beside, Unproved(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty));
        Assert.Null(Unproved("TestingPlatformCommandLineArguments", string.Empty, "--config-file=x.json", string.Empty, string.Empty));
        Assert.Null(Unproved(string.Empty, "TestingPlatformCommandLineArguments", "--config-file=x.json", string.Empty, string.Empty, "-p:TestingPlatformCommandLineArguments=x"));
        Assert.Null(Unproved("StartArguments", string.Empty, string.Empty, "--timeout _ --CONFIG-FILE:x.json", string.Empty));
        Assert.Null(Unproved("RunArguments", string.Empty, string.Empty, string.Empty, "@more.rsp"));
        Assert.Equal(
            Leaving($"TestingPlatformCommandLineArguments, commandLineOptions/filter-uid in '{config}'"),
            Unproved("TestingPlatformCommandLineArguments", string.Empty, "!", string.Empty, string.Empty));
        Assert.Equal(beside, Unproved(string.Empty, "RunArguments", string.Empty, string.Empty, "@gone.rsp", "-p:RunArguments=x"));
        Assert.Equal(beside, Unproved("TestingPlatformCommandLineArguments", string.Empty, "--settings a.runsettings", string.Empty, string.Empty));
    }

    /// <summary>
    /// Just before the SDK imports its test targets, each project notes which those are - what VSTestTargets holds then,
    /// as a value set later changes nothing - having imported what the variable that names the note named before, or else
    /// MSBuild's own file of that place, where it is there; and the targets file tells VSTestTargets by what was noted,
    /// where it was, and by what it holds last where a project set that variable's property itself and nothing was.
    /// </summary>
    [Fact]
    public void TheTestTargetsTheSDKImports_AreNotedJustBeforeItImportsThem()
    {
        var note = XElement.Parse(MSBuildWitness.TestTargetsNote);
        var targets = TargetNamed("_DssHarnessChooses").Element("PropertyGroup")!.Elements("_DssHarnessTestTargets");

        Assert.Equal(
            [
                ("PropertyGroup", (string?)null),
                ("Import", "Exists('$(_DssHarnessCommonImports)')"),
                ("PropertyGroup", null),
            ],
            note.Elements().Select(element => (element.Name.LocalName, (string?)element.Attribute("Condition"))));
        Assert.Equal(
            [
                ("_DssHarnessCommonImports", (string?)null, "$(DssHarnessCommonImports)"),
                ("_DssHarnessCommonImports", "'$(_DssHarnessCommonImports)' == ''", @"$(MSBuildExtensionsPath)\v$(MSBuildToolsVersion)\Custom.After.Microsoft.Common.targets"),
                ("_DssHarnessTestTargetsNoted", null, "true"),
                ("_DssHarnessTestTargetsImported", null, "$(VSTestTargets)"),
            ],
            note.Elements("PropertyGroup").Elements().Select(property => (property.Name.LocalName, (string?)property.Attribute("Condition"), property.Value)));
        Assert.Equal("$(_DssHarnessCommonImports)", (string?)note.Element("Import")!.Attribute("Project"));
        Assert.Equal(
            [
                (
                    "'$(_DssHarnessOnPlatform)' != 'true' and '$(_DssHarnessTestTargetsNoted)' == 'true' and '$(_DssHarnessTestTargetsImported)' != ''",
                    "$([MSBuild]::NormalizePath('$(_DssHarnessTestTargetsImported)'))"),
                (
                    "'$(_DssHarnessOnPlatform)' != 'true' and '$(_DssHarnessTestTargetsNoted)' != 'true' and '$(VSTestTargets)' != ''",
                    "$([MSBuild]::NormalizePath('$(VSTestTargets)'))"),
            ],
            targets.Select(step => ((string?)step.Attribute("Condition"), step.Value)));
    }

    /// <summary>
    /// What a test application is started with is said option by option, and of a value only where a file or a report is:
    /// where each word is one argument however it is read, each option by its name - an option, as the platform reads one,
    /// being a word of one dash or two before any other character, so that one dash alone, two or three are said as values -
    /// each value given to one as <c>_</c> but where its reports are written, its results directory and the one file a report
    /// names, joined to its option for a digest to be made of it in its place, in any case (<see cref="MSBuildWitness.KeptValues"/>,
    /// the words <c>_DssHarnessKept</c> matches, and no other), a run settings, configuration or response file
    /// by its path as it is spelt, and all else as <c>!</c>;
    /// and each file named is listed to be hashed. The arguments a project gives an application, those it starts with, the
    /// rest of what dotnet test starts it with, and, where the platform's own task starts it, each item of VSTestCLIRunSettings
    /// that task gives it as an argument are each said so.
    /// </summary>
    [Theory]
    [InlineData("", "")]
    [InlineData("  --filter-class  Secret.Name\n --results-directory=out --report-trx", "--filter-class _ --results-directory=out --report-trx")]
    [InlineData(
        "--report-trx --report-trx-filename r.trx --Results-Directory C:\\r --report-xunit-html-filename:a/b.html --REPORT-FILENAME=x",
        "--report-trx --report-trx-filename=r.trx --Results-Directory=C:\\r --report-xunit-html-filename:a/b.html --REPORT-FILENAME=x")]
    [InlineData(
        "--report-trx-filenamex y --report-trx-filename -x ---report-trx-filename w --results-directory @r.rsp --report-trx-filename",
        "--report-trx-filenamex _ --report-trx-filename -x _ _ --results-directory @r.rsp --report-trx-filename",
        "r.rsp")]
    [InlineData(
        "--config-file cfg/x.json --SETTINGS:a.runsettings @more.rsp -x pos --settings",
        "--config-file=cfg/x.json --SETTINGS:a.runsettings @more.rsp -x _ --settings",
        "cfg/x.json",
        "a.runsettings",
        "more.rsp")]
    [InlineData("---config-file x --config-filex y", "_ _ --config-filex _")]
    [InlineData("---config-file=x", "_")]
    [InlineData("---config-file -x", "_ -x")]
    [InlineData("---timeout=1h --timeout=1h", "_ --timeout=_")]
    [InlineData("--config-file -", "--config-file=-", "-")]
    [InlineData("--config-file:x ---y", "--config-file:x _", "x")]
    [InlineData("-p:a=b @ --x= ", "-p=_ @ --x=_")]
    [InlineData("--settings @x.rsp --timeout 1h", "--settings @x.rsp --timeout _", "x.rsp")]
    [InlineData("--filter \"x y\"", "!")]
    [InlineData("--filter-uid a;b", "!")]
    public void WhatATestApplicationIsStartedWith_IsSaidOptionByOption(string held, string said, params string[] named)
    {
        var chooses = TargetNamed("_DssHarnessChooses").Element("PropertyGroup")!;
        var built = TargetNamed("_DssHarnessBuilt").Element("PropertyGroup")!;
        var patterns = TargetNamed("_DssHarnessWords").Element("PropertyGroup")!;

        string Of(string property) => patterns.Element(property)!.Value;

        // What the tests start with and what the build said they would, each said by the same steps.
        foreach (var (steps, property, source) in new[]
        {
            (chooses, "_DssHarnessOptions", ("'$(_DssHarnessOnPlatform)' == 'true'", "$(TestingPlatformCommandLineArguments)")),
            (chooses, "_DssHarnessCliOptions", ("'$(_DssHarnessOnPlatform)' == 'true' and '$(_DssHarnessStarted)' != 'true'", "@(_DssHarnessCliItem, ' ')")),
            (chooses, "_DssHarnessStarts", ("'$(_DssHarnessStarted)' == 'true'", "$(StartArguments)")),
            (chooses, "_DssHarnessRunsWith", ("'$(_DssHarnessStarted)' == 'true'", "$(_DssHarnessArguments)")),
            (built, "_DssHarnessBuiltOptions", ("'$(_DssHarnessBuiltOn)' == 'true'", "$(TestingPlatformCommandLineArguments) $(StartArguments)")),
        })
        {
            Assert.Equal(
                [
                    source,
                    ($"!$([System.Text.RegularExpressions.Regex]::IsMatch('$({property})', '$(_DssHarnessPlain)'))", "!"),
                    ($"'$({property})' != '!'", $"$([System.Text.RegularExpressions.Regex]::Replace('$({property})', '\\s+', ' ').Trim())"),
                    ($"'$({property})' != '!'", $"$([System.Text.RegularExpressions.Regex]::Replace('$({property})', '$(_DssHarnessFileValues)', '$1$2=$3'))"),
                    ($"'$({property})' != '!'", $"$([System.Text.RegularExpressions.Regex]::Replace('$({property})', '$(_DssHarnessJoinedValues)', '$1$2=_'))"),
                    ($"'$({property})' != '!'", $"$([System.Text.RegularExpressions.Regex]::Replace('$({property})', '$(_DssHarnessValues)', '$1_'))"),
                ],
                steps.Elements(property).Select(step => ((string?)step.Attribute("Condition"), step.Value)));
        }

        // As MSBuild takes each step, by .NET's own expressions.
        var words = Regex.IsMatch(held, Of("_DssHarnessPlain"))
            ? Regex.Replace(
                Regex.Replace(Regex.Replace(Regex.Replace(held, @"\s+", " ").Trim(), Of("_DssHarnessFileValues"), "$1$2=$3"), Of("_DssHarnessJoinedValues"), "$1$2=_"),
                Of("_DssHarnessValues"),
                "$1_")
            : "!";

        Assert.Equal(said, words);
        Assert.Equal(named, Regex.Matches(words, Of("_DssHarnessFiles")).Select(match => match.Value));

        // The words a digest is made of in place of their values: each option of where a report goes, or of a file the
        // application reads, with its value joined, and each response file.
        foreach (var word in words.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = DotnetTest.OptionName(word);
            var kept = word.StartsWith('@')
                || (name is not null
                    && word.IndexOf(name, StringComparison.Ordinal) + name.Length < word.Length
                    && (name.Equals("results-directory", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("config-file", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("settings", StringComparison.OrdinalIgnoreCase)
                        || (name.StartsWith("report-", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-filename", StringComparison.OrdinalIgnoreCase))));

            Assert.True(kept == Regex.IsMatch(word, Responses().Element("PropertyGroup")!.Element("_DssHarnessKept")!.Value), word);
        }
    }

    /// <summary>
    /// A file what a test application is started with names - a response file, one that names in turn, a configuration
    /// file - is said by the targets file by a digest of its path beside what it held, and shown by its path from the
    /// tree's root, as the tree's content: the witness reads it there as it was, a response file one names in turn read
    /// from where the application starts, and a cycle read once and no more. What asks for xUnit v3's report two files deep
    /// is said, naming the file it is in.
    /// </summary>
    [Fact]
    public void AFileTheArgumentsName_IsReadWhereTheRecordShowsIt_AndOneItNamesInTurnIsRead()
    {
        using var leg = new Leg();
        var run = leg.Whole("run");
        var outer = leg.Write("run/a.rsp", "--x\n@b.rsp\n");
        var inner = leg.Write("run/b.rsp", "# @c.rsp\n--report-xunit-html\n");
        var cycle = leg.Write("run/c.rsp", "@c.rsp\n--report-xunit-trx\n");
        var config = leg.Write("run/cfg/x.json", """{ "commandLineOptions": { "report-xunit-trx": true } }""");
        string[] arguments = ["test", MSBuildWitness.TestedArgument(leg.Project("App.slnx"), "test")];
        var witness = leg.Beside("App.slnx");
        var key = witness.Saying(new Dictionary<string, string?>(), [])[MSBuildWitness.DigestKey]!;
        var (t, u) = (leg.Project("T"), leg.Project("U"));

        string Digest(string file)
            => $"{ReportDigest.Mark}{ReportDigest.WholeKind}{ReportDigest.Hash(key, file)}{ReportDigest.Apart}{ReportDigest.Hash(key, file.ToUpperInvariant())}";

        // Each by its path from the tree's root, as the targets file shows a file of the tree.
        string Shown(params string[] files) => string.Join('|', files.Select(file => $"{Digest(file)}={Path.GetRelativePath(leg.Whole("."), file)}"));

        // MSBuild's digest of the calibration text, which is the harness's: each digest of the record is believed.
        var calibration = $"18.0.37 {Digest(ReportDigest.Calibration)}";

        leg.Lists(("T", true), ("U", true));
        leg.Built(("T", "T.dll", true), ("U", "U.dll", true));
        witness.BeginTests(arguments, ReportsAtOnce.Said, null);
        leg.Says(
            "T",
            "T.dll",
            leg.TestedIn,
            platform: "true",
            options: $"@{Digest(outer)} --config-file={Digest(config)}",
            @base: run,
            named: string.Join('|', Hashed(outer) + Digest(outer), Hashed(inner) + Digest(inner), Hashed(config) + Digest(config)),
            calibration: calibration,
            shown: Shown(outer, inner, config));
        leg.Says("U", "U.dll", leg.TestedIn, platform: "true", options: $"@{Digest(cycle)}", @base: run, named: Hashed(cycle) + Digest(cycle), calibration: calibration, shown: Shown(cycle));

        Assert.Equal(
            [
                ($"'--report-xunit-html' in '{inner}', which the TestingPlatformCommandLineArguments of '{t}' names", false),
                ($"'--report-xunit-trx' in '{cycle}', which the TestingPlatformCommandLineArguments of '{u}' names", false),
                ($"commandLineOptions/report-xunit-trx in '{config}', which the TestingPlatformCommandLineArguments of '{t}' names", false),
            ],
            witness.AskedAtOnce().SelectMany(record => record.Asked).OrderBy(one => one.Asked, StringComparer.Ordinal));
    }

    /// <summary>
    /// A record's digests are believed only where MSBuild's digest of the calibration text under the witness's key, said
    /// beside its version, is the harness's own of it, as it is and in upper case (<see cref="ReportDigest.Calibration"/>).
    /// Where it is another - made under another key, of another text, or with either half unlike the harness's - or MSBuild
    /// made none, being older than the first that can or not, or the record says no calibration, every digest it holds is
    /// read as a value MSBuild did not say: a file it named by one is not read - one the arguments name, and the run
    /// settings file VSTest is given - and the tests prove nothing, saying why.
    /// </summary>
    [Theory]
    [InlineData("same", null)]
    [InlineData("key", "otherwise")]
    [InlineData("text", "otherwise")]
    [InlineData("exact", "otherwise")]
    [InlineData("upper", "otherwise")]
    [InlineData("cut", "otherwise")]
    [InlineData("none", "none")]
    [InlineData("unsaid", "unsaid")]
    public void ARecordWhoseCalibrationIsNotTheHarnesss_NamesNoFileByItsDigests_SayingWhy(string calibration, string? why)
    {
        using var leg = new Leg();
        var run = leg.Whole("run");
        var config = leg.Write("run/cfg/x.json", "{ }");
        var settings = leg.Write("run/a.runsettings", "<RunSettings />");
        var key = leg.Witness.Saying(new Dictionary<string, string?>(), [])[MSBuildWitness.DigestKey]!;
        var text = ReportDigest.Calibration;

        static string Digest(string key, string exact, string upper)
            => $"{ReportDigest.Mark}{ReportDigest.WholeKind}{ReportDigest.Hash(key, exact)}{ReportDigest.Apart}{ReportDigest.Hash(key, upper)}";

        var said = calibration switch
        {
            "same" => $"18.0.37 {Digest(key, text, text.ToUpperInvariant())}",
            "key" => $"18.0.37 {Digest(key + "0", text, text.ToUpperInvariant())}",
            "text" => $"18.0.37 {Digest(key, text + " ", text.ToUpperInvariant() + " ")}",
            "exact" => $"18.0.37 {Digest(key, text.ToUpperInvariant(), text.ToUpperInvariant())}",
            "upper" => $"18.0.37 {Digest(key, text, text)}",
            "cut" => $"18.0.37 {Digest(key, text, text.ToUpperInvariant())[..^1]}",
            "none" => "18.0.37",
            _ => null,
        };

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says(
            "T",
            "T.dll",
            leg.TestedIn,
            sets: "TestingPlatformCommandLineArguments",
            platform: "true",
            options: $"--config-file={Digest(key, config, config.ToUpperInvariant())}",
            @base: run,
            named: Hashed(config) + Digest(key, config, config.ToUpperInvariant()),
            calibration: said,
            shown: $"{Digest(key, config, config.ToUpperInvariant())}=run/cfg/x.json");

        var reason = why switch
        {
            "otherwise" => "MSBuild 18.0.37 made its digest of the harness's calibration text otherwise than the harness does, and none of its digests is believed",
            "none" => "MSBuild 18.0.37 made no digest of the harness's calibration text, and none of its digests is believed",
            "unsaid" => "the record says no digest of the harness's calibration text, as one an older harness wrote does not, and none of its digests is believed",
            _ => null,
        };

        Assert.Equal(reason is null ? null : NotRead("TestingPlatformCommandLineArguments", reason), leg.Unproved("test"));

        // The run settings file VSTest is given, said by its digest.
        leg.Witness.BeginTests("test");
        leg.Says(
            "T",
            "T.dll",
            leg.TestedIn,
            sets: "RunSettingsFilePath",
            settings: Digest(key, settings, settings.ToUpperInvariant()),
            hash: Hashed(settings),
            calibration: said,
            shown: $"{Digest(key, settings, settings.ToUpperInvariant())}=run/a.runsettings");

        Assert.Equal(reason is null ? null : NotRead("RunSettingsFilePath", reason), leg.Unproved("test"));
    }

    /// <summary>
    /// A file a value or a project names is read where the record shows it: in the tree by its path from the tree's root,
    /// below the NuGet package root as it is. One the record says by its digest alone - in neither place, as a value given at
    /// run time is - is not read, and the tests prove nothing, saying why; so too where a path from the root leads out of the
    /// tree. A configuration file the arguments name, and the run settings file VSTest is given, alike.
    /// </summary>
    /// <param name="shows">How the record shows the file: <c>tree</c>, <c>package</c>, <c>neither</c> or <c>out</c>.</param>
    [Theory]
    [InlineData("tree")]
    [InlineData("package")]
    [InlineData("neither")]
    [InlineData("out")]
    public void AFileTheRecordShows_IsReadThere_AndOneItDoesNot_IsUnreadSayingWhy(string shows)
    {
        using var leg = new Leg();
        using var packages = new TempDirectory();
        var key = leg.Witness.Saying(new Dictionary<string, string?>(), [])[MSBuildWitness.DigestKey]!;
        var calibration = $"18.0.37 {Digest(ReportDigest.Calibration)}";
        var (config, settings) = shows is "package" or "out"
            ? (packages.WriteFile("pkg/1.0.0/build/x.json", "{ }"), packages.WriteFile("pkg/1.0.0/build/a.runsettings", "<RunSettings />"))
            : (leg.Write("cfg/x.json", "{ }"), leg.Write("a.runsettings", "<RunSettings />"));

        string Digest(string file)
            => $"{ReportDigest.Mark}{ReportDigest.WholeKind}{ReportDigest.Hash(key, file)}{ReportDigest.Apart}{ReportDigest.Hash(key, file.ToUpperInvariant())}";

        // "out": a path from the tree's root that leads out of it, to the file outside.
        string? Shown(string file) => shows switch
        {
            "tree" or "out" => $"{Digest(file)}={Path.GetRelativePath(leg.Whole("."), file)}",
            "package" => $"{Digest(file)}={file}",
            _ => null,
        };

        var why = shows == "neither" ? MSBuildWitness.Unshown : null;

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says(
            "T",
            "T.dll",
            leg.TestedIn,
            sets: "TestingPlatformCommandLineArguments",
            platform: "true",
            options: $"--config-file={Digest(config)}",
            @base: leg.Whole("."),
            named: Hashed(config) + Digest(config),
            calibration: calibration,
            shown: Shown(config));

        Assert.Equal(shows is "tree" or "package" ? null : NotRead("TestingPlatformCommandLineArguments", why), leg.Unproved("test"));

        leg.Witness.BeginTests("test");
        leg.Says(
            "T",
            "T.dll",
            leg.TestedIn,
            sets: "RunSettingsFilePath",
            settings: Digest(settings),
            hash: Hashed(settings),
            calibration: calibration,
            shown: Shown(settings));

        Assert.Equal(shows is "tree" or "package" ? null : NotRead("RunSettingsFilePath", why), leg.Unproved("test"));
    }

    /// <summary>
    /// A response file one of the tree names in turn, which MSBuild hashed as the tests began, is read where the record shows
    /// it, as one a value names is; where it does not - in neither the tree nor the NuGet package root - it is not read, and
    /// the tests prove nothing, saying why as they say it of one a value names (<see cref="MSBuildWitness.Unshown"/>).
    /// </summary>
    /// <param name="shown">Whether the record shows the file named in turn.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AResponseFileNamedInTurn_IsReadWhereTheRecordShowsIt_AndElseIsUnreadSayingWhy(bool shown)
    {
        using var leg = new Leg();
        using var elsewhere = new TempDirectory();
        var key = leg.Witness.Saying(new Dictionary<string, string?>(), [])[MSBuildWitness.DigestKey]!;
        var inner = elsewhere.WriteFile("inner.rsp", "--no-progress\n");
        var outer = leg.Write("outer.rsp", $"@{inner}\n");

        string Digest(string file)
            => $"{ReportDigest.Mark}{ReportDigest.WholeKind}{ReportDigest.Hash(key, file)}{ReportDigest.Apart}{ReportDigest.Hash(key, file.ToUpperInvariant())}";

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says(
            "T",
            "T.dll",
            leg.TestedIn,
            sets: "TestingPlatformCommandLineArguments",
            platform: "true",
            options: $"@{Digest(outer)}",
            @base: leg.Whole("."),
            named: string.Join('|', Hashed(outer) + Digest(outer), Hashed(inner) + Digest(inner)),
            calibration: $"18.0.37 {Digest(ReportDigest.Calibration)}",
            shown: $"{Digest(outer)}=outer.rsp" + (shown ? $"|{Digest(inner)}={inner}" : string.Empty));

        Assert.Equal(shown ? null : NotRead("TestingPlatformCommandLineArguments", MSBuildWitness.Unshown), leg.Unproved("test"));
    }

    /// <summary>
    /// What MSBuild hashed of the files a record shows is asked by one lookup each, of an index of them made once: reading a
    /// chain of response files, each naming the next, takes steps linear in how many there are - each hashed file the index
    /// looks at, each lookup of where the record shows one, each file read - never a look at every file for each name.
    /// </summary>
    [Fact]
    public void AChainOfResponseFiles_IsReadInStepsLinearInItsFiles()
    {
        var legs = new List<Leg>();

        try
        {
            LinearWork.Holds(
                count =>
                {
                    var leg = new Leg();

                    legs.Add(leg);

                    return Named(
                        leg,
                        [.. Enumerable.Range(0, count).Select(at => ($"c{at}.rsp", at + 1 < count ? $"@c{at + 1}.rsp\n" : "--no-progress\n"))]);
                },
                20,
                "the steps of reading a chain of response files");
        }
        finally
        {
            legs.ForEach(leg => leg.Dispose());
        }
    }

    /// <summary>
    /// Each response file a record's arguments name in turn is read once, however many name it: reading files that each name
    /// two that name the same takes steps linear in how deep they go - each file read and each word placed a step - never a
    /// file again for each name that reaches it.
    /// </summary>
    [Fact]
    public void ResponseFilesThatEachNameTwoThatNameTheSame_AreEachReadOnce()
    {
        var legs = new List<Leg>();

        try
        {
            LinearWork.Holds(
                depth =>
                {
                    var leg = new Leg();

                    legs.Add(leg);

                    return Named(
                        leg,
                        [
                            ("d.rsp", "@l1a.rsp\n@l1b.rsp\n"),
                            .. Enumerable.Range(1, depth).SelectMany(layer => new[] { 'a', 'b' }.Select(side =>
                                ($"l{layer}{side}.rsp", layer < depth ? $"@l{layer + 1}a.rsp\n@l{layer + 1}b.rsp\n" : "--no-progress\n"))),
                        ]);
                },
                3,
                "the steps of reading files that each name two that name the same");
        }
        finally
        {
            legs.ForEach(leg => leg.Dispose());
        }
    }

    /// <summary>
    /// A leg whose tests' TestingPlatformCommandLineArguments name the first of <paramref name="files"/>, each written in its
    /// tree and hashed and shown by the record as the targets file says them; what asks whether its tests leave none out,
    /// which every file read says they do not.
    /// </summary>
    /// <param name="leg">The leg.</param>
    /// <param name="files">Each file's name and what it holds, the first the one the arguments name.</param>
    private static Action Named(Leg leg, IReadOnlyList<(string Name, string Text)> files)
    {
        var key = leg.Witness.Saying(new Dictionary<string, string?>(), [])[MSBuildWitness.DigestKey]!;
        var written = files.Select(file => leg.Write(file.Name, file.Text)).ToList();

        string Digest(string file)
            => $"{ReportDigest.Mark}{ReportDigest.WholeKind}{ReportDigest.Hash(key, file)}{ReportDigest.Apart}{ReportDigest.Hash(key, file.ToUpperInvariant())}";

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Witness.BeginTests("test");
        leg.Says(
            "T",
            "T.dll",
            leg.TestedIn,
            sets: "TestingPlatformCommandLineArguments",
            platform: "true",
            options: $"@{Digest(written[0])}",
            @base: leg.Whole("."),
            named: string.Join('|', written.Select(file => Hashed(file) + Digest(file))),
            calibration: $"18.0.37 {Digest(ReportDigest.Calibration)}",
            shown: string.Join('|', written.Select(file => $"{Digest(file)}={Path.GetFileName(file)}")));

        return () => Assert.Null(leg.Unproved("test"));
    }

    /// <summary>
    /// The calibration a record says (<see cref="ReportDigest.Calibration"/>) is made as every digest of it is: where MSBuild
    /// is given the key, and never
    /// otherwise; of the calibration text, which the targets file spells
    /// with a reference for each character beyond ASCII, as it is and in upper case, beside MSBuild's version.
    /// </summary>
    [Fact]
    public void TheCalibrationARecordSays_IsMadeAsEveryDigestOfIt_OfTheCalibrationText()
    {
        var chooses = TargetNamed("_DssHarnessChooses").Elements("PropertyGroup").SelectMany(group => group.Elements()).ToList();
        var digests = chooses.Where(element => element.Name.LocalName == "_DssHarnessDigests").Select(element => ((string?)element.Attribute("Condition"), element.Value));
        var calibration = Assert.Single(chooses, element => element.Name.LocalName == "_DssHarnessCalibration");
        var key = $"$({MSBuildWitness.DigestKey})";

        Assert.Equal(
            [
                ((string?)null, "false"),
                ($"'{key}' != ''", "true"),
            ],
            digests);
        Assert.Equal("'$(_DssHarnessDigests)' == 'true'", (string?)calibration.Attribute("Condition"));
        Assert.Equal(
            $"{ReportDigest.Mark}{ReportDigest.WholeKind}$([MSBuild]::StableStringHash('{key}{ReportDigest.Calibration}', 'Sha256')){ReportDigest.Apart}"
                + $"$([MSBuild]::StableStringHash('{key}$([System.String]::Copy('{ReportDigest.Calibration}').ToUpperInvariant())', 'Sha256'))",
            calibration.Value);
        Assert.DoesNotContain(ReportDigest.Calibration, MSBuildWitness.Targets, StringComparison.Ordinal);

        // A character of each length UTF-8 gives one, and letters of both cases.
        Assert.Equal(
            [1, 2, 3, 4],
            ReportDigest.Calibration.EnumerateRunes().Select(rune => rune.Utf8SequenceLength).Distinct().Order());
        Assert.NotEqual(ReportDigest.Calibration, ReportDigest.Calibration.ToUpperInvariant());
        Assert.NotEqual(ReportDigest.Calibration, ReportDigest.Calibration.ToLowerInvariant());
    }

    /// <summary>
    /// The value of each option of where a report goes is said as a digest of the path it names and never as it is
    /// (<see cref="ReportDigest"/>): each word of what a test application is started with is said as it is, then a word of
    /// such an option as the option and <c>_</c>, then - where the witness gave its key and MSBuild makes the digest - as the
    /// option and the digest, keyed, of the form: a results directory whole from where the application starts, a file's
    /// name whole from the witness's directory; each as it is and in upper case.
    /// </summary>
    [Fact]
    public void AValueOfWhereAReportGoes_IsSaidAsADigestOfThePathItNames_NeverAsItIs()
    {
        var word = Responses().Elements("ItemGroup").Single(group => group.Element("_DssHarnessWord") is not null);
        const string Results = "$([System.Text.RegularExpressions.Regex]::IsMatch('%(Option)', '$(_DssHarnessResultsOption)'))";
        const string Files = "$([System.Text.RegularExpressions.Regex]::IsMatch('%(Option)', '$(_DssHarnessFileOption)'))";
        const string Given = "'%(Value)' != '' and '$(Digests)' == 'true' and ";

        Assert.Equal(("'$(Words)' != ''", MSBuildWitness.EachMatch("$(Words)", @"\S+")), ((string?)word.Attribute("Condition"), (string?)word.Element("_DssHarnessWord")!.Attribute("Include")));
        Assert.Equal(
            [
                (
                    "Option",
                    "$([System.Text.RegularExpressions.Regex]::IsMatch('%(Identity)', '$(_DssHarnessKept)'))",
                    "$([System.Text.RegularExpressions.Regex]::Replace('%(Identity)', '^(@|[^=:]*[=:]).*$', '$1'))"),
                ("Value", "'%(Option)' != ''", "$([System.Text.RegularExpressions.Regex]::Replace('%(Identity)', '^(@|[^=:]*[=:])', ''))"),
                ("Says", null, "%(Identity)"),
                ("Says", "'%(Option)' != ''", "%(Option)_"),
                ("Form", Given + Results, "$([MSBuild]::NormalizeDirectory('$(Base)', '%(Value)'))"),
                ("Form", Given + Files, "$([MSBuild]::NormalizePath('$(Base)', '%(Value)'))"),
                ("Form", $"{Given}!{Results} and !{Files}", "$([MSBuild]::NormalizePath('$(MSBuildThisFileDirectory)', '%(Value)'))"),
                ("Kind", "'%(Form)' != ''", "r"),
                ("Kind", "'%(Form)' != '' and $([System.IO.Path]::IsPathFullyQualified('%(Value)'))", "w"),
                (
                    "Says",
                    "'%(Form)' != ''",
                    $"%(Option)#%(Kind)$([MSBuild]::StableStringHash('$({MSBuildWitness.DigestKey})%(Form)', 'Sha256')).$([MSBuild]::StableStringHash('$({MSBuildWitness.DigestKey})$([System.String]::Copy('%(Form)').ToUpperInvariant())', 'Sha256'))"),
            ],
            word.Element("_DssHarnessWord")!.Elements().Select(step => (step.Name.LocalName, (string?)step.Attribute("Condition"), step.Value)));

        // Every word returned, first to last, each as it was said - two alike kept, as MSBuild drops one it returns twice
        // unless told to keep it - and each list of the targets file said so in its place.
        var chooses = TargetNamed("_DssHarnessChooses");

        Assert.Equal(("@(_DssHarnessWord->'%(Says)')", "true"), ((string?)ResponsesTarget("Words").Attribute("Returns"), (string?)ResponsesTarget("Words").Attribute("KeepDuplicateOutputs")));
        Assert.Empty(ResponsesTarget("Words").Elements());
        Assert.Equal(
            [
                .. new[] { "Options", "Starts", "RunsWith", "CliOptions" }.Select(list => (
                    $"Words=$([MSBuild]::Escape($(_DssHarness{list})));Base=$([MSBuild]::Escape($(_DssHarnessBase)));Digests=$(_DssHarnessDigests)",
                    $"'$(_DssHarness{list})' != '!' and '$(_DssHarness{list})' != ''",
                    $"_DssHarness{list}Said",
                    $"@(_DssHarness{list}Said, ' ')")),
            ],
            chooses.Elements("MSBuild").Where(call => (string?)call.Attribute("Targets") == "Words").Select(call =>
            {
                var said = (string)call.Element("Output")!.Attribute("ItemName")!;

                return (
                    (string?)call.Attribute("Properties"),
                    (string?)call.Attribute("Condition"),
                    said,
                    chooses.Elements("PropertyGroup").SelectMany(group => group.Elements(said[..^"Said".Length])).Last().Value);
            }));

        // The run settings file VSTest is given: by its digest, and of the old kinds by its extension, in any case.
        var kinds = TargetNamed("_DssHarnessChooses").Elements("PropertyGroup")
            .SelectMany(group => group.Elements("_DssHarnessSettingsKind"))
            .Select(kind => ((string?)kind.Attribute("Condition"), kind.Value))
            .ToList();
        var legacy = Assert.Single(kinds, kind => kind.Item2 == ReportDigest.LegacyKind).Item1!;
        var pattern = legacy[legacy.IndexOf("', '", StringComparison.Ordinal)..].Split('\'')[2];

        Assert.Equal([((string?)null, ReportDigest.WholeKind), (legacy, ReportDigest.LegacyKind)], kinds);
        Assert.Equal(
            [true, true, true, false, false],
            new[] { "C:/a/x.TestSettings", "/a/x.testrunconfig", "x.VSMDI", "x.runsettings", "x.testsettings.xml" }.Select(path => Regex.IsMatch(path, pattern)));
    }

    /// <summary>
    /// Tests whose target dotnet test entered, and that said nothing as the SDK's test task, or the platform's, was about to
    /// start them, ran a target of their project's own in its place and prove nothing: each such project is named, once,
    /// as is one entered for a framework it said nothing of, in any case. Each that said what it ran is proved; and what
    /// says one was entered, cut short, proves nothing.
    /// </summary>
    [Fact]
    public void ATestTargetOfAProjectsOwn_ProvesNothing_NamingItsProject()
    {
        using var leg = new Leg();

        string Own(params string[] projects)
            => $"dotnet test ran a target of {string.Join(", ", projects.Select(leg.Project))} that is no test task of the SDK's or of "
                + "Microsoft.Testing.Platform's: a project or a file it imports defines VSTest or InvokeTestingPlatform, or names "
                + "another in InnerVSTestTargets, so nothing says which tests it ran; remove it there";

        leg.Lists(("T", true), ("U", true));
        leg.Built(("T", "T.dll", true), ("U", "U.dll", true));

        leg.Witness.BeginTests("test");
        leg.Enters("T", "net10.0");
        leg.Says("T", "T.dll", leg.TestedIn);
        leg.Enters("U", "NET10.0");
        leg.Says("U", "U.dll", leg.TestedIn);
        Assert.Null(leg.Unproved("test"));

        leg.Witness.BeginTests("test");
        leg.Enters("T", "net10.0");
        leg.Says("T", "T.dll", leg.TestedIn);
        leg.Enters("U", "net10.0");
        leg.Enters("U", "net10.0");
        Assert.Equal(Own("U"), leg.Unproved("test"));

        leg.Witness.BeginTests("test");
        leg.Enters("T", "net9.0");
        leg.Says("T", "T.dll", leg.TestedIn);
        leg.Enters("U", "net10.0");
        Assert.Equal(Own("T", "U"), leg.Unproved("test"));

        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn);
        leg.Says("U", "U.dll", leg.TestedIn);
        File.WriteAllText(Path.Combine(leg.TestedIn, "cut.entered"), $"project {leg.Project("T")}\n");
        Assert.StartsWith(
            "what MSBuild said of its build and its tests could not be read: a project did not say all it is to",
            leg.Unproved("test"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A test project says it entered the target that runs its tests, VSTest or the platform's InvokeTestingPlatform, as it
    /// enters it, and says what it runs just before the SDK's test task starts the tests, or the platform's: in the
    /// targets of the SDK and of the platform's package that start each, which a target of its own in their place does not
    /// run. Both are said of the same projects.
    /// </summary>
    [Fact]
    public void ATestTarget_IsSaidAsItIsEntered_AndWhereTheSDKsTaskStartsTheTests()
    {
        var enters = TargetNamed("_DssHarnessEntersTests");
        var tested = TargetNamed("_DssHarnessTestedByVSTest");
        var entered = enters.Element("WriteLinesToFile")!;

        Assert.Equal("VSTest;InvokeTestingPlatform", (string?)enters.Attribute("BeforeTargets"));
        Assert.Equal(
            ("ShowCallOfVSTestTaskWithParameter;_TestRunStart", "_DssHarnessSay"),
            ((string?)tested.Attribute("BeforeTargets"), (string?)tested.Attribute("DependsOnTargets")));
        Assert.Equal(
            "'$(DssHarnessTested)' != '' and ('$(IsTestProject)' == 'true' or ('$(IsTestingPlatformApplication)' == 'true' and '$(TestingPlatformDotnetTestSupport)' == 'true'))",
            (string?)enters.Attribute("Condition"));
        Assert.Equal((string?)enters.Attribute("Condition"), (string?)tested.Attribute("Condition"));
        Assert.Equal(
            (
                "$(MSBuildThisFileDirectory)$(DssHarnessTested)/$([System.Guid]::NewGuid()).entered",
                "project $([MSBuild]::Escape($(MSBuildProjectFullPath)));framework $(TargetFramework)"),
            ((string?)entered.Attribute("File"), (string?)entered.Attribute("Lines")));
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
    /// A project that makes nothing - one that only builds others - is no file a run ran, as it is no file a build made:
    /// tests that also entered such a project, which the leg's build never said it built, ran nothing the build did not make,
    /// and prove the build they ran all of.
    /// </summary>
    [Fact]
    public void AProjectThatMakesNothing_IsNoFileTheRunRanThatTheBuildDidNotMake()
    {
        using var leg = new Leg();

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));
        leg.Tested("T.dll");
        leg.Says("Builds", "", leg.TestedIn, tests: false);

        Assert.Null(leg.Unproved());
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
    /// A solution filter is told by its name in the case the system compares paths in, as MSBuild tells one (SolutionFile):
    /// <c>Some.SLNF</c> is one on Windows and macOS, the projects it names alone asked for, and on Linux none, every project
    /// listed asked for.
    /// </summary>
    [Fact]
    public void ASolutionFilterNamedInCapitals_IsOneWhereTheSystemComparesPathsInNoCase()
    {
        using var leg = new Leg("filters/Some.SLNF");

        leg.Write("filters/Some.SLNF", """{ "solution": { "path": "../App.slnx", "projects": [ "T/T.csproj" ] } }""");
        leg.Lists(("T", true), ("U", true));
        leg.Built(("T", "T.dll", true), ("U", "U.dll", true));
        leg.Tested("T.dll");

        if (OperatingSystem.IsLinux())
        {
            Assert.StartsWith($"dotnet test ran nothing of {leg.Output("U.dll")}, ", leg.Unproved(), StringComparison.Ordinal);
        }
        else
        {
            Assert.Null(leg.Unproved());
        }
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
    /// A directory that holds a project and a solution named in capitals, which MSBuild takes for one where the system
    /// compares paths in no case (SolutionFile): two of them there, and on Linux, where it is none, the project alone.
    /// </summary>
    public static TheoryData<bool, string[]> ASolutionInCapitals() => new() { { !OperatingSystem.IsLinux(), ["T.csproj", "All.SLN"] } };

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
    [MemberData(nameof(ASolutionInCapitals))]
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
        const string Why = " said nothing, so nothing says which tests it made: a project of it sets CustomAfterDirectoryBuildTargets itself";

        using (var leg = new Leg())
        {
            leg.Lists(("T", true), ("Native/Native.vcxproj", true), ("Left", false));
            leg.Built(("T", "T.dll", true));
            leg.Tested("T.dll");

            Assert.Null(leg.Unproved());

            leg.Lists(("T", true), ("Silent", true), ("B/B.vbproj", true));
            leg.Witness.EndBuild();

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
    /// Where <c>dotnet test</c> starts the test applications of the last build is what the record of every test project of it
    /// said: its RunWorkingDirectory, whole, or where <c>dotnet test</c> starts where it names none - a project that is no
    /// test project not read - and nothing where they say more directories than one, or one record does not say it, as an
    /// older harness's does not. Each application's own is said by its path wherever every record says one, as a listing
    /// starts each where its project says.
    /// </summary>
    /// <param name="starts">What each of the two test projects said: a directory of the tree, empty for none, <c>-</c> where its record does not say.</param>
    /// <param name="expected">The one directory, of the tree; <see langword="null"/> where none.</param>
    [Theory]
    [InlineData(new[] { "", "" }, "s")]
    [InlineData(new[] { "r", "r" }, "r")]
    [InlineData(new[] { "s", "" }, "s")]
    [InlineData(new[] { "r", "" }, null)]
    [InlineData(new[] { "r", "q" }, null)]
    [InlineData(new[] { "r", "-" }, null)]
    public void WhereTheTestApplicationsStart_IsWhatEveryTestProjectSaid(string[] starts, string? expected)
    {
        using var leg = new Leg();

        leg.Lists(("A", true), ("B", true), ("C", true));
        leg.Says("A", "A.dll", start: Start(starts[0]));
        leg.Says("B", "B.dll", start: Start(starts[1]));
        leg.Says("C", "C.dll", tests: false, start: leg.Whole("q"));
        leg.Witness.EndBuild();

        Assert.Equal(expected is null ? null : leg.Whole(expected), leg.Witness.ApplicationsStart(leg.Whole("s")));
        Assert.Equal(
            starts.Contains("-") ? null : (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { [leg.Output("A.dll")] = Own(starts[0]), [leg.Output("B.dll")] = Own(starts[1]) },
            leg.Witness.ApplicationStarts(leg.Whole("s")));

        string? Start(string said) => said switch { "-" => null, "" => string.Empty, _ => leg.Whole(said) };
        string Own(string said) => leg.Whole(said.Length == 0 ? "s" : said);
    }

    /// <summary>
    /// What a process of the tests said of each test application it ran that bears on how a session of it can end beside its
    /// tests is what the last build of the application's project said, by its path, as it was read before the tests started,
    /// which that process's record must say the same of: each type its build registers with Microsoft.Testing.Platform where
    /// the entry point the build generates registers them - none read where its project's own does, or the platform's
    /// MSBuild package is not there to generate one, as its own hook is not among them - the names of the variables its
    /// project gives it, and the options its project gives it on its command line, by their names, the build's and the
    /// process's alike: none read where they cannot be told option by option, or name a file whose arguments or
    /// configuration it reads. One whose record says another than its build said of what it registers or of its variables -
    /// its tests may have written it - one its build said nothing of, and one whose build's record is an older harness's,
    /// which says none of them, are held to nothing, saying why; one whose record does not say what it registers - an older
    /// harness's, one not on the platform - is there saying nothing of it, a project that is no test project is not there,
    /// and nothing is of a phase no process said.
    /// </summary>
    [Fact]
    public void WhatEachTestApplicationRegistersAndIsGiven_IsWhatItsBuildSaid_AsItsTestsRecordSaysTheSame()
    {
        const string Hook = "generated Microsoft.Testing.Platform.MSBuild.TestingPlatformBuilderHook";
        const string Differs = "is not what its build said of it before its tests started, and its tests may have written it";
        using var leg = new Leg();

        // What each build said as it ended.
        foreach (var (name, built) in new[]
        {
            ("A", $"{Hook} X.TestingPlatformBuilderHook|TESTINGPLATFORM_DEADLINE RETRIES|--timeout 5m"),
            ("B", "own||"),
            ("C", "generated||"),
            ("D", $"{Hook}||"),
            ("E", $"{Hook}||!"),
            ("F", $"{Hook}||"),
            ("G", $"{Hook}||"),
            ("H", "generated||"),
            ("I", "||"),
            ("K", "generated microsoft.testing.platform.msbuild.testingplatformbuilderhook||"),
            ("L", $"{Hook}||"),
            ("M", $"{Hook}||"),
            ("J", "generated||"),
        })
        {
            leg.Says(name, $"{name}.dll", tests: name != "H", calibration: string.Empty, shown: string.Empty, hooks: string.Empty, built: built);
        }

        leg.Says("O", "O.dll", calibration: string.Empty, shown: string.Empty, hooks: string.Empty);
        leg.Witness.EndBuild();
        leg.Witness.BeginTests("test");

        // What the process of the tests said as it was about to start each.
        leg.Says("A", "A.dll", variables: "TESTINGPLATFORM_DEADLINE RETRIES", runs: "--report-trx", calibration: string.Empty, shown: string.Empty, hooks: $"{Hook} X.TestingPlatformBuilderHook", directory: leg.TestedIn);
        leg.Says("B", "B.dll", calibration: string.Empty, shown: string.Empty, hooks: "own", directory: leg.TestedIn);
        leg.Says("C", "C.dll", calibration: string.Empty, shown: string.Empty, hooks: "generated", directory: leg.TestedIn);
        leg.Says("D", "D.dll", calibration: string.Empty, shown: string.Empty, directory: leg.TestedIn);
        leg.Says("E", "E.dll", calibration: string.Empty, shown: string.Empty, hooks: Hook, directory: leg.TestedIn);
        leg.Says("F", "F.dll", starts: "--report-trx @args.rsp", calibration: string.Empty, shown: string.Empty, hooks: Hook, directory: leg.TestedIn);
        leg.Says("G", "G.dll", runs: "--config-file x.json", calibration: string.Empty, shown: string.Empty, hooks: Hook, directory: leg.TestedIn);
        leg.Says("H", "H.dll", tests: false, calibration: string.Empty, shown: string.Empty, hooks: "generated", directory: leg.TestedIn);
        leg.Says("I", "I.dll", calibration: string.Empty, shown: string.Empty, hooks: string.Empty, directory: leg.TestedIn);
        leg.Says("K", "K.dll", calibration: string.Empty, shown: string.Empty, hooks: "generated microsoft.testing.platform.msbuild.testingplatformbuilderhook", directory: leg.TestedIn);
        leg.Says("L", "L.dll", calibration: string.Empty, shown: string.Empty, hooks: $"{Hook} X.TestingPlatformBuilderHook", directory: leg.TestedIn);
        leg.Says("M", "M.dll", variables: "TESTINGPLATFORM_DEADLINE", calibration: string.Empty, shown: string.Empty, hooks: Hook, directory: leg.TestedIn);
        leg.Says("N", "N.dll", calibration: string.Empty, shown: string.Empty, hooks: Hook, directory: leg.TestedIn);
        leg.Says("O", "O.dll", calibration: string.Empty, shown: string.Empty, hooks: Hook, directory: leg.TestedIn);

        Assert.Equal(
            [
                "A.dll: Microsoft.Testing.Platform.MSBuild.TestingPlatformBuilderHook X.TestingPlatformBuilderHook | TESTINGPLATFORM_DEADLINE RETRIES | --timeout --report-trx",
                "B.dll: - |  | ",
                "C.dll: - |  | ",
                "D.dll: unsaid",
                "E.dll: Microsoft.Testing.Platform.MSBuild.TestingPlatformBuilderHook |  | -",
                "F.dll: Microsoft.Testing.Platform.MSBuild.TestingPlatformBuilderHook |  | -",
                "G.dll: Microsoft.Testing.Platform.MSBuild.TestingPlatformBuilderHook |  | -",
                "I.dll: unsaid",
                "K.dll: - |  | ",
                $"L.dll: {Differs}",
                $"M.dll: {Differs}",
                "N.dll: cannot be held to what its build said, for its build said nothing of it",
                $"O.dll: {Differs}",
            ],
            leg.Witness.Applications("test")!
                .OrderBy(application => application.Key, StringComparer.Ordinal)
                .Select(application => application.Value switch
                {
                    { Differs: { } differs } => $"{Path.GetFileName(application.Key)}: {differs}",
                    { } said => $"{Path.GetFileName(application.Key)}: {Words(said.Extensions)} | {string.Join(' ', said.Variables)} | {Words(said.Options)}",
                    null => $"{Path.GetFileName(application.Key)}: unsaid",
                }));
        Assert.Equal(leg.Output("A.dll"), leg.Witness.Applications("test")!.Keys.Order(StringComparer.Ordinal).First());
        Assert.Null(leg.Witness.Applications("test.s1of2"));

        static string Words(IReadOnlyList<string>? words) => words is null ? "-" : string.Join(' ', words);
    }

    /// <summary>
    /// What the builds said is read once, as the first process of the leg's tests is readied, of what the harness saved as
    /// the build ended - the tests are the work's own code, and can rewrite a record after it was written - so a build's
    /// record written after that is not read, by a later process of the leg's either; a later run that does not build, its
    /// processes readied as a leg's shards' are, reads what was saved, never what an earlier run's tests rewrote; and where
    /// it was not read, as before any process was readied, or nothing was saved, as where no build finished, each
    /// application is held to nothing, saying why.
    /// </summary>
    [Fact]
    public void WhatTheBuildsSaid_IsReadOnce_AsTheFirstProcessOfTheTestsIsReadied()
    {
        const string Hook = "generated Microsoft.Testing.Platform.MSBuild.TestingPlatformBuilderHook";
        const string Differs = "is not what its build said of it before its tests started, and its tests may have written it";
        using var leg = new Leg();
        using var unfinished = new Leg();

        leg.Says("A", "A.dll", calibration: string.Empty, shown: string.Empty, hooks: Hook, directory: leg.TestedIn);

        Assert.Equal("was not read of its build before its tests started", Assert.Single(leg.Witness.Applications("test")!).Value!.Differs);

        leg.Says("A", "A.dll", calibration: string.Empty, shown: string.Empty, hooks: string.Empty, built: $"{Hook}||");
        leg.Witness.EndBuild();
        leg.Witness.BeginTests("test");

        // The tests rewrite what MSBuild said.
        foreach (var record in Directory.EnumerateFiles(leg.MadeIn, "*.txt"))
        {
            File.Delete(record);
        }

        leg.Says("A", "A.dll", calibration: string.Empty, shown: string.Empty, hooks: string.Empty, built: $"{Hook} X.TestingPlatformBuilderHook||");

        // A later run that does not build, its process readied by the record its args name: held to what the build said as it
        // ended, which its record says the same of, and not to what the tests rewrote, which it does not.
        foreach (var (hooks, differs) in new[] { (Hook, (string?)null), ($"{Hook} X.TestingPlatformBuilderHook", Differs) })
        {
            var again = leg.Beside("App.slnx");

            again.BeginTests([MSBuildWitness.TestedArgument(leg.Project("App.slnx"), "test")], null, null);
            leg.Says("A", "A.dll", calibration: string.Empty, shown: string.Empty, hooks: hooks, directory: leg.TestedIn);

            Assert.Equal(differs, Assert.Single(again.Applications("test")!).Value!.Differs);
        }

        // What is saved is written again after the leg's first process was readied, and a later process of the leg's is readied.
        leg.Witness.EndBuild();
        leg.Witness.BeginTests("test");
        leg.Says("A", "A.dll", calibration: string.Empty, shown: string.Empty, hooks: $"{Hook} X.TestingPlatformBuilderHook", directory: leg.TestedIn);

        Assert.Equal(Differs, Assert.Single(leg.Witness.Applications("test")!).Value!.Differs);

        unfinished.Says("A", "A.dll", calibration: string.Empty, shown: string.Empty, hooks: string.Empty, built: $"{Hook}||");
        unfinished.Witness.BeginTests("test");
        unfinished.Says("A", "A.dll", calibration: string.Empty, shown: string.Empty, hooks: Hook, directory: unfinished.TestedIn);

        Assert.Equal(
            "cannot be held to what its build said, for no build of its project that finished here had what it said saved as it ended",
            Assert.Single(unfinished.Witness.Applications("test")!).Value!.Differs);
    }

    /// <summary>
    /// What the builds of a tree's legs said is the tree's own state: among the paths sealed to a leg's isolated work, and
    /// carried by no sync, nor deleted by one - a copy's builds said what they said of its own build directories.
    /// </summary>
    [Fact]
    public void WhatTheBuildsSaid_IsTheTreesOwnState_SealedToIsolatedWork_AndCarriedByNoSync()
    {
        const string Said = Core.Repository.HarnessLayout.BuildsSaidDirectoryRelative;
        var exclusions = new Core.Sync.SyncExclusions(new Core.Configuration.SyncConfig(), ".worktrees");

        Assert.Equal(".harness-config/builds-said", Said);
        Assert.Contains(Said, Core.Repository.HarnessLayout.StatePaths(".worktrees"));

        foreach (var path in new[] { Said, $"{Said}/.gitignore", $"{Said}/abc/def/a.txt" })
        {
            Assert.True(Core.Sync.HarnessDirectorySync.IsRunState(path), path);
            Assert.True(exclusions.IsWithheldFromTransfer(path), path);
            Assert.True(exclusions.IsProtectedFromDeletion(path), path);
        }

        Assert.False(Core.Sync.HarnessDirectorySync.IsRunState($"{Said}-other/a.txt"));
    }

    /// <summary>
    /// What a build said is saved where the leg's isolated work cannot write - the tree's own state, which ignores itself, by
    /// the build directory and the project - never in the build directory: tests that rewrite all the build directory holds
    /// of what its build said, MSBuild's records and all beside them, before a later run that does not build change nothing
    /// that run reads, as its processes are readied and after its tests ran; and it goes with what MSBuild wrote as the
    /// directory is forgotten, as a build of it from clean does, and as the directory is removed.
    /// </summary>
    [Fact]
    public void WhatABuildSaid_IsSavedInTheTreesOwnState_WhichTestsThatRewriteTheBuildDirectoryDoNotReach()
    {
        using var leg = new Leg();
        var files = new HarnessFactory().FileSystem;
        var saves = leg.Whole(Path.Combine(Core.Repository.HarnessLayout.DirectoryName, Core.Repository.HarnessLayout.BuildsSaidDirectoryName));
        var started = leg.Whole("s");
        var environment = Started();

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));

        Assert.Equal(Core.Repository.HarnessLayout.SelfIgnoreRule, File.ReadAllText(Path.Combine(saves, ".gitignore")));
        Assert.True(Directory.Exists(MSBuildWitness.SavedOf(leg.Whole("."), leg.BuildDirectory, leg.Project("App.slnx"))));

        // The tests rewrite all the build directory holds of what the build said: its records gone whole, and written again
        // of another project listed, another file made, started elsewhere.
        Directory.Delete(Path.Combine(leg.BuildDirectory, MSBuildWitness.DirectoryName), recursive: true);
        leg.Lists(("Gone", true));
        leg.Says("T", "Other.dll", start: leg.Whole("q"));

        // A later run that does not build reads what the build said as it ended, as its process is readied and after it ran.
        var again = leg.Beside("App.slnx");

        again.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn);
        again.Reading([], leg.Whole("."), environment);

        Assert.Null(again.Unproved("test", [], environment));
        Assert.Equal([leg.Output("T.dll")], again.TestApplications());
        Assert.Equal(started, again.ApplicationsStart(started));
        Assert.Empty(again.StartedElsewhere(started));

        // Forgotten with what MSBuild wrote, as a build of the directory from clean, or its removal, has it.
        MSBuildWitness.Forget(files, leg.Whole("."), leg.BuildDirectory);

        var forgotten = leg.Beside("App.slnx");

        forgotten.Reading([], leg.Whole("."), environment);

        Assert.Equal([".gitignore"], Directory.EnumerateFileSystemEntries(saves).Select(Path.GetFileName));
        Assert.Equal(
            $"no build of '{leg.Project("App.slnx")}' that finished here says what it made, so nothing says what its tests are of; build the leg",
            forgotten.Unproved("test", [], environment));
    }

    /// <summary>
    /// Every reading of what the last build said as its tests run is of what the harness saved as it ended, never of what
    /// MSBuild wrote, which the tests, the work's own code, can rewrite after it: which projects it listed, which test
    /// applications it made, where each starts - and so whether the tests ran what it made, and where each started.
    /// </summary>
    [Fact]
    public void WhatTheTestsAreHeldTo_IsWhatTheBuildSaidAsItEnded_ThoughTheTestsRewriteIt()
    {
        using var leg = new Leg();
        var started = leg.Whole("s");

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));

        // The tests rewrite what MSBuild said: another project listed, another file made, started elsewhere.
        foreach (var record in Directory.EnumerateFiles(leg.MadeIn, "*.txt"))
        {
            File.Delete(record);
        }

        leg.Lists(("Gone", true));
        leg.Says("T", "Other.dll", start: leg.Whole("q"));
        leg.Tested("T.dll");

        Assert.Null(leg.Unproved());
        Assert.Equal([leg.Output("T.dll")], leg.Witness.TestApplications());
        Assert.Equal(started, leg.Witness.ApplicationsStart(started));
        Assert.Equal((IReadOnlyDictionary<string, string>)new Dictionary<string, string> { [leg.Output("T.dll")] = started }, leg.Witness.ApplicationStarts(started));

        leg.Witness.BeginTests("test");
        leg.Says("T", "T.dll", leg.TestedIn, start: leg.Whole("r"));

        IReadOnlyList<(string, string?)> elsewhere = [(leg.Output("T.dll"), leg.Whole("r"))];

        Assert.Equal(elsewhere, leg.Witness.StartedElsewhere(started));
    }

    /// <summary>
    /// Where the run's own record says a test application started is held to where the build said it starts, which what it
    /// is handed was read from before it started, by the one rule both are read by: each that started elsewhere - a property
    /// only the tests are given moved it - is said once, with where, or that its record does not say. None where each
    /// started where the build said, where the build said nothing of it, or before a run readied its record.
    /// </summary>
    /// <param name="built">Where the build said it starts: a directory of the tree, empty for none, <c>-</c> where its record does not say.</param>
    /// <param name="ran">Where the run's record says it started, as <paramref name="built"/> is.</param>
    /// <param name="elsewhere">Where it is said to have started elsewhere, of the tree, <c>-</c> for a record that does not say; <see langword="null"/> for not.</param>
    [Theory]
    [InlineData("", "", null)]
    [InlineData("r", "r", null)]
    [InlineData("", "r", "r")]
    [InlineData("r", "", "s")]
    [InlineData("r", "-", "-")]
    [InlineData("-", "r", null)]
    public void WhereTheRunSaysAnApplicationStarted_IsHeldToWhereTheBuildSaidItStarts(string built, string ran, string? elsewhere)
    {
        using var leg = new Leg();

        leg.Lists(("A", true));
        leg.Says("A", "A.dll", start: Start(built));
        leg.Witness.EndBuild();
        leg.Says("A", "A.dll", leg.TestedIn, start: Start("q"));

        Assert.Empty(leg.Witness.StartedElsewhere(leg.Whole("s")));

        leg.Witness.BeginTests("test");
        leg.Says("A", "A.dll", leg.TestedIn, start: Start(ran));
        leg.Says("A", "A.dll", leg.TestedIn, start: Start(ran));

        IReadOnlyList<(string, string?)> expected = elsewhere is null ? [] : [(leg.Output("A.dll"), elsewhere == "-" ? null : leg.Whole(elsewhere))];

        Assert.Equal(expected, leg.Witness.StartedElsewhere(leg.Whole("s")));

        string? Start(string said) => said switch { "-" => null, "" => string.Empty, _ => leg.Whole(said) };
    }

    /// <summary>Where no build that finished says anything, nothing says where the test applications start.</summary>
    [Fact]
    public void WhereNoBuildSaidAnything_NothingSaysWhereTheTestApplicationsStart()
    {
        using var leg = new Leg();

        leg.Says("A", "A.dll", start: string.Empty);

        Assert.Null(leg.Witness.ApplicationsStart(leg.Whole("s")));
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

        Assert.StartsWith("no build of ", other.Unproved("test", [], Started()), StringComparison.Ordinal);
        other.BeginBuild();
        other.EndBuild();
        other.BeginTests("test");
        Assert.Null(leg.Unproved());

        leg.Witness.BeginTests("test-2");
        Assert.Null(leg.Unproved());
        Assert.StartsWith("dotnet test ran nothing of ", leg.Witness.Unproved("test-2", [], Started()), StringComparison.Ordinal);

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
        File.WriteAllText(Path.Combine(leg.MadeIn, file), text);
        leg.Built(("T", "T.dll", true));
        leg.Tested("T.dll");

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
        leg.Witness.EndBuild();
        Assert.StartsWith($@"its build makes {Elsewhere}\U.dll outside the leg's build directory, ", leg.Unproved("test", "--no-launch-profile"), StringComparison.Ordinal);

        using (TestIsolation.Hiding(leg.Whole("secrets")))
        {
            Assert.Equal($"{Unread}'{leg.BuildDirectory}' can be no file", leg.Unproved("test", "--no-launch-profile"));
        }
    }

    /// <summary>
    /// What MSBuild said is never read through a link, though one leads to just what it said: a build that ends with one in
    /// what it said saves why in place of it, and nothing is proved, in that run or a later one, though what it said is whole
    /// again: nor is which project each thing it made was made of known, so the next build starts from clean, and once that
    /// one ends without, its tests are proved.
    /// </summary>
    [Fact]
    public void WhatMSBuildSaid_IsNeverReadThroughALink()
    {
        using var leg = new Leg();

        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));

        var said = Directory.EnumerateFiles(leg.MadeIn, "*.txt").Single();

        leg.Tested("T.dll");
        Assert.Null(leg.Unproved());

        File.Move(said, leg.Whole("aside.txt"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(said, leg.Whole("aside.txt")));
        leg.Witness.EndBuild();

        // What MSBuild wrote is whole again after that build ended: what was saved as it ended says why all the same.
        File.Delete(said);
        File.Move(leg.Whole("aside.txt"), said);

        const string Unread = "what MSBuild said of its build and its tests could not be read: ";
        var link = string.Empty;

        foreach (var witness in new[] { leg.Witness, leg.Beside("App.slnx") })
        {
            witness.Reading([], leg.Whole("."), Started());

            var why = witness.Unproved("test", [], Started());

            Assert.NotNull(why);
            Assert.StartsWith(Unread + "'", why, StringComparison.Ordinal);
            Assert.EndsWith(", which the tool never follows in a place an isolated process writes", why, StringComparison.Ordinal);
            link = why[Unread.Length..];
        }

        leg.Witness.EndBuild();

        // Which project each thing the build with the link made was made of cannot be told either, so the next build starts
        // from clean, which forgets it (MSBuildWitness.Forget): said as what it is, naming the record and why - not as a build
        // that was stopped, which it was not - and so by every build after it, though what they said is whole.
        Assert.Equal($"{Unread}a build's record of what it made, '{said}', could not be read: {link}", leg.Witness.MadeOfAnother());

        MSBuildWitness.Forget(new HarnessFactory().FileSystem, leg.Whole("."), leg.BuildDirectory);
        leg.Witness.BeginBuild();
        leg.Lists(("T", true));
        leg.Built(("T", "T.dll", true));

        // A run after that build, whose tests say what they ran over what the later run's readying left.
        leg.Tested("T.dll");
        Assert.Null(leg.Unproved());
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
        var note = leg.Witness.Saying(new Dictionary<string, string?>(), [])[MSBuildWitness.CommonImports]!;
        var written = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        Assert.Equal((MSBuildWitness.Targets, MSBuildWitness.TestTargetsNote), (File.ReadAllText(targets), File.ReadAllText(note)));
        Assert.Equal("Project", XDocument.Parse(MSBuildWitness.Targets).Root!.Name.LocalName);
        Assert.Equal("Project", XDocument.Parse(MSBuildWitness.TestTargetsNote).Root!.Name.LocalName);

        File.SetLastWriteTimeUtc(targets, written);
        leg.Witness.BeginTests("test");
        leg.Witness.BeginBuild();
        leg.Beside("Other.slnx").BeginBuild();
        Assert.Equal(written, File.GetLastWriteTimeUtc(targets));

        File.WriteAllText(targets, "<Project />");
        File.WriteAllText(note, "<Project />");
        leg.Witness.BeginBuild();
        Assert.Equal((MSBuildWitness.Targets, MSBuildWitness.TestTargetsNote), (File.ReadAllText(targets), File.ReadAllText(note)));

        var users = leg.Write("users.txt", "the user's own");

        File.Delete(targets);
        TestLinks.OrSkip(() => File.CreateSymbolicLink(targets, users));

        leg.Witness.BeginTests("test");
        Assert.Equal("the user's own", File.ReadAllText(users));
        Assert.Equal((MSBuildWitness.Targets, (FileAttributes)0), (File.ReadAllText(targets), File.GetAttributes(targets) & FileAttributes.ReparsePoint));
    }

    /// <summary>
    /// The project beside the targets file that reads a response file and each it names in turn finds the names in what the
    /// file holds, read whole, each name whole - by the one way the witness splits a text into items, whose every element
    /// MSBuild keeps escaped, so a quote, a <c>$(</c>, an <c>@(</c>, a <c>%</c> or a <c>;</c> in a name is the name's: a word
    /// after <c>@</c> on a line that does not start with <c>#</c>, as the platform reads one - and marks the file before it
    /// looks at what the file names, the mark kept until the targets file has read what each file gave, so one a list names
    /// that is marked - read already, or being read, a cycle - is never asked for again: each file is read once, however
    /// many name it, and the project never calls itself as it runs. Where the mark is not made, nothing the file names is.
    /// Each name is an item of its own, its file and its mark's key made as the project is read, never by a batch.
    /// </summary>
    [Fact]
    public void TheProjectThatReadsAResponseFile_FindsEachNameWhole_AndMarksItBeforeWhatItNames()
    {
        using var leg = new Leg();

        leg.Witness.BeginBuild();

        var targets = leg.Witness.Saying(new Dictionary<string, string?>(), [])[MSBuildWitness.Imports]!;

        Assert.Equal(MSBuildWitness.ResponsesProject, File.ReadAllText(Path.Combine(Path.GetDirectoryName(targets)!, "witness.responses.proj")));

        var held = ResponsesTarget("Held");
        var steps = held.Elements().ToList();

        int At(Func<XElement, bool> step) => steps.FindIndex(one => step(one));

        const string Marked = "'$(_DssHarnessMark)' != ''";

        var mark = At(step => step.Name == "MakeDir" && (string?)step.Attribute("Directories") == "$(_DssHarnessMark)" && (string?)step.Attribute("Condition") == Marked);
        var hash = At(step => step.Name == "GetFileHash");
        var hashed = At(step => step.Name == "WriteLinesToFile" && (string?)step.Attribute("File") == $"$(Marks){MSBuildWitness.HashedLines}");
        var text = At(step => step.Name == "PropertyGroup" && step.Element("_DssHarnessText") is not null);
        var names = At(step => step.Name == "ItemGroup" && step.Element("_DssHarnessFound") is not null);
        var call = At(step => step.Name == "MSBuild");
        var pattern = @"(?m)(?<!^\s*#[^\n]*)(?<=(?:^|\s)@)\S+";

        Assert.True(mark >= 0 && mark < hash && hash < hashed && hashed < text && text < names && names < call && call == steps.Count - 1, string.Join(", ", steps.Select(step => step.Name.LocalName)));
        Assert.DoesNotContain(steps, step => step.Name == "RemoveDir");
        Assert.Equal(("'$(Read)' == 'true'", "$(Marks)$(Key)"), ((string?)held.Element("PropertyGroup")!.Element("_DssHarnessMark")!.Attribute("Condition"), held.Element("PropertyGroup")!.Element("_DssHarnessMark")!.Value));
        Assert.Equal("'$(_DssHarnessMark)' != '' and Exists('$(_DssHarnessMark)') and '$(_DssHarnessHash)' != ''", (string?)steps[text].Attribute("Condition"));
        Assert.Equal("$([System.IO.File]::ReadAllText('$(File)'))", steps[text].Element("_DssHarnessText")!.Value);
        Assert.Equal(MSBuildWitness.EachMatch("$(_DssHarnessText)", pattern), (string?)steps[names].Element("_DssHarnessFound")!.Attribute("Include"));
        Assert.Equal(
            ("Each", "'$(_DssHarnessNames)' != ''", "Names=$([MSBuild]::Escape($(_DssHarnessNames)));" + Handed),
            ((string?)steps[call].Attribute("Targets"), (string?)steps[call].Attribute("Condition"), (string?)steps[call].Attribute("Properties")));
        Assert.Equal(
            ("$(_DssHarnessHash)$(_DssHarnessSaid)", "'$(_DssHarnessHash)' != ''"),
            ((string?)steps[hashed].Attribute("Lines"), (string?)steps[hashed].Attribute("Condition")));

        // A word after @ on a line that is no comment, each whole, as the platform reads one.
        Assert.Equal(
            ["a.rsp", "b%3B;$(c)@(d)'e.rsp", "f"],
            Regex.Matches("# not @x\n--y @a.rsp @b%3B;$(c)@(d)'e.rsp\r\n  # @z\n\t@f\nx@g", pattern).Select(match => match.Value));

        // Each name an item of its own, its file and its mark's key made as the project is read; each file asked for alone,
        // where it is there and unmarked, with nothing of the list it was named in.
        var name = Responses().Elements("ItemGroup").Single(group => group.Element("_DssHarnessName") is not null);
        var each = ResponsesTarget("Each");

        Assert.Equal(("'$(Names)' != ''", MSBuildWitness.EachMatch("$(Names)", @"\S+")), ((string?)name.Attribute("Condition"), (string?)name.Element("_DssHarnessName")!.Attribute("Include")));
        Assert.Equal(
            [
                ("File", null, "$([MSBuild]::NormalizePath('$(Base)', '%(Identity)'))"),
                ("Key", null, $"$([MSBuild]::StableStringHash('$({MSBuildWitness.DigestKey})%(File)', 'Sha256'))"),
                ("AdditionalProperties", "$([System.IO.File]::Exists('%(File)')) and !Exists('$(Marks)%(Key)')", "File=%(File);Key=%(Key)"),
            ],
            name.Element("_DssHarnessName")!.Elements().Select(step => (step.Name.LocalName, (string?)step.Attribute("Condition"), step.Value)));
        Assert.Equal("@(_DssHarnessName->HasMetadata('AdditionalProperties'))", (string?)each.Element("ItemGroup")!.Element("_DssHarnessHolding")!.Attribute("Include"));
        Assert.Equal(
            ("@(_DssHarnessHolding->'$(MSBuildThisFileFullPath)')", "Held", Handed, "Names", "'@(_DssHarnessHolding)' != ''"),
            each.Element("MSBuild") is { } holding
                ? ((string?)holding.Attribute("Projects"), (string?)holding.Attribute("Targets"), (string?)holding.Attribute("Properties"), (string?)holding.Attribute("RemoveProperties"), (string?)holding.Attribute("Condition"))
                : default);
    }

    /// <summary>
    /// Nothing the witness says of a word or a file is ever batched: MSBuild batches items by the values they hold compared
    /// in any case, so two names that differ only in case - two files where the file system tells them apart - would be one,
    /// and one of them unread or said as the other. The targets file's own target holds no metadata at all; the project
    /// beside it makes each word and each name an item of its own as it is read, and in its targets holds none but in the
    /// transform its words are returned by, which is no batch.
    /// </summary>
    [Fact]
    public void NoWordOrFileTheWitnessSays_IsBatched_AsMSBuildComparesWhatItBatchesInAnyCase()
    {
        var responses = Responses();

        Assert.DoesNotContain("%(", TargetNamed("_DssHarnessChooses").ToString(), StringComparison.Ordinal);
        Assert.Equal(
            ["@(_DssHarnessWord->'%(Says)')"],
            responses.Elements("Target").DescendantsAndSelf()
                .SelectMany(step => step.Attributes().Select(attribute => attribute.Value).Append(step.HasElements ? "" : step.Value))
                .Where(value => value.Contains("%(", StringComparison.Ordinal)));
        Assert.Equal(["_DssHarnessWord", "_DssHarnessName"], responses.Elements("ItemGroup").SelectMany(group => group.Elements()).Select(item => item.Name.LocalName));
    }

    /// <summary>
    /// Every condition of the files the witness writes is one MSBuild reads: each of its strings, a quote paired with the
    /// next as MSBuild's reader of conditions pairs them, holds whole expressions - a quote inside a quoted string, such as a
    /// property function's quoted argument within <c>Exists('...')</c>, ends the string there, and MSBuild refuses the
    /// condition (MSB4092), and with it the run of the project's tests.
    /// </summary>
    [Fact]
    public void EveryConditionOfTheWitnesssFiles_HoldsWholeExpressionsInEachOfItsStrings()
    {
        using var leg = new Leg();

        leg.Witness.BeginBuild();

        var targets = leg.Witness.Saying(new Dictionary<string, string?>(), [])[MSBuildWitness.Imports]!;
        var conditions = Directory.EnumerateFiles(Path.GetDirectoryName(targets)!)
            .Where(file => file.EndsWith(".targets", StringComparison.Ordinal) || file.EndsWith(".proj", StringComparison.Ordinal))
            .SelectMany(file => XDocument.Parse(File.ReadAllText(file)).Descendants()
                .Select(element => (string?)element.Attribute("Condition"))
                .OfType<string>()
                .Select(condition => (File: Path.GetFileName(file), Condition: condition)))
            .ToList();

        Assert.Contains(conditions, one => one.File == "witness.responses.proj");
        Assert.Contains(conditions, one => one.File == Path.GetFileName(targets));
        Assert.DoesNotContain(conditions, one => !Whole(one.Condition));

        // Its quotes paired, each string holding as many parentheses closed as opened.
        static bool Whole(string condition)
            => condition.Split('\'') is var parts
                && parts.Length % 2 == 1
                && parts.Where((_, at) => at % 2 == 1).All(text => text.Count(character => character == '(') == text.Count(character => character == ')'));
    }

    /// <summary>
    /// The targets file shows each file a value or a project names that MSBuild hashed - each named one, and the run settings
    /// file VSTest is given where it was there to hash - by its path from the tree's root the harness gives where it is in
    /// the tree, else as it is where it is below the NuGet package root, and by its digest alone anywhere else: the tree's
    /// rule last, so a package root inside the tree shows its files from the root; never a results directory or a report's
    /// name, which no hashed file is.
    /// </summary>
    [Fact]
    public void TheTargetsFile_ShowsAFileOfTheTreeByItsPathFromTheRoot_AndAPackagesAsItIs()
    {
        using var leg = new Leg();
        var says = TargetNamed("_DssHarnessChooses");
        void Shown(IEnumerable<XElement> steps, string of, string file, string tree, string packages)
        {
            Assert.Equal(
                [
                    ($"_DssHarness{of}InTree", $"'{tree}' != ''", $"$([MSBuild]::MakeRelative('{tree}', '{file}'))"),
                    ($"_DssHarness{of}InPackages", $"'{packages}' != ''", $"$([MSBuild]::MakeRelative('{packages}', '{file}'))"),
                    (
                        $"_DssHarness{of}Shown",
                        $"'$(_DssHarness{of}InPackages)' != '' and !$([System.IO.Path]::IsPathRooted('$(_DssHarness{of}InPackages)')) and !$(_DssHarness{of}InPackages.StartsWith('..'))",
                        file),
                    (
                        $"_DssHarness{of}Shown",
                        $"'$(_DssHarness{of}InTree)' != '' and !$([System.IO.Path]::IsPathRooted('$(_DssHarness{of}InTree)')) and !$(_DssHarness{of}InTree.StartsWith('..'))",
                        $"$(_DssHarness{of}InTree)"),
                ],
                steps.Where(step => step.Name.LocalName.StartsWith($"_DssHarness{of}In", StringComparison.Ordinal) || step.Name.LocalName == $"_DssHarness{of}Shown")
                    .Select(step => (step.Name.LocalName, (string?)step.Attribute("Condition"), step.Value)));
        }

        Assert.Equal(Path.GetFullPath(leg.Whole(".")), leg.Witness.Saying(new Dictionary<string, string?>(), [])[MSBuildWitness.TreeRootIn]);
        Assert.Equal(
            $"$([MSBuild]::NormalizeDirectory('$({MSBuildWitness.TreeRootIn})'))",
            says.Descendants("_DssHarnessTree").Single().Value);
        Assert.Equal("$([MSBuild]::NormalizeDirectory('$(NuGetPackageRoot)'))", says.Descendants("_DssHarnessPackages").Single().Value);

        // Each file the project beside the targets file hashes, where it hashes it, a line each.
        var held = ResponsesTarget("Held");

        Shown(held.Elements("PropertyGroup").SelectMany(group => group.Elements()), "", "$(File)", "$(Tree)", "$(Packages)");
        Assert.Equal(
            ("$(_DssHarnessSaid)=$(_DssHarnessShown)", "'$(_DssHarnessHash)' != '' and '$(_DssHarnessShown)' != ''"),
            held.Elements("WriteLinesToFile").Single(lines => (string?)lines.Attribute("File") == $"$(Marks){MSBuildWitness.ShownLines}") is { } line
                ? ((string?)line.Attribute("Lines"), (string?)line.Attribute("Condition"))
                : default);

        // The run settings file VSTest is given, where it was there to hash, by the same steps, said by its own digest.
        var settings = says.Elements("PropertyGroup").Single(group => group.Element("_DssHarnessSettingsLine") is not null);

        Assert.Equal("'$(_DssHarnessDigests)' == 'true' and '$(_DssHarnessSettingsHash)' != ''", (string?)settings.Attribute("Condition"));
        Shown(settings.Elements(), "Settings", "$(_DssHarnessSettingsPath)", "$(_DssHarnessTree)", "$(_DssHarnessPackages)");
        Assert.Equal(
            ("'$(_DssHarnessSettingsShown)' != ''", "$(_DssHarnessSettingsSaid)=$(_DssHarnessSettingsShown)"),
            ((string?)settings.Element("_DssHarnessSettingsLine")!.Attribute("Condition"), settings.Element("_DssHarnessSettingsLine")!.Value));
        Assert.Equal(
            "$([MSBuild]::Escape($(_DssHarnessSettingsLine)))",
            (string?)says.Elements("ItemGroup").SelectMany(group => group.Elements("_DssHarnessShownLine")).Single(line => line.Attribute("Include") is not null).Attribute("Include"));
        Assert.Equal(
            "@(_DssHarnessShownLine, '|')",
            says.Descendants("_DssHarnessShownSaid").Single().Value);
    }

    /// <summary>
    /// A process is started with the targets file in the variable MSBuild reads, over what it was started with before - spelt
    /// as the harness spells it, over one of another case: what that variable named is imported still, but for another leg's file of this one, which this process can be below,
    /// and not for one that only has its name, or is only in a directory of that name; and what the legs build is each
    /// directory whole, for a build alone. The note of the SDK's test targets is so too, in its own variable.
    /// </summary>
    [Fact]
    public void AProcess_IsStartedWithTheTargetsFile_BesideWhatItsVariableNamed()
    {
        using var leg = new Leg();
        var outer = Path.Combine("/outer/build/v", MSBuildWitness.DirectoryName, "witness.targets");

        IReadOnlyDictionary<string, string?> Saying(string? named, params string[] builds)
            => leg.Witness.Saying(new Dictionary<string, string?> { ["Kept"] = "yes", [MSBuildWitness.Imports.ToUpperInvariant()] = named }, builds);

        Assert.Equal("yes", Saying(null)["Kept"]);
        Assert.Equal(
            new KeyValuePair<string, string?>(MSBuildWitness.Imports, Path.Combine(leg.BuildDirectory, MSBuildWitness.DirectoryName, "witness.targets")),
            Assert.Single(Saying("mine"), set => set.Key.Equals(MSBuildWitness.Imports, StringComparison.OrdinalIgnoreCase)));
        Assert.All(
            new[] { "mine.targets", "/mine/witness.targets", $"/outer/{MSBuildWitness.DirectoryName}/mine.targets" },
            named => Assert.Equal(named, Saying(named)["DssHarnessImports"]));
        Assert.All(new[] { null, "", outer }, named => Assert.DoesNotContain("DssHarnessImports", Saying(named).Keys));
        Assert.DoesNotContain("DssHarnessLegsBuilds", Saying(null).Keys);

        IReadOnlyDictionary<string, string?> Noting(string? named)
            => leg.Witness.Saying(new Dictionary<string, string?> { [MSBuildWitness.CommonImports.ToLowerInvariant()] = named }, []);

        Assert.Equal(
            new KeyValuePair<string, string?>(MSBuildWitness.CommonImports, Path.Combine(leg.BuildDirectory, MSBuildWitness.DirectoryName, "witness.common.targets")),
            Assert.Single(Noting("mine"), set => set.Key.Equals(MSBuildWitness.CommonImports, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal("mine.targets", Noting("mine.targets")["DssHarnessCommonImports"]);
        Assert.All(
            new[] { null, "", Path.Combine("/outer/build/v", MSBuildWitness.DirectoryName, "witness.common.targets") },
            named => Assert.DoesNotContain("DssHarnessCommonImports", Noting(named).Keys));
        Assert.Equal(Path.Combine("/outer", MSBuildWitness.DirectoryName, "witness.targets"), Noting(Path.Combine("/outer", MSBuildWitness.DirectoryName, "witness.targets"))["DssHarnessCommonImports"]);
        Assert.Equal($"{Path.Combine("a", "**")};{Path.Combine("b", "**")}", Saying(null, "a", "b")["DssHarnessLegsBuilds"]);
    }

    /// <summary>
    /// A property of the command line turns the targets on, never a variable: a test that builds something itself
    /// starts with every variable its leg's tests do, and none of their command line, so what it builds says nothing
    /// of the leg's build or of its phase's tests. A run of tests is therefore started with neither.
    /// </summary>
    [Fact]
    public void ATestRun_IsStartedWithNeitherPropertyThatTurnsTheTargetsOn()
    {
        using var leg = new Leg();

        var started = leg.Witness.Saying(new Dictionary<string, string?>(), []);

        Assert.DoesNotContain("DssHarnessMade", started.Keys);
        Assert.DoesNotContain("DssHarnessTested", started.Keys);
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

    /// <summary>
    /// As each project's tests are about to start on Microsoft.Testing.Platform, the targets file reads MSBuild's final value
    /// of each property that hands the test application its arguments for an option of xUnit v3's own reports, and says which
    /// ask for it; it refuses the project, naming it and them, after its record is written and before any test starts, only
    /// where the harness told it the rule a run of side-by-side applications meets refuses it (<see cref="DotnetTest.ReportsAtOnceOf"/>):
    /// it is told the verdict, never what the verdict is made of, and says why in the rule's own words.
    /// </summary>
    [Fact]
    public void AProjectAskingForXunitsReport_InWhatMSBuildHandsItsApplication_IsRefusedByTheTargets_WhereTheHarnessSaysSo()
    {
        var chooses = TargetNamed("_DssHarnessChooses").Element("PropertyGroup")!;
        var refuses = TargetNamed("_DssHarnessReportsAtOnce");

        string Read(string property)
            => $"'$(_DssHarnessStarted)' == 'true' and $([System.Text.RegularExpressions.Regex]::IsMatch('$({property})', '$(_DssHarnessXunitAsked)'))";

        Assert.Equal(MSBuildWitness.XunitAsked, chooses.Element("_DssHarnessXunitAsked")!.Value);
        Assert.Equal(
            [
                ((string?)null, string.Empty),
                (Read("TestingPlatformCommandLineArguments"), "TestingPlatformCommandLineArguments"),
                (Read("StartArguments"), "$(_DssHarnessReports) StartArguments"),
                (Read("_DssHarnessArguments"), "$(_DssHarnessReports) RunArguments"),
                ((string?)null, "$(_DssHarnessReports.Trim())"),
            ],
            chooses.Elements("_DssHarnessReports").Select(step => ((string?)step.Attribute("Condition"), step.Value)));
        Assert.Equal(
            ("_DssHarnessSay", $"'$(DssHarnessTested)' != '' and '$({MSBuildWitness.RefusesReports})' == 'true' and '$(_DssHarnessReports)' != ''"),
            ((string?)refuses.Attribute("AfterTargets"), (string?)refuses.Attribute("Condition")));
        Assert.Equal(
            "dssharness: $(MSBuildProjectName) asks its test application for xUnit v3's own report in its "
                + $"$(_DssHarnessReports.Replace(' ', ' and ')), {DotnetTest.ReportsLost}; dotnet test runs the applications side by "
                + $"side, and the leg's results are read from there. No test was run: {DotnetTest.OneAtATime}.",
            (string?)Assert.Single(refuses.Elements()).Attribute("Text"));
    }

    /// <summary>
    /// What the targets file reads for an option of xUnit v3's own reports, as MSBuild's own pattern reads it: one that starts
    /// the value or follows white space or a quote, as each word of the application's command line does, by one dash or two
    /// and in any case, as the platform reads an option and the rule the leg's own arguments are held to reads one
    /// (<see cref="DotnetTest.OptionBegins"/>); never three dashes, another report's, nor one inside another word.
    /// </summary>
    /// <param name="value">A property's final value.</param>
    /// <param name="asks">Whether it asks for the report.</param>
    [Theory]
    [InlineData("--report-xunit-trx", true)]
    [InlineData("--no-progress  --report-xunit-html --report-xunit-html-filename r.html", true)]
    [InlineData("\"--report-xunit-trx\"", true)]
    [InlineData("--results-directory x\t--report-xunit-trx", true)]
    [InlineData("--report-trx --report-trx-filename r.trx", false)]
    [InlineData("--no--report-xunit-trx", false)]
    [InlineData("--Report-Xunit-Trx", true)]
    [InlineData("-report-xunit-trx", true)]
    [InlineData("x -REPORT-XUNIT-HTML-FILENAME r.html", true)]
    [InlineData("---report-xunit-trx", false)]
    [InlineData("-report-trx", false)]
    [InlineData("", false)]
    public void WhatTheTargetsReadForXunitsReport_IsAnOptionOfItsOwn(string value, bool asks)
    {
        Assert.Equal(asks, Regex.IsMatch(value, MSBuildWitness.XunitAsked));
        Assert.Equal(asks, value.Split([' ', '\t', '"'], StringSplitOptions.RemoveEmptyEntries).Any(word => DotnetTest.OptionBegins(word, DotnetTest.XunitReportsName)));
    }

    /// <summary>
    /// The targets file is told to refuse such a project only of a process the rule refuses it of; of any other, and of a
    /// build, it is told nothing, and a variable the process would see that tells it so is removed.
    /// </summary>
    [Fact]
    public void TheTargetsAreToldToRefuse_OnlyOfAProcessTheRuleRefuses()
    {
        using var leg = new Leg();

        Assert.Equal("true", leg.Witness.Saying(Started(), [], ReportsAtOnce.Refused)[MSBuildWitness.RefusesReports]);
        Assert.False(leg.Witness.Saying(Started(), [], ReportsAtOnce.Said).ContainsKey(MSBuildWitness.RefusesReports));
        Assert.False(leg.Witness.Saying(Started(), [leg.BuildDirectory]).ContainsKey(MSBuildWitness.RefusesReports));
        Assert.Equal(
            (true, (string?)null),
            (leg.Witness.Saying(Started((MSBuildWitness.RefusesReports, "true")), [], ReportsAtOnce.Said).TryGetValue(MSBuildWitness.RefusesReports, out var removed), removed));
    }

    /// <summary>
    /// What asked side-by-side test applications for xUnit v3's own report where nothing read it before they started is
    /// said of each record a process was started into so, with the strictest way its processes were to meet it: each
    /// property the targets file found asking, an option a response file one of them names holds - a word of its lines, in
    /// any spelling, as the platform reads one, and not a line that starts with a #, which it skips - one a configuration
    /// file one names turns on, in any case, and a variable a project gives the application - each with whether the targets
    /// file read it. Of a record no process was started into so, nothing.
    /// </summary>
    [Fact]
    public void WhatAskedForXunitsReportAtOnce_IsSaidOfEachRecord_WithTheStrictestWayItsProcessesMetIt()
    {
        using var leg = new Leg();
        var run = leg.Whole("run");
        var response = leg.Write("run/a.rsp", "# --report-xunit-trx\n--no-progress \"-Report-Xunit-Html\"\n");
        var config = leg.Write("run/cfg/x.json", """{ "commandLineOptions": { "Report-Xunit-Trx": true, "report-xunit-html": false } }""");
        string[] arguments = ["test", MSBuildWitness.TestedArgument(leg.Project("App.slnx"), "test")];
        var (t, u) = (leg.Project("T"), leg.Project("U"));

        leg.Lists(("T", true), ("U", true));
        leg.Built(("T", "T.dll", true), ("U", "U.dll", true));

        List<(ReportsAtOnce, string, bool)> Asked(params ReportsAtOnce?[] processes)
        {
            var witness = leg.Beside("App.slnx");

            foreach (var atOnce in processes)
            {
                witness.BeginTests(arguments, atOnce, null);
            }

            leg.Says("T", "T.dll", leg.TestedIn, platform: "true", variables: "PLAIN commandLineOptions__report-xunit-trx", reports: "TestingPlatformCommandLineArguments RunArguments");
            leg.Says(
                "U",
                "U.dll",
                leg.TestedIn,
                platform: "true",
                options: "@a.rsp --config-file=cfg/x.json",
                @base: run,
                named: string.Join('|', Hashed(response) + response, Hashed(config) + config));

            var records = witness.AskedAtOnce();

            // One record, of the one process: what it asked is said of it together; none where no process was to meet it.
            Assert.Equal(processes.Any(atOnce => atOnce is not null) ? 1 : 0, records.Count);

            return [.. records.SelectMany(record => record.Asked.Select(one => (record.Meets, one.Asked, one.TargetsRead))).OrderBy(one => one.Asked, StringComparer.Ordinal)];
        }

        (string Asked, bool TargetsRead)[] said =
        [
            ($"'-Report-Xunit-Html' in '{response}', which the TestingPlatformCommandLineArguments of '{u}' names", false),
            ($"commandLineOptions/Report-Xunit-Trx in '{config}', which the TestingPlatformCommandLineArguments of '{u}' names", false),
            ($"the RunArguments of '{t}'", true),
            ($"the TestingPlatformCommandLineArguments of '{t}'", true),
            ($"the variable commandLineOptions__report-xunit-trx that '{t}' gives it", false),
        ];

        Assert.Equal(
            [.. said.OrderBy(one => one.Asked, StringComparer.Ordinal).Select(one => (ReportsAtOnce.Refused, one.Asked, one.TargetsRead))],
            Asked(ReportsAtOnce.Said, ReportsAtOnce.Refused));
        Assert.Equal(
            [.. said.OrderBy(one => one.Asked, StringComparer.Ordinal).Select(one => (ReportsAtOnce.Said, one.Asked, one.TargetsRead))],
            Asked(ReportsAtOnce.Said, null));
        Assert.Empty(Asked(null, null));
    }

    /// <summary>
    /// What each project handed its test application that can name where a report is written is said of each process that
    /// runs tests and was started into a record, with where that process has them write their reports: each application of
    /// Microsoft.Testing.Platform a project of the record said, where it starts, and each property's arguments as the
    /// application reads them - a value of where a report goes as it is, a response file one names by the arguments it held
    /// (not a line that starts with a #), a configuration file one names by the options it turns on, in any case - each named
    /// by the property and the project - every property, one the process's own arguments give too, as what those were judged
    /// by before it started is only what they say. Of a process that lists tests, and of a project on VSTest, nothing.
    /// </summary>
    [Fact]
    public void WhatEachProjectHandsItsApplication_OfWhereAReportIsWritten_IsSaidOfEachProcessThatRunsTests()
    {
        using var leg = new Leg();
        var run = leg.Whole("run");
        var results = leg.Whole("results");
        var response = leg.Write("run/a.rsp", "# --report-xunit-trx-filename\n--report-trx-filename\nr.trx\n");
        var config = leg.Write("run/cfg/x.json", """{ "commandLineOptions": { "Report-Trx-Filename": "c.trx", "report-trx": true } }""");
        var listing = MSBuildWords.In(leg.BuildDirectory, MSBuildWitness.TestedArgument(leg.Project("App.slnx"), "test-2"));
        var (t, u, w) = (leg.Project("T"), leg.Project("U"), leg.Project("W"));
        var witness = leg.Beside("App.slnx");

        witness.BeginTests(["test", MSBuildWitness.TestedArgument(leg.Project("App.slnx"), "test"), "-p:StartArguments=--x"], null, new TestReports(results));
        witness.BeginTests(["test", MSBuildWitness.TestedArgument(leg.Project("App.slnx"), "test-2"), DotnetTest.ListTests], null, null);

        leg.Says(
            "T",
            "T.dll",
            leg.TestedIn,
            platform: "true",
            options: "--report-trx --report-trx-filename=r.trx --results-directory=out",
            starts: "--report-trx-filename=s.trx",
            @base: run);
        leg.Says(
            "U",
            "U.dll",
            leg.TestedIn,
            platform: "true",
            options: "@a.rsp --config-file=cfg/x.json",
            @base: run,
            named: string.Join('|', Hashed(response) + response, Hashed(config) + config));
        leg.Says("W", "W.dll", leg.TestedIn, sets: "StartArguments", platform: "true", starts: "--report-trx-filename=w.trx", @base: run);
        leg.Says("V", "V.dll", leg.TestedIn, options: "--report-trx-filename=v.trx");
        leg.Says("T", "T.dll", listing, platform: "true", options: "--report-trx-filename=r.trx", @base: run);

        List<string> Handed()
        {
            var runs = witness.ReportsHanded();

            Assert.Equal([3], runs.Select(one => one.Count));

            return
            [
                .. runs.SelectMany(one => one).SelectMany(application => application.Handed.Select(handed =>
                    $"{Path.GetFileName(application.Application)} {application.Directory} {application.Start}: {handed.Of}: "
                    + string.Join(' ', handed.Asked.Select(word => word.Said)))).Order(StringComparer.Ordinal),
            ];
        }

        string[] judged =
        [
            $"T.dll {results} {run}: the TestingPlatformCommandLineArguments of '{t}': '--report-trx' '--report-trx-filename=r.trx' '--results-directory=out'",
            $"U.dll {results} {run}: the TestingPlatformCommandLineArguments of '{u}': '--report-trx-filename' in '{response}' 'r.trx' in '{response}' "
                + $"'--config-file=cfg/x.json' '--Report-Trx-Filename' in '{config}' 'c.trx' in '{config}' '--report-trx' in '{config}' 'true' in '{config}'",
            $"W.dll {results} {run}: the StartArguments of '{w}': '--report-trx-filename=w.trx'",
        ];

        Assert.Equal(
            judged.Append($"T.dll {results} {run}: the StartArguments of '{t}': '--report-trx-filename=s.trx'").Order(StringComparer.Ordinal),
            Handed());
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

        /// <summary>
        /// Why its tests prove nothing, where dotnet test was started with <paramref name="arguments"/> and none of this
        /// process's variables: the response files MSBuild will read are read first, as <c>TestService</c> does before it starts.
        /// </summary>
        public string? Unproved(params string[] arguments)
        {
            Witness.Reading(arguments, _temp.Path, Started());

            return Witness.Unproved("test", arguments, Started());
        }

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
            string gives = "",
            string platform = "",
            string settings = "",
            string hash = "",
            string config = "",
            string variables = "",
            string options = "",
            string starts = "",
            string runs = "",
            string @base = "",
            string named = "",
            string cli = "",
            string reports = "",
            string? start = "",
            string? calibration = null,
            string? shown = null,
            string? hooks = null,
            string? built = null)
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
                gives,
                platform,
                settings,
                hash,
                config,
                variables,
                options,
                starts,
                runs,
                @base,
                named,
                cli,
                reports,
                start,
                calibration,
                shown,
                hooks,
                built);

        /// <summary>Has dotnet test say it entered the target that runs a project's tests, for <paramref name="framework"/>.</summary>
        public void Enters(string project, string framework) => MSBuildWords.Enter(TestedIn, Project(project), framework);
    }

    /// <summary>What <c>Each</c> and <c>Held</c> of the project beside the targets file give each other.</summary>
    private const string Handed =
        "Read=$(Read);Base=$([MSBuild]::Escape($(Base)));Marks=$([MSBuild]::Escape($(Marks)));Tree=$([MSBuild]::Escape($(Tree)));Packages=$([MSBuild]::Escape($(Packages)))";

    /// <summary>The project beside the targets file.</summary>
    private static XElement Responses() => XElement.Parse(MSBuildWitness.ResponsesProject);

    /// <summary>The target of the project beside the targets file that <paramref name="name"/> names.</summary>
    private static XElement ResponsesTarget(string name)
        => Responses().Elements("Target").Single(target => (string?)target.Attribute("Name") == name);

    /// <summary>The target of the targets file that <paramref name="name"/> names.</summary>
    private static XElement TargetNamed(string name)
        => XElement.Parse(MSBuildWitness.Targets).Elements("Target").Single(target => (string?)target.Attribute("Name") == name);

    /// <summary>The condition of the item group of <paramref name="target"/> that holds an item of <paramref name="property"/>.</summary>
    private static string? GroupHolding(XElement target, string property)
        => (string?)target.Elements("ItemGroup").Single(group => group.Elements().Any(item => (string?)item.Attribute("Include") == property)).Attribute("Condition");

    /// <summary>
    /// What dotnet test is started with: none of this process's own variables, which a test's machine can hold any of, and
    /// <paramref name="variables"/>.
    /// </summary>
    private static Dictionary<string, string?> Started(params (string Name, string? Value)[] variables)
    {
        var started = new Dictionary<string, string?>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<string>())
        {
            started[name] = null;
        }

        foreach (var (name, value) in variables)
        {
            started[name] = value;
        }

        return started;
    }

    /// <summary>What MSBuild's hash of <paramref name="file"/> says, in the capitals it writes one in.</summary>
    private static string Hashed(string file) => FileContentHash.Of(File.ReadAllBytes(file)).ToUpperInvariant();

    /// <summary>Why tests given <paramref name="named"/> prove nothing.</summary>
    private static string Leaving(string named)
        => $"dotnet test gives its tests the value of {named}, which can leave tests out or pass tests that failed, and the "
            + "leg's args do not say it: a project, a file it imports or that stands beside the tests, a variable or a response "
            + "file does; remove it there, and say it with the leg's args";

    /// <summary>
    /// Why tests given what <paramref name="named"/> gives, which could not be read as it was, prove nothing: with why a file
    /// of it is not known, where MSBuild said no digest of it that is believed.
    /// </summary>
    private static string NotRead(string named, string? why = null)
        => $"what {named} gives its tests could not be read through no link as it was when dotnet test began"
            + $"{(why is null ? string.Empty : $" ({why})")}, so nothing says it leaves no test out; remove it there, or give it "
            + "with the leg's args";
}
