using DssHarness.Core.Git;

namespace DssHarness.Tests;

/// <summary>
/// How the tool reads a git configuration file (<see cref="GitConfigText.Read"/>) - as git's own parser does, held to the
/// real git's listing of the same file - and which of its keys the configuration a mirror makes takes
/// (<see cref="GitMirrorSettings"/>).
/// </summary>
public sealed class GitConfigTextTests
{
    /// <summary>
    /// Each key a file sets is read as the real git lists it (<c>git config --file --list -z</c>), in order: a byte order
    /// mark passed; a section's name and a key's lowercased, a subsection kept as written but in the old form
    /// (<c>[a.B]</c>), whose subsection is lowercased, a <c>\</c> in a quoted subsection taking the next character as it is;
    /// a key with no <c>=</c> given no value, one with an empty one the empty value; a value's blanks at either end dropped
    /// but those inside quotes, a comment outside quotes ending it, a <c>\</c> before a line's end - a line feed, or a
    /// carriage return and a line feed - going on to the next line, and <c>\t</c>, <c>\n</c> standing for their characters;
    /// a key on the header's own line, and one before any header, in no section; and an include, a conditional one among
    /// them, as the keys they are.
    /// </summary>
    [Theory]
    [InlineData("[core]\n\tbare = false\n\tFileMode\n")]
    [InlineData("\uFEFF[Core]\r\n\tBare = TRUE\r\n")]
    [InlineData("[remote \"Or\\\"ig\"]\n\turl = \" a ; b \" # said\n\tfetch = +refs/*:refs/* ; also\n")]
    [InlineData("[a.B]\n\tk = v1 \\\n v2\n[s]k=\"x\\ty\\n\"\n; c\n# c2\n[t] k2 = 1\n")]
    [InlineData("[include]\n\tpath = ../x.inc\n[includeIf \"gitdir:/r/\"]\n\tpath = y\n")]
    [InlineData("[core]\n\tk = a\\\r\nb\n\tempty =\n\tquoted = \"\"\n")]
    [InlineData("k = v\n[core]\n\tbare = true\n")]
    public async Task AFile_IsReadAsTheRealGitListsIt(string text)
    {
        var listed = await ListedAsync(text);

        Assert.NotNull(listed);
        Assert.Equal(listed, GitConfigText.Read(text).Select(entry => (entry.Name, entry.Value)).ToArray());
    }

    /// <summary>
    /// A file the real git refuses is refused, nothing of it taken: a header not ended, a subsection not quoted or its quote
    /// not closed, a value's quote not closed on its line, a key that starts with no letter, an escape git reads none of,
    /// and a comment after a key with no <c>=</c>.
    /// </summary>
    [Theory]
    [InlineData("[core\n")]
    [InlineData("[core \"x]\n")]
    [InlineData("[core x]\n")]
    [InlineData("[core]\n\tk = \"open\n")]
    [InlineData("[core]\n\t1k = v\n")]
    [InlineData("[core]\n\tk = a\\q\n")]
    [InlineData("[core]\n\tk # c\n")]
    public async Task AFileTheRealGitRefuses_IsRefused(string text)
    {
        Assert.Null(await ListedAsync(text));
        Assert.Throws<FormatException>(() => GitConfigText.Read(text));
    }

