using DssHarness.Core.Configuration;
using DssHarness.Core.Processes;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>
/// How a command written as text was split into a program and its arguments - the one splitter that shows the list
/// such a command was read as where that form is refused, an action file's run line and a set-up's command, as up to
/// 0.7.2, alike - how a command's words are said, and the shapes a per-platform value shares.
/// </summary>
public sealed class CommandLineTextTests
{
    /// <summary>
    /// Words split at spaces, a double-quoted run of them kept as one word without its quotes, the space around the line
    /// no part of it, and nothing a shell would read - a pipe, a variable, a wildcard - anything but an argument.
    /// </summary>
    [Theory]
    [InlineData("docker compose up -d", new[] { "docker", "compose", "up", "-d" })]
    [InlineData("  tool  \"two words\" x  ", new[] { "tool", "two words", "x" })]
    [InlineData("tool a|b $HOME *.txt && c", new[] { "tool", "a|b", "$HOME", "*.txt", "&&", "c" })]
    public void ALine_SplitsIntoItsProgramAndArguments_WithNoShell(string line, string[] expected)
    {
        Assert.Null(CommandLineText.Split(line, out var arguments));
        Assert.Equal(expected, arguments);
    }

    /// <summary>
    /// A line with an unbalanced quote is refused rather than run with what follows the quote dropped, and a line naming
    /// no program is refused too; neither hands over any argument.
    /// </summary>
    [Theory]
    [InlineData("tool --x \"a b\" \"c", "has an unbalanced double quote. The command splitter drops everything after an unterminated quote without a word, so this line would run with its remaining arguments missing.")]
    [InlineData("   ", "names no program.")]
    [InlineData("\"\"", "names no program.")]
    public void ALineThatCannotRunAsWritten_IsRefused(string line, string expected)
    {
        Assert.Equal(expected, CommandLineText.Split(line, out var arguments));
        Assert.Empty(arguments);
    }

    /// <summary>
    /// The measurement the refusal of an unbalanced quote exists for: the parser's own splitter returns the words before
    /// the quote and drops '-c Release' with no error, so the build would run, exit zero, and have built the wrong
    /// configuration.
    /// </summary>
    [Fact]
    public void TheParsersSplitter_DropsWhatFollowsAnOpenQuote_WithoutAWord()
        => Assert.Equal(
            ["dotnet", "build"],
            System.CommandLine.Parsing.CommandLineParser.SplitCommandLine("dotnet build \"unterminated -c Release").ToArray());

    /// <summary>
    /// A command's words are said as the list a file writes them in, each word whole and quoted as JSON quotes it - a
    /// space, a quote, a backslash or nothing at all kept as the one word it is - and a list of commands as the list of
    /// those lists.
    /// </summary>
    [Fact]
    public void ACommandsWords_AreSaidAsTheListThatWritesThem()
    {
        Assert.Equal("[\"cmake\", \"my dir\", \"say \\\"hi\\\"\", \"C:\\\\out\", \"\", \"g++\"]", CommandList.Said(["cmake", "my dir", "say \"hi\"", "C:\\out", "", "g++"]));
        Assert.Equal("[[\"cmake\", \"--build\"], [\"ctest\"]]", CommandList.Sequence([["cmake", "--build"], ["ctest"]]));
    }

    /// <summary>
    /// A command written as text where a list of words is read is refused showing the list of the words it was read as,
    /// so the list runs what the text ran; a block of lines shows each line a command of its own, blank and comment lines
    /// none; and text no split reads is told the general form.
    /// </summary>
    /// <param name="written">The text.</param>
    /// <param name="lines">Whether it is a block of lines, each a command.</param>
    /// <param name="expected">The refusal.</param>
    [Theory]
    [InlineData("docker compose up -d", false, "a set-up's 'up' is one string, 'docker compose up -d', which is no longer read: a command is a list of words, its program and then its arguments, handed to it with no shell between - write it as [\"docker\", \"compose\", \"up\", \"-d\"], the words it was read as; a list of such lists runs each in turn.")]
    [InlineData("tool \"two words\" $HOME", false, "a set-up's 'up' is one string, 'tool \"two words\" $HOME', which is no longer read: a command is a list of words, its program and then its arguments, handed to it with no shell between - write it as [\"tool\", \"two words\", \"$HOME\"], the words it was read as; a list of such lists runs each in turn.")]
    [InlineData("tool \"open", false, "a set-up's 'up' is one string, 'tool \"open', which is no longer read: a command is a list of words, its program and then its arguments, handed to it with no shell between - write it as [\"<program>\", \"<argument>\", ...], one string for each word; a list of such lists runs each in turn.")]
    [InlineData("  # first\ncmake --build build\n\n  ctest  \n", true, "a set-up's 'up' is text, which is no longer read: a command is a list of words, its program and then its arguments, handed to it with no shell between, and a set-up's 'up' is a list of such lists, run in turn - write it as [[\"cmake\", \"--build\", \"build\"], [\"ctest\"]], the commands its lines were read as.")]
    [InlineData("cmake --build build\ntool \"open", true, "a set-up's 'up' is text, which is no longer read: a command is a list of words, its program and then its arguments, handed to it with no shell between, and a set-up's 'up' is a list of such lists, run in turn - write it as [[\"<program>\", \"<argument>\", ...], ...], one list of words for each command.")]
    public void ACommandWrittenAsText_IsRefused_ShowingTheListItWasReadAs(string written, bool lines, string expected)
        => Assert.Equal(expected, CommandLineText.Retired("a set-up's 'up'", written, lines));

