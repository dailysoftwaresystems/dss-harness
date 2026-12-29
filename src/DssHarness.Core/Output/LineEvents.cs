namespace DssHarness.Core.Output;

/// <summary>
/// A line the harness itself wrote, through one of the five members of <see cref="IHarnessOutput"/> that write a line
/// of its own - <see cref="IHarnessOutput.Ok"/>, <see cref="IHarnessOutput.Fail"/>, <see cref="IHarnessOutput.Warn"/>,
/// <see cref="IHarnessOutput.Info"/> and <see cref="IHarnessOutput.Detail"/>: the adaptation of a legacy call into an
/// event, and the one definition of the line.
/// </summary>
/// <param name="Kind">Which member's line this is.</param>
/// <param name="Command">The command the line names; <see langword="null"/> only where the member takes none, which none does.</param>
/// <param name="Message">The message as it was given, before the home shorthand and the quoted-line exemption are applied at the rendering.</param>
/// <param name="WatchedOnly">Whether only one who watches is shown it (<see cref="TextForm.WatchedOnly"/>).</param>
public sealed record TextLine(LineKind Kind, string Command, string Message, bool WatchedOnly = false) : RunEvent
{
    /// <inheritdoc/>
    public override IEnumerable<TextForm> TextForms()
        => [new(Kind, Command, Message, VerboseOnly: Kind == LineKind.Detail, WatchedOnly: WatchedOnly)];
}

/// <summary>
/// A line of a child process's own output, passed through as it came, on the stream of its own - and the stream a
/// host's notes ride on, read back by the machine that asked and never shortened by the home shorthand.
/// </summary>
/// <param name="IsError">Whether the line is the child's error output.</param>
/// <param name="Line">The line as the child wrote it.</param>
public sealed record PassthroughLine(bool IsError, string Line) : RunEvent
{
    /// <inheritdoc/>
    public override IEnumerable<TextForm> TextForms()
        => [new(IsError ? LineKind.RawError : LineKind.Raw, null, Line)];
}

/// <summary>A piece of a command's answer, written unprefixed to standard output: a listing, a detail block, a document.</summary>
/// <param name="Text">The text as the command gave it.</param>
public sealed record DataWritten(string Text) : RunEvent
{
    /// <inheritdoc/>
    public override IEnumerable<TextForm> TextForms()
        => [new(LineKind.Data, null, Text)];
}

/// <summary>
/// A record written to disk: a run's directory made, an orchestrator's or a step's record kept. Nothing the terminal
/// says - the path is already in the lines that name what was done - but the fact, with its path, for a front end.
/// </summary>
/// <param name="Kind">What the record is, in the words the details of the command that wrote it say.</param>
/// <param name="Path">Where the record is, absolute, as the writer that knows it gave it.</param>
public sealed record RecordWritten(string Kind, string Path) : RunEvent;

/// <summary>
/// Events a lagging sink could not be given: set down in the operation's event file to wait for it
/// (<see cref="EventSpill"/>), and not read back - said to it where they fell, with why, so a front end knows what it
/// missed and reads it from the run's own records. Nothing else ever keeps an event from a sink.
/// </summary>
/// <param name="Count">How many events were lost to the file.</param>
/// <param name="Why">Why the file could not be read back, in the system's words.</param>
public sealed record EventsUnread(long Count, string Why) : RunEvent;