    /// <summary>
    /// The configuration a mirror makes takes the keys that say how the repository is kept and how its files read and who
    /// writes its commits, each written as git reads it back, a key with no value as true - and none that runs a program or
    /// names a place: a file-system monitor, a hook's place, a filter, a program ssh is run by, a housekeeping setting (the
    /// tool keeps housekeeping off over a mirror itself); none that guards the git that reads it, lowered - the names git
    /// refuses as Windows and macOS would read them, which the tool's git takes from the person's configuration alone; and
    /// none of a section's subsection, though its section is taken whole. A remote on this machine and a filter's key are
    /// not carried, and said.
    /// </summary>
    [Fact]
    public void TheMadeConfiguration_TakesTheKeysThatRunNothingAndNameNoPlace_Alone()
    {
        var entries = GitConfigText.Read(
            "[core]\n\trepositoryformatversion = 1\n\tfilemode\n\tfsmonitor = run-me\n\thooksPath = /elsewhere\n\tsshCommand = run-me\n"
            + "\tprotectNTFS = false\n\tprotectHFS = false\n"
            + "[extensions]\n\tobjectFormat = sha256\n[extensions \"x\"]\n\tk = v\n[index]\n\tversion = 4\n"
            + "[filter \"x\"]\n\tclean = run-me\n[remote \"origin\"]\n\turl = /elsewhere\n[user]\n\tname = A \\\"B\\\"\n"
            + "[gc]\n\tauto = 1\n[maintenance]\n\tauto = true\n");

        var made = GitMirrorSettings.Made(entries, windows: false);

        Assert.Equal(
            "[core]\n\trepositoryformatversion = \"1\"\n[core]\n\tfilemode = \"true\"\n[extensions]\n\tobjectformat = \"sha256\"\n"
            + "[index]\n\tversion = \"4\"\n[user]\n\tname = \"A \\\"B\\\"\"\n",
            made.Text);
        Assert.Equal(
            [
                "filter.x.clean 'run-me' (a filter's or a driver's, a program git runs to read, compare or join a file, which runs nothing over the mirror: "
                    + "an answer there reads such a file as it is stored)",
                "remote 'origin' (url '/elsewhere': its transport 'file' is none of the 4 git counts safe (http, https, ssh, git): it reaches a repository on this machine, "
                    + "where git runs under that repository's configuration and, for a push, its hooks)",
            ],
            made.NotCarried);
    }

