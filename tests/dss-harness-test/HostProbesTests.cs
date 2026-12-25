using NSubstitute;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// What programs on a host print is read before a leg is placed there. A reader that guessed at text
/// it did not recognise would place a leg on a host that cannot run it.
/// </summary>
public sealed class HostProbesTests
{
    [Theory]
    [InlineData("Linux x86_64\n", "linux", "x86_64")]
    [InlineData("Linux aarch64", "linux", "arm64")]
    [InlineData("Darwin arm64\n", "macos", "arm64")]
    public void ReadUname_TranslatesTheSystemAndTheMachine(string output, string os, string processor)
    {
        var (actualOs, actualProcessor) = HostProbes.ReadUname(output);

        Assert.Equal(os, actualOs);
        Assert.Equal(processor, actualProcessor);
    }

    [Fact]
    public void ReadUname_ReadsNothing_FromTextThatIsNotItsOutput()
    {
        var (os, processor) = HostProbes.ReadUname("uname: command not found");

        Assert.Null(os);
        Assert.Null(processor);
    }

    [Fact]
    public void ReadSdks_ReadsEverySdk_AndSkipsABannerBeforeThem()
    {
        const string Output = "Welcome to .NET!\n---------------------\n8.0.414 [/usr/lib/dotnet/sdk]\n10.0.100 [/usr/lib/dotnet/sdk]\n";

        var sdks = HostProbes.ReadSdks(Output);

        Assert.Equal(["8.0.414", "10.0.100"], sdks.Select(sdk => sdk.Version));
        Assert.Equal([8, 10], sdks.Select(sdk => sdk.Major));
        Assert.All(sdks, sdk => Assert.False(sdk.OnWindows));
    }

    [Fact]
    public void ReadSdks_TellsAWindowsInstallation_ByItsPath()
    {
        var sdk = Assert.Single(HostProbes.ReadSdks("10.0.401 [C:\\Program Files\\dotnet\\sdk]\r\n"));

        Assert.True(sdk.OnWindows);
        Assert.Equal(10, sdk.Major);
    }

    [Fact]
    public void TryReadToolVersion_FindsTheTool_WhateverTheCaseOfItsId()
    {
        const string Output = """
            {"version":1,"data":[{"packageId":"dotnet-dump","version":"9.0.1","commands":["dotnet-dump"]},{"packageId":"dssharness","version":"0.2.0-beta","commands":["DssHarness"]}]}
            """;

        Assert.True(HostProbes.TryReadToolVersion(Output, "DssHarness", out var version));
        Assert.Equal("0.2.0-beta", version);
    }

    [Fact]
    public void TryReadToolVersion_ReadsATool_ThatIsNotInstalled()
    {
        Assert.True(HostProbes.TryReadToolVersion("""{"version":1,"data":[]}""", "DssHarness", out var version));
        Assert.Null(version);
    }

