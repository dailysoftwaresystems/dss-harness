using DssHarness.Core.Git;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>Which words of scp, sftp and rsync name a place on a machine by its host, by each program's own grammar (<see cref="HostedOperands"/>).</summary>
public sealed class HostedOperandsTests
{
    /// <summary>
    /// A word is read as a place on a machine by its host where its program's own grammar reads it so, and only then: scp's
    /// <c>[user@]host:[path]</c> - a <c>:</c> before any <c>/</c>, a host in brackets to its <c>]</c>, a leading <c>:</c> a
    /// file's, on Windows a second character <c>:</c> a drive's whatever the first, a host of one letter and a bracketed
    /// address's alike, as Win32-OpenSSH's <c>colon()</c> reads one, rsync's so too - and <c>scp://</c>, its path after
    /// the <c>/</c> that follows the host, decoded; sftp's destination alone, a host alone among them; rsync's
    /// <c>host:path</c>, <c>host::module</c>,
    /// <c>rsync://</c> in any case, a later source's <c>:path</c> on the first's host, and <c>--files-from</c>'s value so;
    /// git's remote addresses - <c>ssh://</c> and its spellings, decoded, a <c>/~</c> a home's, <c>git://</c> and
    /// <c>https://</c> a server's place, each said as the server it is (a daemon's module, git's daemon's repository, a web
    /// server's), for ssh and <c>git://</c> a host in brackets after an <c>@[</c> anywhere as git's <c>host_end</c> finds
    /// one, a web address's host its authority's as the web client reads it, the scp-like form as
    /// git's <c>url_is_local_not_ssh</c> and <c>host_end</c> read it - but <c>file://</c>, a remote helper's <c>::</c> and any
    /// other scheme, and a global option's value, each of git's own options that take one read from its one list
    /// (<see cref="GitGlobalOptions"/>: <c>-C</c>, <c>--git-dir</c>, <c>--shallow-file</c>, a file git reads here); a
    /// revision's <c>a:b</c> read so too. An
    /// option's value is none of its operands - a cluster ending at a letter that takes one, a long option its docs say
    /// takes one, spelt whole or started - by the row's own reading of its options (<see cref="ProgramTable.Operands"/>), and
    /// every word after a <c>--</c> that ends its options is one: none that is an option's value (rsync's <c>-T --</c>), and
    /// past git's subcommand, whose options' values the row does not read, none after an option. Red where the row's grammar
    /// is not the program's, or is read apart from the table's: a local path read as another machine's place (named
    /// nowhere then) or another machine's read as a local one.
    /// </summary>
    [Theory]
    [InlineData("scp db.example:/srv/x out", false, "1:@db.example:/srv/x")]
    [InlineData("scp me@db.example: .", false, "1:me@db.example:")]
    [InlineData("scp ./a:b out", false, "")]
    [InlineData("scp :a out", false, "")]
    [InlineData("scp [::1]:x out", false, "1:@::1:x")]
    [InlineData("scp me@[fe80::1]:/x out", false, "1:me@fe80::1:/x")]
    [InlineData("scp -i db.example:key -P 22 db.example:/x out", false, "5:@db.example:/x")]
    [InlineData("scp -rpi key h:/x .", false, "3:@h:/x")]
    [InlineData("scp -Fcfg h:x .", false, "2:@h:x")]
    [InlineData("scp -- -h:x .", false, "2:@-h:x")]
    [InlineData("scp scp://me;fp=x@db.example:2222//srv/a%20b+c out", false, "1:me@db.example:/srv/a b c")]
    [InlineData("scp scp://db.example/rel out", false, "1:@db.example:rel")]
    [InlineData("scp SCP://db.example/rel out", false, "1:@SCP://db.example/rel")]
    [InlineData("scp C:/x hs:y", true, "2:@hs:y")]
    [InlineData("scp C:/x h:y", true, "")]
    [InlineData("scp [::1]:y out", true, "")]
    [InlineData("scp C:/x h:y", false, "1:@C:/x | 2:@h:y")]
    [InlineData("scp a:b out", true, "")]
    [InlineData("sftp db.example", false, "1:@db.example:")]
    [InlineData("sftp me@db.example:/srv/x local:x", false, "1:me@db.example:/srv/x")]
    [InlineData("sftp -b batch sftp://db.example/x", false, "3:@db.example:x")]
    [InlineData("sftp -P 22 [::1]", false, "3:@::1:")]
    [InlineData("rsync -a db.example:/srv/x out/", false, "2:@db.example:/srv/x")]
    [InlineData("rsync -a src/ me@db.example::data/x", false, "3:me@db.example:data/x:module")]
    [InlineData("rsync rsync://db.example:873/data/x out", false, "1:@db.example:data/x:module")]
    [InlineData("rsync RSYNC://db.example out", false, "1:@db.example::module")]
    [InlineData("rsync db.example:a :b out", false, "1:@db.example:a | 2:@db.example:b")]
    [InlineData("rsync a :b", false, "")]
    [InlineData("rsync --exclude db.example:x src/ out/", false, "")]
    [InlineData("rsync --files-from=db.example:/list src/ out/", false, "1:@db.example:/list")]
    [InlineData("rsync --files-from :list db.example:src/ out/", false, "3:@db.example:src/ | 2:@db.example:list")]
    [InlineData("rsync --files-from=:list src/ db.example:dst/", false, "3:@db.example:dst/ | 1:@db.example:list")]
    [InlineData("rsync -e ssh h:x .", false, "3:@h:x")]
    [InlineData("rsync [::1]:x out", false, "1:@::1:x")]
    [InlineData("rsync dir/a:b out", false, "")]
    [InlineData("rsync C:/x hs:y", true, "2:@hs:y")]
    [InlineData("rsync C:/x h:y", true, "")]
    [InlineData("rsync [::1]:y out", true, "")]
    [InlineData("rsync -T /tmp h:x .", false, "3:@h:x")]
    [InlineData("rsync -- -a:x out", false, "2:@-a:x")]
    [InlineData("rsync --temp h:/t src/ out/", false, "")]
    [InlineData("rsync --files :list src/ db.example:dst/", false, "4:@db.example:dst/ | 2:@db.example:list")]
    [InlineData("rsync -T -- -a:x out", false, "")]
    [InlineData("tar -cf h:x .", false, "")]
    [InlineData("git clone db.example:org/repo.git out", false, "2:@db.example:org/repo.git")]
    [InlineData("git clone git@db.example:org/repo out", false, "2:git@db.example:org/repo")]
    [InlineData("git clone ssh://me@db.example:2222/~/repo.git out", false, "2:me@db.example:~/repo.git")]
    [InlineData("git clone ssh://db.example/%7Eme/x%2By out", false, "2:@db.example:~me/x+y")]
    [InlineData("git clone git+ssh://[::1]/srv/repo out", false, "2:@::1:/srv/repo")]
    [InlineData("git fetch git://db.example/repo", false, "2:@db.example:/repo:git-daemon")]
    [InlineData("git clone https://me%40x@db.example:8443/org/repo.git", false, "2:me@x@db.example:/org/repo.git:web")]
    [InlineData("git clone https://db.example/a%20b out", false, "2:@db.example:/a b:web")]
    [InlineData("git clone file:///srv/repo out", false, "")]
    [InlineData("git clone ext::ssh out", false, "")]
    [InlineData("git clone foo://db.example/x out", false, "")]
    [InlineData("git clone C:/x out", true, "")]
    [InlineData("git clone C:/x out", false, "2:@C:/x")]
    [InlineData("git -C /srv/x:y fetch db.example:repo", false, "4:@db.example:repo")]
    [InlineData("git --git-dir x:y fetch", false, "")]
    [InlineData("git --shallow-file h:x status", false, "")]
    [InlineData("git --attr-source h:x --super-prefix h:y/ status", false, "")]
    [InlineData("git --namespace h:x -c a=b fetch h:y", false, "6:@h:y")]
    [InlineData("git -C h:x -c h:z fetch h:y", false, "6:@h:y")]
    [InlineData("git fetch -- h:x", false, "3:@h:x")]
    [InlineData("git push -q -- -h:x", false, "")]
    [InlineData("git show main:src/x", false, "2:@main:src/x")]
    [InlineData("git fetch [a:b/c]:x", false, "2:@a:b/c:x")]
    [InlineData("git fetch git@[::1]:x", false, "2:git@::1:x")]
    [InlineData("git fetch [h]rest:x", false, "2:@h:x")]
    [InlineData("git fetch [::1]", false, "")]
    [InlineData("git fetch h:a~b", false, "2:@h:~b")]
    [InlineData("git fetch :x", false, "2:@:x")]
    [InlineData("git fetch 1:x", true, "")]
    [InlineData("git fetch 1:x", false, "2:@1:x")]
    [InlineData("git fetch \u00E4\u00E4:x", true, "")]
    [InlineData("git fetch \u00E4\u00E4:x", false, "2:@\u00E4\u00E4:x")]
    [InlineData("git fetch \U0001F600:x", true, "")]
    [InlineData("git fetch ssh://db%2Fexample/x", false, "2:@db:/example/x")]
    [InlineData("git fetch git://db.example/~me/x", false, "2:@db.example:~me/x:git-daemon")]
    [InlineData("git fetch ssh://other.example/x@[localhost]/home/u/repo", false, "2:other.example/x@localhost:/home/u/repo")]
    [InlineData("git fetch ssh://me@[::1]:22/srv/x", false, "2:me@::1:/srv/x")]
    [InlineData("git fetch ssh://[db.example:22]/p", false, "2:@db.example:/p")]
    [InlineData("git fetch [localhost:22]:/srv/x", false, "2:@localhost:/srv/x")]
    [InlineData("git fetch git://[db.example:22]/p", false, "2:@db.example:22:/p:git-daemon")]
    [InlineData("git fetch https://other.example/x@[localhost]/r", false, "2:@other.example:/x@[localhost]/r:web")]
    [InlineData("git fetch https://[::1]:8080/r", false, "2:@::1:/r:web")]
    [InlineData("git fetch ssh://db.example/x%00y", false, "2:@db.example:/x%00y")]
    public void AWord_IsAPlaceOnAMachineByItsHost_OnlyWhereItsProgramsGrammarReadsItSo(string line, bool windows, string expected)
    {
        var words = line.Split(' ');
        var row = ProgramTable.RowOf(words[0]);

        Assert.NotNull(row);
        Assert.Equal(expected, string.Join(" | ", HostedOperands.Of(row, words, windows).Select(word => $"{word.Index}:{word.User}@{word.Host}:{word.Path}{Served(word.Served)}")));
    }