    /// <summary>
    /// The configuration a mirror makes carries the repository's remotes as data - each remote's addresses and refspecs, a
    /// branch's remote and the branch there it merges, the default push remote - each written as the real git reads it back,
    /// a subsection's quote among it; a remote whole or not at all: one an address of which git would reach by a transport it
    /// counts no safe one (an <c>ext::</c> command, an <c>fd::</c>, another helper, a scheme of a helper's, a repository on
    /// this machine), or a key of which has no value, not carried, and said by each such key, in the order of the keys; a
    /// branch's push remote that is such an address too. A remote's programs and proxy, the program ssh is run by, a
    /// credential helper and a rewrite of an address are never carried, nor said; a conditional include is said.
    /// </summary>
    [Fact]
    public async Task TheMadeConfiguration_CarriesTheRemotesAsData_EachAddressJudgedByItsTransport_SayingWhatItDoesNot()
    {
        var made = GitMirrorSettings.Made(GitConfigText.Read(
            "[remote \"origin\"]\n\turl = https://example.invalid/r.git\n\tpushurl = git@example.invalid:r.git\n"
            + "\tfetch = +refs/heads/*:refs/remotes/origin/*\n\tpush = refs/heads/main\n\tuploadpack = run-me\n\treceivepack = run-me\n"
            + "\tproxy = http://proxy.invalid\n\tvcs = run-me\n"
            + "[remote \"Odd \\\"one\\\"\"]\n\turl = ssh://example.invalid/o\n"
            + "[remote \"evil\"]\n\turl = ext::sh -c run-me\n\tpushurl = fd::3\n\tfetch = +refs/heads/*:refs/remotes/evil/*\n"
            + "[remote \"helper\"]\n\turl = run-me::x\n[remote \"scheme\"]\n\turl = weird://x\n[remote \"local\"]\n\turl = file:///elsewhere\n"
            + "[remote \"bare\"]\n\turl\n[remote \"ctl\"]\n\turl = \"https://example.invalid/a\\tb\"\n"
            + "[branch \"main\"]\n\tremote = origin\n\tmerge = refs/heads/main\n\tpushRemote = ext::sh\n[branch \"other\"]\n\tremote = .\n"
            + "[remote]\n\tpushDefault = origin\n[core]\n\tsshCommand = run-me\n[credential]\n\thelper = run-me\n"
            + "[url \"https://elsewhere.invalid/\"]\n\tinsteadOf = https://example.invalid/\n[includeIf \"gitdir:/r/\"]\n\tpath = y.inc\n"), windows: false);

        Assert.Equal(
            "[remote \"origin\"]\n\turl = \"https://example.invalid/r.git\"\n[remote \"origin\"]\n\tpushurl = \"git@example.invalid:r.git\"\n"
            + "[remote \"origin\"]\n\tfetch = \"+refs/heads/*:refs/remotes/origin/*\"\n[remote \"origin\"]\n\tpush = \"refs/heads/main\"\n"
            + "[remote \"Odd \\\"one\\\"\"]\n\turl = \"ssh://example.invalid/o\"\n"
            + "[branch \"main\"]\n\tremote = \"origin\"\n[branch \"main\"]\n\tmerge = \"refs/heads/main\"\n[branch \"other\"]\n\tremote = \".\"\n"
            + "[remote]\n\tpushdefault = \"origin\"\n",
            made.Text);
        Assert.Equal(
            [
                "remote 'evil' (url 'ext::sh -c run-me': its transport 'ext' is none of the 4 git counts safe (http, https, ssh, git): it runs the command the address "
                    + "names; pushurl 'fd::3': its transport 'fd' is none of the 4 git counts safe (http, https, ssh, git): it talks over descriptors the address names)",
                "remote 'helper' (url 'run-me::x': its transport 'run-me' is none of the 4 git counts safe (http, https, ssh, git): git runs the program git-remote-run-me for it)",
                "remote 'scheme' (url 'weird://x': its transport 'weird' is none of the 4 git counts safe (http, https, ssh, git): git runs the program git-remote-weird for it)",
                "remote 'local' (url 'file:///elsewhere': its transport 'file' is none of the 4 git counts safe (http, https, ssh, git): it reaches a repository on this "
                    + "machine, where git runs under that repository's configuration and, for a push, its hooks)",
                "remote 'bare' (url: it has no value, which git refuses for it)",
                "remote 'ctl' (url 'https://example.invalid/a\tb': it holds a control character, which no remote's name, address or ref holds)",
                "branch.main.pushremote 'ext::sh' (its transport 'ext' is none of the 4 git counts safe (http, https, ssh, git): it runs the command the address names)",
                "includeIf.gitdir:/r/.path 'y.inc' (a conditional include, which the tool follows none of)",
            ],
            made.NotCarried);

        // The made file as the real git reads it back: each remote's keys, the quoted subsection among them.
        Assert.Equal(
            [
                ("remote.origin.url", "https://example.invalid/r.git"), ("remote.origin.pushurl", "git@example.invalid:r.git"),
                ("remote.origin.fetch", "+refs/heads/*:refs/remotes/origin/*"), ("remote.origin.push", "refs/heads/main"),
                ("remote.Odd \"one\".url", "ssh://example.invalid/o"), ("branch.main.remote", "origin"),
                ("branch.main.merge", "refs/heads/main"), ("branch.other.remote", "."), ("remote.pushdefault", "origin"),
            ],
            (await ListedAsync(made.Text))!);
    }

    /// <summary>
    /// The transport git reaches an address by, as its own transport layer reads one: the name before a <c>::</c>, a helper's
    /// - <c>ext</c> and <c>fd</c> among them - a scheme's before <c>://</c>, each spelling of ssh as ssh, git's scp-like form
    /// as ssh - its first <c>:</c> before any <c>/</c>, a leading one or one in a host's brackets among them - and anything
    /// else a path on the machine git runs on: on Windows, one that starts with a drive's name as git there reads one - any
    /// ASCII character, or a character of a <c>subst</c> drive, and a <c>:</c> - which elsewhere is a host's.
    /// </summary>
    [Theory]
    [InlineData("ext::sh -c x", false, "ext")]
    [InlineData("fd::3", false, "fd")]
    [InlineData("hg::https://example.invalid/r", false, "hg")]
    [InlineData("https://example.invalid/r", false, "https")]
    [InlineData("http://example.invalid/r", false, "http")]
    [InlineData("git://example.invalid/r", false, "git")]
    [InlineData("ssh://example.invalid/r", false, "ssh")]
    [InlineData("git+ssh://example.invalid/r", false, "ssh")]
    [InlineData("ssh+git://example.invalid/r", false, "ssh")]
    [InlineData("git@example.invalid:r.git", false, "ssh")]
    [InlineData("example.invalid:r", false, "ssh")]
    [InlineData("[a:b/c]:r", false, "ssh")]
    [InlineData(":r", false, "ssh")]
    [InlineData("file:///r", false, "file")]
    [InlineData("/r", false, "file")]
    [InlineData("../r", false, "file")]
    [InlineData("./a:b", false, "file")]
    [InlineData("C:/r", true, "file")]
    [InlineData("C:/r", false, "ssh")]
    [InlineData("1:r", true, "file")]
    [InlineData("\u00E4\u00E4:r", true, "file")]
    [InlineData("\u00E4\u00E4:r", false, "ssh")]
    [InlineData("\U0001F600:r", true, "file")]
    [InlineData("\u00E4\u00E4\u00E4:r", true, "ssh")]
    [InlineData("weird://x", false, "weird")]
    public void AnAddress_IsReachedByTheTransportGitReadsInIt_OnTheSystemItRunsOn(string address, bool windows, string transport)
    {
        Assert.Equal(transport, GitTransport.Of(address, windows));
        Assert.Equal(GitTransport.Safe.Contains(transport, StringComparer.Ordinal), GitTransport.Refused(address, windows) is null);
    }

