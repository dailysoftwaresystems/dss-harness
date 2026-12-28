using System.Text.RegularExpressions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>How a program is started on each kind of host, which decides what reaches the program there.</summary>
public sealed class HostCommandRunnerTests
{
    private static readonly HostCommand ListSdks = new()
    {
        Program = "dotnet",
        Arguments = ["--list-sdks"],
        StandardInput = "{}",
        Timeout = TimeSpan.FromSeconds(5),
    };

    /// <summary>An ssh host whose item declares every part of the connection. Fictitious throughout.</summary>
    private static HostConnection Ssh(string name = "build-box") => new()
    {
        Host = HostId.Ssh(name),
        Address = "host.invalid",
        User = "harness",
        Port = 2222,
        KeyFile = "/repo/.harness-config/sshItems/build-box/.key",
        KnownHostsFile = "/repo/.harness-config/sshItems/build-box/known_hosts",
        ConnectTimeoutSeconds = 10,
        KeepAliveSeconds = 15,
        LocalDirectory = "/repo",
    };

    /// <summary>
    /// A pinned call run again without its pin answers what the ends of both attempts could not reach or end, the first's
    /// ahead of the second's: dropped with the first attempt, what it left running was said nowhere.
    /// </summary>
    [Theory]
    [InlineData(null, null, null)]
    [InlineData("pid 42 could not be ended", null, "pid 42 could not be ended")]
    [InlineData(null, "pid 43 could not be ended", "pid 43 could not be ended")]
    [InlineData("pid 42 could not be ended", "pid 43 could not be ended", "pid 42 could not be ended, and pid 43 could not be ended")]
    public async Task APinnedCallRunAgain_AnswersWhatBothAttemptsCouldNotReachOrEnd(string? first, string? second, string? answered)
    {
        var processRunner = Substitute.For<IProcessRunner>();
        processRunner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult(HostResults.Failed(255, "ssh: connect to host 192.0.2.10 port 2222: Connection timed out\n") with { Uncontained = first }),
                Task.FromResult(HostResults.Ok("11.0.100 [/usr/lib/dotnet/sdk]\n") with { Uncontained = second }));

        var result = await new HostCommandRunner(processRunner).RunAsync(Ssh() with { Pin = new SshPin("192.0.2.10", "[host.invalid]:2222") }, ListSdks, TestContext.Current.CancellationToken);

