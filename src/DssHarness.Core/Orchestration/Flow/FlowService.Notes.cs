using System.Globalization;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>A person's note to the agent at work on one work item of a run (<c>note-agent</c>).</content>
public sealed partial class FlowService
{
    /// <summary>The command's name.</summary>
    public const string NoteCommand = "note-agent";

    /// <inheritdoc/>
    public async Task<CommandOutcome> NoteAsync(string startDirectory, string run, string item, string text, bool json, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);
        ArgumentNullException.ThrowIfNull(item);

        if (string.IsNullOrWhiteSpace(text))
        {
            return CommandOutcome.Usage("the note is empty; give it as the command's own argument");
        }

        var (refused, context, layout) = await LoadAsync(startDirectory, run, cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return refused;
        }

        FlowFile? flow;

        try
        {
            flow = _store.ReadToChange(() => _store.ReadFlow(layout));
        }
        catch (Exception unread) when (KnownCauses.Unplaced(unread))
        {
            // The state's own failure, said once and in its own words, as every command that reads it says it.
            var failed = FlowStateFailedException.Raised(unread);
            return NothingAsked(layout, NoteCommand, RunEnd.OfItsRecords(new CommandOutcome(failed.ExitCode, failed.Message)), json, said: PlaceMet.Of(failed), stateFailed: true);
        }

        if (flow is null)
        {
            return Refuse(layout, NoteCommand, $"'{layout.FlowFile}' is not there, so run '{layout.Name}' holds no work item to send a note to", json);
        }

        var (slice, unnamed) = FlowSlices.Of(flow, FlowItems.Of(flow)).Find(item, "--item");

        if (slice is null)
        {
            return NothingAsked(layout, NoteCommand, RunEnd.OfItsRecords(CommandOutcome.Usage(unnamed!)), json);
        }

        var instead = $"{AmendCommand} {run} \"<what to do instead>\" --item \"{slice.Name}\"";

        if (slice.Standing == FlowSliceStanding.NotBegun)
        {
            return Refuse(layout, NoteCommand, $"no agent works on work item '{slice.Name}' yet, so nothing was sent; {instead} changes what it is to do", json);
        }

        if (slice.Standing == FlowSliceStanding.Over)
        {
            return Refuse(layout, NoteCommand, $"work item '{slice.Name}' is over, so no agent is left to read a note and nothing was sent; {instead} asks for more of it", json);
        }

        var (mask, unmasked, _) = MaskOf(context!);
        var said = mask?.Redact(text) ?? text;
        FlowNote? sent = null;
        var before = false;

        if (HandOver(
            layout,
            NoteCommand,
            () => (sent, before) = _store.AddNote(layout, id => new FlowNote(id, _clock.GetUtcNow(), new FlowNoteTo(slice.Named.Item!, slice.Name), said)),
            json) is { } notHanded)
        {
            return notHanded;
        }

        SayUnmasked(NoteCommand, unmasked);

        var outcome = before
            ? new CommandOutcome(HarnessExit.Success, $"work item '{slice.Name}' of run '{run}' was sent the same note before, as {sent!.Id}; nothing was sent again")
            : new CommandOutcome(
                HarnessExit.Success,
                $"note {sent!.Id} is sent to the agent of work item '{slice.Name}' of run '{run}'",
                [
                    $"an engine running the run reads it within {_timings.PollEvery.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s and gives it between the turns of the agent that writes the item's code, or as its next step begins; where none runs, the run's next session does",
                    $"{ReadReportCommand} {run} says when it was given, which is not that it was acted on",
                    $"it is a hint and changes nothing of the plan: {instead} does",
                ]);

        return Ended(layout, NoteCommand, outcome, json, records: [new FlowRecordPath("notes", layout.NotesFile)]);
    }
}
