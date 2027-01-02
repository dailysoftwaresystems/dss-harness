using System.Globalization;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// The places a user keeps credentials in outside this tool's slots, declared here alone and said in help: each hidden from
/// every isolated child - the tool's executions of the agents' work and a Claude Code launch's own process alike - as the
/// slots are, and named by no call of an agent's, beside the places <c>agentPolicy.hiddenPlaces</c> adds. A build that reads one fails
/// inside, so each place is one a build has no need of, or one whose secret a build can be handed as a value instead:
/// the runner's environment carries it, read by the tool, never as a file the child reads.
/// </summary>
/// <remarks>
/// <para>
/// Each place is decided by what reads it. ssh's directory is hidden but its <c>known_hosts</c> and <c>config</c>, which
/// ssh reads by itself to reach a host - a push over ssh signs through the user's SSH agent, whose socket it is handed
/// (<see cref="AgentIsolation.SshAgentSocketVariable"/>), never through a key file. AWS's, Azure's, gh's, Kubernetes',
/// Google Cloud's and Docker's logins, the logins curl and git read (<c>.netrc</c>), git's credential store, GnuPG's
/// private keys, PyPI's, Cargo's and npm's tokens, Maven's master password and Gradle's properties are hidden whole:
/// what a build reads of them - a private registry's token, a cloud's key - it is handed as a value, and inside the
/// isolation Cargo's and Gradle's homes are moved into its own caches (<see cref="IsolationCaches"/>), so neither reads
/// the user's there. Each tool's own variable that moves its place - <c>GNUPGHOME</c>, <c>DOCKER_CONFIG</c>,
/// <c>GH_CONFIG_DIR</c> and their kind - moves what is hidden with it, read from this process's environment, which every
/// child inherits; on Windows so does the registry value GnuPG reads where <c>GNUPGHOME</c> names none
/// (<see cref="RegistryHeld"/>), which no variable moves.
/// </para>
/// <para>
/// Left out because builds read them (<see cref="LeftOut"/>): NuGet's user configuration, which every restore reads for
/// its package sources and refuses to read empty, and Maven's <c>settings.xml</c>, which every Maven build reads for its
/// mirrors and repositories - a password either holds is better given as a value (NuGet's
/// <c>NuGetPackageSourceCredentials_&lt;source&gt;</c>, Maven's <c>${env.NAME}</c>). The system's own credential stores -
/// macOS's keychain, Windows' Credential Manager - are services, not places: what a child may ask of them is the
/// mechanism's, and on Linux the keyring is reached through the user's message bus, in the runtime directory the
/// isolation hides.
/// </para>
/// </remarks>
public static class UserCredentials
{
    /// <summary>The variable that names Windows' roaming application data.</summary>
    public const string AppDataVariable = "APPDATA";

    /// <summary>The variable that names the user's configuration directory, <c>~/.config</c> where it names none.</summary>
    public const string ConfigHomeVariable = "XDG_CONFIG_HOME";

    /// <summary>
    /// Every declared place, in the order help names them: where it is - <c>~/</c> the user's home, <c>$NAME</c> the place
    /// this process's variable NAME names (none where it names none, but a variable of <see cref="FallingBack"/>'s, whose
    /// place in the home is hidden whatever it names; one that is no whole path a place no reader can tell), <c>%APPDATA%</c>
    /// Windows' roaming application data (one of <see cref="FallingBack"/>'s too, the folder the system keeps for it hidden
    /// beside it), <c>&lt;Name&gt;</c> the place the registry value Name names (<see cref="RegistryHeld"/>) - what it
    /// holds, and whether it is a directory.
    /// </summary>
    public static IReadOnlyList<UserCredential> Declared { get; } =
    [
        new("~/.ssh", "ssh's keys", Directory: true) { Readable = ["known_hosts", "config"] },
        new("~/.aws", "AWS's credentials and sign-in caches", Directory: true),
        new("$AWS_SHARED_CREDENTIALS_FILE", "AWS's credentials and sign-in caches", Directory: false),
        new("$AWS_CONFIG_FILE", "AWS's credentials and sign-in caches", Directory: false),
        new("~/.azure", "Azure's sign-in tokens", Directory: true),
        new("$AZURE_CONFIG_DIR", "Azure's sign-in tokens", Directory: true),
        new("$XDG_CONFIG_HOME/gh", "gh's login", Directory: true),
        new("$GH_CONFIG_DIR", "gh's login", Directory: true),
        new("%APPDATA%/GitHub CLI", "gh's login", Directory: true) { Only = PlatformId.Windows },
        new("~/.kube", "Kubernetes' cluster credentials", Directory: true),
        new("$KUBECONFIG", "Kubernetes' cluster credentials", Directory: false) { Listed = true },
        new("~/.docker/config.json", "Docker's registry logins", Directory: false),
        new("$DOCKER_CONFIG/config.json", "Docker's registry logins", Directory: false),
        new("~/.netrc", "the logins curl and git read", Directory: false),
        new("~/_netrc", "the logins curl and git read", Directory: false) { Only = PlatformId.Windows },
        new("~/.git-credentials", "git's credential store", Directory: false),
        new("$XDG_CONFIG_HOME/git/credentials", "git's credential store", Directory: false),
        new("~/.gnupg/private-keys-v1.d", "GnuPG's private keys", Directory: true),
        new("~/.gnupg/secring.gpg", "GnuPG's private keys", Directory: false),
        new("$GNUPGHOME/private-keys-v1.d", "GnuPG's private keys", Directory: true),
        new("$GNUPGHOME/secring.gpg", "GnuPG's private keys", Directory: false),
        new("<HomeDir>/private-keys-v1.d", "GnuPG's private keys", Directory: true) { Only = PlatformId.Windows },
        new("<HomeDir>/secring.gpg", "GnuPG's private keys", Directory: false) { Only = PlatformId.Windows },
        new("%APPDATA%/gnupg/private-keys-v1.d", "GnuPG's private keys", Directory: true) { Only = PlatformId.Windows },
        new("%APPDATA%/gnupg/secring.gpg", "GnuPG's private keys", Directory: false) { Only = PlatformId.Windows },
        new("~/.config/gcloud", "Google Cloud's credentials", Directory: true),
        new("$CLOUDSDK_CONFIG", "Google Cloud's credentials", Directory: true),
        new("%APPDATA%/gcloud", "Google Cloud's credentials", Directory: true) { Only = PlatformId.Windows },
        new("~/.npmrc", "npm's tokens", Directory: false),
        new("$NPM_CONFIG_USERCONFIG", "npm's tokens", Directory: false),
        new("$npm_config_userconfig", "npm's tokens", Directory: false),
        new("~/.pypirc", "PyPI's upload tokens", Directory: false),
        new("~/.cargo/credentials.toml", "Cargo's registry tokens", Directory: false),
        new("~/.cargo/credentials", "Cargo's registry tokens", Directory: false),
        new("$CARGO_HOME/credentials.toml", "Cargo's registry tokens", Directory: false),
        new("$CARGO_HOME/credentials", "Cargo's registry tokens", Directory: false),
        new("~/.m2/settings-security.xml", "Maven's master password", Directory: false),
        new("~/.gradle/gradle.properties", "Gradle's properties with their publishing and signing credentials", Directory: false),
        new("$GRADLE_USER_HOME/gradle.properties", "Gradle's properties with their publishing and signing credentials", Directory: false),
    ];

