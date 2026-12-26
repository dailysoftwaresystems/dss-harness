using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using Xunit;

namespace DssHarness.Tests;

public sealed class NpmClientTests
{
    /// <summary>
    /// What a stop of npm, or of the node npm.cmd starts, could not reach or end is handed to the caller that owns the
    /// operation, naming what ran, once (<see cref="UnreachedSaying"/>): npm's client has no output of its own.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAStopOfNpmOrItsNodeCouldNotReachOrEnd_IsHandedToItsCaller(bool stopped)
    {
        using var temp = new TempDirectory();
        var dance = new Dance(temp);

        var (prefix, _) = await UnreachedSaid.HandedAsync(
            stopped,
            (stop, token, say) => Client(temp, ["path"], runs: recording => UnreachingRunner.For(stop, request => recording.RunAsync(request, token).GetAwaiter().GetResult())).Client.FindAsync(say, cancellationToken: token));
        var (root, _) = await UnreachedSaid.HandedAsync(
            stopped,
            (stop, token, say) => Client(temp, ["path"], runs: _ => UnreachingRunner.For(stop, _ => HostResults.Ok(temp.Combine("prefix") + "\n"))).Client.RootAsync(new NpmClient.NpmProgram("npm", []), say, cancellationToken: token));

        Assert.Equal([UnreachedSaid.Handed($"'{dance.Node}' saying npm's prefix"), UnreachedSaid.Handed("'npm root -g'")], [.. prefix, .. root]);
    }

    [Fact]
    public async Task OnWindows_AnNpmExeOnThePath_IsStartedAsItIs()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("path/npm.exe", "a program");
        var (client, runner) = Client(temp, ["path"]);

        var found = await client.FindAsync(UnreachedSaid.Nowhere, cancellationToken: Token);

