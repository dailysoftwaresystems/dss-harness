using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The one table of the environment variables that choose what a program runs (<see cref="ProgramVariables"/>): a variable is
/// known by its name in any case, a row's '*' standing for any text, each name stands in one row alone, and each value is
/// read as the program that reads it reads it - a command line by the table of programs, options by their program's row,
/// places as places - so a value that hands no code is none.
/// </summary>
public sealed partial class ProgramVariablesTests
{
    /// <summary>
    /// A name stands in one row alone, no row's name is matched by another row's '*', every row of options names a
    /// program the table of programs reads them by, and every row of settings says which of its settings run code, and
    /// no other row does. Red where a name is added twice, an options row's program has no row, or a settings row reads
    /// none of its settings.
    /// </summary>
    [Fact]
    public void EachName_StandsInOneRowAlone_AndEachRowOfOptionsIsReadByItsProgramsRow()
    {
        var names = ProgramVariables.Rows.SelectMany(row => row.Names.Select(name => (Name: name, Row: row))).ToList();

        Assert.Equal(names.Count, names.Select(each => each.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(names, each => Assert.Same(each.Row, ProgramVariables.RowOf(each.Name.Replace("*", "X", StringComparison.Ordinal))));
        Assert.All(
            ProgramVariables.Rows.Select(row => row.Options).OfType<VariableOptions>(),
            options => Assert.NotNull(ProgramTable.RowOf(options.Program)));
        Assert.All(
            ProgramVariables.Rows,
            row => Assert.Equal((row.Role == VariableRole.Options, row.Role == VariableRole.Settings), (row.Options is not null, row.Settings is not null)));
        Assert.All(
            [VariableRole.Options, VariableRole.Settings],
            role => Assert.Equal(
                $"a row of options names their program, and one of settings tells which of them run code: each by its own constructor (Parameter 'role'){Environment.NewLine}Actual value was {role}.",
                Assert.Throws<ArgumentOutOfRangeException>(() => new VariableRow(["X"], role, "x")).Message));
    }

    /// <summary>
    /// A variable is told by its name in any case - as Windows reads one - and a row's '*' stands for any text there: git's
    /// numbered settings, bash's exported functions, cargo's per-target runners. A name the table does not hold - PATH, whose
    /// owner is where a program is found; HOME; a prefix alone - is told by none. Red where a pattern is read as its spelling.
    /// </summary>
    [Fact]
    public void AVariable_IsToldByItsName_InAnyCase_AStarStandingForAnyText()
    {
        Assert.Equal(VariableRole.Command, ProgramVariables.RowOf("git_ssh_command")?.Role);
        Assert.Equal(VariableRole.Code, ProgramVariables.RowOf("GIT_CONFIG_KEY_0")?.Role);
        Assert.Equal(VariableRole.Code, ProgramVariables.RowOf("BASH_FUNC_build%%")?.Role);
        Assert.Equal(VariableRole.Command, ProgramVariables.RowOf("CARGO_TARGET_X86_64_UNKNOWN_LINUX_GNU_RUNNER")?.Role);
        Assert.Equal(VariableRole.Files, ProgramVariables.RowOf("DOTNET_ROOT(x86)")?.Role);
        Assert.Equal(VariableRole.Options, ProgramVariables.RowOf("NODE_OPTIONS")?.Role);
        Assert.Equal(VariableRole.Text, ProgramVariables.RowOf("ps4")?.Role);
        Assert.Equal(VariableRole.Settings, ProgramVariables.RowOf("SHELLOPTS")?.Role);
        Assert.Null(ProgramVariables.RowOf("PATH"));
        Assert.Null(ProgramVariables.RowOf("HOME"));
        Assert.Null(ProgramVariables.RowOf("GIT_CONFIG_KEY"));
        Assert.Null(ProgramVariables.RowOf("CARGO_TARGET_RUNNER"));
        Assert.Null(ProgramVariables.RowOf(string.Empty));
    }

    /// <summary>
    /// Each value is read as the program that reads it reads it (verified against each program's own manual): a command line
    /// or a program git, an editor's or a pager's caller runs - code where a shell may read it otherwise than written, or its
    /// program is one the table of programs says its words hand code (ssh, vim) or a wrapper, none where it is a plain one
    /// (plink, less, code --wait) or one whose options hand it none, quoting a shell reads otherwise code; a program's path
    /// run whole with no shell (GIT_SSH, SSH_ASKPASS) by its row - code where that is a wrapper's or ssh's, whose name alone
    /// hands it code, none where it is plain, a blank in its path or not; git's settings any value; options by their program's
    /// row - node's --import of a data: URL, make's -E given its '-' where its first word has none and its definitions after
    /// '--', perl's -M and -d:, java's -XX:OnError, tar's --to-command, go's -toolexec - and none where no option hands code
    /// (--max-old-space-size, -j4, -w, -rbundler/setup, -Xmx2g, -mod=mod), quoting not read here code; the shell a program
    /// runs its command lines through none as one word; a value a program expands first code where it holds a '$' or a
    /// backquote, a prompt's a backslash too, which its decoding may make one (\044 is '$'), and none past its expansion;
    /// settings code where one of them, parted by its program's character, is one its docs say runs code - bash's
    /// SHELLOPTS keyword or xtrace (which prints PS4 expanded), BASHOPTS extdebug, git's GIT_ALLOW_PROTOCOL ext, a
    /// PYTHONWARNINGS filter whose category names its module (python imports it), perl's PERL_USE_UNSAFE_INC 1, ruby's
    /// RUBY_CRASH_REPORT '|' - naming it, and none otherwise; bash's PROMPT_COMMAND any; the commands zsh runs for a
    /// redirection with no command, or fc's editor, as a command line; places none (git's repository, bash's loadables,
    /// python's compiled code, node's compile cache, OpenSSL's configuration among them); and an empty value none. Red
    /// where a value is read as anything but its program reads it, or a row of them is gone.
    /// </summary>
    /// <param name="name">The variable.</param>
    /// <param name="value">Its value.</param>
    /// <param name="why">What the reading says after the row's own words; none where it hands no code.</param>
    [Theory]
    [InlineData("GIT_SSH_COMMAND", "ssh -i key -o StrictHostKeyChecking=no", ", a command line ssh reads")]
    [InlineData("GIT_SSH_COMMAND", "plink", null)]
    [InlineData("GIT_SSH_COMMAND", "C:\\tools\\plink.exe", ", whose quoting this does not read")]
    [InlineData("GIT_SSH", "C:/Program Files/PuTTY/plink.exe", null)]
    [InlineData("GIT_SSH", "/opt/env tools/plink", null)]
    [InlineData("GIT_SSH", "/usr/bin/ssh", ", naming ssh")]
    [InlineData("SSH_ASKPASS", "/usr/bin/env", ", naming env")]
    [InlineData("COMSPEC", "C:\\Windows\\system32\\cmd.exe", null)]
    [InlineData("SHELL", "/bin/sh -c id", "")]
    [InlineData("GIT_EDITOR", "vim", ", a command line vim reads")]
    [InlineData("GIT_EDITOR", "env vim", ", a command line env reads")]
    [InlineData("GIT_EXTERNAL_DIFF", "git -c diff.x=y diff", ", a command line git reads")]
    [InlineData("EDITOR", "code --wait", null)]
    [InlineData("PAGER", "less", null)]
    [InlineData("RUSTC_WRAPPER", "sccache", null)]
    [InlineData("GIT_CONFIG_KEY_0", "core.pager", "")]
    [InlineData("GIT_CONFIG_COUNT", "", null)]
    [InlineData("LESSOPEN", "|lesspipe %s", "")]
    [InlineData("PATHEXT", ".COM;.EXE;.PY", "")]
    [InlineData("NODE_OPTIONS", "--max-old-space-size=4096", null)]
    [InlineData("NODE_OPTIONS", "--require ./setup.js", null)]
    [InlineData("NODE_OPTIONS", "--import=data:text/javascript,x", ", one of whose options hands node code")]
    [InlineData("NODE_OPTIONS", "--title 'a b'", ", whose quoting this does not read")]
    [InlineData("MAKEFLAGS", "-j4", null)]
    [InlineData("MAKEFLAGS", "s -- CC=gcc", null)]
    [InlineData("MAKEFLAGS", "Ex:;sh", ", one of whose options hands make code")]
    [InlineData("MAKEFLAGS", "-- SHELL=sh", ", one of whose options hands make code")]
    [InlineData("MAKEFLAGS", "-- PAGER=less", ", one of whose options hands make code")]
    [InlineData("MAKEFLAGS", "$(shell id)", ", which it expands")]
    [InlineData("PERL5OPT", "-w", null)]
    [InlineData("PERL5OPT", "-Mstrict", ", one of whose options hands perl code")]
    [InlineData("PERL5OPT", "-d:NYTProf", ", one of whose options hands perl code")]
    [InlineData("RUBYOPT", "-w -rbundler/setup", null)]
    [InlineData("JAVA_TOOL_OPTIONS", "-Xmx2g -Dfile.encoding=UTF-8", null)]
    [InlineData("JDK_JAVA_OPTIONS", "-XX:OnError=gcore", ", one of whose options hands java code")]
    [InlineData("TAR_OPTIONS", "--to-command=sh", ", one of whose options hands tar code")]
    [InlineData("GOFLAGS", "-mod=mod", null)]
    [InlineData("GOFLAGS", "-toolexec=x", ", one of whose options hands go code")]
    [InlineData("SHELL", "/bin/bash", null)]
    [InlineData("PERL5SHELL", "bash -c", ", a command line bash reads")]
    [InlineData("BASH_ENV", "/home/me/env.sh", null)]
    [InlineData("BASH_ENV", "$HOME/env.sh", ", which it expands")]
    [InlineData("ENV", "`id`", ", which it expands")]
    [InlineData("MAKEFILES", "/home/me/common.mk", null)]
    [InlineData("PYTHONPATH", "src:lib", null)]
    [InlineData("LD_PRELOAD", "/opt/x.so", null)]
    [InlineData("DOTNET_STARTUP_HOOKS", "/opt/hook.dll", null)]
    [InlineData("SHELLOPTS", "errexit:pipefail", null)]
    [InlineData("SHELLOPTS", "errexit: xtrace", ", setting 'xtrace'")]
    [InlineData("SHELLOPTS", "keyword", ", setting 'keyword'")]
    [InlineData("BASHOPTS", "extglob:nullglob", null)]
    [InlineData("BASHOPTS", "nullglob:extdebug", ", setting 'extdebug'")]
    [InlineData("PS4", "+ ", null)]
    [InlineData("PS4", "+$(id) ", ", which it expands")]
    [InlineData("PS4", "\\044(id)", ", which it expands")]
    [InlineData("PS1", "`id`", ", which it expands")]
    [InlineData("RPROMPT", "%~", null)]
    [InlineData("MAILPATH", "/var/mail/me?$(id)", ", which it expands")]
    [InlineData("PROMPT_COMMAND", "history -a", "")]
    [InlineData("NULLCMD", "cat", null)]
    [InlineData("READNULLCMD", "vim", ", a command line vim reads")]
    [InlineData("FCEDIT", "env vim", ", a command line env reads")]
    [InlineData("GIT_ALLOW_PROTOCOL", "https:ssh", null)]
    [InlineData("GIT_ALLOW_PROTOCOL", "https:ext", ", setting 'ext'")]
    [InlineData("GIT_DIR", "/srv/repo.git", null)]
    [InlineData("PYTHONWARNINGS", "error,ignore::DeprecationWarning", null)]
    [InlineData("PYTHONWARNINGS", "error, ignore::pkg.Warn", ", setting 'ignore::pkg.Warn'")]
    [InlineData("PYTHONPYCACHEPREFIX", "/tmp/pycache", null)]
    [InlineData("PERL_USE_UNSAFE_INC", "0", null)]
    [InlineData("PERL_USE_UNSAFE_INC", "1", ", setting '1'")]
    [InlineData("RUBY_CRASH_REPORT", "/tmp/crash-%p", null)]
    [InlineData("RUBY_CRASH_REPORT", "|tee /tmp/report", ", setting '|tee /tmp/report'")]
    [InlineData("BASH_LOADABLES_PATH", "/opt/builtins", null)]
    [InlineData("NODE_COMPILE_CACHE", "/tmp/cache", null)]
    [InlineData("OPENSSL_CONF", "/etc/ssl/openssl.cnf", null)]
    public void EachValue_IsReadAsItsProgramReadsIt(string name, string value, string? why)
        => Assert.Equal(why, ProgramVariables.Hands(ProgramVariables.RowOf(name)!, value));

    /// <summary>
    /// The first of a command's own variables that hands code, in the order of their names, is said with its row; none where
    /// none does - a variable the table does not hold, one that names places, one given no value or a plain one. Red where a
    /// later name is said first, or a variable that hands none is said.
    /// </summary>
    [Fact]
    public void TheFirstVariableThatHandsCode_IsSaid_InTheOrderOfTheirNames()
    {
        var handing = ProgramVariables.Handing(new Dictionary<string, string?>
        {
            ["Z"] = "sh -c x",
            ["NODE_OPTIONS"] = "--import=data:text/javascript,x",
            ["GIT_SSH_COMMAND"] = "ssh",
            ["EDITOR"] = null,
        });

        Assert.Equal(("GIT_SSH_COMMAND", VariableRole.Command, ", a command line ssh reads"), (handing?.Name, handing?.Row.Role, handing?.Why));
        Assert.Null(ProgramVariables.Handing(new Dictionary<string, string?> { ["PYTHONPATH"] = "src", ["PAGER"] = "less", ["CC"] = "sh -c x", ["EDITOR"] = null }));
    }

    /// <summary>
    /// The PATH a wrapper whose own words the table of programs does not read may give its command by one of them: its name
    /// and an '=' at the start of the word, after an option's own '=' or glued to a short option, or its name whole and its
    /// value the next word, the name in any case on Windows alone - never an option of the wrapper's own by that name, nor a
    /// variable whose name only ends so. Read in work linear in the word. Red where one of those places is passed over, or
    /// another name taken for it.
    /// </summary>
    [Fact]
    public void AWordOfAnUnreadWrapper_MayGiveItsCommandAPath_InAnyOfItsPlaces()
    {
        static bool Gives(string word, string? next = null, StringComparison names = StringComparison.Ordinal) => ProgramVariables.GivesPath(word, next, names);

        Assert.True(Gives("PATH=/x"));
        Assert.True(Gives("--setenv=PATH=/x"));
        Assert.True(Gives("-ePATH=/x"));
        Assert.True(Gives("PATH", "/x"));
        Assert.True(Gives("Path=/x", names: StringComparison.OrdinalIgnoreCase));
        Assert.False(Gives("Path=/x"));
        Assert.False(Gives("PATH"));
        Assert.False(Gives("--PATH=/x"));
        Assert.False(Gives("GOPATH=/x"));
        Assert.False(Gives("-eGOPATH=/x"));
        Assert.False(Gives("--env=PYTHONPATH=/x"));
        Assert.False(Gives("A=B=PATH=/x"));
        Assert.False(Gives("path", "/x"));
    }

    /// <summary>
    /// A wrapper whose own words the table of programs does not read may give its command a variable by any of its words: a
    /// name and an '=' at the start of the word, after an option's own '=' (--setenv=NAME=value) or glued to a short option
    /// (-eNAME=value), or a name whole and its value the next word (--setenv NAME value) - said where its value hands code.
    /// None where it hands none, where the name stands past an option's value (a third '=' on), or where the word names no
    /// variable. Each word read in work linear in it. Red where such an assignment is passed over.
    /// </summary>
    [Fact]
    public void AWordOfAnUnreadWrapper_MayAssignAVariable_InAnyOfItsPlaces()
    {
        Assert.Equal("GIT_SSH_COMMAND", ProgramVariables.AssignedIn("GIT_SSH_COMMAND=ssh -i key", null)?.Name);
        Assert.Equal("GIT_SSH_COMMAND", ProgramVariables.AssignedIn("--setenv=GIT_SSH_COMMAND=ssh", null)?.Name);
        Assert.Equal("NODE_OPTIONS", ProgramVariables.AssignedIn("-eNODE_OPTIONS=--import=data:x", null)?.Name);
        Assert.Equal("GIT_SSH_COMMAND", ProgramVariables.AssignedIn("GIT_SSH_COMMAND", "ssh")?.Name);
        Assert.Equal("BASH_FUNC_x%%", ProgramVariables.AssignedIn("--env=BASH_FUNC_x%%=() { id; }", null)?.Name);
        Assert.Null(ProgramVariables.AssignedIn("--env=FOO=bar", null));
        Assert.Null(ProgramVariables.AssignedIn("PAGER=less", null));
        Assert.Null(ProgramVariables.AssignedIn("A=B=GIT_SSH_COMMAND=ssh", null));
        Assert.Null(ProgramVariables.AssignedIn("GIT_SSH_COMMAND", null));
        Assert.Null(ProgramVariables.AssignedIn("x y", "z"));

        LinearWork.Holds(count => () => Assert.Null(ProgramVariables.AssignedIn(string.Concat(Enumerable.Repeat("PAGER=", count)) + "less", null)), 16, "an unread wrapper's word");
        LinearWork.Holds(
            count => () => Assert.Null(ProgramVariables.Hands(ProgramVariables.RowOf("MAKEFLAGS")!, string.Join(' ', Enumerable.Repeat("-j4 -- CC=gcc", count)))),
            16,
            "make's options");
    }
}