    /// <summary>
    /// The variables the declared places begin with that read a place in the home where they name none - unset or empty -
    /// each with which readers take which place: the one list of them. The place in the home is hidden whatever one names, as
    /// every other variable's is by a declared place of its own under <c>~/</c>: a login of before the variable was set, or of a
    /// shell or a program without it, is there still. A value that is no whole path is never read as none,
    /// theirs or any other variable's: git and gh read it from wherever each starts, the XDG Base Directory
    /// Specification's word to ignore one notwithstanding, so it is a place no reader can tell
    /// (<see cref="UnplacedPlace"/>), which refuses every launch, execution, pull and serving host that would hide it. Where the system
    /// keeps a folder of its own for one (<see cref="FallingBackVariable.Roaming"/>: Windows' roaming application data,
    /// <see cref="IHostPlatform.RoamingApplicationData"/>), which a reader may take instead of the variable's, both are hidden.
    /// </summary>
    public static IReadOnlyList<FallingBackVariable> FallingBack { get; } =
    [
        new(ConfigHomeVariable, [".config"], "git and gh read the place it names, a relative one from wherever each starts"),
        new(AppDataVariable, ["AppData", "Roaming"], "gh reads the place it names, a relative one from wherever it starts, as Google Cloud's CLI may, and GnuPG may take the folder the system keeps for it whatever it names, so that folder is hidden too")
        {
            Roaming = true,
        },
    ];

    /// <summary>
    /// The registry values the declared places begin with, spelt <c>&lt;Name&gt;</c>, each with its key and which reader
    /// takes it: the one list of them. Each is read as that reader's runtime reads a value it names no hive for
    /// (<see cref="SystemKept.Of"/>): the user's hive's, else the machine's in both its views - the one 64-bit programs
    /// read and the one 32-bit programs read, for either reader may be installed, and hiding both is safe - one there but
    /// empty naming none, and none read on the machine's where the user's is there. Its text is read as a variable's value
    /// is (<see cref="PlaceOf"/>), as its reader reads it where it is one of <see cref="GnuPGReadsOnWindows"/>; one that is
    /// no string, expandable string or 32-bit number is a place no reader can tell too (<see cref="UnplacedPlace"/>),
    /// whatever <c>GNUPGHOME</c> names, as every declared place is hidden whichever a reader takes.
    /// </summary>
    public static IReadOnlyList<RegistryHeldPlace> RegistryHeld { get; } =
    [
        new("HomeDir", @"Software\GNU\GnuPG", "GnuPG reads it where GNUPGHOME names none, before the folder the system keeps for APPDATA"),
    ];

    /// <summary>
    /// The values the declared places begin with that GnuPG reads on Windows, by their spelling in the declared list:
    /// each read there as GnuPG reads it (<see cref="GnuPGOnWindows"/>) - through the system's ANSI code page, then as
    /// UTF-8 - the place it opens hidden beside the one spelt where that one is whole, and one the code page cannot hold a
    /// place no reader can tell (<see cref="UnplacedPlace"/>), said with what to do in that code page's characters.
    /// </summary>
    public static IReadOnlyList<string> GnuPGReadsOnWindows { get; } = ["$GNUPGHOME", "<HomeDir>"];

    /// <summary>
    /// The variables the declared places begin with whose every reader reads a value beginning <c>~/</c> in the home, each
    /// with which readers read it how and the one system, where there is one, a reader there reads it as it is spelt: the
    /// one list of them, each found by its name as the system compares variables' names
    /// (<see cref="EnvironmentVariables.NamesOn"/>). There the value is read below the home by the one reading of the
    /// home's shorthand, as a configured place under <c>~/</c> is; anywhere else - every other variable, and one of these
    /// on the system it names - such a value is no whole path, which a reader reading it as it is spelt reads from wherever
    /// it starts, a place no reader can tell (<see cref="UnplacedPlace"/>), refused. Among the variables checked and
    /// left out so: <c>AWS_SHARED_CREDENTIALS_FILE</c> and <c>AWS_CONFIG_FILE</c>, which botocore - the AWS CLI's reader -
    /// reads in the home but the AWS SDK for Go reads as it is spelt, and npm's <c>NPM_CONFIG_USERCONFIG</c>, which npm
    /// reads in the home but pnpm reads as it is spelt.
    /// </summary>
    public static IReadOnlyList<HomeShorthandVariable> HomeShorthandReaders { get; } =
    [
        new("GNUPGHOME", "GnuPG reads it in the home - HOME, else the account's - but on Windows only where HOME names one") { NotOn = PlatformId.Windows },
    ];

    /// <summary>The places a user may keep credentials in that the list leaves out, each with why: builds read them.</summary>
    public static IReadOnlyList<LeftOutPlace> LeftOut { get; } =
    [
        new("~/.nuget/NuGet/NuGet.Config", "every restore reads its package sources there and refuses one it cannot read"),
        new("%APPDATA%/NuGet/NuGet.Config", "every restore reads its package sources there and refuses one it cannot read"),
        new("~/.m2/settings.xml", "every Maven build reads its mirrors and repositories there and refuses one it cannot read"),
    ];

