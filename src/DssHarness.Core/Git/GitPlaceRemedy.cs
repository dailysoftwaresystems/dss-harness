using DssHarness.Core.Platform;

namespace DssHarness.Core.Git;

/// <summary>
/// What a refusal of a place git printed that no reader can tell asks of the person (<see cref="GitClient.Placed"/>): one of
/// two, as what git printed is - where something is, which is moved (<see cref="Moving"/>), or a git setting's value, which
/// is set (<see cref="Setting"/>) - so no refusal is handed both and keeps one.
/// </summary>
public abstract record GitPlaceRemedy
{
    /// <summary>Only the two kinds <see cref="Moving"/> and <see cref="Setting"/> make are kinds of it.</summary>
    private protected GitPlaceRemedy()
    {
    }

    /// <summary>
    /// Where something is, as git answered it - a work tree, a git directory, a worktree: <paramref name="what"/> moved to a
    /// directory every reader can tell where git answered a whole path no reader can tell - one Windows reads as another
    /// place, or one on a device - and a git that answers it as a whole path where it answered none, as a git that does not
    /// know the question answers back what it was asked.
    /// </summary>
    /// <param name="what">What is moved, as the remedy says it: <c>that work tree</c>.</param>
    public static GitPlaceRemedy Moving(string what)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(what);

        return new Moved(what);
    }

    /// <summary>
    /// A git setting's value: <paramref name="setting"/> set to one in a directory every reader can tell, whatever why no
    /// reader can tell the one it holds - the value is the person's, and git reads it however it is spelt.
    /// </summary>
    /// <param name="setting">The git setting whose value git printed: <c>core.excludesFile</c>.</param>
    public static GitPlaceRemedy Setting(string setting)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(setting);

        return new Set(setting);
    }

    /// <summary>What to do about the place as it was read - as git printed it, or joined to where git answered.</summary>
    /// <param name="read">The place as it was read.</param>
    public abstract string For(string read);

    /// <summary>Where something is, moved (<see cref="Moving"/>).</summary>
    private sealed record Moved(string What) : GitPlaceRemedy
    {
        public override string For(string read)
        {
            ArgumentNullException.ThrowIfNull(read);

            return Path.IsPathFullyQualified(read)
                ? $"move {What} to {PlatformPaths.WholePlace(OperatingSystem.IsWindows(), directory: true)}"
                : "run a git that answers it as a whole path";
        }
    }

    /// <summary>A git setting's value, set (<see cref="Setting"/>).</summary>
    private sealed record Set(string Name) : GitPlaceRemedy
    {
        public override string For(string read) => $"set {Name} to one in {PlatformPaths.WholePlace(OperatingSystem.IsWindows(), directory: true)}";
    }
}