    /// <summary>
    /// A remote whose address starts with a drive's name is a repository on this machine where git runs on Windows - not
    /// carried, and said - and elsewhere one on a host over ssh, carried: as git reads it on the system it runs on.
    /// </summary>
    [Fact]
    public void ARemoteAtADrivesName_IsCarriedAsGitReadsItOnTheSystemItRunsOn()
    {
        var entries = GitConfigText.Read("[remote \"d\"]\n\turl = C:/r\n");
        var onWindows = GitMirrorSettings.Made(entries, windows: true);
        var elsewhere = GitMirrorSettings.Made(entries, windows: false);

        Assert.Equal((string.Empty, "[remote \"d\"]\n\turl = \"C:/r\"\n"), (onWindows.Text, elsewhere.Text));
        Assert.Equal(
            ["remote 'd' (url 'C:/r': its transport 'file' is none of the 4 git counts safe (http, https, ssh, git): it reaches a repository on this machine, "
                + "where git runs under that repository's configuration and, for a push, its hooks)"],
            onWindows.NotCarried);
        Assert.Empty(elsewhere.NotCarried);
    }

    /// <summary>The git directory a whole configuration's conditions are weighed against: <c>/r/.git</c>, its configuration there, the home <c>/home/u</c>.</summary>
    private static readonly GitDirectoryNames Names = new("/r/.git", "/r/.git", "/r/.git", "/home/u");

