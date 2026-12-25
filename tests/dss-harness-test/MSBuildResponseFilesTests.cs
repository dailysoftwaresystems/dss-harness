using System.Globalization;
using System.Text;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// What the response files MSBuild reads give a build: the two it reads unasked, and each one its command line names. Each
/// case is as MSBuild's own source reads them, and <see cref="DotnetTestEndToEndTests"/> builds and tests with one.
/// </summary>
public sealed class MSBuildResponseFilesTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly IFileSystem _fileSystem = new HarnessFactory().FileSystem;

    /// <summary>
    /// The nearest Directory.Build.rsp from what is built up is read, and no farther one, with the MSBuild.rsp beside what
    /// is built and no other; where there is neither, nothing is given. A directory that is built is where its project is.
    /// </summary>
    [Fact]
    public void TheNearestAbove_AndTheOneBeside_AreRead()
    {
        var built = _temp.WriteFile(Path.Combine("src", "app", "App.csproj"));

        Assert.Empty(Given(built));

        _temp.WriteFile("Directory.Build.rsp", "told:far");
        _temp.WriteFile("MSBuild.rsp", "told:elsewhere");
        _temp.WriteFile(Path.Combine("src", "MSBuild.rsp"), "told:above");

        Assert.Equal([("its Directory.Build.rsp", "told:far\n")], Pairs(built));

        _temp.WriteFile(Path.Combine("src", "Directory.Build.rsp"), "told:near");
        _temp.WriteFile(Path.Combine("src", "app", "MSBuild.rsp"), "told:beside");

        (string, string?)[] both = [("its Directory.Build.rsp", "told:near\n"), ("its MSBuild.rsp", "told:beside\n")];

        Assert.Equal(both, Pairs(built));
        Assert.Equal(both, Pairs(Path.GetDirectoryName(built)!));
    }

    /// <summary>
    /// What a line says is what MSBuild makes of it, however it ends: nothing for a comment, the file's own directory and
    /// each variable the build has in place of their names, which stand between two signs, and any other as it stands, an
    /// escape among them. An argument that only starts as one that names a file names none; an <c>@</c> alone names no file,
    /// which MSBuild refuses (WhatMSBuildRefusesInThem_IsSaid_AndTheRestCarriedStill).
    /// </summary>
    [Theory]
    [InlineData("# -p:Not=%CHOSEN% @more.rsp\r\n  # nor this\r\n-p:A=1", "-p:A=1\n")]
    [InlineData("-p:A=1\r\n-p:B=2", "-p:A=1\n-p:B=2\n")]
    [InlineData("XCHOSEN%", "XCHOSEN%\n")]
    [InlineData("  -p:A=%CHOSEN%;%Chosen%", "-p:A=pro;pro\n")]
    [InlineData("-p:A=%UNSET%%CHOSEN%", "-p:A=%UNSET%pro\n")]
    [InlineData("-p:A=%UNSET% -p:B=50% %CHOSEN%", "-p:A=%UNSET% -p:B=50% pro\n")]
    [InlineData("-p:A=a%3Bb%%", "-p:A=a%3Bb%%\n")]
    [InlineData("-p:A=one@example", "-p:A=one@example\n")]
    [InlineData("", "\n")]
    public void ALine_SaysWhatMSBuildMakesOfIt(string text, string said)
    {
        _temp.WriteFile("Directory.Build.rsp", text);

        Assert.Equal([("its Directory.Build.rsp", said)], Pairs(_temp.Combine("App.csproj"), ("CHOSEN", "pro")));
    }

    /// <summary>The variable that names a response file's own directory is that directory, and the separator after it.</summary>
    [Fact]
    public void AResponseFilesOwnDirectory_IsItsOwn()
    {
        _temp.WriteFile(Path.Combine("src", "Directory.Build.rsp"), "-p:A=%msbuildthisfiledirectory%x");

        Assert.Equal(
            [("its Directory.Build.rsp", $"-p:A={_temp.Combine("src")}{Path.DirectorySeparatorChar}x\n")],
            Pairs(_temp.Combine("src", "App.csproj")));
    }

    /// <summary>
    /// A file a line names is read too, with what it names: from where the build starts, whichever file names it, quoted
    /// where its name holds a space, and after the line that names it.
    /// </summary>
    [Theory]
    [InlineData("-v:m @more/args.rsp -nologo")]
    [InlineData("-v:m \"@more/args.rsp\" -nologo")]
    [InlineData("-v:m @\"more/args.rsp\" -nologo")]
    [InlineData("-v:m @more\\args.rsp -nologo")]
    [InlineData("-v:m -nologo \"@more/args.rsp")]
    public void AFileALineNames_IsReadWithIt(string line)
    {
        _temp.WriteFile(Path.Combine("src", "Directory.Build.rsp"), line + "\n-p:Last=1");
        _temp.WriteFile(Path.Combine("more", "args.rsp"), "-p:Told=1\n\"@with space.rsp\"");
        _temp.WriteFile("with space.rsp", "-p:Told=2");

        Assert.Equal(
            [("its Directory.Build.rsp", $"{line}\n-p:Told=1\n\"@with space.rsp\"\n-p:Told=2\n-p:Last=1\n")],
            Pairs(_temp.Combine("src", "App.csproj")));
    }

    /// <summary>
    /// A response file the command line names with a backslash is read where MSBuild reads it, each backslash the system's
    /// separator as MSBuild fixes a response file's name - as a file a line names is - and told by its name as typed.
    /// </summary>
    [Fact]
    public void AFileTheCommandLineNamesWithABackslash_IsReadAsMSBuildFixesItsName()
    {
        _temp.WriteFile(Path.Combine("more", "args.rsp"), "-p:Told=1");

        var given = MSBuildResponseFiles.Given(_fileSystem, _temp.Combine("App.csproj"), _temp.Path, ["@more\\args.rsp"], _ => null);

        Assert.Equal("-p:Told=1\n", given["its more\\args.rsp"]);
    }

    /// <summary>
    /// A response file the command line names is read after the two MSBuild reads unasked, by its name as typed, with the
    /// files its lines name: looked for where the build starts, as those are, whichever names them, and not beside the file
    /// that names them. Nothing after a <c>--</c> names one. One that is not there cannot be told.
    /// </summary>
    [Fact]
    public void AFileTheCommandLineNames_IsReadWithThem()
    {
        var built = _temp.WriteFile(Path.Combine("src", "app", "App.csproj"));
        var startedIn = _temp.Path;

        _temp.WriteFile(MSBuildResponseFiles.AboveName, "-p:Above=1");
        _temp.WriteFile(Path.Combine("src", "app", MSBuildResponseFiles.BesideName), "-p:Beside=1");
        _temp.WriteFile(Path.Combine("more", "args.rsp"), "-p:Configuration=Release\n@nested.rsp");
        _temp.WriteFile("nested.rsp", "-p:ArtifactsPath=%CHOSEN%");
        _temp.WriteFile(Path.Combine("src", "app", "nested.rsp"), "-p:ArtifactsPath=beside");
        _temp.WriteFile("never.rsp", "-p:Never=1");

        string[] arguments = ["-p:Typed=1", "@more/args.rsp", "@missing.rsp", "--", "@never.rsp"];

        Assert.Equal(
            [
                ("its Directory.Build.rsp", "-p:Above=1\n"),
                ("its MSBuild.rsp", "-p:Beside=1\n"),
                ("its missing.rsp", null),
                ("its more/args.rsp", "-p:Configuration=Release\n@nested.rsp\n-p:ArtifactsPath=pro\n"),
            ],
            Pairs(built, arguments, ("CHOSEN", "pro")));

        var files = MSBuildResponseFiles.Files(
            new HarnessFactory().FileSystem, built, startedIn, arguments, name => name == "CHOSEN" ? "pro" : null);

        Assert.Equal(
            [(_temp.Combine(MSBuildResponseFiles.AboveName), "-p:Above=1\n"), (_temp.Combine("src", "app", MSBuildResponseFiles.BesideName), "-p:Beside=1\n"), (_temp.Combine("more", "args.rsp"), "-p:Configuration=Release\n@nested.rsp\n-p:ArtifactsPath=pro\n"), (_temp.Combine("missing.rsp"), null)],
            files.Select(file => (file.File, file.Said)));
        var naming = Assert.Single(files[2].Arguments, argument => argument.Names is not null);
        Assert.Equal(("@nested.rsp", _temp.Combine("more", "args.rsp"), _temp.Combine("nested.rsp")), (naming.Written, naming.In.File, naming.Names!.File));
    }

    /// <summary>
    /// A file named again in another case is that file named again, whatever the file system of what is built - one that
    /// finds a name in another case, or one that holds two files by those names - as MSBuild compares the full paths of the
    /// files it reads, their case ignored, and ends the build: it cannot be told.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFileNamedAgainInAnotherCase_IsNamedAgain_WhateverTheFileSystem(bool folds)
    {
        var built = _temp.WriteFile(Path.Combine("src", "app", "App.csproj"));
        var root = Path.GetDirectoryName(built)!;

        _temp.WriteFile("Directory.Build.rsp", "@More.rsp @more.rsp\n-p:Last=1");

        // On a file system that folds case the second name is the first file; where it does not, another with the same text:
        // named again either way.
        _temp.WriteFile("More.rsp", "-p:A=1");
        _temp.WriteFile("more.rsp", "-p:A=1");

        var given = MSBuildResponseFiles.Given(new CaseOf(_fileSystem, root, folds), built, _temp.Path, [], _ => null);

        Assert.Equal([("its Directory.Build.rsp", (string?)null)], given.Select(pair => (pair.Key, pair.Value)).Order());
    }

    /// <summary>
    /// What a response file the command line names says is told alike by every walk while it holds what it holds, and
    /// otherwise once it changes: so that a build's record goes on from the last one's there, starts from clean once, and
    /// never loops.
    /// </summary>
    [Fact]
    public void AFileTheCommandLineNames_IsToldAlikeEachTime_AndOtherwiseOnceItChanges()
    {
        var built = _temp.WriteFile(Path.Combine("src", "app", "App.csproj"));
        var typed = _temp.WriteFile(Path.Combine("more", "args.rsp"), "-p:Configuration=Release");

        string?[] Said() => new[] { 1, 2 }.Select(_ => MSBuildResponseFiles.Given(_fileSystem, built, _temp.Path, ["@more/args.rsp"], _ => null).GetValueOrDefault("its more/args.rsp")).ToArray();

        string?[] release = ["-p:Configuration=Release\n", "-p:Configuration=Release\n"], debug = ["-p:Configuration=Debug\n", "-p:Configuration=Debug\n"];

        Assert.Equal(release, Said());

        File.WriteAllText(typed, "-p:Configuration=Debug");

        Assert.Equal(debug, Said());
    }

    /// <summary>
    /// What cannot all be told is said as that, and never as a file that holds nothing: one that is not there, though a
    /// variable chose it, one that cannot be read, one named again - in any case - which ends the build, or a name that can
    /// be no file's. What the other says is told.
    /// </summary>
    [Theory]
    [InlineData("@missing.rsp")]
    [InlineData("@%CHOSEN%.rsp")]
    [InlineData("@Directory.Build.rsp")]
    [InlineData("@once.rsp @once.rsp")]
    [InlineData("@once.rsp @ONCE.rsp")]
    [InlineData("@unreadable.rsp")]
    [InlineData("@o\0.rsp")]
    [InlineData("-p:B=2 @")]
    public void WhatCannotAllBeTold_IsSaidAsThat(string text)
    {
        _temp.WriteFile("Directory.Build.rsp", "-p:A=1\n" + text);
        _temp.WriteFile("once.rsp", "-p:B=1");
        _temp.WriteFile("unreadable.rsp", "-p:C=1");
        _temp.WriteFile("MSBuild.rsp", "-p:D=1");

        var given = MSBuildResponseFiles.Given(
            new Unreadable(_fileSystem, _temp.Combine("unreadable.rsp")),
            _temp.Combine("App.csproj"),
            _temp.Path,
            [],
            name => name == "CHOSEN" ? "pro" : null);

        Assert.Equal([("its Directory.Build.rsp", null), ("its MSBuild.rsp", "-p:D=1\n")], given.Select(pair => (pair.Key, pair.Value)).Order());
    }

    /// <summary>A variable that chooses which file is read chooses what is given, and one whose value changes what a line says does.</summary>
    [Fact]
    public void AVariable_ChoosesWhatIsGiven()
    {
        _temp.WriteFile("Directory.Build.rsp", "@%CHOSEN%.rsp");
        _temp.WriteFile("pro.rsp", "-p:Edition=pro");
        _temp.WriteFile("free.rsp", "-p:Edition=free");

        foreach (var chosen in new[] { "pro", "free" })
        {
            Assert.Equal([("its Directory.Build.rsp", $"@{chosen}.rsp\n-p:Edition={chosen}\n")], Pairs(_temp.Combine("App.csproj"), ("CHOSEN", chosen)));
        }
    }

    /// <summary>
    /// A file in a place the isolation hides is not there, whichever names it: nothing of what it says is told, and what
    /// names it cannot all be, and where it is one that MSBuild reads unasked, none is there.
    /// </summary>
    [Fact]
    public void AFileInAHiddenPlace_IsNotThere()
    {
        var secret = _temp.WriteFile(Path.Combine("secrets", "args.rsp"), "-p:Password=s3cret");

        _temp.WriteFile(Path.Combine("secrets", "more.rsp"), "-p:Password=s3cret");
        _temp.WriteFile("Directory.Build.rsp", "@secrets/more.rsp");
        _temp.WriteFile("MSBuild.rsp", $"\"@{secret}\"");
        _temp.WriteFile(Path.Combine("secrets", "MSBuild.rsp"), "-p:Password=s3cret");
        Assert.All(Given(_temp.Combine("App.csproj")).Values, given => Assert.Contains("s3cret", given, StringComparison.Ordinal));

        using var held = TestIsolation.Hiding(_temp.Combine("secrets"));

        Assert.Equal([("its Directory.Build.rsp", null), ("its MSBuild.rsp", null)], Pairs(_temp.Combine("App.csproj")));
        Assert.Equal([("its Directory.Build.rsp", null)], Pairs(_temp.Combine("secrets", "App.csproj")));
    }

    /// <summary>However many files name another in turn, each is read, and what it says is told.</summary>
    [Fact]
    public void AsManyFilesAsNameAnother_AreRead()
    {
        _temp.WriteFile("Directory.Build.rsp", "@1.rsp\n-p:Last=1");

        var given = MSBuildResponseFiles.Given(new Chain(_fileSystem, 100_000), _temp.Combine("App.csproj"), _temp.Path, [], _ => null);
        var lines = given["its Directory.Build.rsp"]!.Split('\n');

        Assert.Equal(("@1.rsp", "@2.rsp", "@100000.rsp", "-p:End=1", "-p:Last=1", ""), (lines[0], lines[1], lines[^4], lines[^3], lines[^2], lines[^1]));
        Assert.Equal(100_003, lines.Length);
    }

    /// <summary>
    /// What the response files MSBuild reads unasked give an evaluation is each switch of them that sets what it evaluates,
    /// read as MSBuild reads them, in order: a global property, however its name is spelt and whatever indicator starts it,
    /// its parameters as written - quotes and all, or without the quote opened before its name -, the file's own directory and
    /// a variable's value in place; a property of a file a line names, there and then; the toolset; whether the build is
    /// interactive; and the MSBuild.rsp beside the project after the nearest Directory.Build.rsp. A graph build is the global
    /// property MSBuild evaluates each project of one with, before them all. A comment, targets, loggers and their logs,
    /// verbosity, a restore, node reuse, the node count, what it prints: none.
    /// </summary>
    [Fact]
    public void WhatTheResponseFilesGiveAnEvaluation_IsEachSwitchThatSetsWhatItEvaluates_AsMSBuildReadsThem()
    {
        var project = _temp.WriteFile(Path.Combine("src", "app", "App.csproj"));
        var own = _temp.Path + Path.DirectorySeparatorChar;

        _temp.WriteFile(
            "Directory.Build.rsp",
            "# -p:Commented=1\n"
                + "  -p:A=1;B=\"two words\" -m:1 -bl -t:Pack /v:q --nologo -restore -fl -nr:false -tl:off \"-p:Q=a b\"\r\n"
                + "-property:Here=%MSBuildThisFileDirectory% @%MSBuildThisFileDirectory%more.rsp -P:After=1\n"
                + "-tv:Current -interactive:false /PROPERTY:Env=%CHOSEN% -getProperty:X -ds -noconlog -?");
        _temp.WriteFile("more.rsp", "-p:Nested=1");
        _temp.WriteFile(Path.Combine("src", "app", "MSBuild.rsp"), "-p:Beside=1 -graph");

        var evaluated = MSBuildResponseFiles.Evaluation(_fileSystem, project, name => name == "CHOSEN" ? "pro" : null, TestHost.System);

        Assert.Equal(
            [
                "-Property:IsGraphBuild=true", "-Property:A=1;B=\"two words\"", "-Property:Q=a b", $"-Property:Here={own}", "-Property:Nested=1",
                "-Property:After=1", "-ToolsVersion:Current", "-Interactive:false", "-Property:Env=pro", "-Property:Beside=1",
            ],
            evaluated.Carried);
        Assert.Null(evaluated.Refused);
    }

    /// <summary>
    /// The global properties the response files give an evaluation are read as MSBuild reads each property switch: several
    /// to a switch, its parameters split at each <c>,</c> and <c>;</c> outside quotes and each unquoted, a name before its
    /// first <c>=</c> and its value after it; a name told apart by no case, so the last switch of one spelt otherwise wins;
    /// each value's <c>%XX</c> the character it escapes, after the split - so an escaped separator parts nothing.
    /// </summary>
    [Fact]
    public void TheGlobalPropertiesTheResponseFilesGive_AreReadAsMSBuildReadsEachPropertySwitch()
    {
        var project = _temp.WriteFile(Path.Combine("src", "app", "App.csproj"));

        _temp.WriteFile(
            "Directory.Build.rsp",
            "-p:Configuration=Debug;outdir=out/,Name=\"a;b,c\" -p:OUTDIR=last/ -property:Escaped=x%3By=w -p:Comma=a%2Cb\n");

        var properties = MSBuildResponseFiles.Evaluation(_fileSystem, project, _ => null, TestHost.System).Properties();

        Assert.Equal(5, properties.Count);
        Assert.Equal("Debug", properties["configuration"]);
        Assert.Equal("last/", properties["OutDir"]);
        Assert.Equal("a;b,c", properties["NAME"]);
        Assert.Equal("x;y=w", properties["Escaped"]);
        Assert.Equal("a,b", properties["Comma"]);
    }

    /// <summary>
    /// A response file's own directory is put for <c>%MSBuildThisFileDirectory%</c> as MSBuild puts it - by a regular
    /// expression whose replacement it is - so that a <c>$</c> in its name says what it says in .NET's replacements: one
    /// <c>$</c> of two, what was found, what is before it in the line and after it, the whole line, and any other as it is,
    /// a number naming no group among them. One before a number too great to be one fails the file, which MSBuild refuses,
    /// its build stopped before it begins, and the walk cannot tell.
    /// </summary>
    [Theory]
    [InlineData("a$$b", "a$b")]
    [InlineData("a$0b", "a%MSBuildThisFileDirectory%b")]
    [InlineData("a${0}b", "a%MSBuildThisFileDirectory%b")]
    [InlineData("a$00b", "a%MSBuildThisFileDirectory%b")]
    [InlineData("a$&b", "a%MSBuildThisFileDirectory%b")]
    [InlineData("a$+b", "a%MSBuildThisFileDirectory%b")]
    [InlineData("a$`b", "a-p:Here=b")]
    [InlineData("a$'b", "azb")]
    [InlineData("a$_b", "a-p:Here=%MSBuildThisFileDirectory%zb")]
    [InlineData("a$1b", "a$1b")]
    [InlineData("a$01b", "a$01b")]
    [InlineData("a${x}b", "a${x}b")]
    [InlineData("a$", "a$")]
    [InlineData("a$2147483647b", "a$2147483647b")]
    [InlineData("a$2147483648b", null)]
    [InlineData("a${99999999999}b", null)]
    public void AResponseFilesOwnDirectory_IsPutAsTheBuildToolPutsIt_EachDollarInItsNameSayingWhatItSaysThere(string folder, string? put)
    {
        var project = _temp.WriteFile(Path.Combine(folder, "App.csproj"));
        var own = _temp.Path + Path.DirectorySeparatorChar;

        _temp.WriteFile(Path.Combine(folder, "Directory.Build.rsp"), "-p:Here=%MSBuildThisFileDirectory%z");

        var evaluated = MSBuildResponseFiles.Evaluation(_fileSystem, project, _ => null, TestHost.System);
        var said = MSBuildResponseFiles.Given(_fileSystem, project, _temp.Path, [], _ => null)["its Directory.Build.rsp"];

        if (put is null)
        {
            Assert.Empty(evaluated.Carried);
            Assert.Equal(
                "its response file 'Directory.Build.rsp' is in a folder whose name the build tool cannot put for %MSBuildThisFileDirectory%, a '$' in it coming before a number too great to be one",
                evaluated.Refused);
            Assert.Null(said);
        }
        else
        {
            Assert.Equal([$"-Property:Here={own}{put}{Path.DirectorySeparatorChar}z"], evaluated.Carried);
            Assert.Null(evaluated.Refused);
            Assert.Equal($"-p:Here={own}{put}{Path.DirectorySeparatorChar}z\n", said);
        }
    }

    /// <summary>
    /// A folder whose name the build tool cannot put for <c>%MSBuildThisFileDirectory%</c> fails only a response file in it
    /// of a line MSBuild reads that is not a comment, whether or not the line names the folder: as it reads the replacement
    /// for each such line, before it looks in it. One that holds nothing, or only comments, it reads; one empty line it fails.
    /// </summary>
    [Fact]
    public void AFolderWhoseNameTheBuildToolCannotPut_FailsOnlyAFileOfALineItReads()
    {
        const string Folder = "a$99999999999b";
        var project = _temp.WriteFile(Path.Combine(Folder, "App.csproj"));

        _temp.WriteFile(Path.Combine(Folder, "Directory.Build.rsp"), "# -p:A=1\n  # -p:B=1\n");
        var beside = _temp.WriteFile(Path.Combine(Folder, "MSBuild.rsp"), string.Empty);

        var kept = MSBuildResponseFiles.Evaluation(_fileSystem, project, _ => null, TestHost.System);

        Assert.Empty(kept.Carried);
        Assert.Null(kept.Refused);

        File.WriteAllText(beside, "\n");

        Assert.Equal(
            "its response file 'MSBuild.rsp' is in a folder whose name the build tool cannot put for %MSBuildThisFileDirectory%, a '$' in it coming before a number too great to be one",
            MSBuildResponseFiles.Evaluation(_fileSystem, project, _ => null, TestHost.System).Refused);
    }

    /// <summary>
    /// What the response files give a restore is what they give an evaluation but a graph build - MSBuild restores no graph
    /// build as one - with each of a restore's own properties, however its name is spelt, in order; a run that evaluates a
    /// project as its restore does is given, where one of those is given, them as global properties in place of every global
    /// property the files give, as MSBuild restores by them alone, and else what a restore is given.
    /// </summary>
    [Theory]
    [InlineData(
        "-p:A=1 -graph -tv:Current -rp:R=1;S=2 /RestoreProperty:T=3 -p:B=2 --RESTOREPROPERTY:U=4 -interactive",
        new[] { "-Property:A=1", "-ToolsVersion:Current", "-RestoreProperty:R=1;S=2", "-RestoreProperty:T=3", "-Property:B=2", "-RestoreProperty:U=4", "-Interactive" },
        new[] { "-ToolsVersion:Current", "-Property:R=1;S=2", "-Property:T=3", "-Property:U=4", "-Interactive" })]
    [InlineData("-p:A=1 -graph -tv:Current", new[] { "-Property:A=1", "-ToolsVersion:Current" }, new[] { "-Property:A=1", "-ToolsVersion:Current" })]
    public void WhatTheResponseFilesGiveARestore_IsWhatTheyGiveAnEvaluation_ButAGraphBuild_AndARestoresOwnProperties(string text, string[] restored, string[] restoring)
    {
        _temp.WriteFile("Directory.Build.rsp", text);

        var evaluated = MSBuildResponseFiles.Evaluation(_fileSystem, _temp.Combine("App.csproj"), _ => null, TestHost.System);

        Assert.Equal(restored, evaluated.Restored);
        Assert.Equal(restoring, evaluated.Restoring);
        Assert.Equal(["-Property:IsGraphBuild=true", .. restored.Where(given => !given.StartsWith("-RestoreProperty:", StringComparison.Ordinal))], evaluated.Carried);
        Assert.Null(evaluated.Refused);
    }

    /// <summary>
    /// A restore the graph runs takes what the files give it and the graph's own property alike whichever MSBuild restores
    /// by - its global properties, or a restore's own alone once any is given, by a file or by <c>dotnet</c> ahead of every
    /// other argument - the graph's value winning over the files' either way.
    /// </summary>
    [Theory]
    [InlineData("-p:A=1 -p:RestoreSources=elsewhere", false)]
    [InlineData("-p:A=1 -p:RestoreSources=elsewhere", true)]
    [InlineData("-rp:A=1 -p:B=2 -rp:RestoreSources=elsewhere", false)]
    [InlineData("-rp:A=1 -p:B=2 -rp:RestoreSources=elsewhere", true)]
    public void ARestoreTheGraphRuns_TakesWhatTheFilesGiveAndTheGraphsProperty_WhicheverMSBuildRestoresBy(string text, bool dotnetGivesOne)
    {
        _temp.WriteFile("Directory.Build.rsp", text);
        var evaluated = MSBuildResponseFiles.Evaluation(_fileSystem, _temp.Combine("App.csproj"), _ => null, TestHost.System);

        var restoredBy = RestoredBy([.. dotnetGivesOne ? ["-RestoreProperty:_Dotnet=1"] : Array.Empty<string>(), .. evaluated.Restore("RestoreSources", "offline")]);

        Assert.Equal(("1", "offline"), (restoredBy.GetValueOrDefault("A"), restoredBy.GetValueOrDefault("RestoreSources")));
    }

    /// <summary>
    /// The properties MSBuild evaluates a restore by, given <paramref name="arguments"/>: a restore's own where any is given,
    /// else the global ones (its <c>XMake.Execute</c>), the last of a name winning.
    /// </summary>
    private static Dictionary<string, string> RestoredBy(IReadOnlyList<string> arguments)
    {
        var kind = arguments.Any(argument => argument.StartsWith("-RestoreProperty:", StringComparison.Ordinal)) ? "-RestoreProperty:" : "-Property:";
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var pair in arguments.Where(argument => argument.StartsWith(kind, StringComparison.Ordinal)).SelectMany(argument => argument[kind.Length..].Split(';')))
        {
            if (pair.Split('=', 2) is [var name, var value])
            {
                values[name] = Uri.UnescapeDataString(value);
            }
        }

        return values;
    }

    /// <summary>
    /// A property a run of the graph gives of its own is spelt as a response file's is carried, which <c>dotnet</c> passes
    /// MSBuild as written and where it stands, after what the files give - a restore's own as one - its value written so
    /// MSBuild reads it back as it is: each character it reads as more than itself in a switch's parameters escaped, the
    /// separators of its values and its quotes among them.
    /// </summary>
    [Theory]
    [InlineData("C:\\a b\\nuget.config", false, "-Property:Name=C:\\a%20b\\nuget.config")]
    [InlineData("/x/one,two;three\"q\"/$(P)@%'*?", false, "-Property:Name=/x/one%2Ctwo%3Bthree%22q%22/%24%28P%29%40%25%27%2A%3F")]
    [InlineData("net10.0", true, "-RestoreProperty:Name=net10.0")]
    public void APropertyARunGivesOfItsOwn_IsSpeltAsACarriedOne_ItsValueReadBackAsItIs(string value, bool restore, string set)
        => Assert.Equal(set, MSBuildResponseFiles.Set("Name", value, restore));

    /// <summary>
    /// What MSBuild refuses in the response files it reads unasked is said, the first of it, naming it - and what else they
    /// give is carried still: a switch it does not know, one MSBuild on .NET leaves out among them; <c>-noautoresponse</c>;
    /// an argument it takes for a project, where its command line names one; an <c>@</c> naming no file; a file that is
    /// not there, one named again - in another case too, whatever the file system - and one that cannot be read, saying
    /// what the read said; and a graph build of a kind it does not know.
    /// </summary>
    [Theory]
    [InlineData("-frobnicate", "its response file 'Directory.Build.rsp' gives '-frobnicate', a switch the build tool does not know")]
    [InlineData("/validate", "its response file 'Directory.Build.rsp' gives '/validate', a switch the build tool does not know")]
    [InlineData("-noautorsp", "its response file 'Directory.Build.rsp' gives '-noautorsp', which the build tool refuses in a response file it reads unasked")]
    [InlineData("Other.csproj", "its response file 'Directory.Build.rsp' gives 'Other.csproj', which the build tool takes for a project, where its command line names one")]
    [InlineData("@", "its response file 'Directory.Build.rsp' gives '@', which names no response file")]
    [InlineData("@missing.rsp", "its response file 'Directory.Build.rsp' names 'missing.rsp', a response file that is not there")]
    [InlineData("@again.rsp", "its response file 'again.rsp' names 'again.rsp', a response file the build tool read already")]
    [InlineData("@twice.rsp", "its response file 'twice.rsp' names 'TWICE.rsp', a response file the build tool read already")]
    [InlineData("@unreadable.rsp", "its response file 'unreadable.rsp' cannot be read: denied")]
    [InlineData("@first.rsp @second.rsp", "its response file 'Directory.Build.rsp' names 'second.rsp', a response file the build tool read already")]
    [InlineData("-graph:sometimes", "its response file 'Directory.Build.rsp' gives '-graph:sometimes', a graph build of a kind the build tool does not know")]
    public void WhatMSBuildRefusesInThem_IsSaid_AndTheRestCarriedStill(string text, string refused)
    {
        _temp.WriteFile("Directory.Build.rsp", $"-p:Kept=1 {text} -p:Last=1");
        _temp.WriteFile("again.rsp", "@again.rsp");
        _temp.WriteFile("unreadable.rsp", "-p:C=1");

        // A file another names is read there, at the argument naming it, before the rest of the line naming that one.
        _temp.WriteFile("first.rsp", "@second.rsp");
        _temp.WriteFile("second.rsp", "-v:m");

        // One file where the file system folds case, two with the same text where it does not: named again either way.
        _temp.WriteFile("twice.rsp", "@TWICE.rsp");
        _temp.WriteFile("TWICE.rsp", "@TWICE.rsp");

        var evaluated = MSBuildResponseFiles.Evaluation(new Unreadable(_fileSystem, _temp.Combine("unreadable.rsp")), _temp.Combine("App.csproj"), _ => null, TestHost.System);

        Assert.Equal(["-Property:Kept=1", "-Property:Last=1"], evaluated.Carried);
        Assert.Equal(refused, evaluated.Refused);
    }

    /// <summary>
    /// A switch's parameters are carried as MSBuild takes them (its <c>ExtractSwitchParameters</c>): as written where no
    /// quote is opened before its name or the one opened closes there; where one opened before its name runs on, without
    /// their quotes where at most that one more closes, at the end; and otherwise as written, that quote opened again before
    /// them.
    /// </summary>
    [Theory]
    [InlineData("-p:A=1", "-Property:A=1")]
    [InlineData("\"-p\":A=\"b c\"", "-Property:A=\"b c\"")]
    [InlineData("\"-p:A=b c\"", "-Property:A=b c")]
    [InlineData("\"-p:A=x\"y\"z\"", "-Property:\"A=x\"y\"z\"")]
    [InlineData("\"-p:A=\"x", "-Property:\"A=\"x")]
    public void ASwitchsParameters_AreCarriedAsMSBuildTakesThem(string text, string carried)
    {
        _temp.WriteFile("Directory.Build.rsp", text);

        var evaluated = MSBuildResponseFiles.Evaluation(_fileSystem, _temp.Combine("App.csproj"), _ => null, TestHost.System);

        Assert.Equal([carried], evaluated.Carried);
        Assert.Null(evaluated.Refused);
    }

    /// <summary>
    /// Where the platform seam says the build tool runs off Windows, an argument a switch's indicator starts that MSBuild takes
    /// for a path (its <c>FileUtilities.LooksLikeUnixFilePath</c>) - what runs to its second <c>/</c> a folder where the build
    /// starts, or a rooted one - is a project, where its command line names one: refused, what else the file gives carried
    /// still. Where the seam says Windows, MSBuild takes it for a switch, whatever runs the test, one it does not know. Red
    /// where the machine's own system is asked in the seam's place.
    /// </summary>
    /// <param name="system">The system the seam says the build tool runs on.</param>
    /// <param name="rooted">Whether the argument is a rooted path rather than one starting with a folder where the build starts.</param>
    [Theory]
    [InlineData(PlatformId.Linux, false)]
    [InlineData(PlatformId.Linux, true)]
    [InlineData(PlatformId.MacOs, false)]
    [InlineData(PlatformId.Windows, false)]
    [InlineData(PlatformId.Windows, true)]
    public void AnArgumentMSBuildTakesForAPath_IsAProject_Refused_OnlyWhereTheSeamSaysOffWindows(PlatformId system, bool rooted)
    {
        Assert.SkipWhen(rooted && OperatingSystem.IsWindows(), "A rooted path starts with no '/' on Windows, the indicator of a switch.");

        _temp.WriteFile(Path.Combine("-folder", "x.props"), string.Empty);
        var argument = rooted ? _temp.Combine("x.props") : "-folder/x";
        _temp.WriteFile("Directory.Build.rsp", $"-p:Kept=1 {argument} -p:Last=1");

        var evaluated = MSBuildResponseFiles.Evaluation(_fileSystem, _temp.Combine("App.csproj"), _ => null, system);

        Assert.Equal(["-Property:Kept=1", "-Property:Last=1"], evaluated.Carried);
        Assert.Equal(
            system == PlatformId.Windows
                ? $"its response file 'Directory.Build.rsp' gives '{argument}', a switch the build tool does not know"
                : $"its response file 'Directory.Build.rsp' gives '{argument}', which the build tool takes for a project, where its command line names one",
            evaluated.Refused);
    }

    /// <summary>
    /// Whether the response files make the build a graph build is read as MSBuild reads the parameters of every
    /// <c>-graph</c> together (its <c>ProcessGraphBuildSwitch</c>): none, or each a <c>NoBuild</c>, is one; a single
    /// <c>true</c> or <c>false</c> says; any other - a <c>true</c> among others too - is refused, naming the switch it is in.
    /// A graph build is carried as the property MSBuild evaluates each project of one with, first.
    /// </summary>
    [Theory]
    [InlineData("-graph", true, null)]
    [InlineData("-graph:true", true, null)]
    [InlineData("-graph:false", false, null)]
    [InlineData("-graph:False -graph", false, null)]
    [InlineData("-graph:NoBuild", true, null)]
    [InlineData("-graph:nobuild -graph:NoBuild,", true, null)]
    [InlineData("-graph:true -graph:false", false, "its response file 'Directory.Build.rsp' gives '-graph:true', a graph build of a kind the build tool does not know")]
    [InlineData("-graph:true;NoBuild", false, "its response file 'Directory.Build.rsp' gives '-graph:true;NoBuild', a graph build of a kind the build tool does not know")]
    public void AGraphBuild_IsReadAsMSBuildReadsEveryGraphSwitchTogether(string text, bool graph, string? refused)
    {
        _temp.WriteFile("Directory.Build.rsp", $"-p:Kept=1 {text}");

        var evaluated = MSBuildResponseFiles.Evaluation(_fileSystem, _temp.Combine("App.csproj"), _ => null, TestHost.System);
        string[] carried = graph ? ["-Property:IsGraphBuild=true", "-Property:Kept=1"] : ["-Property:Kept=1"];

        Assert.Equal(carried, evaluated.Carried);
        Assert.Equal(refused, evaluated.Refused);
    }

    /// <summary>
    /// A response file another names is looked for from where the build starts - the project's folder, where every run of
    /// the graph's starts - as MSBuild looks for it, never from the folder of the file naming it: there only, it is not
    /// there, a refusal; beside the project, what it gives is given.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFileAResponseFileNames_IsLookedForFromTheProjectsFolder_NotFromItsOwn(bool besideTheProject)
    {
        _temp.WriteFile("Directory.Build.rsp", "-p:Kept=1 @more.rsp");
        _temp.WriteFile(besideTheProject ? Path.Combine("src", "app", "more.rsp") : "more.rsp", "-p:More=1");

        var evaluated = MSBuildResponseFiles.Evaluation(_fileSystem, _temp.Combine("src", "app", "App.csproj"), _ => null, TestHost.System);
        string[] carried = besideTheProject ? ["-Property:Kept=1", "-Property:More=1"] : ["-Property:Kept=1"];

        Assert.Equal(carried, evaluated.Carried);
        Assert.Equal(besideTheProject ? null : "its response file 'Directory.Build.rsp' names 'more.rsp', a response file that is not there", evaluated.Refused);
    }

    /// <summary>
    /// What the response files give an evaluation is read in work linear in what they hold, however many files each name
    /// the next: each argument looked at once.
    /// </summary>
    [Fact]
    public void WhatTheResponseFilesGiveAnEvaluation_IsReadInWorkLinearInWhatTheyHold()
    {
        _temp.WriteFile("Directory.Build.rsp", "@1.rsp");
        IReadOnlyList<string> carried = [];

        LinearWork.Holds(
            size => () => carried = MSBuildResponseFiles.Evaluation(new Numbered(_fileSystem, size), _temp.Combine("App.csproj"), _ => null, TestHost.System).Carried,
            100,
            "reading what response files give an evaluation");

        Assert.Equal([.. Enumerable.Range(1, 299).Select(at => $"-Property:N{at}=1"), "-Property:End=1"], carried);
    }

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    private IReadOnlyDictionary<string, string?> Given(string built, string[]? arguments = null, params (string Name, string Value)[] variables)
        => MSBuildResponseFiles.Given(
            _fileSystem,
            built,
            _temp.Path,
            arguments ?? [],
            name => variables.Where(variable => string.Equals(variable.Name, name, StringComparison.OrdinalIgnoreCase)).Select(variable => variable.Value).FirstOrDefault());

    private IEnumerable<(string, string?)> Pairs(string built, params (string Name, string Value)[] variables) => Pairs(built, [], variables);

    private IEnumerable<(string, string?)> Pairs(string built, string[] arguments, params (string Name, string Value)[] variables)
        => Given(built, arguments, variables).Select(pair => (pair.Key, pair.Value)).Order();

    /// <summary>
    /// The real file system, with one response file for each number up to <paramref name="last"/>, there - MSBuild asks
    /// whether one is before it reads it: each names the next, and the last none.
    /// </summary>
    private sealed class Chain(IFileSystem inner, int last) : PassThroughFileSystem(inner)
    {
        public override bool FileExists(string path) => At(path) is not null || base.FileExists(path);

        public override Stream OpenRead(string path)
            => At(path) is { } at ? new MemoryStream(Encoding.UTF8.GetBytes(at < last ? $"@{at + 1}.rsp" : "-p:End=1")) : base.OpenRead(path);

        private int? At(string path)
            => int.TryParse(Path.GetFileNameWithoutExtension(path), CultureInfo.InvariantCulture, out var at) && at >= 1 && at <= last ? at : null;
    }

    /// <summary>
    /// The real file system, with one response file for each number up to <paramref name="last"/>, there: each gives a
    /// property, a switch that is not carried and names the next, and the last a property alone.
    /// </summary>
    private sealed class Numbered(IFileSystem inner, int last) : PassThroughFileSystem(inner)
    {
        public override bool FileExists(string path) => At(path) is not null || base.FileExists(path);

        public override Stream OpenRead(string path)
            => At(path) is { } at ? new MemoryStream(Encoding.UTF8.GetBytes(at < last ? $"-p:N{at}=1 -v:q @{at + 1}.rsp" : "-p:End=1")) : base.OpenRead(path);

        private int? At(string path)
            => int.TryParse(Path.GetFileNameWithoutExtension(path), CultureInfo.InvariantCulture, out var at) && at >= 1 && at <= last ? at : null;
    }

    /// <summary>The real file system, except that one file cannot be read.</summary>
    private sealed class Unreadable(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => Path.GetFullPath(path) == file ? throw new UnauthorizedAccessException("denied") : base.OpenRead(path);
    }
}
