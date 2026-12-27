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
    private readonly string _temporary = Directory.CreateTempSubdirectory("dh-program-").FullName;

    /// <summary>Its name ends as the text the rows write the downloads by does (<c>D/</c>), which a random name of the system's does now and then.</summary>
    private readonly string _root;
    private readonly string _tree;
    private readonly string _installed;

    /// <summary>A tree an agent writes, and a directory of installed programs beside it.</summary>
    public AgentProgramRuleTests()
    {
        _root = Directory.CreateDirectory(Path.Combine(_temporary, "D")).FullName;
        _tree = Directory.CreateDirectory(Path.Combine(_root, "tree")).FullName;
        _installed = Directory.CreateDirectory(Path.Combine(_root, "installed")).FullName;
    }

    /// <summary>Takes both away.</summary>
    public void Dispose() => Directory.Delete(_temporary, recursive: true);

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
    [InlineData("meson", "subprojects foreach", "subprojects", "foreach", "rm", "x")]
    [InlineData("pip", "--editor", "config", "edit", "--editor", "echo a; echo b")]
    [InlineData("pip", "--edit=x", "config", "--edit=x", "edit")]
    [InlineData("pip", "config edit", "config", "-v", "edit")]
    [InlineData("python", "--editor", "-m", "pip", "config", "edit", "--editor", "x")]
    [InlineData("python", "config edit", "-Impip", "config", "edit")]
    [InlineData("gem", "open", "open", "x", "-e", "y")]
    [InlineData("pipx", "runpip", "runpip", "x", "config", "edit")]
    [InlineData("dotnet", "@./x.rsp", "@./x.rsp")]
    [InlineData("dotnet", "@x", "tool", "@x")]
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
        var (ground, words, _) = Fetching(program, arguments);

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
        Assert.Null(AgentProgramRule.Judge("zip", ["-rq9", "a.zip", "tree", "-x", "b", "c"], above).Refusal);
        Assert.Null(AgentProgramRule.Judge("zip", ["-r", "a.zip", "-x", "b", "@", "tree"], above).Refusal);
        Assert.Equal($"'zip' {from}", AgentProgramRule.Judge("zip", ["-r", "a.zip", "-b", "tree"], above).Refusal);
        Assert.Equal($"'zip' {from}", AgentProgramRule.Judge("zip", ["-r", "a.zip", "-x", "b", "c"], above).Refusal);
        Assert.Equal($"'zip' {from}", AgentProgramRule.Judge("zip", ["-r", "a.zip", "--exclude", "b"], above).Refusal);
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
        Assert.EndsWith(OperatingSystem.IsWindows() ? "declares with run_runner" : $"'{Above("Pipfile")}' names scripts of its own", Judge("pipenv", "run", "pytest").Refusal, StringComparison.Ordinal);
    }

    /// <summary>A package manager is kept from its packages' scripts where that is proven, and is held by the isolation alone where it is not, or the call says otherwise.</summary>
    [Theory]
    [InlineData("npm", true, false, "install")]
    [InlineData("npm", true, false, "install", "--no-audit", "x")]
    [InlineData("npm", true, false, "view", "x")]
    [InlineData("npm", false, true, "install", "--ignore-scr=false")]
    [InlineData("npm", false, true, "install", "-g", "x")]
    [InlineData("npm", false, false, "list", "--all")]
    [InlineData("npm", false, false, "--version")]
    [InlineData("pnpm", false, true, "add", "x")]
    [InlineData("pnpm", false, true, "install", "--ignore-scripts")]
    [InlineData("pnpm", false, true, "why", "x")]
    [InlineData("pnpm", false, true, "--version")]
    [InlineData("yarn", false, true, "install")]
    [InlineData("yarn", false, true, "install", "--mode=skip-build")]
    [InlineData("yarn", false, true)]
    [InlineData("yarn", false, true, "why", "x")]
    [InlineData("yarn", false, true, "--version")]
    [InlineData("bun", false, false, "why", "x")]
    [InlineData("bun", false, true, "install", "--ignore-scripts")]
    [InlineData("composer", true, false, "install", "--no-dev", "--prefer-dist")]
    [InlineData("composer", true, false, "show", "--tree")]
    [InlineData("composer", false, true, "-n", "install")]
    [InlineData("composer", false, true)]
    [InlineData("cargo", false, false, "build")]
    public void APackageManagersScripts_AreTurnedOff_OrHeldByTheIsolation(string program, bool off, bool held, params string[] arguments)
    {
        Install(program);
        NpmOf("""{ "name": "npm", "version": "11.0.0" }""");
        ComposerOf("2.2.0");
        File.WriteAllText(Path.Combine(_tree, "package.json"), "{}");
        var judged = Judge(program, arguments);

        Assert.Equal((null, off, held), (judged.Refusal, judged.Kept is not null, judged.Unheld is not null));
        Assert.Equal(off && program == "composer" ? ["--no-scripts", "--no-plugins"] : null, judged.Kept?.Given);
    }

    private const string OwnFirst = "it fetches what a script imports and has not, and runs it, and is given ";

    /// <summary>A runtime that fetches what a script of the agent's imports is told not to where no isolation holds it: what is there runs, and the runtime says what is missing.</summary>
    [Theory]
    [InlineData("--no-install", "bun", "a.ts")]
    [InlineData("--no-install", "bun", "a.ts", "https://a")]
    [InlineData("--cached-only", "deno", "run", "a.ts", "https://a/b.ts")]
    [InlineData("--no-install", "bun", "tools/a.js", "--install=force")]
    [InlineData("--no-install", "bun", "test", "-i")]
    [InlineData("--cached-only", "deno", "run", "-A", "a.ts")]
    [InlineData("--cached-only", "deno", "run", "--reload", "a.ts")]
    [InlineData("--cached-only", "deno", "test")]
    [InlineData("--cached-only", "deno", "serve", "a.ts")]
    [InlineData("--cached-only", "deno", "bench")]
    [InlineData("--cached-only", "deno", "a.ts")]
    [InlineData("--cached-only", "deno", "test", "--filter", "--cached-only", "a.ts")]
    [InlineData("--cached-only", "deno", "test", "a.ts", "--cached-only")]
    [InlineData("--cached-only", "deno", "a.ts", "--cached-only")]
    [InlineData("--cached-only", "deno", "run", "a.ts", "-c", "x")]
    [InlineData("--cached-only", "deno", "run", "a.ts", "--cached-only")]
    public void ARuntimeThatFetchesWhatAScriptImports_IsToldNotTo(string word, string program, params string[] arguments)
    {
        Install(program);
        File.WriteAllText(Path.Combine(_tree, "a.ts"), "\n");
        Directory.CreateDirectory(Path.Combine(_tree, "tools"));
        File.WriteAllText(Path.Combine(_tree, "tools", "a.js"), "\n");
        var judged = Judge(program, arguments);

        Assert.Equal((null, null, word), (judged.Refusal, judged.Unheld, string.Join(' ', judged.Kept?.Given ?? [])));
        Assert.Equal($"; {program} fetched nothing a script imports, for this machine has no isolation to hold it: what is not there yet is missing ({word}, which this tool gave it)", judged.Kept?.Said);
    }

    /// <summary>A verb of theirs that runs nothing fetched is run as it is, and so is a runtime the call itself told not to fetch.</summary>
    [Theory]
    [InlineData("bun", "build", "a.ts")]
    [InlineData("deno", "run", "--cached-only", "-A", "a.ts")]
    [InlineData("deno", "fmt")]
    [InlineData("deno", "check", "a.ts")]
    [InlineData("deno", "install")]
    [InlineData("deno", "lint")]
    [InlineData("deno", "--version")]
    public void ARuntimesVerbThatRunsNothingFetched_IsRunAsItIs(string program, params string[] arguments)
    {
        Install(program);
        var judged = Judge(program, arguments);

        Assert.Equal((null, null, null), (judged.Refusal, judged.Unheld, judged.Kept));
    }

    /// <summary>What cannot be told not to fetch, or runs what it fetched, is held by the isolation alone.</summary>
    [Theory]
    [InlineData(OwnFirst + "--no-install only as the call's own program: name bun itself, with the script among its words", "cmake", "-E", "env", "bun", "a.ts")]
    [InlineData(OwnFirst + "--cached-only only as the call's own program with its verb as the first word: deno run <options> <script>", "cmake", "-E", "env", "deno", "run", "a.ts")]
    [InlineData(OwnFirst + "--cached-only only as the call's own program with its verb as the first word: deno run <options> <script>", "deno", "-A", "a.ts")]
    [InlineData("by 'bundle' it may run code it fetches", "deno", "bundle", "a.ts")]
    [InlineData("by 'approve-scripts' it may run code it fetches", "deno", "approve-scripts", "x")]
    [InlineData("by 'jupyter' it may run code it fetches", "deno", "jupyter")]
    [InlineData(Fetches, "deno", "run", "--allow-scripts=npm:x", "a.ts")]
    [InlineData("by '-c' it reads its settings from a file the call names, which may have it run scripts of packages: let it find deno.json itself", "deno", "install", "-c", "x.json")]
    [InlineData("by '-c' it reads its settings from a file the call names, which may have it run scripts of packages: let it find deno.json itself", "deno", "run", "--preload", "p.ts", "-c", "x.json", "a.ts")]
    [InlineData("by '-c' it reads its settings from a file the call names, which may have it run scripts of packages: let it find deno.json itself", "deno", "test", "a.ts", "-c", "x.json")]
    [InlineData("by '-c' it reads its settings from a file the call names, which may have it run scripts of packages: let it find deno.json itself", "deno", "lint", "-c", "x.json")]
    [InlineData("by '-c' it reads its settings from a file the call names, which may have it run scripts of packages: let it find deno.json itself", "deno", "check", "-c", "x.json", "a.ts")]
    [InlineData("by '--config=x.json' it reads its settings from a file the call names, which may have it run scripts of packages: let it find deno.json itself", "deno", "run", "--config=x.json", "a.ts")]
    public void ARuntimeThatCannotBeToldNotToFetch_IsHeldByTheIsolation(string why, string program, params string[] arguments)
    {
        Install("bun");
        Install("deno");
        Install(program);
        File.WriteAllText(Path.Combine(_tree, "a.ts"), "\n");
        var judged = Judge(program, arguments);

        Assert.Equal((null, why, null), (judged.Refusal, judged.Unheld, judged.Kept));
    }

    /// <summary>A deno.json that names packages whose scripts run has a plain install run them, and one that names plugins has lint fetch and run those: held by the isolation alone, wherever above the start the file lies.</summary>
    [Fact]
    public void ADenoJson_ThatHasItRunAPackagesCode_IsHeldByTheIsolation()
    {
        Install("deno");
        var file = Path.Combine(_tree, "deno.jsonc");
        File.WriteAllText(file, """{ "allowScripts": ["npm:x"] }""");

        foreach (var verb in new[] { "install", "add", "cache", "ci", "check", "compile", "doc", "publish", "info" })
        {
            Assert.Equal($"'{Above("deno.jsonc")}' names packages whose scripts it runs, which a shell reads", Judge("deno", verb, "a.ts").Unheld);
        }

        // A script runs with the packages that are there, set up by no run of it.
        Assert.Equal(["--cached-only", "--node-modules-dir=manual"], Judge("deno", "test").Kept?.Given);
        Assert.Equal(["--node-modules-dir=manual"], Judge("deno", "run", "--cached-only", "a.ts").Kept?.Given);
        Assert.All(new[] { "fmt", "types", "completions", "clean", "coverage", "help", "--version" }, verb => Assert.Null(Judge("deno", verb).Unheld));

        // One written with an escape may be that name.
        File.WriteAllText(file, """{ "allow\u0053cripts": ["npm:x"] }""");
        Assert.Contains("names packages", Judge("deno", "install").Unheld, StringComparison.Ordinal);
        File.WriteAllText(file, """{ "lint": { "plugins": ["npm:x"] } }""");
        Assert.Contains("names plugins", Judge("deno", "lint").Unheld, StringComparison.Ordinal);
        Assert.Null(Judge("deno", "install").Unheld);
        Assert.Equal(["--cached-only"], Judge("deno", "test").Kept?.Given);
    }

    /// <summary>deno looks for its settings above the file or the directory a call names, not above where it starts alone.</summary>
    [Fact]
    public void ADenoJson_AboveWhatTheCallNames_IsRead()
    {
        Install("deno");
        Directory.CreateDirectory(Path.Combine(_tree, "sub", "in"));
        File.WriteAllText(Path.Combine(_tree, "sub", "in", "a.ts"), "\n");
        File.WriteAllText(Path.Combine(_tree, "sub", "deno.json"), """{ "allowScripts": ["npm:x"], "lint": { "plugins": ["npm:x"] } }""");

        Assert.Null(Judge("deno", "cache", "a.ts").Unheld);
        Assert.Contains("names packages", Judge("deno", "cache", "sub/in/a.ts").Unheld, StringComparison.Ordinal);
        Assert.Contains("names packages", Judge("deno", "install", "--entrypoint", "sub/in/a.ts").Unheld, StringComparison.Ordinal);
        Assert.Contains("names plugins", Judge("deno", "lint", "sub").Unheld, StringComparison.Ordinal);
        Assert.Contains("names packages", Judge("deno", "install", "--entrypoint=sub/in/a.ts").Unheld, StringComparison.Ordinal);
        Assert.Equal(["--cached-only", "--node-modules-dir=manual"], Judge("deno", "run", "-A", "sub/in/a.ts").Kept?.Given);
        Assert.Equal(["--cached-only", "--node-modules-dir=manual"], Judge("deno", "sub/in/a.ts").Kept?.Given);
    }

    /// <summary>A file of settings, and a script, that is a link is read where it leads, as the program reads it.</summary>
    [Fact]
    public void ASettingsFileAndAScript_AreReadWhereTheirLinksLead()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A user makes no link to a file on Windows without a right of its own.");

        foreach (var name in new[] { "bun", "deno", "bundle", "pipenv", "pytest" })
        {
            Install(name);
        }

        string Linked(string name, string text)
        {
            var link = Path.Combine(_tree, name);
            var file = Path.Combine(_root, "far-" + Path.GetFileName(name));
            File.WriteAllText(file, text);
            Directory.CreateDirectory(Path.GetDirectoryName(link)!);
            File.CreateSymbolicLink(link, file);

            return link;
        }

        Linked("deno.json", """{ "allowScripts": ["npm:x"] }""");
        Linked(".bundle/config", "---\nBUNDLE_AUTO_INSTALL: \"true\"\n");
        Linked("Pipfile", "[scripts]\npytest = \"x\"\n");
        Linked("tool.ts", "\n");

        Assert.Contains("names packages", Judge("deno", "install").Unheld, StringComparison.Ordinal);
        Assert.Contains("install what is missing", Judge("bundle", "exec", "pytest").Unheld, StringComparison.Ordinal);
        Assert.Contains("names scripts of its own", Judge("pipenv", "run", "pytest").Refusal, StringComparison.Ordinal);
        Assert.Null(Judge("bun", "tool.ts").Refusal);

        // One that leads nowhere is none.
        File.Delete(Path.Combine(_root, "far-tool.ts"));
        Assert.NotNull(Judge("bun", "tool.ts").Refusal);
    }

    /// <summary>A tree that is reached by a link stands, for a program started in it, where the link leads: its settings are looked for above that place, and none above the link's own spelling.</summary>
    [Fact]
    public void TheSettingsAboveALinkedTree_AreThoseAboveThePlaceItLeadsTo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows starts a program in a directory as it is spelt.");
        var links = Directory.CreateDirectory(Path.Combine(_root, "links")).FullName;
        var tree = Directory.CreateDirectory(Path.Combine(_root, "real", "tree")).FullName;
        var link = Path.Combine(links, "tree");
        Directory.CreateSymbolicLink(link, tree);
        Install("deno");
        Install("pipenv");
        Install("pytest");
        ProgramJudged Linked(string program, params string[] words) => AgentProgramRule.Judge(program, words, Ground(_installed) with { Directory = link });

        File.WriteAllText(Path.Combine(links, "deno.json"), """{ "allowScripts": ["npm:x"] }""");
        File.WriteAllText(Path.Combine(links, "Pipfile"), "[scripts]\npytest = \"x\"\n");
        Assert.Null(Linked("deno", "install").Unheld);
        Assert.Null(Linked("pipenv", "run", "pytest").Refusal);

        File.Move(Path.Combine(links, "deno.json"), Path.Combine(_root, "real", "deno.json"));
        File.Move(Path.Combine(links, "Pipfile"), Path.Combine(_root, "real", "Pipfile"));
        Assert.Contains("names packages", Linked("deno", "install").Unheld, StringComparison.Ordinal);
        Assert.Contains("names scripts of its own", Linked("pipenv", "run", "pytest").Refusal, StringComparison.Ordinal);
    }

    /// <summary>A file of settings that leads to a share is asked for nothing, and taken as one that holds what is looked for; a script of bun's that does is taken for none.</summary>
    [Fact]
    public void ASettingsFileThatLeadsToAShare_CountsAsHoldingTheSetting()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "No drive is another machine's share off Windows.");

        foreach (var name in new[] { "bun", "deno", "bundle", "pytest" })
        {
            Install(name);
        }

        ProgramJudged Led(string file, string program, params string[] words)
            => AgentProgramRule.Judge(program, words, Ground(_installed) with { Files = new LeadsToAShare(new HarnessFactory().FileSystem, file) });

        Assert.Contains("names packages", Led("deno.json", "deno", "install").Unheld, StringComparison.Ordinal);
        Assert.Null(Led("other.json", "deno", "install").Unheld);
        Assert.Contains("install what is missing", Led("config", "bundle", "exec", "pytest").Unheld, StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(_tree, "tool.ts"), "\n");
        Assert.NotNull(Led("tool.ts", "bun", "tool.ts").Refusal);
    }

    /// <summary>A tree that itself lies on a share has its own files read there, a script of bun's and the settings alike; one of them that leads to yet another machine is asked for nothing.</summary>
    [Fact]
    public void ATreeOnAShare_IsAskedForItsOwnFiles_AndNoOtherMachineIs()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "No drive is another machine's share off Windows.");

        foreach (var name in new[] { "bun", "deno", "bundle", "pytest" })
        {
            Install(name);
        }

        const string Share = @"\\tree.example\s\tree";
        IFileSystem shared = new OnTheShare(new HarnessFactory().FileSystem, Share, _tree);
        ProgramJudged On(IFileSystem files, string program, params string[] words)
            => AgentProgramRule.Judge(program, words, Ground(_installed) with { Files = files, Directory = Share });

        File.WriteAllText(Path.Combine(_tree, "a.ts"), "\n");
        Assert.Null(On(shared, "bun", "a.ts").Refusal);
        Assert.NotNull(On(shared, "bun", "none.ts").Refusal);
        Assert.Null(On(shared, "deno", "install").Unheld);
        Assert.Null(On(shared, "bundle", "exec", "pytest").Unheld);
        Assert.Contains("names packages", On(new LeadsToAShare(shared, "deno.json"), "deno", "install").Unheld, StringComparison.Ordinal);

        Directory.CreateDirectory(Path.Combine(_tree, "sub"));
        File.WriteAllText(Path.Combine(_tree, "sub", "deno.json"), """{ "allowScripts": ["npm:x"] }""");
        Assert.Contains("names packages", On(shared, "deno", "cache", "sub/a.ts").Unheld, StringComparison.Ordinal);
        File.Move(Path.Combine(_tree, "sub", "deno.json"), Path.Combine(_tree, "deno.json"));
        Assert.Contains("names packages", On(shared, "deno", "install").Unheld, StringComparison.Ordinal);
    }

    /// <summary>A file system where the directory <paramref name="tree"/> is a share's, <paramref name="share"/>.</summary>
    private sealed class OnTheShare(IFileSystem inner, string share, string tree) : PassThroughFileSystem(inner)
    {
        public override OpenedPath Opened(string spelt, string directory)
            => Path.GetFullPath(spelt, directory) is var whole && whole.StartsWith(Path.GetPathRoot(share)!, StringComparison.Ordinal) ? new OpenedPath(whole, []) : base.Opened(spelt, directory);

        public override PathKind KindOf(string path) => base.KindOf(Here(path));

        public override Stream OpenRead(string path) => base.OpenRead(Here(path));

        private string Here(string path)
            => path.StartsWith(share, StringComparison.Ordinal) ? tree + path[share.Length..]
                : path.StartsWith(Path.GetPathRoot(share)!, StringComparison.Ordinal) ? Path.Combine(tree, "above", Path.GetFileName(path))
                : path;
    }

    /// <summary>A file system where each file of one name leads to another machine, which fails whoever asks for it.</summary>
    private sealed class LeadsToAShare(IFileSystem inner, string name) : PassThroughFileSystem(inner)
    {
        public override OpenedPath Opened(string spelt, string directory)
            => Path.GetFileName(spelt) == name ? new OpenedPath(@"\\attacker.example\s\" + name, []) : base.Opened(spelt, directory);

        public override PathKind KindOf(string path) => path.StartsWith(@"\\attacker.example", StringComparison.Ordinal) ? throw new InvalidOperationException(path) : base.KindOf(path);
    }

    /// <summary>A word that is no file has bun run the script of package.json by that name, which a shell reads: refused everywhere, but where the word can be no script's.</summary>
    [Fact]
    public void AWordOfBunsThatIsNoFile_IsAScriptOfTheProjects()
    {
        Install("bun");

        foreach (var word in new[] { "evil.ts", "tools/evil.js", "https://a/b.ts" })
        {
            Assert.Equal($"'bun' starts, or may start, another program by its word '{word}', and which cannot be told from the call: name that program itself, or run a runner config.json declares with run_runner", Judge("bun", word).Refusal);
        }

        Assert.All(new[] { "./evil.ts", "../evil.ts", Path.Combine(_tree, "evil.ts") }, word => Assert.Null(Judge("bun", word).Refusal));
        File.WriteAllText(Path.Combine(_tree, "evil.ts"), "\n");
        Assert.Null(Judge("bun", "evil.ts").Refusal);
    }

    /// <summary>A script whose first line has a runtime run it gives that runtime no word of this tool's, so the isolation alone holds it.</summary>
    [Fact]
    public void AScriptARuntimeRunsByItsFirstLine_IsHeldByTheIsolation()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows runs no script by its first line.");
        Install("bun");
        Install("deno");

        Assert.Equal(OwnFirst + "--no-install only as the call's own program: name bun itself, with the script among its words", Judge(Script(_tree, "a.ts", $"#!{Path.Combine(_installed, "bun")}\n")).Unheld);
        Assert.StartsWith(OwnFirst + "--cached-only", Judge(Script(_tree, "b", $"#!{Path.Combine(_installed, "deno")} run -A\n")).Unheld, StringComparison.Ordinal);
    }

    /// <summary>npm's version is read of its own package beside the file, and one that is older, or that cannot be read, is held by the isolation alone; so is what another program starts that takes words of the call's.</summary>
    [Fact]
    public void AnNpm_IsHeldByItsVersion()
    {
        const string Older = ", and an npm before 11 runs scripts of packages, which a shell reads, whatever it is told";
        Install("npm");
        Install("npx");
        File.WriteAllText(Path.Combine(_tree, "package.json"), "{}");

        foreach (var (package, unheld) in new (string?, string?)[]
                 {
                     (null, "its version could not be read beside its file" + Older),
                     ("""{ "name": "other", "version": "11.0.0" }""", "its version could not be read beside its file" + Older),
                     ("no json", "its version could not be read beside its file" + Older),
                     ("""{ "name": "npm", "version": "10.9.2" }""", "it is npm 10.9.2" + Older),
                     ("""{ "name": "npm", "version": "11.0.0-pre.0" }""", "it is npm 11.0.0-pre.0" + Older),
                     ("""{ "name": "npm", "version": "11.0.0" }""", null),
                     ("""{ "name": "npm", "version": "12.2.2" }""", null),
                 })
        {
            NpmOf(package);
            Assert.Equal(unheld, Judge("npm", "install").Unheld);
        }

        Assert.Equal("'--ignore-scr=false' is not known to leave the scripts of the packages it installs off, which a shell reads", Judge("npm", "install", "--ignore-scr=false").Unheld);

        foreach (var wide in new[] { "-g", "--global", "--location=global" })
        {
            Assert.Equal($"by '{wide}' it may install for the whole machine, outside what your work may write: install in the project", Judge("npm", "install", wide, "x").Unheld);
        }

        Assert.NotNull(Judge("npm", "link").Refusal);
        Install("cmake");
        ComposerOf("2.9.5");
        Assert.NotNull(Judge("composer", "global", "require", "a/b").Refusal);
        Assert.Same(AgentProgramStarts.HooksOff, Judge("cmake", "-E", "env", "npm", "install").Kept?.Set);
        Assert.Equal(
            "it may run scripts of the project and load code of its packages, and is given --no-scripts --no-plugins only as the call's own program with its verb as the first word",
            Judge("cmake", "-E", "env", "composer", "install").Unheld);
    }

    /// <summary>
    /// On Windows an app execution alias is judged as a link to the program it starts is: one of a shell, of a program on a share and of what was fetched are refused, each by its rule and no share asked, and one of a
    /// language's program is run by the alias itself. One where an agent's work can write is refused whatever it starts.
    /// </summary>
    [Fact]
    public void OnWindows_AnAppExecutionAlias_IsJudgedByTheProgramItStarts()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps an app execution alias.");
        const string Share = @"\\machine.invalid\s\python.exe";
        var alias = Install("python");
        var apart = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(_installed)!, "store")).FullName;
        var (python, shell, own) = (Install("python3", apart), Install("powershell", apart), Install("tool", _tree));
        var fetched = Install("python", Directory.CreateDirectory(Path.Combine(_tree, ".downloads")).FullName);
        ProgramJudged Starting(string of, string starts, string program) => AgentProgramRule.Judge(program, [], Ground(_installed) with { Files = new Aliased(new HarnessFactory().FileSystem, of, starts), Downloads = Path.GetDirectoryName(fetched) });

        Assert.Equal((alias, null, true), (Starting(alias, python, "python").File, Starting(alias, python, "python").Refusal, Starting(alias, python, "python").Known));
        Assert.Contains($"is '{shell}', which is a shell", Starting(alias, shell, "python").Refusal, StringComparison.Ordinal);
        Assert.Contains($"leads to a share, '{Share}'", Starting(alias, Share, "python").Refusal, StringComparison.Ordinal);
        Assert.Contains("which was fetched from the web and is data, never run", Starting(alias, fetched, "python").Refusal, StringComparison.Ordinal);
        Assert.Equal(
            $"'{own}' is an app execution alias of Windows that starts '{python}', and lies where an agent's work can write, where Windows puts none: name the program itself",
            Starting(own, python, own).Refusal);
    }

    /// <summary>The machine's files, one of which is an app execution alias; none of a share is asked for.</summary>
    private sealed class Aliased(IFileSystem inner, string alias, string starts) : PassThroughFileSystem(inner)
    {
        public override string? AliasTargetOf(string path) => string.Equals(path, alias, StringComparison.OrdinalIgnoreCase) ? starts : base.AliasTargetOf(NoShare(path));

        public override PathKind KindOf(string path) => base.KindOf(NoShare(path));

        public override OpenedPath Opened(string spelt, string directory) => base.Opened(NoShare(spelt), directory);

        public override string ResolveLinks(string path) => base.ResolveLinks(NoShare(path));

        private static string NoShare(string path) => PlatformPaths.NamesAShare(path) ? throw new InvalidOperationException(path) : path;
    }

    /// <summary>
    /// npm and composer are told the folder they work in by the call's directory alone: an option of theirs that names one is refused, isolation or none, by any beginning or bundle of it too - npm on Windows would install the
    /// folder it was started in there -, and with an npm another program starts it is held as any other word is.
    /// </summary>
    [Fact]
    public void AnOptionThatNamesTheFolder_IsRefused_ForTheCallsDirectoryDoes()
    {
        const string Elsewhere = " it works in another folder than the one it starts in", Way = ": leave the option out, and name the folder in the call's directory";
        Install("npm");
        NpmOf("""{ "name": "npm", "version": "11.0.0" }""");
        ComposerOf("2.9.5");
        Install("cmake");
        File.WriteAllText(Path.Combine(_tree, "package.json"), "{}");

        foreach (var word in new[] { "--prefix", "--prefix=tools", "--pref", "-C", "-Ctools", "--C", "---C", "-prefix", "---prefix", "---prefix=tools" })
        {
            Assert.Equal($"'npm' is refused: by '{word}'{Elsewhere}, and npm on Windows then installs there the folder it was started in{Way}", Judge("npm", "install", word, "tools").Refusal);
        }

        foreach (var word in new[] { "--working-dir", "--working-dir=tools", "--wor=tools", "-d", "-dtools", "-nd" })
        {
            Assert.Equal($"'composer' is refused: by '{word}'{Elsewhere}{Way}", Judge("composer", "install", word, "tools").Refusal);
        }

        Assert.Null(Judge("npm", "install", "--prefer-offline", "--prod").Unheld);
        Assert.Null(Judge("composer", "require", "a/b", "--with-dependencies", "--dev", "-W", "-wo").Unheld);
        Assert.StartsWith("by '--prefix' it works in another folder", Judge("cmake", "-E", "env", "npm", "install", "--prefix", "tools").Unheld, StringComparison.Ordinal);
    }

    /// <summary>
    /// npm started in a folder with no <c>package.json</c> and no <c>node_modules</c> works in the nearest above that has one, in the tree or out of it, and is refused there, isolation or none, saying so; in one that is a workspace of a folder above
    /// the tree it is told to look for none, before every other word, and one of the tree's own is let be. One another program starts, which cannot be told, is held by the isolation alone.
    /// </summary>
    [Fact]
    public void AnNpm_WorksInTheFolderItStartsIn()
    {
        Install("npm");
        Install("cmake");
        NpmOf(null);
        var web = Directory.CreateDirectory(Path.Combine(_tree, "tools", "web")).FullName;
        var above = Path.Combine(Path.GetDirectoryName(_tree)!, "package.json");
        (string? Above, bool Apart) At(string directory) => AgentProgramRule.NpmsPlace(Ground(_installed).In(directory));
        var stands = PathContainment.PlaceOf(Ground(_installed).Files, _tree);

        File.Delete(above);
        Assert.Equal((null, false), At(web));
        File.WriteAllText(above, """{ "name": "npm", "version": "11.0.0" }""");
        Assert.Equal(Path.GetDirectoryName(stands), At(_tree).Above is { } met ? PathContainment.PlaceOf(Ground(_installed).Files, met) : null);

        File.WriteAllText(Path.Combine(_tree, "package.json"), "{}");
        Assert.Equal((null, false), At(_tree));
        Assert.Equal((OperatingSystem.IsWindows() ? _tree : stands, false), At(web));
        NpmOf("""{ "name": "npm", "version": "11.0.0" }""");
        Assert.EndsWith(
            "the nearest above it that has one: make a package.json there first, holding {} at the least",
            AgentProgramRule.Judge("npm", ["install", "x"], Ground(_installed).In(web)).Refusal,
            StringComparison.Ordinal);

        // What only asks installs nowhere.
        Assert.Equal((null, null), (AgentProgramRule.Judge("npm", ["view", "x", "version"], Ground(_installed).In(web)).Refusal, AgentProgramRule.Judge("npm", ["view", "x", "version"], Ground(_installed).In(web)).Unheld));

        File.WriteAllText(Path.Combine(web, "package.json"), "{}");
        Assert.Equal((null, null), (AgentProgramRule.Judge("npm", ["install", "x"], Ground(_installed).In(web)).Refusal, AgentProgramRule.Judge("npm", ["install", "x"], Ground(_installed).In(web)).Kept!.Given));
        File.WriteAllText(Path.Combine(_tree, "package.json"), """{ "workspaces": ["tools/*"] }""");
        Assert.Equal((null, false), At(web));

        File.WriteAllText(above, """{ "name": "npm", "version": "11.0.0", "workspaces": ["*"] }""");
        var kept = Judge("npm", "install", "x").Kept!;
        Assert.Equal((true, true), (kept.First, kept.Given!.SequenceEqual([AgentProgramStarts.NpmApart])));
        Assert.Contains("it may install above your tree", Judge("cmake", "-E", "env", "npm", "install").Unheld, StringComparison.Ordinal);
    }

    /// <summary>
    /// npm in a workspace of a monorepo whose agent's tree stands in the main checkout's own folder, below the same <c>package.json</c>, stays by itself in the tree, whose root lists the workspace, and is told nothing; where a pattern above
    /// the tree reaches the folder and none of the tree does, it is told to look for no workspaces. Red where any <c>workspaces</c> above the tree counts (NpmWorkspaces.MayLeave).
    /// </summary>
    [Theory]
    [InlineData(false, "a1/.worktrees/t", "\"packages/*\"", "\"packages/*\"")]
    [InlineData(false, ".worktrees/t", "\"packages/*\"", "\"packages/*\"")]
    [InlineData(false, ".worktrees/t", "\"packages/**\"", "\"packages/**\"")]
    [InlineData(false, ".worktrees/t", "\"**\", \"packages/[a-z]*\"", "\"./packages/**/\"")]
    [InlineData(false, ".worktrees/t", "\"packages/[a-z]*\"", "\"packages/[a-z]*\"")]
    [InlineData(false, "trees/t", "\"**\"", "\"packages/web\"")]
    [InlineData(true, "trees/t", "\"**\"", "\"packages/other\"")]
    [InlineData(true, "trees/t", "\"trees/*/packages/*\"", "\"other/*\"")]
    [InlineData(true, ".worktrees/t", "\".worktrees/*/packages/web\"", "\"other/*\"")]
    [InlineData(true, "trees/t", "\"trees/{t,u}/packages/web\"", "\"other/*\"")]
    [InlineData(true, "trees/t", "\"**\"", "\"packages/**\", \"!packages/web\"")]
    [InlineData(false, "trees/t", "\"**\", \"!trees/**\", \"x\"", "\"packages/*\"")]
    public void AnNpmInAWorkspace_IsApart_OnlyWhereAPatternAboveTheTreeReachesIt(bool apart, string tree, string above, string own)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("package.json", $$"""{ "workspaces": [{{above}}] }""");
        temp.WriteFile($"{tree}/package.json", $$"""{ "workspaces": [{{own}}] }""");
        temp.WriteFile($"{tree}/packages/web/package.json", """{ "name": "web" }""");
        temp.WriteFile($"{tree}/packages/core/package.json", """{ "name": "core" }""");
        var ground = Ground(_installed) with { Tree = PathContainment.PlaceOf(Ground(_installed).Files, temp.Combine(tree)) };

        Assert.Equal((null, apart), AgentProgramRule.NpmsPlace(ground.In(PathContainment.PlaceOf(ground.Files, temp.Combine($"{tree}/packages/web")))));
    }

    /// <summary>A word that has npm work in a workspace, which may lie outside the tree, is held by the isolation alone, and so is an <c>.npmrc</c> of the folder it works in by a setting npm's environment cannot overrule; what the environment does overrule is let be.</summary>
    [Fact]
    public void AWorkspaceOfNpms_IsInstalledInByItsOwnFolder()
    {
        Install("npm");
        NpmOf("""{ "name": "npm", "version": "11.0.0" }""");
        Directory.CreateDirectory(Path.Combine(_tree, "web"));
        File.WriteAllText(Path.Combine(_tree, "package.json"), "{}");
        File.WriteAllText(Path.Combine(_tree, "web", "package.json"), "{}");

        foreach (var word in new[] { "-w", "-ws", "-iwr", "--workspace", "--workspace=other", "--workspaces", "--include-workspace-root" })
        {
            Assert.Equal($"by '{word}' it may install in a workspace outside your tree: install in the workspace's own folder, named in the call's directory", Judge("npm", "install", "x", word).Unheld);
        }

        var root = Path.Combine(_tree, ".npmrc");
        var web = Path.Combine(_tree, "web", ".npmrc");
        string? In(string file, string text, string? directory = null)
        {
            File.WriteAllText(file, text);
            var unheld = AgentProgramRule.Judge("npm", ["install"], Ground(_installed).In(directory ?? _tree)).Unheld;
            File.Delete(file);
            return unheld;
        }

        foreach (var name in new[] { "workspace", "workspace[]", "userconfig", "globalconfig", "\"work\\u0073pace\"", "${x}", "\uFEFFworkspace", "workspace;x", "workspace#", "workspace[] ;", "userconfig;", "a b" })
        {
            Assert.Contains("which it may write outside", In(root, $"save-exact=true\n {name} = ../other\n"), StringComparison.Ordinal);
            Assert.Contains("which it may write outside", In(web, $"{name}=../other", Path.Combine(_tree, "web")), StringComparison.Ordinal);
            Assert.Null(In(web, $"{name}=../other"));
        }

        // As a real project's is: a registry of a scope's, its token by a variable, and settings of npm's own.
        Assert.Null(In(root, "; ours\n@acme:registry=https://npm.example.com:8443/api/npm/\n//npm.example.com:8443/api/npm/:_authToken=${NPM_TOKEN}\n//pkgs.example.com/org/My%20Project/~me/npm/registry/:_authToken=${NPM_TOKEN}\nsave-exact=true\nomit[]=dev\n\n  engine-strict = true\nfund\n"));
        // One that names npm's cache or its logs has them kept where npm does by itself; without one the person's own settings say.
        foreach (var (text, set) in new[] { ("save-exact=true\n# cache=x\n", AgentProgramStarts.HooksOff), ("cache=../../x\n", AgentProgramStarts.HooksOffHere), (" logs-dir = ./x\n", AgentProgramStarts.HooksOffHere), ("cache[]=x\n", AgentProgramStarts.HooksOffHere) })
        {
            File.WriteAllText(root, text);
            Assert.Same(set, Judge("npm", "install").Kept?.Set);
            File.Delete(root);
        }

        Assert.Null(In(root, "# workspace=x\ncache=../../x\nlogs-dir=../../x\npack-destination=../../x\nworkspaces=true\n//registry.example.com/:_authToken=${TOKEN}\n"));
    }

    /// <summary>A <c>composer.json</c> that has composer keep its packages, their programs or anything of its own outside the agent's tree, or where its text does not tell, is held by the isolation alone, at the tree's root and in a folder alike.</summary>
    [Fact]
    public void AComposersOwnDirectories_AreOfTheTree()
    {
        ComposerOf("2.9.5");
        Directory.CreateDirectory(Path.Combine(_tree, "web"));
        TestLinks.DirectoryLink(Path.Combine(_tree, "out"), _installed);

        foreach (var folder in new[] { _tree, Path.Combine(_tree, "web") })
        {
            var file = Path.Combine(folder, "composer.json");
            string? Of(string config)
            {
                File.WriteAllText(file, $$"""{ "config": {{config}} }""");
                return AgentProgramRule.Judge("composer", ["install"], Ground(_installed).In(folder)).Unheld;
            }

            Assert.Null(Of("{}"));
            Assert.Null(Of("""{ "vendor-dir": "lib/packages", "bin-dir": "{$vendor-dir}/tools", "sort-packages": true }"""));

            foreach (var outside in new[] { "\"../../lib\"", $"\"{Path.Combine(_tree, "out").Replace('\\', '/')}\"", "\"$HOME/lib\"", "\"~/lib\"", "\"%TEMP%/lib\"", "\"{$home}/lib\"", "\"\\uFEFF../lib\"", "7" })
            {
                foreach (var name in new[] { "vendor-dir", "bin-dir", "cache-dir" })
                {
                    Assert.Contains($"has '{name}' name ", Of($$"""{ "{{name}}": {{outside}} }"""), StringComparison.Ordinal);
                }
            }

            Assert.Contains("does not read", Of("{"), StringComparison.Ordinal);
            Assert.Contains("does not read", Of("""{ "vendor-dir": "../out", "vendor-dir": "lib" }"""), StringComparison.Ordinal);
            File.Delete(file);
        }
    }

    /// <summary>composer's version is read of the sources in its file, and one before 2.2.0, or whose file says none, is held by the isolation alone.</summary>
    [Fact]
    public void AComposer_IsHeldByItsVersion()
    {
        const string Older = ", and a composer before 2.2.0 runs scripts of the project, which a shell reads, whatever it is told";

        foreach (var (version, unheld) in new (string?, string?)[]
                 {
                     (null, "its version could not be read in its file" + Older), ("2.1.14", "it is composer 2.1.14" + Older), ("2.2.0-RC1", "it is composer 2.2.0-RC1" + Older),
                     ("6f1a", "it is composer 6f1a" + Older), ("2.9.5';\n// public const VERSION = '1.0.0", null), ("2.2.0", null), ("2.10.1", null), ("2.10.0-RC1", null),
                 })
        {
            ComposerOf(version);
            Assert.Equal(unheld, Judge("composer", "install").Unheld);
            Assert.Equal(unheld is null, Judge("composer", "show").Kept is not null);
        }

        // A distribution's package: a file that loads the sources beside it, whose notes give examples of the line.
        ComposerOf(null);
        var sources = Path.Combine(Path.GetDirectoryName(_installed)!, "share", "php", "Composer");
        File.WriteAllText(
            Path.Combine(Directory.CreateDirectory(sources).FullName, "Composer.php"),
            "<?php\nclass Composer extends PartialComposer\n{\n    /*\n     * const VERSION = '@package_version@';\n     */\n    public const VERSION = '2.9.5';\n");
        Assert.Null(Judge("composer", "install").Unheld);
    }

    /// <summary>
    /// What fetches a package and runs a program of it is held by the isolation alone, whatever the word names: npm reads what follows the
    /// <c>@</c> as where the package comes from, and an <c>.npmrc</c> may name another. The program itself is run where it is installed.
    /// </summary>
    [Theory]
    [InlineData("npx", "eslint", ".")]
    [InlineData("npx", "eslint@github:a/b", ".")]
    [InlineData("npx", "eslint@npm:other", ".")]
    [InlineData("npx", "eslint@file:../x", ".")]
    [InlineData("npm", "exec", "--", "eslint@file:../x")]
    [InlineData("npm", "x", "eslint")]
    [InlineData("pnpm", "exec", "eslint")]
    [InlineData("pnpm", "dlx", "eslint")]
    [InlineData("yarn", "dlx", "eslint")]
    [InlineData("bun", "x", "eslint")]
    [InlineData("bunx", "eslint")]
    public void AProgramOfAPackageItMayFetch_IsHeldByTheIsolation(string program, params string[] arguments)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows starts none of them, a batch file each.");
        Install(program);
        NpmOf("""{ "name": "npm", "version": "11.0.0" }""");
        var judged = Judge(program, arguments);

        Assert.Equal(
            (null, false, "it runs a program of a package it may fetch, whichever its word or a file's setting names: name the program itself, node_modules/.bin/<program>, once it is installed"),
            (judged.Refusal, judged.Kept is not null, judged.Unheld));
    }

    /// <summary>A program an installed package keeps, named by its link in the project's <c>node_modules/.bin</c>, is run and known by its name; npx with no word, whose command an <c>.npmrc</c> may give, is refused everywhere, and so is npm's <c>init</c> of a package.</summary>
    [Fact]
    public void TheProgramOfAnInstalledPackage_IsRunByItsPath()
    {
        Install("npx");
        Install("npm");
        Assert.EndsWith("name that program itself, or run a runner config.json declares with run_runner", Judge("npx").Refusal, StringComparison.Ordinal);
        Assert.NotNull(Judge("npm", "init", "x").Refusal);
        Assert.NotNull(Judge("npm", "create", "x").Refusal);

        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows starts no link of node_modules/.bin, a batch file each.");
        Install("node");

        foreach (var (name, file) in new[] { ("eslint", "eslint/bin/eslint.js"), ("prettier", "prettier/bin/prettier.cjs"), ("tsc", "typescript/bin/tsc"), ("jest", "jest/bin/jest.js") })
        {
            var script = Script(Path.Combine(_tree, "node_modules", Path.GetDirectoryName(file)!), Path.GetFileName(file), "#!/usr/bin/env node\n");
            var link = Path.Combine(Directory.CreateDirectory(Path.Combine(_tree, "node_modules", ".bin")).FullName, name);
            File.CreateSymbolicLink(link, script);
            var judged = Judge(link, ".");
            Assert.Equal((null, true, null), (judged.Refusal, judged.Known, judged.Unheld));
        }
    }

    /// <summary>What fetches a package and runs code of it is held by the isolation alone, whichever the word names - a known program's among them - and so is what installs for the whole machine; each said by name.</summary>
    [Theory]
    [InlineData(Fetches, "uvx", "ruff")]
    [InlineData(Fetches, "uvx", "--from", "git+https://a/b", "ruff")]
    [InlineData(Fetches, "uvx", "ruff@1")]
    [InlineData(Fetches, "uv", "tool", "run", "ruff")]
    [InlineData(Fetches, "pipx", "run", "ruff")]
    [InlineData(Fetches, "pipx", "run", "--spec", "git+https://a/b", "ruff")]
    [InlineData("by '--with' it fetches a package and runs code of it", "uv", "run", "--with", "x", "pytest")]
    [InlineData("by '--with' it fetches a package and runs code of it", "uv", "run", "--with=x", "pytest")]
    [InlineData(Fetches, "dotnet", "tool", "exec", "ruff")]
    [InlineData(Fetches, "dotnet", "tool", "execute", "ruff")]
    [InlineData(Fetches, "dotnet", "tool", "-d", "exec", "ruff")]
    [InlineData(Fetches, "dnx", "ruff")]
    [InlineData(Fetches, "deno", "init", "--npm", "x")]
    [InlineData(Fetches, "deno", "i", "--allow-scripts=npm:x", "npm:x")]
    [InlineData("by 'i' it installs for the whole machine, outside what your work may write", "deno", "i", "-g", "x")]
    [InlineData("by 'tool install' it installs for the whole machine, outside what your work may write", "dotnet", "tool", "install", "--global:true", "x")]
    [InlineData("by 'pub global' it installs for the whole machine, outside what your work may write", "dart", "pub", "-v", "global", "activate", "x")]
    [InlineData("by 'pub global' it installs for the whole machine, outside what your work may write", "flutter", "pub", "-C", ".", "global", "activate", "x")]
    [InlineData("by 'profile' it installs for the whole machine, outside what your work may write", "nix", "profile", "install", "x")]
    [InlineData("it installs for the whole machine, outside what your work may write", "nix-env", "-i", "x")]
    [InlineData("it fetches 'x@latest' and runs it", "go", "run", "-buildmode", "exe", "x@latest")]
    [InlineData("it fetches 'x@latest' and runs it", "go", "run", "-race", "-covermode", "set", "-pkgdir", "a", "x@latest")]
    [InlineData("it fetches 'x@' and runs it", "dart", "run", "--packages", "a", "x@")]
    [InlineData("by 'config' it may run code of packages" + Builds, "pip", "config", "set", "a", "b")]
    [InlineData("by 'install' it may run code of packages" + Builds, "python", "-m", "pip.__main__", "install", "x")]
    [InlineData("by 'env' it may write settings of the user's, outside what your work may write", "go", "env", "-w", "GOFLAGS=-toolexec=x")]
    [InlineData("by 'nuget add' it may write settings of the user's, outside what your work may write", "dotnet", "nuget", "add", "source", "x")]
    [InlineData("by 'dev-certs' it may write settings of the user's, outside what your work may write", "dotnet", "dev-certs", "https", "--trust")]
    [InlineData("by 'config' it may write settings of the user's, outside what your work may write", "flutter", "config", "--a")]
    [InlineData("by 'env' it may run code of packages" + Builds, "hatch", "env", "show")]
    [InlineData("by 'show' it may run code of packages" + Builds, "pdm", "show", "x")]
    [InlineData("by 'show' it may run code of packages" + Builds, "poetry", "show", "-l")]
    [InlineData("by 'install' it may run code of packages" + Builds, "python", "-X", "dev", "-W", "ignore", "-m", "poetry", "install")]
    [InlineData("by 'install' it may run code of packages" + Builds, "python", "-Impip", "install", "x")]
    [InlineData(Fetches, "python", "-Im", "pipx", "run", "ruff")]
    [InlineData(Fetches, "gem", "exec", "x")]
    [InlineData(Fetches, "deno", "add", "--allow-scripts", "npm:x")]
    [InlineData("it fetches 'x@latest' and runs it", "go", "run", "x@latest")]
    [InlineData("it fetches 'x@v1' and runs it", "go", "-C", "a", "run", "-tags", "t", "x@v1", "b")]
    [InlineData("it fetches 'x@' and runs it", "dart", "run", "x@")]
    [InlineData("it fetches 'a:b:1:goal' and runs it", "mvn", "-q", "a:b:1:goal")]
    [InlineData("it fetches 'https://a/b.ts' and runs it", "deno", "run", "-A", "https://a/b.ts")]
    [InlineData("it fetches 'npm:x' and runs it", "deno", "run", "npm:x")]
    [InlineData("it fetches 'https://a/b.ts' and runs it", "deno", "test", "https://a/b.ts")]
    [InlineData("by 'install' it installs for the whole machine, outside what your work may write", "cargo", "install", "x")]
    [InlineData("by 'install' it installs for the whole machine, outside what your work may write", "cargo", "+nightly", "--locked", "install", "x")]
    [InlineData("by 'install' it installs for the whole machine, outside what your work may write", "go", "install", "./...")]
    [InlineData("by 'tool install' it installs for the whole machine, outside what your work may write", "dotnet", "tool", "install", "-g", "x")]
    [InlineData("by 'tool update' it installs for the whole machine, outside what your work may write", "dotnet", "tool", "update", "x", "--tool-path=/usr/bin")]
    [InlineData("by 'workload install' it installs for the whole machine, outside what your work may write", "dotnet", "workload", "install", "x")]
    [InlineData("by 'new install' it installs for the whole machine, outside what your work may write", "dotnet", "new", "install", "x")]
    [InlineData("by 'tool install' it installs for the whole machine, outside what your work may write", "uv", "tool", "install", "x")]
    [InlineData("by 'python install' it installs for the whole machine, outside what your work may write", "uv", "python", "install")]
    [InlineData("by 'install' it installs for the whole machine, outside what your work may write", "pipx", "install", "x")]
    [InlineData("by 'install' it installs for the whole machine, outside what your work may write", "deno", "install", "-g", "x")]
    [InlineData("by 'pub global' it installs for the whole machine, outside what your work may write", "dart", "pub", "global", "activate", "x")]
    [InlineData("by 'install' it may run code of packages" + Builds, "pip", "install", "x")]
    [InlineData("by 'install' it may run code of packages" + Builds, "pip3", "install", "--only-binary=:all:", "x")]
    [InlineData("by 'download' it may run code of packages" + Builds, "pip", "download", "x")]
    [InlineData("by 'install' it may run code of packages" + Builds, "python", "-m", "pip", "install", "x")]
    [InlineData("by 'install' it may run code of packages" + Builds, "python3", "-I", "-mpip", "install", "x")]
    [InlineData("by 'build' it may run code of the packages it installs", "python", "-m", "build")]
    [InlineData("by 'sync' it may run code of packages" + Builds, "uv", "sync")]
    [InlineData("by 'pip' it may run code of packages" + Builds, "uv", "pip", "install", "x")]
    [InlineData("by 'lock' it may run code of packages" + Builds, "uv", "lock")]
    [InlineData("by 'install' it may run code of packages" + Builds, "poetry", "install")]
    [InlineData("by 'install' it may run code of packages" + Builds, "pipenv", "install", "x")]
    [InlineData("by 'add' it may run code of packages" + Builds, "pdm", "add", "x")]
    [InlineData("by 'build' it may run code of packages" + Builds, "hatch", "build")]
    [InlineData("by 'install' it may run code of packages" + Builds, "conda", "install", "x")]
    [InlineData("by 'install' it may run code of packages" + Builds, "pixi", "install")]
    [InlineData("by 'install' it may run code of packages" + Builds, "gem", "install", "x")]
    [InlineData("it may run code of packages" + Builds, "bundle")]
    [InlineData("'a/npm-cli.js' is the package manager npm's own program: name npm itself", "node", "a/npm-cli.js", "install")]
    [InlineData("'composer.phar' is the package manager composer's own program: name composer itself", "php", "-d", "memory_limit=-1", "composer.phar", "install")]
    [InlineData("by '-MCPAN' it may run code of the packages it installs", "perl", "-MCPAN", "-e", "1")]
    public void WhatRunsAStrangersCode_IsHeldByTheIsolation(string why, string program, params string[] arguments)
    {
        Install(program);
        Install("ruff");
        Install("pytest");
        var judged = Judge(program, arguments);

        Assert.Equal((null, why, null), (judged.Refusal, judged.Unheld, judged.Kept));
    }

    private const string Fetches = "it fetches a package and runs code of it, whichever its word names";
    private const string Builds = " as it builds or installs them, and nothing it can be told is proven to keep it from that";

    /// <summary>A program whose name tells no kind of one, as a batch file's, is judged of the downloads as any that is not known.</summary>
    [Fact]
    public void AProgramOfNoKind_IsJudgedOfTheDownloads()
    {
        var (ground, words, _) = Fetching("tool.cmd", ["D/x"]);

        Assert.StartsWith($"is given '{words[0]}', which was fetched from the web", AgentProgramData.Of("tool.cmd", own: false, ["tool.cmd", .. words], starts: false, ground).Refusal, StringComparison.Ordinal);
    }

    /// <summary>A word that is itself a command - a build's event, a value make pastes into a line of its shell, a launcher, an editor - is refused everywhere, for the call hands it to a shell or starts it unread.</summary>
    [Theory]
    [InlineData("dotnet", "build", "-p:PostBuildEvent=echo a")]
    [InlineData("dotnet", "test", "/p:A=1;prebuildevent = echo a")]
    [InlineData("dotnet", "publish", "--property", "PostBuildEvent=echo a")]
    [InlineData("dotnet", "msbuild", "-property:CscToolExe=x")]
    [InlineData("dotnet", "build", "-p:A=x&y")]
    [InlineData("msbuild", "a.sln", "/p:PreLinkEvent=x")]
    [InlineData("make", "foo", "CC=echo a; echo b")]
    [InlineData("make", "CFLAGS=`x`")]
    [InlineData("make", "RM=sh x.sh")]
    [InlineData("make", "CC=s\\h -c x")]
    [InlineData("make", "CC=/bin/[s]h x")]
    [InlineData("make", "CC=/bin/s?")]
    [InlineData("make", "CC=x #")]
    [InlineData("make", "CC=git push")]
    [InlineData("make", "CC=@git push")]
    [InlineData("make", "CC=A=1 git push")]
    [InlineData("make", "CC=! git push")]
    [InlineData("make", "CC=eval x")]
    [InlineData("make", "CC=. x.sh")]
    [InlineData("make", "CC=ccache git push")]
    [InlineData("make", "CC=uv run git push")]
    [InlineData("make", "CC=env gcc")]
    [InlineData("make", "foo", "CC=cmake", "CFLAGS=-E env git x")]
    [InlineData("make", "foo", "CC=uv", "CFLAGS=run ssh x")]
    [InlineData("make", "foo", "CC=gcc", "CFLAGS=-O2 -wrapper x,y")]
    [InlineData("make", "foo", "CC=gcc", "CFLAGS=-fplugin=x")]
    [InlineData("cmake", "-DCMAKE_C_FLAGS=-O2 -wrapper x,y", ".")]
    [InlineData("cmake", "-DCMAKE_EXE_LINKER_FLAGS=-fuse-ld=/x", ".")]
    [InlineData("nmake", "CC=$(X)")]
    [InlineData("nmake", "CC=g^it push")]
    [InlineData("bmake", "CC=${X:sh}")]
    [InlineData("cmake", "--build", "b", "--", "X=$(shell x)")]
    [InlineData("cmake", "--build", "b", "--", "--eval=x")]
    [InlineData("cmake", "--build", "b", "--", "-E", "x")]
    [InlineData("cmake", "--build", "b", "--", "SHELL=x")]
    [InlineData("cmake", "--build", "b", "--", "X!=x")]
    [InlineData("cmake", "-DCMAKE_C_CLANG_TIDY=cmake;-E;chdir;a;b", ".")]
    [InlineData("cmake", "-DCMAKE_CROSSCOMPILING_EMULATOR=git;push", ".")]
    [InlineData("cmake", "-DCMAKE_C_CPPCHECK=env;x", ".")]
    [InlineData("cmake", "-DCMAKE_C_COMPILER_LAUNCHER=git", ".")]
    [InlineData("dotnet", "run", "-p:StartAction=Program", "-p:StartProgram=git")]
    [InlineData("bundle", "gem", "x", "-be", "y")]
    [InlineData("pnpm", "install", "--config.script-shell=x")]
    [InlineData("gmake", "AR=a|b")]
    [InlineData("ninja", "-t", "msvc", "--", "x")]
    [InlineData("ninja", "-tmsvc", "--", "x")]
    [InlineData("ninja", "-C", "b", "-t", "browse", "a")]
    [InlineData("cmake", "-DCMAKE_C_COMPILER_LAUNCHER=a;b", ".")]
    [InlineData("cmake", "-D", "CMAKE_CXX_LINKER_LAUNCHER:STRING=sh", ".")]
    [InlineData("cmake", "-DCMAKE_C_COMPILE_OBJECT=echo a", ".")]
    [InlineData("cmake", "-DCMAKE_CXX_FLAGS=-O2; echo a", ".")]
    [InlineData("cmake", "-DCMAKE_MAKE_PROGRAM=/bin/sh", ".")]
    [InlineData("cmake", "--build", ".", "--", "CC=a; b")]
    [InlineData("cmake", "--build", ".", "--", "-t", "msvc")]
    [InlineData("bundle", "gem", "x", "-e", "y")]
    [InlineData("npm", "fund", "x", "--browser", "y")]
    [InlineData("npm", "install", "--gi=x")]
    [InlineData("npm", "install", "--git=x")]
    [InlineData("npm", "install", "--script-shell=x")]
    [InlineData("npm", "install", "-browser", "x")]
    [InlineData("npm", "exec", "eslint", "--script-shell=x")]
    [InlineData("npx", "--script-shell", "x", "eslint")]
    [InlineData("rustc", "a.rs", "-Clink-arg=-wrapper")]
    [InlineData("go", "build", "-ldflags=-extldflags=-wrapper")]
    [InlineData("dotnet", "build", "-p:A=x%26y")]
    [InlineData("dotnet", "build", "--", "-p:PostBuildEvent=x")]
    [InlineData("dotnet", "test", "--", "RunConfiguration.DotNetHostPath=x")]
    [InlineData("meson", "compile", "--ninja-args=-t")]
    [InlineData("pnpm", "install", "--script-shell=x")]
    [InlineData("cargo", "rustc", "--", "-Clinker=x")]
    [InlineData("cargo", "rustc", "--", "-C", "linker=x")]
    [InlineData("go", "build", "-ldflags=-extld=x")]
    [InlineData("go", "test", "-ldflags", "-s -extld x")]
    [InlineData("mvn", "test", "-Djvm=x")]
    public void AWordThatIsACommand_IsRefusedEverywhere(string program, params string[] arguments)
    {
        Install(program);

        Assert.NotNull(Judge(program, arguments).Refusal);
    }

    /// <summary>A verb of two words is looked for in one pass, however often its first stands: a square of these words would not end.</summary>
    [Fact]
    public void AVerbOfTwoWords_IsLookedForOnce()
    {
        Install("pip");
        var words = Enumerable.Repeat(new[] { "-v", "config" }, 200_000).SelectMany(pair => pair).ToArray();

        Assert.Null(Judge("pip", words).Refusal);
        Assert.NotNull(Judge("pip", [.. words, "-v", "edit"]).Refusal);
    }

    /// <summary>What each program of a chain is held by is looked for up to the one it starts: a square of these words would not end.</summary>
    [Fact]
    public void AChainOfDotnets_IsReadOnce()
    {
        Install("dotnet");
        var words = Enumerable.Repeat(new[] { "tool", "run", "dotnet" }, 200_000).SelectMany(link => link).ToArray();

        Assert.Null(Judge("dotnet", [.. words, "build"]).Refusal);
        Assert.NotNull(Judge("dotnet", [.. words, "test", "--", "RunConfiguration.DotNetHostPath=x"]).Refusal);
    }

    /// <summary>The settings a build is given every day are given as ever.</summary>
    [Theory]
    [InlineData("dotnet", "build", "-p:Version=1.0;Configuration=Release")]
    [InlineData("dotnet", "test", "--filter", "PostBuildEventTests")]
    [InlineData("dotnet", "run", "--", "PostBuildEvent=x")]
    [InlineData("make", "CC=clang", "CFLAGS=-O2 -g", "-j8")]
    [InlineData("make", "CC=ccache gcc", "PREFIX=/usr/local", "srcdir=.", "LIBS=", "MODE=release")]
    [InlineData("make", "CPPFLAGS=-I/usr/include/git -DX=1", "CMAKE_ARGS=-Bbuild --config Release", "ARGS=--prefix=/usr")]
    [InlineData("dotnet", "build", "-p:RepositoryType=git")]
    [InlineData("nmake", "OUTDIR=C:\\out")]
    [InlineData("cmake", "-DCMAKE_CXX_CLANG_TIDY=clang-tidy;-checks=*", "-DCMAKE_CROSSCOMPILING_EMULATOR=qemu-arm;-L;a", ".")]
    [InlineData("ninja", "-t", "clean")]
    [InlineData("ninja", "-C", "b", "test")]
    [InlineData("cmake", "-DCMAKE_BUILD_TYPE=Release", "-DCMAKE_PREFIX_PATH=a;b", "-DCMAKE_C_COMPILER_LAUNCHER=ccache", "-DCMAKE_CXX_FLAGS=-O2 -g", ".")]
    [InlineData("cmake", "--build", ".", "--", "-j8", "CC=clang")]
    [InlineData("cargo", "clippy", "--", "-D", "warnings")]
    [InlineData("go", "build", "-ldflags=-s -w -X main.v=1")]
    [InlineData("go", "env", "GOPATH")]
    [InlineData("cmake", "-DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded$<$<CONFIG:Debug>:Debug>", ".")]
    [InlineData("cmake", "-DCMAKE_C_COMPILER=C:/Program Files/LLVM/bin/clang.exe", ".")]
    [InlineData("mvn", "-DskipTests", "-DargLine=-Xmx1g", "package")]
    public void ASettingOfEveryDay_IsGiven(string program, params string[] arguments)
    {
        Install(program);

        Assert.Equal((null, null), (Judge(program, arguments).Refusal, Judge(program, arguments).Unheld));
    }

    /// <summary>What reads, fetches without running, or runs the project's own work is run as ever.</summary>
    [Theory]
    [InlineData("pip", "list")]
    [InlineData("pip", "--version")]
    [InlineData("python", "-m", "pip", "show", "x")]
    [InlineData("python", "-m", "pytest", "install")]
    [InlineData("python", "a.py", "pip")]
    [InlineData("pip", "config", "list")]
    [InlineData("python", "-c", "-m", "pip", "install")]
    [InlineData("python", "-c", "print(1)", "pip")]
    [InlineData("python", "-Wignore", "-m", "pytest")]
    [InlineData("dotnet", "build", "@x.rsp")]
    [InlineData("dotnet", "run", "--project", "a", "--", "@x")]
    [InlineData("nix", "build")]
    [InlineData("gem", "list")]
    [InlineData("cargo", "build")]
    [InlineData("cargo", "+nightly", "test", "install")]
    [InlineData("cargo", "add", "x")]
    [InlineData("cargo", "--color", "always", "fetch")]
    [InlineData("cargo", "nextest", "run")]
    [InlineData("go", "run", ".", "a@b")]
    [InlineData("go", "get", "x@latest")]
    [InlineData("go", "mod", "download")]
    [InlineData("go", "test", "./...", "-run", "install")]
    [InlineData("dotnet", "build")]
    [InlineData("dotnet", "add", "package", "x")]
    [InlineData("dotnet", "tool", "install", "x")]
    [InlineData("dotnet", "tool", "restore")]
    [InlineData("dotnet", "--roll-forward", "Major", "a.dll", "install")]
    [InlineData("dotnet", "user-secrets", "list")]
    [InlineData("dart", "run", "bin/a.dart", "a@b")]
    [InlineData("dart", "pub", "get")]
    [InlineData("mvn", "package")]
    [InlineData("meson", "subprojects", "download")]
    [InlineData("mvn", "dependency:tree", "-Da=b:c:d")]
    [InlineData("deno", "add", "npm:x")]
    [InlineData("deno", "install")]
    [InlineData("node", "a.js", "npm-cli.js")]
    public void WhatRunsNoStrangersCode_IsRun(string program, params string[] arguments)
    {
        Install(program);
        Install("cargo-nextest");
        var judged = Judge(program, arguments);

        Assert.Equal((null, true, null, null), (judged.Refusal, judged.Known, judged.Unheld, judged.Kept));
    }

    /// <summary>uv's run is let run what is installed, its environment keeping it from fetching, building or installing first; and what another program's verb starts, none of its own, is judged as that program.</summary>
    [Fact]
    public void UvsRun_InstallsNothing_AndAVerbOfAnothersIsThatProgram()
    {
        Install("uv");
        Install("pytest");
        var kept = Judge("uv", "run", "pytest").Kept!;
        Assert.Equal(["UV_NO_BUILD=1", "UV_NO_SYNC=1", "UV_OFFLINE=1", "UV_PYTHON_DOWNLOADS=never"], kept.Set!.Select(each => $"{each.Key}={each.Value}").Order(StringComparer.Ordinal));
        Assert.Equal("; uv fetched and installed nothing first, for this machine has no isolation to hold a package: what is not installed yet is missing", kept.Said);

        // A language's version after a manager's name is off it.
        Assert.Equal("by 'install' it may run code of packages" + Builds, AgentProgramStarts.HooksOf("pip3.12", ["pip3.12", "install", "x"], called: true, () => null)?.Unheld);

        // bundler runs what is installed; a project's own setting that it install the rest goes before the environment.
        Install("bundle");
        Assert.Equal((null, "false"), (Judge("bundle", "exec", "pytest").Unheld, Judge("bundle", "exec", "pytest").Kept!.Set!["BUNDLE_AUTO_INSTALL"]));
        Assert.Same(AgentProgramStarts.UvOff, Judge("uv", "venv", "--python", "3.9").Kept?.Set);
        Assert.Null(Judge("uv", "pip", "list").Unheld);
        Install("python");
        Assert.Equal((null, true), (Judge("python", "-m", "uv", "run", "pytest").Refusal, Judge("python", "-m", "uv", "run", "pytest").Known));
        Assert.Contains("'bash' is a shell", Judge("python", "-m", "uv", "run", "bash").Refusal, StringComparison.Ordinal);
        var setting = Path.Combine(Directory.CreateDirectory(Path.Combine(_tree, ".bundle")).FullName, "config");
        File.WriteAllText(setting, "---\nBUNDLE_AUTO_INSTALL: \"true\"\n");
        Assert.Equal((null, $"'{Above("config", ".bundle")}' has it install what is missing, which may run code of packages"), (Judge("bundle", "exec", "pytest").Refusal, Judge("bundle", "exec", "pytest").Unheld));
        var below = Directory.CreateDirectory(Path.Combine(_tree, "sub", ".bundle")).FullName;
        File.WriteAllText(Path.Combine(below, "config"), "---\n");
        Assert.StartsWith($"'{Above("config", ".bundle")}' has it install", AgentProgramRule.Judge("bundle", ["exec", "pytest"], Ground(_installed) with { Directory = Path.Combine(_tree, "sub") }).Unheld, StringComparison.Ordinal);

        foreach (var (program, name) in new[] { ("cargo", "cargo-foo"), ("dotnet", "dotnet-foo") })
        {
            Install(program);
            Assert.Equal((null, false), (Judge(program, "foo").Refusal, Judge(program, "foo").Known));
            Assert.Equal((null, false), (Judge(program, program == "cargo" ? "--locked" : "-d", "foo").Refusal, Judge(program, "foo").Known));
            Install(name);
            Assert.Equal((null, false), (Judge(program, "foo", "-c", "x").Refusal, Judge(program, "foo", "-c", "x").Known));
        }
    }

    /// <summary>A composer installed, whose file says <paramref name="version"/> as its sources do; none where null.</summary>
    private void ComposerOf(string? version)
        => File.AppendAllText(Install("composer"), version is null ? "x" : $"<?php\nclass Composer extends PartialComposer\n{{\npublic const VERSION = '{version}';\n");

    /// <summary>What stands beside the installed programs as the package npm is of; nothing where null.</summary>
    private void NpmOf(string? package)
    {
        var file = Path.Combine(Path.GetDirectoryName(_installed)!, "package.json");
        File.Delete(file);

        if (package is not null)
        {
            File.WriteAllText(file, package);
        }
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
            // What one name is replaced by is never read for the other: a temporary directory's own name may end in a D.
            [.. arguments.Select(word => string.Join(_root, word.Split("ROOT").Select(part => part.Replace("D/", downloads + Path.DirectorySeparatorChar, StringComparison.Ordinal))))],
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

    /// <summary>What only stands in a program's place is named to the agent, by the program's name and by that entry's own path, and it is not sent to give a path; a program after it on the PATH is run.</summary>
    [Fact]
    public void AnEntryInAProgramsPlace_IsNamed_AndTheAgentIsNotSentToItsPath()
    {
        var stub = Install("python", Path.Combine(_installed, "apps"));
        var python = Install("python");
        var said = DssHarness.Core.Platform.IFilePermissions.StandIn(stub);
        ProgramJudged Judged(string program, params string[] directories)
            => Ground(string.Join(Path.PathSeparator, directories)) is var ground
                ? AgentProgramRule.Judge(program, ["a.py"], ground with { IsExecutable = file => file != stub && ground.IsExecutable(file), StandsIn = file => file == stub }) : throw new InvalidOperationException();

        Assert.Equal(new ProgramJudged(null, $"there is no program 'python': {said}", Missing: true), Judged("python", Path.GetDirectoryName(stub)!));
        Assert.Equal(new ProgramJudged(null, $"there is no program '{stub}': {said}", Missing: true), Judged(stub, Path.GetDirectoryName(stub)!));
        Assert.Equal(python, Judged("python", Path.GetDirectoryName(stub)!, _installed).File);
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

        // Python is known to take code after an option, and none of these words is any.
        var judged = Judge("python", "x.py");
        Assert.Empty(judged.Texts!);
        Assert.Equal(new ProgramJudged(shim, null) { Known = true, Texts = judged.Texts, CodeFile = judged.CodeFile }, judged);
        Assert.Equal($"'{gradlew}' is the script '{gradlew}', whose first line has '/bin/sh' run it, and that {Lies}", Real(Judge(gradlew).Refusal));
        Assert.Equal($"'{over}' is the script '{gradlew}', whose first line has '/bin/sh' run it, and that {Lies}", Real(Judge(over).Refusal));
        Assert.Equal($"'{bare}' is '{bare}', which is no program of this system's own form and has no #! line to say what runs it, so a shell would", Real(Judge(bare).Refusal));
        Assert.Equal($"'{link}' is '{real}', which {Shell}", Judge(link).Refusal);

        // macOS keeps the temporary directory behind a link, so a file's own place is spelt past it.
        string? Real(string? said) => said?.Replace(new PhysicalFileSystem(FilePermissionsFactory.Create()).ResolveLinks(_tree), _tree, StringComparison.Ordinal);
    }

    /// <summary>
    /// On Windows the batch file a package manager wrote for a program of a package is never started: its script is, by the Node.js on the PATH - never one the agent put beside it -, known by the
    /// name it was put there under as the link is on Linux; a script that is not there, or a file the agent wrote otherwise, leaves the batch file refused.
    /// </summary>
    [Fact]
    public void OnWindows_TheScriptOfAnInstalledProgram_IsStartedInItsBatchFilesPlace()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows starts a batch file through cmd.exe; no other system does.");
        var node = Install("node");
        var bin = Path.Combine(_tree, "node_modules", ".bin");
        Install("node", bin);

        foreach (var (name, known) in new[] { ("eslint", true), ("frobnicate", false) })
        {
            var script = Script(Path.Combine(_tree, "node_modules", name, "bin"), "run.js", "1\n");
            var batch = Script(bin, name + ".cmd", NodeShimsTests.ByNpm($@"..\{name}\bin\run.js"));

            foreach (var called in new[] { "node_modules/.bin/" + name, @"node_modules\.bin\" + name + ".cmd", batch })
            {
                Assert.Equal(new ProgramJudged(script, null) { By = (node, batch, null), Known = known }, Judge(called, "a&b", "%PATH%"));
            }
        }

        var gone = Script(bin, "gone.cmd", NodeShimsTests.ByNpm(@"..\gone\run.js"));
        var own = Script(bin, "own.cmd", "@calc.exe\r\n" + NodeShimsTests.ByNpm(@"..\eslint\bin\run.js"));
        var far = Script(bin, "far.cmd", NodeShimsTests.ByPnpm(@"..\eslint\bin\run.js", @"C:\m;\\far\m"));
        Assert.All([gone, own, far], file => Assert.StartsWith($"'{file}' is the batch file '{file}', which Windows starts through cmd.exe", Judge(file).Refusal, StringComparison.Ordinal));

        File.Delete(node);
        Assert.StartsWith("'node_modules/.bin/eslint' is the batch file ", Judge("node_modules/.bin/eslint").Refusal, StringComparison.Ordinal);
    }

    /// <summary>
    /// On Windows npm is the script npm says its batch file starts, held to every rule Linux and macOS hold it to: from npm 11 on its packages' scripts are off, an older one is held by the
    /// isolation, and a script of the project's, or a program of a package, is refused. pnpm is its batch file's script, and nothing keeps it from its packages' scripts.
    /// </summary>
    [Fact]
    public void OnWindows_NpmAndPnpm_AreJudgedAsTheirScriptsAre()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows starts a batch file through cmd.exe; no other system does.");
        var node = Install("node");
        var npm = Script(_installed, "npm.cmd", "@ECHO OFF\r\n");
        var package = Path.Combine(_installed, "node_modules", "npm");
        var cli = Script(Path.Combine(package, "bin"), "npm-cli.js", "1\n");
        ProgramJudged Npm(params string[] words) => AgentProgramRule.Judge("npm", words, Ground(_installed) with { Npm = (node, cli) });

        Script(package, "package.json", """{ "name": "npm", "version": "11.0.0" }""");
        var kept = Npm("install");
        Assert.Equal((cli, (node, npm, (string?)null), true, null), (kept.File, kept.By!.Value, kept.Known, kept.Unheld));
        Assert.Same(AgentProgramStarts.HooksOff, kept.Kept!.Set);
        Assert.EndsWith("name that program itself, or run a runner config.json declares with run_runner", Npm("run", "build").Refusal, StringComparison.Ordinal);
        Assert.EndsWith("name that program itself, or run a runner config.json declares with run_runner", Npm("exec", "eslint").Refusal, StringComparison.Ordinal);

        Script(package, "package.json", """{ "name": "npm", "version": "10.9.0" }""");
        Assert.StartsWith("it is npm 10.9.0, ", Npm("install").Unheld, StringComparison.Ordinal);
        Assert.StartsWith($"'npm' is the batch file '{npm}'", Judge("npm", "install").Refusal, StringComparison.Ordinal);

        var pnpm = Script(Path.Combine(_installed, "node_modules", "pnpm", "bin"), "pnpm.cjs", "1\n");
        var batch = Script(_installed, "pnpm.cmd", NodeShimsTests.ByPnpm(@"node_modules\pnpm\bin\pnpm.cjs", @"C:\m"));
        var judged = Judge("pnpm", "install");
        Assert.Equal((pnpm, (node, batch, @"C:\m"), true), (judged.File, judged.By!.Value, judged.Known));
        Assert.StartsWith("it may run scripts of the packages it installs", judged.Unheld, StringComparison.Ordinal);
        Assert.NotNull(Judge("pnpm", "run", "x").Refusal);

        // Its version is read beside it, so one in a place an agent's work can write is none.
        Script(Path.Combine(_tree, "npm"), "package.json", """{ "name": "npm", "version": "11.0.0" }""");
        var written = Script(Path.Combine(_tree, "npm", "bin"), "npm-cli.js", "1\n");
        Assert.StartsWith($"'npm' is the batch file '{npm}'", AgentProgramRule.Judge("npm", ["install"], Ground(_installed) with { Npm = (node, written) }).Refusal, StringComparison.Ordinal);
    }

    /// <summary>An npm whose version is not beside its file is one of a version manager's or corepack's, which may fetch another: a verb that only reads is held too; npm's own, of any age, is not.</summary>
    [Theory]
    [InlineData("list")]
    [InlineData("--version")]
    public void AnNpmThatPicksAnother_IsHeldWhateverItsVerb(string verb)
    {
        Install("npm");
        NpmOf(null);
        Assert.Equal("its version could not be read beside its file, so whatever its verb it may first fetch and run the npm the project names", Judge("npm", verb).Unheld);
        NpmOf("""{ "name": "corepack", "version": "0.34.0" }""");
        Assert.NotNull(Judge("npm", verb).Unheld);
        NpmOf("""{ "name": "npm", "version": "8.0.0" }""");
        Assert.Null(Judge("npm", verb).Unheld);
    }

    /// <summary>A verb of pnpm's or yarn's that only reads may first run another version of the manager, which the project's files name: held by the isolation, said by name.</summary>
    [Fact]
    public void AManagerThatMayRunAnotherOfItself_IsHeldWhateverItsVerb()
    {
        Install("pnpm");
        Install("yarn");
        Assert.Equal("whatever its verb it may first fetch and run the version of itself the project's package.json names", Judge("pnpm", "list").Unheld);
        Assert.Equal("whatever its verb it may first run another yarn, the file the project's settings name or the version its package.json does, which it may fetch", Judge("yarn", "list").Unheld);
    }

    /// <summary>
    /// On Windows a batch file another program starts is refused whatever it holds, a package manager's too, and so is a chain's: that program starts the file itself, by cmd.exe, which runs what
    /// stands after an <c>&amp;</c> of its words.
    /// </summary>
    [Theory]
    [InlineData("cmake", "-E", "env", "BATCH", "x&echo", "ran")]
    [InlineData("cmake", "-E", "time", "BATCH", "x&echo", "ran")]
    [InlineData("cmake", "-E", "env", "uv", "run", "--no-project", "BATCH", "x&echo", "ran")]
    [InlineData("uv", "run", "--no-project", "BATCH", "x&echo", "ran")]
    [InlineData("uv", "run", "BATCH")]
    public void OnWindows_ABatchFileAnotherProgramStarts_IsRefused(string program, params string[] arguments)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows starts a batch file through cmd.exe; no other system does.");
        Install("cmake");
        Install("uv");
        Install("node");
        Script(Path.Combine(_tree, "node_modules", "eslint", "bin"), "run.js", "1\n");
        var batch = Script(Path.Combine(_tree, "node_modules", ".bin"), "eslint.cmd", NodeShimsTests.ByNpm(@"..\eslint\bin\run.js"));
        Assert.Null(Judge(batch).Refusal);

        foreach (var called in new[] { batch, batch[..^".cmd".Length] })
        {
            var judged = Judge(program, [.. arguments.Select(word => word == "BATCH" ? called : word)]);
            Assert.Null(judged.File);
            Assert.EndsWith($"'{called}' is the batch file '{batch}', which Windows starts through cmd.exe, a shell: name the program it starts, or run a runner config.json declares with run_runner", judged.Refusal, StringComparison.Ordinal);
        }
    }

    /// <summary>On Windows a script fetched from the web is no program for the batch file that names it, and neither is a batch file fetched.</summary>
    [Fact]
    public void OnWindows_ABatchFilesScriptFromTheWeb_IsData()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows starts a batch file through cmd.exe; no other system does.");
        Install("node");
        var downloads = Path.Combine(_tree, ".downloads");
        var script = Script(downloads, "a.js", "1\n");
        ProgramJudged Fetched(string file) => AgentProgramRule.Judge(file, [], Ground(_installed) with { Downloads = downloads });

        Assert.Equal($"'eslint.cmd' is '{script}', which was fetched from the web and is data, never run", Fetched(Script(_tree, "eslint.cmd", NodeShimsTests.ByNpm(@".downloads\a.js"))).Refusal?.Replace(_tree + "\\", string.Empty, StringComparison.Ordinal).Replace("'.downloads", $"'{downloads}", StringComparison.Ordinal));
        Assert.Contains("which was fetched from the web and is data, never run", Fetched(Script(downloads, "b.cmd", NodeShimsTests.ByNpm("a.js"))).Refusal, StringComparison.Ordinal);
    }

    /// <summary>The file <paramref name="name"/> of the tree as a program started there finds it: off Windows, where the links of the tree's own path lead.</summary>
    private string Above(string name, string directory = "")
        => Path.Combine(OperatingSystem.IsWindows() ? _tree : PathContainment.PlaceOf(new HarnessFactory().FileSystem, _tree), directory, name);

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
