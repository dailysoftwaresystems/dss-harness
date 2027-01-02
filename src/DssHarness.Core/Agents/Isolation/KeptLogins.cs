using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>A Claude Code directory a checkout of the person's signs in from.</summary>
/// <param name="Path">The directory, as the checkout's slot names it.</param>
/// <param name="Checkout">The main checkout whose slot names it.</param>
public sealed record KeptLogin(string Path, string Checkout);

/// <summary>
/// The account's record of the Claude Code directories its checkouts sign in from, so that a launch for one checkout hides the others' too, whose slots it never opens
/// (<see cref="KeptSignIns"/>): each is recorded by the command that reads its own checkout's slot (<see cref="HiddenGroundReader"/>), by its path alone.
/// </summary>
/// <remarks>
/// One file for each user of a machine, read and written by every build of this tool on it, the newest of a checkout's last. A directory counts while the checkout's slot names
/// it, and after that for as long as a login is left in it, told by the names of the files alone (<see cref="Files"/>); one that is not there now may be on a disk that is away.
/// </remarks>
/// <param name="fileSystem">Reads and writes the record.</param>
/// <param name="platform">How this machine compares paths.</param>
/// <param name="path">The record, named as it is first needed.</param>
public sealed class KeptLogins(IFileSystem fileSystem, IHostPlatform platform, Func<string> path)
{
    /// <summary>The files of a Claude Code directory that hold a login: looked at by name, never opened.</summary>
    public static IReadOnlyList<string> Files { get; } = [".credentials.json", IsolationHidden.ClaudeFileName];

    /// <summary>What the record's file name begins with.</summary>
    public const string Prefix = "logins";

    private readonly Lazy<MachineWideList<KeptLogin>> _list = new(() => new MachineWideList<KeptLogin>(
        fileSystem,
        path(),
        "The record of this account's Claude Code logins",
        "A launch for one checkout does not know the login directories of the others until it can be read and written.",
        "Remove the file: each is recorded again by the next launch for its checkout."));

    /// <summary>The record of <paramref name="platform"/>'s machine.</summary>
    /// <param name="platform">Tells this machine from every other.</param>
    /// <param name="output">Says the record is named by the machine's name, where it is.</param>
    /// <exception cref="DirectoryNotFoundException">No directory of this user's own could be named.</exception>
    public static string PathFor(IHostPlatform platform, IHarnessOutput output)
        => UserState.MachineFile(platform, output, MachineDispatchQueue.CommandName, Prefix, "Claude Code logins", "records each checkout's again", everyBuilds: true);

    /// <summary>
    /// Records that <paramref name="checkout"/> signs in from <paramref name="login"/>. A record that cannot be read or written stops no launch: a command inside an isolation, or
    /// with no home, keeps none.
    /// </summary>
    /// <param name="login">The directory.</param>
    /// <param name="checkout">The main checkout whose slot names it.</param>
    public void Note(string login, string checkout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(login);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);

        try
        {
            if (!Newest(_list.Value.Read()))
            {
                _list.Value.Change(recorded => Newest(recorded) ? recorded : [.. recorded.Where(one => !Is(one)), new KeptLogin(login, checkout)]);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            // Kept by the next command that can.
        }

        bool Newest(IReadOnlyList<KeptLogin> recorded) => recorded.LastOrDefault(one => string.Equals(one.Checkout, checkout, platform.PathComparison)) is { } last && Is(last);

        bool Is(KeptLogin recorded) => string.Equals(recorded.Path, login, platform.PathComparison) && string.Equals(recorded.Checkout, checkout, platform.PathComparison);
    }
}