        Assert.Equal((0, answered), (result.ExitCode, result.Uncontained));
    }

    [Fact]
    public void Local_RunsTheProgramItself()
    {
        var request = HostCommandRunner.BuildRequest(new HostConnection { Host = HostId.Local }, ListSdks);

        Assert.Equal("dotnet", request.FileName);
        Assert.Equal(["--list-sdks"], request.Arguments);
        Assert.Equal("{}", request.StandardInput);
        Assert.Equal(TimeSpan.FromSeconds(5), request.Timeout);
    }

    /// <summary>
    /// How much of each stream a command keeps reaches the process that carries it, to whichever host: a command relaying
    /// what a host prints line by line keeps only its end, there as here.
    /// </summary>
    [Fact]
    public void HowMuchOfEachStreamIsKept_ReachesTheProcessOnEveryKindOfHost()
    {
        foreach (var connection in new[] { new HostConnection { Host = HostId.Local }, new HostConnection { Host = HostId.Wsl("wsl-a"), Distribution = "Example-Linux" }, Ssh() })
        {
            var relaying = HostCommandRunner.BuildRequest(connection, ListSdks with { ErrorKept = StreamKept.Tail });
            var answering = HostCommandRunner.BuildRequest(connection, ListSdks with { OutputKept = StreamKept.Tail });
            var asked = HostCommandRunner.BuildRequest(connection, ListSdks);

            Assert.Equal((StreamKept.Whole, StreamKept.Tail), (relaying.OutputKept, relaying.ErrorKept));
            Assert.Equal((StreamKept.Tail, StreamKept.Whole), (answering.OutputKept, answering.ErrorKept));
            Assert.Equal((StreamKept.Whole, StreamKept.Whole), (asked.OutputKept, asked.ErrorKept));
        }
    }

    /// <summary>
    /// The beat a request says its asker writes, and the lines that answer what its command asks, reach the process that
    /// carries it, to whichever host, with the input they are written on held open: a host counts on them on every
    /// carriage, and one that was written no beat would stop every run of longer than the silence it lets pass.
    /// </summary>
    [Fact]
    public void WhatARequestsInputIsWritten_ReachesTheProcessOnEveryKindOfHost_HeldOpen()
    {
        var beat = new InputBeat(TimeSpan.FromSeconds(15), HostAgentProtocol.BeatLine);
        var lines = new ChildLines();

        foreach (var connection in new[] { new HostConnection { Host = HostId.Local }, new HostConnection { Host = HostId.Wsl("wsl-a"), Distribution = "Example-Linux" }, Ssh() })
        {
            var beating = HostCommandRunner.BuildRequest(
                connection,
                ListSdks with { HoldStandardInputOpen = true, StandardInputBeat = beat, StandardInputLines = lines });
            var asked = HostCommandRunner.BuildRequest(connection, ListSdks);

            Assert.Equal((true, beat), (beating.HoldStandardInputOpen, beating.StandardInputBeat));
            Assert.Same(lines, beating.StandardInputLines);
            Assert.Equal((false, null), (asked.HoldStandardInputOpen, asked.StandardInputBeat));
            Assert.Null(asked.StandardInputLines);
        }
    }

    /// <summary>
    /// A command bound to this process's life binds the process that carries it, to whichever host - ssh, wsl.exe, or the
    /// program on this machine - and one that is not binds none.
    /// </summary>
    [Fact]
    public void ABoundCommand_BindsTheProcessThatCarriesIt_OnEveryKindOfHost()
    {
        foreach (var connection in new[] { new HostConnection { Host = HostId.Local }, new HostConnection { Host = HostId.Wsl("wsl-a"), Distribution = "Example-Linux" }, Ssh() })
        {
            Assert.True(HostCommandRunner.BuildRequest(connection, ListSdks with { Bound = true }).Bound);
            Assert.False(HostCommandRunner.BuildRequest(connection, ListSdks).Bound);
        }
    }

    /// <summary>
    /// A command whose last line a lost connection may cut short - a held run's relay - has the process that carries it drop
    /// that line, never hand it on as a whole one, to whichever host; any other command hands it on.
    /// </summary>
    [Fact]
    public void ACommandThatDropsAnUnendedLastLine_HasTheProcessThatCarriesItDropIt_OnEveryKindOfHost()
    {
        foreach (var connection in new[] { new HostConnection { Host = HostId.Local }, new HostConnection { Host = HostId.Wsl("wsl-a"), Distribution = "Example-Linux" }, Ssh() })
        {
            Assert.True(HostCommandRunner.BuildRequest(connection, ListSdks with { DropsUnendedLastLine = true }).DropsUnendedLastLine);
            Assert.False(HostCommandRunner.BuildRequest(connection, ListSdks).DropsUnendedLastLine);
        }
    }

    [Fact]
    public void Wsl_StartsTheProgramWithoutAShell_InTheHomeDirectory()
    {
        var connection = new HostConnection { Host = HostId.Wsl("wsl-a"), Distribution = "Example-Linux" };

        var request = HostCommandRunner.BuildRequest(connection, ListSdks);

        Assert.Equal(HostCommandRunner.WslProgram, request.FileName);

        // The distribution comes from the host's own item, never from the tracked configuration, which
        // is keyed by the name --wsl selects it by.
        Assert.Equal(["--distribution", "Example-Linux", "--cd", "~", "--exec", "dotnet", "--list-sdks"], request.Arguments);

        // wsl.exe writes its own messages in UTF-16 otherwise, and they are read as UTF-8.
        Assert.Equal("1", request.Environment["WSL_UTF8"]);
        Assert.Equal("{}", request.StandardInput);
    }

    /// <summary>
    /// A command run as root in a WSL distribution is started as WSL's own root user, which asks for no password. No other
    /// host runs one as root, and such a command starts nothing there: root is reached there only through a password.
    /// </summary>
    [Fact]
    public void Wsl_AsRoot_StartsTheProgramAsWslsOwnRoot_AndNoOtherHostRunsOneAsRoot()
    {
        var connection = new HostConnection { Host = HostId.Wsl("wsl-a"), Distribution = "Example-Linux" };

        var request = HostCommandRunner.BuildRequest(connection, ListSdks with { AsRoot = true });

        Assert.Equal(["--distribution", "Example-Linux", "--user", "root", "--cd", "~", "--exec", "dotnet", "--list-sdks"], request.Arguments);
        Assert.Throws<ArgumentException>(() => HostCommandRunner.BuildRequest(new HostConnection { Host = HostId.Local }, ListSdks with { AsRoot = true }));
        Assert.Throws<ArgumentException>(() => HostCommandRunner.BuildRequest(Ssh(), ListSdks with { AsRoot = true }));
    }

    /// <summary>WSL's running distributions are listed by name alone, which no language translates.</summary>
    [Fact]
    public void Wsl_RunningDistributions_AreListedByNameAlone()
    {
        var request = HostCommandRunner.RunningWslDistributionsRequest();

        Assert.Equal(HostCommandRunner.WslProgram, request.FileName);
        Assert.Equal(["--list", "--running", "--quiet"], request.Arguments);
        Assert.Equal("1", request.Environment["WSL_UTF8"]);
        Assert.Null(request.Timeout);
        Assert.Equal(string.Empty, request.StandardInput);
    }

    [Fact]
    public void Wsl_WithoutItsDistribution_StartsNothing()
    {
        // Left to wsl.exe, a call with no --distribution reaches whichever distribution is the default,
        // which is a machine nobody selected.
        Assert.Throws<InvalidOperationException>(
            () => HostCommandRunner.BuildRequest(new HostConnection { Host = HostId.Wsl("wsl-a") }, ListSdks));
    }

    [Fact]
    public void Wsl_DefaultDistribution_IsNamedByTheDistributionItself()
    {
        var request = HostCommandRunner.DefaultWslDistributionRequest();

        // wsl.exe's own listing is translated into the machine's language; a distribution names itself
        // the same way everywhere.
        Assert.Equal(HostCommandRunner.WslProgram, request.FileName);
        Assert.Equal(["--exec", "printenv", "WSL_DISTRO_NAME"], request.Arguments);
        Assert.Equal("1", request.Environment["WSL_UTF8"]);
        Assert.Null(request.Timeout);
        Assert.Equal(string.Empty, request.StandardInput);
    }

    [Fact]
    public void Ssh_IsBuiltFromTheHostsOwnItem_AndReadsNoSshConfigurationFile()
    {
        var request = HostCommandRunner.BuildRequest(Ssh(), ListSdks);

        Assert.Equal(HostCommandRunner.SshProgram, request.FileName);
        Assert.Equal(
            [
                "-i", "/repo/.harness-config/sshItems/build-box/.key",
                "-o", "IdentitiesOnly=yes",
                "-o", "UserKnownHostsFile=/repo/.harness-config/sshItems/build-box/known_hosts",
                "-o", "BatchMode=yes",
                "-o", "ConnectTimeout=10",
                "-o", "ServerAliveInterval=15",
                "-o", "ServerAliveCountMax=1",
                "-o", "LogLevel=INFO",
                "-p", "2222",
                "-T",
                "--",
                "harness@host.invalid",
                "dotnet --list-sdks",
            ],
            request.Arguments);

        // Nothing points ssh at a configuration file: one passed with -F is read whatever its
        // permissions, and a tracked config.json naming one would decide which machine a clone reaches.
        Assert.DoesNotContain("-F", request.Arguments);
        Assert.Equal("/repo", request.WorkingDirectory);
        Assert.Equal("{}", request.StandardInput);
    }

    /// <summary>
    /// A pinned call still goes to the address declared, so every Host block written for it applies, and
    /// gives ssh the address this machine resolved as its HostName - the % of an IPv6 scope doubled, since ssh
    /// expands tokens there - with the key looked up under the pin's alias, and the address neither looked up
    /// in known_hosts nor written into it. A pin once dropped gives ssh nothing, and it looks the name up.
    /// </summary>
    [Theory]
    [InlineData("192.0.2.10", "HostName=192.0.2.10")]
    [InlineData("fe80::1%12", "HostName=fe80::1%%12")]
    public void Ssh_Pinned_GoesToTheAddressDeclared_WithTheResolvedOneAsItsHostName(string address, string hostName)
    {
        var pin = new SshPin(address, "[host.invalid]:2222");
        var pinned = HostCommandRunner.BuildRequest(Ssh() with { Pin = pin }, ListSdks).Arguments.ToList();
        var at = pinned.IndexOf(hostName);

        Assert.Equal("harness@host.invalid", pinned[^2]);
        Assert.True(at > 0, string.Join(' ', pinned));
        Assert.Equal(["-o", hostName, "-o", "HostKeyAlias=[host.invalid]:2222", "-o", "CheckHostIP=no"], pinned[(at - 1)..(at + 5)]);

        pin.Drop();

        Assert.Equal(HostCommandRunner.BuildRequest(Ssh(), ListSdks).Arguments, HostCommandRunner.BuildRequest(Ssh() with { Pin = pin }, ListSdks).Arguments);
    }

    /// <summary>
    /// ssh is asked what it would do with every option a call over the connection is given - a pin's among
    /// them - and the same destination, and with nothing to run: <c>-G</c> prints its settings and connects to nothing.
    /// </summary>
    [Fact]
    public void AskingSshWhatItWouldDo_GivesItWhatACallIsGiven_AndNothingToRun()
    {
        var connection = Ssh() with { Pin = new SshPin("192.0.2.10", "[host.invalid]:2222") };
        var call = HostCommandRunner.BuildRequest(connection, ListSdks).Arguments;

        var asked = HostCommandRunner.SshSettingsRequest(connection);

        Assert.Equal(HostCommandRunner.SshProgram, asked.FileName);
        Assert.Equal(["-G", .. call.SkipLast(4), "--", "harness@host.invalid"], asked.Arguments);
        Assert.Equal("/repo", asked.WorkingDirectory);
    }

    /// <summary>
    /// A pinned call that failed before any session - the address took no connection, or showed a key the
    /// name is not known by - is run once more with the pin dropped, for every later call too, and what each
    /// printed is kept apart, the first's shown ahead. One that failed for any other reason - its login refused, a connection closed part
    /// way, where the command may have run, whatever a startup file's own ssh said before it - is run once.
    /// </summary>
    [Theory]
    [InlineData("ssh: connect to host 192.0.2.10 port 2222: Connection timed out\n", true)]
    [InlineData("banner exchange: Connection to UNKNOWN port -1: Connection refused\r\n", true)]
    [InlineData("Connection timed out during banner exchange\r\nConnection to 192.0.2.10 port 2222 timed out\r\n", true)]
    [InlineData("Host key for [host.invalid]:2222 has changed and you have requested strict checking.\nHost key verification failed.\n", true)]
    [InlineData("Connection to host.invalid closed by remote host.\n", false)]
    [InlineData("harness@host.invalid: Permission denied (publickey).\n", false)]
    [InlineData("Host key verification failed.\nConnection to host.invalid closed by remote host.\n", false)]
    [InlineData("ssh: connect to host git.example.invalid port 22: Connection timed out\n", false)]
    public async Task APinThatFailedBeforeAnySession_IsDropped_AndTheCallRunAgainWithout(string said, bool again)
    {
        var requests = new List<ProcessRequest>();
        var processRunner = Substitute.For<IProcessRunner>();
        processRunner.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(HostResults.Failed(255, said)), Task.FromResult(HostResults.Ok("11.0.100 [/usr/lib/dotnet/sdk]\n")));
        var pin = new SshPin("192.0.2.10", "[host.invalid]:2222");
        var connection = Ssh() with { Pin = pin };

        var result = await new HostCommandRunner(processRunner).RunAsync(connection, ListSdks, TestContext.Current.CancellationToken);

        Assert.Contains("HostName=192.0.2.10", requests[0].Arguments);
        Assert.Equal(again ? 2 : 1, requests.Count);
        Assert.Equal(!again, pin.Holds);
        Assert.Equal(again ? 0 : 255, result.ExitCode);
        Assert.Equal((again ? said : string.Empty, again ? string.Empty : said, said), (result.EarlierError, result.StandardError, result.SaidOnError));

        if (again)
        {
            Assert.DoesNotContain(requests[1].Arguments, argument => argument.StartsWith("HostName=", StringComparison.Ordinal));
            Assert.Equal("harness@host.invalid", requests[1].Arguments[^2]);
            Assert.DoesNotContain("HostName=192.0.2.10", HostCommandRunner.BuildRequest(connection, ListSdks).Arguments);
        }
    }

    /// <summary>
    /// What an ssh host's shell prints before the command - its startup files, emsdk's environment script among them - is
    /// none of the command's: its shell writes a mark on each stream first, and only what follows the mark is kept and
    /// handed on, whichever stream the startup files wrote to and whether or not they ended their last line.
    /// </summary>
    [Theory]
    [InlineData(RemoteShell.Standard)]
    [InlineData(RemoteShell.Cmd)]
    [InlineData(RemoteShell.PowerShell)]
    public async Task WhatAnSshHostsShellPrintsBeforeTheCommand_IsNeitherKeptNorHandedOn(RemoteShell shell)
    {
        var relayed = new List<string>();
        string? line = null;
        var processRunner = Substitute.For<IProcessRunner>();
        processRunner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var request = call.Arg<ProcessRequest>();
            line = request.Arguments[^1];
            var mark = Regex.Match(line, "dssharness-[0-9a-f]{32}").Value;

            request.OnOutputLine!("Adding directories to PATH:");
            request.OnOutputLine!("PATH += /home/harness/emsdk");
            request.OnOutputLine!(mark);
            request.OnOutputLine!("11.0.100 [/usr/lib/dotnet/sdk]");
            request.OnErrorLine!("Setting up EMSDK environment" + mark + " ");
            request.OnErrorLine!("warning: an SDK is deprecated");

            return Task.FromResult(new ProcessResult(
                0,
                $"Adding directories to PATH:\nPATH += /home/harness/emsdk\n{mark}\n11.0.100 [/usr/lib/dotnet/sdk]\n",
                $"Setting up EMSDK environment{mark} \r\nwarning: an SDK is deprecated\r\n",
                TimeSpan.Zero,
                TimedOut: false));
        });
        var listing = ListSdks with { OnOutputLine = relayed.Add, OnErrorLine = relayed.Add };

        var result = await new HostCommandRunner(processRunner).RunAsync(Ssh() with { Shell = shell }, listing, TestContext.Current.CancellationToken);

        Assert.EndsWith("dotnet --list-sdks", line, StringComparison.Ordinal);
        Assert.Equal("11.0.100 [/usr/lib/dotnet/sdk]\n", result.StandardOutput);
        Assert.Equal("warning: an SDK is deprecated\r\n", result.StandardError);
        Assert.Equal(["11.0.100 [/usr/lib/dotnet/sdk]", "warning: an SDK is deprecated"], relayed);
    }

    /// <summary>
    /// Every call writes a mark of its own, so no output of one command can stand for another's; neither this machine nor a
    /// WSL distribution starts a shell for a command, so nothing there writes one.
    /// </summary>
    [Fact]
    public void OnlyAnSshHostsShell_IsHandedAMark()
    {
        var marked = HostCommandRunner.BuildRequest(Ssh(), ListSdks, "dssharness-ab12");
        var wsl = HostCommandRunner.BuildRequest(new HostConnection { Host = HostId.Wsl("wsl-a"), Distribution = "Example-Linux" }, ListSdks, "dssharness-ab12");
        var local = HostCommandRunner.BuildRequest(new HostConnection { Host = HostId.Local }, ListSdks, "dssharness-ab12");

        Assert.Equal("sh -c 'echo dssharness-ab12; echo dssharness-ab12 1>&2'; dotnet --list-sdks", marked.Arguments[^1]);
        Assert.DoesNotContain(wsl.Arguments, argument => argument.Contains("dssharness-ab12", StringComparison.Ordinal));
        Assert.Equal(["--list-sdks"], local.Arguments);
    }

    /// <summary>
    /// A stream that never carries the mark - ssh's own words about a connection that never began a session - is held
    /// while the call runs, since the mark may yet come, and handed on whole once it ends: the reader is owed why the
    /// host could not be reached.
    /// </summary>
    [Fact]
    public async Task AStreamThatNeverCarriesTheMark_IsHandedOnWhole_OnceTheCallEnds()
    {
        const string Refused = "ssh: connect to host host.invalid port 22: Connection refused";
        var relayed = new List<string>();
        var processRunner = Substitute.For<IProcessRunner>();
        processRunner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            call.Arg<ProcessRequest>().OnErrorLine!(Refused);
            Assert.Empty(relayed);

            return Task.FromResult(HostResults.Failed(255, Refused + "\n"));
        });

        var result = await new HostCommandRunner(processRunner).RunAsync(Ssh(), ListSdks with { OnErrorLine = relayed.Add }, TestContext.Current.CancellationToken);

        Assert.Equal([Refused], relayed);
        Assert.Equal(Refused + "\n", result.StandardError);
    }

    /// <summary>
    /// Each call over ssh is marked afresh, so no output of one command can stand for another's; and the shell probe is
    /// sent as written, unmarked, since how a mark is written is what it asks.
    /// </summary>
    [Fact]
    public async Task EachSshCall_IsMarkedAfresh_AndTheShellProbeIsSentUnmarked()
    {
        var lines = new List<string>();
        var processRunner = Substitute.For<IProcessRunner>();
        processRunner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            lines.Add(call.Arg<ProcessRequest>().Arguments[^1]);
            return Task.FromResult(HostResults.Ok(string.Empty));
        });
        var hosts = new HostCommandRunner(processRunner);

        await hosts.RunAsync(Ssh(), ListSdks, TestContext.Current.CancellationToken);
        await hosts.RunAsync(Ssh(), ListSdks, TestContext.Current.CancellationToken);
        await hosts.ProbeShellAsync(Ssh(), TestContext.Current.CancellationToken);

        var marks = lines.Take(2).Select(line => Regex.Match(line, @"^sh -c 'echo (dssharness-[0-9a-f]{32}); echo \1 1>&2'; ").Groups[1].Value).ToList();

        Assert.All(marks, mark => Assert.NotEmpty(mark));
        Assert.NotEqual(marks[0], marks[1]);
        Assert.Equal(RemoteCommandLine.ShellProbe, lines[2]);
    }

    /// <summary>
    /// The shell probe drops a pin that failed before any session the same way; and a call that was never
    /// pinned is run once whatever it failed over, since nothing would change the second time.
    /// </summary>
    [Fact]
    public async Task TheShellProbe_DropsAFailedPinTheSameWay_AndAnUnpinnedCallRunsOnce()
    {
        var processRunner = Substitute.For<IProcessRunner>();
        processRunner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(HostResults.Failed(255, "ssh: connect to host 192.0.2.10 port 2222: Connection refused\n")));
        var hosts = new HostCommandRunner(processRunner);
        var pin = new SshPin("192.0.2.10", "[host.invalid]:2222");

        await hosts.ProbeShellAsync(Ssh() with { Pin = pin }, TestContext.Current.CancellationToken);

        Assert.False(pin.Holds);
        _ = processRunner.Received(2).RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>());

        processRunner.ClearReceivedCalls();
        var unpinned = await hosts.RunAsync(Ssh(), ListSdks, TestContext.Current.CancellationToken);

        Assert.Equal(255, unpinned.ExitCode);
        _ = processRunner.Received(1).RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A pin dropped has ssh look the name up itself, so the name is learnt again first, afresh, past the answer
    /// kept: the machine may have woken with another lease, and the address ssh dials then is said, in a line
    /// relayed as it arrives, as the address declared.
    /// </summary>
    [Fact]
    public async Task APinDropped_HasTheNameLearntAfresh_BeforeSshLooksItUpItself()
    {
        var (lookup, learnt) = await LearntAsync(["192.0.2.10"], ["192.0.2.23"]);
        var connection = Ssh() with { Pin = new SshPin("192.0.2.10", "[host.invalid]:2222"), Resolved = learnt };
        var relayed = new List<string>();
        var processRunner = Substitute.For<IProcessRunner>();
        processRunner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>()).Returns(
            _ => Task.FromResult(HostResults.Failed(255, "ssh: connect to host 192.0.2.10 port 2222: Connection timed out\n")),
            call =>
            {
                call.Arg<ProcessRequest>().OnErrorLine!("Connection reset by 192.0.2.23 port 2222");
                return Task.FromResult(HostResults.Failed(255, "Connection reset by 192.0.2.23 port 2222\n"));
            });
        var listing = ListSdks with { OnErrorLine = line => relayed.Add(HostProbes.AsConfigured(line, connection)) };

        var result = await new HostCommandRunner(processRunner).RunAsync(connection, listing, TestContext.Current.CancellationToken);

        Assert.Equal(["Connection reset by host.invalid port 2222"], relayed);
        Assert.Equal(["192.0.2.10", "192.0.2.23"], learnt.All);
        Assert.Equal(
            "ssh: connect to host host.invalid port 2222: Connection timed out\nConnection reset by host.invalid port 2222\n",
            HostProbes.AsConfigured(result.SaidOnError, connection));
        Assert.Equal(2, lookup.Asked);
    }

    /// <summary>
    /// What ends a call before ssh or wsl.exe is started gave the host nothing, and is marked so as it is raised: a stop in the
    /// lookup of the name, before the first call or before the second once a pinned one reached nothing, a stop before the
    /// start, a transport that would not start. One that ends it once the transport has started is marked by nobody: the host
    /// may have been given the request - and so is a stop the runner says came once the child had started, before it told
    /// the start. Red where a stop in a lookup read as one that came while the request ran, and where a stop the runner said
    /// came after the start read as one before it.
    /// </summary>
    /// <param name="when">When the call is ended.</param>
    /// <param name="unserved">Whether its host is known never to have been given it.</param>
    [Theory]
    [InlineData("in the lookup", true)]
    [InlineData("in the lookup after the pinned call", true)]
    [InlineData("before the start", true)]
    [InlineData("by a start that failed", true)]
    [InlineData("once started", false)]
    [InlineData("stopped once started, before it was told", false)]
    public async Task WhatEndsACallBeforeItsTransportStarted_IsMarkedNeverServed(string when, bool unserved)
    {
        var resolver = Substitute.For<IHostAddressResolver>();
        var connection = Ssh() with
        {
            Pin = when == "in the lookup after the pinned call" ? new SshPin("192.0.2.10", "[host.invalid]:2222") : null,
            Resolved = new ResolvedAddresses(new AddressResolution("host.invalid", Attempts: 1, ["192.0.2.10"]), resolver),
        };
        var processRunner = Substitute.For<IProcessRunner>();

        resolver.ResolveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ => when.StartsWith("in the lookup", StringComparison.Ordinal)
            ? Task.FromException<AddressResolution>(new OperationCanceledException())
            : Task.FromResult(new AddressResolution("host.invalid", Attempts: 1, ["192.0.2.10"])));
        processRunner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            switch (when)
            {
                case "in the lookup after the pinned call":
                    return Task.FromResult(HostResults.Failed(255, "ssh: connect to host 192.0.2.10 port 2222: Connection timed out\n"));
                case "by a start that failed":
                    return Task.FromException<ProcessResult>(HostResults.TransportStart(connection.Host));
                case "once started":
                    call.Arg<ProcessRequest>().OnStarted!();
                    return Task.FromException<ProcessResult>(new OperationCanceledException());
                case "stopped once started, before it was told":
                    return Task.FromException<ProcessResult>(new ProcessStoppedException(new CancellationToken(canceled: true)));
                default:
                    return Task.FromException<ProcessResult>(new OperationCanceledException());
            }
        });

        var raised = await Assert.ThrowsAnyAsync<Exception>(
            () => new HostCommandRunner(processRunner).RunAsync(connection, ListSdks, TestContext.Current.CancellationToken));

        Assert.Equal((unserved, when == "by a start that failed"), (HostOutages.NeverServed(raised), raised is HarnessException));
        _ = processRunner.Received(when == "in the lookup" ? 0 : 1).RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A call that lets ssh look the name up itself has the name learnt afresh first, so that whichever address ssh dials is said as the address declared in every line it relays as it comes.
    /// </summary>
    [Fact]
    public async Task AnUnpinnedCall_HasTheNameLearntAfreshFirst()
    {
        var (lookup, learnt) = await LearntAsync(["192.0.2.10"], ["192.0.2.23"]);
        var connection = Ssh() with { Resolved = learnt };
        var relayed = new List<string>();
        var processRunner = Substitute.For<IProcessRunner>();
        processRunner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            call.Arg<ProcessRequest>().OnErrorLine!("Connection to 192.0.2.23 port 2222 timed out");
            return Task.FromResult(HostResults.Failed(255, "Connection to 192.0.2.23 port 2222 timed out\n"));
        });
        var listing = ListSdks with { OnErrorLine = line => relayed.Add(HostProbes.AsConfigured(line, connection)) };

        await new HostCommandRunner(processRunner).RunAsync(connection, listing, TestContext.Current.CancellationToken);

        Assert.Equal(["Connection to host.invalid port 2222 timed out"], relayed);
        Assert.Equal(["192.0.2.10", "192.0.2.23"], learnt.All);
        Assert.Equal(2, lookup.Asked);
    }

    /// <summary>
    /// The addresses a connection keeps are what its name resolved to, so a name that resolved to nothing - refused before
    /// ssh starts - has none to keep, and is refused as a defect rather than kept as a connection that knows of none.
    /// </summary>
    [Fact]
    public void ANameThatResolvedToNothing_HasNoAddressesToKeep()
        => Assert.Throws<ArgumentException>(() => new ResolvedAddresses(AddressResolution.Missed("host.invalid", 3), Substitute.For<IHostAddressResolver>()));

    /// <summary>
    /// A call over a pin that holds has nothing looked up: ssh dials the address pinned, which is known, whatever the
    /// call comes to - unless it failed before any session, and the pin was dropped.
    /// </summary>
    [Theory]
    [InlineData(0, "")]
    [InlineData(255, "harness@192.0.2.10: Permission denied (publickey).\n")]
    public async Task ACallOverAPinThatHolds_HasNothingLookedUp(int exitCode, string said)
    {
        var (lookup, learnt) = await LearntAsync(["192.0.2.10"], ["192.0.2.23"]);
        var connection = Ssh() with { Pin = new SshPin("192.0.2.10", "[host.invalid]:2222"), Resolved = learnt };
        var processRunner = Substitute.For<IProcessRunner>();
        processRunner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ProcessResult(exitCode, string.Empty, said, TimeSpan.Zero, TimedOut: false)));

        await new HostCommandRunner(processRunner).RunAsync(connection, ListSdks, TestContext.Current.CancellationToken);

        Assert.Equal(1, lookup.Asked);
        Assert.Equal(["192.0.2.10"], learnt.All);
    }

    /// <summary>
    /// The addresses a connection to host.invalid has learnt, from a first lookup that found <paramref name="first"/>;
    /// every lookup after it finds <paramref name="later"/>.
    /// </summary>
    private static async Task<(Answers Lookup, ResolvedAddresses Learnt)> LearntAsync(IReadOnlyList<string> first, IReadOnlyList<string> later)
    {
        var lookup = new Answers(first, later);
        var resolver = new HostAddressResolver(lookup, new ManualClock(), TimeSpan.FromTicks(1));
        var found = await resolver.ResolveAsync("host.invalid", TestContext.Current.CancellationToken);

        return (lookup, new ResolvedAddresses(found, resolver));
    }

    /// <summary>A name that resolves one way when first looked up and another way every time after.</summary>
    private sealed class Answers(IReadOnlyList<string> first, IReadOnlyList<string> later) : INameLookup
    {
        /// <summary>How many times the name was looked up.</summary>
        public int Asked { get; private set; }

        public Task<IReadOnlyList<string>> LookupAsync(string name, CancellationToken cancellationToken = default)
            => Task.FromResult(Asked++ == 0 ? first : later);
    }

    [Fact]
    public void Ssh_WithoutAKey_StartsNothing()
    {
        var connection = Ssh() with { KeyFile = null };

        Assert.Throws<InvalidOperationException>(() => HostCommandRunner.BuildRequest(connection, ListSdks));
    }

    [Fact]
    public void Ssh_RefusesAnArgument_ThatAShellCouldReinterpret()
    {
        Assert.Throws<ArgumentException>(() => HostCommandRunner.BuildRequest(
            Ssh(),
            new HostCommand { Program = "DssHarness", Arguments = ["-C", "/path with space"] }));
    }

    [Fact]
    public void Ssh_SpellsAPathWithBackslashes_WhenTheShellIsCmd()
    {
        var connection = Ssh("win-box") with { Shell = RemoteShell.Cmd };

        var request = HostCommandRunner.BuildRequest(
            connection,
            new HostCommand { Program = @".dotnet\tools\DssHarness.exe", Arguments = ["host-agent"] });

        Assert.Equal(@".dotnet\tools\DssHarness.exe host-agent", request.Arguments[^1]);
    }

    [Fact]
    public void AProgramOnAHost_IsGivenNoInput_UnlessItIsGivenSome()
    {
        var request = HostCommandRunner.BuildRequest(Ssh(), new HostCommand { Program = "dotnet", Arguments = ["--list-sdks"] });

        // ssh forwards whatever input it has, so input inherited from this process would go to whichever probe ran first.
        Assert.Equal(string.Empty, request.StandardInput);
        Assert.False(request.HoldStandardInputOpen);
    }

    /// <summary>
    /// An ssh whose input is held, as one that carries a run's is, ignores an interruption typed at the terminal: it is
    /// stopped by what is written on that input, which an ssh the interruption ended first never carried, so the run went
    /// on at the host. One given all its input at once, and a WSL distribution's wsl.exe, start as they did.
    /// </summary>
    /// <param name="ssh">Whether the host is reached by ssh.</param>
    /// <param name="held">Whether the input is held.</param>
    /// <param name="ignores">Whether it ignores one.</param>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void AnSshWhoseInputIsHeld_IgnoresAnInterruptionTypedAtTheTerminal(bool ssh, bool held, bool ignores)
    {
        var request = HostCommandRunner.BuildRequest(
            ssh ? Ssh() : new HostConnection { Host = HostId.Wsl("wsl-a"), Distribution = "Example-Linux" },
            new HostCommand { Program = "DssHarness", Arguments = ["host-agent"], StandardInput = "{}\n", HoldStandardInputOpen = held });

        Assert.Equal((ignores, false, false), (request.IgnoresInterruption, request.ApartFromTerminal, request.Contained));
    }

    [Fact]
    public void InputHeldOpen_IsPassedOnHeldOpen()
    {
        var request = HostCommandRunner.BuildRequest(
            new HostConnection { Host = HostId.Wsl("wsl-a"), Distribution = "Example-Linux" },
            new HostCommand { Program = "DssHarness", Arguments = ["host-agent"], StandardInput = "{}\n", HoldStandardInputOpen = true });

        Assert.Equal("{}\n", request.StandardInput);
        Assert.True(request.HoldStandardInputOpen);
    }

    [Fact]
    public void AResolvedProgram_IsStartedByItsAbsolutePath_AndOneOnPathByItsName()
    {
        var connection = Ssh() with
        {
            Programs = new Dictionary<string, ProgramLocation>(StringComparer.Ordinal)
            {
                ["dotnet"] = new("dotnet", ProgramFound.OffPath, "/home/harness/.dotnet/dotnet"),
                ["git"] = new("git", ProgramFound.OnPath, "/usr/bin/git"),
                ["cmake"] = new("cmake", ProgramFound.Nowhere),
            },
        };

        Assert.Equal("/home/harness/.dotnet/dotnet", connection.Spell("dotnet"));

        // A program the PATH already names needs no path, and a Windows one holds spaces a command line
        // built here may not carry.
        Assert.Equal("git", connection.Spell("git"));
        Assert.Equal("cmake", connection.Spell("cmake"));
        Assert.Null(connection.Located("ninja"));
        Assert.Null(connection.Forget("dotnet").Located("dotnet"));
    }

    /// <summary>
    /// The copy a host's survey found is started by its path - on the PATH too, since the survey looks where the PATH of
    /// a command run there does not - with one the host wrote from its home as <c>~</c> spelt from the home a command
    /// there starts in. By the program's name only where a command line to an ssh host cannot carry the path as its
    /// program and the survey shows the PATH of a command run there resolves the name to that same copy: found on it, with
    /// no copy a minimum version passed over and in no directory raised ahead of it, on the host's own PATH. Anywhere else
    /// the path is spelt as it is, and refused as it is started - never swapped for the name, which may start another
    /// copy. A program the survey found nowhere is spelt by its name.
    /// </summary>
    [Fact]
    public void ACopyAHostsSurveyFound_IsStartedByItsPath_ByItsNameOnlyWhereThePathThereNamesThatCopy()
    {
        var wsl = new HostConnection { Host = HostId.Wsl("wsl-a"), Distribution = "Example-Linux" };
        var cmd = Ssh("win-box") with { Shell = RemoteShell.Cmd };
        var none = ProgramDirectories.None;
        const string Spaced = @"C:\Program Files\CMake\bin\cmake.exe";

        Assert.Equal("/opt/cmake-3.31/bin/cmake", Ssh().Spell(new ProgramLocation("cmake", ProgramFound.OnPath, "/opt/cmake-3.31/bin/cmake"), none));
        Assert.Equal(".local/bin/ninja", Ssh().Spell(new ProgramLocation("ninja", ProgramFound.OffPath, "~/.local/bin/ninja"), none));
        Assert.Equal(@".dotnet\tools\ninja.exe", cmd.Spell(new ProgramLocation("ninja", ProgramFound.OffPath, @"~\.dotnet\tools\ninja.exe"), none));
        Assert.Equal("/opt/my tools/ninja", Ssh().Spell(new ProgramLocation("ninja", ProgramFound.OffPath, "/opt/my tools/ninja"), none));
        Assert.Equal("ninja", Ssh().Spell(new ProgramLocation("ninja", ProgramFound.OnPath, "/opt/my tools/ninja"), none));
        Assert.Equal("ninja", Ssh().Spell(new ProgramLocation("ninja", ProgramFound.OnPath, "/opt/my tools/ninja"), new ProgramDirectories(["/opt/newer/bin"], [])));
        Assert.Equal("cmake", cmd.Spell(new ProgramLocation("cmake", ProgramFound.OnPath, Spaced), none));
        Assert.Equal("cmake", cmd.Spell(new ProgramLocation("cmake", ProgramFound.OnPath, @"C:\a=b\cmake.exe"), none));
        Assert.Equal(Spaced, cmd.Spell(new ProgramLocation("cmake", ProgramFound.OnPath, Spaced), new ProgramDirectories([@"c:\program files\cmake\bin\"], [])));
        Assert.Equal(Spaced, cmd.Spell(new ProgramLocation("cmake", ProgramFound.OnPath, Spaced), null));
        Assert.Equal(
            Spaced,
            cmd.Spell(
                new ProgramLocation("cmake", ProgramFound.OnPath, Spaced) { PassedOver = new DssHarness.Core.Tools.FloorCopy(@"C:\cmake\bin\cmake.exe", "3.20.0", null, Meets: false) },
                none));
        Assert.Equal(Spaced, cmd.Spell(new ProgramLocation("cmake", ProgramFound.OffPath, Spaced), none));
        Assert.Equal("/opt/a=b/bin/cmake", Ssh().Spell(new ProgramLocation("cmake", ProgramFound.OnPath, "/opt/a=b/bin/cmake"), none));
        Assert.Equal("a=b/bin/cmake", Ssh().Spell(new ProgramLocation("cmake", ProgramFound.OffPath, "~/a=b/bin/cmake"), none));
        Assert.Equal("/opt/my tools/ninja", wsl.Spell(new ProgramLocation("ninja", ProgramFound.OffPath, "/opt/my tools/ninja"), none));
        Assert.Equal(Spaced, new HostConnection { Host = HostId.Local }.Spell(new ProgramLocation("cmake", ProgramFound.OnPath, Spaced), none));
        Assert.Equal("ninja", Ssh().Spell(new ProgramLocation("ninja", ProgramFound.Nowhere), none));
    }

    /// <summary>
    /// A program a command line to an ssh host cannot carry exactly as its program - one holding a space, one holding an '='
    /// to cmd, one a POSIX shell reads as NAME=value - is refused as a program that could not start, naming it, why and the
    /// path to move it to: never started by its name, which would start whatever the host finds by it. One whose '='
    /// follows a '/' a POSIX shell starts.
    /// </summary>
    [Fact]
    public void AProgramTheShellThereWouldNotReadAsOne_IsRefused_NeverSwappedForItsName()
    {
        var cmd = Ssh("win-box") with { Shell = RemoteShell.Cmd };

        var windows = Assert.Throws<ProgramStartException>(
            () => HostCommandRunner.BuildRequest(cmd, new HostCommand { Program = @"C:\a=b\cmake.exe", Arguments = ["--version"] }));
        var posix = Assert.Throws<ProgramStartException>(
            () => HostCommandRunner.BuildRequest(Ssh(), new HostCommand { Program = "a=b/bin/cmake", Arguments = ["--version"] }));
        var spaced = Assert.Throws<ProgramStartException>(
            () => HostCommandRunner.BuildRequest(Ssh(), new HostCommand { Program = "/opt/my tools/ninja", Arguments = ["--version"] }));
        var spacedOnWindows = Assert.Throws<ProgramStartException>(
            () => HostCommandRunner.BuildRequest(cmd, new HostCommand { Program = @"C:\Program Files\CMake\bin\cmake.exe", Arguments = ["--version"] }));

        Assert.Equal(
            @"'C:\a=b\cmake.exe' could not be started on ssh win-box: cmd ends a program's name at an '=' in it, so no command line sent "
            + @"there starts it as its program; move it to a path of letters, digits and any of '._-/:+\' alone.",
            windows.Message);
        Assert.Equal(
            "'a=b/bin/cmake' could not be started on ssh build-box: a POSIX shell reads it as NAME=value, setting a variable for the "
            + "command after it, so no command line sent there starts it as its program; move it to a path of letters, digits and any "
            + "of '._-/:+' alone.",
            posix.Message);
        Assert.Equal(
            "'/opt/my tools/ninja' could not be started on ssh build-box: it holds a character other than letters, digits and any of "
            + "'._-/=:+', which alone a command line sent there carries as they are, so no command line sent there starts it as its "
            + "program; move it to a path of letters, digits and any of '._-/:+' alone.",
            spaced.Message);
        Assert.Equal(
            @"'C:\Program Files\CMake\bin\cmake.exe' could not be started on ssh win-box: it holds a character other than letters, "
            + @"digits and any of '._-/=:+\', which alone a command line sent there carries as they are, so no command line sent there "
            + @"starts it as its program; move it to a path of letters, digits and any of '._-/:+\' alone.",
            spacedOnWindows.Message);
        Assert.Equal(
            "/opt/a=b/bin/cmake --version",
            HostCommandRunner.BuildRequest(Ssh(), new HostCommand { Program = "/opt/a=b/bin/cmake", Arguments = ["--version"] }).Arguments[^1]);
    }

    /// <summary>
    /// ssh or wsl.exe that will not start never reached the host, whatever was asked of it: the host
    /// is unavailable, said here where the program is known to be the transport. A program run on
    /// this machine that will not start is that program's own failure, and stays one.
    /// </summary>
    [Fact]
    public async Task ATransportThatWillNotStart_LeavesTheHostUnavailable_AndALocalProgramItsOwnFailure()
    {
        var processRunner = Substitute.For<IProcessRunner>();
        processRunner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ProgramStartException("ssh", "'ssh' could not be started: Permission denied"));
        var hosts = new HostCommandRunner(processRunner);
        var command = new HostCommand { Program = "uname", Arguments = ["-s"] };

        var unavailable = await Assert.ThrowsAsync<HarnessException>(
            () => hosts.RunAsync(Ssh(), command, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, unavailable.ExitCode);
        Assert.Equal("ssh build-box could not be reached: 'ssh' could not be started: Permission denied.", unavailable.Message);

        await Assert.ThrowsAsync<ProgramStartException>(
            () => hosts.RunAsync(new HostConnection { Host = HostId.Local }, command, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// The probes start the transport too, and one that will not start is said the same way: WSL that is not installed is
    /// WSL that cannot be reached - never a program of this machine's own that is missing, which ended the command as one.
    /// A transport whose start finds none of it, left to that start by a look that could not place it, is missing as one
    /// the look found nowhere is, with whether it was there could not be established before it started said beside, the
    /// host refused in those words (HostConnector.Unreached) - asked of a look on the start's failure, so one the look finds
    /// nowhere, which no caller looked for before (host-exec's default distribution), reads as found nowhere, nothing said
    /// beside; another program's start that finds none is let through in its own words. Red where the transport's start is
    /// said in its own words (HostCommandRunner.TransportMissing, UnplacedStarts), or where it is said not established
    /// though the look finds it nowhere.
    /// </summary>
    [Fact]
    public async Task AProbeWhoseTransportWillNotStart_LeavesTheHostUnavailable()
    {
        const string Beside = ": whether it is there could not be established before it started, and its start found none";
        var processRunner = Substitute.For<IProcessRunner>();
        processRunner.Locate(Arg.Any<string>()).Returns(call => HostDoubles.Unplaced(call.Arg<string>()));
        processRunner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromException<ProcessResult>(new ExecutableNotFoundException(call.Arg<ProcessRequest>().FileName)));
        var hosts = new HostCommandRunner(processRunner);

        var wsl = await Assert.ThrowsAsync<HarnessException>(
            () => hosts.ProbeDefaultWslDistributionAsync(TestContext.Current.CancellationToken));
        var running = await Assert.ThrowsAsync<HarnessException>(
            () => hosts.ListRunningWslDistributionsAsync(TestContext.Current.CancellationToken));
        var ssh = await Assert.ThrowsAsync<HarnessException>(
            () => hosts.ProbeShellAsync(Ssh(), TestContext.Current.CancellationToken));

        processRunner.Locate(Arg.Any<string>()).Returns(call => HostDoubles.Missing(call.Arg<string>()));

        var nowhere = await Assert.ThrowsAsync<HarnessException>(
            () => hosts.ProbeDefaultWslDistributionAsync(TestContext.Current.CancellationToken));

        processRunner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ExecutableNotFoundException("wsl.exe"));

        var another = await Assert.ThrowsAsync<HarnessException>(
            () => hosts.ProbeDefaultWslDistributionAsync(TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.HostUnavailable, $"WSL could not be reached: wsl.exe was not found, so WSL is not installed on this machine{Beside} (Executable 'wsl' was not found on PATH)."),
            (wsl.ExitCode, wsl.Message));
        Assert.Equal((wsl.ExitCode, wsl.Message), (running.ExitCode, running.Message));
        Assert.Equal(
            (HarnessExit.HostUnavailable, $"ssh build-box could not be reached: ssh was not found on this machine{Beside} (Executable 'ssh' was not found on PATH)."),
            (ssh.ExitCode, ssh.Message));
        Assert.Equal(
            [$"wsl.exe was not found, so WSL is not installed on this machine{Beside} (Executable 'wsl' was not found on PATH)", "wsl.exe was not found, so WSL is not installed on this machine"],
            [HostConnector.Unreached(wsl), HostCommandRunner.TransportMissing(HostCommandRunner.WslProgram, why: null)]);
        Assert.Equal(
            (HarnessExit.HostUnavailable, "WSL could not be reached: wsl.exe was not found, so WSL is not installed on this machine."),
            (nowhere.ExitCode, nowhere.Message));
        Assert.Equal(
            (HarnessExit.HostUnavailable, "WSL could not be reached: Executable 'wsl.exe' was not found on PATH."),
            (another.ExitCode, another.Message));
    }

    /// <summary>
    /// Only a transport that would not start is a host that was never reached. A program of the
    /// host's own that would not start, raised as the check it served failing, and a host that was
    /// reached and could not answer, are not: read as unreachable, either would be said as a host
    /// that is switched off.
    /// </summary>
    [Fact]
    public void OnlyATransportThatWouldNotStart_IsAHostThatWasNeverReached()
    {
        var start = new ProgramStartException("ssh", "'ssh' could not be started: Permission denied");

        Assert.Equal(start.Message, HostConnector.Unreached(new HarnessException(HarnessExit.HostUnavailable, "ssh build-box could not be reached", start)));
        Assert.Null(HostConnector.Unreached(new HarnessException(HarnessExit.CommandFailed, "'ninja -t deps' could not be started", start)));
        Assert.Null(HostConnector.Unreached(new HarnessException(HarnessExit.HostUnavailable, "WSL did not name a default distribution (exit 0)")));
    }

    [Fact]
    public async Task TheProbes_AreGivenNoInput()
    {
        var processRunner = Substitute.For<IProcessRunner>();
        processRunner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(HostResults.Ok(string.Empty)));
        var hosts = new HostCommandRunner(processRunner);

        await hosts.ProbeShellAsync(Ssh(), TestContext.Current.CancellationToken);
        await hosts.ProbeDefaultWslDistributionAsync(TestContext.Current.CancellationToken);
        await hosts.ListRunningWslDistributionsAsync(TestContext.Current.CancellationToken);

        _ = processRunner.Received(3).RunAsync(
            Arg.Is<ProcessRequest>(request => request.StandardInput == string.Empty && !request.HoldStandardInputOpen),
            Arg.Any<CancellationToken>());
    }
}