    [Fact]
    public void TryReadToolVersion_FindsTheDocument_AfterABanner()
    {
        const string Output = "Welcome to .NET!\n{\"version\":1,\"data\":[{\"packageId\":\"dssharness\",\"version\":\"1.0.0\"}]}";

        Assert.True(HostProbes.TryReadToolVersion(Output, "DssHarness", out var version));
        Assert.Equal("1.0.0", version);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Tool list failed")]
    [InlineData("{ not json")]
    [InlineData("""{"version":1}""")]
    public void TryReadToolVersion_RefusesTextThatIsNotTheListing(string output)
    {
        Assert.False(HostProbes.TryReadToolVersion(output, "DssHarness", out _));
    }

    [Fact]
    public void IsMissingDistribution_ReadsTheErrorCode_WhateverLanguageTheSentenceIsIn()
    {
        // Measured on a Windows set to Portuguese: the sentence is translated, the code is not.
        Assert.True(HostProbes.IsMissingDistribution(
            "Não há distribuição com o nome fornecido.\nCódigo de erro: Wsl/Service/WSL_E_DISTRO_NOT_FOUND"));
        Assert.False(HostProbes.IsMissingDistribution("Linux x86_64"));
    }

    [Fact]
    public void IsMissingProgramInWsl_ReadsWhatWslPrints_ForAProgramTheDistributionLacks()
    {
        // Measured: what WSL prints when --exec names a program the distribution does not have.
        const string Output = "<3>WSL (708) ERROR: CreateProcessCommon:559: execvpe(dotnet) failed: No such file or directory";

        Assert.True(HostProbes.IsMissingProgramInWsl(Output, "dotnet"));
        Assert.False(HostProbes.IsMissingProgramInWsl(Output, "uname"));
    }

    /// <summary>
    /// A listing names the tool where a line names its program: a line of <c>ps</c> by its last name after the last
    /// <c>/</c> of the POSIX path it gives - a backslash there a character of a name, so <c>x\DssHarness</c> is none -
    /// and a line of <c>tasklist</c> by the image it begins with.
    /// </summary>
    [Theory]
    [InlineData("bash\nsshd\nDssHarness\n", true)]
    [InlineData("/Users/dev/.dotnet/tools/dssharness\n", true)]
    [InlineData("\"svchost.exe\",\"1234\",\"Services\",\"0\",\"10,000 K\"\r\n\"DssHarness.exe\",\"4321\",\"Console\",\"1\",\"50,000 K\"\r\n", true)]
    [InlineData("bash\nDssHarness-helper\nsshd\n", false)]
    [InlineData("/usr/local/bin/x\\DssHarness\n", false)]
    [InlineData("\"svchost.exe\",\"1234\",\"Services\",\"0\",\"10,000 K\"\r\n", false)]
    public void ListsProcess_FindsTheTool_InEitherKindOfListing(string listing, bool expected)
    {
        Assert.Equal(expected, HostProbes.ListsProcess(listing, "DssHarness"));
    }

    /// <summary>
    /// A program's whole path - this process's own, or one a process table gives - names the tool by its last name as the
    /// system that gave it spells the path, never as a listing's line reads: on Windows after either slash, so the
    /// installed tool's own program is the tool's and an update run from it is refused there; on Linux and macOS after
    /// <c>/</c> alone, a backslash a character of a name.
    /// </summary>
    [Theory]
    [InlineData(@"C:\Users\dev\.dotnet\tools\dssharness.exe", true, true)]
    [InlineData(@"C:\Users\dev\.dotnet\tools/DssHarness", true, true)]
    [InlineData("dssharness.exe", true, true)]
    [InlineData(@"C:\Users\dev\.dotnet\tools\dssharness-helper.exe", true, false)]
    [InlineData("/home/dev/.dotnet/tools/dssharness", false, true)]
    [InlineData(@"/usr/local/bin/x\dssharness", false, false)]
    [InlineData(@"C:\Users\dev\.dotnet\tools\dssharness.exe", false, false)]
    public void AProgramsWholePath_NamesTheTool_ByTheSystemThatGaveIt(string program, bool windows, bool expected)
    {
        Assert.Equal(expected, ToolPackage.IsCommand(program, windows));
    }

    /// <summary>
    /// What a program printed is quoted whole, on one line - each of its lines trimmed, the empty ones dropped - so the
    /// first line that went wrong is in it as surely as the last.
    /// </summary>
    [Fact]
    public void Quoted_KeepsAllOfALongOutput_OnOneLine()
    {
        var output = string.Join("\n", Enumerable.Range(1, 200).Select(index => $"line {index}  ")) + "\n\n\r\nthe actual error\n";

        var quoted = HostProbes.Quoted(output);

        Assert.Equal(string.Join(" / ", Enumerable.Range(1, 200).Select(index => $"line {index}")) + " / the actual error", quoted);
        Assert.Equal(quoted, HostProbes.Excerpt(output));
    }

    /// <summary>
    /// A probe's output of three megabytes - a vcvarsall dump, a listing of every SDK - is kept whole, its first line and
    /// its last: cut to three hundred characters of the code's own, the line that said what went wrong was the one lost.
    /// </summary>
    [Fact]
    public void AThreeMegabyteProbeOutput_IsKeptWhole()
    {
        var lines = Enumerable.Range(1, 100_000).Select(index => $"set VARIABLE_{index:000000}=a value of its own").ToList();
        var output = string.Join("\r\n", lines);

        Assert.True(output.Length > 3_000_000);

        var quoted = HostProbes.Quoted(output);

        Assert.Equal(string.Join(" / ", lines), quoted);
        Assert.StartsWith("set VARIABLE_000001=", quoted, StringComparison.Ordinal);
        Assert.EndsWith("set VARIABLE_100000=a value of its own", quoted, StringComparison.Ordinal);
    }

    /// <summary>
    /// Only ssh failing to connect reads as a host that could not be reached: not the same words from a
    /// program that ran and exited otherwise, from one that ran out of time, from WSL, whose programs keep
    /// their own exit codes, or from a program this machine ran itself.
    /// </summary>
    [Theory]
    [InlineData("ssh", 255, false, true)]
    [InlineData("ssh", 1, false, false)]
    [InlineData("ssh", 255, true, false)]
    [InlineData("wsl", 255, false, false)]
    [InlineData("wsl", -1, false, false)]
    [InlineData(null, 255, false, false)]
    public void Unreached_IsSshFailingToConnect_AndNothingElse(string? transport, int exitCode, bool timedOut, bool unreached)
    {
        var result = new ProcessResult(exitCode, string.Empty, "ssh: Could not resolve hostname mac.local: No such host is known.\n", TimeSpan.Zero, timedOut);
        var through = transport switch
        {
            "ssh" => new HostConnection { Host = HostId.Ssh("mac"), Address = "mac.local" },
            "wsl" => new HostConnection { Host = HostId.Wsl("Example-Linux"), Distribution = "Example-Linux" },
            _ => null,
        };

        var said = HostProbes.Unreached(result, through);

        Assert.Equal(unreached ? "the host could not be reached: ssh said ssh: Could not resolve hostname mac.local: No such host is known." : null, said);
    }

    /// <summary>
    /// Where a connection is pinned, ssh names the address this machine resolved, and every line the harness
    /// relays names the host as the configuration declares it instead: a reason, a quotation and a raw line
    /// alike. An address this machine worked out is not the reader's to publish.
    /// </summary>
    [Fact]
    public void APinnedAddress_IsRelayedAsTheConfigurationDeclaresTheHost()
    {
        const string resolved = "198.51.100.7";
        var pinned = new HostConnection
        {
            Host = HostId.Ssh("mac"),
            Address = "mac.invalid",
            Pin = new SshPin(resolved, "mac.invalid"),
            Resolved = Learnt(resolved),
        };
        var timedOut = HostResults.Failed(255, $"ssh: connect to host {resolved} port 22: Connection timed out\n");

        Assert.Equal(
            "the host could not be reached: ssh said ssh: connect to host mac.invalid port 22: Connection timed out",
            HostProbes.Unreached(timedOut, pinned));
        Assert.DoesNotContain(resolved, HostProbes.NeverFinished("'build'", timedOut, pinned), StringComparison.Ordinal);
        Assert.DoesNotContain(resolved, HostProbes.Failure("'build'", timedOut, pinned), StringComparison.Ordinal);
        Assert.Equal(
            $"Connection to mac.invalid port 22 timed out",
            HostProbes.AsConfigured($"Connection to {resolved} port 22 timed out", pinned));
    }

    /// <summary>
    /// Only the address itself is rewritten, never a longer one that merely begins with it: a line the
    /// command's own work printed would otherwise name an address that never existed.
    /// </summary>
    [Theory]
    [InlineData("connecting to 10.0.0.50:8080", "connecting to 10.0.0.50:8080")]
    [InlineData("ssh: connect to host 10.0.0.5 port 22: Connection timed out", "ssh: connect to host mac.invalid port 22: Connection timed out")]
    [InlineData("at 10.0.0.5, not 10.0.0.51", "at mac.invalid, not 10.0.0.51")]
    public void ALongerAddressThatMerelyBeginsWithThePinned_IsLeftAlone(string said, string expected)
    {
        var pinned = new HostConnection
        {
            Host = HostId.Ssh("mac"),
            Address = "mac.invalid",
            Pin = new SshPin("10.0.0.5", "mac.invalid"),
            Resolved = Learnt("10.0.0.5"),
        };

        Assert.Equal(expected, HostProbes.AsConfigured(said, pinned));
    }

    /// <summary>
    /// Every address the host's name resolved to is written as the configuration declares the host, however ssh
    /// spells it and wherever it puts it, the pinned one or another of them. Measured: a refused key is
    /// "user@&lt;address&gt;: Permission denied", with ssh's colon after the address. Linux's ssh names a
    /// link-local address dialled as <c>%2</c> by its interface, <c>%eth0</c>. A connection whose pin was
    /// dropped lets ssh dial whichever address it chooses. ssh's debug lines put a port after the address, an
    /// IPv6 one unbracketed where the line's shape says where the port starts. And ifconfig sticks a label to the
    /// address's front. What surrounds the address stays as it was.
    /// </summary>
    [Theory]
    [InlineData("harness@192.0.2.10: Permission denied (publickey).", "harness@mac.invalid: Permission denied (publickey).")]
    [InlineData("harness@fe80::1c2b:3d4e:5f60:7182%12: Permission denied (publickey).", "harness@mac.invalid: Permission denied (publickey).")]
    [InlineData("Connection to fe80::1c2b:3d4e:5f60:7182%eth0 port 22 timed out", "Connection to mac.invalid port 22 timed out")]
    [InlineData("ssh: connect to host FE80:0:0:0:1C2B:3D4E:5F60:7182%12 port 22: Connection refused", "ssh: connect to host mac.invalid port 22: Connection refused")]
    [InlineData("Connection to fe80::1c2b:3d4e:5f60:7182 port 22 timed out", "Connection to mac.invalid port 22 timed out")]
    [InlineData("Connection reset by ::ffff:192.0.2.10 port 22", "Connection reset by mac.invalid port 22")]
    [InlineData("the build reached 192.0.2.10.", "the build reached mac.invalid.")]
    [InlineData("Connection to 192.0.2.10 port 22 timed out / Connection to 2001:db8::7 port 22 timed out", "Connection to mac.invalid port 22 timed out / Connection to mac.invalid port 22 timed out")]
    [InlineData("listening on fe80::1c2b:3d4e:5f60:7182%eth0.", "listening on mac.invalid.")]
    [InlineData("Connection to fe80::1c2b:3d4e:5f60:7182%eth0.100 port 22 timed out", "Connection to mac.invalid port 22 timed out")]
    [InlineData("debug1: Authenticating to 192.0.2.10:22 as 'harness'", "debug1: Authenticating to mac.invalid:22 as 'harness'")]
    [InlineData("debug1: Authenticating to fe80::1c2b:3d4e:5f60:7182%12:22 as 'harness'", "debug1: Authenticating to mac.invalid:22 as 'harness'")]
    [InlineData("debug1: Connecting to mac.invalid [fe80::1c2b:3d4e:5f60:7182%12] port 22.", "debug1: Connecting to mac.invalid [mac.invalid] port 22.")]
    [InlineData("a scope left empty: fe80::1c2b:3d4e:5f60:7182%", "a scope left empty: mac.invalid%")]
    [InlineData("Connection to 2001:db8:: port 22 timed out", "Connection to mac.invalid port 22 timed out")]
    [InlineData("harness@2001:db8::: Permission denied (publickey).", "harness@mac.invalid: Permission denied (publickey).")]
    [InlineData("inet addr:192.0.2.10  Bcast:192.0.2.255  Mask:255.255.255.0", "inet addr:mac.invalid  Bcast:192.0.2.255  Mask:255.255.255.0")]
    [InlineData("dead:192.0.2.10 and x:y:192.0.2.10", "dead:mac.invalid and x:y:mac.invalid")]
    [InlineData("debug1: Authenticating to 2001:db8::7:22 as 'harness'", "debug1: Authenticating to mac.invalid:22 as 'harness'")]
    [InlineData("listening on 192.0.2.10:8080 and fe80::1c2b:3d4e:5f60:7182%12:8080", "listening on mac.invalid:8080 and mac.invalid:8080")]
    [InlineData("three labels stacked: a:b:c:192.0.2.10", "three labels stacked: a:b:c:mac.invalid")]
    [InlineData("five labels: one:two:three:four:five:192.0.2.10 and eth0:lo:br0:wg0:tun0:fe80::1c2b:3d4e:5f60:7182%12", "five labels: one:two:three:four:five:mac.invalid and eth0:lo:br0:wg0:tun0:mac.invalid")]
    public void EveryAddressTheNameResolvedTo_IsRelayedAsTheConfigurationDeclaresTheHost_HoweverSshSpellsIt(string said, string expected)
    {
        var resolved = new HostConnection
        {
            Host = HostId.Ssh("mac"),
            Address = "mac.invalid",
            Pin = new SshPin("192.0.2.10", "mac.invalid"),
            Resolved = Learnt("192.0.2.10", "fe80::1c2b:3d4e:5f60:7182%12", "2001:db8::7", "2001:db8::"),
        };

        Assert.Equal(expected, HostProbes.AsConfigured(said, resolved));
    }

    /// <summary>
    /// An address behind five labels stacked before it - an interface's name, an alias, a bridge, a tunnel and a scope, as
    /// a tool that labels addresses prints them - is the address, read by one pass over the colons as the token's grammar
    /// has it, and named as the configuration declares the host. Held to two labels, an address behind more was left as
    /// ssh wrote it, the resolved address in the reader's line.
    /// </summary>
    [Fact]
    public void FiveLabels_GiveTheAddress()
    {
        var resolved = new HostConnection
        {
            Host = HostId.Ssh("mac"),
            Address = "mac.invalid",
            Pin = new SshPin("192.0.2.10", "mac.invalid"),
            Resolved = Learnt("192.0.2.10", "fe80::1c2b:3d4e:5f60:7182%12"),
        };

        Assert.Equal(
            "one:two:three:four:five:mac.invalid and eth0:lo:br0:wg0:tun0:mac.invalid",
            HostProbes.AsConfigured("one:two:three:four:five:192.0.2.10 and eth0:lo:br0:wg0:tun0:fe80::1c2b:3d4e:5f60:7182%12", resolved));
    }

    /// <summary>
    /// What only looks like one of the addresses is left as it is - another address, one beginning with it, and a
    /// version or a number that would parse as it: '192.0.522' and '3221225994' are both 192.0.2.10 to a parser - and so
    /// is one of them standing where no word of its own sets it apart: before a URL's escape.
    /// </summary>
    [Theory]
    [InlineData("version 192.0.522 and 3221225994 bytes")]
    [InlineData("at 0300.0.2.10")]
    [InlineData("listening on fe80::1c2b:3d4e:5f60:7183%12 and ::1")]
    [InlineData("connecting to 192.0.2.100, then 192.0.2.1:8080")]
    [InlineData("std::fe80::1c2b and fe80::1c2b:3d4e:5f60:7182:9")]
    [InlineData("fetched http://192.0.2.10%2Fpath")]
    [InlineData("a neighbour at 2001:db8::7:22, and a card at 00:1a:2b:3c:4d:5e")]
    [InlineData("debug1: Authenticating to 2001:db8::8:22 as 'harness'")]
    public void WhatOnlyLooksLikeAnAddressTheNameResolvedTo_IsLeftAlone(string said)
    {
        var resolved = new HostConnection
        {
            Host = HostId.Ssh("mac"),
            Address = "mac.invalid",
            Resolved = Learnt("192.0.2.10", "fe80::1c2b:3d4e:5f60:7182%12", "2001:db8::7"),
        };

        Assert.Equal(said, HostProbes.AsConfigured(said, resolved));
    }

    /// <summary>
    /// A word a host prints is read in one pass however long it is: a line of a hundred thousand full stops, as a test
    /// runner prints one for each test, or of a hundred thousand labels, is left as it is; and reading a long line costs
    /// about what reading a sixteenth of it as many times as makes as many characters costs, never sixteen times that, as
    /// a reading that looked from every start of a word to its end would. The growth is measured, never the clock: both
    /// readings read as many characters, so a busy machine slows them alike; each is repeated until it is long beside a
    /// scheduler's slice; the words measured are kept below the size the runtime keeps apart on its large object heap, so
    /// that no reading is slowed by the collection such a size brings about; and five pairs are read in turn in one
    /// process and the middle one by its ratio is kept, so a pause the runtime takes beside a reading moves one pair and
    /// never the middle. The bound on the whole is a hang's alone.
    /// </summary>
    [Fact(Timeout = 60_000)]
    public void ALongWord_IsReadInOnePass()
    {
        static string Line(int part) => new string('.', 2_600 * part) + " 192.0.2.10 " + new string(':', 2_600 * part) + " " + new string('a', 2_600 * part) + " " + string.Concat(Enumerable.Repeat("a:", 1_300 * part));

        static TimeSpan Reading(string line, HostConnection through, int times)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();

            for (var at = 0; at < times; at++)
            {
                _ = HostProbes.AsConfigured(line, through);
            }

            return watch.Elapsed;
        }

        // A reading of the whole line, and a reading of a sixteenth of it as many times as read as many characters.
        const int Whole = 16;
        const int Sixteenth = 16 * Whole;
        var resolved = new HostConnection { Host = HostId.Ssh("mac"), Address = "mac.invalid", Resolved = Learnt("192.0.2.10") };
        var brief = Line(1);
        var whole = Line(16);

        // Each read once before any is measured, as a reading is compiled to the machine's code but once.
        _ = Reading(brief, resolved, Sixteenth);
        _ = Reading(whole, resolved, Whole);

        var growth = new double[5];

        for (var pair = 0; pair < growth.Length; pair++)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            growth[pair] = Reading(whole, resolved, Whole).Ticks / (double)Reading(brief, resolved, Sixteenth).Ticks;
        }