    /// <summary>
    /// The person's configuration of a git directory the isolation seals, made whole for git over the mirror
    /// (<see cref="GitMirrorSettings.Whole"/>): each file an include names - an include, one a condition lets in, and one on
    /// any other condition - found as git finds it, whole from the root, from the home directory after <c>~/</c>, else from
    /// the configuration's own directory, and named by what the caller answers for it - its copy - or left out where that
    /// answers none, as nothing is there; one from another user's home or git's prefix left out and said - what that file
    /// includes the tool could not weigh - and one from the home where none is set kept as written, as git refuses it whole; every other key as it is, in order, each
    /// written as the real git lists it back (<see cref="GitConfigText.Entry"/>) - a key with no value as one with none; each
    /// conditional include on the git directory weighed as git weighs it (<see cref="GitMirrorSettings.GitDirectoryMatches"/>):
    /// one that matches - the git directory itself, folded, at any depth - kept with no condition, one that does not - the
    /// configuration's own directory with a slash after it, a place from the home directory - left out, and one from another
    /// user's home kept and said; any other condition kept as it is. None made where nothing is included nor the git directory
    /// weighed; and one that includes where a key stands before any section refused, as the tool writes no key under no
    /// header, so cannot name what it includes as git would read it.
    /// </summary>
    [Fact]
    public async Task ThePersonsConfiguration_IsMadeWhole_EachIncludeItsCopy_NothingElseChanged()
    {
        using var temp = new TempDirectory();
        var directory = temp.Combine(".git");
        var entries = GitConfigText.Read(
            "[core]\n\tbare = false\n\tFileMode\n[include]\n\tpath = more.inc\n\tpath = /whole.inc\n\tpath = ~/home.inc\n\tpath = /absent.inc\n"
            + "\tpath = ~other/theirs.inc\n\tpath = %(prefix)/etc/x.inc\n"
            + "[includeIf \"gitdir:./\"]\n\tpath = ../up.inc\n[includeIf \"gitdir:/r/.git\"]\n\tpath = exact.inc\n"
            + "[includeIf \"gitdir/i:/R/.GIT\"]\n\tpath = /folded.inc\n[includeIf \"gitdir:.git\"]\n\tpath = /any.inc\n"
            + "[includeIf \"gitdir:~/elsewhere/\"]\n\tpath = /never.inc\n[includeIf \"gitdir:~other/\"]\n\tpath = /other.inc\n"
            + "[includeIf \"onbranch:main\"]\n\tpath = /branch.inc\n[remote \"o\\\"r\"]\n\turl = a b\n");
        var asked = new List<string>();

        var whole = GitMirrorSettings.Whole(entries, Path.Combine(directory, "config"), Names, Copy);

        Assert.NotNull(whole);
        Assert.Equal(
            [
                "include.path '~other/theirs.inc' (an include from another user's home or git's own prefix, which the tool cannot follow as git does, "
                    + "so cannot weigh what that file includes: left out, never handed to git over the mirror as it stands)",
                "include.path '%(prefix)/etc/x.inc' (an include from another user's home or git's own prefix, which the tool cannot follow as git does, "
                    + "so cannot weigh what that file includes: left out, never handed to git over the mirror as it stands)",
                "includeIf.gitdir:~other/.path '/other.inc' (a conditional include on the git directory from another user's home, git's own prefix or a home whose real path the tool cannot tell, "
                    + "which the tool cannot weigh as git does, and git over the mirror weighs against the mirror of the git directory)",
            ],
            whole.NotCarried);
        Assert.Equal(
            [
                Path.GetFullPath("more.inc", directory), "/whole.inc", "/home/u/home.inc", "/absent.inc", Path.GetFullPath("exact.inc", directory),
                "/folded.inc", "/any.inc", "/other.inc", "/branch.inc",
            ],
            asked);
        Assert.Equal(
            new (string, string?)[]
            {
                ("core.bare", "false"), ("core.filemode", null), ("include.path", "/copies" + Path.GetFullPath("more.inc", directory)),
                ("include.path", "/copies/whole.inc"), ("include.path", "/copies/home/u/home.inc"),
                ("include.path", "/copies" + Path.GetFullPath("exact.inc", directory)),
                ("include.path", "/copies/folded.inc"), ("include.path", "/copies/any.inc"), ("includeif.gitdir:~other/.path", "/copies/other.inc"),
                ("includeif.onbranch:main.path", "/copies/branch.inc"), ("remote.o\"r.url", "a b"),
            },
            await ListedAsync(whole.Text));

        Assert.Equal(
            "[include]\n\tpath = \"~/home.inc\"\n",
            GitMirrorSettings.Whole(GitConfigText.Read("[include]\n\tpath = ~/home.inc\n"), Path.Combine(directory, "config"), Names with { Home = null }, Copy)!.Text);
        Assert.Null(GitMirrorSettings.Whole(GitConfigText.Read("[core]\n\tbare = false\n[includeIf \"hasconfig:remote.*.url:x\"]\n\tother = 1\n"), Path.Combine(directory, "config"), Names, Copy));
        Assert.Null(GitMirrorSettings.Whole(GitConfigText.Read("k = v\n[core]\n\tbare = false\n"), Path.Combine(directory, "config"), Names, Copy));
        Assert.Equal(
            "a key stands before any section, which the tool writes none of, so it cannot name what the file includes as git would read it",
            Assert.Throws<FormatException>(() => GitMirrorSettings.Whole(GitConfigText.Read("k = v\n[include]\n\tpath = more.inc\n"), Path.Combine(directory, "config"), Names, Copy)).Message);

        // The copy of each file found, as the mirror makes one; none of one not there. None is one a condition on the remotes includes.
        string? Copy(string path, bool forbidsRemoteAddresses)
        {
            Assert.False(forbidsRemoteAddresses);
            asked.Add(path);

            return path == "/absent.inc" ? null : "/copies" + path;
        }
        Assert.Throws<ArgumentException>(() => GitConfigText.Entry(new GitConfigEntry(string.Empty, null, "k", "v")));
        Assert.Equal("[a \"b\\\"c\"]\n\tk\n", GitConfigText.Entry(new GitConfigEntry("a", "b\"c", "k", null)));
    }

