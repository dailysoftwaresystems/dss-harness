using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The one table of the programs that run an argument as code or as a command (<see cref="ProgramTable"/>): a program is
/// known by its name as Windows reaches it and with its version after it, each name stands in one row alone, a program
/// the table does not hold is plain, and where a wrapper's command begins is read by its row's own options alone - an
/// option it does not name leaves it untold, never read as one that takes no value.
/// </summary>
public sealed partial class ProgramTableTests
{
    [Fact]
    public void AProgramIsReadByItsName_ItsDirectoriesAndExeEndFoldedAway()
    {
        Assert.Equal("sudo", ProgramTable.Name("/usr/bin/sudo"));
        Assert.Equal("SUDO", ProgramTable.Name("SUDO.EXE"));
        Assert.Equal("git", ProgramTable.Name("git"));
        Assert.Equal("bash", ProgramTable.Name("/usr/bin/bash.exe"));
        Assert.Equal("npm", ProgramTable.Name("npm.cmd"));
        Assert.Equal("gh", ProgramTable.Name("C:\\tools\\gh.EXE"));
        Assert.Equal("git", ProgramTable.Name("git.exe. "));
        Assert.Equal("cmd", ProgramTable.Name("@cmd"));
    }

    /// <summary>
    /// A program a package runner starts by its package's spec is read by the name before the version the runner is told
    /// after an '@' that is not the spec's first character (ProgramTable.SpecName, ProgramTable.Unversioned) - a scope's
    /// package by its last segment, a scope's '@' no version - and its row is that name's: npx's and pnpm's dlx's pnpm@9 is
    /// pnpm, node@20 node, and this tool's own name read so too - the '@' before the separator after it, for a version may
    /// hold one: a tarball's address, a file's path. A word that holds a separator is read as a path too, by its last
    /// segment, where a row reads that - a relative path whose directory holds an '@' (tools@2/pnpm) is pnpm, never the
    /// directory's name before its '@'. Red where the version is kept, a scope's '@' read as one, a version holding a
    /// separator read by its last segment, or a path read by its first directory (ProgramTable.Spec).
    /// </summary>
    [Theory]
    [InlineData("pnpm@9", "pnpm")]
    [InlineData("pnpm@latest", "pnpm")]
    [InlineData("/usr/local/bin/pnpm@9", "pnpm")]
    [InlineData("DssHarness@0.7.2", "DssHarness")]
    [InlineData("@scope/pkg@1", "pkg")]
    [InlineData("@scope/pkg", "pkg")]
    [InlineData("@pnpm", "pnpm")]
    [InlineData("pnpm@", "pnpm")]
    [InlineData("pnpm", "pnpm")]
    [InlineData("pnpm@https://example.test/pnpm-9.0.0.tgz", "pnpm")]
    [InlineData("pnpm@file:../pnpm-9.0.0.tgz", "pnpm")]
    [InlineData(@"pnpm@file:..\pnpm-9.0.0.tgz", "pnpm")]
    [InlineData("@scope/pkg@file:../a/pkg.tgz", "pkg")]
    [InlineData(@"C:\x@y\pnpm", "pnpm")]
    [InlineData("tools@2/pnpm", "pnpm")]
    [InlineData(@"tools@2\pnpm", "pnpm")]
    [InlineData("x@1/node", "node")]
    [InlineData("node@20/bin/npm", "npm")]
    public void APackagesSpec_NamesItsProgramByTheNameBeforeItsVersion(string word, string name)
    {
        Assert.Equal(name, ProgramTable.SpecName(word));
        Assert.Same(ProgramTable.RowOf(name), ProgramTable.RowOf(word));
    }

    /// <summary>
    /// A package's spec that names no program - no name before its version, a scope's package with none - is read by the row
    /// that reads it as any program, never as a plain one (ProgramTable.UnreadSpec), its name the word itself, never its
    /// scope's (ProgramTable.SpecName). Red where it reads as no row, or by its scope's name.
    /// </summary>
    [Theory]
    [InlineData("@scope/@1")]
    [InlineData("@scope/")]
    [InlineData("@")]
    [InlineData("@@1")]
    public void APackagesSpecThatNamesNoProgram_IsReadAsAny(string word)
    {
        Assert.Same(ProgramTable.UnreadSpec, ProgramTable.RowOf(word));
        Assert.Equal(word, ProgramTable.SpecName(word));
    }

    /// <summary>A spec's version is what follows the first '@' that is not its first character, a scope's kept (ProgramTable.Unversioned).</summary>
    [Fact]
    public void ASpecsVersion_IsWhatFollowsAnAtThatIsNotItsFirst()
    {
        Assert.Equal("jest", ProgramTable.Unversioned("jest@29"));
        Assert.Equal("@scope/pkg", ProgramTable.Unversioned("@scope/pkg@1"));
        Assert.Equal("@scope/pkg", ProgramTable.Unversioned("@scope/pkg"));
        Assert.Equal("@", ProgramTable.Unversioned("@"));
        Assert.Equal("jest", ProgramTable.Unversioned("jest"));
        Assert.Same(ProgramTable.RowOf("pnpm"), ProgramTable.RowOf("pnx@9"));
        Assert.Same(ProgramTable.RowOf("node"), ProgramTable.RowOf("node@20"));
        Assert.True(ToolRunners.NamesThisTool("/tools/DSSHARNESS@0.7.2"));
        Assert.False(ToolRunners.NamesThisTool("@0.7.2"));
    }

    /// <summary>
    /// A program named with its version is that program - digits parted by dots, and Python's build letters and a Windows
    /// debug build's _d after them - and a name that only starts with a program's is another program.
    /// </summary>
    [Theory]
    [InlineData("python3", "python", true)]
    [InlineData("python3.12", "python", true)]
    [InlineData("python3.13t", "python", true)]
    [InlineData("python3.13t_d", "python", true)]
    [InlineData("python_d", "python", true)]
    [InlineData("PHP8.4", "php", true)]
    [InlineData("python3.", "python", false)]
    [InlineData("python3..1", "python", false)]
    [InlineData("pythonx", "python", false)]
    [InlineData("php8t", "php", false)]
    [InlineData("timeout", "time", false)]
    public void AProgramNamedWithItsVersion_IsThatProgram(string name, string program, bool expected)
        => Assert.Equal(expected, ProgramTable.IsVersionOf(name, program));

    /// <summary>
    /// Each program is told by its row: a shell, an interpreter and the code options it reads, an ssh client's <c>-o</c>
    /// keys that run a command among them, a wrapper - by any path, with a Windows end and with its version - and the options
    /// of its own that hand it code or a command, or have it rewrite its command's words (xargs -I), a program that runs one
    /// only by its options (git, make, tar, scp) and those options, Windows' Python launcher past the version it takes
    /// first, cross-env, which rewrites its words before it runs them, a batch file by what it is, whatever its name, and a
    /// plain program is in no row.
    /// </summary>
    [Fact]
    public void EachProgram_IsToldByItsRow_AndAPlainOneByNone()
    {
        Assert.Equal((ProgramRole.InlineCode, "runs code its words hand it (-c; its script, its first word that is no option)"), Told("/bin/bash"));
        Assert.Equal((ProgramRole.InlineCode, "runs code its words hand it (-c; its script, its first word that is no option, or the module its -m runs)"), Told("C:\\Python312\\python3.12.exe"));
        Assert.Equal((ProgramRole.InlineCode, "runs code its words hand it (/c /k /r)"), Told("cmd.exe"));
        Assert.Equal(
            (ProgramRole.InlineCode, "runs code its words hand it (-o ProxyCommand|LocalCommand|KnownHostsCommand|Match|PKCS11Provider|SecurityKeyProvider|XAuthLocation|Include; "
                + "its command after its destination, which the remote host's shell reads)"),
            Told("ssh"));
        Assert.Equal(
            (ProgramRole.Wrapper, "runs a command, a package or a program its words name, and code or a command its options hand it (-S --split-string), or a variable "
                + "its words give that command which chooses what it runs"),
            Told("/usr/bin/env"));
        Assert.Equal((ProgramRole.Wrapper, "runs a command, a package or a program its words name, and code or a command its options hand it (-c --call)"), Told("npx"));
        Assert.Equal((ProgramRole.Wrapper, "runs a command, a package or a program its words name"), Told("nice"));
        Assert.Equal(
            (ProgramRole.Wrapper, "runs a command, a package or a program its words name, and hands the words after its options to its distribution's default "
                + "shell as one command line, but those after its -e or --exec"),
            Told("C:\\Windows\\System32\\wsl.exe"));
        Assert.Equal("on a WSL distribution, which reaches this machine's drives under names of its own (/mnt)", ProgramTable.RowOf("wsl")!.Elsewhere);
        Assert.Equal(
            (ProgramRole.Wrapper, "runs a command, a package or a program its words name, and rewrites that command's words by what it reads where these options say so (-I -i --replace)"),
            Told("xargs"));
        Assert.Equal(
            (ProgramRole.InlineCode, "runs code its words hand it (-c; past the version its launcher takes as its first word, its script, its first word that is no option, or the module its -m runs)"),
            Told("py.exe"));
        Assert.Equal((ProgramRole.InlineCode, "runs code its words hand it (its words after its variables, whose variables and escapes it rewrites before it runs them)"), Told("cross-env"));
        Assert.Equal(
            (ProgramRole.OptionCode, "runs code or a command its options hand it (-c --config-env --exec-path=, rebase -x|--exec, difftool -x|--extcmd, "
                + "clone -u|--upload-pack|-c|--config|--template, fetch --upload-pack, fetch-pack --upload-pack|--exec, pull --upload-pack, "
                + "ls-remote --upload-pack, push --receive-pack|--exec, send-pack --receive-pack|--exec, "
                + "archive --exec, send-email --sendmail-cmd|--smtp-server|--to-cmd|--cc-cmd|--header-cmd, grep -O|--open-files-in-pager, "
                + "daemon --access-hook, svn --authors-prog, shell -c, submodule foreach, submodule--helper foreach, bisect run, hook run, "
                + "filter-branch, instaweb, merge-index, for-each-repo, remote-ext)"),
            Told("/usr/bin/git"));
        Assert.Equal(
            (ProgramRole.OptionCode, "runs code or a command its options hand it (-E --eval SHELL= MAKESHELL= .SHELLFLAGS= !=), or a variable its words assign, which it "
                + "expands and gives every command it runs"),
            Told("make"));
        Assert.Equal((ProgramRole.OptionCode, "runs code or a command its options hand it (-XX:OnError= -XX:OnOutOfMemoryError= -javaagent:* -agentlib:* -agentpath:* @*)"), Told("javaw.exe"));
        Assert.Equal(
            (ProgramRole.OptionCode, "runs code or a command its options hand it (-I --use-compress-program --to-command -F --info-script --new-volume-script --rmt-command "
                + "--rsh-command --checkpoint-action=exec)"),
            Told("tar.exe"));
        Assert.Equal((ProgramRole.OptionCode, "runs code or a command its options hand it (-S -D -o ProxyCommand|LocalCommand|KnownHostsCommand|Match|PKCS11Provider|SecurityKeyProvider|XAuthLocation|Include)"), Told("scp"));

        // A batch file runs each of its words as code through cmd, whatever its name - one a wrapper's or a plain
        // program's too - however Windows spells its end.
        Assert.All(
            ["tools\\build.bat","C:/x (y)/run.CMD", "npx.cmd", "make.bat.", "gen.cmd::$DATA"],
            word => Assert.Equal((ProgramRole.InlineCode, "runs code its words hand it (each of its words, which cmd reads again as code where the file names it: %1, %~1 or %*)"), Told(word)));
        Assert.Equal((ProgramRole.Wrapper, "runs a command, a package or a program its words name"), Told("docker"));

        Assert.Null(ProgramTable.RowOf("ninja"));
        Assert.Null(ProgramTable.RowOf("/usr/bin/cp"));
        Assert.Null(ProgramTable.RowOf("envsubst"));
        Assert.Null(ProgramTable.RowOf(string.Empty));

        static (ProgramRole, string) Told(string word) => ProgramTable.RowOf(word) is { } row ? (row.Role, row.Said) : throw new InvalidOperationException($"'{word}' is in no row");
    }

    /// <summary>
    /// The programs a project's scripts start that hand their words to a shell or run them as code are told by their rows -
    /// cross-env-shell, concurrently, nodemon, watchexec, cargo-watch, at and batch, pydoc - and a WSL distribution's own
    /// launcher by what its name is, with an .exe end or not, whatever its version: each runs what its words hand it, so a
    /// command it starts is heavy by its name. Red without each row, where each was a plain program and its command light.
    /// </summary>
    [Fact]
    public void TheProgramsThatRunTheirWordsThroughAShell_AndADistributionsLauncher_AreToldByTheirRows()
    {
        Assert.Equal("runs code its words hand it (its words after its variables, which it hands a shell as one command line)", Said("cross-env-shell"));
        Assert.Equal("runs code its words hand it (each of its words that is no option, which it runs through a shell)", Said("concurrently"));
        Assert.Equal("runs code its words hand it (-x --exec; its script, its first word that is no option)", Said("nodemon"));
        Assert.Equal("runs code its words hand it (-s --shell; its command, the words after its options, which it runs through a shell)", Said("watchexec"));
        Assert.Equal("runs code its words hand it (-x --exec -s --shell)", Said("cargo-watch"));
        Assert.Equal("runs code its words hand it (-f; the commands it reads, which it runs through a shell)", Said("at"));
        Assert.Equal("runs code its words hand it (-f; the commands it reads, which it runs through a shell)", Said("batch"));
        Assert.Equal("runs code its words hand it (the module its first word that is no option names, which it imports)", Said("pydoc"));
        Assert.All(
            ["ubuntu2204.exe", "ubuntu", "debian", "kali-linux", "openSUSE-Leap-15.6", "SLES-15-SP5", "OracleLinux_9_1", "AlmaLinux-9", "pengwin"],
            word => Assert.Equal("runs code its words hand it (-c; the command its run hands the distribution's shell)", Said(word)));
        Assert.Null(ProgramTable.RowOf("ubuntu-dev"));

        static string Said(string word) => ProgramTable.RowOf(word) is { Role: ProgramRole.InlineCode } row ? row.Said : throw new InvalidOperationException($"'{word}' takes no code");
    }

    /// <summary>A program is named by a Windows short name where its last segment is spelled as one - a stem, a '~' and its number, a short extension - and by no other.</summary>
    [Fact]
    public void AWindowsShortName_IsToldByItsTildeAndDigits()
    {
        Assert.True(ProgramTable.ShortNamed("DOTNET~1"));
        Assert.True(ProgramTable.ShortNamed("C:/PROGRA~1/dotnet/DOTNET~1.EXE"));
        Assert.False(ProgramTable.ShortNamed("dotnet"));
        Assert.False(ProgramTable.ShortNamed("~/bin/dotnet"));
    }

    /// <summary>A name stands in one row alone, and no name is another's with a version after it, so every program is told by one row.</summary>
    [Fact]
    public void EachName_StandsInOneRowAlone()
    {
        var names = ProgramTable.Rows.SelectMany(row => row.Names).ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Empty(names.SelectMany(name => names.Where(other => other != name && ProgramTable.IsVersionOf(name, other)).Select(other => $"{name} is {other}'s")));
    }