    /// <summary>
    /// Commands each written as text are read as the list of their words, in turn; a line no split reads, or no line at
    /// all, reads as none.
    /// </summary>
    [Fact]
    public void CommandsWrittenAsText_AreReadAsTheListOfTheirWords_OrNone()
    {
        Assert.Equal("[[\"cmake\", \"--build\", \"my dir\"], [\"ctest\"]]", CommandLineText.ReadAs(["cmake --build \"my dir\"", "ctest"]));
        Assert.Null(CommandLineText.ReadAs(["cmake", "tool \"open"]));
        Assert.Null(CommandLineText.ReadAs(["cmake", "  "]));
        Assert.Null(CommandLineText.ReadAs([]));
    }

    /// <summary>
    /// What a refusal says of a program nothing allows names what is declared, or that nothing is: one sentence for
    /// every line held to the tool policy.
    /// </summary>
    [Fact]
    public void AnUndeclaredProgram_IsSaidOneWay_NamingWhatIsDeclared()
    {
        Assert.Equal(
            "is not declared under 'tools' and is not a path inside the repository (nothing is declared under 'tools')",
            ActionToolPolicy.Undeclared([]));
        Assert.Equal(
            "is not declared under 'tools' and is not a path inside the repository (declared: 'cmake', 'git')",
            ActionToolPolicy.Undeclared([new ToolConfig { Name = "cmake" }, new ToolConfig { Name = "git" }]));
    }

    /// <summary>
    /// Two build outputs, or two set-ups' commands, are one where they say the same on the same platforms, whichever way
    /// they were written - a value for every platform or a map holding only <c>all</c>, its platforms in any order, one
    /// command's words or a list holding that command alone; a word's case, a command's working directory or its own
    /// variables are part of what it says.
    /// </summary>
    [Fact]
    public void PerPlatformValues_AreOneWhereTheySayTheSame_WhicheverWayTheyWereWritten()
    {
        Assert.Equal(BuildOutput.Everywhere("x"), (BuildOutput)"x");
        Assert.Equal(BuildOutput.Everywhere("x"), BuildOutput.Keyed([new("all", "x")]));
        Assert.NotEqual(BuildOutput.Everywhere("x"), BuildOutput.Everywhere("X"));

        Assert.Equal(SetUpLine.Of("x", "y"), SetUpLine.Keyed([new("all", SetUpSequence.Of("x", "y"))]));
        Assert.Equal(SetUpLine.Of("x"), SetUpLine.Everywhere(SetUpSequence.InOrder([SetUpCommand.Of("x")])));
        Assert.True(
            SetUpLine.Keyed([new("windows", SetUpSequence.Of("a")), new("all", SetUpSequence.Of("b"))])
                == SetUpLine.Keyed([new("ALL", SetUpSequence.Of("b")), new("windows", SetUpSequence.Of("a"))]));
        Assert.NotEqual(SetUpLine.Of("x"), SetUpLine.Of("X"));
        Assert.NotEqual(SetUpLine.Of("x", "y"), SetUpLine.Of("x y"));
        Assert.NotEqual(
            SetUpLine.Of("x"),
            SetUpLine.Everywhere(SetUpSequence.InOrder([new SetUpCommand { Command = ["x"], WorkingDirectory = "e2e" }])));
        Assert.NotEqual(
            SetUpLine.Of("x"),
            SetUpLine.Everywhere(SetUpSequence.InOrder([new SetUpCommand { Command = ["x"], Env = { ["A"] = "1" } }])));
    }
}