    /// <summary>
    /// Every place hidden on this machine, each once: each declared one of this system's - where its variable names one, the
    /// place it names, never in place of the home's - then each <c>agentPolicy.hiddenPlaces</c> names: <c>~/</c> in the home, a whole path as it is. Each
    /// is made whole as the system <paramref name="platform"/> names makes it from its text (<see cref="PlatformPaths.MadeWhole"/>) - on Windows
    /// one by a device's prefix the place on a drive or a share it names, and a last part Windows trims trimmed - so every
    /// reader is handed that one place, the one <see cref="Problems"/> judges; a configured one spelt ending with a
    /// separator is a directory, any other a file, a directory made whole as every program reading what it holds reads it,
    /// and one whole on another system alone is none of this one's. A place that what names it (<see cref="PlaceNamer"/>)
    /// names no whole path, on a device that is no drive and no share, or in a form Windows reads as another place
    /// (<see cref="PlatformPaths.ReadAsAnother"/>) - or a registry value that is no text, or one GnuPG reads through an ANSI
    /// code page that cannot hold it - is one no reader can tell (<see cref="UnplacedPlace"/>), naming what names it, which
    /// every launch, execution, pull and serving host that would hide it is refused over - but one beginning <c>~/</c> of a
    /// variable whose every reader reads it in the home (<see cref="HomeShorthandReaders"/>), read there; and so is one
    /// <c>agentPolicy.hiddenPlaces</c> names below <c>~/</c> where the home is one no reader can tell, said as the home. A variable of
    /// <see cref="FallingBack"/>'s the system keeps a folder of its own for (<paramref name="system"/>) has its places
    /// there too, after the variable's; a registry value of <see cref="RegistryHeld"/>'s has its places where each read of
    /// it names them (<paramref name="system"/>), on Windows alone.
    /// Whether each is there is the isolation's to see as it builds a profile.
    /// </summary>
    /// <param name="config">The configuration, whose <c>agentPolicy.hiddenPlaces</c> adds places.</param>
    /// <param name="home">The user's home.</param>
    /// <param name="platform">
    /// This machine's system: which places are declared on it, and how every place - each declared one, each configured one,
    /// and the home - is split from a list, joined, read whole and said, the one source of each
    /// (<see cref="PlatformPaths.ListSeparator"/>, <see cref="PlatformPaths.Joined"/>, <see cref="PlatformPaths.MadeWhole"/>,
    /// <see cref="PlatformPaths.WhyNotWhole"/>), whichever system this process runs on (<see cref="HiddenGroundReader"/>
    /// reads the Claude Code directories by it too).
    /// </param>
    /// <param name="environment">Reads this process's environment.</param>
    /// <param name="system">What the system keeps of its own that the declared places begin with: the folder it keeps for a variable's place, the registry values, each kept apart, and its ANSI code page (<see cref="SystemKept.Of"/>).</param>
    public static IReadOnlyList<ReadPlace> Of(HarnessConfig config, string home, PlatformId platform, Func<string, string?> environment, SystemKept system)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(home);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(system);

        var windows = platform == PlatformId.Windows;
        var places = new List<ReadPlace>();

        foreach (var credential in Declared.Where(credential => credential.Only is null || credential.Only == platform))
        {
            places.AddRange(Places(credential, home, platform, environment, system));
        }

        foreach (var spelled in config.AgentPolicy?.HiddenPlaces ?? [])
        {
            if (Placed(spelled, home, windows) is { } path)
            {
                places.Add(new HiddenPlace(path, NamesADirectory(spelled)));
            }
            else if (PlatformPaths.IsHomeRelative(spelled) && !PlatformPaths.TryMadeWhole(home, windows, directory: true, out _, out var why))
            {
                // One the door let through that a home no reader can tell makes no place of is said, never dropped.
                var namer = PlaceNamer.Home(windows);
                places.Add(namer.Unplaced(InHome(spelled, home, windows, eitherSeparator: true), namer.Naming(home), why, $"what agentPolicy.hiddenPlaces names as '{spelled}'"));
            }
        }

