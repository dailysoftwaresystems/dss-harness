using DssHarness.Core.Build;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>What a ninja manifest says of the files it is read from.</summary>
public sealed class NinjaManifestTests
{
    /// <summary>
    /// A file that a manifest reads by a name that can be no file's is said to be passed over, as one that is not there is,
    /// and the rest of the manifest is read.
    /// </summary>
    [Theory]
    [InlineData("include")]
    [InlineData("subninja")]
    public void AFileOfANameThatCanBeNone_IsPassedOver(string keyword)
    {
        using var temp = new TempDirectory();

        temp.WriteFile("build.ninja", $"{keyword} a\0b.ninja\n{keyword} none.ninja\nrule cc\n  command = cc\nbuild a.o: cc a.c\n");

        var manifest = NinjaManifest.Read(new HarnessFactory().FileSystem, temp.Path, new HostPlatform().Current);

        Assert.Equal([("a\0b.ninja", "can be no file"), ("none.ninja", "is not there")], manifest.PassedOver);
        Assert.Equal(["a.o"], manifest.Outputs);
    }

    /// <summary>
    /// A file a manifest reads by a name the system takes no file by, one too long, is not there, and is no file that could not
    /// be read: nothing of it is said unread. Red where the look's refusal of the name is read as a look that failed.
    /// </summary>
    [Fact]
    public void AFileOfANameTheSystemRefuses_IsNotThere_AndNeverUnread()
    {
        using var temp = new TempDirectory();
        var files = new LookRaising(new HarnessFactory().FileSystem, temp.Combine("long.ninja"), new PathTooLongException("the name is longer than this system holds."));

        temp.WriteFile("build.ninja", "include long.ninja\nrule cc\n  command = cc\nbuild a.o: cc a.c\n");

        var manifest = NinjaManifest.Read(files, temp.Path, new HostPlatform().Current);

        Assert.Equal([("long.ninja", "is not there")], manifest.PassedOver);
        Assert.Empty(manifest.Unread);
        Assert.Equal(["a.o"], manifest.Outputs);
    }

    /// <summary>
    /// A rule's bindings that name one another are evaluated on a stack of their own, each read once however many ways lead to
    /// it: a command through 10, 1,000 and 100,000 of them, each naming the next, is written whole, in work linear in them -
    /// and so is one whose every binding names the next twice, held first at 4, 8 and 12, where work that doubles with each
    /// shows. Red where a binding named again is read again (NinjaManifest.Edge).
    /// </summary>
    /// <param name="again">Whether each binding names the next one twice and holds nothing else, or names it once, after a letter.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABindingNamedThroughOthers_IsReadOnce_HoweverLongTheChain(bool again)
    {
        using var temp = new TempDirectory();

        Action Read(int size)
        {
            var bindings = string.Concat(Enumerable.Range(1, size).Select(at => again
                ? $"  {DeepFlow.Name("b", at)} = ${DeepFlow.Name("b", at + 1)}${DeepFlow.Name("b", at + 1)}\n"
                : $"  {DeepFlow.Name("b", at)} = x${DeepFlow.Name("b", at + 1)}\n"));

            temp.WriteFile("build.ninja", $"rule cc\n  command = cc ${DeepFlow.Name("b", 1)}.\n{bindings}build a.o: cc a.c\n");

            return () => Assert.Equal(
                again ? "cc ." : $"cc {new string('x', size)}.",
                NinjaManifest.Read(new HarnessFactory().FileSystem, temp.Path, new HostPlatform().Current).EdgeFor("a.o")?.Command);
        }

        LinearWork.Holds(Read, 4, "a few bindings that name one another");
        LinearWork.HoldsAtAnySize(Read, "a rule's bindings that name one another");
    }

    /// <summary>
    /// What a rule's binding wrote is written again wherever it is named again, its place in the command no matter; and
    /// bindings that name one another in a ring, which ninja refuses, are read to an end, one still open giving nothing.
    /// </summary>
    [Fact]
    public void ABindingNamedAgain_IsWrittenAgain_AndARingEnds()
    {
        using var temp = new TempDirectory();

        temp.WriteFile(
            "build.ninja",
            "rule cc\n  command = ${two}-${one}-${two}$$$in\n  one = 1$file\n  two = <$one$one>\nrule ring\n  command = [$a]\n  a = 1$b\n  b = 2$a\n"
            + "file = f\nbuild a.o: cc a.c\nbuild b.o: ring b.c\n");

        var manifest = NinjaManifest.Read(new HarnessFactory().FileSystem, temp.Path, new HostPlatform().Current);

        Assert.Equal("<1f1f>-1f-<1f1f>$a.c", manifest.EdgeFor("a.o")?.Command);
        Assert.Equal("[12]", manifest.EdgeFor("b.o")?.Command);
    }

