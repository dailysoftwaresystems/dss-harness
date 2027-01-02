using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Secrets;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// The one owner of the places on this machine every agent's ground, every execution of the agents' work, a pull out of a
/// copy isolated work wrote on a host that reaches this machine's files (a WSL distribution) and a host serving its copy keep
/// each action from beside the credential slots, read whole once for
/// each who asks (<see cref="OfAsync"/>): every place the user keeps credentials in (<see cref="UserCredentials.OnMachine"/>), this tool's own sign-ins among them (<see cref="KeptSignIns"/>), and
/// every Claude Code directory the tool knows of - each a login's credentials and the settings Claude Code runs by: Claude
/// Code's own default, <c>.claude</c> in the home; the tool's own, <c>CLAUDE_CONFIG_DIR</c> of its process where set; and
/// the one the slot holds for the claude-code client's logins, under the name its <c>configDir</c> gives. Each is read by
/// the one reading of such a place (<see cref="UserCredentials.PlaceOf"/>): a directory as Claude Code reads it, a name
/// joined after its last; one no reader can tell - no whole path, on a device that is no drive and no share, or in a form
/// Windows reads as another place - is given as it is spelt, with why in words that name its variable, the slot's name or
/// the home, and what to do about it (<see cref="UnplacedPlace"/>, <see cref="PlaceNamer"/>), which refuses every one who
/// asks (<see cref="HiddenGround.Refusing"/>).
/// </summary>
/// <param name="fileSystem">Finds the tool's own Claude Code directory.</param>
/// <param name="platform">This machine: its home, its system and the folders its system keeps.</param>
/// <param name="keys">Reads the slot; none where left out, which leaves the slot's directory unknown.</param>
/// <param name="environment">Reads this process's environment; its own where left out.</param>
/// <param name="windowsUser">Reads the places of the Windows machine's user a WSL distribution reaches; none where left out.</param>
/// <param name="signIns">Finds this tool's own sign-ins beside the slots of the checkout asked for; none where left out.</param>
/// <param name="logins">Records the Claude Code directory the slot of the checkout asked for names, for the launches of the person's others; none where left out.</param>
public sealed class HiddenGroundReader(IFileSystem fileSystem, IHostPlatform platform, AgentKeyStore? keys, Func<string, string?>? environment = null, WindowsUserPlaces? windowsUser = null, KeptSignIns? signIns = null, KeptLogins? logins = null)
{
    /// <summary>What a Claude Code directory holds, as a place no reader can tell says it.</summary>
    internal const string Holds = "Claude Code's login and settings";

    private readonly Func<string, string?> _environment = environment ?? Environment.GetEnvironmentVariable;

    /// <summary>
    /// Reads this process's environment: the one every place this names is read with, and the one an isolation given this
    /// reader reads every other place with (<see cref="AgentIsolation"/>) - the only environment either is given - so the two
    /// never differ.
    /// </summary>
    internal Func<string, string?> Variables => _environment;

    /// <summary>Reads where the tool's own Claude Code directory is, made once.</summary>
    private readonly Orchestration.ClaudeTranscripts _transcripts = new(fileSystem, platform, environment);

    /// <summary>The tool's own Claude Code directory on this machine: <c>CLAUDE_CONFIG_DIR</c> of its process where set, else <c>~/.claude</c>.</summary>
    public string Own => _transcripts.ConfigDirectory;

    /// <summary>
    /// Every place kept from each action for <paramref name="config"/> over the repository whose main checkout is
    /// <paramref name="mainCheckout"/>, read once: every place the user keeps credentials in on this machine and every Claude
    /// Code directory - the home's, the tool's own and the slot's, each once, each a directory - placed, and apart each of
    /// either no reader can tell. A slot that cannot be read names none.
    /// </summary>
    /// <param name="config">The configuration, whose <c>agentPolicy.hiddenPlaces</c> adds places and whose providers name the client's setting.</param>
    /// <param name="mainCheckout">The main checkout, whose slot holds the setting.</param>
    /// <remarks>
    /// In a WSL distribution, the Windows machine's user's too (<see cref="HiddenGround.WindowsUser"/>): what an agent's file
    /// tools and its work are kept from.
    /// </remarks>
    /// <param name="cancellationToken">Stops the ask of the Windows machine.</param>
    public async Task<HiddenGround> OfAsync(HarnessConfig config, string mainCheckout, CancellationToken cancellationToken)
        => await OwnOfAsync(config, mainCheckout, cancellationToken).ConfigureAwait(false) with { WindowsUser = windowsUser is null ? WindowsUserGround.None : await windowsUser.OfAsync(config, cancellationToken).ConfigureAwait(false) };

    /// <summary>
    /// <see cref="OfAsync"/>'s places of this system's own user alone: what a pull is kept from on this machine, for whoever pulls
    /// from a WSL distribution hands it the Windows machine's places itself.
    /// </summary>
    /// <param name="config">The configuration, as <see cref="OfAsync"/> takes it.</param>
    /// <param name="mainCheckout">The main checkout, whose slot holds the setting.</param>
    /// <param name="cancellationToken">Stops the search for the person's other checkouts.</param>
    public async Task<HiddenGround> OwnOfAsync(HarnessConfig config, string mainCheckout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckout);

        var others = signIns is null ? [] : await signIns.OfAsync(mainCheckout, cancellationToken).ConfigureAwait(false);
        var claudeCode = ClaudeCodeOf(config, mainCheckout);
        var own = claudeCode.OfType<HiddenPlace>().SelectMany(directory => new[] { directory.Path, Led(directory.Path) }).ToHashSet(PathCase.Guarded(platform.Current));