        return ReadPlace.EachOnce(places, platform);
    }

    /// <summary>
    /// Every place hidden on <paramref name="host"/> (<see cref="Of"/>), as the machine answers them: its home, its system and
    /// what its system keeps of its own (<see cref="SystemKept.Of"/>). The one reading of them the
    /// owner of the places every launch's ground, every isolation, a pull of a host reaching this machine's files and a host
    /// serving its copy keep each action from
    /// reads (<see cref="HiddenGroundReader.OfAsync"/>).
    /// </summary>
    /// <param name="config">The configuration, whose <c>agentPolicy.hiddenPlaces</c> adds places.</param>
    /// <param name="host">This machine.</param>
    /// <param name="environment">Reads this process's environment.</param>
    public static IReadOnlyList<ReadPlace> OnMachine(HarnessConfig config, IHostPlatform host, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(host);

        return Of(config, host.HomeDirectory, host.Current, environment, SystemKept.Of(host));
    }

    /// <summary>
    /// Why <paramref name="policy"/>'s <c>hiddenPlaces</c> does not read, each by its entry: the list given empty - leaving
    /// it out adds none - or an entry that names no one place from the root, a drive or the home, climbs with <c>..</c>,
    /// holds a pattern, names a device that is no drive and no share - a volume by its number, a pipe, the object manager's
    /// own tree - whose place its text cannot tell (<see cref="PlatformPaths.WindowsUndeviced"/>), names a place Windows
    /// reads as another wherever it is read whole, which no reader can be handed (<see cref="PlatformPaths.ReadAsAnother"/>:
    /// a last name ending in a dot or a space kept only by a separator after it, <c>~/.../</c> and <c>C:\ \</c> the home and
    /// the drive to every reader, <c>/x /</c> <c>\x</c> on whichever drive Windows reads it; an entry without that separator
    /// read as a directory too, with the one every program reading what it holds adds, for its text cannot tell a directory
    /// from a file - <c>C:\secrets\vault..</c> refused, <c>C:\secrets\token.</c> the place <c>C:\secrets\token</c> either way
    /// - the configuration is one file read on every system, so an entry any system it may run on reads as another place is
    /// refused, one Windows never hides among them; one by <c>\\?\</c> holds a pattern's <c>?</c>), or names a root or the
    /// home itself, which hold the trees an agent works in. That last is judged of the place <see cref="Of"/> hands every
    /// reader, made whole by each system that reads the entry whole (<see cref="PlatformPaths.MadeWhole"/>) - an entry under
    /// <c>~/</c> by both, its home read as a root, so nothing of the home but what the entry adds is read - never of its
    /// text: <c>~/.</c>, <c>C:\.</c> and, as Windows trims a path's last part, <c>~/...</c>, <c>C:\ </c> and
    /// <c>\\machine\share\...</c> are each the place they start from.
    /// </summary>
    /// <param name="policy">The configuration's <c>agentPolicy</c>; null where it has none.</param>
    public static IReadOnlyList<string> Problems(AgentPolicyConfig? policy)
    {
        if (policy?.HiddenPlaces is not { } places)
        {
            return [];
        }

        if (places.Count == 0)
        {
            return ["agentPolicy.hiddenPlaces is given empty: leave the key out to hide no place but the declared ones"];
        }

        var problems = new List<string>();

        foreach (var (place, at) in places.Select((place, at) => (place, at.ToString(CultureInfo.InvariantCulture))))
        {
            var named = $"agentPolicy.hiddenPlaces[{at}] '{place}'";
            var home = PlatformPaths.IsHomeRelative(place);

            if (!home && !PlatformPaths.IsAbsoluteOnAnyPlatform(place))
            {
                problems.Add($"{named} is no whole path: name a place from the root, a drive or ~/");
            }
            else if (PlatformPaths.ClimbsOut(place))
            {
                problems.Add($"{named} climbs with '..': name the place itself");
            }
            else if (place.IndexOfAny(['*', '?', '[']) >= 0)
            {
                problems.Add($"{named} holds a pattern, which names no one place: name each place whole");
            }
            else if (PlatformPaths.WindowsUndeviced(place) is null)
            {
                // Read on Windows as the place on a drive or a share it names, as every reader of it reads it, or not at all.
                problems.Add($"{named} names a device that is no drive and no share, whose place its text cannot tell: name the place from a drive, a share or the root");
            }
            else if (Systems.Any(windows => Placed(place, RootOf(windows), windows) is { } whole && IsRoot(whole, windows)))
            {
                problems.Add($"{named} is {(home ? "the home" : "a root")} itself, which holds the trees an agent works in: name the places inside it that hold credentials");
            }
            else if (Systems.Any(windows => PlatformPaths.ReadAsAnother(place, windows, directory: true)))
            {
                // No reader can be handed it (Placed gives none): each would hide, and the policy refuse, the place above it.
                // An entry by \\?\ is refused above, as a pattern, so only the separator's keeping is left to tell here. Its
                // text cannot tell a directory from a file, and the readers act on whichever is there, so one without a
                // separator is judged as a directory too, read with the separator every program reading what it holds adds;
                // a file's reading of it is read as another nowhere a directory's is not.
                problems.Add($"{named} names a place Windows reads as another wherever it is read whole - a last name ending in a dot or a space, which the separator after it keeps, written or added by every program reading it as a directory: name a place whose names Windows keeps as they are spelt");
            }
        }

        return problems;
    }

    /// <summary>The systems a place is made whole by: Windows', and Linux's and macOS'.</summary>
    private static readonly bool[] Systems = [true, false];

    /// <summary>
    /// The place <paramref name="spelled"/>, an entry of <c>agentPolicy.hiddenPlaces</c>, names, made whole as the system
    /// <paramref name="windows"/> says makes it (<see cref="PlatformPaths.MadeWhole"/>): one under <c>~/</c> in
    /// <paramref name="home"/>, either separator its own, the separator it ends with kept - so a name Windows trims at a
    /// path's end and keeps before a separator, <c>~/.../</c>, is a form Windows reads as another place
    /// (<see cref="PlatformPaths.ReadAsAnother"/>), never the home; any other as it is spelt. Null where it is whole in no
    /// form that system reads, or in one it reads as another place. The one reading of an entry: <see cref="Of"/> hands it
    /// to every reader and <see cref="Problems"/> judges it.
    /// </summary>
    private static string? Placed(string spelled, string home, bool windows)
        => PlatformPaths.MadeWhole(
            PlatformPaths.IsHomeRelative(spelled) ? InHome(spelled, home, windows, eitherSeparator: true) : spelled,
            windows,
            NamesADirectory(spelled));

    /// <summary>
    /// The one reading of the home's shorthand: <paramref name="spelled"/>, beginning <c>~/</c>, below
    /// <paramref name="home"/> - its names after <c>~/</c> joined to the home by the separator of the system
    /// <paramref name="windows"/> says, a backslash among them one too off Windows where <paramref name="eitherSeparator"/>
    /// says so, as a configured entry is read on every system; a variable's value off Windows keeps a backslash as part of a
    /// name, as its readers there do.
    /// </summary>
    /// <param name="spelled">The place, beginning <c>~/</c>.</param>
    /// <param name="home">The home.</param>
    /// <param name="windows">Whether it is read as Windows reads it; else as Linux and macOS read it.</param>
    /// <param name="eitherSeparator">Whether a backslash separates names on every system, as it does in a configured entry.</param>
    private static string InHome(string spelled, string home, bool windows, bool eitherSeparator)
        => windows ? home + '\\' + spelled[2..] : home + '/' + (eitherSeparator ? PathPatterns.Slashed(spelled[2..]) : spelled[2..]);

    /// <summary>
    /// <paramref name="at"/>, where <paramref name="variable"/> names a place, read as its readers read it: one beginning
    /// <c>~/</c> below <paramref name="home"/> (<see cref="InHome"/>) where every reader reads it so on
    /// <paramref name="platform"/> (<see cref="HomeShorthandReaders"/>, the variable found by its name as that system
    /// compares variables' names); any other - and the home's own place, which no variable names - as it is spelt.
    /// </summary>
    private static string AsItsReadersRead(string at, string? variable, string home, PlatformId platform, bool windows)
        => variable is not null
            && PlatformPaths.IsHomeRelative(at)
            && HomeShorthandReaders.Any(read => string.Equals(read.Variable, variable, EnvironmentVariables.NamesOn(platform)) && read.NotOn != platform)
            ? InHome(at, home, windows, eitherSeparator: false)
            : at;

    /// <summary>
    /// Whether <paramref name="spelled"/>, an entry of <c>agentPolicy.hiddenPlaces</c>, names a directory: where it ends with
    /// a separator, either kind; else a file. The one reading of which an entry names, that <see cref="Of"/> hides it as and
    /// every system makes it whole as (<see cref="PlatformPaths.MadeWhole"/>).
    /// </summary>
    private static bool NamesADirectory(string spelled) => spelled.EndsWith('/') || spelled.EndsWith('\\');

    /// <summary>A root of the system <paramref name="windows"/> says, which the door reads the home as.</summary>
    private static string RootOf(bool windows) => windows ? @"C:\" : "/";

    /// <summary>Whether <paramref name="whole"/>, made whole by the system <paramref name="windows"/> says, is a root of it alone.</summary>
    private static bool IsRoot(string whole, bool windows)
        => windows ? string.Equals(PlatformPaths.WindowsRoot(whole), whole, StringComparison.Ordinal) : whole == "/";

    /// <summary>
    /// Each place <paramref name="credential"/> names on this machine, made whole as <paramref name="platform"/> makes it
    /// (<see cref="PlatformPaths.MadeWhole"/>) - a directory as every program reading what it holds reads it, its last name
    /// before the separator that program adds, so <c>GH_CONFIG_DIR=C:\x\gh </c> names the directory gh reads,
    /// <c>C:\x\gh \</c> - the files inside it that stay read with it: none where its variable names
    /// none - but its place in the home, whatever it names, where it is one of <see cref="FallingBack"/>'s - and of a list each entry, split as this
    /// machine splits its PATH. A variable's place that is no whole path, on a device that is no drive and no share, or in a
    /// form Windows reads as another place (<see cref="PlatformPaths.ReadAsAnother"/>), is given as it is spelt, with why no
    /// reader can tell it (<see cref="UnplacedPlace"/>) - each by <see cref="PlaceOf"/>. A value GnuPG reads on Windows
    /// (<see cref="GnuPGReadsOnWindows"/>) is read as it reads it there too (<see cref="GnuPGOnWindows"/>): the place it
    /// opens hidden, the one spelt beside it where that one is whole - <c>C:x</c>, which GnuPG reads as <c>C:\x</c>, is not
    /// refused - one the system's ANSI code page cannot hold, or neither reading of which is whole, no reader can tell.
    /// </summary>
    private static IEnumerable<ReadPlace> Places(UserCredential credential, string home, PlatformId platform, Func<string, string?> environment, SystemKept system)
    {
        var windows = platform == PlatformId.Windows;
        var cut = credential.Spelled.IndexOf('/', StringComparison.Ordinal);
        var head = cut < 0 ? credential.Spelled : credential.Spelled[..cut];
        string[] rest = cut < 0 ? [] : credential.Spelled[(cut + 1)..].Split('/');

        // A value that is no whole path is handed on as it is spelt, a place no reader can tell (PlaceOf), whatever other
        // place is hidden beside it. Each base with the names below it and what names it.
        IEnumerable<Base> bases = head switch
        {
            "~" => [new(home, [], null, PlaceNamer.Home(windows))],
            _ when FallingBack.FirstOrDefault(variable => variable.Head == head) is { } falling => FallingBackBases(falling, home, windows, environment, system),
            _ when RegistryHeld.FirstOrDefault(held => held.Head == head) is { } held => RegistryBases(held, system),
            _ when head.StartsWith('$') && credential.Listed => (environment(head[1..]) ?? string.Empty)
                .Split(PlatformPaths.ListSeparator(windows), StringSplitOptions.RemoveEmptyEntries)
                .Select(at => new Base(at, [], head[1..], PlaceNamer.Variable(head[1..], listed: true, windows))),
            _ when head.StartsWith('$') => environment(head[1..]) is { Length: > 0 } named ? [new(named, [], head[1..], PlaceNamer.Variable(head[1..], listed: false, windows))] : [],
            _ => throw new InvalidOperationException($"'{credential.Spelled}' begins with none of ~/, $NAME, %APPDATA% or <Name>"),
        };

        var gnupg = windows && GnuPGReadsOnWindows.Contains(head, StringComparer.Ordinal);

        foreach (var start in bases)
        {
            // A value beginning ~/ read in the home only where every reader reads it so (HomeShorthandReaders).
            var at = AsItsReadersRead(start.At, start.Variable, home, platform, windows);
            IReadOnlyList<string> below = [.. start.Below, .. rest];

            if (gnupg && start.Untold is null)
            {
                foreach (var place in GnuPGPlaces(start, at, below, credential, system.CodePage))
                {
                    yield return place;
                }
            }
            else
            {
                yield return PlaceOf(at, below, start.Namer, credential.Holds, credential.Directory, credential.Readable, windows, start.Untold);
            }
        }
    }

    /// <summary>
    /// The places a value GnuPG reads on Windows (<see cref="GnuPGReadsOnWindows"/>) gives, <paramref name="at"/> with the
    /// names <paramref name="below"/> below it: the place GnuPG opens, read as it reads it (<see cref="GnuPGOnWindows.Read"/>)
    /// - a whole one for <c>C:x</c> - and, where the place spelt is whole, that one before it, for a reader reading the
    /// value as it is spelt; the value refused as it is spelt where neither is whole, and where the system's ANSI code page
    /// cannot hold it.
    /// </summary>
    /// <param name="start">Where the place begins: a variable's value or a registry value's text, read as it is held.</param>
    /// <param name="at">That value as its readers read it.</param>
    /// <param name="below">The names below it.</param>
    /// <param name="credential">What the place holds and which files inside it stay read.</param>
    /// <param name="codePage">The system's ANSI code page, which GnuPG reads the value through.</param>
    private static IEnumerable<ReadPlace> GnuPGPlaces(Base start, string at, IReadOnlyList<string> below, UserCredential credential, AnsiCodePage codePage)
    {
        ReadPlace Place(string spelt, PlaceNamer namer, (string Named, string Why)? untold = null)
            => PlaceOf(spelt, below, namer, credential.Holds, credential.Directory, credential.Readable, windows: true, untold);

        if (GnuPGOnWindows.Read(at, start.InTheRegistry, codePage) is not { } opened)
        {
            yield return Place(
                at,
                start.Namer.HeldByAnsi(),
                (start.Namer.Naming(at), "which GnuPG reads through the system's ANSI code page, and that cannot hold it: a best fit or its default stands in for a character"));
            yield break;
        }

        var spelt = Place(at, start.Namer);
        var gnupgs = Place(opened, start.Namer);

        if (spelt is HiddenPlace)
        {
            yield return spelt;
            yield return gnupgs;
        }
        else
        {
            yield return gnupgs is HiddenPlace ? gnupgs : spelt;
        }
    }

    /// <summary>Where a declared place begins: a place, the names below it there, the variable whose value it is, and what names it.</summary>
    /// <param name="At">The place: the home, a variable's value, a folder the system keeps, a registry value's text.</param>
    /// <param name="Below">The names below it that the declared place's own follow; none where it is the place itself.</param>
    /// <param name="Variable">The variable whose value it is; null for the home, a folder the system keeps and a registry value.</param>
    /// <param name="Namer">What names it, as a refusal over one no reader can tell says it.</param>
    private sealed record Base(string At, IReadOnlyList<string> Below, string? Variable, PlaceNamer Namer)
    {
        /// <summary>What names it and why no reader can tell it, where that is known before its text is read as a place (<see cref="PlaceOf"/>).</summary>
        public (string Named, string Why)? Untold { get; init; }

        /// <summary>Whether it is a registry value's text (<see cref="RegistryBases"/>), which GnuPG reads otherwise than a variable's (<see cref="GnuPGOnWindows.Read"/>).</summary>
        public bool InTheRegistry { get; init; }
    }

    /// <summary>
    /// Where <paramref name="held"/>'s places begin: the place each read of the value names (<see cref="SystemKept.ReadsOf"/>),
    /// none where it is empty; one that is no text, or that this tool cannot read, a place no reader can tell, said as it is.
    /// </summary>
    private static IEnumerable<Base> RegistryBases(RegistryHeldPlace held, SystemKept system)
    {
        foreach (var read in system.ReadsOf(held))
        {
            var namer = PlaceNamer.Registry(held.Name, read.Where);

            if (read.Value.Unread is { } unread)
            {
                yield return new Base(read.Where + '\\' + held.Name, [], null, namer)
                {
                    Untold = ($"{held.Name} in {read.Where} cannot be read: {unread}", "a place this tool cannot tell"),
                };
            }
            else if (read.Value.Text is not { } text)
            {
                yield return new Base(read.Where + '\\' + held.Name, [], null, namer)
                {
                    Untold = ($"{held.Name} in {read.Where} is no string, expandable string or 32-bit number", "a text no reader can tell"),
                };
            }
            else if (text.Length > 0)
            {
                yield return new(text, [], null, namer) { InTheRegistry = true };
            }
        }
    }

    /// <summary>
    /// Where <paramref name="falling"/>'s places begin: the place the variable names, where it names one; its place in the home,
    /// whatever it names, for a login of before it or of a shell without it is there still; then the folder the system keeps for it, where it keeps one (<see cref="FallingBackVariable.Roaming"/>,
    /// <see cref="SystemKept.RoamingApplicationData"/>), for a reader may take that one whatever the variable names, and
    /// hiding both is safe.
    /// </summary>
    private static IEnumerable<Base> FallingBackBases(FallingBackVariable falling, string home, bool windows, Func<string, string?> environment, SystemKept system)
    {
        if (environment(falling.Variable) is { Length: > 0 } at)
        {
            yield return new(at, [], falling.Variable, PlaceNamer.Variable(falling.Variable, listed: false, windows));
        }

        yield return new(home, falling.InHome, null, PlaceNamer.Home(windows));

        if (falling.Roaming && system.RoamingApplicationData is { Length: > 0 } kept)
        {
            yield return new(kept, [], null, PlaceNamer.SystemFolder(falling.Variable));
        }
    }

    /// <summary>
    /// The place <paramref name="at"/> and the names <paramref name="rest"/> below it name, made whole as the system
    /// <paramref name="windows"/> says makes it (<see cref="PlatformPaths.MadeWhole"/>) - a directory as every program reading what it holds reads
    /// it, its last name before the separator that program adds - with the files inside it that stay read; or, where no
    /// reader can tell it - it is no whole path, read from wherever each program reading it starts, is on a device that is
    /// no drive and no share, or is in a form Windows reads as another place (<see cref="PlatformPaths.ReadAsAnother"/>) -
    /// as it is spelt, with why in words that name what names it and what to do, as fits it and this system
    /// (<see cref="UnplacedPlace"/>, <see cref="PlaceNamer"/>). The one reading of a place the user keeps credentials in
    /// that begins where what <paramref name="namer"/> names: each declared one's (<see cref="Of"/>) and every Claude Code
    /// directory's (<see cref="HiddenGroundReader"/>).
    /// </summary>
    /// <param name="at">Where it begins: the place what <paramref name="namer"/> names.</param>
    /// <param name="rest">The names below <paramref name="at"/>; none where it is the place itself.</param>
    /// <param name="namer">What names <paramref name="at"/>.</param>
    /// <param name="holds">What it holds, as help names it.</param>
    /// <param name="directory">Whether it is a directory; a file where false.</param>
    /// <param name="readable">The names of the files inside it that stay read.</param>
    /// <param name="windows">Whether it is made whole as Windows makes one; else as Linux and macOS do.</param>
    /// <param name="untold">
    /// What names it and why no reader can tell it, where that is known before its text is read as a place - a registry
    /// value that is no text, or a value GnuPG reads through an ANSI code page that cannot hold it; null where its text
    /// decides.
    /// </param>
    internal static ReadPlace PlaceOf(string at, IReadOnlyList<string> rest, PlaceNamer namer, string holds, bool directory, IReadOnlyList<string> readable, bool windows, (string Named, string Why)? untold = null)
    {
        var spelt = PlatformPaths.Joined(windows, at, rest);

        if (untold is { } told)
        {
            return namer.Unplaced(spelt, told.Named, told.Why, holds);
        }

        return PlatformPaths.TryMadeWhole(spelt, windows, directory, out var path, out var why)
            ? new HiddenPlace(path, directory) { Readable = [.. readable.Select(name => PlatformPaths.Joined(windows, path, [name]))] }
            : namer.Unplaced(spelt, namer.Naming(at), why, holds);
    }
}

