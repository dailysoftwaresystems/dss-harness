using DssHarness.Core.Processes;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// The places the isolation hides from every isolated child, neither read nor written: the credential slots, every
/// Claude Code directory and the file Claude Code keeps beside one named <c>.claude</c> (<c>~/.claude.json</c>). The one
/// list every profile hides (<see cref="AgentIsolation"/>) and every read of the tool's out of a place isolated work writes
/// that follows a link refuses to reach (a pull, <see cref="Sync.ISyncTransport.PullFileAsync"/>).
/// </summary>
public static class IsolationHidden
{
    /// <summary>The file Claude Code keeps its own state in, beside a Claude Code directory named <c>.claude</c>.</summary>
    public const string ClaudeFileName = ".claude.json";

    /// <summary>
    /// The hidden places: each slot and each Claude Code directory of <paramref name="hidden"/> as a directory, the file
    /// beside each Claude Code directory named <c>.claude</c>, and each place the user keeps credentials in. Asked only of a
    /// ground that holds no place no reader can tell: such a place can be hidden nowhere, so whoever would hide it is
    /// refused first (<see cref="HiddenGround.Refusing"/>), and one asked here is a defect of the tool's, never dropped.
    /// </summary>
    /// <param name="slots">The credential slots.</param>
    /// <param name="hidden">The places on this machine kept from each action beside the slots.</param>
    /// <exception cref="InvalidOperationException"><paramref name="hidden"/> holds a place no reader can tell.</exception>
    public static IReadOnlyList<IsolatedPath> Places(IReadOnlyList<string> slots, HiddenGround hidden)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(hidden);

        if (hidden.Refusing is { } unplaced)
        {
            throw new InvalidOperationException($"A ground holding a place no reader can tell was asked for what it hides: {unplaced.Why}.");
        }

        return
        [
            .. slots.Concat(hidden.ClaudeCodeDirectories).Select(place => new IsolatedPath(place, Directory: true)),
            .. hidden.ClaudeCodeDirectories
                .Where(directory => Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)) == ".claude")
                .Select(directory => new IsolatedPath(Path.TrimEndingDirectorySeparator(directory) + ".json", Directory: false)),
            .. hidden.CredentialPlaces.Select(credential => new IsolatedPath(credential.Path, credential.Directory)),
        ];
    }

    /// <summary>Whether <paramref name="place"/> is the file Claude Code keeps beside a Claude Code directory.</summary>
    /// <param name="place">A hidden place.</param>
    public static bool IsClaudeFile(string place) => Path.GetFileName(place) == ClaudeFileName;
}