    /// <summary>
    /// What git reaches by ssh or its daemon is decoded as git's url_decode decodes it, by the one reading of its escapes:
    /// each %XX its byte; an escape of no byte, or of the NUL, left as it stands; and an escaped byte that spells no UTF-8
    /// with those beside it left as written, said so - git hands its bytes on as they are. Red where the NUL is decoded, or
    /// where a byte that spells no UTF-8 is not said (HostedOperands.GitDecoded).
    /// </summary>
    [Theory]
    [InlineData("a%2Fb", "a/b", true)]
    [InlineData("a%00b", "a%00b", true)]
    [InlineData("a%zzb%4", "a%zzb%4", true)]
    [InlineData("%C3%A9", "\u00e9", true)]
    [InlineData("x%FFy%41", "x%FFyA", false)]
    [InlineData("%C3%A9%C3", "\u00e9%C3", false)]
    [InlineData("\u00e9%A9", "\u00e9%A9", false)]
    public void AGitAddressesEscapes_AreReadAsGitsUrlDecodeReadsThem(string text, string read, bool spelt)
    {
        var decoded = HostedOperands.GitDecoded(text, out var whole);

        Assert.Equal((read, spelt), (decoded, whole));
    }

    /// <summary>
    /// A git address's host and port, where git reaches it itself, are read by one reading as git's connect.c reads them
    /// (HostedOperands.GitHostAndPort), its URLs' and its scp-like form's alike: get_host_and_port's port after the first :
    /// past a host in brackets, or the host's first where none opens it, where strtol reads all of it as a number from 0 to
    /// 65535, the host cut at it or at a : nothing follows; and, by ssh alone, get_port's over the host where none follows -
    /// its first : and a whole such number - so a port written inside the brackets is ssh's port, never a part of its host,
    /// while git's daemon keeps it in its host and an IPv6 address reads none at its first : and stays whole. A web
    /// address's port is its web client's, after its host. Red where a port in the brackets stays in the host - another
    /// machine, its tree read over ssh from this one - where only a : at once after the ] is read, what follows it is taken
    /// whatever it is, or a host's port is read past a : no number follows.
    /// </summary>
    [Theory]
    [InlineData("ssh://[db.example]:22/p", "db.example", "22")]
    [InlineData("ssh://[db.example]x:22/p", "db.example", "22")]
    [InlineData("ssh://me@[db.example]x:2222/p", "db.example", "2222")]
    [InlineData("git://[db.example]:0065535/p", "db.example", "0065535")]
    [InlineData("git://[db.example]:x/p", "db.example", null)]
    [InlineData("ssh://[db.example]:65536/p", "db.example", null)]
    [InlineData("ssh://[db.example]:-1/p", "db.example", null)]
    [InlineData("ssh://[db.example]:/p", "db.example", null)]
    [InlineData("ssh://[db.example]/p", "db.example", null)]
    [InlineData("ssh://[db.example:22]/p", "db.example", "22")]
    [InlineData("ssh://me@[localhost:22]/p", "localhost", "22")]
    [InlineData("ssh://[me@localhost:22]/p", "localhost", "22")]
    [InlineData("ssh://[db.example:x]/p", "db.example:x", null)]
    [InlineData("git://[db.example:22]/p", "db.example:22", null)]
    [InlineData("ssh://[::1:22]/p", "::1:22", null)]
    [InlineData("ssh://[::1]:22/p", "::1", "22")]
    [InlineData("ssh://db.example:22/p", "db.example", "22")]
    [InlineData("ssh://db.example:x/p", "db.example:x", null)]
    [InlineData("ssh://db.example:/p", "db.example", null)]
    [InlineData("ssh://a:b@db.example:22/p", "db.example:22", null)]
    [InlineData("git://db.example:9418/p", "db.example", "9418")]
    [InlineData("[localhost:22]:/srv/x", "localhost", "22")]
    [InlineData("me@[localhost:22]:/srv/x", "localhost", "22")]
    [InlineData("[::1:22]:x", "::1:22", null)]
    [InlineData("db.example:22", "db.example", null)]
    [InlineData("https://db.example:x/r", "db.example", "x")]
    public void AGitAddressesHostAndPort_AreReadAsGitsConnectReadsThem(string address, string host, string? port)
    {
        var read = HostedOperands.GitAddressOf(address, windows: false);

        Assert.Equal((host, port), (read.Hosted?.Host, read.Port));
    }