/// <summary>One place a user keeps credentials in, as <see cref="UserCredentials.Declared"/> spells it.</summary>
/// <param name="Spelled">Where it is: <c>~/</c>, <c>$NAME</c> or <c>%APPDATA%</c>, then the path under it.</param>
/// <param name="Holds">What it holds, as help names it.</param>
/// <param name="Directory">Whether it is a directory; a file where false - what is made, empty, where it is not there and a command could make it.</param>
public sealed record UserCredential(string Spelled, string Holds, bool Directory)
{
    /// <summary>The files inside it a program reads by itself, which stay read: ssh's <c>known_hosts</c> and <c>config</c>.</summary>
    public IReadOnlyList<string> Readable { get; init; } = [];

    /// <summary>The one system it is a place on; every system where null.</summary>
    public PlatformId? Only { get; init; }

    /// <summary>Whether the variable it begins with names a list of places, split as this machine splits its PATH: <c>KUBECONFIG</c>.</summary>
    public bool Listed { get; init; }
}

/// <summary>
/// A variable the declared places begin with that reads a place in the home where it names none
/// (<see cref="UserCredentials.FallingBack"/>), and why.
/// </summary>
/// <param name="Variable">The variable.</param>
/// <param name="InHome">The names below the home of the place read in its stead.</param>
/// <param name="Why">Which readers take which place: the variable's, the system's own, or the one in the home.</param>
public sealed record FallingBackVariable(string Variable, IReadOnlyList<string> InHome, string Why)
{
    /// <summary>
    /// Whether it is Windows' own variable for the roaming application data, whose folder the system keeps of its own too
    /// (<see cref="SystemKept.RoamingApplicationData"/>) - which a reader may take whatever the variable names - spelt
    /// <c>%NAME%</c> in the declared list; else a variable spelt <c>$NAME</c>.
    /// </summary>
    public bool Roaming { get; init; }

