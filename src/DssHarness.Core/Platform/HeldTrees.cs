using System.Security.Cryptography;

namespace DssHarness.Core.Platform;

/// <summary>
/// The trees the isolation this process runs in was made over, by the mark each was given: a launch records a mark with each tree it pins
/// (<see cref="Git.GitWorkPin.Mark"/>), and its isolation sets the marks of its own trees in the environment inside (<see cref="Variable"/>), where nothing
/// but what runs in it finds them. So a process tells its own launch's isolation from every other: one of another launch, of another tool or of a terminal
/// carries no mark recorded with the tree. A mark is trusted only where the system itself says this process is isolated, so one that came to a shell
/// outside, by a file the work wrote say, tells it nothing.
/// </summary>
public static class HeldTrees
{
    /// <summary>The variable the marks are given in, each launch's isolation its own.</summary>
    public const string Variable = "DSSHARNESS_HELD_TREES";

    /// <summary>What stands between two marks.</summary>
    private const char Between = ',';

    private static readonly Lazy<IReadOnlySet<string>> This = new(() => Of(Environment.GetEnvironmentVariable(Variable), Isolated()));

    /// <summary>The marks of the trees the isolation this process runs in was made over; none where it runs in none.</summary>
    public static IReadOnlySet<string> OfThisProcess => This.Value;

    /// <summary>A mark no other tree has.</summary>
    public static string NewMark() => RandomNumberGenerator.GetHexString(32, lowercase: true);

    /// <summary>What <see cref="Variable"/> is given for <paramref name="marks"/>.</summary>
    /// <param name="marks">The marks of the trees a launch pins.</param>
    public static string Said(IEnumerable<string> marks) => string.Join(Between, marks);

    /// <summary>Whether this process runs inside an isolation none of this tool's launches is known to have made: the system says it is isolated, and no mark came to it.</summary>
    internal static bool InAnothers() => OfThisProcess.Count == 0 && Isolated();

    /// <summary>
    /// <paramref name="said"/>, the refusal of a record in the account's folder, with what to do where an isolation that is not this tool's closed that folder: only for a look that was
    /// denied, for a record that is there and does not read is damaged wherever this runs.
    /// </summary>
    /// <param name="said">The refusal.</param>
    /// <param name="met">What the look met.</param>
    /// <param name="inAnothers">Whether this process runs in such an isolation (<see cref="InAnothers"/>).</param>
    internal static string Closed(string said, Exception met, Func<bool> inAnothers)
        => ClosedBy(met, inAnothers)
            ? $"{said} This process runs inside an isolation that is not this tool's, which closes the account's folder to it: run it outside that isolation."
            : said;

    /// <summary>Whether <paramref name="met"/> is the denial of an isolation that is not this tool's (<see cref="Closed"/>).</summary>
    /// <param name="met">What a look in the account's folder met.</param>
    /// <param name="inAnothers">Whether this process runs in such an isolation (<see cref="InAnothers"/>).</param>
    internal static bool ClosedBy(Exception met, Func<bool> inAnothers) => met is UnauthorizedAccessException && inAnothers();

    /// <summary>The marks <paramref name="said"/> holds, where this process is <paramref name="isolated"/>.</summary>
    /// <param name="said">What <see cref="Variable"/> holds; <see langword="null"/> where it is not set.</param>
    /// <param name="isolated">Whether the system says this process runs inside an isolation.</param>
    internal static IReadOnlySet<string> Of(string? said, bool isolated)
        => isolated && said is not null ? new HashSet<string>(said.Split(Between, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// Whether the system says this process runs inside an isolation: bubblewrap's process table on Linux, the container of this process's token on
    /// Windows (<see cref="ProcessView"/>), and macOS's sandbox.
    /// </summary>
    internal static bool Isolated() => OperatingSystem.IsMacOS() ? MacSandboxHost.ThisMachine.InsideASandbox() : new ProcessView().Own is not null;
}