    /// <summary>
    /// Whether a git address's port is one its transport reads follows from its transport and its port alone
    /// (GitAddress.PortRead), so no address can be built holding another answer: git's own, ssh and git, read whatever
    /// they hold - connect.c leaves one it does not read as a number in its host - and any other's only where digits alone
    /// follow its colon, or where it names none. Red where the answer is held apart from them, or git's daemon is read as
    /// a web address.
    /// </summary>
    [Fact]
    public void AGitAddressesPortRead_FollowsFromItsTransportAndPort()
    {
        (string Transport, string? Port)[] given = [("ssh", "+22"), ("git", "x"), ("https", "443"), ("https", "x"), ("https", null)];

        Assert.Equal(
            new[] { true, true, true, false, true },
            given.Select(address => new GitAddress(address.Transport, Url: true, Hosted: null, address.Port).PortRead));
    }

    /// <summary>What a word's place a server there serves is, by a tag of its own: an rsync daemon's module, git's daemon's repository, a web server's; none where it names a path.</summary>
    private static string Served(string? served) => served switch
    {
        null => string.Empty,
        HostedOperands.RsyncModule => ":module",
        HostedOperands.GitDaemonRepository => ":git-daemon",
        HostedOperands.WebRepository => ":web",
        _ => $":{served}",
    };

    /// <summary>Each word looked at a fixed number of times, however many words and characters a line holds: red where the reading grows faster than the line.</summary>
    [Fact]
    public void TheReading_IsLinearInTheLine()
    {
        var rsync = ProgramTable.RowOf("rsync")!;

        LinearWork.Holds(count => () => HostedOperands.Of(rsync, ["rsync", .. Enumerable.Repeat("-T", count), $"{new string('h', count)}:x", .. Enumerable.Repeat(":y", count), "out"], windows: false), 32, "steps of a line's hosted words");
    }
}