    /// <summary>How the declared list spells it, from <see cref="Variable"/>: <c>%NAME%</c> for Windows' own, else <c>$NAME</c>.</summary>
    public string Head => Roaming ? $"%{Variable}%" : "$" + Variable;
}

/// <summary>
/// A registry value the declared places begin with (<see cref="UserCredentials.RegistryHeld"/>), where it is kept and which
/// reader takes it where.
/// </summary>
/// <param name="Name">The value's name.</param>
/// <param name="Key">Its key below the hive, as each view reads it.</param>
/// <param name="Why">Which program reads it and where, said in help.</param>
public sealed record RegistryHeldPlace(string Name, string Key, string Why)
{
    /// <summary>How the declared list spells it: <c>&lt;Name&gt;</c>.</summary>
    public string Head => $"<{Name}>";

    /// <summary>Where the user's hive keeps it.</summary>
    public string InUserHive => $@"HKEY_CURRENT_USER\{Key}";

    /// <summary>Where the machine's hive keeps it in the view 64-bit programs read.</summary>
    public string InMachineHive => $@"HKEY_LOCAL_MACHINE\{Key}";

    /// <summary>Where the machine's hive keeps it in the view 32-bit programs read, as the 64-bit view shows it (<see cref="RegistryViews.ThirtyTwoBitKey"/>).</summary>
    public string InMachineHive32 => $@"HKEY_LOCAL_MACHINE\{RegistryViews.ThirtyTwoBitKey(Key)}";
}

/// <summary>
/// What this machine's system keeps of its own that the declared places begin with, which no variable of the process moves
/// and a reader may take whatever a variable names (<see cref="UserCredentials.Of"/>): its roaming application data
/// folder, the registry values the declared places begin with, each kept apart, and the code page GnuPG reads a value
/// through - read once from the platform seam.
/// </summary>
/// <param name="RoamingApplicationData">Windows' roaming application data folder (<see cref="IHostPlatform.RoamingApplicationData"/>); none elsewhere.</param>
public sealed record SystemKept(string? RoamingApplicationData)
{
    /// <summary>
    /// Each registry value the declared places begin with (<see cref="UserCredentials.RegistryHeld"/>), by its name
    /// (<see cref="RegistryHeldPlace.Name"/>), as its reader reads it: each read in the order the reader takes them; none
    /// off Windows.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<RegistryHeldRead>> Registry { get; init; } = new Dictionary<string, IReadOnlyList<RegistryHeldRead>>(StringComparer.Ordinal);

