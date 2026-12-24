using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// The places a user keeps credentials in outside the tool's slots: the declared list, pinned, and the places it leaves
/// out with why; each place whole on this machine - in the home, where a variable moves it, the Windows ones on Windows
/// alone - and those <c>agentPolicy.hiddenPlaces</c> adds after them; and the key's refusals, said where the configuration
/// is read.
/// </summary>
public sealed class UserCredentialsTests
{
    /// <summary>What the door says, after an entry, of one Windows reads as another place.</summary>
    private const string ReadAsAnother = "names a place Windows reads as another wherever it is read whole - a last name ending in a dot or a space, which the separator after it keeps, written or added by every program reading it as a directory: name a place whose names Windows keeps as they are spelt";

    /// <summary>
    /// The declared list is pinned whole - each place, what it holds, whether it is a directory, the files it leaves read,
    /// the one system it is on and whether its variable names a list - so a change in it is a change someone made; each
    /// place it leaves out says what a build reads there, each variable that reads a place in the home where it names
    /// none says what reads it there, each registry value a place begins with says its key, its 32-bit view's and its
    /// reader, and each variable whose every reader reads a value beginning ~/ in the home says which readers read it how and
    /// the one system it is not read so on.
    /// </summary>
    [Fact]
    public void TheDeclaredList_IsPinned_AndEachPlaceLeftOutSaysWhatABuildReadsThere()
    {
        Assert.Equal(
            [
                "~/.ssh|ssh's keys|dir|known_hosts,config||",
                "~/.aws|AWS's credentials and sign-in caches|dir|||",
                "$AWS_SHARED_CREDENTIALS_FILE|AWS's credentials and sign-in caches|file|||",
                "$AWS_CONFIG_FILE|AWS's credentials and sign-in caches|file|||",
                "~/.azure|Azure's sign-in tokens|dir|||",
                "$AZURE_CONFIG_DIR|Azure's sign-in tokens|dir|||",
                "$XDG_CONFIG_HOME/gh|gh's login|dir|||",
                "$GH_CONFIG_DIR|gh's login|dir|||",
                "%APPDATA%/GitHub CLI|gh's login|dir||Windows|",
                "~/.kube|Kubernetes' cluster credentials|dir|||",
                "$KUBECONFIG|Kubernetes' cluster credentials|file|||listed",
                "~/.docker/config.json|Docker's registry logins|file|||",
                "$DOCKER_CONFIG/config.json|Docker's registry logins|file|||",
                "~/.netrc|the logins curl and git read|file|||",
                "~/_netrc|the logins curl and git read|file||Windows|",
                "~/.git-credentials|git's credential store|file|||",
                "$XDG_CONFIG_HOME/git/credentials|git's credential store|file|||",
                "~/.gnupg/private-keys-v1.d|GnuPG's private keys|dir|||",
                "~/.gnupg/secring.gpg|GnuPG's private keys|file|||",
                "$GNUPGHOME/private-keys-v1.d|GnuPG's private keys|dir|||",
                "$GNUPGHOME/secring.gpg|GnuPG's private keys|file|||",
                "<HomeDir>/private-keys-v1.d|GnuPG's private keys|dir||Windows|",
                "<HomeDir>/secring.gpg|GnuPG's private keys|file||Windows|",
                "%APPDATA%/gnupg/private-keys-v1.d|GnuPG's private keys|dir||Windows|",
                "%APPDATA%/gnupg/secring.gpg|GnuPG's private keys|file||Windows|",
                "~/.config/gcloud|Google Cloud's credentials|dir|||",
                "$CLOUDSDK_CONFIG|Google Cloud's credentials|dir|||",
                "%APPDATA%/gcloud|Google Cloud's credentials|dir||Windows|",
                "~/.npmrc|npm's tokens|file|||",
                "$NPM_CONFIG_USERCONFIG|npm's tokens|file|||",
                "$npm_config_userconfig|npm's tokens|file|||",
                "~/.pypirc|PyPI's upload tokens|file|||",
                "~/.cargo/credentials.toml|Cargo's registry tokens|file|||",
                "~/.cargo/credentials|Cargo's registry tokens|file|||",
                "$CARGO_HOME/credentials.toml|Cargo's registry tokens|file|||",
                "$CARGO_HOME/credentials|Cargo's registry tokens|file|||",
                "~/.m2/settings-security.xml|Maven's master password|file|||",
                "~/.gradle/gradle.properties|Gradle's properties with their publishing and signing credentials|file|||",
                "$GRADLE_USER_HOME/gradle.properties|Gradle's properties with their publishing and signing credentials|file|||",
            ],
            UserCredentials.Declared.Select(place => string.Join('|', place.Spelled, place.Holds, place.Directory ? "dir" : "file", string.Join(',', place.Readable), place.Only?.ToString() ?? string.Empty, place.Listed ? "listed" : string.Empty)));
        Assert.Equal(
            [
                new LeftOutPlace("~/.nuget/NuGet/NuGet.Config", "every restore reads its package sources there and refuses one it cannot read"),
                new LeftOutPlace("%APPDATA%/NuGet/NuGet.Config", "every restore reads its package sources there and refuses one it cannot read"),
                new LeftOutPlace("~/.m2/settings.xml", "every Maven build reads its mirrors and repositories there and refuses one it cannot read"),
            ],
            UserCredentials.LeftOut);
        Assert.Equal(
            [
                ("$XDG_CONFIG_HOME", "XDG_CONFIG_HOME", ".config", "git and gh read the place it names, a relative one from wherever each starts", false),
                ("%APPDATA%", "APPDATA", "AppData|Roaming", "gh reads the place it names, a relative one from wherever it starts, as Google Cloud's CLI may, and GnuPG may take the folder the system keeps for it whatever it names, so that folder is hidden too", true),
            ],
            UserCredentials.FallingBack.Select(variable => (variable.Head, variable.Variable, string.Join('|', variable.InHome), variable.Why, variable.Roaming)));

        // Each falls back for a declared place it heads, and every declared place a variable heads that reads a place in the
        // home where it names none is one of them: no entry is inert, none missed.
        Assert.All(UserCredentials.FallingBack, variable => Assert.Contains(UserCredentials.Declared, place => place.Spelled.StartsWith(variable.Head + "/", StringComparison.Ordinal)));
        Assert.Equal(
            [
                new RegistryHeldPlace("HomeDir", @"Software\GNU\GnuPG", "GnuPG reads it where GNUPGHOME names none, before the folder the system keeps for APPDATA"),
            ],
            UserCredentials.RegistryHeld);
        Assert.Equal(
            (@"HKEY_CURRENT_USER\Software\GNU\GnuPG", @"HKEY_LOCAL_MACHINE\Software\GNU\GnuPG", @"HKEY_LOCAL_MACHINE\Software\WOW6432Node\GNU\GnuPG"),
            (UserCredentials.RegistryHeld[0].InUserHive, UserCredentials.RegistryHeld[0].InMachineHive, UserCredentials.RegistryHeld[0].InMachineHive32));
        Assert.Equal(["$GNUPGHOME", "<HomeDir>"], UserCredentials.GnuPGReadsOnWindows);
        Assert.All(UserCredentials.GnuPGReadsOnWindows, head => Assert.Contains(UserCredentials.Declared, place => place.Spelled.StartsWith(head + "/", StringComparison.Ordinal)));
        Assert.All(UserCredentials.RegistryHeld, held => Assert.Contains(UserCredentials.Declared, place => place.Spelled.StartsWith(held.Head + "/", StringComparison.Ordinal)));
        Assert.Equal(
            [
                new HomeShorthandVariable("GNUPGHOME", "GnuPG reads it in the home - HOME, else the account's - but on Windows only where HOME names one") { NotOn = PlatformId.Windows },
            ],
            UserCredentials.HomeShorthandReaders);
    }

    /// <summary>
    /// Off Windows each declared place is whole in the home - ssh's directory with its known_hosts and config left read -
    /// the configuration directory where XDG_CONFIG_HOME names it and in the home, and each place a tool's own variable moves its own to
    /// beside the home's, each entry of a list; a variable, or an entry of a list, that names no whole path is a place no
    /// reader can tell, handed as it is spelt with why naming the variable, never left out; none of Windows' own places is
    /// among them.
    /// </summary>
    [Fact]
    public void OffWindows_EachDeclaredPlace_IsWholeInTheHome_AndWhereAToolsVariableMovesIt()
    {
        // Places of Linux, read alike on every machine: none of them needs to be there.
        const string HomePath = "/home/u";
        static string Home(params string[] parts) => string.Join('/', [HomePath, .. parts]);
        static string Elsewhere(params string[] parts) => string.Join('/', ["/srv/elsewhere", .. parts]);
        const string KubeWhy = "KUBECONFIG names 'relative', which is no whole path, read from wherever each program reading it starts, so Kubernetes' cluster credentials there cannot be hidden";
        const string DockerWhy = "DOCKER_CONFIG names 'not-whole', which is no whole path, read from wherever each program reading it starts, so Docker's registry logins there cannot be hidden";
        var variables = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["XDG_CONFIG_HOME"] = Elsewhere("config"),
            ["GNUPGHOME"] = Elsewhere("gnupg"),
            ["KUBECONFIG"] = string.Join(':', Elsewhere("k1"), "relative", Elsewhere("k2")),
            ["DOCKER_CONFIG"] = "not-whole",
        };

