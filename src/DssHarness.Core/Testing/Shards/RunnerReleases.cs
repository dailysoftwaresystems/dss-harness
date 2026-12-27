using System.Text.RegularExpressions;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The final releases of a runner whose own code was read for what is said of its runs here: of any other - a pre-release, a
/// development build, one of a line that was not read - nothing is said. The one rule of it, for every runner whose version is
/// known.
/// </summary>
internal sealed class RunnerReleases
{
    /// <summary>A final release, as a runner names its version: three numbers, nothing after them.</summary>
    private static readonly Regex Final = LinearRegex.Compile(@"^[0-9]+\.[0-9]+\.[0-9]+$");

    private readonly string _runner;
    private readonly Func<Version, bool> _read;

    private RunnerReleases(string runner, Func<Version, bool> read, string said)
    {
        _runner = runner;
        _read = read;
        Said = said;
    }

    /// <summary>
    /// Every release from one version through the last of a line. Said by its name, as the lines read are
    /// (<see cref="Lines"/>): two versions alone do not say which of the two is meant.
    /// </summary>
    /// <param name="runner">The runner, as its version is named after it.</param>
    /// <param name="oldest">The oldest version read.</param>
    /// <param name="newest">The newest line read, by its major and minor version: each of its patches is known.</param>
    public static RunnerReleases Through(string runner, Version oldest, Version newest)
    {
        ArgumentNullException.ThrowIfNull(oldest);
        ArgumentNullException.ThrowIfNull(newest);

        return new RunnerReleases(
            runner,
            version => version >= oldest && version < new Version(newest.Major, newest.Minor + 1, 0),
            $"from {oldest.ToString(3)} through {newest.ToString(2)}");
    }

    /// <summary>Every release of the lines read, and of none between them.</summary>
    /// <param name="runner">The runner, as its version is named after it.</param>
    /// <param name="lines">Each line, by its major and minor version, ascending.</param>
    public static RunnerReleases Lines(string runner, params IReadOnlyList<Version> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        return new RunnerReleases(
            runner,
            version => lines.Any(line => line.Major == version.Major && line.Minor == version.Minor),
            $"of {string.Join(", ", lines.Select(line => line.ToString(2)))}");
    }

    /// <summary>What was read, to follow <c>release</c> or <c>releases</c>: <c>from 9.0.0 through 9.2</c>, <c>of 1.56, 1.60</c>.</summary>
    public string Said { get; }

    /// <summary>
    /// Why the rules of the runner whose version is <paramref name="version"/> are not known: it is no final release of those
    /// read, named, for what says where it was named so. <see langword="null"/> where they are.
    /// </summary>
    /// <param name="version">The version, as the runner names it.</param>
    public string? Unknown(string version)
    {
        ArgumentNullException.ThrowIfNull(version);

        return Final.IsMatch(version) && Version.TryParse(version, out var named) && _read(named) ? null
            : $"{_runner} {version}, a version whose rules are not read here: those of its final releases {Said} are";
    }

    /// <summary>
    /// Why the runner a run was started as is not one whose code was read, as it says asked its version, as a clause;
    /// <see langword="null"/> where it is. A start of the runner's, so asked only of a run nothing else leaves untold.
    /// </summary>
    /// <param name="ended">The run.</param>
    /// <param name="program">The program that starts the runner.</param>
    /// <param name="arguments">What has it say its version.</param>
    /// <param name="read">The version of what it printed; none where that says none.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    public async Task<string?> UnreadAsync(RedRunEnded ended, string program, IReadOnlyList<string> arguments, Func<string, string?> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ended);
        ArgumentNullException.ThrowIfNull(read);

        try
        {
            var answer = await ended.Tests.Ask(ended.Command with { Program = program, Arguments = arguments }, cancellationToken).ConfigureAwait(false);

            return answer.ExitCode != 0 || read(answer.Output) is not { Length: > 0 } version ? $"{_runner} did not say its version, asked: {answer.Said}"
                : Unknown(version) is { } unknown ? $"it is {unknown}"
                : null;
        }
        catch (Exception caught) when (KnownCauses.Answerable(caught) || caught is ProgramStartException)
        {
            return $"{_runner} could not be asked its version, so whether its code was read is not known";
        }
    }
}