    /// <summary>The reads of <paramref name="held"/>, in the order its reader takes them; none where none was read.</summary>
    /// <param name="held">A registry value the declared places begin with.</param>
    public IReadOnlyList<RegistryHeldRead> ReadsOf(RegistryHeldPlace held)
    {
        ArgumentNullException.ThrowIfNull(held);

        return Registry.GetValueOrDefault(held.Name) ?? [];
    }

    /// <summary>
    /// The system's ANSI code page (<see cref="IHostPlatform.AnsiCodePage"/>), which GnuPG on Windows reads a place value
    /// through (<see cref="GnuPGOnWindows"/>); one that is UTF-8 where the machine keeps none - off Windows, where a place
    /// is read as Windows reads it only by a test.
    /// </summary>
    public AnsiCodePage CodePage { get; init; } = AnsiCodePage.Utf8;

    /// <summary>What <paramref name="host"/>'s system keeps.</summary>
    /// <param name="host">This machine.</param>
    public static SystemKept Of(IHostPlatform host)
    {
        ArgumentNullException.ThrowIfNull(host);

        return new(host.RoamingApplicationData)
        {
            Registry = UserCredentials.RegistryHeld.ToDictionary(held => held.Name, held => Reads(host, held), StringComparer.Ordinal),
            CodePage = host.AnsiCodePage ?? AnsiCodePage.Utf8,
        };
    }

    /// <summary>
    /// <paramref name="held"/> as its reader's runtime reads a value it names no hive for: the user's hive's where it is
    /// there, even empty; else the machine's, in the view 64-bit programs read and the one 32-bit programs read, either
    /// reader's. One the user's hive holds that cannot be read is kept, said where its place is told
    /// (<see cref="WindowsRegistryValue.Unread"/>) - never taken for none - and the machine's read after it, as the reader
    /// takes them where it fails to read the user's.
    /// </summary>
    private static IReadOnlyList<RegistryHeldRead> Reads(IHostPlatform host, RegistryHeldPlace held)
    {
        var user = host.RegistryValue(RegistryRoot.User, held.Key, held.Name);

        if (user is { Unread: null })
        {
            return [new(held.InUserHive, user)];
        }

        var machine = user is null ? new List<RegistryHeldRead>() : [new(held.InUserHive, user)];

        foreach (var (root, where) in new[] { (RegistryRoot.Machine64, held.InMachineHive), (RegistryRoot.Machine32, held.InMachineHive32) })
        {
            if (host.RegistryValue(root, held.Key, held.Name) is { } value)
            {
                machine.Add(new(where, value));
            }
        }

        return machine;
    }
}

/// <summary>A read of a registry value the declared places begin with, as its reader reads it, and where it was read (<see cref="SystemKept.ReadsOf"/>).</summary>
/// <param name="Where">The key it was read in, as the machine's hives show it.</param>
/// <param name="Value">Its text.</param>
public sealed record RegistryHeldRead(string Where, WindowsRegistryValue Value);

/// <summary>
/// A variable the declared places begin with whose every reader reads a value beginning <c>~/</c> in the home
/// (<see cref="UserCredentials.HomeShorthandReaders"/>), and which read it how.
/// </summary>
/// <param name="Variable">The variable.</param>
/// <param name="Why">Which readers read it how, each named.</param>
public sealed record HomeShorthandVariable(string Variable, string Why)
{
    /// <summary>The one system it is not read in the home on, where a reader there reads it as it is spelt; none where null.</summary>
    public PlatformId? NotOn { get; init; }
}

/// <summary>A place a user may keep credentials in that <see cref="UserCredentials.Declared"/> leaves out, and why.</summary>
/// <param name="Spelled">Where it is, as the declared list spells a place.</param>
/// <param name="Why">What a build reads there, which would fail were it hidden.</param>
public sealed record LeftOutPlace(string Spelled, string Why);

/// <summary>
/// A place a user keeps credentials in, or a Claude Code directory, as this machine reads it (<see cref="UserCredentials.PlaceOf"/>):
/// either placed, whole on this machine (<see cref="HiddenPlace"/>), or one no reader can tell, its text and why
/// (<see cref="UnplacedPlace"/>) - so no field that holds a place ever holds a text that is none.
/// </summary>
public abstract record ReadPlace
{
    /// <summary>Only <see cref="HiddenPlace"/> and <see cref="UnplacedPlace"/> are kinds of it.</summary>
    private protected ReadPlace()
    {
    }

    /// <summary>Which place it is: its whole path where placed, its text as it is spelt where no reader can tell it.</summary>
    public abstract string Identity { get; }

    /// <summary>
    /// <paramref name="places"/>, each once, in order, by its <see cref="Identity"/>, two spellings one place as a list of
    /// places to guard on <paramref name="platform"/> takes them (<see cref="PathCase.Guarded"/>). The one owner of "each
    /// once" for every list of places read for the hidden ground.
    /// </summary>
    /// <param name="places">The places, in order, any of them more than once.</param>
    /// <param name="platform">The system they are read on.</param>
    public static IReadOnlyList<ReadPlace> EachOnce(IEnumerable<ReadPlace> places, PlatformId platform)
    {
        ArgumentNullException.ThrowIfNull(places);

        return [.. places.DistinctBy(place => place.Identity, PathCase.Guarded(platform))];
    }
}

/// <summary>
/// A place hidden from every isolated child and refused to every file tool of an agent's - one a user keeps credentials in,
/// or a Claude Code directory - whole on this machine, with the files inside it that stay read.
/// </summary>
/// <param name="Path">The place, whole.</param>
/// <param name="Directory">Whether it is a directory; a file where false - what is made, empty, where it is not there and a command could make it.</param>
public sealed record HiddenPlace(string Path, bool Directory) : ReadPlace
{
    /// <inheritdoc/>
    public override string Identity => Path;

    /// <summary>The files inside it that stay read, each whole: what a program reads there by itself.</summary>
    public IReadOnlyList<string> Readable { get; init; } = [];

    /// <summary>What it is hidden as, where this checkout names it nowhere: the login of another. Null where it is a place of the one list.</summary>
    public string? As { get; init; }
}