    /// <summary>
    /// A path with a space stands as one word wherever a command takes the line's inputs, on one line or a line each, quoted as
    /// ninja quotes it on the system the reader says it runs the build on, whatever system reads it: red where
    /// <c>$in_newline</c> gives its paths as they are, two words of one file, where a build off Windows is read with Windows'
    /// quotes, or where the reading asks the system it runs on in place of the one it is given.
    /// </summary>
    /// <param name="system">The system ninja runs the build on, as the platform seam says it.</param>
    [Theory]
    [InlineData(PlatformId.Windows)]
    [InlineData(PlatformId.Linux)]
    [InlineData(PlatformId.MacOs)]
    public void AnInputWithASpace_IsOneWord_OnOneLineAndOnALineEach(PlatformId system)
    {
        using var temp = new TempDirectory();

        temp.WriteFile(
            "build.ninja",
            "rule ar\n  command = ar $out @$out.rsp $in\n  rspfile_content = $in_newline\nbuild all.a: ar one$ file.o two.o | not.o\n");

        Assert.Equal(
            system == PlatformId.Windows ? "ar all.a @all.a.rsp \"one file.o\" two.o \"one file.o\"\ntwo.o" : "ar all.a @all.a.rsp 'one file.o' two.o 'one file.o'\ntwo.o",
            NinjaManifest.Read(new HarnessFactory().FileSystem, temp.Path, system).EdgeFor("all.a")?.Command);
    }

    /// <summary>
    /// A command is read as this machine's own ninja writes it: <c>ninja -t commands</c>, run on a manifest whose inputs hold a
    /// space, a double quote, a single quote and a backslash before a double quote, prints the very command the reading for
    /// this machine's system gives. Red where the reading quotes a path otherwise than ninja does on the system it runs on.
    /// </summary>
    [Fact]
    public async Task ACommand_IsTheOneThisMachinesNinjaPrints()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real ninja", "ninja");

        using var temp = new TempDirectory();

        temp.WriteFile(
            "build.ninja",
            "rule cc\n  command = cc -c $in -o $out\nbuild all.o: cc one$ file.c say\"it.c it's.c back\\\"slash.c plain.c\n");

        var printed = await harness.ProcessRunner.RunAsync(
            new() { FileName = "ninja", Arguments = ["-t", "commands", "all.o"], WorkingDirectory = temp.Path },
            TestContext.Current.CancellationToken);

        Assert.Equal(0, printed.ExitCode);
        Assert.Equal(
            printed.StandardOutput.TrimEnd('\r', '\n'),
            NinjaManifest.Read(harness.FileSystem, temp.Path, harness.Platform.Current).EdgeFor("all.o")?.Command);
    }

    /// <summary>
    /// A path is put in a command as ninja 1.13.1 puts it (its <c>GetWin32EscapedString</c> and <c>GetShellEscapedString</c>): on
    /// Windows quoted only for a space or a double quote, a double quote in it said after a backslash and the backslashes before
    /// it and at its end doubled; off Windows as it is only where each character is a letter, a digit or one of <c>_+-./</c>,
    /// else in single quotes, each single quote in it said as <c>'\''</c>. Red where either system is quoted the other's way, a
    /// tab is quoted on Windows, or a backslash before a quote is left single.
    /// </summary>
    [Fact]
    public void APath_IsQuotedAsNinjaQuotesIt_OnEachSystem()
    {
        Assert.Equal(
            ["a/b.o", "a\tb.o", "\"a b.o\"", "\"a\\\"b\"", "\"a\\\\\\\"b \\\\\"", "it's", "\"x\\y z\"", ""],
            new[] { "a/b.o", "a\tb.o", "a b.o", "a\"b", "a\\\"b \\", "it's", "x\\y z", "" }.Select(path => NinjaManifest.Quoted(path, windows: true)));
        Assert.Equal(
            ["a/b_+-.o", "'a\tb.o'", "'a b.o'", "'a\"b'", "'it'\\''s'", "'x\\y'", "'C:/x'", ""],
            new[] { "a/b_+-.o", "a\tb.o", "a b.o", "a\"b", "it's", "x\\y", "C:/x", "" }.Select(path => NinjaManifest.Quoted(path, windows: false)));
    }

    /// <summary>
    /// A name its rule and its file both bind is the file's for a build line with no bindings of its own, and the rule's for
    /// one with any, as ninja 1.13.1 reads them; a file around a subninja binds it only where the rule does not. Red where the
    /// rule is asked before the file for every line (NinjaManifest.Edge).
    /// </summary>
    [Fact]
    public void ANameTheRuleAndTheFileBind_IsTheFiles_ForALineWithNoBindingsOfItsOwn()
    {
        using var temp = new TempDirectory();

        temp.WriteFile(
            "build.ninja",
            "rule cc\n  command = cc $how\n  how = rule\nbuild a.o: cc a.c\nbuild b.o: cc b.c\n  other = line\nhow = file\nsubninja sub.ninja\n");
        temp.WriteFile("sub.ninja", "build c.o: cc c.c\n");

        var manifest = NinjaManifest.Read(new HarnessFactory().FileSystem, temp.Path, new HostPlatform().Current);

        Assert.Equal(
            ["cc file", "cc rule", "cc rule"],
            new[] { "a.o", "b.o", "c.o" }.Select(output => manifest.EdgeFor(output)?.Command));
    }
}
