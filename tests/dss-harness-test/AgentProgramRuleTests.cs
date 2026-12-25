using DssHarness.Core.Agents.Policy;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The one judgment of the program an agent's run_program call names: never a shell, by any way one is reached, nor a
/// program that only starts another, git or this tool; and which file it is that is started.
/// </summary>
public sealed class AgentProgramRuleTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dh-program-").FullName;
    private readonly string _tree;
    private readonly string _installed;

    /// <summary>A tree an agent writes, and a directory of installed programs beside it.</summary>
    public AgentProgramRuleTests()
    {
        _tree = Directory.CreateDirectory(Path.Combine(_root, "tree")).FullName;
        _installed = Directory.CreateDirectory(Path.Combine(_root, "installed")).FullName;
    }

    /// <summary>Takes both away.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>
    /// Each program refused whatever this machine has installed, by its name in any case, by a path and with an ending: a
    /// shell, a program that starts another or hands its words to a shell, git and this tool.
    /// </summary>
    [Theory]
    [InlineData("sh", Shell)]
    [InlineData("bash", Shell)]
    [InlineData("zsh", Shell)]
    [InlineData("dash", Shell)]
    [InlineData("fish", Shell)]
    [InlineData("nu", Shell)]
    [InlineData("cmd", Shell)]
    [InlineData("CMD.EXE", Shell)]
    [InlineData("powershell", Shell)]
    [InlineData("pwsh", Shell)]
    [InlineData("/bin/bash", Shell)]
    [InlineData("wsl", Launcher)]
    [InlineData("ssh", Launcher)]
    [InlineData("env", Launcher, "python", "x.py")]
    [InlineData("xargs", Launcher, "rm")]
    [InlineData("nohup", Launcher, "python")]
    [InlineData("sudo", Launcher, "python")]
    [InlineData("busybox", Launcher, "ls")]
    [InlineData("docker", Launcher, "run", "x")]
    [InlineData("watch", Launcher, "ls")]
    [InlineData("find", Launcher, ".", "-exec", "rm", "{}", ";")]
    [InlineData("fd", Launcher, "-x", "rm")]
    [InlineData("env", Launcher)]
    [InlineData("git", "is git, whose history git_history reads, and the harness commits your work itself", "status")]
    [InlineData("git-upload-pack", "is git, whose history git_history reads, and the harness commits your work itself")]
    [InlineData("dssharness", "is this tool, whose verbs harness_read runs and whose legs measure, list_tests, build_leg and run_runner run", "legs")]
    public void ANamedProgram_IsRefused(string program, string why, params string[] arguments)
        => Assert.Equal(new ProgramJudged(null, $"'{program}' {why}"), Judge(program, arguments));

    /// <summary>
    /// A program whose verb or option starts another its words do not tell, by whatever words stand before it, is refused naming it - as is a
    /// program that is nothing else, those the table of programs holds no row of among them, and GNU's by a package
    /// manager's name for it.
    /// </summary>
    [Theory]
    [InlineData("uv", "run", "--directory", "d", "run", "pytest")]
    [InlineData("npm", "run", "run", "lint")]
    [InlineData("yarn", "lint", "lint")]
    [InlineData("npx", "npx", "-c", "ls | wc")]
    [InlineData("npx", "npx", "ls | wc")]
    [InlineData("uv", "run", "run", "https://example.com/x.py")]
    [InlineData("uv", "run", "run", "-")]
    [InlineData("uv", "run", "--offline", "run", "pytest")]
    [InlineData("bundle", "exec", "exec", "ls | wc")]
    [InlineData("cmake", "-E env", "-E", "env", "PATH=x", "python")]
    [InlineData("cmake", "-E chdir", "-E", "chdir", "d", "python")]
    [InlineData("poetry", "shell", "shell")]
    [InlineData("gcc", "-fplugin=x.so", "-fplugin=x.so", "a.c")]
    [InlineData("gcc-13", "-wrapper", "-wrapper", "x", "a.c")]
    [InlineData("clang++", "-load", "-Xclang", "-load", "-Xclang", "x.so", "a.cc")]
    [InlineData("clang", "@args", "@args")]
    [InlineData("rustc", "-Clinker=x", "-Clinker=x", "a.rs")]
    [InlineData("rustc", "linker=x", "-C", "linker=x", "a.rs")]
    [InlineData("javac", "-J-XX:OnError=x", "-J-XX:OnError=x", "A.java")]
    [InlineData("clang-tidy", "--load=x.so", "--load=x.so", "a.cc")]
    [InlineData("meson", "--wrapper=x", "test", "--wrapper=x")]
    [InlineData("deno", "task", "task", "build")]
    [InlineData("go", "generate", "generate", "./...")]
    [InlineData("split", "--filter=any line", "--filter=any line", "file")]
    [InlineData("split", "--filt", "--filt", "any line", "file")]
    [InlineData("gsplit", "--filter=x", "--filter=x")]
    [InlineData("sort", "--compress-program=x", "--compress-program=x", "file")]
    [InlineData("zip", "-TT", "-T", "-TT", "cmd", "a.zip")]
    [InlineData("zip", "-rTT", "-rTT", "any line", "a.zip", "f")]
    [InlineData("npm", "--prefix", "--prefix", "install", "run", "evil")]
    [InlineData("pnpm", "-C", "-C", "install", "run", "evil")]
    [InlineData("yarn", "--cwd", "--cwd", "install", "run", "evil")]
    [InlineData("bun", "evil", "evil")]
    [InlineData("composer", "evil", "evil")]
    [InlineData("composer", "run-scr", "run-scr", "x")]
    [InlineData("gcc", "--prefix=.temp/", "--prefix=.temp/", "x.c")]
    [InlineData("clang", "--gcc-toolchain=.temp/t", "--gcc-toolchain=.temp/t", "x.c")]
    [InlineData("mvn", "exec:3.1.0:exec", "exec:3.1.0:exec")]
    [InlineData("mvn", "org.codehaus.mojo:exec-maven-plugin:3.1.0:exec", "org.codehaus.mojo:exec-maven-plugin:3.1.0:exec")]
    [InlineData("go", "-vettool=.temp/x", "vet", "-vettool=.temp/x")]
    [InlineData("arch", "-arm64", "-arm64", "sh", "-c", "ls")]
    [InlineData("conhost.exe", "powershell", "powershell", "-Command", "ls")]
    [InlineData("ncat", "-c", "-c", "ls")]
    [InlineData("socat", "EXEC:ls", "EXEC:ls", "-")]
    [InlineData("hyperfine", "a line", "a line")]
    [InlineData("toybox", "sh", "sh")]
    public void AProgramThatStartsAnother_IsRefusedNamingTheWord(string program, string word, params string[] arguments)
        => Assert.Equal(
            new ProgramJudged(null, $"'{program}' starts, or may start, another program by its word '{word}', and which cannot be told from the call: name that program itself, or run a runner config.json declares with run_runner"),
            Judge(program, arguments));

    /// <summary>
    /// A program the words of another tell it starts is judged as the one the call names is, its options among it, through
    /// every program that starts one in turn: run where it does its own work, refused with why where it does not.
    /// </summary>
    [Theory]
    [InlineData("uv", "run", null, "run", "pytest", "-k", "x")]
    [InlineData("uv", "run", "'pytest' is given 'sh', which is a shell, and", "run", "pytest", "sh")]
    [InlineData("uv", "run", null, "run", "--with", "x", "python", "a.py")]
    [InlineData("uv", "run", null, "run", "-m", "pytest")]
    [InlineData("uv", "run", null, "run", "a.py")]
    [InlineData("uv", "tool run", null, "tool", "run", "ruff", "check")]
    [InlineData("uvx", "uvx", null, "ruff@0.6", "check")]
    [InlineData("cmake", "-E env", null, "-E", "env", "python", "a.py")]
    [InlineData("bundle", "exec", null, "exec", "rspec")]
    [InlineData("dotnet", "tool run", null, "tool", "run", "x")]
    [InlineData("uv", "run", "'git' is git, whose history", "run", "git", "push")]
    [InlineData("uv", "run", "'bash' is a shell, and", "run", "bash", "x.sh")]
    [InlineData("uv", "run", "'env' starts another program or hands", "run", "env", "sh")]
    [InlineData("uv", "run", "'sort' starts, or may start, another program by its word '--compress-program=x'", "run", "sort", "--compress-program=x")]
    [InlineData("uv", "run", "'find' starts another program or hands", "run", "find", ".", "-exec", "x", ";")]
    [InlineData("uv", "run", "'npx' starts, or may start, another program by its word 'npx'", "run", "npx", "-c", "x")]
    [InlineData("uv", "run", "'git' is git, whose history", "run", "uv", "run", "git")]
    [InlineData("uvx", "uvx", "'bash' is a shell, and", "--from", "x", "bash@1")]
    [InlineData("cmake", "-E env", "'git' is git, whose history", "-E", "env", "git", "commit", "-m", "x")]
    [InlineData("cmake", "-E env", "'env' starts another program or hands", "-E", "env", "env", "-Ssh -c 'a | b'")]
    [InlineData("dotnet", "dnx", "'pwsh' is a shell, and", "dnx", "pwsh@7")]
    [InlineData("R", "CMD", "'sh' is a shell, and", "CMD", "sh", ".temp/x")]
    [InlineData("R", "CMD", "'git' is git, whose history", "CMD", "git", "push")]
    [InlineData("uv", "run", "there is no program at './none'", "run", "./none")]
    public void AProgramAnotherStarts_IsJudgedAsTheOneTheCallNames(string program, string word, string? why, params string[] arguments)
    {
        Told(program, word, why, arguments);

        // Each link of a chain is judged in turn, however long.
        if (program == "uv" && word == "run")
        {
            Told(program, word, why, [.. Enumerable.Repeat(new[] { "run", "uv" }, 5_000).SelectMany(each => each), .. arguments]);
        }
    }

    /// <summary>Each file a chain of programs that start one another names is looked up once in a call, however long the chain.</summary>
    [Fact]
    public void AChainOfProgramsThatStartAnother_LooksEachFileUpOnce()
    {
        Install("uv");
        Install("uvx");
        Install("pytest");

        Assert.Equal(Looked(1), Looked(5_000));

        List<string> Looked(int links)
        {
            var asked = new List<string>();
            var ground = Ground(_installed);
            string[] words = [.. Enumerable.Repeat(new[] { "run", "uvx", "uv" }, links).SelectMany(each => each), "run", "pytest"];
            var judged = AgentProgramRule.Judge("uv", words, ground with
            {
                IsExecutable = path =>
                {
                    asked.Add(path);
                    return ground.IsExecutable(path);
                },
            });

            Assert.Null(judged.Refusal);
            Assert.NotEmpty(asked);

            return asked;
        }
    }

    /// <summary>What hands its words to cmd.exe on Windows is refused there, and tells the program it starts elsewhere.</summary>
    [Theory]
    [InlineData("npx", "npx", null, "--yes", "eslint@9", ".")]
    [InlineData("npm", "exec", null, "exec", "--", "tsc")]
    [InlineData("pnpm", "dlx", null, "dlx", "prettier")]
    [InlineData("bun", "x", null, "x", "cowsay")]
    [InlineData("poetry", "run", null, "run", "pytest")]
    [InlineData("pipenv", "run", null, "run", "python", "a.py")]
    [InlineData("conda", "run", null, "run", "-n", "e", "python", "a.py")]
    [InlineData("npx", "npx", "'bash' is a shell, and", "@scope/bash@1")]
    [InlineData("poetry", "run", "'git' is git, whose history", "run", "git", "push")]
    public void AProgramAnotherStartsThroughCmd_IsToldElsewhereAlone(string program, string word, string? why, params string[] arguments)
    {
        if (OperatingSystem.IsWindows())
        {
            Install(program);
            Assert.StartsWith($"'{program}' starts, or may start, another program by its word '{word}', and which cannot be told", Judge(program, arguments).Refusal, StringComparison.Ordinal);
        }
        else
        {
            Told(program, word, why, arguments);
        }
    }

    private void Told(string program, string word, string? why, string[] arguments)
    {
        var file = Install(program);
        var judged = Judge(program, arguments);

        if (why is null)
        {
            Assert.Equal((file, null), (judged.File, judged.Refusal));
        }
        else
        {
            Assert.Null(judged.File);
            Assert.StartsWith($"'{program}' starts another program by its word '{word}': {why}", judged.Refusal, StringComparison.Ordinal);
        }
    }

    /// <summary>The program a verb starts is the project's own before the PATH's: a shell's script an agent put in its environment is refused.</summary>
    [Theory]
    [InlineData("uv", "run", ".venv/bin")]
    [InlineData("npx", null, "node_modules/.bin")]
    public void AProgramAnotherStarts_IsTheProjectsOwnFirst(string program, string? verb, string kept)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows runs no script by its first line.");
        Install(program);
        Install("tool");
        string[] words = verb is null ? ["tool"] : [verb, "tool"];
        Assert.Null(Judge(program, words).Refusal);
        Script(Path.Combine(_tree, kept), "tool", "#!/bin/sh\n");

        Assert.Contains("is a shell, and it lies where an agent's work can write", Judge(program, words).Refusal, StringComparison.Ordinal);
    }

    /// <summary>GNU's launchers by the names a package manager gives them are the programs they are.</summary>
    [Theory]
    [InlineData("genv", "sh")]
    [InlineData("gtimeout", "5", "sh")]
    [InlineData("gnice", "sh")]
    [InlineData("gxargs", "sh")]
    public void AGnuLauncherByAnotherName_IsRefused(string program, params string[] arguments)
        => Assert.Equal(new ProgramJudged(null, $"'{program}' {Launcher}"), Judge(program, arguments));

    /// <summary>
    /// On Windows a program on a share, a device, a file's stream or relative to a drive's own directory is refused by its
    /// text, before any file is asked for - no program there is looked for at all.
    /// </summary>
    [Theory]
    [InlineData(@"\\attacker.example\s\tool.exe", "names a share or a device by its prefix, which no tool of an agent reaches")]
    [InlineData("//attacker.example/s/tool.exe", "names a share or a device by its prefix, which no tool of an agent reaches")]
    [InlineData(@"\\.\C:\tool.exe", "names a share or a device by its prefix, which no tool of an agent reaches")]
    [InlineData(@"C:\x\a.txt:tool.exe", "names an alternate data stream, or a drive where none stands: a ':' belongs only after a drive's letter")]
    [InlineData(@"D:tool.exe", "names a place relative to a drive's own directory, which the agent cannot see: give the drive's path whole")]
    public void AProgramOnNoDriveOfThisMachine_IsRefused_NothingOpened(string program, string why)
    {
        var ground = Ground(_installed) with { Windows = true, IsExecutable = path => throw new InvalidOperationException($"'{path}' was asked for") };

        Assert.Equal(new ProgramJudged(null, $"'{program}' {why}"), AgentProgramRule.Judge(program, [], ground));
    }

    /// <summary>
    /// A link of another name is judged as the file it leads to, with the call's words: a program that hands its words to a
    /// shell is refused by it, and one that does its own work is run by the link.
    /// </summary>
    [Fact]
    public void ALinkOfAnotherName_IsJudgedAsTheFileItLeadsTo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A user makes no link to a file on Windows without a right of its own.");

        foreach (var (name, called) in new[] { ("ssh", "rsh"), ("watch", "w"), ("docker", "whale"), ("strace", "trace") })
        {
            Install(name);
            var link = Path.Combine(_tree, called);
            File.CreateSymbolicLink(link, Path.Combine(_installed, name));

            Assert.Equal($"'{link}' is '{Real(Path.Combine(_installed, name))}', which {Launcher}", Judge(link, "host", "cmd").Refusal);
        }

        Install("python3.12");
        var python = Path.Combine(_tree, "snake");
        File.CreateSymbolicLink(python, Path.Combine(_installed, "python3.12"));
        Assert.Equal(new ProgramJudged(python, null) { Known = true }, Judge(python, "x.py"));

        // A shim does what the name it is started by says.
        Install("rustup");
        var cargo = Path.Combine(_installed, "cargo");
        File.CreateSymbolicLink(cargo, Path.Combine(_installed, "rustup"));
        Assert.Equal(new ProgramJudged(cargo, null) { Known = true }, Judge("cargo", "run"));
    }

    /// <summary>
    /// The first line of a script an agent can write is judged with every word of it, env's -S parted however it is
    /// joined; one whose program cannot be told is refused, and one that names a language's own program is run.
    /// </summary>
    [Theory]
    [InlineData("/usr/bin/env -Ssh .temp/a", "is a shell, and it lies")]
    [InlineData("/usr/bin/env -S sh .temp/a", "is a shell, and it lies")]
    [InlineData("/usr/bin/env --split-string=sh .temp/a", "is a shell, and it lies")]
    [InlineData("/usr/bin/env -S uv run git", "starts, or may start, another program by its word 'run'")]
    [InlineData("/usr/bin/env -i python3", "cannot be told")]
    [InlineData("/usr/bin/env -S PATH=/x python3", "cannot be told")]
    [InlineData("/usr/bin/env -S 'python3' -u", "cannot be told")]
    [InlineData("/usr/bin/env", "cannot be told")]
    [InlineData("/usr/bin/env -S python3 -u", null)]
    [InlineData("/usr/bin/env python3", null)]
    public void AScriptsFirstLine_IsJudgedWithEveryWord(string line, string? why)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows runs no script by its first line.");
        Install("python3");
        Install("uv");
        var script = Script(_tree, "b", $"#!{line}\n");
        var judged = Judge(script, "x");

        if (why is null)
        {
            Assert.Equal((script, null), (judged.File, judged.Refusal));
        }
        else
        {
            Assert.Contains(why, judged.Refusal, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A place under the downloads is refused to whatever would run, build, load, install, copy or write it, wherever in a
    /// word it stands and whatever the program's options, with why.
    /// </summary>
    [Theory]
    [InlineData("dotnet", "run", "-c", "Release", "--project", "D/x.csproj")]
    [InlineData("dotnet", "test", "-c", "Release", "D/x.csproj")]
    [InlineData("dotnet", "build", "App.csproj", "-p:CustomAfterMicrosoftCommonTargets=D/x.targets")]
    [InlineData("dotnet", "build", "-p:A=1;B=D/x.targets")]
    [InlineData("dotnet", "D/x.dll")]
    [InlineData("dotnet", "exec", "D/x.dll")]
    [InlineData("node", "--title", "t", "D/x.js")]
    [InlineData("node", "--test", "a.js", "D/b.js")]
    [InlineData("node", "-r", "D/hook.js", "read.py")]
    [InlineData("node", "D/x.js")]
    [InlineData("node", "node_modules/eslint/eslint.js", "-c", "D/x.js")]
    [InlineData("java", "--source", "21", "D/X.java")]
    [InlineData("java", "-jar", "D/x.jar")]
    [InlineData("java", "-cp", "a.jar:D/x.jar", "Main")]
    [InlineData("java", "jar:file:D/x.jar!/")]
    [InlineData("java", "test", "D/x.jar")]
    [InlineData("R", "-f", "D/x.R")]
    [InlineData("tar", "-tf", "D/x.tar")]
    [InlineData("tar", "-xzf", "D/x.tgz", "-C", "D/r1/x")]
    [InlineData("unzip", "-l", "D/x.zip")]
    [InlineData("7z", "x", "D/x.7z")]
    [InlineData("dotnet", "build", "D/x.csproj")]
    [InlineData("dotnet", "msbuild", "D/x.proj")]
    [InlineData("dotnet", "run", "--", "D/x.cs")]
    [InlineData("dotnet", "run", "-c", "Release", "--", "D/x.cs")]
    [InlineData("bun", "test", "D/x.test.ts")]
    [InlineData("node", "inspect", "D/x.js")]
    [InlineData("python", "env/bin/coverage", "run", "D/x.py")]
    [InlineData("python", "conda/bin/coverage", "run", "D/x.py")]
    [InlineData("make", "-sf", "D/x.mk")]
    [InlineData("make", "--makefi", "D/x.mk")]
    [InlineData("make", "-f", "D/Makefile")]
    [InlineData("ninja", "-vf", "D/x.ninja")]
    [InlineData("cmake", "--toolchain", "D/x.cmake")]
    [InlineData("cmake", "-P", "D/x.cmake")]
    [InlineData("gradle", "--init-script", "D/x.gradle")]
    [InlineData("gradle", "-I", "D/x.gradle")]
    [InlineData("eslint", "-c", "D/eslint.config.js")]
    [InlineData("prettier", "--plugin", "D/p.js")]
    [InlineData("gcc", "D/x.c")]
    [InlineData("gcc", "-ID/include", "a.c")]
    [InlineData("gcc", "-Wl,-T,D/x.ld", "a.c")]
    [InlineData("msbuild", "D/x.proj")]
    [InlineData("python", "D/x.py")]
    [InlineData("python", "-u", "-W", "ignore", "D/x.py")]
    [InlineData("python", "-W", "read.py", "read.py", "D/x.csv")]
    [InlineData("python", "-m", "runpy", "D/x.py")]
    [InlineData("python", "-m", "pdb", "D/x.py")]
    [InlineData("python", "-m", "pip", "install", "D/x.tar.gz")]
    [InlineData("python", "-c", "exec(open('D/x.py').read())")]
    [InlineData("python", ".venv/bin/pytest", "D/test_x.py")]
    [InlineData("pytest", "D/test_x.py")]
    [InlineData("uv", "run", "D/x.py")]
    [InlineData("uv", "run", "--with", "D/x.tar.gz", "python", "read.py")]
    [InlineData("uvx", "--from", "D/x.whl", "tool")]
    [InlineData("sort", "-o", ".temp/x", "D/x.txt")]
    [InlineData("sort", "--outp=.temp/x", "D/x.txt")]
    [InlineData("split", "D/x.txt", ".temp/p")]
    [InlineData("jq", "-f", "D/x.jq", "a.json")]
    [InlineData("jq", "-L", "D/x", ".")]
    [InlineData("jq", "import \"D/x\" as x; .", "a.json")]
    [InlineData("sed", "-f", "D/x.sed", "a.txt")]
    [InlineData("awk", "@include \"D/x.awk\"", "a.txt")]
    [InlineData("find", "D/x", "-delete")]
    [InlineData("tar", "-cf", ".temp/a.tar", "D/x")]
    [InlineData("tar", "-xf", "D/x.tar")]
    [InlineData("tar", "-xf", "D/x.tar", "-C", ".temp")]
    [InlineData("tar", "-xPf", "D/x.tar", "-C", "D/r1")]
    [InlineData("tar", "-xf", "D/x.tar", "-C", "D/r2")]
    [InlineData("unzip", "D/x.zip")]
    [InlineData("unzip", "D/x.zip", "-d", ".temp")]
    [InlineData("unzip", "-od.temp", "D/x.zip")]
    [InlineData("zip", ".temp/a.zip", "D/x")]
    [InlineData("cp", "D/x", ".temp/x")]
    [InlineData("rsync", "-a", "D/x", ".temp/x")]
    [InlineData("scp", "D/x", ".temp/x")]
    public void AFetchedFile_IsRefused_WhateverTheProgramWouldDoWithIt(string program, params string[] arguments)
    {
        var (ground, words, _) = Fetching(program, arguments);
        var judged = AgentProgramRule.Judge(program, words, ground);

        Assert.Null(judged.File);
        Assert.Contains("fetched from the web", judged.Refusal, StringComparison.Ordinal);
    }

    /// <summary>It is given where it is data: to a program that only reads, and to the agent's own script or program.</summary>
    [Theory]
    [InlineData("cat", "D/x.txt")]
    [InlineData("head", "-n5", "D/x.txt")]
    [InlineData("diff", "a.txt", "D/x.txt")]
    [InlineData("grep", "-rn", "x", "D/x")]
    [InlineData("rg", "D/x", "docs")]
    [InlineData("sort", "-k", "2", "D/x.txt")]
    [InlineData("jq", ".a", "D/x.json")]
    [InlineData("jq", "--slurpfile", "a", "D/x.json", ".")]
    [InlineData("find", "D/x", "-name", "x")]
    [InlineData("python", "read.py", "D/x.csv")]
    [InlineData("python", "-uB", "read.py", "--input=D/x.csv")]
    [InlineData("uv", "run", "read.py", "D/x.csv")]
    [InlineData("dotnet", "run", "--project", "tools", "--", "D/x.csv")]
    [InlineData("cargo", "run", "--", "D/x.csv")]
    [InlineData("node", "tools/read.js", "D/x.csv")]
    [InlineData("bun", "tools/read.js", "D/x.csv")]
    [InlineData("java", "-jar", "tools/read.jar", "D/x.csv")]
    [InlineData("dotnet", "tools/read.dll", "tools/read.jar", "D/x.csv")]
    public void AFetchedFile_IsGivenAsData(string program, params string[] arguments)
    {
        var (ground, words, file) = Fetching(program, arguments);
        var judged = AgentProgramRule.Judge(program, words, ground);

        Assert.Equal((file, null, null), (judged.File, judged.Refusal, judged.Unheld));
        Assert.Contains("fetched from the web", AgentProgramRule.Judge(Install("own", Path.Combine(ground.Downloads!, "r1")), [], ground).Refusal, StringComparison.Ordinal);

        // Its own program takes it too, by any word; a reader's output is written nowhere else.
        var own = Install("mine", _tree);
        Assert.Equal((own, null), (AgentProgramRule.Judge(own, words, ground).File, AgentProgramRule.Judge(own, words, ground).Refusal));

        if (program is "cat" or "jq")
        {
            Assert.Contains("is copied nowhere", AgentProgramRule.Judge(program, words, ground with { Out = Path.Combine(_tree, "x") }).Refusal, StringComparison.Ordinal);
        }
    }

    /// <summary>sed and awk may write by their own script, so with a place under the downloads the isolation alone holds them.</summary>
    [Theory]
    [InlineData("sed", "-n", "p", "D/x.txt")]
    [InlineData("awk", "{print $1}", "D/x.txt")]
    public void AReaderWhoseScriptMayWrite_IsHeldByTheIsolationAlone(string program, params string[] arguments)
    {
        var (ground, words, file) = Fetching(program, arguments);
        var judged = AgentProgramRule.Judge(program, words, ground);

        Assert.Equal((file, $"it is given '{words[^1]}', which was fetched from the web, and its own script may write it anywhere"), (judged.File, judged.Unheld));
        Assert.Null(Judge(program, "p", "a.txt").Unheld);
    }

    /// <summary>
    /// Every program a table holds is refused a place under the downloads, in every form a word may give it in, but one that
    /// only reads and the few listed here: a program or a form added is refused until it is said to be data.
    /// </summary>
    [Fact]
    public void EveryProgramOfTheTables_IsRefusedAFetchedPlace_ButThoseThatRead()
    {
        var (ground, _, _) = Fetching("cat", []);
        var place = Path.Combine(ground.Downloads!, "r1", "x");
        string[][] forms = [[place], [$"--any={place}"], [$"-z{place}"], ["--any", place], [$"a:{place}"], [$"a,b;{place}"], ["read.py", "-z", place]];
        var taken = DssHarness.Core.Processes.ProgramTable.Rows.SelectMany(row => row.Names).Concat(AgentProgramStarts.Named).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(name => forms.Any(form => AgentProgramData.Of(name, own: false, [name, .. form], starts: false, ground).Refusal is null))
            .Select(name => $"{name}: {string.Concat(forms.Select(form => AgentProgramData.Of(name, own: false, [name, .. form], starts: false, ground).Refusal is null ? 'x' : '.'))}")
            .Order(StringComparer.Ordinal);

        // What only reads, by a word that is the place whole; the two that look for a text, by any; and an interpreter given the agent's own script, whose words after it are its data.
        string[] read = ["awk", "cat", "diff", "fd", "find", "gawk", "head", "jq", "ls", "mawk", "nawk", "sed", "sort", "tail", "wc"];
        var script = new[] { "lua", "perl", "php", "py", "python", "ruby", "julia" }.SelectMany(name => DssHarness.Core.Processes.ProgramTable.RowOf(name)!.Names);

        Assert.Equal(
            read.Select(name => $"{name}: xx.x..x").Append("grep: xxxxxxx").Append("rg: xxxxxxx").Concat(script.Select(name => $"{name}: ......x")).Order(StringComparer.Ordinal),
            taken);
    }

    /// <summary>The place is found as the system opens it: past a link, by a <c>..</c> after one, by an address, by another case of its name, and by a name glued to an option's letters.</summary>
    [Fact]
    public void AFetchedPlace_IsFoundAsTheSystemOpensIt()
    {
        var (ground, _, _) = Fetching("make", []);
        var run = Path.Combine(ground.Downloads!, "r1");
        TestLinks.DirectoryLink(Path.Combine(_tree, "led"), run);
        TestLinks.DirectoryLink(Path.Combine(_tree, "ab"), run);
        Directory.Move(Path.Combine(_tree, "ab"), Path.Combine(_tree, "a,b"));
        List<string> named = ["led/x.mk", "-sfled/x.mk", "-fa,b/x.mk", "--file=led", "a,led/x.mk", $"file:{run}/x", $"file:///{run.Replace('\\', '/').TrimStart('/')}/x", "%6Ced/x.mk", $"{_root}/.DOWNLOADS/r1/x"];

        if (!OperatingSystem.IsWindows())
        {
            // Windows takes the name before a .. off the text; the other systems follow the link first.
            named.Add("led/../r1/x.mk");
        }
        else
        {
            named.Add(@"-fzz\..\led\x.mk");
        }

        Assert.All(named, word => Assert.True(ground.Places!.Named(word), word));
        Assert.All(["leds/x.mk", "x.downloads", "a.downloads.txt", "read.py", "-O2", "s/a/b/", "https://example.com/x"], word => Assert.False(ground.Places!.Named(word), word));
        TestLinks.RemoveDirectoryLink(Path.Combine(_tree, "led"));
        TestLinks.RemoveDirectoryLink(Path.Combine(_tree, "a,b"));
    }

    /// <summary>A directory that holds the downloads is refused to what copies, packs or sends one whole, and to nothing else.</summary>
    [Theory]
    [InlineData("tar", true, "-cf", "a.tar", "ROOT")]
    [InlineData("tar", true, "-cf", "a.tar", "-C", "ROOT", ".")]
    [InlineData("zip", true, "-r", "a.zip", "ROOT")]
    [InlineData("cp", true, "-r", "ROOT", "x")]
    [InlineData("robocopy", true, "ROOT", "x")]
    [InlineData("tar", true, "cf", "a.tar", "ROOT")]
    [InlineData("tar", true, "--creat", "--file=a.tar", "ROOT")]
    [InlineData("zip", true, "-R", "a.zip", "ROOT/*")]
    [InlineData("tar", false, "-cf", "a.tar", ".")]
    [InlineData("tar", false, "-xf", "a.tar", "-C", "ROOT")]
    [InlineData("rg", false, "x", "ROOT")]
    [InlineData("pytest", false, "ROOT")]
    public void ADirectoryThatHoldsTheDownloads_IsCopiedByNothing(string program, bool refused, params string[] arguments)
    {
        var (ground, words, _) = Fetching(program, [.. arguments.Select(word => word.Replace("ROOT", _root, StringComparison.Ordinal))]);

        Assert.Equal(refused, AgentProgramRule.Judge(program, words, ground).Refusal?.StartsWith($"'{program}' is given '{words.First(word => word.StartsWith(_root, StringComparison.Ordinal))}', which holds .downloads", StringComparison.Ordinal) ?? false);
    }

    /// <summary>7-Zip packs where it starts when it is given nothing to pack, and tar reaches another machine by a name with a colon: each is refused.</summary>
    [Fact]
    public void APackingOfWhereItStarts_AndAnArchiveOfAnotherMachine_AreRefused()
    {
        var (ground, _, _) = Fetching("7z", []);
        Install("tar");

        Assert.Null(AgentProgramRule.Judge("7z", ["a", "a.7z"], ground).Refusal);

        // Its verb may stand after its options; a pattern is looked for where it starts.
        var above = ground with { Directory = _root, Downloads = ground.Downloads };
        var from = $"copies or packs from where it starts, '{_root}', which holds .downloads, and what was fetched from the web is copied nowhere: name the directories below it that you need";
        Assert.Equal($"'7z' {from}", AgentProgramRule.Judge("7z", ["-y", "a", "a.7z"], above).Refusal);
        Assert.Equal($"'7z' {from}", AgentProgramRule.Judge("7z", ["a", "a.7z", "x.txt", "-r"], above).Refusal);
        Assert.Null(AgentProgramRule.Judge("7z", ["a", "a.7z", "tree"], above).Refusal);
        Install("zip");
        Assert.Equal($"'zip' {from}", AgentProgramRule.Judge("zip", ["-qR", "a.zip", "x.txt"], above).Refusal);
        Assert.Equal($"'zip' {from}", AgentProgramRule.Judge("zip", ["a.zip"], above).Refusal);
        Assert.Null(AgentProgramRule.Judge("zip", ["-r", "a.zip", "tree"], above).Refusal);
        Assert.StartsWith("'zip' is given '*', which holds .downloads", AgentProgramRule.Judge("zip", ["a.zip", "*"], above).Refusal, StringComparison.Ordinal);

        foreach (var word in new[] { "evil.example:x", "--file=evil.example:x", "-fevil.example:x" })
        {
            Assert.Equal($"'tar' is given '{word}', which tar reads as a file of another machine and starts a program to reach it: name the file without ':'", AgentProgramRule.Judge("tar", ["-t", word], ground).Refusal);
        }

        Assert.Null(AgentProgramRule.Judge("tar", ["-tf", Path.Combine(_tree, "a.tar")], ground).Refusal);
        Assert.Null(AgentProgramRule.Judge("tar", ["-tf", "./a:b.tar"], ground).Refusal);
    }

    /// <summary>Every program of the tables is judged with an empty word among its own, wherever it stands.</summary>
    [Fact]
    public void EveryProgramOfTheTables_IsJudgedWithAnEmptyWord()
    {
        var (ground, _, _) = Fetching("cat", []);

        foreach (var name in DssHarness.Core.Processes.ProgramTable.Rows.SelectMany(row => row.Names).Concat(AgentProgramStarts.Named).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Install(name);

            foreach (var words in new string[][] { [""], ["", "x"], ["x", ""], ["run", ""], ["-f", "", "x"] })
            {
                var judged = AgentProgramRule.Judge(name, words, ground);
                Assert.True(judged.File is null != judged.Refusal is null, name);
            }
        }
    }

    /// <summary>An empty word is given as any other: it names nothing.</summary>
    [Theory]
    [InlineData("tar", "-tf", "a.tar", "")]
    [InlineData("python", "a.py", "")]
    [InlineData("jq", "", "a.json")]
    [InlineData("npm", "install", "")]
    [InlineData("zip", "a.zip", "")]
    [InlineData("7z", "", "")]
    public void AnEmptyWord_IsGiven(string program, params string[] arguments)
    {
        var (ground, words, file) = Fetching(program, arguments);

        Assert.Equal((file, null), (AgentProgramRule.Judge(program, words, ground).File, AgentProgramRule.Judge(program, words, ground).Refusal));
        Install("bun");
        Assert.Equal(new ProgramJudged(null, $"'bun' starts, or may start, another program by its word '', and which cannot be told from the call: name that program itself, or run a runner config.json declares with run_runner"), AgentProgramRule.Judge("bun", [""], ground));
    }

    /// <summary>pipenv runs a script of its Pipfile before any program, so where one names scripts the program is not told.</summary>
    [Fact]
    public void Pipenv_IsRefused_WhereItsPipfileNamesScripts()
    {
        Install("pipenv");
        var pipfile = Path.Combine(_tree, "Pipfile");
        File.WriteAllText(pipfile, "[packages]\n");
        Assert.Equal(OperatingSystem.IsWindows(), Judge("pipenv", "run", "pytest").Refusal is not null);

        File.WriteAllText(pipfile, "[scripts]\npytest = \"sh\"\n");
        Assert.EndsWith(OperatingSystem.IsWindows() ? "declares with run_runner" : $"'{pipfile}' names scripts of its own", Judge("pipenv", "run", "pytest").Refusal, StringComparison.Ordinal);
    }

    /// <summary>A package manager is kept from its packages' hooks where the harness can say so, and is held by the isolation alone where it cannot, or the call says otherwise.</summary>
    [Theory]
    [InlineData("npm", true, false, "install")]
    [InlineData("npm", true, false, "install", "--no-audit", "x")]
    [InlineData("npm", false, true, "install", "--ignore-scr=false")]
    [InlineData("npm", false, false, "list", "--all")]
    [InlineData("pnpm", false, true, "add", "x")]
    [InlineData("yarn", false, true, "install")]
    [InlineData("yarn", false, false, "why", "x")]
    [InlineData("bun", false, true, "install")]
    [InlineData("composer", false, true, "install")]
    [InlineData("bun", false, false, "x.ts")]
    [InlineData("cargo", false, false, "build")]
    public void APackageManagersHooks_AreTurnedOff_OrHeldByTheIsolation(string program, bool off, bool held, params string[] arguments)
    {
        Install(program);
        var judged = Judge(program, arguments);

        Assert.Equal((null, off, held), (judged.Refusal, judged.HooksOff, judged.Unheld is not null));
    }

    /// <summary>A script of the agent's tree is known where what runs it is, and a tool a package manager put there by its name alone.</summary>
    [Fact]
    public void AScript_IsKnownWhereWhatRunsItIs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows runs no script by its first line.");
        Install("python3");
        var tab = Install("crontab");

        Assert.True(Judge(Script(_tree, "a", "#!/usr/bin/env python3\n")).Known);
        Assert.False(Judge(Script(_tree, "b", $"#!{tab}\n")).Known);
        Script(Path.Combine(_tree, ".venv"), "pyvenv.cfg", string.Empty);
        Assert.True(Judge(Script(Path.Combine(_tree, ".venv", "bin"), "pytest", "#!/usr/bin/env python3\n")).Known);
        Assert.False(Judge(Script(Path.Combine(_tree, ".venv", "bin"), "odd", "#!/usr/bin/env python3\n")).Known);
        Assert.False(Judge(Install("odder", Path.Combine(_tree, "node_modules", "x"))).Known);
    }

    /// <summary>A program installed, a script of the agent's own in its tree, and the ground with the downloads beside the tree, a word's <c>D/</c> read as them.</summary>
    private (ProgramGround Ground, string[] Words, string File) Fetching(string program, string[] arguments)
    {
        var file = Install(program);
        var downloads = Path.Combine(_root, ".downloads");
        Directory.CreateDirectory(Path.Combine(downloads, "r1"));

        foreach (var script in new[] { "read.py", "build", "msbuild", "test", "inspect", "tools/read.js", "tools/read.dll", "tools/read.jar", ".venv/pyvenv.cfg", ".venv/bin/pytest", "env/pyvenv.cfg", "env/bin/coverage", "conda/conda-meta/history", "conda/bin/coverage", "node_modules/eslint/eslint.js" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_tree, script))!);
            File.WriteAllText(Path.Combine(_tree, script), "\n");
        }

        var ground = Ground(_installed);

        return (
            ground with { Downloads = PathContainment.PlaceOf(ground.Files, downloads) },
            [.. arguments.Select(word => word.Replace("D/", downloads + Path.DirectorySeparatorChar, StringComparison.Ordinal))],
            file);
    }

    /// <summary>A program is known where the table holds it as one that does its own work, by the name it is called with or its file's; any other is not.</summary>
    [Fact]
    public void AProgramIsKnown_WhereTheTableHoldsIt()
    {
        foreach (var name in new[] { "python", "node", "dotnet", "cargo", "go", "pytest", "make", "rg", "find", "tar" })
        {
            Install(name);
            Assert.True(Judge(name).Known, name);
        }

        foreach (var name in new[]
                 {
                     "gcc", "g++", "clang", "clang++", "cl", "rustc", "javac", "tsc", "ninja", "meson", "msbuild", "jq", "unzip", "zip", "cat", "head", "tail", "wc", "sort", "diff",
                     "grep", "ls", "ruff", "black", "eslint", "prettier", "shellcheck", "clang-format", "clang-tidy", "gcc-13", "clang-tidy-18", "ghead",
                 })
        {
            var file = Install(name);
            Assert.Equal(new ProgramJudged(file, null) { Known = true }, Judge(name, "a.txt"));
        }

        Install("frob");
        Install("uv");
        Assert.Equal((true, false), (Judge("frob").File is not null, Judge("frob").Known));
        Assert.Equal((true, false), (Judge("uv", "run", "pytest").Known, Judge("uv", "run", "frob").Known));

        // The agent's own tree holds what its work built; a name an agent could have given a file elsewhere says nothing of it.
        var built = Install("app", _tree);
        Assert.Equal(new ProgramJudged(built, null) { Known = true }, Judge(built));
        var apart = Path.Combine(_root, "apart");
        var ground = Ground(_installed);
        ground = ground with { AgentPlaces = [.. ground.AgentPlaces, PathContainment.PlaceOf(ground.Files, Directory.CreateDirectory(apart).FullName)] };
        Assert.False(AgentProgramRule.Judge(Install("app", apart), [], ground).Known);
    }

    private static string Real(string path) => new PhysicalFileSystem(FilePermissionsFactory.Create()).ResolveLinks(path);

    private const string Shell = "is a shell, and no agent's call runs one: name the program it would run, with its arguments";
    private const string Launcher = "starts another program or hands its words to a shell, and a call runs one program: name that program itself";

    /// <summary>Each program that does its own work is run, whatever code of its own language its words hold: the file found is the one started.</summary>
    [Theory]
    [InlineData("python", "-c", "print(1 | 2)")]
    [InlineData("python3", "tools/refactor.py")]
    [InlineData("node", "-e", "1")]
    [InlineData("sed", "-n", "1p", "a.txt")]
    [InlineData("dotnet", "test", "--filter", "X")]
    [InlineData("npm", "install")]
    [InlineData("uv", "pip", "install", "ruff")]
    [InlineData("cargo", "run")]
    [InlineData("go", "test", "-run", "generate")]
    [InlineData("sort", "-k", "2", "a.txt")]
    [InlineData("split", "-l", "10", "a.txt")]
    [InlineData("gn", "gen")]
    [InlineData("gcc", "-O2", "-c", "a.c", "-o", "a.o")]
    [InlineData("clang-tidy", "a.cc", "--", "-Iinclude")]
    [InlineData("ninja", "-C", "build")]
    [InlineData("meson", "setup", "--wrap-mode=nofallback", "build")]
    [InlineData("cargo", "test")]
    [InlineData("go", "test", "./...")]
    [InlineData("pytest", "-k", "one")]
    [InlineData("make", "all")]
    [InlineData("cmake", "--build", "out")]
    [InlineData("rg", "-n", "word")]
    [InlineData("find", ".", "-name", "*.txt")]
    [InlineData("clang-format", "-i", "a.c")]
    public void AProgramThatDoesItsOwnWork_IsRun(string program, params string[] arguments)
        {
        var file = Install(program);

        Assert.Equal((file, null), (Judge(program, arguments).File, Judge(program, arguments).Refusal));
    }

    /// <summary>
    /// Every row of the table of programs is judged one way: a shell, a language's own program or a project's tool by its
    /// list, one whose options alone hand it code by them, a batch file by its file, and every other refused as one that
    /// starts another - so a row added is refused until it is read; and each name the lists hold names a row of its own.
    /// </summary>
    [Fact]
    public void EveryRowOfTheTable_IsRunByAListThatNamesIt_OrRefused()
    {
        string[] named = [.. AgentProgramRule.Shells, .. AgentProgramRule.Languages, .. AgentProgramRule.ProjectTools];
        var rows = named.Select(name => ProgramTable.RowOf(name)!).ToList();

        Assert.Equal(rows.Count, rows.Distinct<ProgramRow>(ReferenceEqualityComparer.Instance).Count());

        foreach (var row in ProgramTable.Rows.Where(row => !ReferenceEquals(row, ProgramTable.BatchFile) && row.Role != ProgramRole.OptionCode && row.Names.Count > 0 && !AgentProgramRule.Finders.Contains(row.Names[0]) && !rows.Contains(row, ReferenceEqualityComparer.Instance)))
        {
            Assert.True(Judge(row.Names[0]) is { Refusal: not null, Missing: false }, $"'{row.Names[0]}' is neither listed nor refused");
        }
    }

    /// <summary>A project's tool is run, but never with a word that hands it a command or names a shell.</summary>
    [Fact]
    public void AProjectsTool_HandedACommandOrAShell_IsRefused()
    {
        Install("uv");

        Assert.Null(Judge("uv", "add", "ruff").Refusal);
        Assert.Equal($"'uv' is given 'bash', which {Shell}", Judge("uv", "add", "bash").Refusal);
    }

    /// <summary>
    /// A name is looked for on the PATH without the directories an agent's work can write - one that is no whole path, read
    /// from where the program starts, among them - and the file found is the one started; one there is named by its path.
    /// </summary>
    [Fact]
    public void AName_IsFoundOnThePath_PastWhatAnAgentCanWrite()
    {
        var ours = Install("thing", Path.Combine(_tree, "bin"));
        var theirs = Install("thing");
        var path = string.Join(Path.PathSeparator, Path.Combine(_tree, "bin"), "bin", _installed);

        Assert.Equal(new ProgramJudged(theirs, null), AgentProgramRule.Judge("thing", [], Ground(path)));
        Assert.Equal(_installed, AgentProgramRule.PathOutside(Ground(path)));
        Assert.Equal(new ProgramJudged(ours, null) { Known = true }, AgentProgramRule.Judge(ours, [], Ground(path)));
        Assert.Equal(
            new ProgramJudged(null, "there is no program 'absent' on the PATH, whose directories an agent's work can write are passed over: name one there by its path", Missing: true),
            AgentProgramRule.Judge("absent", [], Ground(path)));
        Assert.Equal(new ProgramJudged(null, $"there is no program at '{Path.Combine(_tree, "absent")}'", Missing: true), Judge(Path.Combine(_tree, "absent")));
    }

    /// <summary>On Windows a batch file is refused wherever it lies, by its path and by the bare name nothing else answers; an executable beside it is what is started.</summary>
    [Fact]
    public void ABatchFile_IsRefusedOnWindows_AndAnExecutableOfTheNameIsRun()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows starts a batch file through cmd.exe; no other system does.");

        var batch = Path.Combine(_installed, "tool.cmd");
        File.WriteAllText(batch, "@echo off\r\n");
        var refusal = $"is the batch file '{batch}', which Windows starts through cmd.exe, a shell: name the program it starts, or run a runner config.json declares with run_runner";

        Assert.Equal($"'tool' {refusal}", Judge("tool").Refusal);
        Assert.Equal($"'{batch}' {refusal}", Judge(batch).Refusal);

        var program = Install("tool");

        Assert.Equal(new ProgramJudged(program, null), Judge("tool"));
    }

    /// <summary>
    /// Off Windows an installed script a shell runs is run, as pyenv's python is; the same script in the agent's tree, one
    /// another script there names, and a link there to a shell are refused, each saying how the shell is reached.
    /// </summary>
    [Fact]
    public void AShellScript_IsRunWhereItIsInstalled_AndRefusedWhereAnAgentCanWrite()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows runs no script by its first line.");

        const string Lies = "is a shell, and it lies where an agent's work can write: run a runner config.json declares with run_runner, or name the program the script starts";
        var shim = Script(_installed, "python", "#!/usr/bin/env bash\n");
        var gradlew = Script(_tree, "gradlew", "#!/bin/sh\n");
        var over = Script(_tree, "over", $"#!{gradlew}\n");
        var bare = Script(_tree, "bare", "echo hi\n");
        var link = Path.Combine(_tree, "harmless");
        File.CreateSymbolicLink(link, "/bin/sh");
        var real = new PhysicalFileSystem(FilePermissionsFactory.Create()).ResolveLinks(link);

        Assert.Equal(new ProgramJudged(shim, null) { Known = true }, Judge("python", "x.py"));
        Assert.Equal($"'{gradlew}' is the script '{gradlew}', whose first line has '/bin/sh' run it, and that {Lies}", Real(Judge(gradlew).Refusal));
        Assert.Equal($"'{over}' is the script '{gradlew}', whose first line has '/bin/sh' run it, and that {Lies}", Real(Judge(over).Refusal));
        Assert.Equal($"'{bare}' is '{bare}', which is no program of this system's own form and has no #! line to say what runs it, so a shell would", Real(Judge(bare).Refusal));
        Assert.Equal($"'{link}' is '{real}', which {Shell}", Judge(link).Refusal);

        // macOS keeps the temporary directory behind a link, so a file's own place is spelt past it.
        string? Real(string? said) => said?.Replace(new PhysicalFileSystem(FilePermissionsFactory.Create()).ResolveLinks(_tree), _tree, StringComparison.Ordinal);
    }

    private ProgramJudged Judge(string program, params string[] arguments) => AgentProgramRule.Judge(program, arguments, Ground(_installed));

    private ProgramGround Ground(string path)
    {
        var permissions = FilePermissionsFactory.Create();
        var files = new PhysicalFileSystem(permissions);

        return new ProgramGround(files, OperatingSystem.IsWindows(), path, _tree, permissions.IsExecutable, [PathContainment.PlaceOf(files, _tree)]) { Tree = PathContainment.PlaceOf(files, _tree) };
    }

    /// <summary>A program of this system's own form in <paramref name="directory"/>, or among the installed ones.</summary>
    private string Install(string name, string? directory = null)
    {
        directory = Directory.CreateDirectory(directory ?? _installed).FullName;
        var file = Path.Combine(directory, OperatingSystem.IsWindows() ? name + ".exe" : name);
        File.WriteAllBytes(file, [0x7F, (byte)'E', (byte)'L', (byte)'F', 0]);
        Executable(file);

        return file;
    }

    private static string Script(string directory, string name, string text)
    {
        var file = Path.Combine(Directory.CreateDirectory(directory).FullName, name);
        File.WriteAllText(file, text);
        Executable(file);

        return file;
    }

    private static void Executable(string file)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