/// <summary>
/// A place a user keeps credentials in, or a Claude Code directory, that no reader can tell: what names it
/// (<see cref="PlaceNamer"/>) names one that is no whole path, read from wherever each program reading it starts, one on a
/// device that is no drive and no share, whose place its text cannot tell, or one in a form Windows reads as another place
/// (<see cref="PlatformPaths.MadeWhole"/>, <see cref="PlatformPaths.ReadAsAnother"/>), or is a value no reader can take as
/// a place - a registry value that is no text, or one GnuPG reads through an ANSI code page that cannot hold it. No policy
/// reads nor writes a rule of it and no isolation hides it: every launch, every execution of the agents' work, a pull of a
/// host reaching this machine's files and a host serving its copy that would keep an action from it is refused, in
/// <see cref="Why"/>'s words and <see cref="Remedy"/>'s, said by <see cref="Said"/> (<see cref="HiddenGround.Refusing"/>).
/// So, too, is any place the isolation hides whose spellings cannot all be told, as it was given
/// (<see cref="HiddenSpelt.Untold"/>), which the isolation refuses alike at its start and for every pull.
/// </summary>
/// <param name="Spelt">The place as it is spelt.</param>
/// <param name="Why">Why no reader can tell where it is, in words that name what names it (<see cref="PlaceNamer.Naming"/>).</param>
/// <param name="Remedy">What to do, as fits what names it and the system it is read on (<see cref="PlaceNamer"/>).</param>
public sealed record UnplacedPlace(string Spelt, string Why, string Remedy) : ReadPlace
{
    /// <inheritdoc/>
    public override string Identity => Spelt;

    /// <summary>
    /// The place as every refusal over it says it, in one shape: why no reader can tell it, then - where
    /// <paramref name="consequence"/> is given - what therefore cannot be, then what to do: <c>{Why}, {consequence};
    /// {Remedy}</c>. The one owner of that sentence: each refusal adds its own lead-in and its own end.
    /// </summary>
    /// <param name="consequence">What cannot be therefore, said after a comma; none where left out.</param>
    public string Said(string? consequence = null) => consequence is null ? $"{Why}; {Remedy}" : $"{Why}, {consequence}; {Remedy}";
}

/// <summary>
/// What names a place the user keeps credentials in, or a Claude Code directory - each kind one of the makers below - as a
/// refusal over one no reader can tell says it: the words that name it, and what
/// to do, as fits what it is and the system it is read on, a drive or a share named on Windows alone. The one owner of
/// those words (<see cref="UserCredentials.PlaceOf"/>).
/// </summary>
/// <param name="Says">The words that name the place, said before it: <c>GNUPGHOME names</c>, <c>the home is</c>.</param>
/// <param name="Action">What to do, said before the place to put it in: <c>set GNUPGHOME to</c>.</param>
/// <param name="Place">The place to put it in, in <see cref="PlatformPaths.WholePlace"/>'s words.</param>
/// <param name="After">What follows that place, where anything does: <c> before this tool starts, or unset it</c>.</param>
public sealed record PlaceNamer(string Says, string Action, string Place, string After = "")
{
    /// <summary>What to do, said after a refusal's semicolon: the action, the place to put it in, and what follows.</summary>
    public string Remedy => $"{Action} {Place}{After}";

    /// <summary>
    /// The same, for a value a reader takes through the system's ANSI code page, which cannot hold it: the one remedy, its
    /// place to put it in said in characters that code page holds - an aside closed by a comma where what follows opens
    /// with none - so every namer has it and its words are never written twice.
    /// </summary>
    public PlaceNamer HeldByAnsi() => this with { Place = $"{Place}, {InAnsi}{(After.StartsWith(' ') ? "," : string.Empty)}" };

    /// <summary>The words that name <paramref name="at"/>, the place this names, as a refusal says them: <c>GNUPGHOME names 'gnupg'</c>.</summary>
    /// <param name="at">The place, as it is spelt.</param>
    public string Naming(string at) => $"{Says} '{at}'";

    /// <summary>
    /// The place no reader can tell, spelt <paramref name="spelt"/>, that <paramref name="named"/> names: why in the one
    /// shape of every such refusal (<see cref="PlatformPaths.Untold"/>) - that <paramref name="what"/> there cannot be
    /// hidden - and this remedy. The one maker of such a place.
    /// </summary>
    /// <param name="spelt">The place as it is spelt.</param>
    /// <param name="named">The words that name it: <see cref="Naming"/>'s, or what a value that is no text is.</param>
    /// <param name="why">Why no reader can tell it.</param>
    /// <param name="what">What it holds, or what names it, that cannot be hidden.</param>
    public UnplacedPlace Unplaced(string spelt, string named, string why, string what)
        => new(spelt, PlatformPaths.Untold(named, why, $"{what} there cannot be hidden"), Remedy);

    /// <summary>
    /// The home this tool reads: off Windows <c>HOME</c>, else the account's, as the runtime reads it; on Windows the
    /// account's profile folder, which no variable moves.
    /// </summary>
    /// <param name="windows">Whether it is read on Windows.</param>
    public static PlaceNamer Home(bool windows)
        => windows
            ? new("the home is", "move the account's profile folder to", PlatformPaths.WholePlace(windows, directory: false))
            : new("the home is", "set HOME to", PlatformPaths.WholePlace(windows, directory: false), " before this tool starts, or unset it so the account's home is read");

    /// <summary>A variable of this process's environment, which every child inherits: set before the tool starts, or unset - an entry of a list set, or removed.</summary>
    /// <param name="name">The variable.</param>
    /// <param name="listed">Whether its value is a list, each entry a place.</param>
    /// <param name="windows">Whether it is read on Windows.</param>
    public static PlaceNamer Variable(string name, bool listed, bool windows)
        => listed
            ? new($"{name} names", $"set each entry of {name} to", PlatformPaths.WholePlace(windows, directory: false), " before this tool starts, or remove that entry")
            : new($"{name} names", $"set {name} to", PlatformPaths.WholePlace(windows, directory: false), " before this tool starts, or unset it");

    /// <summary>The slot's value under <paramref name="name"/>, which the claude-code client's launches read.</summary>
    /// <param name="name">The value's name in the slot.</param>
    /// <param name="windows">Whether it is read on Windows.</param>
    public static PlaceNamer Slot(string name, bool windows)
        => new($"the slot's {name} names", $"set the slot's {name} to", PlatformPaths.WholePlace(windows, directory: false), ", or remove it from the slot");

    /// <summary>
    /// The folder Windows keeps for <paramref name="variable"/>'s place - the account's roaming application data
    /// (<see cref="SystemKept.RoamingApplicationData"/>) - which no variable moves.
    /// </summary>
    /// <param name="variable">The variable it is the folder of.</param>
    public static PlaceNamer SystemFolder(string variable)
        => new($"the folder the system keeps for {variable} is", "move the account's roaming application data folder to", PlatformPaths.WholePlace(windows: true, directory: false));

    /// <summary>
    /// A registry value, <paramref name="name"/> in <paramref name="where"/>, which no variable moves: set to a string, or
    /// deleted.
    /// </summary>
    /// <param name="name">The value's name.</param>
    /// <param name="where">The key it is in, as the machine's hives show it.</param>
    public static PlaceNamer Registry(string name, string where)
        => new($"{name} in {where} names", $"set {name} in {where} to a string naming", PlatformPaths.WholePlace(windows: true, directory: false), ", or delete it");

    /// <summary>What a value a reader takes through the system's ANSI code page is to be spelt in.</summary>
    private const string InAnsi = "in characters the system's ANSI code page holds";
}