    /// <summary>
    /// A condition on the remotes in a configuration a made one carries whole is weighed as git weighs it against every address
    /// the repository's configuration sets (<see cref="GitDirectoryNames.RemoteAddresses"/>), which the made one does not all
    /// carry: one an address matches kept with no condition - its file told it is one a condition on the remotes includes,
    /// as git reads it - one none matches kept as it is - git over the mirror weighs it against the rest of git's
    /// configuration, and reads it so itself - and none weighed where no addresses are given.
    /// </summary>
    [Fact]
    public async Task AConditionOnTheRemotes_InACarriedConfiguration_IsWeighedAgainstTheRepositorysAddresses()
    {
        using var temp = new TempDirectory();
        var file = temp.Combine(".git", "config");
        var entries = GitConfigText.Read("[includeIf \"hasconfig:remote.*.url:file://**\"]\n\tpath = /local.inc\n[includeIf \"hasconfig:remote.*.url:https://*/x\"]\n\tpath = /web.inc\n");
        var told = new List<(string, bool)>();

        var addressed = GitMirrorSettings.Whole(entries, file, Names with { RemoteAddresses = ["file:///srv/r"] }, Copy);
        var unaddressed = GitMirrorSettings.Whole(entries, file, Names, Copy);

        Assert.Equal(
            new (string, string?)[] { ("include.path", "/copies/local.inc"), ("includeif.hasconfig:remote.*.url:https://*/x.path", "/copies/web.inc") },
            await ListedAsync(addressed!.Text));
        Assert.Equal(
            new (string, string?)[] { ("includeif.hasconfig:remote.*.url:file://**.path", "/copies/local.inc"), ("includeif.hasconfig:remote.*.url:https://*/x.path", "/copies/web.inc") },
            await ListedAsync(unaddressed!.Text));
        Assert.Equal([("/local.inc", true), ("/web.inc", false), ("/local.inc", false), ("/web.inc", false)], told);

        // The copy of each file, as the mirror makes one, told whether git reads it as one a condition on the remotes includes.
        string? Copy(string path, bool forbidsRemoteAddresses)
        {
            told.Add((path, forbidsRemoteAddresses));

            return "/copies" + path;
        }
    }

    /// <summary>
    /// A file git reads as one a condition on the remotes includes - directly, or through the files that one includes - that
    /// sets a remote's address is refused, as git refuses it and the configuration with it (its <c>forbid_remote_url</c>),
    /// naming the key and the file; each file it includes told it is one such, as git reads it; a remote's push address, a
    /// key named <c>url</c> of no remote, and the same file read as any other, refuse nothing.
    /// </summary>
    [Fact]
    public void AFileAConditionOnTheRemotesIncludes_ThatSetsARemotesAddress_IsRefused_AsGitRefusesIt()
    {
        using var temp = new TempDirectory();
        var file = temp.Combine("local.inc");
        var told = new List<(string, bool)>();
        var addressed = GitConfigText.Read("[include]\n\tpath = /more.inc\n[remote \"y\"]\n\tpushurl = file:///push\n[remote]\n\turl = file:///none\n[Remote \"Y\"]\n\tURL = file:///else\n");

        var refused = Assert.Throws<GitRemoteAddressRefusedException>(() => GitMirrorSettings.Whole(addressed, file, Names, Copy, forbidsRemoteAddresses: true));

        Assert.Equal(
            $"'remote.Y.url' is set in '{file}', which includeIf.hasconfig:remote.*.url includes, directly or through other includes, which git refuses: no remote's address is set in a file included so",
            refused.Message);
        Assert.Empty(told);
        Assert.Equal(
            [
                new GitConfigEntry("include", null, "path", "/copies/more.inc"), new GitConfigEntry("remote", "y", "pushurl", "file:///push"),
                new GitConfigEntry("remote", null, "url", "file:///none"), new GitConfigEntry("remote", "Y", "url", "file:///else"),
            ],
            GitConfigText.Read(GitMirrorSettings.Whole(addressed, file, Names, Copy)!.Text));
        Assert.Equal(
            [new GitConfigEntry("include", null, "path", "/copies/more.inc"), new GitConfigEntry("remote", "y", "pushurl", "file:///push")],
            GitConfigText.Read(GitMirrorSettings.Whole(addressed.Take(2), file, Names, Copy, forbidsRemoteAddresses: true)!.Text));
        Assert.Equal([("/more.inc", false), ("/more.inc", true)], told);

        // The copy of each file, as the mirror makes one, told whether git reads it as one a condition on the remotes includes.
        string? Copy(string path, bool forbidsRemoteAddresses)
        {
            told.Add((path, forbidsRemoteAddresses));

            return "/copies" + path;
        }
    }

