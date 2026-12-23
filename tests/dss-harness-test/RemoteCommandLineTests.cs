using DssHarness.Core.Hosts;

namespace DssHarness.Tests;

/// <summary>
/// The line an ssh server hands its shell is never quoted, so what it may hold is the whole defence:
/// a word any of sh, cmd or PowerShell would reinterpret must be refused before it is sent.
/// </summary>
public sealed class RemoteCommandLineTests
{
    [Fact]
    public void Join_PassesWords_EveryShellReadsLiterally()
    {
        Assert.Equal(
            "dotnet tool update --global DssHarness --version 1.2.3-beta+abc.1",
            RemoteCommandLine.Join(["dotnet", "tool", "update", "--global", "DssHarness", "--version", "1.2.3-beta+abc.1"], RemoteShell.Standard));

        Assert.Equal(
            ".dotnet/tools/dssharness host-agent",
            RemoteCommandLine.Join([".dotnet/tools/dssharness", "host-agent"], RemoteShell.Standard));

        Assert.Equal("ps -A -o comm=", RemoteCommandLine.Join(["ps", "-A", "-o", "comm="], RemoteShell.Standard));
    }

    [Theory]
    [InlineData("with space")]
    [InlineData("quote\"inside")]
    [InlineData("it's")]
    [InlineData("$HOME")]
    [InlineData("%PATH%")]
    [InlineData("a;b")]
    [InlineData("a&b")]
    [InlineData("a|b")]
    [InlineData("`id`")]
    [InlineData("a\\b")]
    [InlineData("~/repo")]
    [InlineData("@arguments")]
    [InlineData("a,b")]
    [InlineData("a*")]
    [InlineData("=ls")]
    [InlineData("")]
    public void Join_RefusesAWord_AShellCouldReinterpret(string word)
    {
        foreach (var shell in new[] { RemoteShell.Standard, RemoteShell.Cmd, RemoteShell.PowerShell }.Where(shell => word != "a\\b" || !RemoteCommandLine.IsWindows(shell)))
        {
            Assert.Throws<ArgumentException>(() => RemoteCommandLine.Join(["DssHarness", word], shell));
        }
    }

    /// <summary>
    /// The first word is the program: one a POSIX shell reads as setting a variable for the command after it - NAME=value -
    /// is refused, and so, for cmd, which ends a program's name at an '=', is any holding one. The same words after the
    /// program travel, and a path whose '=' follows a '/' is no POSIX shell's assignment.
    /// </summary>
    [Fact]
    public void Join_RefusesAFirstWord_TheShellWouldNotReadAsTheProgram()
    {
        foreach (var shell in new[] { RemoteShell.Standard, RemoteShell.Cmd, RemoteShell.PowerShell })
        {
            var refused = Assert.Throws<ArgumentException>(() => RemoteCommandLine.Join(["PATH=/tmp", "dotnet"], shell));

            Assert.StartsWith(
                "'PATH=/tmp' cannot be the program of a line sent to a remote shell: "
                + (shell == RemoteShell.Cmd
                    ? "cmd ends a program's name at an '=' in it."
                    : "a POSIX shell reads it as NAME=value, setting a variable for the command after it."),
                refused.Message,
                StringComparison.Ordinal);
            Assert.Throws<ArgumentException>(() => RemoteCommandLine.Join(["A1=", "dotnet"], shell));
            Assert.Equal("dotnet PATH=/tmp", RemoteCommandLine.Join(["dotnet", "PATH=/tmp"], shell));
            Assert.False(RemoteCommandLine.IsProgram("PATH=/tmp", shell));
            Assert.True(RemoteCommandLine.IsLiteral("PATH=/tmp", shell));
        }

        Assert.Equal("/opt/a=b/bin/cmake --version", RemoteCommandLine.Join(["/opt/a=b/bin/cmake", "--version"], RemoteShell.Standard));
        Assert.Equal("1A=b x", RemoteCommandLine.Join(["1A=b", "x"], RemoteShell.Standard));
        Assert.Throws<ArgumentException>(() => RemoteCommandLine.Join([@"C:\a=b\cmake.exe", "--version"], RemoteShell.Cmd));
        Assert.Equal(
            "it holds a character other than letters, digits and any of '._-/=:+', which alone a command line sent there carries as they are",
            RemoteCommandLine.WhyNoProgram("/opt/my tools/ninja", RemoteShell.Standard));
        Assert.Equal(
            @"it holds a character other than letters, digits and any of '._-/=:+\', which alone a command line sent there carries as they are",
            RemoteCommandLine.WhyNoProgram("C:\\x\"y\\cmake.exe", RemoteShell.PowerShell));
        Assert.Equal("zsh reads a word that starts with '=' as the path of the program named after it", RemoteCommandLine.WhyNoProgram("=cmake", RemoteShell.Standard));
        Assert.Equal("it is empty", RemoteCommandLine.WhyNoProgram(string.Empty, RemoteShell.Cmd));
        Assert.False(RemoteCommandLine.IsProgram("/opt/my tools/ninja", RemoteShell.Standard));
        Assert.True(RemoteCommandLine.IsProgram(@"C:\tools\cmake.exe", RemoteShell.Cmd));
        Assert.Equal(@"C:\a=b\cmake.exe --version", RemoteCommandLine.Join([@"C:\a=b\cmake.exe", "--version"], RemoteShell.PowerShell));
    }