    /// <summary>
    /// Where a wrapper's command begins is read by its row: past its options - a cluster, a value glued or in the next
    /// word, a long one's after an '=' - its '--', its variables, its operands; after find's and fd's one marker; none where
    /// it runs no command; code where an option of its own hands it code or a command - env's -S, its long one's start,
    /// sudo's -s in a cluster, flock's -c after its file - named by the word that does; untold where a word names an option
    /// its row does not, where a marker is glued to its command or in a cluster, where the program takes code or is plain,
    /// and where a row does not read its words; untold where the word its command would begin at is an option - one taken
    /// after its operands, as a wrapper that reorders its words takes it, which its row does not read. Red where a wrapper's
    /// code option is read as one that takes no value, or a glued marker as no marker; xargs given a string to replace in its
    /// command's words - -I, -i, --replace - is code, for what it runs is rewritten by what it reads. wsl, read by its own
    /// help: its options for a run, then the command its -e or --exec runs as written; the words after its options, and a
    /// '--' with the rest, are a command line its distribution's default shell reads, code; a command of its own standing
    /// first (--shutdown, --terminate, -l) runs none, and one after its options is no option of a run, untold. Red where wsl
    /// is a wrapper whose words the table does not read, or its shell's words its command. A variable env or sudo gives its
    /// command is read as the table of variables that choose what runs reads it (ProgramVariables): one that hands code -
    /// GIT_SSH_COMMAND naming ssh, MAKEFLAGS read as make's options, BASH_ENV expanded - is code, named by its word; one
    /// that does not, or names places (LD_PRELOAD), leaves the command where it begins. Red where a pair is passed over.
    /// </summary>
    [Theory]
    [InlineData(new[] { "nohup", "make" }, true, 1)]
    [InlineData(new[] { "nice", "-n", "5", "make" }, true, 3)]
    [InlineData(new[] { "nice", "-n5", "make" }, true, 2)]
    [InlineData(new[] { "nice", "--adjustment=5", "make" }, true, 2)]
    [InlineData(new[] { "timeout", "-s", "KILL", "-v", "10", "make", "all" }, true, 5)]
    [InlineData(new[] { "timeout", "--", "10", "make" }, true, 3)]
    [InlineData(new[] { "xargs", "-0r", "-n", "1", "rm" }, true, 4)]
    [InlineData(new[] { "/usr/bin/env", "-i", "A=1", "B=2", "make" }, true, 4)]
    [InlineData(new[] { "sudo", "-u", "builder", "-E", "PATH=/x", "make" }, true, 5)]
    [InlineData(new[] { "find", ".", "-name", "x", "-exec", "rm", "{}", ";" }, true, 5)]
    [InlineData(new[] { "find", ".", "-name", "x", "-delete" }, true, null)]
    [InlineData(new[] { "env" }, true, null)]
    [InlineData(new[] { "timeout", "10" }, true, null)]
    [InlineData(new[] { "nice", "-x", "make" }, false, null)]
    [InlineData(new[] { "nice", "-10", "make" }, false, null)]
    [InlineData(new[] { "timeout", "--kill", "5", "10", "make" }, false, null)]
    [InlineData(new[] { "fd", "-e", "txt", "-x", "rm" }, true, 4)]
    [InlineData(new[] { "fd", "-tx", "pattern" }, true, null)]
    [InlineData(new[] { "env", "-S", "make all" }, false, null, "-S")]
    [InlineData(new[] { "env", "-iS", "make all" }, false, null, "-iS")]
    [InlineData(new[] { "env", "--split=make all" }, false, null, "--split=make all")]
    [InlineData(new[] { "sudo", "-Es", "make" }, false, null, "-Es")]
    [InlineData(new[] { "sudo", "-u", "builder", "--login", "make" }, false, null, "--login")]
    [InlineData(new[] { "flock", "/tmp/l", "-c", "make" }, false, null, "-c")]
    [InlineData(new[] { "flock", "-w", "5", "--command", "make", "/tmp/l" }, false, null, "--command")]
    [InlineData(new[] { "xargs", "-I", "{}", "cp", "{}", "/d" }, false, null, "-I")]
    [InlineData(new[] { "xargs", "-0i", "cp", "{}", "/d" }, false, null, "-0i")]
    [InlineData(new[] { "xargs", "--replace=@", "cp", "@", "/d" }, false, null, "--replace=@")]
    [InlineData(new[] { "xargs", "-a", "I", "rm" }, true, 3)]
    [InlineData(new[] { "fd", "-Hx", "rm" }, false, null)]
    [InlineData(new[] { "fd", "--exec=rm" }, false, null)]
    [InlineData(new[] { "fd", "--exe", "rm" }, false, null)]
    [InlineData(new[] { "env", "-", "make" }, true, 2)]
    [InlineData(new[] { "env", "-", "-u", "X", "-", "A=1", "make" }, true, 6)]
    [InlineData(new[] { "env", "-", "-S", "make all" }, false, null, "-S")]
    [InlineData(new[] { "env", "-" }, true, null)]
    [InlineData(new[] { "nice", "-", "make" }, false, null)]
    [InlineData(new[] { "find", ".", "-exec", "a", ";", "-exec", "b", ";" }, false, null)]
    [InlineData(new[] { "find", ".", "-exec" }, false, null)]
    [InlineData(new[] { "flock", "/tmp/l", "-x", "make" }, false, null)]
    [InlineData(new[] { "timeout", "10", "-s", "KILL", "make" }, false, null)]
    [InlineData(new[] { "nice", "--", "-x", "make" }, false, null)]
    [InlineData(new[] { "find", ".", "-exec", "-x", ";" }, false, null)]
    [InlineData(new[] { "bash", "-c", "make" }, false, null)]
    [InlineData(new[] { "make", "all" }, false, null)]
    [InlineData(new[] { "docker", "run", "image", "make" }, false, null)]
    [InlineData(new[] { "wsl", "-d", "Ubuntu", "-u", "root", "--cd", "C:\\src", "-e", "make", "all" }, true, 8)]
    [InlineData(new[] { "wsl.exe", "--distribution", "Ubuntu", "--system", "--exec", "make" }, true, 5)]
    [InlineData(new[] { "wsl", "--shutdown" }, true, null)]
    [InlineData(new[] { "wsl", "--terminate", "Ubuntu" }, true, null)]
    [InlineData(new[] { "wsl", "-l", "-v" }, true, null)]
    [InlineData(new[] { "wsl" }, true, null)]
    [InlineData(new[] { "wsl", "make", "all" }, false, null, "make")]
    [InlineData(new[] { "wsl", "-d", "Ubuntu", "--", "ls", "-la" }, false, null, "--")]
    [InlineData(new[] { "wsl", "-x", "make" }, false, null)]
    [InlineData(new[] { "wsl", "-d", "Ubuntu", "--shutdown" }, false, null)]
    [InlineData(new[] { "wsl", "-e" }, false, null)]
    [InlineData(new[] { "wsl", "-e", "-x" }, false, null)]
    [InlineData(new[] { "env", "GIT_SSH_COMMAND=ssh -i key", "git", "fetch" }, false, null, "GIT_SSH_COMMAND=ssh -i key")]
    [InlineData(new[] { "env", "-i", "MAKEFLAGS=Ex:;sh", "make" }, false, null, "MAKEFLAGS=Ex:;sh")]
    [InlineData(new[] { "sudo", "-u", "builder", "BASH_ENV=$HOME/x", "make" }, false, null, "BASH_ENV=$HOME/x")]
    [InlineData(new[] { "env", "NODE_OPTIONS=--max-old-space-size=4096", "node", "x.js" }, true, 2)]
    [InlineData(new[] { "sudo", "LD_PRELOAD=/opt/x.so", "make" }, true, 2)]
    public void AWrappersCommand_BeginsWhereItsRowReadsItsOwnWordsEnd(string[] words, bool read, int? index, string? handing = null)
    {
        var begins = CommandAt(words);
        var told = read ? index is { } at ? CommandStart.At(at) : CommandStart.None : handing is { } word ? CommandStart.Code(word) : CommandStart.Unread;

        Assert.Equal((told.Read, told.Begin, told.Handing), (begins.Read, begins.Begin, begins.Handing));
    }

    /// <summary>
    /// The environment env's own words hand its command, read by its row as coreutils 9.7's and FreeBSD's env apply them
    /// (ProgramRow.HandsOn, CommandStart.Handed): -i, --ignore-environment and a lone '-' clear it, in a cluster too; -u and --unset
    /// name a variable it starts without, glued, after an '=' or in the next word; each NAME=value after its options sets
    /// one, in its order; the BSD env's -P names the PATH its program alone is looked up on, glued, in a cluster or in the
    /// next word, the last winning. A start that runs no command, or one its row does not read, carries none; nor does a
    /// wrapper whose row does not read its words so (nohup's, sudo's). Red where an option's value or an assignment is lost,
    /// or a clearing option is read as none.
    /// </summary>
    [Theory]
    [InlineData(new[] { "env", "A=1", "make" }, "False||A=1")]
    [InlineData(new[] { "env", "-i", "PATH=/usr/bin", "make" }, "True||PATH=/usr/bin")]
    [InlineData(new[] { "env", "--ignore-environment", "make" }, "True||")]
    [InlineData(new[] { "env", "-iu", "X", "make" }, "True|X|")]
    [InlineData(new[] { "env", "-uX", "-u", "Y", "--unset=Z", "--unset", "W", "make" }, "False|X Y Z W|")]
    [InlineData(new[] { "env", "-u", "A", "A=2", "B=3", "A=4", "make" }, "False|A|A=2 B=3 A=4")]
    [InlineData(new[] { "env", "--", "A=1", "make" }, "False||A=1")]
    [InlineData(new[] { "env", "-P", "/opt/bin", "PATH=/usr/bin", "make" }, "False||PATH=/usr/bin|/opt/bin")]
    [InlineData(new[] { "env", "-P/opt/bin", "-iP", "/usr/bin", "make" }, "True|||/usr/bin")]
    [InlineData(new[] { "env", "-i" }, null)]
    [InlineData(new[] { "env", "-", "make" }, "True||")]
    [InlineData(new[] { "env", "-", "PATH=/usr/bin", "make" }, "True||PATH=/usr/bin")]
    [InlineData(new[] { "env", "-", "-P", "/opt/bin", "make" }, "True|||/opt/bin")]
    [InlineData(new[] { "env", "-L", "staff", "make" }, null)]
    [InlineData(new[] { "env", "--ign", "make" }, null)]
    [InlineData(new[] { "nohup", "make" }, null)]
    [InlineData(new[] { "sudo", "A=1", "make" }, null)]
    public void EnvsWords_HandItsCommandTheEnvironmentTheyChange(string[] words, string? handed)
    {
        var begins = CommandAt(words);

        Assert.Equal(
            handed,
            begins.Handed is { } environment
                ? $"{environment.Cleared}|{string.Join(' ', environment.Unset)}|{string.Join(' ', environment.Set.Select(pair => $"{pair.Key}={pair.Value}"))}{(environment.Searched is { } searched ? $"|{searched}" : string.Empty)}"
                : null);
    }

    /// <summary>
    /// Each wrapper whose own source sets and unsets no variable before it starts its command hands on what it is given, env
    /// alone changes it as its words say, and every other wrapper is untold, its command's variables unread past it
    /// (ProgramRow.HandsOn). Red where a wrapper that resets or adds to the environment - sudo, stdbuf - is read as keeping
    /// it, or one that keeps it as untold.
    /// </summary>
    [Fact]
    public void TheWrappersThatKeepTheEnvironment_AreThoseWhoseSourceSaysSo()
    {
        Assert.Equal(
            ["chroot", "chrt", "flock", "ionice", "nice", "nohup", "setsid", "taskset", "time", "timeout", "unshare"],
            ProgramTable.Rows.Where(row => row.HandsOn is { Keeps: true }).SelectMany(row => row.Names).Order(StringComparer.Ordinal));
        Assert.Equal(["env"], ProgramTable.Rows.Where(row => row.HandsOn is { Keeps: false }).SelectMany(row => row.Names));
    }

    /// <summary>
    /// corepack's use runs the manager its one operand names with that manager's install, its words read as corepack
    /// 0.37.0's parser reads them (clipanion 3.2.1's state machine, sources/core.ts): a -- ends its options once, the operand
    /// before or after it; an option before a --, or an operand more, is a usage it prints - its help among them - running
    /// nothing, and so is no operand; an operand no program is named by, after its --, is unread; and a -- before use is
    /// corepack's parser's, passed over with its options ended (WrappedStart.Separated): the word after it read as its own
    /// command - use's operand read past options already ended, its --help an operand no program is named by - and a word
    /// after it that names none of its commands unread, never the program it names. Red where an extra word still runs the
    /// install, where an operand after a -- is not read, where the words given in the place of the rest are carried by a
    /// start that runs no command, or where a -- first hides corepack's own command.
    /// </summary>
    [Theory]
    [InlineData(new[] { "corepack", "use", "pnpm" }, true, 2, "install")]
    [InlineData(new[] { "corepack", "use", "pnpm@9", "--" }, true, 2, "install")]
    [InlineData(new[] { "corepack", "use", "--", "pnpm@9" }, true, 3, "install")]
    [InlineData(new[] { "corepack", "use", "pnpm", "suite" }, true, null, null)]
    [InlineData(new[] { "corepack", "use", "pnpm", "--ignore-workspace" }, true, null, null)]
    [InlineData(new[] { "corepack", "use", "--", "pnpm", "--" }, true, null, null)]
    [InlineData(new[] { "corepack", "use", "--help" }, true, null, null)]
    [InlineData(new[] { "corepack", "use", "--" }, true, null, null)]
    [InlineData(new[] { "corepack", "use" }, true, null, null)]
    [InlineData(new[] { "corepack", "use", "--", "--help" }, false, null, null)]
    [InlineData(new[] { "corepack", "--", "use", "pnpm" }, true, 3, "install")]
    [InlineData(new[] { "corepack", "--", "use", "--", "pnpm" }, true, null, null)]
    [InlineData(new[] { "corepack", "--", "use", "--help" }, false, null, null)]
    [InlineData(new[] { "corepack", "--", "use", "pnpm", "x" }, true, null, null)]
    [InlineData(new[] { "corepack", "--", "enable" }, true, null, null)]
    [InlineData(new[] { "corepack", "--", "pnpm", "install" }, false, null, null)]
    [InlineData(new[] { "corepack", "--" }, false, null, null)]
    public void CorepacksUse_RunsTheManagerOfTheOneOperandItsParserReads(string[] words, bool read, int? index, string? then)
    {
        var begins = CommandAt(words);

        Assert.Equal((read, index, then), (begins.Read, begins.Index, begins.Begin?.Then is { } given ? string.Join(' ', given) : null));
    }

    /// <summary>
    /// yarn 1's own words end where it hands the rest on to what its command runs, as its src/cli/index.js reads them (yarn
    /// 1.22.22): its command the first word no option is, nor a value of one of its own; a word none of its commands is put
    /// back as its run's script's name, which its run keeps, an --into right after it its own with its value; a command of
    /// its own that hands nothing on, or a -- anywhere, every word its own; each of the commands that hand words on keeping as
    /// many as PROXY_COMMANDS says - node none, create, workspaces and run one, workspace two - an --into right after them its
    /// own with its value. Red where a script named as its command ends its own words at its name, an --into after it handed
    /// on, or a command keeps another count (ProxiedWords.OwnUntil, ProgramTable.YarnProxied).
    /// </summary>
    [Theory]
    [InlineData("yarn node --cwd .", 2)]
    [InlineData("yarn create app --cwd .", 3)]
    [InlineData("yarn workspaces run --cwd .", 3)]
    [InlineData("yarn workspace a b --cwd .", 4)]
    [InlineData("yarn workspace a b --into web --cwd .", 6)]
    [InlineData("yarn build --cwd .", 2)]
    [InlineData("yarn build --into web --cwd .", 4)]
    [InlineData("yarn run build --cwd .", 3)]
    [InlineData("yarn run build --into web --cwd .", 5)]
    [InlineData("yarn --cwd . install --x", 5)]
    [InlineData("yarn run up -- --cwd .", 6)]
    public void YarnsOwnWords_EndWhereItHandsTheRestOn(string command, int own)
    {
        Assert.Equal(own, ProgramTable.YarnProxied.OwnUntil(command.Split(' ')));
    }

    /// <summary>
    /// How a program hands words on cannot be made with a command for the words none of its commands is that is none of
    /// those that hand words on: it would have no count of words to keep for them, and its reading of such a word would
    /// fail. Refused where it is made, naming both; the one made with one of them reads such a word as that command. Red
    /// where nothing holds the command to them (ProxiedWords.Otherwise).
    /// </summary>
    [Fact]
    public void HowAProgramHandsWordsOn_IsRefusedWhereItsCommandForAnyOtherWordHandsNoneOn()
    {
        var kept = new Dictionary<string, int>(StringComparer.Ordinal) { ["run"] = 1, ["workspace"] = 2 };
        var commands = new HashSet<string>(StringComparer.Ordinal) { "run", "workspace", "exec" };

        var refused = Assert.Throws<ArgumentException>(() => new ProxiedWords(kept, commands, "exec", ["--cwd"], "--into"));

        Assert.Equal(
            "'exec', the command a word none of its own commands is runs as, is none of those that hand words on: 'run', 'workspace'. (Parameter 'Otherwise')",
            refused.Message);
        Assert.Equal(3, new ProxiedWords(kept, commands, "workspace", ["--cwd"], "--into").OwnUntil(["yarn", "build", "a", "b"]));
    }

    /// <summary>
    /// Where an option's value stands is read alike by every spelling of it (ProgramTable.ValueOf): an option whose value is
    /// optional, given none in its word, takes none from the next word - named whole, as the last letter of a cluster, as a
    /// long option of one dash, or with any count of dashes, whole or a shorthand's letter - so nsenter's -w and --wd given
    /// none run its command where none of its words names. Red where a spelling's reader gives such an option the next
    /// word, as AnyDashes did, which reads the command after it as the directory it moves to.
    /// </summary>
    [Theory]
    [InlineData("Cluster", "--wd")]
    [InlineData("Cluster", "-Fw")]
    [InlineData("LongFirst", "-wd")]
    [InlineData("AnyDashes", "---wd")]
    [InlineData("AnyDashes", "--w")]
    public void AnOptionalValue_IsReadAlikeByEverySpellingOfItsOption(string reading, string word)
    {
        var row = ProgramTable.RowOf("nsenter")! with { OneDash = Enum.Parse<OneDashWord>(reading) };

        var moved = ProgramTable.DirectoryOf(row, ["nsenter", word, "make"], out _);

        Assert.Equal((0, true), (moved.Values.Count, moved.Untold is not null));
    }

    /// <summary>Where the command the wrapper <paramref name="words"/> name runs begins, as every reader reads it: <see cref="ProgramTable.DirectoryOf"/>'s begins.</summary>
    private static CommandStart CommandAt(IReadOnlyList<string> words)
    {
        ProgramTable.DirectoryOf(ProgramTable.RowOf(words[0])!, words, out var begins);

        return begins;
    }