        Assert.Equal(Path.Combine(temp.Path, "path", "npm.exe"), found.Npm!.Program);
        Assert.Empty(found.Npm.Leading);
        Assert.Null(found.Missing);
        Assert.Empty(runner.Ran);
    }

    [Fact]
    public async Task OnWindows_AnNpmCmd_IsNeverStarted_WhatItStartsIs()
    {
        using var temp = new TempDirectory();
        var dance = new Dance(temp);
        var (client, runner) = Client(temp, ["path"]);

        var found = await client.FindAsync(UnreachedSaid.Nowhere, cancellationToken: Token);

        // The node beside npm.cmd, starting the npm-cli.js of the prefix npm names - the npm a person installed over
        // the one Node.js brought - never the batch file itself.
        Assert.Equal(dance.Node, found.Npm!.Program);
        Assert.Equal([dance.InstalledCli], found.Npm.Leading);
        Assert.Equal([$"{dance.Node} {dance.PrefixScript}"], runner.Ran);

        // Asked where npm.cmd lies: where the tool was started, an .npmrc of the project's would name another prefix.
        Assert.Equal([Path.GetDirectoryName(dance.Cmd)], runner.Directories);
    }

    /// <summary>
    /// Where no node.exe is beside npm.cmd, node is taken from the PATH npm.cmd was found on - one PATH for the whole
    /// finding, never the process's own beside the one npm was looked for on.
    /// </summary>
    [Fact]
    public async Task OnWindows_AnNpmCmdWithoutNodeBeside_TakesNodeFromTheSamePath()
    {
        using var temp = new TempDirectory();
        var dance = new Dance(temp);
        File.Delete(dance.Node);
        temp.WriteFile("other/node.exe", "a program");
        var node = Path.Combine(temp.Path, "other", "node.exe");
        var (client, runner) = Client(temp, ["path", "other"]);

        var found = await client.FindAsync(UnreachedSaid.Nowhere, cancellationToken: Token);

        Assert.Equal(node, found.Npm!.Program);
        Assert.Equal([dance.InstalledCli], found.Npm.Leading);
        Assert.Equal(0, runner.Looked);
    }

    [Fact]
    public async Task OnWindows_APrefixWithNoNpmOfItsOwn_StartsTheOneBesideNpmCmd()
    {
        using var temp = new TempDirectory();
        new Dance(temp, ownNpm: false);
        var (client, _) = Client(temp, ["path"]);

        var found = await client.FindAsync(UnreachedSaid.Nowhere, cancellationToken: Token);

        Assert.Equal([Path.Combine(temp.Path, "path", "node_modules", "npm", "bin", "npm-cli.js")], found.Npm!.Leading);
    }

    [Fact]
    public async Task OnWindows_AnNpmExeBeforeAnyNpmCmd_Wins()
    {
        using var temp = new TempDirectory();
        var exe = Path.Combine(temp.Path, "first", "npm.exe");
        temp.WriteFile("first/npm.exe", "a program");
        temp.WriteFile("second/npm.cmd", "@echo off\n");
        var (client, _) = Client(temp, ["first", "second"]);

        var found = await client.FindAsync(UnreachedSaid.Nowhere, cancellationToken: Token);

        Assert.Equal(exe, found.Npm!.Program);
    }

    /// <summary>Within one directory npm.exe is taken over the npm.cmd beside it, as the system resolves a name.</summary>
    [Fact]
    public async Task OnWindows_AnNpmExeBesideAnNpmCmd_Wins()
    {
        using var temp = new TempDirectory();
        new Dance(temp);
        temp.WriteFile("path/npm.exe", "a program");
        var exe = Path.Combine(temp.Path, "path", "npm.exe");
        var (client, runner) = Client(temp, ["path"]);

        var found = await client.FindAsync(UnreachedSaid.Nowhere, cancellationToken: Token);

        Assert.Equal(exe, found.Npm!.Program);
        Assert.Empty(runner.Ran);
    }

    [Fact]
    public async Task WhereNothingIsNamedByThePath_NothingIsFound_AndWhatWasLookedForIsSaid()
    {
        using var temp = new TempDirectory();
        var (client, _) = Client(temp, ["empty"]);

        var found = await client.FindAsync(UnreachedSaid.Nowhere, cancellationToken: Token);

        Assert.Null(found.Npm);
        Assert.Equal("no npm is on the PATH. Looked for: npm.exe and npm.cmd, and the node.exe and npm-cli.js npm.cmd starts", found.Missing);
    }

    /// <summary>
    /// A PATH entry that is no whole path is passed by - where npm found there starts is not known here - so npm found in
    /// none of its other directories is not established, never said missing, and the entry is never read from where this
    /// process stands: every file outside the test's own directory is one that would start. Red where such an npm is said
    /// missing (NpmClient.Missing), or one is found from this process's directory (ProcessRunner.WholeDirectories).
    /// </summary>
    [Fact]
    public async Task AnNpmOnlyAnEntryThatIsNoWholePathCouldHold_IsNotEstablished_NeverMissing()
    {
        using var temp = new TempDirectory();
        var (client, runner) = Client(
            temp,
            ["empty"],
            PlatformId.Linux,
            pathVariable: string.Join(Path.PathSeparator, "bin", Path.Combine(temp.Path, "empty")),
            there: file => !file.StartsWith(temp.Path, StringComparison.Ordinal));

        var found = await client.FindAsync(UnreachedSaid.Nowhere, cancellationToken: Token);

        Assert.Null(found.Npm);
        Assert.Equal(
            "whether 'npm' is there could not be established: the PATH's entry 'bin' is no whole path, which a command reads from the directory it "
                + "starts in, not known here: make it a whole path or remove it from the PATH. Looked for: npm",
            found.Missing);
        Assert.Empty(runner.Ran);
    }

    /// <summary>
    /// An npm.cmd with node neither beside it nor in the PATH's whole directories, where the PATH lists an entry that is no
    /// whole path, says whether one is there could not be established - never that none is. Red where it says none is
    /// (NpmClient.BesideCmdAsync).
    /// </summary>
    [Fact]
    public async Task OnWindows_AnNpmCmdWhoseNodeOnlyAnEntryThatIsNoWholePathCouldHold_IsNotEstablished()
    {
        using var temp = new TempDirectory();
        var dance = new Dance(temp);
        File.Delete(dance.Node);
        var (client, runner) = Client(temp, ["path"], pathVariable: string.Join(Path.PathSeparator, Path.Combine(temp.Path, "path"), "tools"));

        var found = await client.FindAsync(UnreachedSaid.Nowhere, cancellationToken: Token);

        Assert.Null(found.Npm);
        Assert.Equal(
            $"'{dance.Cmd}' is on the PATH, but no node.exe is beside it or in the PATH's whole directories, and whether one is there to start what it "
                + "starts could not be established: the PATH's entry 'tools' is no whole path, which a command reads from the directory it starts in, not "
                + "known here: make it a whole path or remove it from the PATH. Looked for: npm.exe and npm.cmd, and the node.exe and npm-cli.js npm.cmd starts",
            found.Missing);
        Assert.Empty(runner.Ran);
    }

    /// <summary>An npm.cmd with node nowhere is said as that: npm.cmd is on the PATH, and nothing can start what it starts.</summary>
    [Fact]
    public async Task OnWindows_AnNpmCmdWithNodeNowhere_SaysSo()
    {
        using var temp = new TempDirectory();
        var dance = new Dance(temp);
        File.Delete(dance.Node);
        var (client, runner) = Client(temp, ["path"]);

        var found = await client.FindAsync(UnreachedSaid.Nowhere, cancellationToken: Token);

        Assert.Null(found.Npm);
        Assert.Equal(
            $"'{dance.Cmd}' is on the PATH, but no node.exe is beside it or on the PATH to start what it starts. "
            + "Looked for: npm.exe and npm.cmd, and the node.exe and npm-cli.js npm.cmd starts",
            found.Missing);
        Assert.Empty(runner.Ran);
    }

    /// <summary>An npm.cmd whose npm-cli.js is neither in npm's prefix nor beside it is said as that, never started half-made.</summary>
    [Fact]
    public async Task OnWindows_AnNpmCmdWhoseScriptIsNowhere_SaysSo()
    {
        using var temp = new TempDirectory();
        var dance = new Dance(temp, ownNpm: false);
        var (client, _) = Client(temp, ["path"]);
        File.Delete(Path.Combine(temp.Path, "path", "node_modules", "npm", "bin", "npm-cli.js"));

        var found = await client.FindAsync(UnreachedSaid.Nowhere, cancellationToken: Token);

        Assert.Null(found.Npm);
        Assert.Equal(
            $"'{dance.Cmd}' is on the PATH, but the npm-cli.js it starts is in neither the prefix npm names nor beside it "
            + $"('{Path.Combine(temp.Path, "path", "node_modules", "npm", "bin", "npm-cli.js")}'). "
            + "Looked for: npm.exe and npm.cmd, and the node.exe and npm-cli.js npm.cmd starts",
            found.Missing);
    }

    /// <summary>
    /// On Linux and macOS npm is the script the PATH names, started as it is; a Windows npm.cmd on the PATH is no npm
    /// there, and a PATH with none is said with what was looked for on that system.
    /// </summary>
    [Theory]
    [InlineData(PlatformId.Linux)]
    [InlineData(PlatformId.MacOs)]
    public async Task OnLinuxAndMacOs_NpmIsTheScriptThePathNames(PlatformId system)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("cmds/npm.cmd", "@echo off\n");
        temp.WriteFile("bin/npm", "#!/bin/sh\n");
        var npm = Path.Combine(temp.Path, "bin", "npm");
        var (found, _) = Client(temp, ["cmds", "bin"], system);
        var (none, runner) = Client(temp, ["cmds"], system);

        var program = await found.FindAsync(UnreachedSaid.Nowhere, cancellationToken: Token);
        var missing = await none.FindAsync(UnreachedSaid.Nowhere, cancellationToken: Token);

        Assert.Equal(npm, program.Npm!.Program);
        Assert.Empty(program.Npm.Leading);
        Assert.Null(missing.Npm);
        Assert.Equal("no npm is on the PATH. Looked for: npm", missing.Missing);
        Assert.Empty(runner.Ran);
    }

    /// <summary>npm's root is what it prints; a failure is said with its exit code and npm's words, and silence as that.</summary>
    [Fact]
    public void TheRoot_IsWhatNpmPrints_OrHowAskingItEnded()
    {
        Assert.Equal(new NpmClient.NpmRoot("/usr/lib/node_modules", null), NpmClient.ReadRoot(new ProcessResult(0, "/usr/lib/node_modules\n", string.Empty, TimeSpan.Zero, TimedOut: false)));
        Assert.Equal(new NpmClient.NpmRoot(null, "'npm root -g' printed nothing"), NpmClient.ReadRoot(new ProcessResult(0, "\n", string.Empty, TimeSpan.Zero, TimedOut: false)));
        Assert.Equal(
            new NpmClient.NpmRoot(null, "'npm root -g' failed (exit 1): npm ERR! code EPERM"),
            NpmClient.ReadRoot(new ProcessResult(1, string.Empty, "npm ERR! code EPERM\n", TimeSpan.Zero, TimedOut: false)));
    }

    /// <summary>
    /// The fake <c>npm.cmd</c> and the fake prefix that holds an npm of its own: the files the PATH names, as the plan
    /// says a test pins each step with.
    /// </summary>
    private sealed class Dance
    {
        public string Cmd { get; }

        public string Node { get; }

        public string PrefixScript { get; }

        public string InstalledCli { get; }

        public Dance(TempDirectory temp, bool ownNpm = true)
        {
            temp.WriteFile("path/npm.cmd", "@echo off\n");
            temp.WriteFile("path/node.exe", "a program");
            temp.WriteFile("path/node_modules/npm/bin/npm-prefix.js", "a script");
            temp.WriteFile("path/node_modules/npm/bin/npm-cli.js", "a script");

            if (ownNpm)
            {
                temp.WriteFile("prefix/node_modules/npm/bin/npm-cli.js", "a script");
            }

            Cmd = Path.Combine(temp.Path, "path", "npm.cmd");
            Node = Path.Combine(temp.Path, "path", "node.exe");
            PrefixScript = Path.Combine(temp.Path, "path", "node_modules", "npm", "bin", "npm-prefix.js");
            InstalledCli = Path.Combine(temp.Path, "prefix", "node_modules", "npm", "bin", "npm-cli.js");
        }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static (NpmClient Client, RecordingRunner Runner) Client(
        TempDirectory temp,
        string[] directories,
        PlatformId system = PlatformId.Windows,
        Func<RecordingRunner, IProcessRunner>? runs = null,
        string? pathVariable = null,
        Func<string, bool>? there = null)
    {
        var path = pathVariable ?? string.Join(Path.PathSeparator, directories.Select(named => Path.Combine(temp.Path, named)));
        var runner = new RecordingRunner { Prefix = Path.Combine(temp.Path, "prefix") };
        var files = new FilesThatAreThere(there ?? File.Exists);

        return (new NpmClient(
            runs?.Invoke(runner) ?? runner,
            new PassThroughFileSystem(new PhysicalFileSystem(files)),
            files.IsExecutable,
            HostDoubles.Platform(system),
            variable => variable == "PATH" ? path : null), runner);
    }

    /// <summary>Every file private, and a file that is there one this machine starts, as Windows decides it.</summary>
    /// <param name="there">Whether a file is there.</param>
    private sealed class FilesThatAreThere(Func<string, bool> there) : IFilePermissions
    {
        public void ProtectSecret(string path)
        {
        }

        public bool KeepsExecutable => false;

        public bool IsRecordedExecutable(string path) => false;

        public bool IsExecutable(string path) => there(path);

        public void SetExecutable(string path, bool executable)
        {
        }

        public void SetReadOnly(string path)
        {
        }

        public void CopyMode(string from, string to)
        {
        }

        public bool IsPrivate(string path) => true;

        public bool IsWritableByOthers(string path) => false;
    }

    /// <summary>
    /// Answers the prefix question with the prefix and records every command; counts every lookup on the process's own
    /// PATH, which a finding never makes.
    /// </summary>
    private sealed class RecordingRunner : IProcessRunner
    {
        public List<string> Ran { get; } = [];

        public string Prefix { get; set; } = string.Empty;

        public List<string?> Directories { get; } = [];

        public int Looked { get; private set; }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command)
        {
            Looked++;

            return new(command, DssHarness.Core.Hosts.ProgramFound.Nowhere);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var line = string.Join(' ', [request.FileName, .. request.Arguments]);
            Ran.Add(line);
            Directories.Add(request.WorkingDirectory);

            return Task.FromResult(new ProcessResult(
                0,
                (line.EndsWith("npm-prefix.js", StringComparison.Ordinal) ? Prefix : string.Empty) + "\n",
                string.Empty,
                TimeSpan.Zero,
                TimedOut: false));
        }
    }
}