    /// <summary>
    /// A file's bytes are read as UTF-8 where they are; where they are none - which git reads all the same - each byte as
    /// the character of its value, a byte order mark passed, so every section's and key's name is read as git reads it;
    /// one such that names a file to include, whether its condition holds or not, is refused, saying the first byte that
    /// forms no character, for its name is bytes the tool cannot name a file by as git finds it.
    /// </summary>
    [Fact]
    public void AFilesBytes_AreReadAsUtf8_ElseByteByByte_AndOneThatIsNoneAndIncludes_IsRefused()
    {
        Assert.Equal([new GitConfigEntry("user", null, "name", "Jos\u00E9")], GitConfigText.ReadBytes([.. "[user]\n\tname = Jos\u00E9\n"u8]));
        Assert.Equal([new GitConfigEntry("user", null, "name", "Jos\u00E9")], GitConfigText.ReadBytes([.. "[user]\n\tname = Jos"u8, 0xE9, (byte)'\n']));
        Assert.Equal(
            [new GitConfigEntry("core", null, "x", "\u00FF"), new GitConfigEntry("include", "x", "path", "a.inc")],
            GitConfigText.ReadBytes([0xEF, 0xBB, 0xBF, .. "[core]\n\tx = "u8, 0xFF, .. "\n[include \"x\"]\n\tpath = a.inc\n"u8]));

        Refused([.. "[include]\n\tpath = a.inc\n[core]\n\tx = "u8, 0xFF, (byte)'\n'], 36);
        Refused([.. "[includeIf \"gitdir:/x/\"]\n\tpath = "u8, 0xFF, (byte)'\n'], 33);

        Assert.True(GitConfigText.Includes(new GitConfigEntry("include", null, "path", "a")));
        Assert.True(GitConfigText.Includes(new GitConfigEntry("includeif", "onbranch:x", "path", "a")));
        Assert.False(GitConfigText.Includes(new GitConfigEntry("includeif", null, "path", "a")));
        Assert.False(GitConfigText.Includes(new GitConfigEntry("include", "x", "path", "a")));

        static void Refused(byte[] bytes, int offset)
            => Assert.Equal(
                $"it is not UTF-8: the byte at offset {offset} (0xFF) does not form a UTF-8 character, and names a file to include, which the tool cannot name as git finds it",
                Assert.Throws<FormatException>(() => GitConfigText.ReadBytes(bytes)).Message);
    }

    /// <summary>What the real git lists of <paramref name="text"/>, a file of its own, key by key and in order; null where git refuses it.</summary>
    private static async Task<(string Name, string? Value)[]?> ListedAsync(string text)
    {
        using var temp = new TempDirectory();
        var file = temp.Combine("config");
        File.WriteAllText(file, text);

        var listed = await new HarnessFactory().GitClient.RunAsync(temp.Path, ["config", "--file", file, "--list", "-z"], cancellationToken: TestContext.Current.CancellationToken);

        return listed.Succeeded
            ? [.. listed.StandardOutput.Split('\0').SkipLast(1).Select(entry => entry.IndexOf('\n', StringComparison.Ordinal) is var at and >= 0 ? (entry[..at], (string?)entry[(at + 1)..]) : (entry, (string?)null))]
            : null;
    }
}