        Array.Sort(growth);
        var middle = growth[growth.Length / 2];

        Assert.True(middle <= 3, $"a long line took {middle:n1} times what reading a sixteenth of it, as many times, took - the middle of five pairs, from {growth[0]:n1} to {growth[^1]:n1} - where one pass reads as much");

        var labels = string.Concat(Enumerable.Repeat("a:", 100_000));

        Assert.Equal(
            new string('.', 200_000) + " mac.invalid " + new string(':', 200_000) + " " + new string('a', 200_000) + " " + labels,
            HostProbes.AsConfigured(new string('.', 200_000) + " 192.0.2.10 " + new string(':', 200_000) + " " + new string('a', 200_000) + " " + labels, resolved));
    }

    /// <summary>
    /// What a call made before the last said - a pinned call that reached nothing, before the one made again - is said ahead
    /// of the last call's words, both where the program failed there and where the host could not be reached. Red where the
    /// last call's words alone were said.
    /// </summary>
    [Fact]
    public void WhatAnEarlierCallSaid_IsSaidAheadOfTheLastCallsWords()
    {
        const string earlier = "ssh: connect to host mac.invalid port 22: Connection timed out\n";
        var connection = new HostConnection { Host = HostId.Ssh("mac"), Address = "mac.invalid" };

        Assert.Equal(
            "'build' (exit 1): ssh: connect to host mac.invalid port 22: Connection timed out / build: not found",
            HostProbes.Failure("'build'", HostResults.Failed(1, "build: not found\n") with { EarlierError = earlier }, connection));
        Assert.Equal(
            "the host could not be reached: ssh said ssh: connect to host mac.invalid port 22: Connection timed out / Connection closed by mac.invalid port 22",
            HostProbes.CouldNotReach(HostResults.Failed(255, "Connection closed by mac.invalid port 22\n") with { EarlierError = earlier }, connection));
    }

    /// <summary>
    /// A connection that was never pinned still has the addresses its name resolved to written as declared: ssh,
    /// looking the name up itself, names whichever it dialled.
    /// </summary>
    [Fact]
    public void AnUnpinnedConnection_StillHasTheAddressesItsNameResolvedToWrittenAsDeclared()
    {
        var unpinned = new HostConnection
        {
            Host = HostId.Ssh("mac"),
            Address = "mac.invalid",
            Resolved = Learnt("192.0.2.10", "fe80::1c2b:3d4e:5f60:7182%12"),
        };

        Assert.Equal(
            "the host could not be reached: ssh said Connection timed out during banner exchange / Connection to mac.invalid port 22 timed out",
            HostProbes.CouldNotReach(
                HostResults.Failed(255, "Connection timed out during banner exchange\nConnection to fe80::1c2b:3d4e:5f60:7182%12 port 22 timed out\n"),
                unpinned));
    }

    /// <summary>
    /// Nothing is rewritten where the connection knows of no address its name resolved to - none was learnt, as for a
    /// host reached through a jump host, or what was learnt is no address - or where there is no connection at all:
    /// those words are already the reader's own.
    /// </summary>
    [Fact]
    public void WhereNoAddressItsNameResolvedToIsKnown_SshsWordsAreRelayedAsTheyAre()
    {
        const string said = "ssh: connect to host mac.invalid port 22: Connection timed out";

        Assert.Equal(said, HostProbes.AsConfigured(said, null));
        Assert.Equal(said, HostProbes.AsConfigured(said, new HostConnection { Host = HostId.Ssh("mac"), Address = "mac.invalid" }));
        Assert.Equal(said, HostProbes.AsConfigured(said, new HostConnection { Host = HostId.Ssh("mac"), Address = "mac.invalid", Resolved = Learnt("mac.invalid") }));
    }

    /// <summary>
    /// A program whose end never came back is said as a host that could not be reached where ssh never
    /// connected, and otherwise as a program that may have run only in part, with what the connection said.
    /// </summary>
    [Theory]
    [InlineData("ssh: Could not resolve hostname mac.local: No such host is known.\n", "the host could not be reached: ssh said ssh: Could not resolve hostname mac.local: No such host is known.")]
    [InlineData("Connection to mac.local closed by remote host.\n", "'build' never reported how it finished, so it may not have run, or run only in part; the connection ended with exit 255: Connection to mac.local closed by remote host.")]
    [InlineData("", "'build' never reported how it finished, so it may not have run, or run only in part; the connection ended with exit 255")]
    public void NeverFinished_SaysTheHostWasNotReached_OnlyWhereSshNeverConnected(string standardError, string expected)
    {
        var said = HostProbes.NeverFinished("'build'", HostResults.Failed(255, standardError), new HostConnection { Host = HostId.Ssh("mac"), Address = "mac.local" });

        Assert.Equal(expected, said);
    }

    /// <summary>A connection to mac.invalid's addresses, learnt as <paramref name="addresses"/>; nothing here looks the name up again.</summary>
    private static ResolvedAddresses Learnt(params string[] addresses)
        => new(new AddressResolution("mac.invalid", Attempts: 1, addresses), Substitute.For<IHostAddressResolver>());
}