    /// <summary>
    /// What a refusal names as carried is exactly what the check lets by, read from the one list: each printable ASCII
    /// character is literal - alone inside a word - where Characters names it or it is a letter or a digit, and refused
    /// where it does not, for every shell; and a word's refusal is the program's first reason. Red where the named
    /// characters and the set the check uses are kept apart (RemoteCommandLine.Characters, WhyNotLiteral).
    /// </summary>
    [Fact]
    public void WhatARefusalNamesAsCarried_IsExactlyWhatTheCheckLetsBy()
    {
        foreach (var shell in new[] { RemoteShell.Standard, RemoteShell.Cmd, RemoteShell.PowerShell })
        {
            const string Before = "letters, digits and any of '";
            var punctuation = RemoteCommandLine.Characters(shell)[Before.Length..^1];

            Assert.Equal(RemoteCommandLine.IsWindows(shell) ? "._-/=:+\\" : "._-/=:+", punctuation);
            Assert.Equal(
                $"{Before}{punctuation.Replace("=", string.Empty, StringComparison.Ordinal)}'",
                RemoteCommandLine.Characters(shell, program: true));

            for (var character = ' '; character <= '~'; character++)
            {
                Assert.Equal(
                    (character, char.IsAsciiLetterOrDigit(character) || punctuation.Contains(character, StringComparison.Ordinal)),
                    (character, RemoteCommandLine.IsLiteral($"a{character}b", shell)));
            }

            foreach (var word in new[] { string.Empty, "a b", "=cmake" })
            {
                Assert.Equal(RemoteCommandLine.WhyNotLiteral(word, shell), RemoteCommandLine.WhyNoProgram(word, shell));
                Assert.NotNull(RemoteCommandLine.WhyNotLiteral(word, shell));
            }

            Assert.Null(RemoteCommandLine.WhyNotLiteral("PATH=/tmp", shell));
        }
    }