    /// <summary>
    /// The word that hands a program code or a command is read by its row's options alone, for each program that runs one
    /// only by an option (verified against each program's own manual): rsync's -e, --rsh and --rsync-path; tar's -I, -F,
    /// --to-command, --checkpoint-action's exec, a long option's start as tar takes one, and its old style's first word, a
    /// cluster holding one; rg's --pre and --hostname-bin; scp's and sftp's -S and -D, and their -o's keys that run a
    /// command, in any case, glued or in the next word; git's -c, --config-env, --exec-path= with its value, and the
    /// subcommands that run a command - rebase -x, clone -c and --template, fetch-pack --exec, send-pack --receive-pack,
    /// daemon --access-hook, svn --authors-prog, shell -c, submodule foreach, bisect run, hook run, any word of filter-branch,
    /// merge-index, for-each-repo or remote-ext, but a value that only names the program a subcommand runs (merge -s,
    /// web--browse -b), which is a syntax place, not code, and init's --template, whose hooks init runs none of -
    /// git's own options read before its subcommand alone, and a subcommand's after it alone; make's -E, an assignment of
    /// its SHELL by any operator, and any variable assigned by its shell operator; node's --import of a data: URL; perl's
    /// -M; nu's -e; an interpreter's code option in a cluster up to a letter that takes the rest as its value (python's
    /// -Wonce and -Xdev, php's -dX, perl's -I/lib, ruby's -rset, lua's -lsocket, osascript's -se) but past one that
    /// reads a part of it and goes on (perl -de0, ruby -Kue); the Python launcher's -c past the version it takes first, never that version, a word Python would read
    /// as its own; a package runner's code options - npm's -c, yarn's exec, pixi's run, go's -exec, cargo's --config - and
    /// strace's -o to a command, runuser's -c and entr's -s. Plain where no option does: a value that only looks like one,
    /// an option of another subcommand's, one of the row's own whose name only starts a code option's (send-email's --to),
    /// a word its program reads as a cluster of its shorthands though it starts a code option's name (pnpm's --sh, -s -h),
    /// a cluster whose letter takes the rest as its value (git -C/src), an assignment of another variable, a value no
    /// command starts, an option's value that only looks like an assignment (make -Wa!=b). Red where an option of these is
    /// passed over, or read in a place its program does not read it. make's assignments are its own text, which it expands -
    /// a value holding '$' is code - and give every command it runs their variable, read as the table of variables that
    /// choose what runs reads it: MAKEFLAGS as make's own options, GIT_SSH_COMMAND naming ssh code, PAGER naming less none.
    /// java's -XX:OnError and -XX:OnOutOfMemoryError run a command; perl's -d:Module loads one as -M does.
    /// </summary>
    /// <param name="words">The program's name and its words.</param>
    /// <param name="handing">The word that hands it code or a command; none where none does.</param>
    [Theory]
    [InlineData(new[] { "rsync", "-av", "-e", "ssh -p 2222", "a", "b" }, "-e")]
    [InlineData(new[] { "rsync", "-ave", "ssh", "a", "b" }, "-ave")]
    [InlineData(new[] { "rsync", "--rsh=ssh", "a", "b" }, "--rsh=ssh")]
    [InlineData(new[] { "rsync", "--rsync-path", "sudo rsync", "a", "b" }, "--rsync-path")]
    [InlineData(new[] { "rsync", "-av", "--delete", "a", "b" }, null)]
    [InlineData(new[] { "rsync", "-f", "- *.tmp", "a", "b" }, null)]
    [InlineData(new[] { "tar", "--to-command=sh", "-xf", "a.tar" }, "--to-command=sh")]
    [InlineData(new[] { "tar", "-xIf", "zstd", "a.tar" }, "-xIf")]
    [InlineData(new[] { "tar", "xIf", "zstd", "a.tar" }, "xIf")]
    [InlineData(new[] { "tar", "--use-compress-program", "zstd", "-xf", "a.tar" }, "--use-compress-program")]
    [InlineData(new[] { "tar", "--to-com", "sh", "-xf", "a.tar" }, "--to-com")]
    [InlineData(new[] { "tar", "--checkpoint-action=exec=sh", "-xf", "a.tar" }, "--checkpoint-action=exec=sh")]
    [InlineData(new[] { "tar", "--checkpoint-action", "EXEC=sh", "-xf", "a.tar" }, "--checkpoint-action")]
    [InlineData(new[] { "tar", "--checkpoint=10", "--checkpoint-action=dot", "-xf", "a.tar" }, null)]
    [InlineData(new[] { "tar", "-xzf", "a.tar.gz", "-C", "Inner" }, null)]
    [InlineData(new[] { "tar", "-fI", "a.tar", "-x" }, null)]
    [InlineData(new[] { "tar", "xzf", "a.tar.gz" }, null)]
    [InlineData(new[] { "rg", "--pre", "pdftotext", "x" }, "--pre")]
    [InlineData(new[] { "rg", "--hostname-bin=hostname", "x" }, "--hostname-bin=hostname")]
    [InlineData(new[] { "rg", "--pre-glob", "*.pdf", "x" }, null)]
    [InlineData(new[] { "scp", "-S", "ssh", "a", "host:b" }, "-S")]
    [InlineData(new[] { "scp", "-o", "proxycommand nc %h %p", "a", "host:b" }, "-o")]
    [InlineData(new[] { "scp", "-qoProxyCommand=nc", "a", "host:b" }, "-qoProxyCommand=nc")]
    [InlineData(new[] { "scp", "-o", "\tProxyCommand nc %h %p", "a", "host:b" }, "-o")]
    [InlineData(new[] { "scp", "-o", "Port=2222", "-i", "key.o", "a", "host:b" }, null)]
    [InlineData(new[] { "scp", "-iSo", "a", "host:b" }, null)]
    [InlineData(new[] { "sftp", "-D", "/usr/lib/sftp-server", "host" }, "-D")]
    [InlineData(new[] { "sftp", "-b", "batch", "host" }, null)]
    [InlineData(new[] { "git", "-c", "core.sshCommand=ssh", "fetch" }, "-c")]
    [InlineData(new[] { "git", "-ccore.pager=less", "log" }, "-ccore.pager=less")]
    [InlineData(new[] { "git", "--config-env=core.pager=PAGER", "log" }, "--config-env=core.pager=PAGER")]
    [InlineData(new[] { "git", "--exec-path=/opt/git", "status" }, "--exec-path=/opt/git")]
    [InlineData(new[] { "git", "--exec-path" }, null)]
    [InlineData(new[] { "git", "-C/src", "status" }, null)]
    [InlineData(new[] { "git", "rebase", "-ix", "make test", "main" }, "-ix")]
    [InlineData(new[] { "git", "-C", "/src", "rebase", "--exe=make", "main" }, "--exe=make")]
    [InlineData(new[] { "git", "clone", "-c", "core.sshCommand=ssh", "url" }, "-c")]
    [InlineData(new[] { "git", "difftool", "--extcmd=meld" }, "--extcmd=meld")]
    [InlineData(new[] { "git", "push", "--receive-pack=/x/git-receive-pack", "origin" }, "--receive-pack=/x/git-receive-pack")]
    [InlineData(new[] { "git", "grep", "-Oless", "x" }, "-Oless")]
    [InlineData(new[] { "git", "send-email", "--to-cmd=x", "a.patch" }, "--to-cmd=x")]
    [InlineData(new[] { "git", "submodule", "foreach", "git pull" }, "foreach")]
    [InlineData(new[] { "git", "bisect", "run", "make" }, "run")]
    [InlineData(new[] { "git", "hook", "run", "pre-commit" }, "run")]
    [InlineData(new[] { "git", "clone", "--template=/x/t", "a", "b" }, "--template=/x/t")]
    [InlineData(new[] { "git", "fetch-pack", "--exec=/x/u", "h:r" }, "--exec=/x/u")]
    [InlineData(new[] { "git", "send-pack", "--receive-pack", "/x/r", "h:r" }, "--receive-pack")]
    [InlineData(new[] { "git", "svn", "fetch", "--authors-prog=/x/a" }, "--authors-prog=/x/a")]
    [InlineData(new[] { "git", "shell", "-c", "x" }, "-c")]
    [InlineData(new[] { "git", "submodule--helper", "foreach", "x" }, "foreach")]
    [InlineData(new[] { "git", "merge-index", "/x/m", "-a" }, "merge-index")]
    [InlineData(new[] { "git", "for-each-repo", "--config=r", "gc" }, "for-each-repo")]
    [InlineData(new[] { "git", "remote-ext", "o", "x" }, "remote-ext")]
    [InlineData(new[] { "git", "web--browse", "-b", "x", "u" }, null)]
    [InlineData(new[] { "git", "init", "--template=/x/t" }, null)]
    [InlineData(new[] { "git", "daemon", "--access-hook=/x/hook", "--export-all" }, "--access-hook=/x/hook")]
    [InlineData(new[] { "git", "merge", "-s", "ours", "main" }, null)]
    [InlineData(new[] { "git", "config", "core.sshCommand", "ssh -i key" }, null)]
    [InlineData(new[] { "git", "--git-dir", "/r/.git", "filter-branch", "--tree-filter", "x" }, "filter-branch")]
    [InlineData(new[] { "git", "log", "-c", "--exec", "x" }, null)]
    [InlineData(new[] { "git", "push", "-u", "origin", "main" }, null)]
    [InlineData(new[] { "git", "send-email", "--to=a@b", "--cc=c@d", "a.patch" }, null)]
    [InlineData(new[] { "git", "rebase", "-X", "theirs", "main" }, null)]
    [InlineData(new[] { "git", "status" }, null)]
    [InlineData(new[] { "make", "-E", "x: ; sh", "x" }, "-E")]
    [InlineData(new[] { "make", "SHELL=/bin/bash", "all" }, "SHELL=/bin/bash")]
    [InlineData(new[] { "make", "SHELL :=/bin/bash", "all" }, "SHELL :=/bin/bash")]
    [InlineData(new[] { "make", "FILES!=ls", "all" }, "FILES!=ls")]
    [InlineData(new[] { "make", "--ev=x:;sh", "x" }, "--ev=x:;sh")]
    [InlineData(new[] { "make", "-C", "/src", "CC=gcc", "-j8", "all" }, null)]
    [InlineData(new[] { "make", "-fEMakefile", "all" }, null)]
    [InlineData(new[] { "make", "SHELLCHECK=1", "all" }, null)]
    [InlineData(new[] { "make", "-Wa!=b", "all" }, null)]
    [InlineData(new[] { "node", "--import=data:text/javascript,x", "app.js" }, "--import=data:text/javascript,x")]
    [InlineData(new[] { "node", "--import", "./setup.mjs", "app.js" }, null)]
    [InlineData(new[] { "perl", "-MPOSIX", "x.pl" }, "-MPOSIX")]
    [InlineData(new[] { "py", "-V:conda/3.12", "app.py" }, null)]
    [InlineData(new[] { "py", "-3.7-32", "-c", "print(1)" }, "-c")]
    [InlineData(new[] { "python", "-Wonce", "app.py" }, null)]
    [InlineData(new[] { "python3", "-Xdev", "-m", "app" }, null)]
    [InlineData(new[] { "python", "-Bc", "print(1)" }, "-Bc")]
    [InlineData(new[] { "py", "-3.12", "-Wonce", "app.py" }, null)]
    [InlineData(new[] { "php", "-dmemory_limit=1G", "x.php" }, null)]
    [InlineData(new[] { "php", "-nr", "echo 1;" }, "-nr")]
    [InlineData(new[] { "perl", "-I/home/me/lib", "x.pl" }, null)]
    [InlineData(new[] { "perl", "-pi.bak", "-e", "s/a/b/", "f" }, "-e")]
    [InlineData(new[] { "perl", "-de0" }, "-de0")]
    [InlineData(new[] { "ruby", "-rset", "x.rb" }, null)]
    [InlineData(new[] { "ruby", "-Kue", "puts 1" }, "-Kue")]
    [InlineData(new[] { "lua", "-lsocket", "x.lua" }, null)]
    [InlineData(new[] { "osascript", "-se", "x.scpt" }, null)]
    [InlineData(new[] { "nu", "-e", "ls" }, "-e")]
    [InlineData(new[] { "npm", "exec", "-c", "eslint ." }, "-c")]
    [InlineData(new[] { "npx", "--call=eslint ." }, "--call=eslint .")]
    [InlineData(new[] { "npm", "--ca=cert", "ci" }, null)]
    [InlineData(new[] { "pnpm", "exec", "--shell-mode", "eslint ." }, "--shell-mode")]
    [InlineData(new[] { "pnpm", "-sc", "exec", "eslint ." }, "-sc")]
    [InlineData(new[] { "pnpm", "--sh", "x" }, null)]
    [InlineData(new[] { "yarn", "exec", "eslint ." }, "exec")]
    [InlineData(new[] { "yarnpkg", "exec", "eslint ." }, "exec")]
    [InlineData(new[] { "pixi", "run", "pytest" }, "run")]
    [InlineData(new[] { "go", "test", "-exec=sudo", "./..." }, "-exec=sudo")]
    [InlineData(new[] { "go", "build", "-toolexec", "x", "./..." }, "-toolexec")]
    [InlineData(new[] { "cargo", "--config", "target.x.runner='sh'", "test" }, "--config")]
    [InlineData(new[] { "strace", "-o", "|tee x", "ls" }, "-o")]
    [InlineData(new[] { "strace", "-o", "trace.txt", "ls" }, null)]
    [InlineData(new[] { "runuser", "-u", "bob", "-c", "ls" }, "-c")]
    [InlineData(new[] { "entr", "-rs", "make" }, "-rs")]
    [InlineData(new[] { "make", "MAKEFLAGS=-j4", "all" }, null)]
    [InlineData(new[] { "make", "GNUMAKEFLAGS=-- SHELL=sh", "all" }, "GNUMAKEFLAGS=-- SHELL=sh")]
    [InlineData(new[] { "make", "GIT_SSH_COMMAND=ssh", "fetch" }, "GIT_SSH_COMMAND=ssh")]
    [InlineData(new[] { "make", "PAGER=less", "all" }, null)]
    [InlineData(new[] { "make", "CFLAGS=$(shell id)", "all" }, "CFLAGS=$(shell id)")]
    [InlineData(new[] { "java", "-XX:OnError=gcore %p", "-jar", "app.jar" }, "-XX:OnError=gcore %p")]
    [InlineData(new[] { "java", "-Xmx2g", "-jar", "app.jar" }, null)]
    [InlineData(new[] { "perl", "-d:NYTProf", "x.pl" }, "-d:NYTProf")]
    public void TheWordThatHandsAProgramCode_IsReadByItsRowsOptionsAlone(string[] words, string? handing)
        => Assert.Equal(handing, ProgramTable.HandsCode(ProgramTable.RowOf(words[0])!, words));

    /// <summary>
    /// A word of one dash is read as its program's docs say: one option, whole, where its program never groups its short
    /// options (ghc's -package, emacs' -nsl and -fs, java's -jar, erl's -sname - none a cluster holding a code option's
    /// letter), a family of options by how it starts (ghc's -pgm*, java's -javaagent: and @argfile); one of gdb's long
    /// options first, spelt with one dash or two, named or started (-command, --ex, -eval-comm=), one that hands none never
    /// a cluster (-nx), and a cluster where it names none (-xfile.gdb). Where its docs say its options end - emacs' and
    /// julia's --, gdb's --args, erl's -extra, the -- of rsync, scp, sftp and a git subcommand - every word after is an
    /// operand, but where that word is the value of the option before it (gdb's -d, -cd and --tty, emacs' --chdir and -fn,
    /// julia's -C, rsync's -T, git's -C; past git's subcommand any option), which ends nothing, and before git's
    /// subcommand, where its own options never end so; where they do
    /// not, every word is read still. Each program's options are read from where it says them - rsync's by its manual's
    /// summary of its options, gdb's by its manual - and emacs' and julia's from their sources: emacs' one-dash spellings (-funcall, -e,
    /// -load, -script and the rest hand code, -title and -geometry take a value, a -- among it), julia's getopt letters and
    /// every long option of a required value (-O, -g, --color), never one of an optional value (--optimize). Red where a
    /// word of one dash is read as a cluster its program never reads, a long option spelt otherwise is passed over, an
    /// operand past the end of its options is read as one, or an option's value ends its options.
    /// </summary>
    /// <param name="words">The program's name and its words.</param>
    /// <param name="handing">The word that hands it code or a command; none where none does.</param>
    [Theory]
    [InlineData(new[] { "ghc", "-package", "base", "Main.hs" }, null)]
    [InlineData(new[] { "ghc", "-e", "main", "Main.hs" }, "-e")]
    [InlineData(new[] { "ghc", "-pgmL", "unlit", "Main.lhs" }, "-pgmL")]
    [InlineData(new[] { "ghc", "-pgmlcllc", "Main.hs" }, "-pgmlcllc")]
    [InlineData(new[] { "ghc", "-fplugin=Plug.In", "Main.hs" }, "-fplugin=Plug.In")]
    [InlineData(new[] { "ghc", "--run", "Main.hs" }, "--run")]
    [InlineData(new[] { "ghc", "--frontend", "Front", "Main.hs" }, "--frontend")]
    [InlineData(new[] { "emacs", "-nsl", "-fs", "-xrm", "x", "notes.txt" }, null)]
    [InlineData(new[] { "emacs", "--batch", "--script", "build.el" }, "--script")]
    [InlineData(new[] { "emacs", "-u", "bob" }, "-u")]
    [InlineData(new[] { "emacs", "--exec=(kill-emacs)" }, "--exec=(kill-emacs)")]
    [InlineData(new[] { "emacs", "--init-directory=/opt/init" }, "--init-directory=/opt/init")]
    [InlineData(new[] { "emacs", "--", "-l", "notes.txt" }, null)]
    [InlineData(new[] { "emacs", "-funcall", "kill-emacs" }, "-funcall")]
    [InlineData(new[] { "emacs", "-e", "kill-emacs" }, "-e")]
    [InlineData(new[] { "emacs", "-load", "x.el" }, "-load")]
    [InlineData(new[] { "emacs", "-execute", "(x)" }, "-execute")]
    [InlineData(new[] { "emacs", "-scriptload", "x.el" }, "-scriptload")]
    [InlineData(new[] { "emacs", "-scripteval", "x.el" }, "-scripteval")]
    [InlineData(new[] { "emacs", "-script", "x.el" }, "-script")]
    [InlineData(new[] { "emacs", "-user", "bob" }, "-user")]
    [InlineData(new[] { "emacs", "-init-directory", "/x" }, "-init-directory")]
    [InlineData(new[] { "emacs", "-title", "--", "-l", "x.el" }, "-l")]
    [InlineData(new[] { "emacs", "-geometry", "--", "-l", "x.el" }, "-l")]
    [InlineData(new[] { "emacs", "--xrm", "--", "-l", "x.el" }, "-l")]
    [InlineData(new[] { "emacs", "-NSHost", "--", "-l", "x.el" }, "-l")]
    [InlineData(new[] { "emacs", "-visit", "--", "-l", "x.el" }, "-l")]
    [InlineData(new[] { "gdb", "-nx", "-batch", "prog", "core" }, null)]
    [InlineData(new[] { "gdb", "-command", "x.gdb", "prog" }, "-command")]
    [InlineData(new[] { "gdb", "--ex", "bt", "prog" }, "--ex")]
    [InlineData(new[] { "gdb", "-eval-comm=bt", "prog" }, "-eval-comm=bt")]
    [InlineData(new[] { "gdb", "-ix", "init.gdb", "prog" }, "-ix")]
    [InlineData(new[] { "gdb", "--early-init-eval-command", "set x", "prog" }, "--early-init-eval-command")]
    [InlineData(new[] { "gdb", "-xfile.gdb", "prog" }, "-xfile.gdb")]
    [InlineData(new[] { "gdb", "-qx", "file.gdb", "prog" }, "-qx")]
    [InlineData(new[] { "gdb", "-e", "prog", "-c", "core" }, null)]
    [InlineData(new[] { "gdb", "--args", "prog", "-x", "y" }, null)]
    [InlineData(new[] { "gdb", "--", "-x", "y" }, "-x")]
    [InlineData(new[] { "gdb", "-d", "--args", "-ex", "shell x", "prog" }, "-ex")]
    [InlineData(new[] { "gdb", "-cd", "--args", "-ex", "shell x", "prog" }, "-ex")]
    [InlineData(new[] { "gdb", "--tty=/dev/null", "--args", "prog", "-x", "y" }, null)]
    [InlineData(new[] { "gdb", "--tty", "--args", "-x", "y" }, "-x")]
    [InlineData(new[] { "gdb", "-d", "src", "--args", "prog", "-x", "y" }, null)]
    [InlineData(new[] { "gdb", "-d", "-d", "--args", "prog", "-x", "y" }, null)]
    [InlineData(new[] { "emacs", "--chdir", "--", "-l", "x.el" }, "-l")]
    [InlineData(new[] { "emacs", "-fn", "--", "-l", "x.el" }, "-l")]
    [InlineData(new[] { "emacs", "-nw", "--", "-l", "notes.txt" }, null)]
    [InlineData(new[] { "julia", "-C", "--", "-e", "x" }, "-e")]
    [InlineData(new[] { "rsync", "--", "-e", "x", "a", "b" }, null)]
    [InlineData(new[] { "rsync", "-T", "--", "-e", "x", "a", "b" }, "-e")]
    [InlineData(new[] { "scp", "--", "-S", "x", "a", "h:b" }, null)]
    [InlineData(new[] { "sftp", "--", "-S", "x", "h" }, null)]
    [InlineData(new[] { "git", "push", "--", "--receive-pack=x" }, null)]
    [InlineData(new[] { "git", "push", "-q", "--", "--exec=x" }, "--exec=x")]
    [InlineData(new[] { "git", "--", "rebase", "-x", "x" }, "-x")]
    [InlineData(new[] { "git", "-C", "--", "rebase", "-x", "x" }, "-x")]
    [InlineData(new[] { "julia", "-L", "setup.jl", "run.jl" }, "-L")]
    [InlineData(new[] { "julia", "-qe", "1+1" }, "-qe")]
    [InlineData(new[] { "julia", "--sysimage=sys.so", "run.jl" }, "--sysimage=sys.so")]
    [InlineData(new[] { "julia", "--", "run.jl", "-e", "x" }, null)]
    [InlineData(new[] { "julia", "-t", "4", "run.jl" }, null)]
    [InlineData(new[] { "julia", "--startup-file", "--", "-e", "x" }, "-e")]
    [InlineData(new[] { "julia", "--color", "--", "-e", "x" }, "-e")]
    [InlineData(new[] { "julia", "--heap-size-hint", "--", "-e", "x" }, "-e")]
    [InlineData(new[] { "julia", "-O", "--", "-e", "x" }, "-e")]
    [InlineData(new[] { "julia", "-g", "--", "-e", "x" }, "-e")]
    [InlineData(new[] { "julia", "-P", "--", "-e", "x" }, "-e")]
    [InlineData(new[] { "julia", "--optimize", "--", "-e", "x" }, null)]
    [InlineData(new[] { "java", "-javaagent:agent.jar", "-jar", "app.jar" }, "-javaagent:agent.jar")]
    [InlineData(new[] { "java", "-agentpath:/opt/x.so", "Main" }, "-agentpath:/opt/x.so")]
    [InlineData(new[] { "java", "@args.txt" }, "@args.txt")]
    [InlineData(new[] { "java", "-cp", "lib", "Main" }, null)]
    [InlineData(new[] { "erl", "-sname", "n", "-noshell", "-pa", "ebin" }, null)]
    [InlineData(new[] { "erl", "-noshell", "-s", "app", "start" }, "-s")]
    [InlineData(new[] { "erl", "-extra", "-s", "app" }, null)]
    [InlineData(new[] { "escript", "run.escript", "-s" }, null)]
    public void AWordOfOneDash_AndTheEndOfItsOptions_AreReadAsItsProgramsDocsSay(string[] words, string? handing)
        => Assert.Equal(handing, ProgramTable.HandsCode(ProgramTable.RowOf(words[0])!, words));

