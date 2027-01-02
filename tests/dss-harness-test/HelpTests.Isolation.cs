using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Help;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// The agent-clients topic says the agents' policy whole: one policy on every client, default allow except the
    /// places no agent reaches and the restrictions, the slots
    /// and the Claude Code directories refused, a path read as Windows reaches it, policy-not-sandbox - what a call
    /// names, never what a program reads by itself - and the fail-closed rule.
    /// </summary>
    [Fact]
    public async Task AgentClientsTopic_SaysTheAgentsPolicy()
    {
        var prose = Prose.Words(HelpText.Of("agent-clients").StandardOutput);

        Assert.Contains(
            "What an agent may do is one policy, the same on every client: everything is allowed except the places no agent reaches and the "
                + "restrictions - which only ever refuse, from every source at once, and never remove one another's.",
            prose,
            StringComparison.Ordinal);
        Assert.DoesNotContain("root action", prose, StringComparison.Ordinal);
        Assert.Contains(
            "A restriction is one string, Write(.github/**), Read(secrets/**) or Web(pastebin.com): Write and Read path "
                + "patterns as gitignore reads them, matched against the path as it stands under each of the agent's roots; Web "
                + "one domain, the domain and every name under it, or Web(*) the web whole. No rule is of commands: no agent runs a command line, and none "
                + "narrows which program its run capability runs.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains("Declared under agentPolicy.restrictions in config.json", prose, StringComparison.Ordinal);
        Assert.Contains("agentPolicy.webDomains is the allow list beside them", prose, StringComparison.Ordinal);
        Assert.Contains(
            "Refused always, not configurable: writes in a submodule its work names no path of, which no fold takes a change of, writes outside an agent's "
                + "writable roots, and every read and write of a credential slot or a "
                + "Claude Code directory of the run's, or of a place the user keeps credentials in (the isolation's list, below), and every search "
                + "over one.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "A path is decided as asked and as resolved, a refusal holding it by both names macOS gives what is on its data volume as well; ",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "a refusal's places, and the names its patterns match, compare on every system by a key no file system's matching is finer than - "
                + "either normalization, case folded in full, each unit upper-cased - a rule whose pattern that key cannot match soundly (text "
                + "beside a wildcard that begins or ends with a mark of a canonical class other than 0 once decomposed (an accented letter's), an iota or half of a surrogate pair) refused where it is read; and a "
                + "writable root lets a path through as each directory that looks up "
                + "a name of the root, and the root itself, compares names - its own name by the one above it - exactly where one cannot say. "
                + "A path's names are parted as its system parts them - on Windows by either slash, elsewhere by / alone, a backslash there a "
                + @"character of a name (a\b in the root lies under no directory a) - by a rule's patterns, the step's writes and each "
                + "place it is read beneath alike; a pattern itself is read with either slash on every system. On "
                + "Windows each segment of "
                + "a path is read as the name Windows reaches by it "
                + "before any refusal compares it, in every path a file tool is given - a read's, a write's, a move's and a removal's alike: its "
                + "trailing dots and spaces dropped (.git., k. .), an NTFS stream's or attribute's suffix dropped (.git::$INDEX_ALLOCATION, k::$DATA), "
                + "and a short name (GIT~1, harnes~1, in any case) read as its long name where the path is there - the system's own answer, whatever "
                + "short names the volume gives - and, where it is not, as each guarded name it could shorten as well, for the place may be made "
                + "after the path is read, and the short name then reach it.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            @"On Windows a device prefix (\\?\, \\.\, \??\) is dropped from a path and from what the runtime makes of it - one naming no "
                + "drive and no share, a volume by its id or a pipe, is a place it cannot tell, and denied - and a shell's "
                + @"spelling of a drive (/c/x, /cygdrive/c/x, /mnt/c/x) is read both as the drive (C:\x) and as the directory it names on the "
                + "current drive, an action allowed only where both are.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains("No agent starts while this tool itself runs elevated: its step is recorded never started, saying so, before any client is taken.", prose, StringComparison.Ordinal);
        Assert.Contains(
            "Git's own files - a .git, file or directory, at any depth beneath a root and by any spelling a file system takes for it, a nested "
                + "repository's and a "
                + $"submodule's too ({AgentPolicy.GitsOwnRule}), beneath each tree the agent touches, the main checkout a worktree was made from "
                + "among them - are not written by any tool of an agent's, whatever worktreeRules and protectedPaths say: a git of the tool's "
                + "reads their configuration and runs their hooks with the user's rights. The worktree rules (agentPolicy.worktreeRules, true "
                + "where nothing is said) keep an agent from editing its own policy or what the next launch loads: the rules refuse writing ",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "The protected paths (agentPolicy.protectedPaths, true where nothing is said) are the writes Claude Code guards, refused on "
                + "every client so a role is not stopped on one where it passes on another, and this tool's own besides, the same for every "
                + "version of Claude Code it takes. Those Claude Code guards - what its own list names, and what it was seen "
                + "to guard besides - each a name in any letter case, at any depth, with everything "
                + $"beneath it: {string.Join(", ", AgentPolicy.ClaudeCodeGuardedPaths.Select(path => $"Write({path})"))} - a .claude refused "
                + "whole, the worktrees Claude Code lets through beneath it too. This tool's own, a person's ssh keys, a shell's start and the "
                + $"package managers' files: {string.Join(", ", AgentPolicy.OwnProtectedPaths.Select(path => $"Write({path})"))}. Turning them "
                + "off takes this tool's refusal away; Claude Code's own guard stays Claude Code's. A step's writes is the one source that "
                + "narrows: where a step has them, a write under its worktree that matches none of their patterns is denied",
            prose,
            StringComparison.Ordinal);
        Assert.Contains("the reporter's reads are narrowed to the run's directory alone", prose, StringComparison.Ordinal);
        Assert.Contains(
            @"an ask rule for every tool the launch has, and the restriction rules as deny rules, absolute once for each root in the POSIX "
                + @"form Claude Code matches (//c/x for C:\x), each name the name it is in Claude Code's gitignore patterns - a \, *, ?, "
                + "[, ], ! or # and the white space a name ends with written after a backslash, and a line break, which no such pattern holds, "
                + "as ? (any one character), a broader deny on the safe side - and a rule's pattern meaning there what it means to the engine "
                + "(*.env as **/*.env, build/ as **/build/**), a Write rule as the Edit rule Claude Code holds its file tools' writes to",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "This is policy, not a sandbox: it decides what a call names - a file tool's path, a search's place, a page's address - never what a "
                + "program reads by itself: the builds, tests and runners the leg tools run are the repository's own code, which opens files as the "
                + "user it runs as, held beneath this by the operating system's isolation alone (below); what no file tool reads or writes is the "
                + "slot itself, in any root.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains("Where this tool cannot decide a call it denies it, never allows", prose, StringComparison.Ordinal);

        // Beneath the policy, the operating system's isolation: the mechanism, the read-only machine and what is written,
        // what it hides and seals, the anchors and their cost, Claude Code inside or out, the probe, the mode and its codes,
        // the records, where it ends, and the verbs refused for it - named from the one lists the code holds.
        Assert.Contains(
            "On Linux, WSL 2's included, the mechanism is the system's bubblewrap 0.8.0 or newer - the first bwrap in an absolute "
                + "directory of the PATH outside the tree, none where the user could write it or a directory above it, for the tool "
                + "runs it outside - on macOS the system's own sandbox, /usr/bin/sandbox-exec, and on Windows Microsoft's MXC process "
                + "container, made through MXC's own library; each is what the contained step becomes in the child's place - on "
                + "Windows this tool again (isolate-exec), inside the step's job, which starts the program inside a container of its "
                + "own and hands back its streams and its exit code - so no child runs outside it for an instant. Inside it the "
                + "machine is read-only.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Beneath the policy, the operating system isolates what runs the agents' work - a leg's build, tests and runs, a program an agent runs, a "
                + "commit's and a push's hooks, each said below - and a claude-code launch's own process, but on Windows, so the repository's code, "
                + "whatever an agent wrote into it, still reads no credential slot, and writes none of git's code-running files, none "
                + "of its pointers to another repository and none of the tool's state; what it leaves that git outside would go on "
                + "with as it lies - an operation's state, a replacement - fails what ran once it has, and the rest it writes is the "
                + "work itself, whose limits are said below. No agent runs a command line.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Written are the agent's writable roots - its worktree, its work directory - and what git writes of a tree it "
                + "writes: its own git directory alone. A main checkout's .git is written whole, and an agent's worktree a "
                + "repository of its own, for git makes its lock files directly in it, but a main checkout's commondir - made "
                + "naming the directory itself, which git takes as no pointer, where a file made would lead every git to "
                + "another repository's own files, and never made in a repository that keeps its refs in a reftable, where "
                + "any file there breaks every commit git makes on a branch - and its worktrees/; a linked worktree's own git directory is its "
                + "directory under the common directory's worktrees/, and the common directory itself - its objects/, its "
                + "refs/ and reftable/ wherever the repository keeps them, its logs/ and Git LFS's lfs/ where there is one - "
                + "is read-only to the work: git add, commit, fetch, rm and status write the objects, the index and the refs "
                + "in a main checkout and in an agent's repository, while in a linked worktree - a leg pinned to a "
                + "plain worktree - git add and git fetch fail there, said at each launch over one "
                + "and on each leg's line over one; "
                + "and in a main checkout what writes another worktree's git directory: git worktree add, move, remove and "
                + "prune, git gc where there are linked worktrees. The refs written are those of a repository whose git "
                + "directory the work writes whole - the main checkout's over a side-task, a leg in place and a run's commit "
                + "and push hooks, an agent's own in its repository - every branch, "
                + "tag, stash and remote-tracking ref, and their reflogs - which the work run there can move; "
                + "a run's push sends the newest commit its records hold, never what the branch names later. Written too are a "
                + "temporary directory of the execution's own - under the isolation's own, taken away when it ends, named by "
                + "TMPDIR - on Linux the system's /tmp inside, so nothing another process "
                + "keeps there is reached, on Windows MXC's own; and the declared tool caches,",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "each pointed by its variable into the cache directory of the child's write scope - the places it writes and the "
                + $"Unix sockets outside it reaches - under the isolation's own ({UserState.IsolationDirectoryName}/caches under the "
                + $"directory {UserState.Variable} names, where it names one, else under XDG_CACHE_HOME, else ~/.cache - "
                + "~/Library/Caches on macOS - and ~/.dssharness-isolation/caches on Windows, whose container writes nothing below AppData - what an older version kept there goes as its places do; each scope's directory beside a "
                + ".scope file naming its places), so a package one child plants is run only by a child that writes everything it "
                + "writes - the next launch of the agent, the next run of the leg - never by one that writes another tree or the "
                + "main checkout, a commit's or a push's hooks among them, or reaches the user's SSH agent, and a scope's caches are "
                + "taken away once none of its places is left:",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            string.Join(", ", DssHarness.Core.Agents.Isolation.IsolationCaches.Declared.Select(cache => $"{cache.Variable} ({cache.Tool})"))
                + ". The user's own caches stay read-only, for a cache is code a later build runs as it lies; Cargo, Gradle and pub "
                + "keep theirs in a home the variable moves whole, so what the user keeps there - a registry, a property, a tool "
                + "pub activated - is not read inside,",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Moving XDG_CACHE_HOME moves what the user installed under it too: on Linux Playwright's browsers are read where they "
                + $"are ({DssHarness.Core.Agents.Isolation.IsolationCaches.PlaywrightBrowsersVariable} at the user's ms-playwright, "
                + "where it is there and the variable names none already), so a browser installed inside fails; everything else there "
                + "- Hugging Face's models, pre-commit's environments - is fetched again into the scope's own.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "A claude-code launch's own process runs every git it starts with a bare repository used only where it is named "
                + "(safe.bareRepository=explicit, through GIT_CONFIG_COUNT, counted after the user's own pairs, which it keeps, so "
                + "it stands over theirs; git reads GIT_CONFIG_PARAMETERS - a git -c above the launch, inherited - after it, so a "
                + "setting there stands over this one; a count git would refuse leaves the launch with no isolation) - a cheap default, not a guard, as a process that "
                + "runs git chooses where it reads the setting through its own environment. Hidden - an",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Hidden - an empty place under bubblewrap, refused by macOS's sandbox, denied by MXC's container - are every credential "
                + "slot of the main checkout and every Claude Code directory - ~/.claude, the tool's own and the one the slot names for "
                + "the claude-code client's logins, read with the places the user keeps credentials in once for a launch, the tool's "
                + "executions, a pull out of a host reaching this machine's files and a host serving its copy alike, each read as a "
                + "place the user keeps credentials in is, below "
                + "(CLAUDE_CONFIG_DIR=C:\\x\\claude.. refusing every one of them, naming it, C:\\x\\claude. C:\\x\\claude), and one "
                + "that is no whole path refused too - with them this tool's own sign-ins outside that checkout: the credential slots that hold anything "
                + "in the person's other checkouts - each folder with a .harness-config, whether or not a command of this tool ever ran in it, "
                + "looked for at each start in every folder above the main checkout, in the home and on Windows in each drive's root, down to two folders below each, and wherever the "
                + "machine's record of repositories names one, the system's folder for temporary files not looked through; the Claude Code directories the person's checkouts sign in from are hidden too, each recorded for the account by the launches for its own checkout; a checkout kept elsewhere is yours to name in "
                + "agentPolicy.hiddenPlaces, though macOS's sandbox keeps every such slot outside the places the work writes from being read by how its path ends, and an agent's file tools do so on every "
                + "system - and the folder hosts of this tool's directory for its user, both where DSSHARNESS_USER_STATE "
                + "puts it and where it is without - with ~/.claude.json "
                + "beside each, each tree's place for its "
                + $"mirror, {DssHarness.Core.Git.GitMirrors.PlaceName} in its git directory, made first where it is not there - which "
                + "holds the mirror of the tree, of its git directories and of every repository of its own below it - and the "
                + $"directory {DssHarness.Core.Git.GitWorkRecords.LocksName} in the account's isolation directory, below the account's home as the "
                + "system keeps it, that holds the lock every git of the tool's over a mirror holds, whatever tree the launch works "
                + "over and whichever process launched it, which a process that could open it could hold for ever - and on Windows "
                + "a claude-code launch's own read, below. Hidden too, from every execution of the agents' work and a claude-code "
                + "launch's own process alike where one holds it,",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "what Windows' Credential Manager keeps. Written by nobody, inside what is written, are "
                + "git's code-running files and its pointers to its own "
                + "directories and to other content: the hooks git runs and the common directory's hooks/ beside them, which git runs "
                + "again once core.hooksPath is gone; the common directory's config, config.worktree and info/; its refs/replace/ and "
                + "objects/info/, whose replacements and alternates would put other content in place of what every checkout reads; "
                + "its own commondir - made, where a main checkout's .git holds none, naming that directory itself "
                + $"({DssHarness.Core.Agents.Isolation.AgentIsolation.ItsOwnDirectory}), which git takes as no pointer, and in a "
                + "repository that keeps its refs in a reftable, where any commondir file in a git directory the work writes "
                + "breaks every commit git makes on a branch, never made and held absent instead - macOS's sandbox and MXC's "
                + "container denying its creation with nothing at the path, and bubblewrap, whose every rule is a mount that "
                + "holds no path that is not there, leaving the ground with no isolation - and its "
                + "worktrees/; each linked worktree's config.worktree, commondir and gitdir; every linked worktree's .git file, the "
                + "agent's own and every other git lists; and every git directory's modules/ whole - the common one's and each linked "
                + "worktree's - which holds the submodules' own git directories, so inside, a git in a submodule reads there and writes nothing. Each place git "
                + "answers or lists for them is read as git spells it, never trimmed, made whole as every program joining a name to "
                + "it reads it; one no reader can tell - no whole path, or one Windows reads as another wherever it is read whole, "
                + "as core.hooksPath naming a directory whose last name ends in a space, to which git joins each hook's name while "
                + "every reader handed it whole reads it without the space - keeps the launch from any isolation, naming the "
                + "setting that moves it (the gitdir its .git file names, or GIT_DIR; the commondir its git directory holds, or "
                + "GIT_COMMON_DIR; core.hooksPath; core.worktree, or GIT_WORK_TREE), git worktree move for a worktree. Written by "
                + "nobody too are every "
                + "configuration file git says it reads there (git "
                + "config --show-origin), each read the same way, every file one includes whether its condition holds now or not - an onbranch: a later "
                + "checkout makes true among them -",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Hidden too, from every execution of the agents' work and a claude-code launch's own process alike where one holds it, are the places the user keeps "
                + "credentials in: ssh's keys (~/.ssh but its known_hosts and config), AWS's credentials and sign-in caches (~/.aws, "
                + "$AWS_SHARED_CREDENTIALS_FILE, $AWS_CONFIG_FILE), Azure's sign-in tokens (~/.azure, $AZURE_CONFIG_DIR), gh's login "
                + "($XDG_CONFIG_HOME/gh, $GH_CONFIG_DIR, %APPDATA%/GitHub CLI on Windows), Kubernetes' cluster credentials (~/.kube, "
                + "$KUBECONFIG, each it lists), Docker's registry logins (~/.docker/config.json, $DOCKER_CONFIG/config.json), the logins "
                + "curl and git read (~/.netrc, ~/_netrc on Windows), git's credential store (~/.git-credentials, "
                + "$XDG_CONFIG_HOME/git/credentials), GnuPG's private keys (~/.gnupg/private-keys-v1.d, ~/.gnupg/secring.gpg, "
                + "$GNUPGHOME/private-keys-v1.d, $GNUPGHOME/secring.gpg, <HomeDir>/private-keys-v1.d on Windows, <HomeDir>/secring.gpg "
                + "on Windows, %APPDATA%/gnupg/private-keys-v1.d on Windows, "
                + "%APPDATA%/gnupg/secring.gpg on Windows), Google Cloud's credentials (~/.config/gcloud, $CLOUDSDK_CONFIG, "
                + "%APPDATA%/gcloud on Windows), npm's tokens (~/.npmrc, $NPM_CONFIG_USERCONFIG, $npm_config_userconfig), PyPI's upload "
                + "tokens (~/.pypirc), Cargo's registry tokens (~/.cargo/credentials.toml, ~/.cargo/credentials, "
                + "$CARGO_HOME/credentials.toml, $CARGO_HOME/credentials), Maven's master password (~/.m2/settings-security.xml), "
                + "Gradle's properties with their publishing and signing credentials (~/.gradle/gradle.properties, "
                + "$GRADLE_USER_HOME/gradle.properties) - $NAME where this tool's own environment names one (on Windows a value by a "
                + "device's prefix the place on a drive or a share it names), $XDG_CONFIG_HOME ~/.config too, whatever it names, for a login of before it is there still (git "
                + "and gh read the place it names, a relative one from wherever each starts), %APPDATA% ~/AppData/Roaming too, whatever it "
                + "names, for a login of before it is there still (gh reads the place it names, a relative one from wherever it starts, as Google Cloud's CLI may, and "
                + "GnuPG may take the folder the system keeps for it whatever it names, so that folder is hidden too). On every "
                + "system a value that is no whole path, which each program reading it reads from wherever it starts - git and gh "
                + "a relative $XDG_CONFIG_HOME so, gh a relative %APPDATA% too, and gh and Google Cloud's CLI one that is a drive's "
                + "letter and colon alone (C:) from the directory current on that drive, adding no separator after the colon, "
                + "whatever the XDG Base Directory Specification says "
                + "- and on Windows one on a device that is no drive and no share, or one Windows reads as another place wherever "
                + "it is read whole - a last name ending in a dot or a space, a directory's read as every program reading it reads "
                + "it, before the separator that program adds (C:\\x\\gh.. one, C:\\x\\gh. C:\\x\\gh), or a name after \\\\?\\ that "
                + "Windows reads otherwise without it - refuses every launch, execution, pull and serving host that would hide it, "
                + "naming the variable and what to do as fits it and this system: set it before this tool starts, or unset it - "
                + "each entry of a list set, or removed - to a whole path, on Windows on a drive or a share whose names Windows "
                + "keeps as they are spelt. <HomeDir> the registry value HomeDir in "
                + "HKEY_CURRENT_USER\\Software\\GNU\\GnuPG, else in HKEY_LOCAL_MACHINE\\Software\\GNU\\GnuPG and "
                + "HKEY_LOCAL_MACHINE\\Software\\WOW6432Node\\GNU\\GnuPG, an empty one naming none (GnuPG reads it where GNUPGHOME "
                + "names none, before the folder the system keeps for APPDATA): read as a variable's value is - refused, naming it "
                + "and what to do, where it is no string, expandable string or 32-bit number or cannot be read - never taken for "
                + "none, the machine's read after one the user's hive holds that cannot be read. On Windows GnuPG reads $GNUPGHOME and "
                + "<HomeDir> through the system's ANSI code page, fixes their bytes up as its homedir.c does - C:x read as C:\\x, so "
                + "not refused, trailing separators dropped, and every run of backslashes folded into one unless the value begins "
                + "as a share (two backslashes, no third), which is left as it is - and opens the place they name as UTF-8: that "
                + "place is hidden beside the one spelt where that one is whole, and one the code page cannot hold - a best fit or its default standing in for a "
                + "character - refused, naming it and what to do in characters that code page holds. A value beginning ~/ is read in the home "
                + "only for a variable whose every reader reads it so - $GNUPGHOME in the home, refused on Windows (GnuPG reads it "
                + "in the home - HOME, else the account's - but on Windows only where HOME names one) - any other variable's "
                + "refused as no whole path. ssh's known_hosts and "
                + "config are read again, for ssh reads them itself to reach a host - but under MXC's container, which grants nothing "
                + "beneath a denial, where ssh's directory is hidden whole. agentPolicy.hiddenPlaces adds more and takes none away: "
                + "each a whole path or one under ~/, a directory where it ends with a separator, else a file, one Windows reads as "
                + "another place refused as the configuration loads (~/.../, the home to every reader handed it whole), one without the "
                + "separator judged as a directory too, for its text cannot tell which it names (C:\\secrets\\vault.. refused, "
                + "C:\\secrets\\token. C:\\secrets\\token): config.json is "
                + "one file read on every system, so an entry any system it may run on reads as another place is refused, /srv/x / "
                + "among them. The policy refuses a "
                + "file tool's read and write in one, ssh's own files among them, and a search over one, as it refuses a slot. Left "
                + "out, for builds read them: ~/.nuget/NuGet/NuGet.Config and "
                + "%APPDATA%/NuGet/NuGet.Config, for every restore reads its package sources there and refuses one it cannot read; "
                + "~/.m2/settings.xml, for every Maven build reads its mirrors and repositories there and refuses one it cannot read - "
                + "a password either holds is better given as a value. A build that reads a hidden place fails inside - a private "
                + "registry's token in ~/.npmrc, a cloud's key in ~/.aws, a git dependency fetched over ssh with the user's own key - "
                + "so hand it the secret as a value instead: the runner's environment carries it, read by this tool. A place that is "
                + "not there is made, empty, only where a command could make it, inside a place written: the home is read alone by "
                + "every isolated child, so nothing is made there and the user's home is left as it is. One that holds a tree, or a "
                + "place written, leaves the launch or the execution with no isolation, saying which. In a WSL distribution the places of the same list, with what agentPolicy.hiddenPlaces adds, are read in "
                + "the Windows machine's user's profile too - an entry under ~/ below that profile, a whole Windows path as "
                + "it stands - and they and its .claude are kept from the agents' work under "
                + "either mode and from a file tool too, wherever a mount reaches that profile - the one that machine names, asked "
                + "through WSL's interop, else every one under Users this user may list; each is hidden by every mount that opens it, a letter subst put over it among them, and one that cannot "
                + "be, for its mount holds what the work writes or is inside it, is hidden at its own spelling alone: the work is "
                + "isolated so and says which it can read, by another spelling of a name on its way, as it starts and in its records (readable). A directory on the way to "
                + "one that holds more names than bubblewrap's command line takes, some 3000, is read as it stands: a place in it is "
                + "hidden at its own spelling, and it is said that another spelling of a name on its way reads it. One of hundreds of "
                + "names is laid name by name, which makes each start slower: the line says how many it holds and for which place, and "
                + "a start is quick with no hidden place in it, or fewer names. A drive of some 200 names on the way to its hidden places adds about a second to each leg: the price of a place that opens by no spelling of its name. The Windows user's "
                + "AppData\\Local\\Temp, and C:\\Windows\\Temp, is empty to the agents' work where a hidden place is in it, unless a "
                + "directory of PATH or a root the work reads is there too, and that is said. Where a mount does "
                + "not say what it mounts (virtiofs), it says that it may; and with no other mount no place is known, so none "
                + "is named and a file tool is kept from none. Not covered: a place one of that user's own variables, or "
                + "GnuPG's in the registry, moves; a hidden place that is made, or that a link at it or on its way leads elsewhere, while the "
                + "work runs, to a command that runs as it does. The next has it hidden where it is by then, that Windows user's among them, and "
                + "links that lead round are said and stop nothing; on a Windows drive at its own "
                + "spelling alone where no mount was made anew without it, which is said, and under required no further command starts with "
                + "one of this user's own read so. A drive mounted while the work runs is met by the next command as well. One that leads by then to "
                + "what holds the work's tree has no rule, for that would hide the tree: it is said, and under required no further command starts. "
                + "An agent's file tools refuse each where it leads as the call begins. The names a drive's mount is made anew with stay those of the "
                + "work's start, and open nothing: what came since is not there inside. Hidden with them are that user's sign-ins of this tool and the credential slots of their own checkouts that hold anything, looked for two folders down from the profile and each drive mounted whole, and wherever this tool's record there names one; one kept elsewhere is yours to name. Not covered either: what Windows' Credential Manager keeps.",
            prose,
            StringComparison.Ordinal);
        Assert.All(DssHarness.Core.Agents.Isolation.UserCredentials.Declared, place => Assert.Contains(place.Spelled, prose, StringComparison.Ordinal));
        Assert.All(DssHarness.Core.Agents.Isolation.UserCredentials.LeftOut, place => Assert.Contains(place.Spelled, prose, StringComparison.Ordinal));
        Assert.Contains(
            "No directory above a guarded place whose own directory is written, and no writable root itself, is renamed or removed - "
                + "a place moved away would take its rule with it and leave its name free to be made again, and a root put back as a "
                + "link would lead the next launch's rules elsewhere. A place the work writes inside an agent's tree - a step's scratch, a leg's copy - "
                + "is written where it is spelt: a link there, or on the way to it, refuses the work under either mode below, naming the link. "
                + "Nothing that stands in a tree takes the isolation away, for the work may have made it to be let out: where the cause is a link, a commondir "
                + "or an include in a place the agent writes, or a git directory git does not read, the work is refused under either mode, naming it and what to do. "
                + "preferred lets it run without for what is the machine's own alone: no mechanism that proves itself, a setting of the user's, a file system that "
                + "finds a name in any case, or a repository that keeps its refs in a reftable where the mechanism holds no path that is not there. "
                + "A launch or an execution has no isolation - which a launch says "
                + "as it starts and the mode below turns into an execution's refusal or notice - where its places cannot be held: "
                + "git cannot say where a tree keeps its files (git 2.31 or "
                + "newer answers) or list its repository's replacements, a main checkout's .git holds a "
                + $"{DssHarness.Core.Agents.Isolation.AgentIsolation.CommonDirectoryFile} leading anywhere but to itself - to another "
                + "repository's own files, read as git reads it and made whole by the one reading, so on Windows one naming that "
                + "directory with a space at its end leads elsewhere - or holds one at all, or none and the mechanism holds no path "
                + "that is not there, in a "
                + "repository that keeps its refs in a reftable, where any commondir file in a git directory the work writes breaks "
                + "every commit git makes on a branch, a file git's configuration includes is not there inside a place the agent "
                + "writes, where a "
                + "command could make it (an empty file includes nothing), a link stands where the agent writes on the way to a "
                + "guarded place, or, under bubblewrap, a guarded place stands on a file system that finds a name in any case - a "
                + "Windows drive under /mnt - where a mount holds one spelling alone. A place a link leads there - ~/.aws or "
                + "~/.azure, which Docker Desktop makes links to the Windows user's - is held under required all the same in WSL: the "
                + "agents' work reads that drive without it, under no name of it, and the leg or the launch says so as it starts; "
                + "everything else there that this user may read is read as before, and nothing there is written, so a tree, "
                + "a place the work writes or a claude-code launch's own directory on that drive is still refused, as is a "
                + "mount of it inside what the work writes that opens the place; a mount that opens nothing hidden stays as "
                + "it is, and one the Windows machine does not tell - a share, a letter it says nothing of - is said, what stands there at the end of a hidden "
                + "place's path hidden all the same. Under preferred such a home's work runs with no "
                + "isolation, as it says. Once a launch or one of the tool's executions has "
                + "run under a mechanism, however it ended, the tool looks at what no rule could hold before anything of its own goes "
                + "on over the trees: the state of an operation under way - "
                + $"{string.Join(", ", DssHarness.Core.Agents.Isolation.AgentIsolation.OperationState.Select(name => name + "/"))} - "
                + "made or changed in a tree's own git directory it wrote, which git's next continue outside, the user's or an "
                + "editor's, goes on with as it lies, running each exec line its todo holds; or a replacement made or moved in a "
                + "repository whose refs it wrote, as git lists them whatever keeps them - loose, packed-refs or a reftable - which "
                + "every git started outside would read in an object's place. Either fails the step, the leg, the commit or the push, "
                + "naming it and the remedy - remove the state, never continue or abort it, for an abort puts the branch where the "
                + "state says - as does a git that cannot list the replacements, which is waited for to its end however many refs it lists. Every git "
                + "of this tool's own runs with no file-system monitor, no bare repository it was not named "
                + "(safe.bareRepository=explicit), so a directory with no .git whose files make one is no repository to it, "
                + $"no object replaced ({DssHarness.Core.Git.GitOwnSettings.NoReplaceVariable}=1) and, in a tree an isolated agent or execution works "
                + "over - a worktree or the main checkout - with the git directories git named before it ran (GIT_DIR, "
                + "GIT_COMMON_DIR), whatever the tree's own files say later; otherwise it reads the repository's configuration as git "
                + "does, its filters among it, which is why every configuration file is written by nobody. The user's own git, an "
                + "editor and a prompt read the repository as it stands: the refs and objects the work wrote, an operation's state it "
                + "left until a person removes it, and a repository it made inside its tree, whose own configuration - an fsmonitor, a "
                + "filter - git started in that directory reads and runs, as it does any repository's.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "any repository's. On Windows, where no open of the tool's waits on what is no regular file, a git of the tool's "
                + "meets such a tree as it stands - no verb classed or refused by what it opens, but a git that runs hooks, judged "
                + "as below, and below the tree's root given the repository it was judged to be in, never left to find one itself - "
                + "but where it would read what the work wrote or write through what it made: in a repository of its "
                + "own, whose configuration is the work's, it runs over a mirror of its git directories, made and classed as "
                + "below, the tree itself its work tree but for a command that writes the tree, which runs over the mirror's work "
                + "tree too, what it wrote carried back through held directories; in a tree whose git directories the isolation "
                + "seals and whose work tree the work writes - a person's linked worktree, a submodule's in "
                + "it - a command that writes the tree or what its command line names, or reads a file of the tree its command line "
                + "names, runs over its mirror the same way, the person's configuration kept whole, one of a verb the tool has not "
                + "classed refused, and a question reads the tree itself with the sealed git directories as they stand; a question in a tree where a .git names a place on another machine runs over the mirror's work tree, which leaves that .git out, so git looks at nothing there; at a .git "
                + "the tool neither made nor pinned it is refused; and an init "
                + "runs in the mirror, made anew for it, and is carried into the tree, refused where a repository stands where it "
                + "would make one. On Linux and macOS no git of the tool's opens a name of "
                + "such a tree or of its git "
                + "directories, which the work could have written: each runs over a mirror made in the tree's git directory, which "
                + "the isolation seals - the tree's files and its git directories' as hard links of their regular files, each linked "
                + "first beside the mirror and told regular there before it is renamed in, the tree's links as links that lead no "
                + "further than the mirror, no pipe, socket or device "
                + "and no link in a git directory - synced before every git, so a pipe the work put where git reads, at a HEAD, a "
                + "ref, the packed refs or the index among them, holds nothing; a file git may write in place there - a reflog, "
                + "FETCH_HEAD, ORIG_HEAD, every one but the objects, the large-file store's and those git writes only through its "
                + "lock and a rename - is held as a copy, never the git directory's own, made again only once either side moved, "
                + "and what git writes in it is carried back by git's lock protocol as every other write is, weighed against how "
                + "the file stood and what it held when copied, no reflog carried where its own ref was not. A question - a "
                + "status, a listing, a diff, a log - "
                + "is asked with a copy of the tree's index; a reading of the git directory alone - rev-parse, for-each-ref, "
                + "cat-file -p, ls-files -s and the like - over the mirror of the git directories alone; in a submodule's or a "
                + "linked worktree's directory over that one's own mirror. A git directory is sealed only where every launch that "
                + "runs seals it, of every process of the tool's on the machine: each records, before its work starts, the git "
                + "directories it seals and the places its work writes - every place, for work run without the isolation, but Claude Code's own directories alone for a launch given no tool of its own but the web's, until it says it runs a hook (Claude Code says none of a session's end, a compaction or a notification) - in "
                + "one file of the isolation's own directory, changed and read under the machine's lock, a record read no more "
                + "once its process has ended; one no running launch seals, or a file that cannot be read, is the work's, and a "
                + "launch whose record cannot be kept starts no work. Each records the trees it pins too, so a git of every "
                + "other process of the tool's - one that launches nothing, the user's own in another terminal among them - meets "
                + "a tree a running launch works over as the launching process's gits do, over its mirror, never as it stands. "
                + "No git of the tool's starts in, or names, a place a running isolated launch's work writes that no pinned tree covers - a "
                + "repository there is the work's own, as a script it wrote is, its configuration and hooks run only by its own "
                + "commands inside the isolation - and one that would is refused, said, before every other rule. A running launch whose "
                + "work is not isolated refuses none: under preferred its commands have the user's whole rights, and under required "
                + "nothing its agent writes is run, and no tool of an agent's writes a .git. "
                + "Where the isolation seals the git directory, its "
                + "configuration is the user's own, kept whole - the very file, or, where it includes another or includes one on a "
                + "condition on the git directory (gitdir:, gitdir/i:), one the tool makes with each such condition weighed as git "
                + "weighs it against the git directory itself, an include it lets in kept with no condition and one it keeps out "
                + "left out, and each include naming the tool's copy of its file, made the same way, at every depth git follows - "
                + "one deeper than git follows (ten) left naming the file, so git over the mirror refuses the configuration as git "
                + "does, and one met through a configuration the tool made refusing it, as git counts the depth where it stands; "
                + "one of a file in a place the work writes, or where whether it does cannot be told, left out and said, as it may "
                + "be the work's; one the tool cannot read as git "
                + "does - none git reads, or no UTF-8 and naming a file to include - left out and said, never handed to git as it "
                + "stands, as what it includes the tool could not weigh, though one no UTF-8 that names no file to include is kept "
                + "as it stands; a ~ in a condition the home's "
                + "real path, as git weighs it, nothing weighed and said where the tool cannot tell that - and its alternates "
                + "kept where what they name is a "
                + "pinned repository's objects or a place the work cannot write, judged along the whole chain git follows - each "
                + "store's own alternates read in turn, every store once, as deep as it goes, a line git quoted read back as git "
                + "reads it - a pinned repository's objects a running launch's work may write, or whose chain reaches such, named "
                + "through a mirror of them the tool keeps beside the tree's, held from the nearest place to them the work cannot "
                + "replace so a link the work put on the way is refused, said, each file linked by its handle and a pipe left out "
                + "and said, never the real directory - wherever git meets the tree over its mirror. On "
                + "Windows, where git reads a sealed configuration as it stands, every file each configuration git reads for the "
                + "tree names to include - the tree's own, each submodule's at any depth, each linked worktree's - is sealed from "
                + "the work by the launch, whether its condition holds or not, read by the tool itself as git reads it, and one "
                + "among them the tool cannot so read keeps the launch from any isolation, named. Whether the work writes a place is "
                + "one answer, every running launch's of every process's, a place reached through a link weighed as where it "
                + "leads, and spelt in any letter case or Unicode form on every system, as a directory may find names so where "
                + "its system does not, and by both names macOS gives what is on its data volume, at every depth, a place at or above that volume's name included. In a repository whose "
                + "git directory the work "
                + "writes - an orchestrator's agent's, a main checkout a side-task works over, one the work made below the tree - "
                + "the mirror's git directory holds a configuration made by the tool of the keys that run nothing and name no "
                + "place - never one that guards the tool's git, core.protectNTFS or core.protectHFS, which come from the "
                + "person's own configuration alone - and of its remotes as data, each address one git reaches by a transport it "
                + "counts safe (http, https, ssh, "
                + "git), an include of a configuration the isolation seals - the person's own - carried whole as one is kept "
                + "whole, its conditions on the remotes weighed against every address the repository's configuration sets, a "
                + "conditional include and each filter's or driver's key said - every git of the tool's there, a fetch, a "
                + "push and a reading of the configuration among them, its answers naming the tree and its git directories - so "
                + "nothing the work configured there is read as it stands or run, a program only the user's own; in a "
                + "submodule's of such a repository over a mirror of its own, made the same way, and in a linked worktree's of it not at all; a write of a configuration the tool made is "
                + "refused; and where a .git the tool neither made nor pinned stands between, not at all. A command of the tool's "
                + "that writes such a tree or its git directory - a commit, a fetch, a branch - runs over the mirror too, and what "
                + "it wrote is carried back through held directories - journaled before the first write, so a crash's half is "
                + "finished at the next start - the work tree's an entry at a time, the git directory's by git's own lock protocol "
                + "(each file through its .lock, so a git of the work's and the tool's way back exclude each other; an object "
                + "linked in once), an entry the work changed meanwhile, a lock held, or what the mirror leaves out, left as it is "
                + "and said; nothing it stages is an entry left out, and a stash, which names none, is refused; no housekeeping "
                + "starts over a mirror. A file or a repository at a path a git's command line names - a tag's message, the packs "
                + "a pack-objects writes - is met in the mirror's tree, synced first and carried back, and one that leads out of "
                + "the tree - a file's name from where git reads it, as git's own source does (where it is asked, or the tree's "
                + "top for notes, pack-objects, maintenance, repack and gc, either for rev-parse's, and fast-import's marks from "
                + "info/fast-import of its git directory with --relative-marks), a repository's path from the tree's top, where "
                + "git reads one, weighed again where git works once the sync is done - or names whole a place the work writes, or "
                + "one whose way passes through such a place, or leads to a FIFO, a device or a socket, told without opening it, "
                + "is refused; a repository of the tree git would open over the mirror as the work's own files - a bare one, or a "
                + "file it takes for a .git file - is refused too; where git meets the tree itself, on Windows a tree not mirrored, each is "
                + "weighed so as it stands, wherever it is read from. Which words name a "
                + "repository is git's own grammar: a refspec, a pattern, a remote subcommand's word and the remote's name get-url "
                + "or set-url reads name none. Which repositories a command reaches is git's own answer, asked of git where the "
                + "command runs: its configuration listed whole - every level, each include it follows, the command line's own "
                + "settings - and its remotes, each address as git reaches it, its insteadOf and pushInsteadOf rewrites made. A "
                + "word reaches the addresses of the remote or the group git has by it - any configured name, team/up too, or a "
                + "legacy file's - and the path it spells only where git has none, an empty one among them; no word, the remote "
                + "git defaults to - the branch's, else the one remote it has where it has one alone, else origin, each a git may pick weighed; --all, "
                + "every remote its skip settings leave, and --multiple, --all and their --no- forms read as git reads them, the "
                + "last winning - three questions of git at most, however many remotes, asked again where the command is weighed "
                + "last, under the hold git runs in, as a sync may carry a configuration the work changed since. A path it "
                + "reaches is placed as git places "
                + "it: a file:// URL's %-escapes decoded and its host passed over - on Windows a share on a host, which the tool "
                + "cannot place - a leading ~ read as git's home, and each place git's opening of a repository tries (<p>/.git, "
                + "<p>, <p>.git/.git, <p>.git), where a .git file at one leads among them; on Windows a path by a device's "
                + "prefix, by either separator, as the place on the drive or the share it names. One it reaches in "
                + "a place the work writes, or at one the tool cannot place - a user's home by name among them - is refused, said, as is a command whose repositories git cannot say - an include it "
                + "cannot read - so a fetch origin, a remote get-url origin or an ls-remote origin meets the git directories alone "
                + "where origin's address is not the tree's, however often it is asked. Each tree's mirror is held "
                + "by one lock, within a process as across processes, the same "
                + "whatever pin leads there - a repository of its own met below a launch's tree held under that tree's place's lock "
                + "and its own beside it: alone by a command that writes it, from its sync to its sync back, and by a git that "
                + "reads it beside the others that read, from its sync to its end - met again where another wrote the mirror in "
                + "between otherwise than by a sync, then held alone through its git, so twice at most - so nothing syncs into what "
                + "a git reads and no process clears a mirror under another's git; a wait for another's hold is said. A command of "
                + "worktrees that writes their records runs where it is asked with the sealed "
                + "git directories, and is refused where the work writes them. An init runs in the mirror, never in the tree, "
                + "which the work could write, with no git directory given, and the repository it makes is carried into the tree "
                + "as a writer's work is, its git directory's files by git's own lock protocol; it is refused, naming the place, "
                + "where the repository would be made anywhere but below the tree's root - the root itself, a place outside the "
                + "tree, a git directory made elsewhere - from a template of files, or where a link stands on the way to it from the "
                + "tree's root, walked by handles held from the root as the system has it, never by its names, which git would follow "
                + "into a git directory or out of the tree. A question there answers no entry the mirror leaves "
                + "out as gone - git leaves each unexamined, as the tree's index holds it - and says what is left out, by name. A "
                + "git of the tool's whose verb it has not classed by what it opens is refused over such a tree, said, and no hook "
                + "runs over a mirror: the one git of the tool's that runs the repository's hooks, a run's commit and push, runs "
                + "over the tree itself, inside the isolation, and only as a commit or a push in the root of a tree a launch pinned, "
                + "on every system - refused, said, anywhere else it meets one. Nor does a git of the tool's name where it works by "
                + "its own options (--git-dir, --work-tree, "
                + "-C), which outrank the mirror: one that starts in such a tree, or names it or one of its git directories, is "
                + "refused, said, but where it names a submodule's repository the isolation seals alone - inside the modules "
                + "directory of a git directory the launch pinned - which the deletion of a worktree asks for work found nowhere "
                + "else; a blob is unpacked through a repository of the question's own, whose objects are the repository's, read "
                + "over the mirror of its git directories. Under "
                + "bubblewrap",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "the user's runtime directory whole - their service manager, message bus and agents' sockets - and the container "
                + "engines' sockets are hidden, an empty directory of the child's own standing for the runtime directory, where a "
                + ".NET program keeps its named mutexes; where the kernel has Landlock's scope (Linux 6.12 or newer) the contained step enters "
                + "it first, so no abstract Unix socket outside is reached and no process outside signalled, and where it has not, the "
                + "record says so, and every launch, in its stream, and every leg, on its line, says as it starts what is left "
                + "reached.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "macOS's sandbox denies every operation it does not allow - never allowing all but a list, which would leave "
                + "LaunchServices free to start a program outside it - and allows what a build, a test and a shell do as the user: its "
                + "own processes, the system's settings by the names a build asks - never another process's arguments or environment "
                + "- a terminal, the network, the services that resolve names and trust certificates, every file read and no Unix "
                + "socket but the name resolver's and those under the child's own temporary directory, each place ruled at its real "
                + "spelling (/var is /private/var there); it is no mechanism where this tool already runs inside a sandbox, for macOS "
                + "starts none inside another.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Under bubblewrap the child has a user namespace of its own that allows no further one - a claude-code launch's own "
                + "among them, for nothing is started inside it - and a process namespace with its own /proc, so "
                + "no command reaches another process's environment;",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "MXC's container grants nothing it is not told to: every fixed drive is read, each writable root written, each place "
                + "written by nobody read, each hidden place denied outright. It meets a place by its path alone and refuses no rename "
                + "alone, so each directory above a guarded place whose own holder is written is read alone, every entry it holds "
                + "written again as the profile has it - nothing is made or removed directly inside it, so git makes no lock file in a "
                + ".git, or a linked worktree's directory under it, that holds a sealed place: git add, commit, fetch and push fail "
                + "there - in a worktree, over a side-task's main tree - which each record says as the anchors' cost; a run's own "
                + "commit and push never go in.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "A claude-code launch is given no tool of Claude Code's own - --tools names none but a side-task's own web tools - so "
                + "Claude Code runs no command and opens no file of the agent's in its own process: the engine's tool server serves "
                + "the tool runtime's in their place (view_file, find_files, search_files, read_result, git_history, harness_read, create_file, replace_in_file, "
                + "insert_in_file, create_directory, delete_file, delete_directory, move_path and the rest), each file read "
                + "through the file the engine opened, decided again by where the system names it - git_history's by the engine's own git, "
                + "which reads a link in a work tree as the link it is - and each written, made, moved or "
                + "deleted relative to its directory held from the writable root it was decided in with no link on the way, so a "
                + "link put on a path between the decision and the act - by work left running in the background, another agent's "
                + "among it - reaches nothing. Claude Code's own process runs apart from the agents' work, reading its login and the "
                + "key it is handed there, inside one profile on each mechanism that takes it - a layer of bubblewrap's on Linux and macOS's sandbox, "
                + "but not MXC's container on Windows, outside which it runs - which holds its process alone: the machine read-only, every credential slot hidden, "
                + "git's code-running files and the tool's state sealed as for the agents' work, and written but its writable roots, "
                + "its own temporary directory - in the run's temp under .orchestrators/<run>/temp/, one directory a launch, held for "
                + "the run's life and taken away with the run's directory, where the launch is a step's of a run, in the launch's "
                + "own records for a side-task's, and in its call's own directory, taken away with the run's, for a reporter's or an analyst's - "
                + "named to it by TMPDIR and CLAUDE_CODE_TMPDIR, so its temp is put away with its records - "
                + "the declared caches, Claude Code's own directories and ~/.claude.json, without which it does not start; nothing of "
                + "the agents' work runs inside, so nothing there plants what Claude Code runs later. Where Claude Code never ran, its "
                + "directory and .claude.json (holding {}) are made first, for inside it can make neither. A launch's records name a "
                + "mechanism only where Claude Code's process ran inside it. Claude Code's own sandbox is turned off in its settings, "
                + "for none nests in this tool's.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "none nests in this tool's. Where there is no isolation at all - on a machine with none, under either mode - the tool runtime serves the "
                + "launch all the same, the tool runtime's decisions alone between the agent and the machine.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "on the tree's own file system under its runs directory: a canary in a hidden place unread, by its name and by another "
                + "case of it, a place written by nobody unwritten by either, a place outside every open one unwritten, an open place "
                + "written - on Windows after MXC's library says this Windows has the container (Windows 11 24H2 build 26100.9278 or "
                + "later, or 26H2 build 26300.9550 or later; Windows Server has none). The container is judged by what the "
                + "work at hand starts, never by what other work would: node, git and a program of Git Bash's are asked to "
                + "answer inside it, once per process, only for work that starts one, and work that starts none runs there. "
                + "A leg starts the programs its configuration names, a commit or a push a shell only for a hook "
                + "of its own that is there or configured. "
                + "Claude Code's own process is not held there: it answers in the container, but may keep the person's "
                + "sign-in in Windows' Credential Manager, which no program inside reaches, and a renewal it could not keep "
                + "may sign them out. So on Windows it runs outside, given this tool's tools alone - a side-task's its own two web tools beside them - its "
                + "hooks off, but an administrator's, and ended where its first message names any other; what those tools build, test and run is "
                + "held inside. "
                + "Where work of the agents' ran without the isolation under preferred, a leg after it runs so too while that command "
                + "runs, if the main checkout has linked worktrees, whose records it may have written; required refuses it. "
                + "No program of Git Bash's runs there: Windows loads each program in the container at a new address, "
                + "where the library they start by does not start, so the container is given no read of it, nor of "
                + "MSYS2's or Cygwin's, and each ends 0xC0000135: what needs one is refused"
                + " alone, naming what starts it, and a build that starts one by itself fails saying so; from WSL 2, bubblewrap isolates. No program in the container opens a named"
                + " pipe that is kept to its user, so a leg that builds with MSVC and keeps a program database, or runs "
                + "'dotnet test' on Microsoft.Testing.Platform, is refused before it starts, with what would let it run; nor"
                + " does Flutter's start script end there, which waits for a lock in its own folder. In a session with no "
                + "desktop - over ssh, or of a service - Windows ends each "
                + "program that loads its user interface library so inside the container, node and git among them, so it has none there: "
                + "the reason names the session, and one signed in at the machine's desktop mends it.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "agentPolicy.isolation says what happens where this machine has none: required, where nothing is said, builds, tests "
                + "and runs nothing the agents wrote and runs no hook of the repository's over it - a run's machine step's legs on "
                + $"this machine, its commit and its push, and a leg tool call, each refused, a step ending failed ({HarnessExit.ToolMissing}) "
                + "- each saying why and the remedy (on Ubuntu, where "
                + "/proc/sys/kernel/apparmor_restrict_unprivileged_userns is 1, the bwrap-userns-restrict AppArmor profile; on Windows "
                + "the builds MXC needs, or WSL 2), and starts nothing of the toolchain of a tree of theirs for the codebase graph, which "
                + "then binds none of its code and says so (help codebase-graph); preferred "
                + "runs each with no isolation of the operating system's, said each time. Under either, every agent starts: a "
                + "claude-code launch on a machine with none runs Claude Code's process with none, said as it starts - under "
                + "required, that nothing it writes is built, tested or run here - and in its records; a launch on an API client "
                + "starts no process of the agent's - it reaches the model from the tool's own - so it needs none, and none is "
                + "probed: it starts on any machine. Where a launch's models are on both, each attempt is what it starts: one on "
                + "claude-code says the isolation as it starts and runs inside it, one an API client serves says none and runs "
                + "under none. Each launch's records say what a process of the agent's ran under - isolation in result.json and "
                + "in each turn of a side-task's turns.jsonl: the mode, with the mechanism and its version",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "the mechanism and its version - macOS's own for its sandbox, MXC's library's for its container - what it leaves reached and what its anchors cost, or why there was none, and what of the Windows machine's "
            + "files it hides could be read all the same - and, where no attempt started one, that none was needed. "
                + "Where it ends: the machine stays readable as the user reads it but "
                + "the hidden places - a credential kept anywhere else among it - and the system's own credential stores are services, "
                + "not places: on macOS the login keychain is reached through the system's security service, which the sandbox lets "
                + "through for the trust of certificates; on Windows MXC's container shows the Credential Manager empty; on Linux the "
                + "keyring sits behind the user's message bus, hidden with the runtime directory. The network is theirs, and what no "
                + "rule at a path reaches - a hard link made before the launch, another path bound to the same files - is reached; "
                + "inside, no hard link can be made from the machine's files into a written place: under bubblewrap each place is a "
                + "mount of its own and a link fails across them, macOS's sandbox denies every operation it does not allow and no "
                + "rule of the profile's allows one, and MXC's container grants the machine read alone, which a hard link needs "
                + "written - each held by a canary in its real suite, whose failure would name the link allowed. git's "
                + "refs and object store, and Git LFS's, are written as git needs them in each ground's own repository - the "
                + "main checkout's over a side-task, a leg in place and a run's commit and push hooks, an agent's repository "
                + "its own, a linked worktree's none, its common directory read-only to the work: so the work run over the main "
                + "checkout can move any branch, tag, stash or remote-tracking ref, which a person's checkout outside then takes, "
                + "and, as git's checkout reads an object as it lies without hashing it again, put other "
                + "content under a name the store already holds, which a checkout outside then writes. One rule holds for every tree a leg "
                + "runs in but a plain worktree - the main checkout, for the baseline, the first build and the gate, an agent's, and the copies the "
                + "engine makes: the leg writes the git directory of the repository it is in, so a test that commits there and a tool that "
                + "keeps a cache there, as GitVersion does, run alike in each, and in each git's configuration and hooks are written by "
                + "nobody: git config, git lfs install --local and what installs hooks, as husky does by setting core.hooksPath, are "
                + "refused there. On Windows, where nothing is made directly inside a git directory that holds a sealed place, such a "
                + "test fails alike in each, and such a cache is kept where its own directory stands already. "
                + "A copy's git directory is put back as its making laid it before each use, a cache there among it.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "state or install are no agent's, a side-task's as well as a step's - "
                + $"{DssHarness.Core.Agents.Runtime.AgentTools.HarnessRead} serves none of them, and a person runs them: "
                + $"{string.Join(", ", DssHarness.Core.Agents.Runtime.HarnessReadVerbs.SlotOrStateVerbs)}; it serves those that read "
                + $"local state alone. {WorkflowValidationService.CommandName}, which it serves, and {WorkflowExportService.CommandName}, "
                + "which it leaves out, fetch nothing under an agent: where a person's run of either would fetch a remote workflow into the "
                + "workflow cache, an agent's - "
                + $"told as {DssHarness.Core.Agents.SideTasks.SideTaskService.RunCommand} tells it, by {DssHarness.Core.Agents.AgentChildEnvironment.AgentMarker}, "
                + "which its every child carries, or a process of this tool's above it in the process tree, one whose tree cannot be read "
                + "taken as no person's - reads the cache alone and writes nothing to it, and one the cache does not hold is refused saying what "
                + $"made the command an agent's and that a person fills the cache from {DssHarness.Core.Agents.AgentAncestryAnswer.APersonsShell}, with "
                + $"'dssharness {WorkflowValidationService.CommandName}' or 'dssharness {WorkflowExportService.CommandName} --from'.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(WorkflowValidationService.CommandName, DssHarness.Core.Agents.Runtime.HarnessReadVerbs.Served.Select(verb => verb.Name));
        Assert.Contains(WorkflowExportService.CommandName, DssHarness.Core.Agents.Runtime.HarnessReadVerbs.LeftOut.Select(left => left.Verb));

        // The tool's own executions of the agents' work inside the same isolation, the codes the mode turns into its own.
        Assert.Contains(
            "is held inside it, its own profile from the leg's ground, built as a launch's is: the machine read-only; every "
                + "credential slot of the main checkout, every Claude Code directory and every place the user keeps credentials in "
                + "hidden; the tree the leg works in - "
                + "the step's tree or its copy under .legs - a sweep's workers under .m, the build directory of the leg's "
                + "run of each runner action it runs, its own and a run check's ({actionBuild}, each step's {stepBuild} in it), a "
                + "temporary directory of its own and the declared tool caches written, and inside them git's code-running files, "
                + "the configuration directory - but those build directories, under it - and the tool's state written by nobody.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "The run's records are no place the work writes: every log, the ledger, the run's claim and its stop are the tool's "
                + "own, written from what each phase prints. One place of them is not: a test phase's own results directory ({resultsDir}), "
                + "made empty by the tool and written by what that phase starts - its reports, its tests' listing - and by nothing started in "
                + "another phase or for another leg. What the tool itself reads out of, or writes into, a place such work "
                + "writes - a runner's step's own directory and its kept outputs, a test phase's results directory, a test's evidence kept on failure, a sweep's sites mutated and put back in "
                + "its workers, a sync's every read, write, removal and listing in a copy - goes through no link below that "
                + "place's root",
            prose,
            StringComparison.Ordinal);
        // Every reason a set-up's command is refused under required, in one wording: the help's, and the README's but its code marks.
        const string SetUpRefusals = "A set-up's commands are the configuration's and bring up what outlives the leg, which no isolation outlives, so "
            + "they run outside it: where the leg's work is held inside it under required, each runs from an empty directory "
            + "outside every tree (outside/ under the isolation's own), so a program that looks for its project where it runs "
            + "or above it - a compose file, a package's scripts, a makefile, a repository - finds none of the agents'. Each is "
            + "a program and its words, handed to it as written with no shell between, and is read first by the tables alone, "
            + "never by a grammar: it fails the leg (failed, a refusal of the run, never a skip) before any set-up comes up "
            + "where its workingDirectory, its program or any of its words names a place in the tree the leg works in, the "
            + "run's or the main checkout, or a directory holding one - each word read from the directory a wrapper's or a "
            + "program's own words move it to (env -C, sudo -D, git -C, make -C, tar -C, vitest --root, jest --rootDir, dart pub -C, "
            + "gradle -p, and the directory of the file mvn -f or jest's --config names, or, given neither, of the nearest "
            + "jest.config.* or package.json jest finds above where it starts - a rootDir such a configuration sets, or a file its jest key names, "
            + "is not read, --rootDir on the command is; daemonize in / where its -c names "
            + "none) and from the home one gives it, a place it writes (firejail --private=dir), or the home of the account "
            + "that starts it (run0 --empower), and one that runs its command where none of its words names (pkexec without "
            + "--keep-cwd, find -execdir, chroot, firejail --overlay, firejail --join=, nsenter -w given no directory), or where "
            + "a variable of its environment runs npm's, pnpm's or uv's elsewhere as an option of its would (npm_config_workspaces, "
            + "PNPM_CONFIG_DIR, UV_WORKING_DIR, UV_WORKING_DIRECTORY) - one an environment no reading tells may hold, past a sudo, not refused for it -, or a settings file npm or pnpm reads of its project does or may (workspaces=true in .npmrc, global: true in pnpm-workspace.yaml), refused, and one pnpm runs in each package of a workspace it finds above where it reads its words, none of them asking it "
            + "to (pnpm install, ci, list and their kind, and the install pnpm's check of the project's dependencies may run first, "
            + "given pnpm's words before its command, before its run, restart, exec or a script it runs by its name, where its "
            + "verifyDepsBeforeRun may install - a command whose words do not tell which is its command refused where one that may "
            + "be is such a command), which only a pnpm-workspace.yaml in the tree the leg works in tells "
            + "and none of the places a set-up's command reads its words in lies in, refused unless given --ignore-workspace, pnpm's check's setting read in the environment the command's process starts with - this tool's own, the leg's and its own over it - and past a wrapper in the one that wrapper hands pnpm, as the heavy reading reads it, each refusal of the check's install saying why the check may install - its default, the value that sets it so and where it stands, or what cannot be told - and, each only where the line would be let run with it, to give pnpm --ignore-workspace before its command or to start it with PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN set to true, false, warn or error (both its spellings, where the other has it install; no variable past a sudo or an npx, whose environment no reading tells, nor beside a pnpmfile's hooks; none of pnpm's options for the install corepack use pnpm runs, which none reaches), and a wrapper of commands of its own (corepack) whose words do not tell which it runs refused; "
            + "each move read too where a wrapper whose words the table does not read names its program, which it may run, "
            + "by its package's spec too, its version after it (pnpm exec pnpm -r test, npx pnpm@9 install), and pnpm by every name "
            + "its package installs it under (pn, and pnpx and pnx, its dlx) - "
            + "or a value its own env or the leg's environment gives it names a place in one - a variable naming the files a "
            + "program loads code from (PYTHONPATH, LD_PRELOAD, BASH_ENV) read as a word is, a directory holding a tree among "
            + "them, and one of a program's options (NODE_OPTIONS, MAKEFLAGS) word by word; each path a word or a value names "
            + "read whole, as an option's value after its = or :, and as each part of a source:target or a search path (but a "
            + "word scp, sftp, rsync or git reads as a place on another machine by its host - [user@]host:path, host::module, "
            + "scp://, sftp://, rsync://, git's ssh://, git:// and https:// - as none here, and one whose host is this machine "
            + "- localhost, a loopback or the unspecified address, or a name or an address its system is configured with, no "
            + "resolver asked: its name, its name in its configured DNS domain, an address of its interfaces - as the place its "
            + "path names here, under the account's home where it is no whole path, a place a server there serves (an rsync "
            + "daemon's module, a repository git's daemon or a web server serves), another account's home, a variable or a "
            + "pattern there cannot be told; one whose host cannot be told from this machine, where a reading of its own that "
            + "could name it could not be read, refused, saying which; and one whose host only ssh's own configuration, the "
            + "hosts file or DNS points here read as another machine's, that configuration the user's own), a .. read both "
            + "where the system takes it (after a link, from where the link leads on Linux and macOS) and by its text, as a "
            + "program that cleans its path takes it (a relative one from its place as spelt and from where that place leads), "
            + "and a home at a path's start both as spelt and as the one its environment gives (the leg's, the command's own "
            + "env over it, its variable found in any case as a configured environment names one on every system, or else this "
            + "machine's); where a path names a home the command's words give a value of their own (HOME=/x, -u HOME, the name "
            + "as this machine's system names it), or its environment one that is no whole path; where its PATH - its own "
            + "env's, the leg's environment's or this tool's, the machine's program directories around it, read by the walk of a "
            + "PATH alone, never as a value - names a directory "
            + "that is no whole path (an empty entry on Linux and macOS, the current directory there), which the command reads "
            + "where it starts and each program it starts where that one stands, so where it leads cannot be told before it "
            + "runs, or one in a tree, or its program - the file of its name this tool starts from that PATH, the first there "
            + "that would run (on Linux and macOS, one with an execute bit) - leads into one; where the program a wrapper runs "
            + "(env, nice, timeout, sudo among them), or a word of one whose words the table of programs does not read, which it "
            + "may run, is such a file on the PATH that wrapper hands it, or env's -P names for it, or, on "
            + "Windows, in the directory that wrapper starts in, where Windows looks before the PATH, or is named by its name where that PATH cannot be told "
            + "- past sudo, which may hand its command one of its own, or past env's -i or lone -, which hands none: name that program by "
            + "its whole path - or where a word may give such a wrapper's command a PATH of its own, env's -P behind it among them; where the way to a place "
            + "it names, to a directory of that PATH or to its program found there cannot be told past a directory this tool "
            + "cannot hold or look in, a place it failed to open, a link it may not or could not read or whose target it cannot "
            + "follow - on Linux, one that is no UTF-8 - or a junction to a volume it cannot hold, where a name may be a "
            + "link into a tree (links that lead round to each other, and a text that is no path, lead nowhere and are let "
            + "through; a directory it may search and not list is walked through, as the system walks it; on Linux "
            + "and macOS a directory of that PATH past one it may not search is passed over, as the system's own search for a "
            + "program passes it over, unless its program, or one a wrapper runs, is found there by its own path; and on Windows, "
            + "which passes a folder it "
            + "may not open on the way to a place it may, such a directory and its program there are read where the system "
            + "opens them by their own paths, a directory it is denied there passed over too, as is a file this tool would not "
            + "start, and a program there that will not open, or a directory that will not open for another reason, refused, for "
            + "where it opens cannot be told), naming that "
            + "place; where a word names a place by a home or a variable a program may expand - one starting with ~, or whose "
            + "value after its first = does, or one holding $ or a %NAME% - for whether its program expands it is the program's "
            + "own; where its program, or one a wrapper runs or may, is named by a Windows short name whose long name is not found where it runs, "
            + "on the PATH that wrapper hands it, or whose PATH no reading tells (name that program by its long name, or, where a word "
            + "one may run names none, write it another way: a commit by its hash, HEAD~1 as HEAD^; one whose "
            + "way there cannot be told past such a place ends the run refused instead, naming it, exit 13); and where its "
            + "program, or the command a wrapper the table of programs reads runs (env, nice, timeout among them), runs code or "
            + "a command its words hand it - a shell's -c, an interpreter's -c or -e, any word of a program whose code may "
            + "stand anywhere among its words, awk, sed, PowerShell, cmd and cross-env among them, an option that hands one to "
            + "a program that runs one only by its options, git's -c and rebase -x, make's SHELL=, tar's --to-command, rsync's "
            + "-e, scp's -S and rg's --pre among them, and a wrapper's own, env's -S, flock's -c and sudo's -s among them, or "
            + "one with which it rewrites its command's words, xargs's -I, and the words after wsl's options, which its "
            + "distribution's shell reads but after its -e - or a wrapper whose words the table does not read names such a "
            + "program among them, or one of the code options of a program named before it, which it may run, for what that "
            + "code reads cannot be told before it runs; and where a wrapper runs its command on a WSL distribution, which "
            + "reaches this machine's drives under names of its own - wsl's -e, or wsl given an option the table does not name "
            + "- for what its words name there cannot be told; and where its own env, or a word of it - env's or sudo's "
            + "NAME=value, make's assignment, a word of a wrapper whose words the table does not read - gives it a variable "
            + "that chooses what runs and hands code, read as the program that reads it reads it (GIT_SSH_COMMAND naming ssh, "
            + "NODE_OPTIONS importing a data: URL, MAKEFLAGS read as make's options, BASH_ENV expanded), for what it runs "
            + "cannot be told - one the leg's environment gives is the machine's, as this tool's own environment is, and is "
            + "read for the places it names alone. The refusal names the command and why, and what puts it right: a shell's "
            + "line given as the set-up's own commands - its cd as their workingDirectory, its variables as their env - or a "
            + "script of your own outside every tree in place of its code, for a script of the user's there, a shell's or an "
            + "interpreter's file or a batch file, is the user's program, as npm is; what a command reads kept outside the "
            + "trees and named by its whole path; or what it serves brought up by hand. One that fails says where it ran, where "
            + "nothing of the tree is found. The reading trusts the environment this tool was started in, which every command "
            + "inherits beneath the leg's, and each program's own configuration not to lead it into a tree: only what the "
            + "configuration gives is read, and a package manager's settings files, as above.";

        Assert.Contains(SetUpRefusals, prose, StringComparison.Ordinal);
        Assert.Contains(
            "a `rootDir` that configuration sets, or a file its `jest` key names, is not read, and `--rootDir` on the command, which jest applies "
                + "over it, is)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(SetUpRefusals, Prose.Document("README.md").Replace("`", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("A move to a whole directory", prose, StringComparison.Ordinal);
        Assert.DoesNotContain("startup files", prose, StringComparison.Ordinal);
        Assert.Contains(
            "an ssh host holds none of this machine's slots, state or git's files, which a sync never carries, for an ssh host "
                + "is taken to be another machine that reaches none of this one's files - one that is this machine, or a WSL "
                + "distribution, a virtual machine or a container reached over ssh that shares its drives, cannot be told from "
                + "another by its name or its address, which ssh's own configuration may point anywhere and a loopback port may "
                + "forward anywhere, and runs the agents' work outside the isolation, this machine's files written: name no such "
                + "host for a run's legs where the agents' work must be held;",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "a WSL distribution runs on this machine and reaches its drives under /mnt, written, its slots and every tree's git "
                + "files among them, so a run's step whose legs' work is held inside the isolation skips such a leg under required "
                + "(skipped-unavailable) and runs it there under preferred, its line saying so.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "Under MXC, where git makes no lock file directly inside .git and no shell starts to reach a remote by, "
                + "git alone makes a commit, or a push, that no hook stands for - none git would run in the hooks' "
                + "directory, none configured: outside the isolation, under required as well, with every hook and filter "
                + "off, so one made meanwhile never runs; the step's isolation record says so. Any hook that stands there "
                + "is refused under required, naming it. So is a commit or a push where what git reads its settings from, "
                + "what it starts - to sign, to reach the remote, to hand a credential - or where it pushes is not told to "
                + "be outside what agents write: a program is told by its name alone or its whole path, with no words of "
                + "its own but those of ssh, ssh-add, gh, glab and git's own credential helpers. "
                + "A directory of the PATH this user may not look into, or that is not there, gives git no program and stands in no way. "
                + "A ProxyCommand in the person's own ssh configuration is not read for it.",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "one over ssh signs through the user's SSH agent alone, for their keys under ~/.ssh are hidden, its known_hosts and "
                + "config read. Under bubblewrap and macOS's sandbox a push to "
                + "a remote over ssh (ssh://, git+ssh:// or host:path, as git reads its push address), and a commit the repository "
                + "signs with an ssh key (commit.gpgsign with gpg.format ssh), reach the one Unix socket outside that is the user's SSH "
                + $"agent's ({DssHarness.Core.Agents.Isolation.AgentIsolation.SshAgentSocketVariable}), wherever it stands - inside "
                + "ssh's hidden directory among it, named to them at its real spelling, so a link there leads nowhere hidden - their "
                + "hooks with them - and no other; every other commit and push, and every leg, reaches none, so a hook reaches the "
                + "user's SSH agent only where git's own work does; MXC's container is handed none. A commit the repository signs with "
                + "gpg or x509 reaches no agent of the user's where its socket is hidden - in the user's runtime directory under "
                + "bubblewrap, and every one under macOS's sandbox - and fails there. One signed with an ssh key whose user.signingKey names a file under ~/.ssh fails as well, for "
                + "the file is hidden: name the public key itself (key:: and its line) and keep the private key in the agent. Every "
                + "other git command of this tool's runs none "
                + "of the repository's hooks - core.hooksPath pointed at the null device, set as every git of the tool's sets its own "
                + "settings, through GIT_CONFIG_PARAMETERS - so a fold, a refresh, a rebase, a sync or a question of the tool's never "
                + "runs the agents' work as a side effect of a checkout, an index written or a ref moved;",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "agentPolicy.isolation decides each as it decides every run of the agents' work: where this machine has none, "
                + $"{DssHarness.Core.Agents.Isolation.AgentIsolationMode.Required} fails the step ({HarnessExit.ToolMissing}) with nothing run - a leg whose own cannot "
                + $"be had, its tree one git does not answer for, is skipped-unavailable - and {DssHarness.Core.Agents.Isolation.AgentIsolationMode.Preferred} runs it "
                + "outside, each leg's line saying so. The step answers isolation: the mode, with the mechanism and its version, what it leaves reached and what "
                + "its anchors cost, or why there was none, and what of the Windows machine's files it hides could be read all the "
                + "same.",
            prose,
            StringComparison.Ordinal);

        // The architecture names each owner of the isolation by the type that is it.
        var architecture = Prose.Document("docs", "architecture.md");

        foreach (var owner in new[]
        {
            nameof(DssHarness.Core.Processes.Bubblewrap),
            nameof(DssHarness.Core.Processes.SandboxExec),
            $"{nameof(DssHarness.Core.Processes.SandboxExec)}.{nameof(DssHarness.Core.Processes.SandboxExec.Policy)}",
            $"{nameof(DssHarness.Core.Processes.IsolationProfile)}.{nameof(DssHarness.Core.Processes.IsolationProfile.Anchors)}",
            nameof(DssHarness.Core.Processes.IsolationProfile),
            nameof(DssHarness.Core.Processes.IIsolationMechanism),
            nameof(DssHarness.Core.Processes.Landlock),
            nameof(DssHarness.Core.Platform.MacSandboxHost),
            nameof(DssHarness.Core.Processes.MxcProcessContainer),
            $"{nameof(DssHarness.Core.Processes.MxcProcessContainer)}.{nameof(DssHarness.Core.Processes.MxcProcessContainer.AnchorReadAlone)}",
            nameof(DssHarness.Core.Processes.IsolateExec),
            nameof(DssHarness.Core.Platform.WindowsContainerHost),
            nameof(DssHarness.Core.Platform.IsolationPlatform),
            $"{nameof(DssHarness.Core.Agents.Isolation.IsolationCaches)}.{nameof(DssHarness.Core.Agents.Isolation.IsolationCaches.Declared)}",
            nameof(DssHarness.Core.Agents.Isolation.IsolationDecision),
            $"{nameof(DssHarness.Core.Agents.Isolation.LaunchIsolation)}.{nameof(DssHarness.Core.Agents.Isolation.LaunchIsolation.ForClaudeCode)}",
            $"{nameof(DssHarness.Core.Git.GitOwnSettings)}.{nameof(DssHarness.Core.Git.GitOwnSettings.Apply)}",
            $"{nameof(DssHarness.Core.Git.GitOwnSettings)}.{nameof(DssHarness.Core.Git.GitOwnSettings.Arguments)}",
            $"{nameof(DssHarness.Core.Git.GitOwnSettings)}.{nameof(DssHarness.Core.Git.GitOwnSettings.NoRecursion)}",
            nameof(DssHarness.Core.FileSystem.UnfollowedFiles),
            nameof(DssHarness.Core.FileSystem.HeldDirectory),
            $"{nameof(DssHarness.Core.FileSystem.IFileSystem)}.{nameof(DssHarness.Core.FileSystem.IFileSystem.Hold)}",
            nameof(DssHarness.Core.FileSystem.LinkOnTheWayException),
            nameof(DssHarness.Core.Agents.Isolation.IsolationHidden),
            $"{nameof(DssHarness.Core.Agents.Isolation.IAgentIsolation)}.{nameof(DssHarness.Core.Agents.Isolation.IAgentIsolation.HiddenAsync)}",
            $"{nameof(DssHarness.Core.Sync.SyncServe)}.{nameof(DssHarness.Core.Sync.SyncServe.Pull)}",
            $"{nameof(DssHarness.Core.Sync.ISyncTransport)}.{nameof(DssHarness.Core.Sync.ISyncTransport.PullFileAsync)}",
            $"{nameof(DssHarness.Core.Orchestration.OrchestratorLayout)}.{nameof(DssHarness.Core.Orchestration.OrchestratorLayout.HandedDirectory)}",
            nameof(DssHarness.Core.Mutations.WorkerSite),
            nameof(DssHarness.Core.SetUps.SetUpConfinement),
            $"{nameof(DssHarness.Core.Agents.Isolation.ExecutionIsolation)}.{nameof(DssHarness.Core.Agents.Isolation.ExecutionIsolation.InDistribution)}",
            nameof(DssHarness.Core.Git.GitDirectoryPins),
            nameof(DssHarness.Core.Git.GitHooks),
            $"{nameof(DssHarness.Core.Agents.Isolation.HiddenGroundReader)}.{nameof(DssHarness.Core.Agents.Isolation.HiddenGroundReader.OfAsync)}",
            $"{nameof(DssHarness.Core.Agents.Isolation.HiddenGround)}.{nameof(DssHarness.Core.Agents.Isolation.HiddenGround.Refusing)}",
            $"{nameof(DssHarness.Core.Agents.Isolation.AgentIsolation)}.{nameof(DssHarness.Core.Agents.Isolation.AgentIsolation.CommonDirectoryFile)}",
            $"{nameof(DssHarness.Core.Agents.Isolation.AgentIsolation)}.{nameof(DssHarness.Core.Agents.Isolation.AgentIsolation.ItsOwnDirectory)}",
            $"{nameof(DssHarness.Core.Agents.Isolation.AgentIsolation)}.{nameof(DssHarness.Core.Agents.Isolation.AgentIsolation.OperationState)}",
            $"{nameof(DssHarness.Core.Agents.Isolation.AgentIsolation)}.{nameof(DssHarness.Core.Agents.Isolation.AgentIsolation.IncludeTargets)}",
            $"{nameof(DssHarness.Core.Agents.Isolation.IsolationDecision)}.{nameof(DssHarness.Core.Agents.Isolation.IsolationDecision.AfterwardAsync)}",
            $"{nameof(DssHarness.Core.Git.IGitClient)}.{nameof(DssHarness.Core.Git.IGitClient.ParentsOfAsync)}",
            $"{nameof(DssHarness.Core.Agents.Isolation.IsolationCaches)}.{nameof(DssHarness.Core.Agents.Isolation.IsolationCaches.Installed)}",
            $"{nameof(DssHarness.Core.Agents.Isolation.IsolationCaches)}.{nameof(DssHarness.Core.Agents.Isolation.IsolationCaches.ScopeName)}",
            $"{nameof(DssHarness.Core.Agents.Isolation.IsolationCaches)}.{nameof(DssHarness.Core.Agents.Isolation.IsolationCaches.Prepared)}",
            $"{nameof(DssHarness.Core.Agents.Isolation.IsolationCaches)}.{nameof(DssHarness.Core.Agents.Isolation.IsolationCaches.Sweep)}",
            $"{nameof(DssHarness.Core.Agents.Isolation.ExecutionIsolation)}.{nameof(DssHarness.Core.Agents.Isolation.ExecutionIsolation.Outside)}",
            $"{nameof(DssHarness.Core.Legs.LegWorkload)}.{nameof(DssHarness.Core.Legs.LegWorkload.WritesIn)}",
            $"{nameof(DssHarness.Core.Agents.Isolation.ExecutionGround)}.{nameof(DssHarness.Core.Agents.Isolation.ExecutionGround.ReachesSshAgent)}",
            $"{nameof(DssHarness.Core.Git.GitSsh)}.{nameof(DssHarness.Core.Git.GitSsh.PushesOverSshAsync)}",
            $"{nameof(DssHarness.Core.Git.GitSsh)}.{nameof(DssHarness.Core.Git.GitSsh.SignsCommitsWithSshAsync)}",
        })
        {
            Assert.Contains($"`{owner}`", architecture, StringComparison.Ordinal);
        }

        // The side-tasks topic says how run-side-task refuses itself under an agent, and where the policy ends.
        Assert.Contains(
            "and run-side-task itself, which refuses itself where it is started under an agent: where its mark (DSSHARNESS_UNDER_AGENT) is set, "
                + "or where a process of this tool's is among the ones that started it - the process tree, walked parent by parent, a process that "
                + "took a freed id never read as a parent, the tool's own runtime told by the file it runs where the table gives one (the installed "
                + "tool, a build's program, the runtime running the tool's assembly) and by its name only where it gives none, so a launcher of the "
                + "tool's name - a script, another program's shim - is none; one detached from the agent's tree (at, a tmux server, a double fork) "
                + "is told by the mark alone, and a tree that could not be read is refused saying why; each refusal says which made the command an "
                + "agent's (the mark, the process of this tool's by its name and id, so a side-task any process of this tool's starts is refused, or "
                + "why the tree could not be read) and that a person starts one from "
                + $"{DssHarness.Core.Agents.AgentAncestryAnswer.APersonsShell} - a side-task is a person's own conversation, and no agent starts "
                + "another. The main tree is the side-task's working directory and holds the credential slots: a build, test or runner the leg "
                + "tools run over it is the repository's own code, and reads what it opens, for the policy decides what a call names, not what a "
                + "program reads; what the operating system's isolation holds beneath the policy, 'help agent-clients' says.",
            Prose.Words(HelpText.Of("side-tasks").StandardOutput),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The agent-clients topic's protected-path list is the one the policy holds, word for word: a change in it is a
    /// change someone made, in both places at once or in neither.
    /// </summary>
    [Fact]
    public async Task AgentClientsTopic_PinsTheProtectedPaths()
    {
        var prose = Prose.Words(HelpText.Of("agent-clients").StandardOutput);

        foreach (var rule in AgentPolicy.ProtectedPathRules)
        {
            Assert.Contains($"Write({rule})", prose, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The help, the README and the architecture say what a step whose writes narrow it may still take back - what it
    /// made itself, a path of its worktree git does not track that was not there when its run began - where the record of
    /// that start is kept, by which tools, and what stays narrowed: a person reading why a build check's outputs were
    /// deleted, or why a tracked file was not, finds the rule the policy holds.
    /// </summary>
    [Fact]
    public void TheDocumentsSay_AStepTakesBackWhatItMadeItself()
    {
        var prose = Prose.Words(HelpText.Of("agent-clients").StandardOutput);

        Assert.Contains(
            "A step's writes is the one source that narrows: where a step has them, a write under its worktree that matches none of their patterns "
                + "is denied, and so is a delete - but of what the step made itself, a path of its worktree git does not track that was not there when "
                + $"the step's run began, as its first start records the worktree's untracked paths ({OrchestratorLayout.StepUntrackedFileName} in its "
                + "directory, which every later attempt, answer and resume reads): what it made itself anywhere in its worktree it may take "
                + "back - by delete_file, by delete_directory where all a directory holds is that, and from a move's source - while a path git tracks "
                + "or ignores, or one that was there, stays narrowed, and so does a write over the step's own making, which leaves a path standing "
                + "outside them; and the reporter's reads are narrowed to the run's directory alone",
            prose,
            StringComparison.Ordinal);
        Assert.Contains(
            "A step's `writes` is the one source that narrows: where a step has them, a write under its worktree that matches none of their "
                + "patterns is denied, and so is a delete - but of what the step made itself, a path of its worktree git does not track that was "
                + "not there when the step's run began, as its first start records the worktree's untracked paths "
                + $"(`{OrchestratorLayout.StepUntrackedFileName}` in its directory, which every later attempt, answer and resume reads): what it made "
                + "itself anywhere in its worktree - a build's outputs among it - it may take back, by `delete_file`, by `delete_directory` where all a "
                + "directory holds is that, and from a move's source, while a path git tracks or ignores, or one that was there, stays narrowed, and "
                + "so does a write over the step's own making, which leaves a path standing outside them; a refusal of such a delete says so.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);

        Assert.Contains($"A step with writes writes its scratch besides, {AgentScratch.DirectoryName}/ of its worktree, made with a .gitignore of its own, so git ignores all it holds and no fold takes any.", prose, StringComparison.Ordinal);
        Assert.Contains($"A step that has them writes `{AgentScratch.DirectoryName}/` of its worktree besides, its scratch: it is made with a `.gitignore` of its own", Prose.Document("README.md"), StringComparison.Ordinal);

        Assert.Contains(
            "A place the work writes inside an agent's tree - a step's scratch, a leg's copy - is written where it is spelt: a link there, or on the way to it, refuses the work under either mode below, naming the link.",
            prose,
            StringComparison.Ordinal);

        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            $"a step's `writes` is the one source that narrows - a write, and a delete but of what the step made itself (`{nameof(AgentPolicy)}.{nameof(AgentPolicy.Delete)}`): "
                + $"a path of its worktree git does not track that the record of the step's start does not hold (`{nameof(AgentPolicyGround)}.{nameof(AgentPolicyGround.StepStart)}`, "
                + $"`Agents\\Policy\\{nameof(AgentStepStart)}`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"taken by `{nameof(ReasonStepRunner)}` before the step's agent first starts and kept in the step's directory "
                + $"(`{nameof(OrchestratorLayout)}.{nameof(OrchestratorLayout.StepUntrackedFileName)}`), so every later attempt, answer and resume reads the one its first start took",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "a path git tracks or ignores, one the record holds, and a write over the step's own making stay narrowed, and the refusal says what "
                + $"may be taken back (`{nameof(AgentPolicy)}.{nameof(AgentPolicy.OwnMakingSaid)}`).",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// What MXC writes of every start inside its container, which no setting turns off, is said to whoever runs the tool - in
    /// the help and the README, in the same words - with what it holds, what it does not, where none is written, and where
    /// MXC and Microsoft say theirs; and the architecture says where that is said, never a third copy of it.
    /// </summary>
    [Fact]
    public void WhatMxcWritesOfEachStart_IsSaid()
    {
        const string Said =
            "Where this Windows has the container, each start inside it - each of the probe's among them, whatever the probe then "
                + "finds - writes MXC's Required diagnostic events to Windows event tracing, for Microsoft's telemetry: ExecutionStart "
                + "and ExecutionEnd, ProcessExited for the exit MXC sees, and Error where MXC itself fails at it. No setting turns them "
                + "off, neither MXC's nor Windows' nor this tool's: this tool asks MXC for no telemetry, which MXC heeds for its optional "
                + "events alone, and agentPolicy.isolation starts the container where there is one in either mode. By MXC's own documents "
                + "they hold the kind of container and its backend, whether what it denies is recorded, the exit code, the outcome, how "
                + "long it took, an error's category, the process's id, an opaque identity of the container - this tool gives it no name "
                + "- random session ids, MXC's version and release channel and whether it is a debug build, and never a command line, an "
                + "environment value, a whole path, what the program wrote or an error's free text. None is written where no container is "
                + "started: on Linux, macOS and WSL 2, on a Windows that has none, and by a command that neither runs the agents' work, "
                + "the toolchain the codebase graph asks of it among that, nor starts claude-code. MXC says it at https://github.com/microsoft/mxc/blob/v1.3.0/docs/telemetry.md, and Microsoft's "
                + "privacy statement is at https://privacy.microsoft.com/privacystatement.";

        Assert.Contains(Said, Prose.Words(HelpText.Of("agent-clients").StandardOutput), StringComparison.Ordinal);
        Assert.Contains(Said, Prose.Document("README.md").Replace("`", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains(
            "What MXC writes to Windows event tracing of each start inside the container, for Microsoft's telemetry - its four Required diagnostic events, what they hold "
                + "and never hold, and that no setting turns them off - the README says, where it says what isolates the agents' work, in the words help says it in. "
                + "(`MxcProcessContainer.EventsWritten`, which help says;",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The README and the architecture say the agents' policy as the help does: one policy, default allow except the
    /// places no agent reaches and the restrictions, what a call names and nothing else, and the fail-closed rule - and
    /// the architecture names its owners: <c>AgentPolicy</c>, and the readers of what the configuration runs, the heavy
    /// check's <c>ProgramTable</c> and a set-up's confinement, <c>SetUpConfinement</c> - never an agent's command.
    /// </summary>
    [Fact]
    public async Task TheDocumentsSayTheAgentsPolicy()
    {
        var readme = Prose.Document("README.md");

        Assert.Contains(
            "What an agent may do is one policy, the same on every client: everything is allowed except the places no agent reaches and the "
                + "restrictions",
            readme,
            StringComparison.Ordinal);
        Assert.Contains("A repository declares them under `agentPolicy.restrictions`", readme, StringComparison.Ordinal);
        Assert.Contains(
            "This is policy, not a sandbox: it decides what a call names - a file tool's path, a search's place, a page's address - never what a "
                + "program reads by itself",
            readme,
            StringComparison.Ordinal);
        Assert.Contains("Where this tool cannot decide a call it denies it, never allows", readme, StringComparison.Ordinal);
        Assert.DoesNotContain("root action", readme, StringComparison.Ordinal);

        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains("What an agent of a run may do is one policy, `Agents\\Policy\\AgentPolicy`, the same on every client", architecture, StringComparison.Ordinal);
        Assert.Contains(
            "It decides what a call names - a file tool's path, a search's place, a page's address - and nothing else: the program of a `run_program` call is judged by its own rule (`AgentProgramRule`)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "the builds, tests and runners the leg tools run are the configuration's, read by the heavy check (`ProgramTable`, "
                + "above) and a set-up's confinement (`SetUpConfinement`, below) alone.",
            architecture,
            StringComparison.Ordinal);
        Assert.DoesNotContain("the one reader of a command", architecture, StringComparison.Ordinal);
        Assert.DoesNotContain("CommandAnalysis", architecture, StringComparison.Ordinal);
        Assert.Contains("no agent starts while the tool itself runs elevated (`IHostPlatform.IsPrivilegedProcess`", architecture, StringComparison.Ordinal);
        Assert.Contains("Where the policy cannot decide a call it denies it, never allows", architecture, StringComparison.Ordinal);
    }
}