        var places = UserCredentials.Of(new HarnessConfig(), HomePath, PlatformId.Linux, name => variables.GetValueOrDefault(name), new SystemKept(null));

        Assert.Equal(
            [
                (Home(".ssh"), true, string.Join('|', Home(".ssh", "known_hosts"), Home(".ssh", "config"))),
                (Home(".aws"), true, string.Empty),
                (Home(".azure"), true, string.Empty),
                (Elsewhere("config", "gh"), true, string.Empty),
                (Home(".config", "gh"), true, string.Empty),
                (Home(".kube"), true, string.Empty),
                (Elsewhere("k1"), false, string.Empty),
                ("relative", null, KubeWhy),
                (Elsewhere("k2"), false, string.Empty),
                (Home(".docker", "config.json"), false, string.Empty),
                ("not-whole/config.json", null, DockerWhy),
                (Home(".netrc"), false, string.Empty),
                (Home(".git-credentials"), false, string.Empty),
                (Elsewhere("config", "git", "credentials"), false, string.Empty),
                (Home(".config", "git", "credentials"), false, string.Empty),
                (Home(".gnupg", "private-keys-v1.d"), true, string.Empty),
                (Home(".gnupg", "secring.gpg"), false, string.Empty),
                (Elsewhere("gnupg", "private-keys-v1.d"), true, string.Empty),
                (Elsewhere("gnupg", "secring.gpg"), false, string.Empty),
                (Home(".config", "gcloud"), true, string.Empty),
                (Home(".npmrc"), false, string.Empty),
                (Home(".pypirc"), false, string.Empty),
                (Home(".cargo", "credentials.toml"), false, string.Empty),
                (Home(".cargo", "credentials"), false, string.Empty),
                (Home(".m2", "settings-security.xml"), false, string.Empty),
                (Home(".gradle", "gradle.properties"), false, string.Empty),
            ],
            places.Select(place => place is HiddenPlace placed ? (placed.Path, (bool?)placed.Directory, (string?)string.Join('|', placed.Readable)) : Said(place)));
    }

    /// <summary>
    /// Every place hidden where no variable is set is hidden still where any of the variables, or all of them, name another: a
    /// login of before the variable, or of a shell without it, is there still. Red where XDG_CONFIG_HOME, and APPDATA, moved what is
    /// hidden instead of adding to it. And no variable's place is declared with none in the home, which a reader takes without it.
    /// </summary>
    /// <param name="platform">The system.</param>
    /// <param name="home">The home there.</param>
    /// <param name="elsewhere">What each variable names.</param>
    [Theory]
    [InlineData(PlatformId.Linux, "/home/u", "/srv/elsewhere")]
    [InlineData(PlatformId.MacOs, "/Users/u", "/Volumes/elsewhere")]
    [InlineData(PlatformId.Windows, @"C:\Users\u", @"D:\elsewhere")]
    public void APlaceHiddenWithNoVariable_IsHiddenWhateverOneNames(PlatformId platform, string home, string elsewhere)
    {
        var heads = UserCredentials.Declared
            .Where(place => place.Only is null || place.Only == platform)
            .Select(place => place.Spelled.Split('/')[0])
            .Where(head => head[0] is '$' or '%')
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.True(heads.Count >= 12, string.Join(' ', heads));

        IReadOnlyList<ReadPlace> With(params string[] set)
            => UserCredentials.Of(new HarnessConfig(), home, platform, name => set.Contains(name) ? elsewhere : null, new SystemKept(null));

        var without = With();

        foreach (var set in heads.Select(head => new[] { head.Trim('$', '%') }).Append([.. heads.Select(head => head.Trim('$', '%'))]))
        {
            var with = With(set);

            Assert.Empty(without.Select(Said).Except(with.Select(Said)));
            Assert.Contains(with, place => Said(place).Text.StartsWith(elsewhere, StringComparison.Ordinal));
        }

        Assert.All(
            UserCredentials.Declared.Where(place => place.Spelled[0] == '$'),
            moved => Assert.Contains(UserCredentials.Declared, place => place.Holds == moved.Holds && (place.Spelled[0] == '~' || UserCredentials.FallingBack.Any(variable => place.Spelled.StartsWith(variable.Head + "/", StringComparison.Ordinal)))));
    }

    /// <summary>
    /// A variable of the fallback list the system keeps a folder of its own for has its places in that folder too, after
    /// the variable's and the home's - for GnuPG may take the system's whatever APPDATA names - each once; none there where the system keeps none or answers empty.
    /// </summary>
    [Fact]
    public void AFallbackVariablesPlaces_AreInTheFolderTheSystemKeepsForItToo()
    {
        // Places of Windows, read alike on every machine: none of them needs to be there.
        const string Home = @"C:\Users\u";
        const string Named = @"D:\named";
        const string KeptFolder = @"E:\kept";
        const string Roaming = @"C:\Users\u\AppData\Roaming";
        string[] below = ["GitHub CLI", @"gnupg\private-keys-v1.d", @"gnupg\secring.gpg", "gcloud"];

        IEnumerable<string> AppDatas(string? variable, SystemKept system)
            => UserCredentials.Of(new HarnessConfig(), Home, PlatformId.Windows, name => name == "APPDATA" ? variable : null, system)
                .Select(place => Said(place).Text)
                .Where(path => new[] { Named, KeptFolder, Roaming }.Any(root => path.StartsWith(root + '\\', StringComparison.Ordinal)));

        IEnumerable<string> Each(params string[] roots) => below.SelectMany(name => roots.Select(root => $@"{root}\{name}"));

        var kept = new SystemKept(KeptFolder);

        Assert.Equal(Each(Named, Roaming, KeptFolder), AppDatas(Named, kept));
        Assert.Equal(Each(Roaming, KeptFolder), AppDatas(null, kept));
        Assert.Equal(Each(KeptFolder, Roaming), AppDatas(KeptFolder, kept));
        Assert.Equal(Each(Named, Roaming), AppDatas(Named, new SystemKept(null)));
        Assert.Equal(Each(Named, Roaming), AppDatas(Named, new SystemKept(string.Empty)));
        Assert.Empty(UserCredentials.Of(new HarnessConfig(), Home, PlatformId.Windows, name => name == "APPDATA" ? Named : null, new SystemKept(string.Empty)).OfType<UnplacedPlace>());
    }

    /// <summary>
    /// A value that is no whole path is a place no reader can tell whatever variable names it - one of the fallback list's
    /// too, for git and gh read it from wherever each starts - handed as it is spelt with why naming the variable, so every
    /// launch and execution that would hide it is refused; a variable of the fallback list has its place in the home too,
    /// whatever it names, any other none.
    /// </summary>
    [Fact]
    public void AVariableThatNamesNoWholePath_IsUnplaced_NamingIt_AndOneOfTheFallbackListThatNamesNoneReadsItsPlaceInTheHome()
    {
        // A home of Windows, read alike on every machine: none of its places needs to be there.
        const string Home = @"C:\Users\u";
        const string NoWholePath = "which is no whole path, read from wherever each program reading it starts";
        var relative = new Dictionary<string, string>(StringComparer.Ordinal) { ["XDG_CONFIG_HOME"] = "config", ["APPDATA"] = "roaming", ["GH_CONFIG_DIR"] = "gh" };
        var empty = new Dictionary<string, string>(StringComparer.Ordinal) { ["XDG_CONFIG_HOME"] = string.Empty, ["APPDATA"] = string.Empty, ["GH_CONFIG_DIR"] = string.Empty };

        IReadOnlyList<ReadPlace> PlacesOf(Dictionary<string, string> variables)
            => UserCredentials.Of(new HarnessConfig(), Home, PlatformId.Windows, name => variables.GetValueOrDefault(name), new SystemKept(null));

        static IEnumerable<(string, string?)> Gh(IReadOnlyList<ReadPlace> places)
            => places.Select(Said).Where(place => place.Text.EndsWith("gh", StringComparison.Ordinal) || place.Text.EndsWith("GitHub CLI", StringComparison.Ordinal)).Select(place => (place.Text, place.Why));

        var named = PlacesOf(relative);

        Assert.Equal(
            [
                (@"config\gh", $"XDG_CONFIG_HOME names 'config', {NoWholePath}, so gh's login there cannot be hidden"),
                ($@"{Home}\.config\gh", null),
                ("gh", $"GH_CONFIG_DIR names 'gh', {NoWholePath}, so gh's login there cannot be hidden"),
                (@"roaming\GitHub CLI", $"APPDATA names 'roaming', {NoWholePath}, so gh's login there cannot be hidden"),
                ($@"{Home}\AppData\Roaming\GitHub CLI", null),
            ],
            Gh(named));
        Assert.Equal($"XDG_CONFIG_HOME names 'config', {NoWholePath}, so gh's login there cannot be hidden", named.OfType<UnplacedPlace>().First().Why);
        Assert.Equal(
            [($@"{Home}\.config\gh", (string?)null), ($@"{Home}\AppData\Roaming\GitHub CLI", null)],
            Gh(PlacesOf(empty)));
    }

    /// <summary>
    /// A variable naming a drive's letter and colon alone names, with a name joined after it, that name in whatever
    /// directory is current on the drive for the program reading it - Go's filepath.Join and Python's ntpath.join, which gh
    /// and gcloud join APPDATA's names by, add no separator after the colon - so it is no whole path: refused naming the
    /// variable, never hidden at the drive's root, which neither reader opens.
    /// </summary>
    [Fact]
    public void AVariableNamingADriveAlone_NamesItsNamesInThatDrivesCurrentDirectory_AndIsRefused()
    {
        const string NoWholePath = "which is no whole path, read from wherever each program reading it starts";

        // The places APPDATA names that gh and gcloud read - never the home's own ~/.config/gcloud, which every system declares.
        var places = UserCredentials.Of(new HarnessConfig(), @"C:\Users\u", PlatformId.Windows, name => name == "APPDATA" ? "D:" : null, new SystemKept(null))
            .Select(Said)
            .Where(place => place.Text.StartsWith("D:", StringComparison.Ordinal)
                && (place.Text.EndsWith("GitHub CLI", StringComparison.Ordinal) || place.Text.EndsWith("gcloud", StringComparison.Ordinal)));

        Assert.Equal(
            [
                ("D:GitHub CLI", (bool?)null, $"APPDATA names 'D:', {NoWholePath}, so gh's login there cannot be hidden"),
                ("D:gcloud", (bool?)null, $"APPDATA names 'D:', {NoWholePath}, so Google Cloud's credentials there cannot be hidden"),
            ],
            places);
    }

    /// <summary>
    /// A value beginning ~/ is read in the home only where every reader of its variable reads it so - GNUPGHOME's,
    /// off Windows, its names after ~/ joined to the home as the system the places are read on reads them, a backslash part
    /// of a name on Linux and macOS - and anywhere else is no whole path, a place no reader can tell naming the variable: GNUPGHOME's on
    /// Windows, where GnuPG reads it so only where HOME names one; AWS's and npm's, some of whose readers read it as it is
    /// spelt; and that of a variable whose readers no one checked.
    /// </summary>
    [Fact]
    public void AValueBeginningTheHomesShorthand_IsReadInTheHome_OnlyWhereEveryReaderCheckedReadsItSo()
    {
        // Homes of each system's own family, read alike on every machine: none of their places needs to be there.
        const string NoWholePath = "which is no whole path, read from wherever each program reading it starts";
        const string Keys = "/home/u/keys";

        IEnumerable<(string, bool?, string?)> Read(PlatformId platform, string gnupgHome)
        {
            var variables = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AWS_SHARED_CREDENTIALS_FILE"] = "~/.aws/work",
                ["AWS_CONFIG_FILE"] = "~/.aws/work-config",
                ["KUBECONFIG"] = "~/.kube/work",
                ["GNUPGHOME"] = gnupgHome,
                ["NPM_CONFIG_USERCONFIG"] = "~/.npmrc-work",
                ["npm_config_userconfig"] = "~/.npmrc-other",
            };

            return UserCredentials.Of(new HarnessConfig(), platform == PlatformId.Windows ? @"C:\Users\u" : "/home/u", platform, name => variables.GetValueOrDefault(name), new SystemKept(null))
                .Select(Said)
                .Where(place => place.Text.StartsWith('~') || place.Text.StartsWith(Keys, StringComparison.Ordinal));
        }

        static (string, bool?, string?) Refused(string variable, string value, string holds)
            => (value, null, $"{variable} names '{value}', {NoWholePath}, so {holds} there cannot be hidden");

        (string, bool?, string?)[] InHome(string gnupgHome) =>
        [
            Refused("AWS_SHARED_CREDENTIALS_FILE", "~/.aws/work", "AWS's credentials and sign-in caches"),
            Refused("AWS_CONFIG_FILE", "~/.aws/work-config", "AWS's credentials and sign-in caches"),
            Refused("KUBECONFIG", "~/.kube/work", "Kubernetes' cluster credentials"),
            (gnupgHome + "/private-keys-v1.d", true, null),
            (gnupgHome + "/secring.gpg", false, null),
            Refused("NPM_CONFIG_USERCONFIG", "~/.npmrc-work", "npm's tokens"),
            Refused("npm_config_userconfig", "~/.npmrc-other", "npm's tokens"),
        ];

        // Linux and macOS read a backslash as part of a name, as GnuPG there reads it.
        Assert.Equal(InHome(Keys), Read(PlatformId.Linux, "~/keys"));
        Assert.Equal(InHome(Keys), Read(PlatformId.MacOs, "~/keys"));
        Assert.Equal(InHome(Keys + @"\inner"), Read(PlatformId.Linux, @"~/keys\inner"));

        var gnupg = $"GNUPGHOME names '~/keys', {NoWholePath}, so GnuPG's private keys there cannot be hidden";
        Assert.Equal(
            [
                Refused("AWS_SHARED_CREDENTIALS_FILE", "~/.aws/work", "AWS's credentials and sign-in caches"),
                Refused("AWS_CONFIG_FILE", "~/.aws/work-config", "AWS's credentials and sign-in caches"),
                Refused("KUBECONFIG", "~/.kube/work", "Kubernetes' cluster credentials"),
                (@"~/keys\private-keys-v1.d", null, gnupg),
                (@"~/keys\secring.gpg", null, gnupg),
                Refused("NPM_CONFIG_USERCONFIG", "~/.npmrc-work", "npm's tokens"),
                Refused("npm_config_userconfig", "~/.npmrc-other", "npm's tokens"),
            ],
            Read(PlatformId.Windows, "~/keys"));
    }

    /// <summary>
    /// A place's names are joined, a list of places split, and each read whole or said, as the system the platform answers
    /// for reads them, whichever system runs the test: under a Linux home ssh's directory and the files left read in it after
    /// a <c>/</c>, under a Windows home after a backslash, a list split at <c>:</c> or <c>;</c>; and a home of the other
    /// system's - no whole path to this one, whichever system reads it - is said as no whole path, never as a device.
    /// </summary>
    [Theory]
    [InlineData(PlatformId.Linux, "/home/u", "/home/u/.ssh", "/k1:/k2", @"C:\Users\u", @"C:\Users\u/.ssh")]
    [InlineData(PlatformId.MacOs, "/Users/u", "/Users/u/.ssh", "/k1:/k2", @"C:\Users\u", @"C:\Users\u/.ssh")]
    [InlineData(PlatformId.Windows, @"C:\Users\u", @"C:\Users\u\.ssh", @"C:\k1;C:\k2", "/home/u", @"/home/u\.ssh")]
    public void APlacesNames_AreJoinedSplitAndReadWhole_AsThePlatformsSystemReadsThem(PlatformId platform, string home, string ssh, string listed, string otherHome, string otherSsh)
    {
        var separator = platform == PlatformId.Windows ? @"\" : "/";
        var places = UserCredentials.Of(new HarnessConfig(), home, platform, name => name == "KUBECONFIG" ? listed : null, new SystemKept(null));
        var other = UserCredentials.Of(new HarnessConfig(), otherHome, platform, _ => null, new SystemKept(null));

        var keys = Assert.Single(places.OfType<HiddenPlace>(), place => place.Path == ssh);
        Assert.Equal([$"{ssh}{separator}known_hosts", $"{ssh}{separator}config"], keys.Readable);
        Assert.Equal(
            [.. listed.Split(platform == PlatformId.Windows ? ';' : ':')],
            places.OfType<HiddenPlace>().Select(place => place.Path).Where(path => path.EndsWith("k1", StringComparison.Ordinal) || path.EndsWith("k2", StringComparison.Ordinal)));
        Assert.Equal(
            (otherSsh, (bool?)null, $"the home is '{otherHome}', which is no whole path, read from wherever each program reading it starts, so ssh's keys there cannot be hidden"),
            Said(other.First(place => Said(place).Text == otherSsh)));
    }

    /// <summary>
    /// On Windows its own places are added - gh's, GnuPG's and Google Cloud's under APPDATA, or AppData\Roaming in the home
    /// where it names none, and _netrc beside .netrc - and the configuration directory is the home's own where
    /// XDG_CONFIG_HOME names none.
    /// </summary>
    [Fact]
    public void OnWindows_ItsOwnPlacesAreAdded_UnderAppDataOrTheHomesRoamingDirectory()
    {
        using var home = new TempDirectory();
        using var appData = new TempDirectory();

        // Read for Windows on whichever system runs this, so joined as Windows joins a name: by a backslash.
        var roaming = $@"{home.Path}\AppData\Roaming";
        var netrc = $@"{home.Path}\_netrc";

        var named = UserCredentials.Of(new HarnessConfig(), home.Path, PlatformId.Windows, name => name == "APPDATA" ? appData.Path : null, new SystemKept(null)).Select(place => Said(place).Text).ToList();
        var unnamed = UserCredentials.Of(new HarnessConfig(), home.Path, PlatformId.Windows, _ => null, new SystemKept(null)).Select(place => Said(place).Text).ToList();

        foreach (var (places, root) in new[] { (named, appData.Path), (unnamed, roaming) })
        {
            Assert.Equal(
                [
                    $@"{root}\GitHub CLI",
                    netrc,
                    $@"{root}\gnupg\private-keys-v1.d",
                    $@"{root}\gnupg\secring.gpg",
                    $@"{root}\gcloud",
                ],
                places.Where(place => place.StartsWith(root + @"\", StringComparison.Ordinal) || place == netrc));
            Assert.Contains($@"{home.Path}\.config\gh", places);
        }

        // Read for macOS, none of them is there, by any separator: no name below the home is AppData or _netrc.
        Assert.DoesNotContain(
            UserCredentials.Of(new HarnessConfig(), home.Path, PlatformId.MacOs, _ => null, new SystemKept(null)).Select(place => Said(place).Text),
            place => place.StartsWith(home.Path, StringComparison.Ordinal)
                && (place[home.Path.Length..].Contains("AppData", StringComparison.Ordinal) || place.EndsWith("_netrc", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The places agentPolicy.hiddenPlaces names are added after the declared ones, never taking one away: under ~/ in the
    /// home, a backslash separating its names there on every system, as config.json is one file every system reads; a
    /// whole path as it is, a directory where it ends with a separator, either kind, else a file; one whole on another
    /// system alone is none of this machine's.
    /// </summary>
    [Fact]
    public void TheConfiguredPlaces_AreAddedAfterTheDeclaredOnes_NeverTakingOneAway()
    {
        using var home = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var other = OperatingSystem.IsWindows() ? "/etc/vault/token" : @"C:\vault\token";
        var config = new HarnessConfig { AgentPolicy = new AgentPolicyConfig { HiddenPlaces = ["~/.vault-token", "~/.config/sops/", @"~/.vault\keys\", elsewhere.Path + Path.DirectorySeparatorChar, Path.Combine(elsewhere.Path, "token"), other] } };

        var system = new HostPlatform().Current;
        var places = UserCredentials.Of(config, home.Path, system, _ => null, new SystemKept(null)).Select(Said).ToList();
        var declared = UserCredentials.Of(new HarnessConfig(), home.Path, system, _ => null, new SystemKept(null)).Select(Said).ToList();

        Assert.Equal(declared, places.Take(declared.Count));
        Assert.Equal(
            [
                (Path.Combine(home.Path, ".vault-token"), false),
                (Path.Combine(home.Path, ".config", "sops"), true),
                (Path.Combine(home.Path, ".vault", "keys"), true),
                (elsewhere.Path, true),
                (Path.Combine(elsewhere.Path, "token"), false),
            ],
            places.Skip(declared.Count).Select(place => (place.Text, place.Directory)));
    }

    /// <summary>
    /// Each place is held once, by which place it is: two spellings of one in another letter case are one place on Windows
    /// alone, whose isolation keeps a place by its name in any case; on macOS and Linux both are kept, for a case-sensitive
    /// volume, or a Linux directory, holds them as two, and taking them for one would leave one unhidden. A place no reader
    /// can tell is held once by its text, by the same rule.
    /// </summary>
    [Theory]
    [InlineData(PlatformId.Windows, 1)]
    [InlineData(PlatformId.MacOs, 2)]
    [InlineData(PlatformId.Linux, 2)]
    public void EachPlace_IsHeldOnce_TwoSpellingsOfItOneOnWindowsAlone(PlatformId platform, int kept)
    {
        // A home of the platform's own system, read alike on every machine: none of its places needs to be there.
        var home = platform == PlatformId.Windows ? @"C:\Users\u" : "/home/u";
        var separator = platform == PlatformId.Windows ? '\\' : '/';
        var config = new HarnessConfig { AgentPolicy = new AgentPolicyConfig { HiddenPlaces = ["~/.vault-token", "~/.VAULT-TOKEN", "~/.vault-token"] } };

        Assert.Equal(
            new[] { new UnplacedPlace("tokens", "one", "set it"), new UnplacedPlace("TOKENS", "two", "set it") }.Take(kept),
            ReadPlace.EachOnce([new UnplacedPlace("tokens", "one", "set it"), new UnplacedPlace("TOKENS", "two", "set it"), new UnplacedPlace("tokens", "three", "set it")], platform));

        var places = UserCredentials.Of(config, home, platform, _ => null, new SystemKept(null));
        var declared = UserCredentials.Of(new HarnessConfig(), home, platform, _ => null, new SystemKept(null));

        Assert.Equal(new[] { $"{home}{separator}.vault-token", $"{home}{separator}.VAULT-TOKEN" }.Take(kept), places.Skip(declared.Count).Select(place => place.Identity));
    }

    /// <summary>
    /// On Windows a configured place by a device's prefix, by either separator, is handed on as the place on a drive or a
    /// share it names, so the words policy, the isolation and Claude Code's own rules each read that one place.
    /// </summary>
    [Fact]
    public void OnWindows_AConfiguredPlaceByADevicesPrefix_IsThePlaceOnTheDriveOrTheShareItNames()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a device prefix.");

        using var home = new TempDirectory();
        var config = new HarnessConfig
        {
            AgentPolicy = new AgentPolicyConfig { HiddenPlaces = [@"\\.\C:\secrets\token", "//./C:/secrets/", @"\\.\UNC\machine.invalid\share\token"] },
        };

        var places = UserCredentials.Of(config, home.Path, PlatformId.Windows, _ => null, new SystemKept(null));
        var declared = UserCredentials.Of(new HarnessConfig(), home.Path, PlatformId.Windows, _ => null, new SystemKept(null));

        Assert.Equal(
            [(@"C:\secrets\token", false), (@"C:\secrets", true), (@"\\machine.invalid\share\token", false)],
            places.Skip(declared.Count).Select(Said).Select(place => (place.Text, place.Directory)));
    }

    /// <summary>
    /// On Windows a configured file is made whole as Windows opens it, its last name trimmed of its dot, and a configured
    /// directory as every program reading what it holds reaches it, a name joined after its last: 'key.' is the file 'key',
    /// 'gh.\' the directory 'gh' - each an entry the door lets through, read the same as a file and as a directory.
    /// </summary>
    [Fact]
    public void OnWindows_AConfiguredFile_IsReadAsWindowsOpensIt_AndADirectoryAsANameJoinedAfterItsLast()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows trims a name's dots and spaces.");

        using var home = new TempDirectory();
        var config = new HarnessConfig { AgentPolicy = new AgentPolicyConfig { HiddenPlaces = [@"C:\secrets\key.", @"C:\secrets\gh.\"] } };

        var places = UserCredentials.Of(config, home.Path, PlatformId.Windows, _ => null, new SystemKept(null));
        var declared = UserCredentials.Of(new HarnessConfig(), home.Path, PlatformId.Windows, _ => null, new SystemKept(null));

        Assert.Equal(
            [(@"C:\secrets\key", false), (@"C:\secrets\gh", true)],
            places.Skip(declared.Count).Select(Said).Select(place => (place.Text, place.Directory)));
    }

    /// <summary>
    /// On Windows a place a tool's variable names by a device's prefix is the place on the drive or the share it names, as
    /// one configured is; one it names on a device that is no drive and no share is handed as it is spelt, no reader able to
    /// tell it, with why in words that name the variable.
    /// </summary>
    [Fact]
    public void OnWindows_AVariablesPlaceByADevicesPrefix_IsThePlaceItNames_AndOneOnNoDriveNorShareIsUnplaced()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a device prefix.");

        using var home = new TempDirectory();
        const string Volume = @"\\?\Volume{00000000-0000-0000-0000-000000000000}\gnupg";
        const string Why = @"GNUPGHOME names '\\?\Volume{00000000-0000-0000-0000-000000000000}\gnupg', on a device that is no drive and no share, whose place its text cannot tell, so GnuPG's private keys there cannot be hidden";
        var variables = new Dictionary<string, string>(StringComparer.Ordinal) { ["CARGO_HOME"] = @"\\?\C:\x", ["GNUPGHOME"] = Volume };

        var places = UserCredentials.Of(new HarnessConfig(), home.Path, PlatformId.Windows, name => variables.GetValueOrDefault(name), new SystemKept(null));

        Assert.Equal(
            [
                (Volume + @"\private-keys-v1.d", null, Why),
                (Volume + @"\secring.gpg", null, Why),
                (@"C:\x\credentials.toml", false, (string?)null),
                (@"C:\x\credentials", false, (string?)null),
            ],
            places.Select(Said).Where(place => !place.Text.StartsWith(home.Path, StringComparison.Ordinal)));
    }

    /// <summary>
    /// On Windows a place a tool's variable names in a form Windows reads as another place wherever it is read whole - a
    /// last name ending in a space that only the separator after it keeps, which every reader handed it would trim to the
    /// directory above; a name after '\\?\', by which the tool reads it as spelt, that every reader handed it without that
    /// would trim - is handed as it is spelt, no reader able to tell it, with why in words that name the variable; one whose
    /// names Windows keeps, an inner name ending in a space among them, is the place it names.
    /// </summary>
    [Fact]
    public void OnWindows_AVariablesPlaceWindowsReadsAsAnother_IsUnplaced_NamingTheVariable()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows trims a name's dots and spaces.");

        using var home = new TempDirectory();
        const string Gh = @"C:\x\gh \";
        const string Cargo = @"\\?\C:\x.";
        const string GhWhy = @"GH_CONFIG_DIR names 'C:\x\gh \', which Windows reads as another place wherever it is read whole, so gh's login there cannot be hidden";
        const string CargoWhy = @"CARGO_HOME names '\\?\C:\x.', which Windows reads as another place wherever it is read whole, so Cargo's registry tokens there cannot be hidden";
        var variables = new Dictionary<string, string>(StringComparer.Ordinal) { ["GH_CONFIG_DIR"] = Gh, ["CARGO_HOME"] = Cargo, ["DOCKER_CONFIG"] = @"C:\y\docker " };

        var places = UserCredentials.Of(new HarnessConfig(), home.Path, PlatformId.Windows, name => variables.GetValueOrDefault(name), new SystemKept(null));

        Assert.Equal(
            [
                (Gh, null, GhWhy),
                (@"C:\y\docker \config.json", false, (string?)null),
                (Cargo + @"\credentials.toml", null, CargoWhy),
                (Cargo + @"\credentials", null, CargoWhy),
            ],
            places.Select(Said).Where(place => !place.Text.StartsWith(home.Path, StringComparison.Ordinal)));
    }

    /// <summary>
    /// On Windows a directory a tool's variable names is read as the tool reads it, a name joined after its last: one whose
    /// last name ends in a space or in two dots, which that join keeps and every reader handed it whole trims, is handed as
    /// it is spelt, no reader able to tell it, with why in words that name the variable; one ending in a single dot is the
    /// directory without it, as the tool reads it too; a file a variable names keeps its last name's reading, Windows
    /// opening it trimmed.
    /// </summary>
    [Fact]
    public void OnWindows_ADirectoryAVariableNames_IsReadAsItsToolReadsIt_ANameJoinedAfterItsLast()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows trims a name's dots and spaces.");

        using var home = new TempDirectory();
        const string Azure = @"C:\x\az ";
        const string Gcloud = @"C:\x\gcloud..";
        const string AzureWhy = @"AZURE_CONFIG_DIR names 'C:\x\az ', which Windows reads as another place wherever it is read whole, so Azure's sign-in tokens there cannot be hidden";
        const string GcloudWhy = @"CLOUDSDK_CONFIG names 'C:\x\gcloud..', which Windows reads as another place wherever it is read whole, so Google Cloud's credentials there cannot be hidden";
        var variables = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["AWS_SHARED_CREDENTIALS_FILE"] = @"C:\x\aws ",
            ["AZURE_CONFIG_DIR"] = Azure,
            ["GH_CONFIG_DIR"] = @"C:\x\gh.",
            ["CLOUDSDK_CONFIG"] = Gcloud,
        };

        var places = UserCredentials.Of(new HarnessConfig(), home.Path, PlatformId.Windows, name => variables.GetValueOrDefault(name), new SystemKept(null));

        Assert.Equal(
            [
                (@"C:\x\aws", false, (string?)null),
                (Azure, null, AzureWhy),
                (@"C:\x\gh", true, (string?)null),
                (Gcloud, null, GcloudWhy),
            ],
            places.Select(Said).Where(place => !place.Text.StartsWith(home.Path, StringComparison.Ordinal)));
    }

    /// <summary>
    /// agentPolicy.hiddenPlaces is refused given empty - leaving it out adds none - and each entry that names no one place
    /// from the root, a drive or the home, climbs with '..', holds a pattern, names a device that is no drive and no share -
    /// a volume by its number, a pipe, the object manager's own tree - whose place the words policy could not tell, or is a
    /// root or the home itself as each system makes it whole, its '.' parts read as nothing and its last part as Windows
    /// trims it of dots and spaces - a Windows root in every spelling it reads as whole, a share's and by a device's prefix
    /// too - or names a place Windows reads as another wherever it is read whole, a last name ending in a dot or a space that
    /// only the separator after it keeps ('~/.../' the home to every reader handed it, 'C:\ \' the drive, '/srv/x /' '\srv\x'
    /// on whichever drive Windows reads it) - an entry without a separator read as a directory too, for its text cannot tell
    /// which it names ('C:\secrets\token..', 'C:\secrets\vault..' and 'C:\secrets\vault ', whose last names a directory's
    /// reading keeps) - by its whole sentence; each whole place, under ~/ or from a root or a drive, by a device's prefix or
    /// not, reads, a last name Windows trims alike wherever it reads it, as a file and as a directory ('C:\secrets.',
    /// 'C:\secrets\token.') among them.
    /// </summary>
    [Fact]
    public void TheKey_IsRefusedGivenEmpty_AndEachEntryThatNamesNoOnePlace()
    {
        Assert.Empty(UserCredentials.Problems(null));
        Assert.Empty(UserCredentials.Problems(new AgentPolicyConfig()));
        Assert.Empty(UserCredentials.Problems(new AgentPolicyConfig
        {
            HiddenPlaces = ["~/.vault-token", "~/./.netrc", "~/x./", "/etc/secrets/", @"C:\secrets\token", @"C:\secrets.", @"C:\secrets\token.", @"C:\secrets\gh \hosts.yml", @"\\.\C:\secrets\token", @"\\.\C:\secrets.", @"\\.\UNC\machine.invalid\share\token"],
        }));
        Assert.Equal(
            ["agentPolicy.hiddenPlaces is given empty: leave the key out to hide no place but the declared ones"],
            UserCredentials.Problems(new AgentPolicyConfig { HiddenPlaces = [] }));
        Assert.Equal(
            [
                "agentPolicy.hiddenPlaces[0] 'secrets/token' is no whole path: name a place from the root, a drive or ~/",
                "agentPolicy.hiddenPlaces[1] '' is no whole path: name a place from the root, a drive or ~/",
                "agentPolicy.hiddenPlaces[2] '~vault' is no whole path: name a place from the root, a drive or ~/",
                "agentPolicy.hiddenPlaces[3] '~/../other/.netrc' climbs with '..': name the place itself",
                "agentPolicy.hiddenPlaces[4] '~/.config/*/token' holds a pattern, which names no one place: name each place whole",
                "agentPolicy.hiddenPlaces[5] '~/' is the home itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                "agentPolicy.hiddenPlaces[6] '/' is a root itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                @"agentPolicy.hiddenPlaces[7] 'C:\' is a root itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                @"agentPolicy.hiddenPlaces[8] '\\.\C:\' is a root itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                @"agentPolicy.hiddenPlaces[9] '\\machine.invalid\share' is a root itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                @"agentPolicy.hiddenPlaces[10] '\\.\pipe\secret' names a device that is no drive and no share, whose place its text cannot tell: name the place from a drive, a share or the root",
                "agentPolicy.hiddenPlaces[11] '//./GLOBALROOT/Device/HarddiskVolume3/secret' names a device that is no drive and no share, whose place its text cannot tell: name the place from a drive, a share or the root",
                @"agentPolicy.hiddenPlaces[12] '\\.\Volume{00000000-0000-0000-0000-000000000000}\secrets' names a device that is no drive and no share, whose place its text cannot tell: name the place from a drive, a share or the root",
                "agentPolicy.hiddenPlaces[13] '~/.' is the home itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                "agentPolicy.hiddenPlaces[14] '~/./' is the home itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                "agentPolicy.hiddenPlaces[15] '/.' is a root itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                @"agentPolicy.hiddenPlaces[16] 'C:\.' is a root itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                @"agentPolicy.hiddenPlaces[17] '\\.\C:\.' is a root itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                @"agentPolicy.hiddenPlaces[18] '\\machine.invalid\share\.' is a root itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                @"agentPolicy.hiddenPlaces[19] 'C:\ ' is a root itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                @"agentPolicy.hiddenPlaces[20] 'C:\...' is a root itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                @"agentPolicy.hiddenPlaces[21] '\\.\C:\...' is a root itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                @"agentPolicy.hiddenPlaces[22] '\\machine.invalid\share\ ' is a root itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                "agentPolicy.hiddenPlaces[23] '~/...' is the home itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                "agentPolicy.hiddenPlaces[24] '~/. ' is the home itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                @"agentPolicy.hiddenPlaces[25] '\\.\C:' is a root itself, which holds the trees an agent works in: name the places inside it that hold credentials",
                "agentPolicy.hiddenPlaces[26] '~/.../' " + ReadAsAnother,
                "agentPolicy.hiddenPlaces[27] '~/ /' " + ReadAsAnother,
                @"agentPolicy.hiddenPlaces[28] 'C:\ \' " + ReadAsAnother,
                @"agentPolicy.hiddenPlaces[29] '\\machine.invalid\share\ \' " + ReadAsAnother,
                @"agentPolicy.hiddenPlaces[30] 'C:\secrets\gh \' " + ReadAsAnother,
                @"agentPolicy.hiddenPlaces[31] '\\.\C:\secrets\a..\' " + ReadAsAnother,
                @"agentPolicy.hiddenPlaces[32] '\\?\C:\secrets.' holds a pattern, which names no one place: name each place whole",
                "agentPolicy.hiddenPlaces[33] '/srv/x /' " + ReadAsAnother,
                @"agentPolicy.hiddenPlaces[34] 'C:\secrets\token..' " + ReadAsAnother,
                @"agentPolicy.hiddenPlaces[35] 'C:\secrets\vault..' " + ReadAsAnother,
                @"agentPolicy.hiddenPlaces[36] 'C:\secrets\vault ' " + ReadAsAnother,
            ],
            UserCredentials.Problems(new AgentPolicyConfig
            {
                HiddenPlaces =
                [
                    "secrets/token", string.Empty, "~vault", "~/../other/.netrc", "~/.config/*/token", "~/", "/", @"C:\", @"\\.\C:\", @"\\machine.invalid\share",
                    @"\\.\pipe\secret", "//./GLOBALROOT/Device/HarddiskVolume3/secret", @"\\.\Volume{00000000-0000-0000-0000-000000000000}\secrets",
                    "~/.", "~/./", "/.", @"C:\.", @"\\.\C:\.", @"\\machine.invalid\share\.",
                    @"C:\ ", @"C:\...", @"\\.\C:\...", @"\\machine.invalid\share\ ", "~/...", "~/. ", @"\\.\C:",
                    "~/.../", "~/ /", @"C:\ \", @"\\machine.invalid\share\ \", @"C:\secrets\gh \", @"\\.\C:\secrets\a..\", @"\\?\C:\secrets.",
                    "/srv/x /", @"C:\secrets\token..", @"C:\secrets\vault..", @"C:\secrets\vault ",
                ],
            }));
    }

    /// <summary>
    /// The configuration's reader takes agentPolicy.hiddenPlaces by that name, and refuses a malformed one where the file
    /// is read, by its whole sentence, beside the policy's other problems.
    /// </summary>
    [Fact]
    public void TheConfigurationsReader_TakesTheKey_AndRefusesAMalformedHiddenPlace()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, ".harness-config", "config.json");
        var store = new JsonConfigStore(new PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create())));
        temp.WriteFile(".harness-config/config.json", "{ \"agentPolicy\": { \"hiddenPlaces\": [\"~/.vault-token\", \"/etc/secrets/\"] } }");

        Assert.Equal(["~/.vault-token", "/etc/secrets/"], store.Load(path).AgentPolicy!.HiddenPlaces);

        temp.WriteFile(".harness-config/config.json", "{ \"agentPolicy\": { \"hiddenPlaces\": [\"secrets/token\"] } }");

        var failure = Assert.Throws<ConfigException>(() => store.Load(path));

        Assert.Equal(
            $"'{path}' could not be read: agentPolicy.hiddenPlaces[0] 'secrets/token' is no whole path: name a place from the root, a drive or ~/",
            failure.Message);
        Assert.Equal(
            ["agentPolicy.hiddenPlaces[0] 'secrets/token' is no whole path: name a place from the root, a drive or ~/"],
            AgentPolicy.RuleProblems(new HarnessConfig { AgentPolicy = new AgentPolicyConfig { HiddenPlaces = ["secrets/token"] } }));
    }

    /// <summary>
    /// What to do about a value a reader takes through the system's ANSI code page, which cannot hold it, is the one remedy
    /// of what names it, its place to put it in said in characters that code page holds - an aside closed by a comma where
    /// what follows opens with none - for every namer alike, so none lacks it and its words are written once.
    /// </summary>
    [Fact]
    public void WhatToDoAboutAValueTheAnsiCodePageCannotHold_IsItsOneRemedy_ItsPlaceInThoseCharacters_ForEveryNamer()
    {
        const string Whole = "a whole path on a drive or a share whose names Windows keeps as they are spelt, in characters the system's ANSI code page holds";
        PlaceNamer[] namers =
        [
            PlaceNamer.Variable("GNUPGHOME", listed: false, windows: true),
            PlaceNamer.Variable("PATHS", listed: true, windows: true),
            PlaceNamer.Registry("HomeDir", "KEY"),
            PlaceNamer.Home(windows: true),
            PlaceNamer.Slot("CLAUDE_CONFIG_DIR", windows: true),
            PlaceNamer.SystemFolder("APPDATA"),
        ];

        Assert.Equal(
            [
                $"set GNUPGHOME to {Whole}, before this tool starts, or unset it",
                $"set each entry of PATHS to {Whole}, before this tool starts, or remove that entry",
                $"set HomeDir in KEY to a string naming {Whole}, or delete it",
                $"move the account's profile folder to {Whole}",
                $"set the slot's CLAUDE_CONFIG_DIR to {Whole}, or remove it from the slot",
                $"move the account's roaming application data folder to {Whole}",
            ],
            namers.Select(namer => namer.HeldByAnsi().Remedy));
    }

    /// <summary>
    /// What to do about a place no reader can tell fits what names it and the system it is read on: a variable of this
    /// process's set before the tool starts, or unset - an entry of a list set, or removed - the home's own variable off
    /// Windows and the account's profile folder on Windows, the folder the system keeps moved; a drive or a share is named
    /// on Windows alone - each by the system the places are read on, whichever this machine is. A place the home names is
    /// said as the home, the names below it its own; and one agentPolicy.hiddenPlaces names under ~/ in a home no reader can
    /// tell is said so too, never dropped.
    /// </summary>
    [Fact]
    public void WhatToDoAboutAPlaceNoReaderCanTell_FitsWhatNamesIt_AndItsSystem()
    {
        using var home = new TempDirectory();
        const string NoWholePath = "which is no whole path, read from wherever each program reading it starts";
        var whole = OperatingSystem.IsWindows() ? "a whole path on a drive or a share whose names Windows keeps as they are spelt" : "a whole path";
        var homeRemedy = OperatingSystem.IsWindows() ? $"move the account's profile folder to {whole}" : $"set HOME to {whole} before this tool starts, or unset it so the account's home is read";
        var variables = new Dictionary<string, string>(StringComparer.Ordinal) { ["KUBECONFIG"] = "kube", ["DOCKER_CONFIG"] = "docker" };
        var configured = new HarnessConfig { AgentPolicy = new AgentPolicyConfig { HiddenPlaces = ["~/.vault-token"] } };

        var system = new HostPlatform().Current;
        var named = UserCredentials.Of(new HarnessConfig(), home.Path, system, name => variables.GetValueOrDefault(name), new SystemKept(null)).OfType<UnplacedPlace>();
        var homeless = UserCredentials.Of(configured, "home", system, _ => null, new SystemKept(null)).OfType<UnplacedPlace>().ToList();
        var kept = UserCredentials.Of(new HarnessConfig(), @"C:\Users\u", PlatformId.Windows, _ => null, new SystemKept("roaming")).OfType<UnplacedPlace>();

        Assert.Equal(
            [
                new UnplacedPlace("kube", $"KUBECONFIG names 'kube', {NoWholePath}, so Kubernetes' cluster credentials there cannot be hidden", $"set each entry of KUBECONFIG to {whole} before this tool starts, or remove that entry"),
                new UnplacedPlace(Path.Combine("docker", "config.json"), $"DOCKER_CONFIG names 'docker', {NoWholePath}, so Docker's registry logins there cannot be hidden", $"set DOCKER_CONFIG to {whole} before this tool starts, or unset it"),
            ],
            named);
        Assert.Equal(new UnplacedPlace(Path.Combine("home", ".ssh"), $"the home is 'home', {NoWholePath}, so ssh's keys there cannot be hidden", homeRemedy), homeless[0]);
        Assert.Equal($"the home is 'home', {NoWholePath}, so gh's login there cannot be hidden", homeless.Single(place => place.Spelt == Path.Combine("home", ".config", "gh")).Why);
        Assert.Equal(
            new UnplacedPlace(Path.Combine("home", ".vault-token"), $"the home is 'home', {NoWholePath}, so what agentPolicy.hiddenPlaces names as '~/.vault-token' there cannot be hidden", homeRemedy),
            homeless[^1]);
        Assert.Equal([homeRemedy], homeless.Select(place => place.Remedy).Distinct());
        Assert.Equal(
            new UnplacedPlace(@"roaming\GitHub CLI", $"the folder the system keeps for APPDATA is 'roaming', {NoWholePath}, so gh's login there cannot be hidden", "move the account's roaming application data folder to a whole path on a drive or a share whose names Windows keeps as they are spelt"),
            kept.First());

        // The home's remedy is the system's the places are read on, whichever this machine is.
        foreach (var (other, remedy) in new[]
        {
            (PlatformId.Windows, "move the account's profile folder to a whole path on a drive or a share whose names Windows keeps as they are spelt"),
            (PlatformId.Linux, "set HOME to a whole path before this tool starts, or unset it so the account's home is read"),
        })
        {
            Assert.Equal([remedy], UserCredentials.Of(configured, "home", other, _ => null, new SystemKept(null)).OfType<UnplacedPlace>().Select(place => place.Remedy).Distinct());
        }
    }

    /// <summary>
    /// On Windows GnuPG's places are where the registry value HomeDir names them too, read as GnuPG's runtime reads a value
    /// it names no hive for: the user's hive's where it is there - even empty, which names none - else the machine's, in the
    /// view 64-bit programs read and the one 32-bit programs read, each hidden. Its text is read as a variable's value is;
    /// one that is no whole path, or no text, is a place no reader can tell, said with where it is and what to do, and so is
    /// one the user's hive holds that cannot be read - never taken for none - the machine's read after it, as GnuPG reads
    /// them where it fails to read the user's; off Windows none is read.
    /// </summary>
    [Fact]
    public void OnWindows_GnuPGsPlaces_AreWhereTheRegistryValueItReadsNamesThem_AsItsRuntimeReadsIt()
    {
        // Places of Windows, read alike on every machine: none of them needs to be there.
        const string Home = @"C:\Users\u";
        const string User = @"D:\gnupg";
        const string Machine = @"E:\gnupg";
        const string X86 = @"E:\gnupg\x86";
        const string Key = @"Software\GNU\GnuPG";
        const string UserHive = @"HKEY_CURRENT_USER\Software\GNU\GnuPG";
        const string MachineHive = @"HKEY_LOCAL_MACHINE\Software\GNU\GnuPG";
        const string MachineHive32 = @"HKEY_LOCAL_MACHINE\Software\WOW6432Node\GNU\GnuPG";
        const string NoWholePath = "which is no whole path, read from wherever each program reading it starts";
        var asked = new List<(RegistryRoot Root, string Key, string Name)>();
        (RegistryRoot, string, string)[] userAlone = [(RegistryRoot.User, Key, "HomeDir")];

        SystemKept Read(WindowsRegistryValue? inUser, WindowsRegistryValue? in64, WindowsRegistryValue? in32)
        {
            asked.Clear();

            return SystemKept.Of(new HomedPlatform(Home, registry: (root, key, name) =>
            {
                asked.Add((root, key, name));

                return root switch
                {
                    RegistryRoot.User => inUser,
                    RegistryRoot.Machine64 => in64,
                    _ => in32,
                };
            }));
        }

        IEnumerable<(string Text, bool? Directory, string? Why)> GnuPGs(SystemKept system, PlatformId platform)
            => UserCredentials.Of(new HarnessConfig(), Home, platform, _ => null, system).Select(Said).Where(place => !place.Text.StartsWith(Home, StringComparison.Ordinal));

        static (string Text, bool? Directory, string? Why) Placed(string path, bool directory) => (path, directory, null);

        static string Remedy(string where) => $"set HomeDir in {where} to a string naming a whole path on a drive or a share whose names Windows keeps as they are spelt, or delete it";

        var inUser = Read(WindowsRegistryValue.Of(User), WindowsRegistryValue.Of(Machine), WindowsRegistryValue.Of(X86));
        Assert.Equal(userAlone, asked);
        Assert.Equal([new RegistryHeldRead(UserHive, WindowsRegistryValue.Of(User))], inUser.ReadsOf(UserCredentials.RegistryHeld[0]));
        Assert.Equal([Placed($@"{User}\private-keys-v1.d", true), Placed($@"{User}\secring.gpg", false)], GnuPGs(inUser, PlatformId.Windows));
        Assert.Empty(GnuPGs(inUser, PlatformId.Linux));

        var emptyInUser = Read(WindowsRegistryValue.Of(string.Empty), WindowsRegistryValue.Of(Machine), WindowsRegistryValue.Of(X86));
        Assert.Equal(userAlone, asked);
        Assert.Empty(GnuPGs(emptyInUser, PlatformId.Windows));

        var inMachine = Read(null, WindowsRegistryValue.Of(Machine), WindowsRegistryValue.Of(X86));
        Assert.Equal([.. userAlone, (RegistryRoot.Machine64, Key, "HomeDir"), (RegistryRoot.Machine32, Key, "HomeDir")], asked);
        Assert.Equal([new RegistryHeldRead(MachineHive, WindowsRegistryValue.Of(Machine)), new RegistryHeldRead(MachineHive32, WindowsRegistryValue.Of(X86))], inMachine.ReadsOf(UserCredentials.RegistryHeld[0]));
        Assert.Equal(
            [
                Placed($@"{Machine}\private-keys-v1.d", true),
                Placed($@"{X86}\private-keys-v1.d", true),
                Placed($@"{Machine}\secring.gpg", false),
                Placed($@"{X86}\secring.gpg", false),
            ],
            GnuPGs(inMachine, PlatformId.Windows));
        Assert.Empty(Read(null, null, null).ReadsOf(UserCredentials.RegistryHeld[0]));

        var denied = WindowsRegistryValue.Unreadable("access is denied");
        var unreadInUser = Read(denied, WindowsRegistryValue.Of(Machine), null);
        Assert.Equal([.. userAlone, (RegistryRoot.Machine64, Key, "HomeDir"), (RegistryRoot.Machine32, Key, "HomeDir")], asked);
        Assert.Equal([new RegistryHeldRead(UserHive, denied), new RegistryHeldRead(MachineHive, WindowsRegistryValue.Of(Machine))], unreadInUser.ReadsOf(UserCredentials.RegistryHeld[0]));
        Assert.Equal(
            [
                .. new[] { "private-keys-v1.d", "secring.gpg" }.Select(each => new UnplacedPlace(
                    $@"{UserHive}\HomeDir\{each}",
                    $"HomeDir in {UserHive} cannot be read: access is denied, a place this tool cannot tell, so GnuPG's private keys there cannot be hidden",
                    Remedy(UserHive))),
            ],
            UserCredentials.Of(new HarnessConfig(), Home, PlatformId.Windows, _ => null, unreadInUser).OfType<UnplacedPlace>());
        Assert.Equal([Placed($@"{Machine}\private-keys-v1.d", true), Placed($@"{Machine}\secring.gpg", false)], GnuPGs(unreadInUser, PlatformId.Windows).Where(place => place.Why is null));

        var untold = new SystemKept(null)
        {
            Registry = HomeDir(new(UserHive, WindowsRegistryValue.Of("gpg")), new(MachineHive, WindowsRegistryValue.Of(null))),
        };

        Assert.Equal(
            [
                .. new[] { ("private-keys-v1.d", "GnuPG's private keys"), ("secring.gpg", "GnuPG's private keys") }.SelectMany(each => new[]
                {
                    new UnplacedPlace($@"gpg\{each.Item1}", $"HomeDir in {UserHive} names 'gpg', {NoWholePath}, so {each.Item2} there cannot be hidden", Remedy(UserHive)),
                    new UnplacedPlace($@"{MachineHive}\HomeDir\{each.Item1}", $"HomeDir in {MachineHive} is no string, expandable string or 32-bit number, a text no reader can tell, so {each.Item2} there cannot be hidden", Remedy(MachineHive)),
                }),
            ],
            UserCredentials.Of(new HarnessConfig(), Home, PlatformId.Windows, _ => null, untold).OfType<UnplacedPlace>());
    }

    /// <summary>What a system keeps of HomeDir where <paramref name="reads"/> read it, in that order.</summary>
    private static IReadOnlyDictionary<string, IReadOnlyList<RegistryHeldRead>> HomeDir(params RegistryHeldRead[] reads)
        => new Dictionary<string, IReadOnlyList<RegistryHeldRead>>(StringComparer.Ordinal) { ["HomeDir"] = reads };

    /// <summary>
    /// GnuPG on Windows reads GNUPGHOME and HomeDir alike, by the one owner of it: the value held through the system's ANSI
    /// code page, its bytes read back as UTF-8. Where that is the value - ASCII, or a code page that is UTF-8 - one place is
    /// hidden; where it is another, both the place GnuPG opens and the one spelt; where the code page cannot hold the value,
    /// no reader can tell the place, said with what to do in that code page's characters. Off Windows no value is read so,
    /// and a machine keeping no code page stands for one that is UTF-8; the machine's own is what the system keeps.
    /// </summary>
    [Fact]
    public void GnuPGsValuesOnWindows_AreReadThroughTheAnsiCodePageThenAsUtf8_BothPlacesHidden_AndOneItCannotHoldRefused()
    {
        // Places of each system's own family, read alike on every machine: none of them needs to be there.
        static string HomeOn(PlatformId platform) => platform == PlatformId.Windows ? @"C:\Users\u" : "/home/u";
        static string UserOn(PlatformId platform) => platform == PlatformId.Windows ? @"D:\u" : "/srv/u";
        const string UserHive = @"HKEY_CURRENT_USER\Software\GNU\GnuPG";
        const string Lossy = "which GnuPG reads through the system's ANSI code page, and that cannot hold it: a best fit or its default stands in for a character";
        var latin = new LatinCodePage();
        const string Whole = "a whole path on a drive or a share whose names Windows keeps as they are spelt";
        var ascii = @"D:\u\gnupg";
        var held = "D:\\u\\gnupg-\u00e9";
        var opened = "D:\\u\\gnupg-\ufffd";
        var lost = "D:\\u\\gnupg-\u0142";

        Assert.Equal(ascii, GnuPGOnWindows.Read(ascii, registry: false, latin));
        Assert.Equal(opened, GnuPGOnWindows.Read(held, registry: false, latin));
        Assert.Null(GnuPGOnWindows.Read(lost, registry: false, latin));
        Assert.Equal(held, GnuPGOnWindows.Read(held, registry: false, AnsiCodePage.Utf8));
        Assert.Same(latin, SystemKept.Of(new HomedPlatform(HomeOn(PlatformId.Windows), codePage: latin)).CodePage);
        Assert.Same(AnsiCodePage.Utf8, SystemKept.Of(new HomedPlatform(HomeOn(PlatformId.Windows))).CodePage);
        Assert.Same(AnsiCodePage.Utf8, new SystemKept(null).CodePage);

        static (string Text, bool? Directory, string? Why) Placed(string path, bool directory) => (path, directory, null);

        static IEnumerable<(string Text, bool? Directory, string? Why)> Each(char separator, params string[] roots)
            => new[] { ("private-keys-v1.d", true), ("secring.gpg", false) }.SelectMany(name => roots.Select(root => Placed(root + separator + name.Item1, name.Item2)));

        // GNUPGHOME, then HomeDir: each read both ways, the places below the user's own directory.
        IEnumerable<ReadPlace> Variable(string value, AnsiCodePage codePage, PlatformId platform)
            => UserCredentials.Of(new HarnessConfig(), HomeOn(platform), platform, name => name == "GNUPGHOME" ? value : null, new SystemKept(null) { CodePage = codePage })
                .Where(place => Said(place).Text.StartsWith(UserOn(platform), StringComparison.Ordinal));

        IEnumerable<ReadPlace> Registry(string value, AnsiCodePage codePage, PlatformId platform)
            => UserCredentials.Of(new HarnessConfig(), HomeOn(platform), platform, _ => null, new SystemKept(null) { Registry = HomeDir(new RegistryHeldRead(UserHive, WindowsRegistryValue.Of(value))), CodePage = codePage })
                .Where(place => Said(place).Text.StartsWith(UserOn(platform), StringComparison.Ordinal));

        (Func<string, AnsiCodePage, PlatformId, IEnumerable<ReadPlace>> Places, string Said, string Remedy)[] values =
        [
            (Variable, "GNUPGHOME names", $"set GNUPGHOME to {Whole}, in characters the system's ANSI code page holds, before this tool starts, or unset it"),
            (Registry, $"HomeDir in {UserHive} names", $"set HomeDir in {UserHive} to a string naming a whole path on a drive or a share whose names Windows keeps as they are spelt, in characters the system's ANSI code page holds, or delete it"),
        ];

        // Off Windows GnuPG reads no value so: GNUPGHOME as it is spelt, HomeDir not at all.
        var linuxHeld = "/srv/u/gnupg-é";
        var linuxLost = "/srv/u/gnupg-ł";
        Assert.Equal(Each('/', linuxHeld), Variable(linuxHeld, latin, PlatformId.Linux).Select(Said));
        Assert.Equal(Each('/', linuxLost), Variable(linuxLost, latin, PlatformId.Linux).Select(Said));
        Assert.Empty(Registry(linuxHeld, latin, PlatformId.Linux));

        foreach (var (places, said, remedy) in values)
        {
            IEnumerable<(string Text, bool? Directory, string? Why)> Read(string value, AnsiCodePage codePage) => places(value, codePage, PlatformId.Windows).Select(Said);

            Assert.Equal(Each('\\', ascii), Read(ascii, latin));
            Assert.Equal([Placed($@"{held}\private-keys-v1.d", true), Placed($@"{opened}\private-keys-v1.d", true), Placed($@"{held}\secring.gpg", false), Placed($@"{opened}\secring.gpg", false)], Read(held, latin));
            Assert.Equal(Each('\\', held), Read(held, AnsiCodePage.Utf8));
            Assert.Equal(
                [
                    ($@"{lost}\private-keys-v1.d", null, $"{said} '{lost}', {Lossy}, so GnuPG's private keys there cannot be hidden"),
                    ($@"{lost}\secring.gpg", null, $"{said} '{lost}', {Lossy}, so GnuPG's private keys there cannot be hidden"),
                ],
                Read(lost, latin));
            Assert.Equal([remedy, remedy], places(lost, latin, PlatformId.Windows).OfType<UnplacedPlace>().Select(place => place.Remedy));
        }
    }

    /// <summary>
    /// GnuPG on Windows reads its value's bytes as homedir.c's copy_dir_with_fixup leaves them, byte for byte: a drive's
    /// letter and colon with no separator after them given a backslash - whatever the first byte, a byte of a character's
    /// UTF-8 not - and the trailing separators past it stripped; else trailing separators stripped but one after a colon;
    /// then every run of backslashes folded into one, unless the value begins as a share (two backslashes, no third), which
    /// is left as it is; and a registry value's trailing backslashes stripped
    /// first, its first byte kept, as default_homedir strips them; the value read as a C string, to its first NUL. So
    /// C:x is the whole place C:\x, hidden and not refused, as GNUPGHOME and as HomeDir alike.
    /// </summary>
    [Fact]
    public void GnuPGOnWindows_ReadsAValueAsHomedirFixesItUp_SoADriveAndColonWithNoSeparatorAreReadFromTheDrivesRoot()
    {
        string? Variable(string value) => GnuPGOnWindows.Read(value, registry: false, AnsiCodePage.Utf8);

        Assert.Equal(
            [@"C:\x", @"C:\", @"C:\x", @"1:\x", @"C:\x", @"C:\", "C:/", @"\\server\share", @"\\server\\share", @"C:\x\y", @"\x", "x", @"\\", @"C:\x", "\u00e9:x"],
            new[] { "C:x", "C:", @"C:x\/", "1:x", @"C:\x\", @"C:\", "C:/", @"\\server\share\", @"\\server\\share", @"C:\x\\y", @"\\\x", "x", @"\\", "C:x\0y", "\u00e9:x" }.Select(Variable));
        Assert.Equal("\ufffd:\\x", GnuPGOnWindows.Read("\u00e9:x", registry: false, new LatinCodePage()));
        Assert.Equal([@"C:\x", @"\", @"C:\", "x/"], new[] { @"C:\x\\", @"\\", @"C:\", @"x/\" }.Select(value => GnuPGOnWindows.Read(value, registry: true, AnsiCodePage.Utf8)));

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // A drive's letter and colon with no separator after them: read from the drive's current directory as it is spelt,
        // from the drive's root by GnuPG, which is what is hidden.
        using var home = new TempDirectory();
        using var gnupg = new TempDirectory();
        var spelt = gnupg.Path[..2] + gnupg.Path[3..];
        IEnumerable<(string Text, bool? Directory, string? Why)> Expected = [(Path.Combine(gnupg.Path, "private-keys-v1.d"), true, null), (Path.Combine(gnupg.Path, "secring.gpg"), false, null)];

        Assert.Equal(Expected, UserCredentials.Of(new HarnessConfig(), home.Path, PlatformId.Windows, name => name == "GNUPGHOME" ? spelt : null, new SystemKept(null)).Select(Said).Where(place => !place.Text.StartsWith(home.Path, StringComparison.Ordinal)));
        Assert.Equal(
            Expected,
            UserCredentials.Of(new HarnessConfig(), home.Path, PlatformId.Windows, _ => null, new SystemKept(null) { Registry = HomeDir(new RegistryHeldRead(@"HKEY_CURRENT_USER\Software\GNU\GnuPG", WindowsRegistryValue.Of(spelt))) })
                .Select(Said)
                .Where(place => !place.Text.StartsWith(home.Path, StringComparison.Ordinal)));
    }

    /// <summary>
    /// A place as these rows read it: a placed one's whole path and whether it is a directory, no why; one no reader can
    /// tell, its text and why, no kind.
    /// </summary>
    internal static (string Text, bool? Directory, string? Why) Said(ReadPlace place) => place switch
    {
        HiddenPlace placed => (placed.Path, placed.Directory, null),
        UnplacedPlace unplaced => (unplaced.Spelt, null, unplaced.Why),
        _ => throw new ArgumentOutOfRangeException(nameof(place)),
    };
}