    /// <summary>
    /// The directory a program runs its command in, or reads its words from, is read as its docs say its words move it: a
    /// wrapper's own options before its command, by its row's reading of them - a value glued, after an <c>=</c> or in the
    /// next word, the last of env's and sudo's naming it - its command read there alone; git's, make's and tar's each after
    /// the one before, read from any of their words - tar's first word as a cluster - and up to git's subcommand alone, the
    /// words read there and where it starts; and untold where it runs its command where none of its words names: pkexec's,
    /// in its user's home but given --keep-cwd; sudo's -R and chroot's other root; find's -execdir; cmake's -E chdir;
    /// firejail's overlays (--overlay, --overlay-named=, --overlay-tmpfs, firejail(1) of 0.9.62). Red where a row's move is
    /// unread, a value read as an option's (env's <c>-u -C</c>), an untold one told, or a word read past the last where an
    /// option that takes the next word ends them (env's <c>-C</c>, sudo's <c>-D</c>), which runs no command. nsenter(1)'s
    /// -w and --wd take their directory glued alone, given none the working directory of the process it enters - its --wd
    /// whole never a start of its --wdns, as getopt_long takes an exact name first - its -r, -W/--wdns, -m/--mount and
    /// -a/--all another root or namespace, untold; daemonize(1) runs its program in /, or where its -c names; run0(1)'s
    /// --property=WorkingDirectory= the directory, its settings that put files at a path or another root
    /// (systemd.exec(5)) and its --machine= untold; npm's options as nopt reads them (npm/nopt's lib/nopt-lib.js), any
    /// count of dashes, a name whole, then a shorthand by its name or a cluster of its shorthands (--wC as -w -C, a letter
    /// before another given that one's expansion: -Cg moves to --global, its -g untold; --ws as --workspaces), then a start
    /// of a long name after any count of no-, and a word that is none of those (-Cweb) names nothing - pnpm's alike - a
    /// cluster of shorthands that starts a long name read by nopt's order alone, as that cluster (npm's --p, pnpm's --d,
    /// --di=web, --fi), never the long option it starts; a flag read as nopt reads a boolean - no- negating it, a true or
    /// false after its = or in the next word setting it, flipped where negated: --no-global=false, --no-global false,
    /// --no-no-global and --local=false (its shorthand --no-global given false) set it, --no-global and --global=false do
    /// not - and pnpm 12's as clap reads it (--no-global=false sets it, boolean_values.rs); npm's -g/--global and
    /// --location=global|user (-L) and pnpm's -g, --global-dir and --location=global in the global directory, untold, any
    /// other location none; pnpm's --prefix, renamed --dir where no --dir or -C is given, whatever their order (pnpm 11's
    /// RENAMED_OPTIONS, pnpm 12's renamed_options.rs); a --config. spelling of pnpm's options that option (pnpm 11's
    /// normalizeOptions takes --config.dir as dir) - but --config.prefix, which pnpm 11 normalizes after the rename and so as
    /// nothing that moves it; any two of pnpm's values naming different directories untold, whatever their options or order
    /// (--dir a --prefix b, --dir a --config.dir=b --dir a, which pnpm 11 picks by its keys' order); pnpm 12's reading
    /// beside pnpm 11's (clap: a long option whole alone, a word of one dash a cluster, --config.dir a setting nothing
    /// reads), a move either reads a move, two moves to different directories untold, a word pnpm 12 reads as -r untold
    /// (-dir, -prefix=web), and a move pnpm 12 alone reads a move (its letters it does not hold read as flags) - install
    /// -eC web untold, for both seek a workspace, pnpm 12 from web and pnpm 11 from where it starts; pnpm's command, the
    /// first word no option takes - one after an option's value too, its pm passed over -
    /// reading its own shorthands and long names over the universal ones (add's e and o, pack-app's t: add -eC moves; add's
    /// and update's --workspace whole, never a start of --workspace-root; run's and exec's --parallel, its --recursive among
    /// the words it expands to, untold, as pnpm 12's global --parallel is; exec's and dlx's c alone, so add's --loc=false
    /// is its --local, no cluster), another command none of them, and its recursive, multi and m standing there read as
    /// its -r, after pm and after with's version too, whatever it is - the pnpm with starts reads the words after its
    /// version as its own (pnpm 11's with.ts, pnpm 12's with.rs), its current this one - and the first word after pnpm 11's
    /// separator (pnpm 11's add.ts,
    /// update/index.ts, packApp.ts, run.ts, exec.ts, dlx.ts, exploratory.ts RECURSIVE_CMDS, parseCliArgs.ts
    /// stripPreCommandPrefixes, index.ts resolveCommand); pnpm's own options ended where it hands the rest of its words to
    /// what it runs - pnpm 11's at test and exec, pnpm 12's at test and after what its exec runs, both after what run
    /// runs - a --dir past there its script's (parse-cli-args' getEscapeArgs, parse_boundary.rs), and read on past a
    /// command the row does not hold, which may be its own or a script it runs, the cautious side; firejail(1)'s --join=,
    /// --join-or-start=, --join-filesystem= and --bind= untold. Each row's move read by a row
    /// here, each spelling of it: deno's, bun's, nodemon's, yarn's and conda's --cwd, cargo-watch's -C and --workdir,
    /// unshare(1)'s -w and --wd and its -R and --root untold, nsenter's --root=, bwrap's --chdir in the file system it
    /// builds, untold, chpst's -/ untold, uv's and poetry's --directory, poetry's and cargo's -C, gem's -C as its first word
    /// and its build's and rebuild's (command_manager.rb's process_args, rebuild_command.rb) - build's read from where the
    /// first moved it, the last of build's own standing, its --debug, --backtrace and --traceback passed over wherever they
    /// stand (config_file.rb's handle_arguments) - never cert's --certificate or another command's (ProgramRow.Commands,
    /// GemCommandAt, DirectoryMoves.PastCommands), composer's -d and
    /// --working-dir, ctest's --test-dir, sudo's --chroot, tar's --directory, pnpm's --dir, npm's --workspace and --ws,
    /// run0's --chdir and its -u untold, emacs' -chdir, and systemd-run's --working-directory, whose unit's directory its
    /// service manager gives, untold; vitest's --root and -r, jest's --rootDir, else its --config's file's, its --projects
    /// and its --config given JSON untold, mvn's -f, by a file or itself, its -fae and -rf and its -Dfile= none, dart's and
    /// flutter's pub's -C and --directory, a C in their -D none, and Gradle's -p and --project-dir, with one dash too, its
    /// -parallel and -PpropName= none; an = between a letter and its value taken off where its program takes it (cargo's,
    /// go's, vitest's) and its value's own where it does not (dart's); and two values of a program that hands its words to
    /// what it runs untold (uv's). A program that moves itself there before it reads any other word, as its docs say
    /// (DirectoryMoves.Itself: pnpm's, git's, make's, go's, cargo's, gem's, bun's, uv's, poetry's and composer's), has every
    /// word after its name read there alone (DirectoryMoved.Command 1), wherever it moves; npm's, yarn's, conda's, tar's and
    /// the others' words are read there and where they start (none). Red where a row's move, one of its lists, its other
    /// names, whether it moves itself, or that reading is reverted.
    /// </summary>
    [Theory]
    [InlineData(new[] { "env", "-C", "/home/u/other", "../repo/up.sh" }, "/home/u/other", 3, false)]
    [InlineData(new[] { "gdb", "-d", "--args", "--cd", "/x", "prog" }, "/x", null, false)]
    [InlineData(new[] { "gdb", "--args", "prog", "--cd", "/x" }, null, null, false)]
    [InlineData(new[] { "env", "--chdir=web", "npm", "test" }, "web", 2, false)]
    [InlineData(new[] { "env", "-iCweb", "npm" }, "web", 2, false)]
    [InlineData(new[] { "env", "-C", "a", "-C", "b", "make" }, "b", 5, false)]
    [InlineData(new[] { "env", "-u", "-C", "make" }, null, null, false)]
    [InlineData(new[] { "sudo", "-D", "/srv", "make" }, "/srv", 3, false)]
    [InlineData(new[] { "sudo", "-R", "/jail", "make" }, null, 3, true)]
    [InlineData(new[] { "pkexec", "make" }, null, 1, true)]
    [InlineData(new[] { "pkexec", "--keep-cwd", "make" }, null, null, false)]
    [InlineData(new[] { "chroot", "/jail", "make" }, null, 2, true)]
    [InlineData(new[] { "find", ".", "-execdir", "make", ";" }, null, 3, true)]
    [InlineData(new[] { "find", ".", "-exec", "make", ";" }, null, null, false)]
    [InlineData(new[] { "fd", "-e", "txt", "--base-directory", "/x", "-x", "make" }, "/x", 6, false)]
    [InlineData(new[] { "git", "-C", "a", "-C", "b", "status" }, "a|b", 1, false)]
    [InlineData(new[] { "git", "commit", "-C", "HEAD" }, null, null, false)]
    [InlineData(new[] { "make", "--directory=build", "-C", "sub" }, "build|sub", 1, false)]
    [InlineData(new[] { "tar", "xCf", "out", "a.tar" }, "out", null, false)]
    [InlineData(new[] { "tar", "-xf", "a.tar", "-C", "out" }, "out", null, false)]
    [InlineData(new[] { "pnpm", "-C", "web", "test" }, "web", 1, false)]
    [InlineData(new[] { "pnpm", "-C", "web" }, "web", 1, false)]
    [InlineData(new[] { "pnpm", "--C", "web", "test" }, "web", 1, false)]
    [InlineData(new[] { "pnpm", "-dir", "web", "test" }, "web", 1, true)]
    [InlineData(new[] { "pnpm", "--di=web", "test" }, null, null, false)]
    [InlineData(new[] { "pnpm", "--d", "web", "test" }, null, null, false)]
    [InlineData(new[] { "pnpm", "--fi", "install" }, null, 1, false)]
    [InlineData(new[] { "npm", "--p", "web", "test" }, null, null, false)]
    [InlineData(new[] { "pnpm", "-rC", "web", "test" }, "web", 1, true)]
    [InlineData(new[] { "pnpm", "-Cr", "web", "test" }, "--recursive", 1, true)]
    [InlineData(new[] { "pnpm", "--workspace-r", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "-w", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--workspace-root", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "-r", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--recursive", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "-F", "web", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--filter=web", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--filter-prod", "web", "test" }, null, 1, true)]
    [InlineData(new[] { "npm", "-C", "web", "test" }, "web", null, false)]
    [InlineData(new[] { "npm", "--prefix", "web", "test" }, "web", null, false)]
    [InlineData(new[] { "npm", "-w", "web", "test" }, null, null, true)]
    [InlineData(new[] { "npm", "--workspaces", "test" }, null, null, true)]
    [InlineData(new[] { "npm", "install", "-g", "x" }, null, null, true)]
    [InlineData(new[] { "npm", "--global", "install", "x" }, null, null, true)]
    [InlineData(new[] { "npm", "--location=global", "install", "x" }, null, null, true)]
    [InlineData(new[] { "npm", "-L", "user", "install", "x" }, null, null, true)]
    [InlineData(new[] { "npm", "--location=project", "install", "x" }, null, null, false)]
    [InlineData(new[] { "pnpm", "--prefix", "web", "test" }, "web", 1, false)]
    [InlineData(new[] { "pnpm", "-prefix=web", "test" }, "web", 1, true)]
    [InlineData(new[] { "pnpm", "--dir", "a", "--prefix", "b", "test" }, "a", 1, true)]
    [InlineData(new[] { "pnpm", "--prefix", "b", "-C", "a", "test" }, "a", 1, true)]
    [InlineData(new[] { "pnpm", "--prefix", "a", "--prefix=b", "test" }, "b", 1, true)]
    [InlineData(new[] { "pnpm", "--dir", "a", "--prefix", "a", "test" }, "a", 1, false)]
    [InlineData(new[] { "pnpm", "--dir", "a", "--config.dir=b", "--dir", "a", "add", "x" }, "a", 1, true)]
    [InlineData(new[] { "pnpm", "--config.dir=b", "-Cx", "test" }, "b", 1, true)]
    [InlineData(new[] { "pnpm", "-C", "web", "-dir", "web", "test" }, "web", 1, true)]
    [InlineData(new[] { "pnpm", "--config.dir=web", "test" }, "web", 1, false)]
    [InlineData(new[] { "pnpm", "--dir", "a", "--config.dir=b", "test" }, "b", 1, true)]
    [InlineData(new[] { "pnpm", "--config.global-dir=/g", "add", "x" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--config.global=true", "add", "x" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--config.prefix=web", "test" }, null, null, false)]
    [InlineData(new[] { "pnpm", "add", "-g", "x" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--global-dir=/g", "add", "x" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--location=global", "add", "x" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--location=user", "add", "x" }, null, null, false)]
    [InlineData(new[] { "pnpm", "add", "-eC", "web", "x" }, "web", 1, false)]
    [InlineData(new[] { "pnpm", "add", "-oC", "web", "x" }, "web", 1, false)]
    [InlineData(new[] { "pnpm", "--reporter", "silent", "add", "-eC", "web", "x" }, "web", 1, false)]
    [InlineData(new[] { "pnpm", "pack-app", "-tC", "web" }, "web", 1, false)]
    [InlineData(new[] { "pnpm", "install", "--workspace" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "install", "-eC", "web" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "add", "--workspace", "lib-a" }, null, null, false)]
    [InlineData(new[] { "pnpm", "up", "--workspace" }, null, null, false)]
    [InlineData(new[] { "pnpm", "recursive", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "multi", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "-C", "web", "m", "test" }, "web", 1, true)]
    [InlineData(new[] { "pnpm", "add", "m" }, null, null, false)]
    [InlineData(new[] { "pnpm", "m", "add", "-eC", "web", "x" }, "web", 1, true)]
    [InlineData(new[] { "pnpm", "--", "add", "-eC", "web" }, null, null, false)]
    [InlineData(new[] { "pnpm", "--dir", "/x", "test", "--dir", "." }, "/x", 1, false)]
    [InlineData(new[] { "pnpm", "--prefix", "/x", "run", "build", "--dir", "." }, "/x", 1, false)]
    [InlineData(new[] { "pnpm", "-C", "/x", "exec", "--dir", ".", "tsc" }, "/x", 1, true)]
    [InlineData(new[] { "pnpm", "-C", "/x", "dlx", "create-vite", "--dir", "." }, "/x", 1, false)]
    [InlineData(new[] { "pnpx", "-C", "/x", "create-vite", "--dir", "." }, "/x", 1, false)]
    [InlineData(new[] { "pnx@9", "-C", "/x", "create-vite", "--dir", "." }, "/x", 1, false)]
    [InlineData(new[] { "pn", "--dir", "/x", "build", "--dir", "." }, ".", 1, true)]
    [InlineData(new[] { "pnpm@9", "--dir", "/x", "build", "--dir", "." }, ".", 1, true)]
    [InlineData(new[] { "pnpm", "--dir", "/x", "build", "--dir", "." }, ".", 1, true)]
    [InlineData(new[] { "pnpm", "--dir", "/x", "install", "--dir", "/x" }, "/x", 1, false)]
    [InlineData(new[] { "pnpm", "--dir", "/x", "with", "9", "install", "--dir", "." }, ".", 1, true)]
    [InlineData(new[] { "pnpm", "with", "9", "-r", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "with", "9", "-C", "web", "test" }, "web", 1, false)]
    [InlineData(new[] { "pnpm", "with", "next", "m", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "with", "9", "--filter", "web", "build" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "with", "--x", "9", "install", "test", "--dir", "web" }, "web", 1, false)]
    [InlineData(new[] { "pnpm", "--x", "with", "test", "test", "--dir", "web" }, null, null, false)]
    [InlineData(new[] { "pnpm", "with", "current", "install", "--dir", "web" }, "web", 1, false)]
    [InlineData(new[] { "pnpm", "pm", "recursive", "install" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--reporter", "silent", "m", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "recursive", "test", "--dir", "web" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "with", "current", "m", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "pm", "-C", "x", "add", "y" }, "x", 1, false)]
    [InlineData(new[] { "pnpm", "--", "recursive", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "-C", "x", "--", "m", "add", "y" }, "x", 1, true)]
    [InlineData(new[] { "pnpm", "add", "x", "--", "--dir", "/x" }, null, null, false)]
    [InlineData(new[] { "pnpm", "--no-global=false", "add", "x" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--no-global", "false", "add", "x" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--no-no-global", "add", "x" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--no-recursive=false", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--no-workspace-root=FALSE", "test" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--local=false", "add", "x" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--loc=false", "add", "x" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "run", "--parallel", "build" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--parallel", "exec", "tsc" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "run", "--paral", "build" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--paral", "exec", "tsc" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--parallel", "install" }, null, 1, true)]
    [InlineData(new[] { "pnpm", "--parallel=false", "install" }, null, 1, false)]
    [InlineData(new[] { "pnpm", "--no-workspace-root=TRUE", "test" }, null, null, false)]
    [InlineData(new[] { "pnpm", "-C", "/x", "exec", "tsc", "--dir", "." }, "/x", 1, false)]
    [InlineData(new[] { "pnpm", "--", "--dir", "/x", "test" }, null, null, false)]
    [InlineData(new[] { "pnpm", "-sC", "web", "run", "build" }, "web", 1, false)]
    [InlineData(new[] { "pnpm", "--no-global", "add", "x" }, null, null, false)]
    [InlineData(new[] { "pnpm", "--global=false", "add", "x" }, null, null, false)]
    [InlineData(new[] { "pnpm", "--local", "add", "x" }, null, null, false)]
    [InlineData(new[] { "npm", "-g", "false", "install", "x" }, null, null, false)]
    [InlineData(new[] { "pnpm", "--no-dir", "add", "x" }, "false", 1, false)]
    [InlineData(new[] { "npm", "--no-global=false", "install", "x" }, null, null, true)]
    [InlineData(new[] { "npm", "--local=false", "install", "x" }, null, null, true)]
    [InlineData(new[] { "npm", "--no-global", "install", "x" }, null, null, false)]
    [InlineData(new[] { "npm", "--workspaces=false", "test" }, null, null, false)]
    [InlineData(new[] { "npm", "--prefix", "/x", "exec", "--", "tsc", "--prefix", "." }, "/x", null, false)]
    [InlineData(new[] { "run0", "-D", "/x", "make" }, "/x", null, false)]
    [InlineData(new[] { "run0", "-i", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--login", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--lo", "make" }, null, null, true)]
    [InlineData(new[] { "firejail", "--private-cwd=/x", "make" }, "/x", null, false)]
    [InlineData(new[] { "firejail", "--private-cwd", "make" }, null, null, true)]
    [InlineData(new[] { "firejail", "--chroot=/srv", "make" }, null, null, true)]
    [InlineData(new[] { "firejail", "--private", "make" }, null, null, false)]
    [InlineData(new[] { "firejail", "--private=/h", "make" }, null, null, false)]
    [InlineData(new[] { "firejail", "--overlay", "make" }, null, null, true)]
    [InlineData(new[] { "firejail", "--overlay-tmpfs", "make" }, null, null, true)]
    [InlineData(new[] { "firejail", "--overlay-named=box", "make" }, null, null, true)]
    [InlineData(new[] { "go", "-C", "web", "test", "./..." }, "web", 1, false)]
    [InlineData(new[] { "cmake", "-E", "chdir", "build", "ninja" }, null, null, true)]
    [InlineData(new[] { "systemd-run", "make" }, null, null, true)]
    [InlineData(new[] { "ruby", "-C", "lib", "run.rb" }, "lib", null, false)]
    [InlineData(new[] { "gdb", "-cd", "/x", "prog" }, "/x", null, false)]
    [InlineData(new[] { "emacs", "--chdir=/x", "--batch" }, "/x", null, false)]
    [InlineData(new[] { "make", "test" }, null, null, false)]
    [InlineData(new[] { "env", "-C" }, null, null, false)]
    [InlineData(new[] { "env", "--chdir" }, null, null, false)]
    [InlineData(new[] { "sudo", "-D" }, null, null, false)]
    [InlineData(new[] { "sudo", "--chdir" }, null, null, false)]
    [InlineData(new[] { "env", "-iC" }, null, null, false)]
    [InlineData(new[] { "nsenter", "-t", "1", "-w", "./serve.sh" }, null, null, true)]
    [InlineData(new[] { "nsenter", "-t", "1", "-w/srv", "make" }, "/srv", null, false)]
    [InlineData(new[] { "nsenter", "-t", "1", "--wd=/srv", "make" }, "/srv", null, false)]
    [InlineData(new[] { "nsenter", "-t", "1", "--wd", "make" }, null, null, true)]
    [InlineData(new[] { "nsenter", "-t", "1", "-r", "make" }, null, null, true)]
    [InlineData(new[] { "nsenter", "-t", "1", "-m", "make" }, null, null, true)]
    [InlineData(new[] { "nsenter", "-t", "1", "-mw/srv", "make" }, null, null, true)]
    [InlineData(new[] { "nsenter", "-t", "1", "-a", "make" }, null, null, true)]
    [InlineData(new[] { "nsenter", "-t", "1", "-n", "make" }, null, null, false)]
    [InlineData(new[] { "nsenter", "-t", "1", "-W", "make" }, null, null, true)]
    [InlineData(new[] { "nsenter", "-t", "1", "-W/srv", "make" }, null, null, true)]
    [InlineData(new[] { "nsenter", "-t", "1", "--wdns=/srv", "make" }, null, null, true)]
    [InlineData(new[] { "nsenter", "-t", "1", "--wdn", "make" }, null, null, true)]
    [InlineData(new[] { "nsenter", "-t", "1", "--mount", "make" }, null, null, true)]
    [InlineData(new[] { "nsenter", "-t", "1", "--all", "make" }, null, null, true)]
    [InlineData(new[] { "daemonize", "/usr/bin/make" }, "/", null, false)]
    [InlineData(new[] { "daemonize", "-c", "/srv", "/usr/bin/make" }, "/srv", null, false)]
    [InlineData(new[] { "daemonize", "-ac/srv", "/usr/bin/make" }, "/srv", null, false)]
    [InlineData(new[] { "run0", "--property=WorkingDirectory=/srv", "make" }, "/srv", null, false)]
    [InlineData(new[] { "run0", "--property", "WorkingDirectory=/srv", "make" }, "/srv", null, false)]
    [InlineData(new[] { "run0", "--property=RootDirectory=/jail", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--property=BindPaths=/a:/b", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--property=WorkingDirectory=-/srv", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--property=CPUQuota=50%", "make" }, null, null, false)]
    [InlineData(new[] { "run0", "--machine=box", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--user", "svc", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--user=svc", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--property=RootImage=/var/lib/images/app.raw", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--property=RootEphemeral=yes", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--property=RootMStack=/var/lib/mstacks/app.mstack", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--property=BindReadOnlyPaths=/etc/ssl/certs", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--property=MountImages=/var/lib/images/data.raw:/srv/data", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--property=ExtensionImages=/var/lib/extensions/ext.raw", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--property=ExtensionDirectories=/var/lib/extensions/ext", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--property=TemporaryFileSystem=/var:ro", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--property=PrivateTmp=yes", "make" }, null, null, true)]
    [InlineData(new[] { "run0", "--property=ProtectHome=read-only", "make" }, null, null, true)]
    [InlineData(new[] { "npm", "-prefix", "web", "test" }, "web", null, false)]
    [InlineData(new[] { "npm", "-prefi", "web", "test" }, "web", null, false)]
    [InlineData(new[] { "npm", "--C", "web", "test" }, "web", null, false)]
    [InlineData(new[] { "npm", "---prefix=web", "test" }, "web", null, false)]
    [InlineData(new[] { "npm", "--w", "web", "test" }, null, null, true)]
    [InlineData(new[] { "npm", "-workspaces", "test" }, null, null, true)]
    [InlineData(new[] { "npm", "--wC", "web", "test" }, "web", null, true)]
    [InlineData(new[] { "npm", "---C", "web", "test" }, "web", null, false)]
    [InlineData(new[] { "npm", "--gC", "web", "test" }, "web", null, true)]
    [InlineData(new[] { "npm", "-gC=web", "test" }, "web", null, true)]
    [InlineData(new[] { "npm", "-Cg", "web", "test" }, "--global", null, true)]
    [InlineData(new[] { "npm", "-Cweb", "test" }, null, null, false)]
    [InlineData(new[] { "firejail", "--join=box", "make" }, null, null, true)]
    [InlineData(new[] { "firejail", "--join-or-start=box", "make" }, null, null, true)]
    [InlineData(new[] { "firejail", "--join-filesystem=1", "make" }, null, null, true)]
    [InlineData(new[] { "firejail", "--bind=/a,/b", "make" }, null, null, true)]
    [InlineData(new[] { "deno", "task", "--cwd", "web", "build" }, "web", null, false)]
    [InlineData(new[] { "bun", "--cwd", "web", "run", "test" }, "web", 1, false)]
    [InlineData(new[] { "nodemon", "--cwd", "web", "app.js" }, "web", null, false)]
    [InlineData(new[] { "cargo-watch", "-C", "web", "-x", "test" }, "web", null, false)]
    [InlineData(new[] { "cargo-watch", "--workdir", "web", "-x", "test" }, "web", null, false)]
    [InlineData(new[] { "unshare", "-w", "/srv", "make" }, "/srv", null, false)]
    [InlineData(new[] { "unshare", "--wd=/srv", "make" }, "/srv", null, false)]
    [InlineData(new[] { "unshare", "-R", "/jail", "make" }, null, null, true)]
    [InlineData(new[] { "unshare", "--root=/jail", "make" }, null, null, true)]
    [InlineData(new[] { "nsenter", "-t", "1", "--root=/jail", "make" }, null, null, true)]
    [InlineData(new[] { "bwrap", "--chdir", "/srv", "make" }, "/srv", null, true)]
    [InlineData(new[] { "chpst", "-/", "/jail", "make" }, null, null, true)]
    [InlineData(new[] { "uv", "--directory", "web", "run", "pytest" }, "web", 1, false)]
    [InlineData(new[] { "uvx", "--directory", "web", "ruff" }, "web", 1, false)]
    [InlineData(new[] { "uvw", "--directory", "web", "run", "pytest" }, "web", 1, false)]
    [InlineData(new[] { "poetry", "-C", "web", "run", "pytest" }, "web", 1, false)]
    [InlineData(new[] { "poetry", "--directory", "web", "run", "pytest" }, "web", 1, false)]
    [InlineData(new[] { "conda", "run", "--cwd", "web", "pytest" }, "web", null, false)]
    [InlineData(new[] { "gem", "build", "-C", "web", "x.gemspec" }, "web", 1, false)]
    [InlineData(new[] { "gem", "rebuild", "-C", "web", "x", "1.0" }, "web", 1, false)]
    [InlineData(new[] { "gem", "-C", "web", "build", "x.gemspec" }, "web", 1, false)]
    [InlineData(new[] { "gem", "cert", "-C", "x.pem", "../k.pem" }, null, null, false)]
    [InlineData(new[] { "gem", "install", "-C", "web", "x" }, null, null, false)]
    [InlineData(new[] { "gem", "-C", "web", "build", "-C", "api", "x.gemspec" }, "web|api", 1, false)]
    [InlineData(new[] { "gem", "build", "-C", "a", "-C", "b", "x.gemspec" }, "b", 1, false)]
    [InlineData(new[] { "gem", "-C", "web", "build", "-C", "a", "-C", "b", "x.gemspec" }, "web|b", 1, false)]
    [InlineData(new[] { "gem", "--debug", "-C", "web", "build", "x.gemspec" }, "web", 1, false)]
    [InlineData(new[] { "gem", "-C", "web", "--backtrace", "build", "-C", "api", "x.gemspec" }, "web|api", 1, false)]
    [InlineData(new[] { "gem", "--traceback", "-C", "web", "build", "x.gemspec" }, "web", 1, false)]
    [InlineData(new[] { "gem", "-C", "--debug", "web", "build", "x.gemspec" }, "web", 1, false)]
    [InlineData(new[] { "gem", "build", "-C", "--backtrace", "web", "x.gemspec" }, "web", 1, false)]
    [InlineData(new[] { "gem", "--traceback", "cert", "-C", "x.pem", "../k.pem" }, null, null, false)]
    [InlineData(new[] { "composer", "-d", "web", "install" }, "web", 1, false)]
    [InlineData(new[] { "composer", "--working-dir=web", "install" }, "web", 1, false)]
    [InlineData(new[] { "./composer.phar", "-d", "web", "install" }, "web", 1, false)]
    [InlineData(new[] { "ctest", "--test-dir", "build" }, "build", null, false)]
    [InlineData(new[] { "yarn", "--cwd", "web", "test" }, "web", null, false)]
    [InlineData(new[] { "yarnpkg", "--cwd", "web", "test" }, "web", null, false)]
    [InlineData(new[] { "yarn", "--cwd", "web", "run", "x", "--", "--cwd", "lib" }, "web", null, false)]
    [InlineData(new[] { "cargo", "-C", "web", "test" }, "web", 1, false)]
    [InlineData(new[] { "sudo", "--chroot", "/jail", "make" }, null, 3, true)]
    [InlineData(new[] { "tar", "-xf", "a.tar", "--directory", "out" }, "out", null, false)]
    [InlineData(new[] { "tar", "-xf", "a.tar", "--directory=out" }, "out", null, false)]
    [InlineData(new[] { "pnpm", "--dir", "web", "test" }, "web", 1, false)]
    [InlineData(new[] { "npm", "--workspace", "web", "test" }, null, null, true)]
    [InlineData(new[] { "npm", "--ws", "test" }, null, null, true)]
    [InlineData(new[] { "run0", "--chdir=/x", "make" }, "/x", null, false)]
    [InlineData(new[] { "run0", "-u", "svc", "make" }, null, null, true)]
    [InlineData(new[] { "emacs", "-chdir", "/x", "--batch" }, "/x", null, false)]
    [InlineData(new[] { "systemd-run", "--working-directory=/srv", "make" }, "/srv", null, true)]
    [InlineData(new[] { "vitest", "run", "--root", "web", "--config", "x.ts" }, "web", null, false)]
    [InlineData(new[] { "vitest", "-r", "web", "run" }, "web", null, false)]
    [InlineData(new[] { "vitest", "-r=web", "run" }, "web", null, false)]
    [InlineData(new[] { "vitest", "-tfor", "run" }, null, null, false)]
    [InlineData(new[] { "vitest", "--config", "web/x.ts", "run" }, null, null, false)]
    [InlineData(new[] { "jest", "--rootDir", "web" }, "web", null, false)]
    [InlineData(new[] { "jest", "--root-dir=web" }, "web", null, false)]
    [InlineData(new[] { "jest", "--config", "web/jest.config.js" }, "web/jest.config.js", null, false)]
    [InlineData(new[] { "jest", "-c=web/jest.config.js", "--rootDir", "lib" }, "lib", null, false)]
    [InlineData(new[] { "jest", "--rootDir", "lib", "--rootDir", "web" }, "web", null, true)]
    [InlineData(new[] { "jest", "--config", "a/x.js", "--config", "b/x.js" }, "a/x.js", null, true)]
    [InlineData(new[] { "jest", "--config", "{\"rootDir\":\"/x\"}" }, "{\"rootDir\":\"/x\"}", null, true)]
    [InlineData(new[] { "jest", "--projects", "web", "lib" }, null, null, true)]
    [InlineData(new[] { "mvn", "-f", "web/pom.xml", "install" }, "web/pom.xml", null, false)]
    [InlineData(new[] { "mvn", "-fweb", "install" }, "web", null, false)]
    [InlineData(new[] { "mvnw", "-f=web", "install" }, "web", null, false)]
    [InlineData(new[] { "mvn", "--file", "web", "install", "-fae" }, "web", null, false)]
    [InlineData(new[] { "mvn", "-file", "web", "install", "-rf", "lib" }, "web", null, false)]
    [InlineData(new[] { "mvn", "install:install-file", "-Dfile=../x.jar" }, null, null, false)]
    [InlineData(new[] { "mvn", "-f", "a", "-f", "b", "install" }, "a", null, true)]
    [InlineData(new[] { "dart", "pub", "-C", "web", "get" }, "web", null, false)]
    [InlineData(new[] { "dart", "pub", "--directory=web", "get" }, "web", null, false)]
    [InlineData(new[] { "dart", "pub", "-C=web", "get" }, "=web", null, false)]
    [InlineData(new[] { "dart", "-DCI=true", "run", "x.dart" }, null, null, false)]
    [InlineData(new[] { "flutter", "pub", "get", "-C", "web" }, "web", null, false)]
    [InlineData(new[] { "flutter", "pub", "get", "--directory", "web" }, "web", null, false)]
    [InlineData(new[] { "gradle", "-p", "web", "build" }, "web", null, false)]
    [InlineData(new[] { "gradlew", "-p=web", "build" }, "web", null, false)]
    [InlineData(new[] { "gradle", "-project-dir", "web", "build" }, "web", null, false)]
    [InlineData(new[] { "gradle", "--project-dir=web", "-parallel", "build" }, "web", null, false)]
    [InlineData(new[] { "gradle", "-PpropName=x", "build" }, null, null, false)]
    [InlineData(new[] { "pytest", "--rootdir", "web" }, null, null, false)]
    [InlineData(new[] { "cargo", "-C=web", "test" }, "web", 1, false)]
    [InlineData(new[] { "cargo-watch", "-C=web", "-x", "test" }, "web", null, false)]
    [InlineData(new[] { "go", "-C=web", "test" }, "web", 1, false)]
    [InlineData(new[] { "go", "--C", "web", "test" }, "web", 1, false)]
    [InlineData(new[] { "uv", "--directory", "web", "run", "x", "--directory", "." }, ".", 1, true)]
    [InlineData(new[] { "yarn", "--cwd", "web", "run", "x", "--cwd", "." }, "web", null, false)]
    [InlineData(new[] { "poetry", "-C", "web", "run", "tool", "-C", "." }, ".", 1, true)]
    [InlineData(new[] { "conda", "run", "--cwd", "web", "tool", "--cwd", "." }, ".", null, true)]
    [InlineData(new[] { "composer", "-d", "web", "exec", "tool", "-d", "." }, ".", 1, true)]
    [InlineData(new[] { "dart", "pub", "-C", "web", "run", "tool", "-C", "." }, ".", null, true)]
    [InlineData(new[] { "flutter", "pub", "-C", "web", "run", "tool", "-C", "." }, ".", null, true)]
    [InlineData(new[] { "vitest", "--root", "web", "run", "--root", "." }, ".", null, true)]
    [InlineData(new[] { "gradle", "-p", "web", "build", "-p", "." }, ".", null, true)]
    [InlineData(new[] { "go", "-C", "web", "run", "./tool", "-C", "." }, ".", 1, true)]
    [InlineData(new[] { "cargo", "-C", "web", "run", "-C", "." }, ".", 1, true)]
    public void TheDirectoryAProgramMovesItsCommandTo_IsReadAsItsDocsSay(string[] words, string? values, int? command, bool untold)
    {
        var moved = ProgramTable.DirectoryOf(ProgramTable.RowOf(words[0])!, words, out _);

        Assert.Equal(values, moved.Values.Count == 0 ? null : string.Join('|', moved.Values));
        Assert.Equal(command, moved.Command);
        Assert.Equal(untold, (moved.Untold ?? moved.Selected?.Said) is not null);
    }

    /// <summary>
    /// The words gem takes out of its own before it reads any (DirectoryMoves.TakenOut) leave each word that moves it where it
    /// stands among all: those its place was read from, and the directories among them. Red where one is said by where it
    /// stands among those left (DirectoryMoved.Among).
    /// </summary>
    [Fact]
    public void TheWordsThatMoveGem_AreSaidWhereTheyStandAmongAllOfItsWords()
    {
        var moved = ProgramTable.DirectoryOf(ProgramTable.RowOf("gem")!, ["gem", "-C", "--debug", "web", "build", "-C", "--backtrace", "api", "x.gemspec"], out _);

        Assert.Equal<int>([1, 3, 5, 7], moved.Moving.Order());
        Assert.Equal(["web", "api"], moved.Values);
        Assert.Equal<int>([3, 7], moved.Words);
    }

    /// <summary>
    /// The words a program takes out of its own before it reads any (DirectoryMoves.TakenOut) are read by none of what reads
    /// them: the word that chooses what gem does, the operands and the values of a program's options, and the word that hands
    /// it code are found among the words left, each said where it stands among all - and none past the word that cuts them
    /// (DirectoryMoves.Cut: gem's --), which a program that cuts none reads on past. Red where one reads the words taken out,
    /// or cut, too (ProgramTable.WordsLeft), or says a place among those left.
    /// </summary>
    [Fact]
    public void TheWordsAProgramTakesOut_AreReadByNoneOfWhatReadsItsWords()
    {
        var gem = ProgramTable.RowOf("gem")!;
        var syntax = ProgramTable.SyntaxAt(gem, ["gem", "--debug", "-C", "--backtrace", "web", "{x}", "y"]);
        var cut = gem with { Commands = null, LongValued = ["--file"], CodeOptions = ["-e"], EndsOptions = ["--"] };
        var valued = cut with { Moves = gem.Moves! with { Cut = null } };
        var (operands, values) = ProgramTable.Operands(valued, ["--file"], ["gem", "--file", "--debug", "web", "x"]);
        var beyond = ProgramTable.SyntaxAt(gem, ["gem", "-C", "web", "--", "{x}", "y"]);
        var (before, given) = ProgramTable.Operands(cut, ["--file"], ["gem", "--file", "web", "x", "--", "y"]);

        Assert.Equal<int>([5], Enumerable.Range(0, 7).Where(syntax.At));
        Assert.Equal<int>([4], operands);
        Assert.Equal([(3, "web")], values);
        Assert.Equal("-e", ProgramTable.HandsCode(valued, ["gem", "--file", "--debug", "--", "-e", "x"]));
        Assert.DoesNotContain(Enumerable.Range(0, 6), index => beyond.At(index));
        Assert.Equal<int>([3], before);
        Assert.Equal([(2, "web")], given);
        Assert.Null(ProgramTable.HandsCode(cut, ["gem", "--file", "--debug", "--", "-e", "x"]));
    }

    /// <summary>
    /// A move read from some of a program's words names each by where it stands among all (DirectoryMoved.Among): its values,
    /// the words its place was read from, the word of the home it gives and those that choose its workspace's packages. Red
    /// where any of them is left as it was read.
    /// </summary>
    [Fact]
    public void EveryWordAMoveNames_IsSaidAmongAllOfTheProgramsWords()
    {
        var moved = (DirectoryMoved.None with
        {
            Values = ["web"],
            Words = [2],
            Moving = [1, 2],
            Home = ("/h", 3),
            Selected = new WorkspacesSelected { Named = ["a"], Words = [4, 5] },
        }).Among([0, 2, 3, 5, 8, 9]);

        Assert.Equal<int>([3], moved.Words);
        Assert.Equal<int>([2, 3], moved.Moving);
        Assert.Equal(("/h", 5), moved.Home);
        Assert.Equal<int>([8, 9], moved.Selected!.Words);
    }

    /// <summary>
    /// The workspace pnpm runs its command in each package of, where none of its words names it, is sought as each version's
    /// sources say (ProgramTable.DirectoryOf, DirectoryMoves.Workspace, MovesRead.Command), the word that names the command
    /// kept: pnpm 11's commands marked recursiveByDefault (cmd/index.ts recursiveByDefaultCommands) - its audit and
    /// patch-commit among them, which pnpm 12 does not run so - beside pnpm 12's recursive_by_default (commands.rs) - its it
    /// and install-test, which pnpm 11 does not - either version's seeking it; each by every name it takes, after its own
    /// options, a move's among them, and pnpm 11's separator; its list, ls, ll and la only at the workspace's own project
    /// (WorkspaceSought.AtItsRoot), in both versions; and none for a command that runs in its own project alone (test,
    /// run, add, exec's program), where -r, --filter, -w or -g run it elsewhere already, each its own rule, untold, or where
    /// --ignore-workspace runs it outside any workspace - set by its whole name, before its command or after it, but
    /// neither its --no- spelling, which unsets it, nor a start of its name, which nopt reads as it only where no other
    /// option starts so (--ignore-works, which --ignore-workspace-root-check starts too); its --no-no- spelling, which
    /// pnpm 11's nopt reads as set and pnpm 12's clap as no flag of its own, seeks one as pnpm 12 reads it, the cautious
    /// side (pnpm 11's alone: EachOfPnpmsReadings_SeeksTheWorkspaceAsItsOwn). Red where
    /// a version's list, a command's reading, the reading of --ignore-workspace or the merge of the versions is reverted.
    /// </summary>
    [Theory]
    [InlineData(new[] { "pnpm", "install" }, "install", false)]
    [InlineData(new[] { "pnpm", "i" }, "i", false)]
    [InlineData(new[] { "pnpm", "ci" }, "ci", false)]
    [InlineData(new[] { "pnpm", "dedupe" }, "dedupe", false)]
    [InlineData(new[] { "pnpm", "why", "lodash" }, "why", false)]
    [InlineData(new[] { "pnpm", "peers", "check" }, "peers", false)]
    [InlineData(new[] { "pnpm", "audit" }, "audit", false)]
    [InlineData(new[] { "pnpm", "with", "9", "install" }, "install", false)]
    [InlineData(new[] { "pnpm", "with", "--x", "9", "install" }, "install", false)]
    [InlineData(new[] { "pnpm", "--x", "with", "install", "test" }, "install", false)]
    [InlineData(new[] { "pnpm", "patch-commit", "dir" }, "patch-commit", false)]
    [InlineData(new[] { "pnpm", "it" }, "it", false)]
    [InlineData(new[] { "pnpm", "install-test" }, "install-test", false)]
    [InlineData(new[] { "pnpm", "list" }, "list", true)]
    [InlineData(new[] { "pnpm", "ls", "--depth", "0" }, "ls", true)]
    [InlineData(new[] { "pnpm", "la" }, "la", true)]
    [InlineData(new[] { "pnpm", "--reporter", "silent", "install" }, "install", false)]
    [InlineData(new[] { "pnpm", "-C", "web", "install" }, "install", false)]
    [InlineData(new[] { "pnpm", "--", "install" }, "install", false)]
    [InlineData(new[] { "pnpm", "install", "--no-ignore-workspace" }, "install", false)]
    [InlineData(new[] { "pnpm", "install", "--ignore-works" }, "install", false)]
    [InlineData(new[] { "pnpm", "install", "--ignore-workspace" }, null, false)]
    [InlineData(new[] { "pnpm", "--ignore-workspace", "install" }, null, false)]
    [InlineData(new[] { "pnpm", "install", "--no-no-ignore-workspace" }, "install", false)]
    [InlineData(new[] { "pnpm", "list", "--ignore-workspace" }, null, false)]
    [InlineData(new[] { "pnpm", "-r", "install" }, null, false)]
    [InlineData(new[] { "pnpm", "install", "--filter", "web" }, null, false)]
    [InlineData(new[] { "pnpm", "-w", "install" }, null, false)]
    [InlineData(new[] { "pnpm", "-g", "list" }, null, false)]
    [InlineData(new[] { "pnpm", "test" }, null, false)]
    [InlineData(new[] { "pnpm", "run", "install" }, null, false)]
    [InlineData(new[] { "pnpm", "add", "lodash" }, null, false)]
    [InlineData(new[] { "pnpm", "exec", "install" }, null, false)]
    [InlineData(new[] { "pn", "install" }, "install", false)]
    [InlineData(new[] { "pnpx", "install" }, null, false)]
    public void TheWorkspacePnpmRunsItsCommandIn_IsSoughtAsEachVersionsSourcesSay(string[] words, string? command, bool atItsRoot)
    {
        var moved = ProgramTable.DirectoryOf(ProgramTable.RowOf(words[0])!, words, out _);

        Assert.Equal((command, atItsRoot, (string?)null), (moved.Workspace?.Command, moved.Workspace?.AtItsRoot ?? false, moved.Workspace?.Found));
    }

    /// <summary>
    /// How each of pnpm's readings seeks the workspace is read as its own (ProgramTable.MovesRead, ProgramTable.Agreed):
    /// pnpm 11's alone - nopt's, which takes a start of an option's name for it where no other of its options starts so -
    /// keeps its install out of a workspace only where a word sets --ignore-workspace by its whole name, its dashes and any
    /// count of no- before it, so its --ignore-works, which its --ignore-workspace-root-check starts too, seeks one, as its
    /// --no-ignore-workspace, which unsets it, does; and where one reading runs a command so only in the workspace's own
    /// project and another wherever it reads its words, it is read as running so wherever, the cautious side. Red where a
    /// start of the name, or a --no-no- spelling, is read otherwise, or where the merge keeps one reading's alone.
    /// </summary>
    [Fact]
    public void EachOfPnpmsReadings_SeeksTheWorkspaceAsItsOwn()
    {
        var pnpm = ProgramTable.RowOf("pnpm")!;
        var eleven = pnpm with { AlsoReadBy = null };
        var twelve = pnpm.AlsoReadBy!;
        var anywhere = pnpm with { AlsoReadBy = twelve with { Moves = twelve.Moves with { Workspace = twelve.Moves.Workspace! with { AtItsRoot = [] } } } };

        string? Seeks(string word) => ProgramTable.DirectoryOf(eleven, ["pnpm", "install", word], out _).Workspace?.Command;

        Assert.Equal("install", Seeks("--ignore-works"));
        Assert.Equal("install", Seeks("--no-ignore-workspace"));
        Assert.Null(Seeks("--ignore-workspace"));
        Assert.Null(Seeks("---ignore-workspace"));
        Assert.Null(Seeks("--no-no-ignore-workspace"));
        Assert.True(ProgramTable.DirectoryOf(eleven, ["pnpm", "list"], out _).Workspace?.AtItsRoot);
        Assert.False(ProgramTable.DirectoryOf(anywhere, ["pnpm", "list"], out _).Workspace?.AtItsRoot);
    }

    /// <summary>
    /// A start of a nopt shorthand's name is that shorthand only where its program takes a start of a name at all
    /// (ProgramRow.Abbreviated): pnpm 11's --loc=false, which starts its local, is --no-global false - --global set - as
    /// nopt reads it, and names nothing read taking no start, as whether a word names an option by its whole name reads it.
    /// Red where a shorthand's start is read whatever its program takes (ProgramTable's AnyDashes).
    /// </summary>
    [Fact]
    public void AStartOfAShorthandsName_IsNoWholeName_WhereItsProgramTakesNoStart()
    {
        var pnpm = ProgramTable.RowOf("pnpm")! with { AlsoReadBy = null };

        Assert.Equal(
            [["--global"], []],
            new[] { pnpm, pnpm with { Abbreviated = false } }.Select(row => ProgramTable.Named(row, ["--global"], "--loc=false", null).Select(named => named.Option).ToArray()));
    }

    /// <summary>
    /// Each of pnpm's readings reads the words after with's version, whatever it is, as pnpm's own command line, for the
    /// pnpm of that version with starts is handed them and reads them so - pnpm 11's with.ts spawnPnpm, pnpm 12's with.rs
    /// spawn_pnpm, neither moving it from where this one started - and with current runs them in this one
    /// (stripPreCommandPrefixes, PreCommandPrefixes): their -r untold, their -C a move, their install seeking the
    /// workspace; and where a word between with and its version may be an option's value, the word after it may stand as
    /// the command too, the cautious side. Red where either reading ends pnpm's options at with's version
    /// (ProgramTable.Commanded, VerbEnds.Resumes).
    /// </summary>
    [Fact]
    public void EachOfPnpmsReadings_ReadsTheWordsAfterWithsVersionAsPnpmsOwn()
    {
        var pnpm = ProgramTable.RowOf("pnpm")!;
        var eleven = pnpm with { AlsoReadBy = null };
        var twelve = pnpm.AlsoReadBy!.Of(eleven);

        foreach (var reading in new[] { eleven, twelve })
        {
            Assert.NotNull(ProgramTable.DirectoryOf(reading, ["pnpm", "with", "9", "-r", "test"], out _).Untold);
            Assert.Equal("web", string.Join('|', ProgramTable.DirectoryOf(reading, ["pnpm", "with", "9", "-C", "web", "test"], out _).Values));
            Assert.Equal("install", ProgramTable.DirectoryOf(reading, ["pnpm", "with", "9", "install"], out _).Workspace?.Command);
            Assert.Equal("install", ProgramTable.DirectoryOf(reading, ["pnpm", "with", "current", "install"], out _).Workspace?.Command);
            Assert.Null(ProgramTable.DirectoryOf(reading, ["pnpm", "with", "9", "install", "--ignore-workspace"], out _).Workspace);
        }

        Assert.Equal("install", ProgramTable.DirectoryOf(eleven, ["pnpm", "with", "--x", "9", "install"], out _).Workspace?.Command);
    }

    /// <summary>
    /// pnpm 11 reads its run by either name its run.ts gives it, run and run-script (exec/commands/src/run.ts' commandNames;
    /// cmd/index.ts gives each name run's shorthands and reads it as run, getCommandFullName): its options end at the
    /// script's name, the words after it the script's - run-script's --dir there no move of pnpm's, as run's is not. Red
    /// where run-script is read as a command of no verb of its own (ProgramRow.Verbs).
    /// </summary>
    [Fact]
    public void PnpmElevensRunScript_IsReadAsItsRun()
    {
        var eleven = ProgramTable.RowOf("pnpm")! with { AlsoReadBy = null };

        Assert.Equal(
            [string.Empty, string.Empty],
            new[] { "run", "run-script" }.Select(command => string.Join('|', ProgramTable.DirectoryOf(eleven, ["pnpm", command, "build", "--dir", "/x"], out _).Values)));
    }

    /// <summary>
    /// The word that surely stands as pnpm's command - which a reader of the scripts it runs takes for its command - is the
    /// one both its readings read so (ProgramTable.CommandOf, ProgramTable.Commanded): past its pm and past with's version,
    /// whatever it is, and an option's value; none where a word an option may take stands before it, where its m stands
    /// as its -r, where nothing stands after with's version, or where its readings name different words (pnpm 11 reads
    /// the first word after its separator, pnpm 12 none). Red where an unsure reading, its aliases, a resumed name or
    /// either reading is passed over.
    /// </summary>
    [Theory]
    [InlineData(new[] { "pnpm", "test" }, 1)]
    [InlineData(new[] { "pnpm", "run", "build" }, 1)]
    [InlineData(new[] { "pnpm", "pm", "test" }, 2)]
    [InlineData(new[] { "pnpm", "with", "current", "test" }, 3)]
    [InlineData(new[] { "pnpm", "with", "9", "-C", "web", "test" }, 5)]
    [InlineData(new[] { "pnpm", "-C", "web", "test" }, 3)]
    [InlineData(new[] { "pnpm", "--x", "test" }, null)]
    [InlineData(new[] { "pnpm", "with", "--x", "9", "install", "test" }, null)]
    [InlineData(new[] { "pnpm", "m", "test" }, null)]
    [InlineData(new[] { "pnpm", "with", "9" }, null)]
    [InlineData(new[] { "pnpm", "--", "test" }, null)]
    [InlineData(new[] { "pn", "test" }, 1)]
    [InlineData(new[] { "pnpx", "test" }, null)]
    [InlineData(new[] { "PNX.cmd", "-C", "web", "test" }, null)]
    public void ThePnpmCommand_IsTheWordEachOfItsReadingsSaysStandsSo(string[] words, int? command)
        => Assert.Equal(command, ProgramTable.CommandOf(ProgramTable.RowOf("pnpm")!, words));

    /// <summary>
    /// A name of a program's that runs one of its commands (ProgramRow.NamedCommands: pnpm's pnpx and pnx, its dlx) has that
    /// command stand at the name, read as that command reads the program's words: its options to the name of what it runs
    /// (pnpx's dlx), none at a command that ends them at itself (test), all of them, by the command's own options, at one
    /// that reads them all (add's --workspace, its own), and a command that resumes has its name passed over so the word
    /// after it stands (with's version) - no word of the name's own standing there. Each read here by a row given such
    /// names, pnpm's one reading alone. Red where the name is read as the program's own, or any of those ends is read as
    /// another.
    /// </summary>
    [Fact]
    public void ANameThatRunsACommand_ReadsItsWordsAsThatCommandDoes()
    {
        var named = ProgramTable.RowOf("pnpm")! with
        {
            AlsoReadBy = null,
            NamedCommands = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["pnt"] = "test", ["pna"] = "add", ["pnw"] = "with",
            },
        };

        string? Moved(params string[] words)
            => ProgramTable.DirectoryOf(named, words, out _) is { Values.Count: > 0 } moved ? string.Join('|', moved.Values) : null;

        Assert.Null(Moved("pnt", "--dir", "/x"));
        Assert.Equal("/x", Moved("pna", "lodash", "--dir", "/x"));
        Assert.Null(ProgramTable.DirectoryOf(named, ["pna", "--workspace", "lib-a"], out _).Untold);
        Assert.Equal(4, ProgramTable.CommandOf(named, ["pnw", "9", "-C", "web", "test"]));
        Assert.Null(ProgramTable.CommandOf(named, ["pna", "lodash"]));
    }

    /// <summary>
    /// Where a command ends its program's options is read once, for a word standing as the command and a name that runs it
    /// alike (ProgramTable.Commanded's Stands): a command whose end no reading names reads every option to the last word,
    /// the cautious side - by the name that runs it as by the word. Red where the name's reading ends them at the name.
    /// </summary>
    [Fact]
    public void ACommandWhoseEndNoReadingNames_ReadsEveryOption_ByTheNameThatRunsItToo()
    {
        var pnpm = ProgramTable.RowOf("pnpm")! with { AlsoReadBy = null };
        var verbs = pnpm.Verbs!;
        var unnamed = (VerbEnds)int.MaxValue;
        var row = pnpm with
        {
            Verbs = verbs with { Each = [.. verbs.Each.Select(verb => verb.Names.Contains("test") ? verb with { Ends = unnamed } : verb)] },
            NamedCommands = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["pnt"] = "test" },
        };

        Assert.False(Enum.IsDefined(unnamed));
        Assert.Equal(3, ProgramTable.Commanded(row, ["pnt", "--dir", "/x"]).End);
        Assert.Equal(4, ProgramTable.Commanded(row, ["pnpm", "test", "--dir", "/x"]).End);
    }

    /// <summary>
    /// Each of pnpm's readings tells its own command as its own parser reads it (ProgramTable.CommandOf on a reading
    /// alone): pnpm 11 the first word after its separator, nopt's remain[0], pnpm 12 none. Red where the word after the
    /// separator is not told.
    /// </summary>
    [Fact]
    public void EachOfPnpmsReadings_TellsTheCommandAfterItsSeparatorAsItsOwn()
    {
        var pnpm = ProgramTable.RowOf("pnpm")!;
        var eleven = pnpm with { AlsoReadBy = null };

        Assert.Equal(2, ProgramTable.CommandOf(eleven, ["pnpm", "--", "test"]));
        Assert.Null(ProgramTable.CommandOf(pnpm.AlsoReadBy!.Of(eleven), ["pnpm", "--", "test"]));
    }

    /// <summary>
    /// The account's home a program runs its command in is read as its docs say (run0(1)): its --empower and --area= run it
    /// as the account that starts it, which is not root, so in that account's home where no -D/--chdir names a directory.
    /// Red where either option is unread, or read where a directory is named (ProgramTable.DirectoryOf,
    /// DirectoryMoves.InAccountHome).
    /// </summary>
    [Theory]
    [InlineData(new[] { "run0", "--empower", "make" }, true, null)]
    [InlineData(new[] { "run0", "--area=work", "make" }, true, null)]
    [InlineData(new[] { "run0", "--area", "work", "make" }, true, null)]
    [InlineData(new[] { "run0", "--empower", "-D", "/x", "make" }, false, "/x")]
    [InlineData(new[] { "run0", "make" }, false, null)]
    public void TheAccountsHomeAProgramRunsItsCommandIn_IsReadAsItsDocsSay(string[] words, bool accountHome, string? values)
    {
        var moved = ProgramTable.DirectoryOf(ProgramTable.RowOf(words[0])!, words, out _);

        Assert.Equal((accountHome, values), (moved.AccountHome, moved.Values.Count == 0 ? null : string.Join('|', moved.Values)));
    }

    /// <summary>
    /// The home a program gives its command is read as its docs say (firejail(1), firejail's main.c): firejail's
    /// --private=dir, the last given, from where it starts whatever else moves it - beside its --private-cwd=dir, before
    /// or after it - a place the command writes, never a move of its own; its --private alone, an empty home thrown away,
    /// and its --private-home=list, which copies into one, name none. Red where the option is unread, read as a move, or an
    /// earlier home kept (ProgramTable.DirectoryOf, DirectoryMoves.Homes).
    /// </summary>
    [Theory]
    [InlineData(new[] { "firejail", "--private=/h", "make" }, "/h", 1, null)]
    [InlineData(new[] { "firejail", "--private=/a", "--private=/b", "make" }, "/b", 2, null)]
    [InlineData(new[] { "firejail", "--private=/h", "--private-cwd=/w", "make" }, "/h", 1, "/w")]
    [InlineData(new[] { "firejail", "--private-cwd=/w", "--private=h", "make" }, "h", 2, "/w")]
    [InlineData(new[] { "firejail", "--private", "make" }, null, null, null)]
    [InlineData(new[] { "firejail", "--private-home=x", "make" }, null, null, null)]
    public void TheHomeAProgramGivesItsCommand_IsReadAsItsDocsSay(string[] words, string? home, int? at, string? values)
    {
        var moved = ProgramTable.DirectoryOf(ProgramTable.RowOf(words[0])!, words, out _);

        Assert.Equal((home, at), moved.Home is { } given ? ((string?)given.Value, (int?)given.At) : ((string?)null, (int?)null));
        Assert.Equal(values, moved.Values.Count == 0 ? null : string.Join('|', moved.Values));
        Assert.Null(moved.Untold);
        Assert.Equal(home is not null || values is not null, moved.Moves);
    }

    /// <summary>
    /// A program two versions of which read its words moves its command as either moves it (ProgramTable.Agreed, by
    /// DirectoryMoved.Moves), each version whose lists hold no --private= taking no start of a name, so reading that word
    /// as nothing, not as a start of its --private-cwd: a home one version gives it and the other none is kept, the same
    /// home told, and a home one
    /// reads where the other reads that word as the directory untold, naming both places, and so are two homes beside the
    /// same directory, and a home beside the account's home and the same home alone. Red where a move naming no directory - a home alone - is read as none, or two places as one.
    /// </summary>
    [Fact]
    public void AProgramTwoVersionsRead_MovesItsCommandAsEitherMovesIt()
    {
        var firejail = ProgramTable.RowOf("firejail")!;
        var moves = firejail.Moves!;

        var homeAlone = Read(new(moves with { Homes = [] }) { Abbreviated = false }, "--private=/h");
        var same = Read(new(moves), "--private=/h");
        var apart = Read(new(moves with { Options = ["--private-cwd=", "--private="], Homes = [] }), "--private=/h");
        var homesApart = Read(new(moves with { Homes = ["--private-cwd="] }) { Abbreviated = false }, "--private=/a", "--private-cwd=/b");
        var accountApart = Read(new(moves with { InAccountHome = ["--noprofile"] }), "--private=/h", "--noprofile");

        Assert.Equal<(string?, string?, bool)>(("/h", null, true), (homeAlone.Home?.Value, homeAlone.Untold, homeAlone.Moves));
        Assert.Equal<(string?, string?)>(("/h", null), (same.Home?.Value, same.Untold));
        Assert.Equal("in the home '/h' as one of its versions reads its words and in '/h' as another does", apart.Untold);
        Assert.Equal(
            "in '/b' and the home '/a' as one of its versions reads its words and in '/b' and the home '/b' as another does",
            homesApart.Untold);
        Assert.Equal(
            "in the home '/h' as one of its versions reads its words and in the home '/h' and the home of the account that starts it as another does",
            accountApart.Untold);

        DirectoryMoved Read(VersionReading other, params string[] words)
            => ProgramTable.DirectoryOf(firejail with { AlsoReadBy = other }, ["firejail", .. words, "make"], out _);
    }

    /// <summary>
    /// Where one of pnpm's versions moves its command and seeks the workspace from there and the other only seeks it from
    /// where it starts, the untold place says each: pnpm 11 reads --config.dir=web as its --dir, pnpm 12 as a setting
    /// nothing reads, and both run their install in each package of a workspace (DirectoryMoved.Place). Red where a
    /// version that only seeks a workspace is said as no place.
    /// </summary>
    [Fact]
    public void AVersionThatOnlySeeksAWorkspace_IsSaidSeekingItWhereItStarts()
        => Assert.Equal(
            "in 'web' and each package of the workspace its install seeks from there as one of its versions reads its words and in each package of the "
                + "workspace its install seeks from where it starts as another does",
            ProgramTable.DirectoryOf(ProgramTable.RowOf("pnpm")!, ["pnpm", "--config.dir=web", "install"], out _).Untold);

    /// <summary>
    /// Each word of pnpm's is looked at a fixed number of times where its command, its moves and where its own options end
    /// are read (ProgramTable.Commanded, DirectoryOf): the work grows with its words and no faster - its options before its
    /// command, its pm and with current passed over, its run's options before the script, and the script's after it.
    /// </summary>
    [Fact]
    public void WherePnpmsOwnOptionsEnd_IsReadInWorkLinearInItsWords()
    {
        var pnpm = ProgramTable.RowOf("pnpm")!;

        LinearWork.Holds(
            count =>
            {
                var pairs = Enumerable.Range(0, count).SelectMany(_ => new[] { "-C", "/x" }).ToList();
                string[] words = ["pnpm", .. pairs, "pm", "with", "current", "run", .. pairs, "build", .. Enumerable.Repeat("--dir", count)];

                return () =>
                {
                    var moved = ProgramTable.DirectoryOf(pnpm, words, out _);

                    Assert.Equal<(string, bool)>(("/x", false), (string.Join('|', moved.Values), moved.Untold is not null));
                };
            },
            16,
            "pnpm's words");
    }

    /// <summary>
    /// Every list of options a row's moves hold is one the readers of its words ask the row's spelling of
    /// (DirectoryMoves.Lists): each list the move's two records declare - read off the records themselves, so a list added
    /// to either is counted here - stands among the lists of each row that moves its command, so none is read by the
    /// reading of what an option says alone, which no word would ever reach (run0's --empower, --area and --property were
    /// so); the values its Chosen options are given (DirectoryUntold.ChosenBy) name no option, and are no such list, nor do
    /// the names of the subcommands whose own options move it too (DirectoryMoves.PastCommands), and the words taken out of
    /// its own before any is read (DirectoryMoves.TakenOut) are none by then - and the options of how it seeks a workspace (WorkspaceRecursion.Ignoring: pnpm's --ignore-workspace). Red where
    /// a list is left out of Lists.
    /// </summary>
    [Fact]
    public void EveryListOfAMovesOptions_IsOneItsReadersAsk()
    {
        var declared = typeof(DirectoryMoves).GetProperties().Concat(typeof(DirectoryUntold).GetProperties())
            .Where(property => property.PropertyType == typeof(IReadOnlyList<string>)
                && property.Name is not (nameof(DirectoryUntold.ChosenBy) or nameof(DirectoryMoves.PastCommands) or nameof(DirectoryMoves.TakenOut)))
            .ToList();
        var unasked = new List<string>();

        foreach (var row in ProgramTable.Rows.Where(row => row.Moves is not null))
        {
            foreach (var property in declared)
            {
                object? holder = property.DeclaringType == typeof(DirectoryMoves) ? row.Moves : row.Moves!.Untold;

                if (holder is not null && property.GetValue(holder) is IReadOnlyList<string> { Count: > 0 } list
                    && !row.Moves!.Lists.Any(asked => ReferenceEquals(asked, list)))
                {
                    unasked.Add($"{row.Names[0]}: {property.DeclaringType!.Name}.{property.Name}");
                }
            }

            // The one list of options of how it seeks a workspace: those that run it outside any.
            if (row.Moves!.Workspace is { Ignoring: { Count: > 0 } ignoring } && !row.Moves.Lists.Any(asked => ReferenceEquals(asked, ignoring)))
            {
                unasked.Add($"{row.Names[0]}: {nameof(WorkspaceRecursion)}.{nameof(WorkspaceRecursion.Ignoring)}");
            }
        }

        // The records are read: every list they hold today is among those counted, a list added later with them.
        Assert.Superset(
            new HashSet<string>(["Options", "Yielding", "Homes", "InAccountHome", "By", "Kept", "Settings", "Chosen"], StringComparer.Ordinal),
            declared.Select(property => property.Name).ToHashSet(StringComparer.Ordinal));
        Assert.Empty(unasked);
    }

    /// <summary>
    /// A word naming whole a long option a row's lists spell is that option, never a start of a longer one, as every parser
    /// of a program here takes an exact name before an abbreviation (getopt_long, nopt, git's parse-options): read off the
    /// row's own lists (ProgramRow.SpellsWhole), each option its row reads - its code options, its options of an optional
    /// value and of a value, its long names, its code values' options, its subcommands' options and those that choose what
    /// runs, its start's options and markers and its move's lists - against each longer one its name starts, through the
    /// one reading of a word (ProgramTable.Named): nsenter's --wd beside --wdns, firejail's --private (its --private=) beside
    /// --private-cwd and --overlay beside --overlay-tmpfs, npm's --workspace beside --workspaces, gdb's -ex beside -exec,
    /// read with two dashes where its row reads a long option of one dash so, each pair named by its row's first name
    /// (npm's, npx); a family (spelt ending in '*') is no whole name, nor is an option taken glued alone ever started. Red
    /// where a name a list spells whole is read as a start of another; nsenter's --wd=/srv, then read as a start of
    /// --wdns too, untold, is a row of
    /// TheDirectoryAProgramMovesItsCommandTo_IsReadAsItsDocsSay.
    /// </summary>
    [Fact]
    public void ALongOptionWhoseNameStartsAnother_IsReadWholeFirst()
    {
        var pairs = new HashSet<string>(StringComparer.Ordinal);
        var started = new List<string>();

        foreach (var row in ProgramTable.Rows)
        {
            var spelt = row.Spellings
                .Where(option => option.Length > 2 && option[0] == '-' && option[^1] != '*')
                .Distinct(StringComparer.Ordinal)
                .ToList();

            foreach (var option in spelt)
            {
                var word = Long(row, option[^1] == '=' ? option[..^1] : option);

                foreach (var longer in spelt.Where(other => other[^1] != '=' && Long(row, other).Length > word.Length && Long(row, other).StartsWith(word, StringComparison.Ordinal)))
                {
                    pairs.Add($"{row.Names[0]} {word} {longer}");

                    if (ProgramTable.Named(row, [longer], word, "x").Any())
                    {
                        started.Add($"{row.Names[0]} {word} as {longer}");
                    }
                }
            }
        }

        // The pairs the lists hold today are among those read, any added later with them.
        Assert.Superset(
            new HashSet<string>(
                [
                    "nsenter --wd --wdns", "firejail --private --private-cwd", "firejail --overlay --overlay-tmpfs", "npx --workspace --workspaces",
                    "npx --ca --call", "gdb --ex --exec", "gdb --batch --batch-silent", "julia --compile --compiled-modules",
                    "julia --sysimage --sysimage-native-code", "lldb --one-line --one-line-before-file", "git --to --to-cmd", "git --cc --cc-cmd",
                    "git --config --config-env", "fd --exec --exec-batch", "pnpm --filter --filter-prod", "rsync --exclude --exclude-from",
                    "wsl --distribution --distribution-id", "sudo --login --login-class",
                ],
                StringComparer.Ordinal),
            pairs);
        Assert.Empty(started);

        // A long option of one dash as a word names it where its row reads one as a long option first, or its options as nopt does: with two.
        static string Long(ProgramRow row, string option)
            => option[1] != '-' && row.OneDash is OneDashWord.LongFirst or OneDashWord.AnyDashes ? $"-{option}" : option;
    }

    /// <summary>
    /// A dashed word is read once, by its program's own grammar alone (ProgramTable.Named): a single letter of a program that
    /// reads a word of one dash as a cluster by its cluster (git's -C), a long option of one that reads one as a long option
    /// first by that reading (gdb's --cd), and every dashed word of one that reads its options as nopt does by nopt's order
    /// (npm's --prefix) - never by getopt's whole name and abbreviation besides, which named git's and gdb's options twice and
    /// took pnpm's --di=web and npm's --p, clusters nopt reads, for the --dir and --prefix they start; and a flag by any of
    /// them takes no value (ProgramRow.Flags: pnpm 12's -r never the word after it). Red where a word is read by a second
    /// grammar beside its program's, or a flag given the word after it.
    /// </summary>
    [Fact]
    public void ADashedWord_IsReadOnceByItsProgramsOwnGrammar()
    {
        var npm = ProgramTable.RowOf("npm")!;
        var pnpm = ProgramTable.RowOf("pnpm")!;

        Assert.Equal<(string, string?, bool)>([("-C", "a", true)], Read(ProgramTable.RowOf("git")!, ["-C"], "-C", "a"));
        Assert.Equal<(string, string?, bool)>([("--cd", "/x", true)], Read(ProgramTable.RowOf("gdb")!, ["--cd"], "--cd", "/x"));
        Assert.Equal<(string, string?, bool)>([("--prefix", "web", true)], Read(npm, ["--prefix", "-C"], "--prefix", "web"));
        Assert.Empty(Read(ProgramTable.RowOf("pnpm")!, ["--dir", "-C"], "--di=web", "test"));
        Assert.Empty(Read(npm, ["--prefix", "-C"], "--p", "web"));
        Assert.Equal<(string, string?, bool)>([("-r", null, false)], Read(pnpm.AlsoReadBy!.Of(pnpm), ["-r"], "-r", "web"));

        static List<(string Option, string? Value, bool Next)> Read(ProgramRow row, IReadOnlyList<string> options, string word, string next)
            => [.. ProgramTable.Named(row, options, word, next)];
    }

    /// <summary>
    /// A program read as nopt reads its options holds each of its single-letter shorthands (ProgramRow.Shorthands), its own
    /// or one of its commands' (ProgramRow.Readings: pnpm's -c, its exec's and dlx's), each expanded to the long option
    /// beside it in each list of the row that holds it, a flag where it is one (ProgramRow.Flags), so a cluster naming any
    /// short option of its lists is read as nopt expands it - as the long one it names. Red where a row's short option is
    /// no shorthand of it, or one whose expansion its list does not hold or reads otherwise, which a cluster naming it would
    /// leave unread or read apart from it.
    /// </summary>
    [Fact]
    public void EveryShortOptionOfARowReadAsNoptReadsIt_IsOneOfItsShorthands()
    {
        var rows = ProgramTable.Rows.Where(row => row.OneDash == OneDashWord.AnyDashes).ToList();
        var missing = rows
            .SelectMany(row => new[] { row.CodeOptions }.Concat(row.Moves?.Lists ?? [])
                .SelectMany(list => list
                    .Where(option => option.Length == 2 && option[0] == '-' && !Expands(row, list, option))
                    .Select(option => $"{row.Names[0]} {option}")))
            .ToList();

        Assert.NotEmpty(rows);
        Assert.Empty(missing);

        static bool Expands(ProgramRow row, IReadOnlyList<string> list, string option)
            => row.Readings.Any(reading => reading.Shorthands.TryGetValue(option[1..], out var expanded)
                && expanded.Split(' ')[0].Split('=')[0] is var named
                && list.Contains(named, StringComparer.Ordinal)
                && row.IsFlag(option) == row.IsFlag(named));
    }

    /// <summary>
    /// How an option is spelt is read once, by its row, for where its value stands as for the code it hands: a word of one
    /// dash its program reads as one option whole is no cluster ending at the option's letter, so the word after it is no
    /// value of it (emacs' -qx); one its program reads as a long option first names that option however much of its name
    /// it spells, one dash or two, its value the next word (gdb's -eval-comm); and a start of a long option's name names it
    /// but where it is one of the row's own options that only starts so (git's --to). Red where the place of an option's
    /// value is read by a reading of its own, the row's reading of a word of one dash passed over, or an abbreviation
    /// checked otherwise.
    /// </summary>
    [Fact]
    public void AnOptionsSpelling_IsReadOnceByItsRow_ForWhereItsValueStandsAsForTheCodeItHands()
    {
        var emacs = ProgramTable.RowOf("emacs")! with { CodeValues = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["-x"] = ["exec"] } };
        var gdb = ProgramTable.RowOf("gdb")! with { CodeValues = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["--eval-command"] = ["shell"] } };
        var git = ProgramTable.RowOf("git")! with { CodeValues = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["--to-cmd"] = ["x"] }, Commands = null };

        Assert.Equal((false, false), (ProgramTable.SyntaxAt(emacs, ["emacs", "-qx", "f"]).At(2), ProgramTable.HandsAnywhere(emacs, "-qx", "exec")));
        Assert.Equal((true, true), (ProgramTable.SyntaxAt(emacs, ["emacs", "-x", "f"]).At(2), ProgramTable.HandsAnywhere(emacs, "-x", "exec")));
        Assert.Equal((true, true, true), (ProgramTable.SyntaxAt(gdb, ["gdb", "-eval-comm", "x"]).At(2), ProgramTable.SyntaxAt(gdb, ["gdb", "--eval-c", "x"]).At(2), ProgramTable.HandsAnywhere(gdb, "-eval-comm", "shell ls")));
        Assert.Equal((false, false), (ProgramTable.SyntaxAt(gdb, ["gdb", "-nx", "x"]).At(2), ProgramTable.HandsAnywhere(gdb, "-eval-comm", "print 1")));
        Assert.Equal((false, true), (ProgramTable.SyntaxAt(git, ["git", "--to", "x"]).At(2), ProgramTable.SyntaxAt(git, ["git", "--to-c", "x"]).At(2)));
    }

    /// <summary>
    /// A program that runs code or a command only by its options reads what stands where it reads its own syntax by its row:
    /// tar's first word, a cluster, a code option's letter among it running code; git's subcommand, past its own options,
    /// one it names running one; the action of its submodule, bisect or hook, its first word that is no option, foreach and
    /// run running one; each word of its config; the value of the option of each subcommand that names what it runs - merge's,
    /// pull's and rebase's -s and --strategy, cherry-pick's and revert's --strategy (their -s a sign-off, no such option),
    /// difftool's and mergetool's -t and --tool, web--browse's -b, --browser, -t, --tool, -c and --config - a person's word
    /// there running none; and the word after one that takes a code option's value from the next one, any word there. Plain
    /// where it reads none. Red where a place is not read, or a word read as running code where it runs none.
    /// </summary>
    [Fact]
    public void AProgramsOwnSyntax_IsWhereItsRowReadsIt()
    {
        var git = ProgramTable.RowOf("git")!;
        var tar = ProgramTable.RowOf("tar")!;
        var scp = ProgramTable.RowOf("scp")!;

        Assert.Equal("1", Places(tar, ["tar", "xf", "a.tar"]));
        Assert.Equal("3", Places(git, ["git", "-C", "/src", "log"]));
        Assert.Equal(string.Empty, Places(tar, ["tar", "-xf", "a.tar"]));
        Assert.Equal(string.Empty, Places(git, ["git", "--version"]));
        Assert.Equal("1 3", Places(git, ["git", "submodule", "--quiet", "update", "x"]));
        Assert.Equal("1 2", Places(git, ["git", "bisect", "run", "make"]));
        Assert.Equal("1 2", Places(git, ["git", "hook", "run", "pre-commit"]));
        Assert.Equal("1 2 3", Places(git, ["git", "config", "core.pager", "less"]));
        Assert.Equal("1 3", Places(git, ["git", "merge", "-s", "ours", "main"]));
        Assert.Equal("1 3", Places(git, ["git", "rebase", "--strat", "x", "main"]));
        Assert.Equal("1 3", Places(git, ["git", "difftool", "--tool", "meld"]));
        Assert.Equal("1 3 5", Places(git, ["git", "web--browse", "-b", "w3m", "-c", "web.b", "u"]));
        Assert.Equal("1 3 5", Places(git, ["git", "web--browse", "--browser", "w3m", "--config", "web.b", "u"]));
        Assert.Equal("1 3 5", Places(git, ["git", "web--browse", "-t", "w3m", "--tool", "lynx", "u"]));
        Assert.Equal("1 3", Places(git, ["git", "pull", "-s", "ours", "origin"]));
        Assert.Equal("1 3", Places(git, ["git", "pull", "--strategy", "ours", "origin"]));
        Assert.Equal("1 3", Places(git, ["git", "cherry-pick", "--strategy", "ours", "HEAD"]));
        Assert.Equal("1", Places(git, ["git", "cherry-pick", "-s", "HEAD"]));
        Assert.Equal("1 3", Places(git, ["git", "revert", "--strategy", "ours", "HEAD"]));
        Assert.Equal("1", Places(git, ["git", "revert", "-s", "HEAD"]));
        Assert.Equal("1 3", Places(git, ["git", "mergetool", "-t", "meld"]));
        Assert.Equal("1 3", Places(git, ["git", "mergetool", "--tool", "meld"]));
        Assert.Equal("1 3", Places(git, ["git", "submodule--helper", "--quiet", "foreach", "x"]));
        Assert.Equal("1", Places(git, ["git", "log", "-s", "x"]));
        Assert.Equal("2", Places(scp, ["scp", "-qo", "Port=22", "a", "h:b"]));
        Assert.Equal("2", Places(tar, ["tar", "--checkpoint-act", "dot", "-xf", "a.tar"]));
        Assert.Equal(string.Empty, Places(scp, ["scp", "-io", "key", "a", "h:b"]));

        var subcommand = ProgramTable.SyntaxAt(git, ["git", "{x}", "y"]);
        var action = ProgramTable.SyntaxAt(git, ["git", "submodule", "{x}", "y"]);
        var strategy = ProgramTable.SyntaxAt(git, ["git", "merge", "-s", "{x}"]);
        var checkpoint = ProgramTable.SyntaxAt(tar, ["tar", "--checkpoint-action", "{x}"]);
        var cluster = ProgramTable.SyntaxAt(tar, ["tar", "{x}"]);

        Assert.Equal((true, false, true, false), (cluster.RunsCodeAt(1, "xIf"), cluster.RunsCodeAt(1, "xzf"), subcommand.RunsCodeAt(1, "rebase"), subcommand.RunsCodeAt(1, "log")));
        Assert.Equal((true, true, false), (subcommand.RunsCodeAt(1, "config"), action.RunsCodeAt(2, "foreach"), action.RunsCodeAt(2, "status")));
        Assert.Equal((false, true, true), (strategy.RunsCodeAt(3, "ours"), checkpoint.RunsCodeAt(2, "exec=sh"), checkpoint.RunsCodeAt(2, "dot")));

        static string Places(ProgramRow row, string[] words)
        {
            var places = ProgramTable.SyntaxAt(row, words);

            return string.Join(' ', Enumerable.Range(0, words.Length).Where(places.At));
        }
    }

    /// <summary>
    /// Under a wrapper whose own words it does not read, a program's code options are read wherever they stand - its own and
    /// any of its subcommands' - and a first word it reads as a cluster of them, and an assignment of its own that hands it
    /// code (make's, expanded, or naming a variable that hands code by its value); constant in the words.
    /// </summary>
    [Fact]
    public void AProgramsCodeOptions_AreReadAnywhere_WhereNoPlaceCanBeTold()
    {
        var git = ProgramTable.RowOf("git")!;

        Assert.Equal(
            (true, true, true, false, false),
            (ProgramTable.HandsAnywhere(git, "-c", "x=y"), ProgramTable.HandsAnywhere(git, "foreach", null), ProgramTable.HandsAnywhere(git, "filter-branch", null),
             ProgramTable.HandsAnywhere(git, "status", null), ProgramTable.HandsAnywhere(ProgramTable.RowOf("scp")!, "-o", "Port=22")));
        Assert.Equal((true, false), (ProgramTable.Bundles(ProgramTable.RowOf("tar")!, "cFf"), ProgramTable.Bundles(git, "cFf")));

        var make = ProgramTable.RowOf("make")!;

        Assert.Equal(
            (true, true, false),
            (ProgramTable.HandsAnywhere(make, "X=$(shell id)", null), ProgramTable.HandsAnywhere(make, "GIT_SSH_COMMAND=ssh", null), ProgramTable.HandsAnywhere(make, "PAGER=less", null)));
    }

    /// <summary>
    /// A variable a program's words assign (make's <c>NAME=value</c>) or give its command (env's pairs) is read as the table
    /// of variables reads its value where the words are a command's own - <c>PAGER=less</c> hands none, a command line ssh
    /// reads hands code - and by its name alone where the words are those a variable's value gives a program
    /// (<see cref="ProgramTable.HandsCodeByName"/>): any variable the table holds hands code, its value unread, so that
    /// reading goes one level deep. Red where either reading takes the other's place.
    /// </summary>
    [Fact]
    public void AVariableTheWordsAssign_IsReadByItsValue_OrByItsNameAloneInAVariablesValue()
    {
        var env = ProgramTable.RowOf("env")!;
        var make = ProgramTable.RowOf("make")!;

        Assert.Equal<(string?, string?)>(
            (null, "PAGER=less"),
            (ProgramTable.HandsCode(env, ["env", "PAGER=less", "make"]), ProgramTable.HandsCodeByName(env, ["env", "PAGER=less", "make"])));
        Assert.Equal<(string?, string?)>(
            (null, "PAGER=less"),
            (ProgramTable.HandsCode(make, ["make", "PAGER=less"]), ProgramTable.HandsCodeByName(make, ["make", "PAGER=less"])));
        Assert.Equal<(string?, string?)>(
            ("GIT_SSH_COMMAND=ssh", "GIT_SSH_COMMAND=ssh"),
            (ProgramTable.HandsCode(make, ["make", "GIT_SSH_COMMAND=ssh"]), ProgramTable.HandsCodeByName(make, ["make", "GIT_SSH_COMMAND=ssh"])));
        Assert.Equal<(string?, string?)>((null, null), (ProgramTable.HandsCode(make, ["make", "CC=gcc"]), ProgramTable.HandsCodeByName(make, ["make", "CC=gcc"])));
    }

    /// <summary>
    /// A test command's program is read by its name as the one reading of a program's name reads it: by its path or its
    /// name, Windows' program ends and trailing dots gone, in any case; a file of another end - a script named after the
    /// program - is another program, and so is the program with its version after it.
    /// </summary>
    [Fact]
    public void ATestCommandsProgram_IsReadByItsName_AsWindowsReachesIt()
        => Assert.Equal(
            (true, true, true, true, false, false),
            (ProgramTable.IsNamed("npm.cmd", "npm"), ProgramTable.IsNamed("C:\\Program Files\\nodejs\\NODE.EXE.", "node"),
             ProgramTable.IsNamed("/usr/bin/dotnet", "dotnet"), ProgramTable.IsNamed("composer.phar", "composer.phar"),
             ProgramTable.IsNamed("dart.sh", "dart"), ProgramTable.IsNamed("ctest3", "ctest")));

    /// <summary>Each word a program's code options are read from is looked at once: the work grows with its words and no faster, past its subcommand too.</summary>
    [Fact]
    public void TheWordThatHandsAProgramCode_IsReadInWorkLinearInItsWords()
    {
        var git = ProgramTable.RowOf("git")!;
        var tar = ProgramTable.RowOf("tar")!;

        LinearWork.Holds(
            count => () => Assert.Null(ProgramTable.HandsCode(git, ["git", .. Enumerable.Repeat("-p", count), "rebase", .. Enumerable.Repeat("--onto=x", count)])),
            16,
            "git's words");
        LinearWork.Holds(count => () => Assert.Null(ProgramTable.HandsCode(tar, ["tar", "xf", .. Enumerable.Repeat("--checkpoint=1", count)])), 16, "tar's words");
    }

    /// <summary>Each word of a wrapper's is looked at once: the work grows with its words and no faster.</summary>
    [Fact]
    public void WhereAWrappersCommandBegins_IsReadInWorkLinearInItsWords()
    {
        LinearWork.Holds(
            count =>
            {
                string[] words = ["env", .. Enumerable.Repeat("-i", count), .. Enumerable.Range(0, count).Select(at => $"A{at}=1"), "make"];
                return () =>
                {
                    var start = CommandAt(words);

                    Assert.Equal<(bool, int?, bool?, int?)>((true, words.Length - 1, true, count), (start.Read, start.Index, start.Handed?.Cleared, start.Handed?.Set.Count));
                };
            },
            16,
            "a wrapper's options and variables");
        LinearWork.Holds(
            count =>
            {
                string[] words = ["find", .. Enumerable.Repeat("-print", count), "-exec", "rm", "{}", ";"];
                return () => Assert.Equal(CommandStart.At(count + 2), CommandAt(words));
            },
            16,
            "find's words");
    }
}