    /// <summary>
    /// The architecture says what a word, the program's among them, may be, that no name starting with '-' is looked for,
    /// and that a program is never started by its name in place of the copy the survey found.
    /// </summary>
    [Fact]
    public void TheArchitecture_SaysWhatAWordAndTheProgramMayBe()
    {
        Assert.Contains(
            "(letters, digits and `._-/=:+`, none beginning with `=`, which zsh reads as the path of the program named after it), save the "
            + "mark written ahead of it in the measured shell's own syntax (below), and anything else travels on standard input. Its first "
            + "word, the program, is none a POSIX shell reads as `NAME=value`, setting a variable for the command after it, nor, for cmd, "
            + "which ends a program's name at an `=`, one holding an `=` (`RemoteCommandLine.IsProgram`): a program is started by the path of "
            + "the copy the survey found, or by its name only where the survey shows the PATH of a command run there resolves the name to "
            + "that same path (`HostConnection.Spell`) - never by its name in place of that copy; a path no such word carries as the program "
            + "- a space, a quote, an `=` - is refused as one that could not start, naming the path, why and the path of literal characters "
            + "to move it to (`HostCommandRunner.BuildRequest`). A name that begins with `-` is never looked for on a host, "
            + "since `command -v`, tcsh's "
            + "`where` and `where.exe` would each read it as an option of their own.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "One check says why a word is no literal one (`RemoteCommandLine.WhyNotLiteral`), the program's first reason, and the "
            + "characters a refusal names as carried are read from the one list it lets by (`RemoteCommandLine.Characters`). "
            + "Measuring a host, a program of its own refused so - its `dotnet` off the PATH at a path holding a space - leaves that "
            + "host unavailable with the refusal as its reason, and the other hosts are still measured (`HostInspector`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "It is named by its name only where the survey shows the PATH of a command run there resolves the name to that same copy, "
            + "and refused where a command line there cannot carry its path as the program (`HostConnection.Spell`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A backslash is the one character a Windows shell reads literally that a POSIX one would consume, and a Windows
    /// path needs it: cmd and PowerShell take it, and a POSIX shell is never handed one.
    /// </summary>
    [Fact]
    public void Join_AcceptsABackslash_OnlyForWindowsShells_WhichNeedItInAPath()
    {
        Assert.Equal(
            @".dotnet\tools\DssHarness.exe host-agent",
            RemoteCommandLine.Join([@".dotnet\tools\DssHarness.exe", "host-agent"], RemoteShell.Cmd));
        Assert.Equal(
            @"C:\Python312\python3.exe --version",
            RemoteCommandLine.Join([@"C:\Python312\python3.exe", "--version"], RemoteShell.PowerShell));

        Assert.Throws<ArgumentException>(() => RemoteCommandLine.Join([@".dotnet\tools\DssHarness.exe"], RemoteShell.Standard));
        Assert.Equal([false, true, true], new[] { RemoteShell.Standard, RemoteShell.Cmd, RemoteShell.PowerShell }.Select(RemoteCommandLine.IsWindows));
    }

    /// <summary>
    /// cmd expands %COMSPEC%; a POSIX shell prints both words on one line, whatever its startup files printed before and
    /// in whatever case; and PowerShell prints each on a line of its own. A probe that printed nothing is no POSIX
    /// shell's answer.
    /// </summary>
    [Theory]
    [InlineData("C:\\WINDOWS\\system32\\cmd.exe C:\\WINDOWS\\system32\\cmd.exe\r\n", RemoteShell.Cmd)]
    [InlineData("%COMSPEC% %COMSPEC%\n", RemoteShell.Standard)]
    [InlineData("%COMSPEC%\r\n%COMSPEC%\r\n", RemoteShell.PowerShell)]
    [InlineData("%COMSPEC%\n%COMSPEC%\n", RemoteShell.PowerShell)]
    [InlineData("emsdk_env: setting up\n%COMSPEC% %COMSPEC%\n", RemoteShell.Standard)]
    [InlineData("%comspec% %comspec%\n", RemoteShell.Standard)]
    [InlineData("", RemoteShell.Cmd)]
    public void ReadShellProbe_TellsCmd_PowerShell_AndThePosixShellsApart(string output, RemoteShell expected)
    {
        Assert.Equal(expected, RemoteCommandLine.ReadShellProbe(output));
    }

    /// <summary>
    /// Each shell writes the mark on standard output and then on standard error, in its own syntax, before the command
    /// it was handed unchanged; and a mark no shell reads literally is refused, as any other word would be.
    /// </summary>
    [Theory]
    [InlineData(RemoteShell.Standard, "sh -c 'echo dssharness-ab12; echo dssharness-ab12 1>&2'; dotnet --list-sdks")]
    [InlineData(RemoteShell.Cmd, "echo dssharness-ab12& echo dssharness-ab12 1>&2& dotnet --list-sdks")]
    [InlineData(RemoteShell.PowerShell, "echo dssharness-ab12; [Console]::Error.WriteLine('dssharness-ab12'); dotnet --list-sdks")]
    public void AMarkedLine_WritesTheMarkOnEachStream_BeforeTheCommand(RemoteShell shell, string expected)
    {
        Assert.Equal(expected, RemoteCommandLine.Marked("dotnet --list-sdks", "dssharness-ab12", shell));
        Assert.Throws<ArgumentException>(() => RemoteCommandLine.Marked("dotnet --list-sdks", "a;b", shell));
    }
}
