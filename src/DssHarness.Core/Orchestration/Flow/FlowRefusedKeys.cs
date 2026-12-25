using System.Globalization;
using System.Text.Json;
using DssHarness.Core.Agents;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The keys the providers refused in a run, by their names and never their values, kept in the run's own directory
/// (<see cref="OrchestratorLayout.RefusedKeysFile"/>): a key one step's provider refuses is passed over by every step that
/// starts after it in the same session of the run, said and never asked. Each line names the session it was refused in -
/// the run's owner as its claim wrote it - so a run resumed asks each key again: whoever resumed it may have put a good one
/// in the slot.
/// </summary>
/// <param name="fileSystem">The file system the record is kept on.</param>
/// <param name="store">Runs the record's reads and writes in the run's section, so two steps never lose one a line.</param>
/// <param name="clock">Times a wait for a program that holds the file.</param>
public sealed class FlowRefusedKeys(IFileSystem fileSystem, OrchestrationStore store, TimeProvider clock)
{
    /// <summary>What the record is, as the refusal of a line of it that does not read names it.</summary>
    public const string RecordKind = "the run's record of the keys its providers refused";

    /// <summary>The keys refused so far in <paramref name="session"/>; none where no session runs the run.</summary>
    /// <param name="run">The run.</param>
    /// <param name="session">
    /// The run's live owner: read as it is written by a step, which that very session runs, and through
    /// <see cref="FlowRunOwner.Live"/> by whoever may ask from outside it, for an owner whose process was killed stays written
    /// and runs nothing. Null where none is live.
    /// </param>
    /// <exception cref="Results.HarnessException">A whole line of the record does not read as one.</exception>
    public IReadOnlySet<string> Of(OrchestratorLayout run, RunOwner? session)
    {
        ArgumentNullException.ThrowIfNull(run);

        // No file, no key refused: nothing is asked of the run's section.
        if (session is null || !fileSystem.IsFileOrUnlooked(run.RefusedKeysFile))
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var path = run.RefusedKeysFile;
        var named = Named(session);

        return store.Exclusively(run, () => JsonStateFile.EachOfLog<RefusedKeyLine>(
                fileSystem,
                path,
                (number, why) => OrchestrationStore.Unreadable(
                    string.Create(CultureInfo.InvariantCulture, $"'{path}' is {RecordKind}, and does not read as one: line {number}: {why}."),
                    " Nothing was changed: remove the file, and each key is asked again.",
                    met: null))
            .Where(read => read.Torn is null && read.Record!.Session == named)
            .Select(read => read.Record!.Key)
            .ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>What a step of <paramref name="run"/> tells of each key its provider refuses, the moment it does.</summary>
    /// <param name="run">The run.</param>
    /// <param name="session">The run's live owner, as <see cref="Of"/> is given it; null where none is, and nothing is kept.</param>
    public IAgentRefusedKeySink? RecordingIn(OrchestratorLayout run, RunOwner? session)
    {
        ArgumentNullException.ThrowIfNull(run);
        return session is null ? null : new Recorder(this, run, Named(session));
    }

    /// <summary>A session, as each line names it: its owner's process and when it claimed the run.</summary>
    private static string Named(RunOwner owner)
        => string.Create(CultureInfo.InvariantCulture, $"{owner.Machine}/{owner.ProcessId}/{owner.StartedAt.UtcDateTime:O}");

    private void Record(OrchestratorLayout run, string session, string key)
    {
        // Appended whatever stop came: a step stopped as its key is refused leaves the next one not to ask it.
        store.Exclusively(
            run,
            () =>
            {
                using var log = AppendLog.OpenOnceFree(fileSystem, run.RefusedKeysFile, Waits.Told, clock, CancellationToken.None, GivenNone.Stands);
                log.Append(JsonSerializer.Serialize(new RefusedKeyLine(session, key), JsonStateFile.LineOptions));
                return true;
            },
            CancellationToken.None,
            GivenNone.Stands);
    }

    private sealed class Recorder(FlowRefusedKeys keys, OrchestratorLayout run, string session) : IAgentRefusedKeySink
    {
        /// <inheritdoc/>
        public void Refused(string key)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            keys.Record(run, session, key);
        }
    }
}

/// <summary>One line of the run's record of the keys its providers refused.</summary>
/// <param name="Session">The session of the run it was refused in.</param>
/// <param name="Key">The key's name, never its value.</param>
internal sealed record RefusedKeyLine(string Session, string Key);
