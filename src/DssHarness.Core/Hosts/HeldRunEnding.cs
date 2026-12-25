namespace DssHarness.Core.Hosts;

/// <summary>
/// How one held run ends for the machine that reads it (<see cref="HostAgentCall"/>): one state, changed only by whole
/// atomic transitions, which every taker goes through - each stream marking its part of the run's end, the try reading
/// whether that end is in, and a stop. The run's end is acknowledged on its input (<see cref="HostRunControl.Ack"/>) once
/// both its streams have been read to it - its relayed line and its completion line, in whichever order they come - by the
/// one mark that brings the second of them in: that mark claims the acknowledgement in the same transition that marks it,
/// so exactly one taker writes it, whichever stream marks its part last or both at once, and none once a stop has ended
/// the run's input or its keeper's defect has ended the run.
/// </summary>
/// <remarks>
/// The state is one immutable value (<see cref="HeldRunEndMarks"/>) replaced whole by a compare-and-set, never changed in
/// place and never under a lock: whether a mark claims the acknowledgement is decided by the one replacement that holds, so
/// no interleaving of the two streams' readers can claim it twice or leave it unclaimed - the type is the proof, with no
/// test hook inside it. A line is written only by the taker whose transition called for it, after that transition.
/// </remarks>
/// <param name="input">The input the run's machine holds open for it, where its acknowledgement or its stop is written.</param>
/// <param name="nonce">The run's nonce, which both those lines name.</param>
internal sealed class HeldRunEnding(HeldRunInput input, string nonce)
{
    private HeldRunEndMarks _marks = HeldRunEndMarks.None;

    /// <summary>The run's end as marked so far.</summary>
    internal HeldRunEndMarks Marks => Volatile.Read(ref _marks);

    /// <inheritdoc cref="HeldRunEndMarks.AllIn"/>
    public bool AllIn => Marks.AllIn;

    /// <summary>
    /// All the run wrote has been read - its relayed line came (<see cref="HostAgentProtocol.RelayedLine"/>) - which
    /// acknowledges its end where its completion line is in too.
    /// </summary>
    /// <returns>Whether this mark claimed the acknowledgement, and wrote it.</returns>
    public bool Relayed() => Mark(marks => marks with { Relayed = true });

    /// <summary>The run's completion line came, which acknowledges its end where all it wrote has been read too.</summary>
    /// <returns>Whether this mark claimed the acknowledgement, and wrote it.</returns>
    public bool Completed() => Mark(marks => marks with { Completed = true });

    /// <summary>
    /// The run's keeper failed as a defect, which the relaying agent said: the run's end - with no report to read as its
    /// result, or after the report it relayed, which stands as the result - so an acknowledgement not claimed yet never is:
    /// its host keeps what it recorded of the defect.
    /// </summary>
    public void Crashed() => Swap(marks => (marks with { Crashed = true }).Decided());

    /// <summary>
    /// Stops the run: its stop line written on its input, and the input then ended, so the run is stopped there at once
    /// and the agent relaying it ends as it reads the input's end. An acknowledgement not claimed yet never is.
    /// </summary>
    public void Stop()
    {
        Swap(marks => marks.Ack == HeldRunAck.Owed ? marks with { Ack = HeldRunAck.Refused } : marks);
        input.Write(HostAgentProtocol.ControlLine(nonce, HostRunControl.Stop));
        input.End();
    }

    /// <summary>
    /// Marks a part of the run's end, claiming the acknowledgement in the same transition where this mark brings both its
    /// streams' parts in, and writing it where it did.
    /// </summary>
    private bool Mark(Func<HeldRunEndMarks, HeldRunEndMarks> part)
    {
        var (was, now) = Swap(marks => part(marks).Decided());

        if (was.Ack != HeldRunAck.Owed || now.Ack != HeldRunAck.Claimed)
        {
            return false;
        }

        input.Write(HostAgentProtocol.ControlLine(nonce, HostRunControl.Ack));
        return true;
    }

    /// <summary>
    /// Replaces the marks with <paramref name="change"/> of them, atomically: read, changed, and set only where nothing set
    /// them meanwhile - otherwise read and changed again.
    /// </summary>
    /// <returns>The marks the transition held, and the marks it made of them.</returns>
    private (HeldRunEndMarks Was, HeldRunEndMarks Now) Swap(Func<HeldRunEndMarks, HeldRunEndMarks> change)
    {
        while (true)
        {
            var was = Volatile.Read(ref _marks);
            var now = change(was);

            if (ReferenceEquals(Interlocked.CompareExchange(ref _marks, now, was), was))
            {
                return (was, now);
            }
        }
    }
}

/// <summary>A held run's end as the machine that reads it has marked it so far (<see cref="HeldRunEnding"/>).</summary>
/// <param name="Relayed">All the run wrote has been read: its relayed line came.</param>
/// <param name="Completed">Its completion line came.</param>
/// <param name="Crashed">Its keeper failed as a defect, which the relaying agent said.</param>
/// <param name="Ack">Whose its acknowledgement is.</param>
internal sealed record HeldRunEndMarks(bool Relayed, bool Completed, bool Crashed, HeldRunAck Ack)
{
    /// <summary>Nothing of the run's end marked yet.</summary>
    public static HeldRunEndMarks None { get; } = new(Relayed: false, Completed: false, Crashed: false, HeldRunAck.Owed);

    /// <summary>
    /// Whether the run's end is in, as the try that read it takes it: its report - both its streams read to its end - or its
    /// keeper's defect said.
    /// </summary>
    public bool AllIn => Crashed || (Relayed && Completed);

    /// <summary>
    /// These marks with the acknowledgement decided where it is still owed: claimed once both streams' parts are in, refused
    /// once the keeper's defect ended the run.
    /// </summary>
    public HeldRunEndMarks Decided() => Ack != HeldRunAck.Owed ? this
        : Crashed ? this with { Ack = HeldRunAck.Refused }
        : Relayed && Completed ? this with { Ack = HeldRunAck.Claimed }
        : this;
}

/// <summary>Whose a held run's acknowledgement is (<see cref="HeldRunEndMarks.Ack"/>).</summary>
internal enum HeldRunAck
{
    /// <summary>Not decided yet: the run's end is not all in, and nothing has ended its input.</summary>
    Owed,

    /// <summary>Claimed by the mark that brought the run's end all in, which writes it: never claimed again.</summary>
    Claimed,

    /// <summary>Never written: a stop ended the run's input first, or its keeper's defect ended the run.</summary>
    Refused,
}