        // One this checkout signs in from too is its launch's own, which that launch writes, and is hidden as such.
        return HiddenGround.Of(
            claudeCode,
            [.. UserCredentials.OnMachine(config, platform, _environment), .. others.Where(place => !own.Contains(place.Path) && !own.Contains(Led(place.Path)))]);
    }

    /// <summary>Where <paramref name="path"/> leads; the path itself where that cannot be told, which is compared by its name then.</summary>
    private string Led(string path) => KeptSignIns.Looked(() => fileSystem.ResolveLinks(path), _ => path);

    /// <summary>Every Claude Code directory there is, each once: the home's, the tool's own and the slot's.</summary>
    private IReadOnlyList<ReadPlace> ClaudeCodeOf(HarnessConfig config, string mainCheckout)
    {
        // Read as the system the platform answers for reads it, as the places the user keeps credentials in are.
        var windows = platform.Current == PlatformId.Windows;

        // The home's own below it, so a home no reader can tell is said as the home; each other the place its name names.
        ReadPlace Read(string at, IReadOnlyList<string> below, PlaceNamer namer)
            => UserCredentials.PlaceOf(at, below, namer, Holds, directory: true, readable: [], windows);

        var directories = new List<ReadPlace> { Read(platform.HomeDirectory, [".claude"], PlaceNamer.Home(windows)) };

        if (_transcripts.ConfiguredDirectory is { } own)
        {
            directories.Add(Read(own, [], PlaceNamer.Variable(Orchestration.ClaudeTranscripts.ConfigDirectoryVariable, listed: false, windows)));
        }

        if (keys is not null
            && AgentProviders.Resolve(config).Providers is { } providers
            && providers.SettingOf(ClaudeCode.ClaudeCodeClient.ClientName, AgentClientSetting.ConfigDirKey) is { Length: > 0 } name
            && keys.Value(new HarnessLayout(mainCheckout, mainCheckout), providers.Appointed(), name).Value is { Length: > 0 } held)
        {
            var login = Read(held, [], PlaceNamer.Slot(name, windows));
            directories.Add(login);

            if (login is HiddenPlace told)
            {
                logins?.Note(told.Path, mainCheckout);
            }
        }

        return ReadPlace.EachOnce(directories, platform.Current);
    }
}

/// <summary>
/// The places on this machine an agent's ground, an execution of the agents' work, a pull out of a copy isolated work wrote
/// and the serving host keep each action from beside the credential slots, as their one owner reads them
/// (<see cref="HiddenGroundReader.OfAsync"/>): every Claude Code directory and every place the user keeps credentials in that a
/// reader can tell, each whole, and apart each of either that no reader can tell, which no one can keep an action from.
/// </summary>
/// <param name="ClaudeCodeDirectories">Every Claude Code directory a reader can tell, whole: neither read nor written.</param>
/// <param name="CredentialPlaces">Every place the user keeps credentials in that a reader can tell, whole: neither read nor written but the files each leaves read.</param>
/// <param name="Unplaced">Every place the user keeps credentials in, then every Claude Code directory, that no reader can tell.</param>
public sealed record HiddenGround(IReadOnlyList<string> ClaudeCodeDirectories, IReadOnlyList<HiddenPlace> CredentialPlaces, IReadOnlyList<UnplacedPlace> Unplaced)
{
    /// <summary>No place kept from any action: a ground that holds none of this machine's.</summary>
    public static HiddenGround None { get; } = new([], [], []);

    /// <summary>
    /// The places the Windows machine's user keeps credentials in, where this system is a WSL distribution of it: kept from an
    /// agent's file tools as the others are, and hidden from its work where they can be (<see cref="AgentIsolation"/>).
    /// </summary>
    public WindowsUserGround WindowsUser { get; init; } = WindowsUserGround.None;

    /// <summary>
    /// The place no reader can tell that refuses every one who asks for the ground - a launch of an agent before it begins,
    /// an execution of the agents' work under either mode of the isolation, every action of the agent's policy, a pull and
    /// the serving host - in its words (<see cref="UnplacedPlace.Why"/>): the first of <see cref="Unplaced"/>; null where
    /// every place is placed.
    /// </summary>
    public UnplacedPlace? Refusing => Unplaced.Count > 0 ? Unplaced[0] : null;

    /// <summary>
    /// The ground of <paramref name="claudeCode"/> and <paramref name="credentials"/> as each is read: each placed one in its
    /// list, and every one no reader can tell apart - the user's credentials' first, then the Claude Code directories'.
    /// </summary>
    /// <param name="claudeCode">The Claude Code directories, as their one reading gives them.</param>
    /// <param name="credentials">The places the user keeps credentials in, as their one reading gives them (<see cref="UserCredentials.Of"/>).</param>
    public static HiddenGround Of(IEnumerable<ReadPlace> claudeCode, IEnumerable<ReadPlace> credentials)
    {
        ArgumentNullException.ThrowIfNull(claudeCode);
        ArgumentNullException.ThrowIfNull(credentials);

        IReadOnlyList<ReadPlace> directories = [.. claudeCode];
        IReadOnlyList<ReadPlace> places = [.. credentials];

        return new(
            [.. directories.OfType<HiddenPlace>().Select(directory => directory.Path)],
            [.. places.OfType<HiddenPlace>()],
            [.. places.OfType<UnplacedPlace>(), .. directories.OfType<UnplacedPlace>()]);
    }
}
