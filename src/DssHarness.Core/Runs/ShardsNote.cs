using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Runs;

/// <summary>
/// What the process that runs a leg on another machine says of the leg's shards to the machine that dispatched it, as a
/// note of one line of JSON: that they are ready to start, asking how many of them may run at once, which is answered by a
/// <see cref="ShardsLet"/>; and that none of those it was let run runs any more, which is not answered. A leg in a WSL
/// distribution of that machine asks alike for one of its process slots for each heavy program it is about to run, named
/// (<see cref="Unit"/>) and saying why it is heavy where it says (<see cref="Why"/>), and says alike once the program has ended.
/// </summary>
/// <param name="Ask">What tells one ask from any other, one word: told again, it is the same ask.</param>
/// <param name="Shards">How many could run at once, at least one; <see langword="null"/> where none runs any more.</param>
/// <param name="Agent">
/// Where it asks, the process on its machine that serves the leg's command, which outlives all that command starts.
/// </param>
/// <param name="Unit">
/// Where it asks for a heavy program's slot rather than for its shards, the program, as the leg's units name it - one slot
/// asked for (<paramref name="Shards"/> one); <see langword="null"/> otherwise, and where it says the ask has ended.
/// </param>
/// <param name="AtOnce">
/// Where it asks for a heavy program's slot, true where the program does not wait for one - its run lowers the machine's
/// load, a set-up's down command - so it is answered by the first look: a slot free then, or none
/// (<see cref="UnitAdmission.Waits"/>); <see langword="null"/> otherwise, and never written.
/// </param>
/// <param name="Why">
/// Where it asks for a heavy program's slot, why the program is heavy, where something says
/// (<see cref="UnitAdmission.Why"/>): said after each line its admission there says, and after its refusal, which it is
/// answered; <see langword="null"/> otherwise, and never written.
/// </param>
internal sealed record ShardsNote(string Ask, int? Shards = null, HostProcess? Agent = null, string? Unit = null, bool? AtOnce = null, string? Why = null)
{
    /// <summary>The kind of the note.</summary>
    public const string Kind = "shards";

    /// <summary>The note's text.</summary>
    public string Write() => JsonSerializer.Serialize(this, JsonStateFile.LineOptions);

    /// <summary>
    /// Reads a note's text; <see langword="null"/> where it is none this build writes, as a damaged one is not. An ask is
    /// told again, and what ends it ends with its command at the latest.
    /// </summary>
    /// <param name="text">The text.</param>
    public static ShardsNote? Read(string text)
    {
        try
        {
            var note = JsonSerializer.Deserialize<ShardsNote>(text, JsonStateFile.LineOptions);

            return note is { Shards: null, Agent: null, Unit: null, AtOnce: null, Why: null } or { Shards: > 0, Agent: not null, Unit: null, AtOnce: null, Why: null }
                or { Shards: 1, Agent: not null, Unit.Length: > 0, AtOnce: null or true, Why: null or { Length: > 0 } }
                ? note
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Asks the machine that dispatched the leg how many of its shards may run at once, now that they are ready to start,
    /// and tells it that none of them runs any more once what it answered is disposed: at once where none is to run, so
    /// that nothing is held there for one that never does.
    /// </summary>
    /// <param name="asks">Asks it.</param>
    /// <param name="shards">How many could run at once, at least one.</param>
    /// <param name="cancellationToken">Stops the wait for its answer.</param>
    /// <exception cref="UntoldPathException">
    /// The machine that dispatched the leg met its slot records past a place the walk could not see past, holding what was
    /// asked for: raised here as that machine met it (<see cref="ShardsLet.Untold"/>).
    /// </exception>
    public static Task<ShardGrant> AskAsync(HostAsks asks, int shards, CancellationToken cancellationToken)
        => AskAsync(asks, shards, unit: null, atOnce: false, why: null, cancellationToken);

    /// <summary>
    /// Asks the machine that dispatched the leg as <see cref="AskAsync(HostAsks, int, CancellationToken)"/> asks, for its
    /// shards, or, where <paramref name="unit"/> names a heavy program the leg is about to run, for one of its process slots
    /// for it - answered by the first look there where <paramref name="atOnce"/> says the program does not wait, and saying
    /// why it is heavy where <paramref name="why"/> does: told once the program has ended, as what is answered is disposed.
    /// </summary>
    /// <param name="asks">Asks it.</param>
    /// <param name="shards">How many could run at once, at least one: one for a heavy program.</param>
    /// <param name="unit">The heavy program, as the leg's units name it; <see langword="null"/> where the shards are asked for.</param>
    /// <param name="atOnce">Whether the heavy program takes a slot free at once or none, waiting for none.</param>
    /// <param name="why">Why the heavy program is heavy (<see cref="Why"/>); <see langword="null"/> where nothing says.</param>
    /// <param name="cancellationToken">Stops the wait for its answer.</param>
    /// <exception cref="UntoldPathException">
    /// The machine that dispatched the leg met its slot records past a place the walk could not see past, holding what was
    /// asked for: raised here as that machine met it (<see cref="ShardsLet.Untold"/>), told at once that none runs.
    /// </exception>
    public static async Task<ShardGrant> AskAsync(HostAsks asks, int shards, string? unit, bool atOnce, string? why, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asks);
        ArgumentOutOfRangeException.ThrowIfLessThan(shards, 1);

        if (unit is not null && shards != 1)
        {
            throw new ArgumentOutOfRangeException(nameof(shards), shards, "A heavy program asks for one slot.");
        }

        if (atOnce && unit is null)
        {
            throw new ArgumentException("Only a heavy program's slot is asked for at once.", nameof(atOnce));
        }

        if (why is not null && (unit is null || why.Length == 0))
        {
            throw new ArgumentException("Only a heavy program's slot is asked for saying why it is heavy, and in words.", nameof(why));
        }

        var ask = HostAgentProtocol.NewNonce();
        ShardsLet let;

        try
        {
            let = ShardsLet.Read(await asks.AskAsync(Kind, ask, new ShardsNote(ask, shards, asks.Agent, unit, atOnce ? true : null, why).Write(), cancellationToken).ConfigureAwait(false));
        }
        catch
        {
            Ended();
            throw;
        }

        if (let.Shards is { } count)
        {
            return ShardGrant.Of(count, Ended);
        }

        Ended();

        return let.Untold is { } untold ? throw untold.Raised() : ShardGrant.Refused(let.Refused!);

        void Ended() => asks.Tell(Kind, new ShardsNote(ask).Write());
    }
}

/// <summary>What a leg's process on another machine is answered where it asks how many of its shards may run at once (<see cref="ShardsNote"/>).</summary>
/// <param name="Shards">How many may, until it says that none runs any more; <see langword="null"/> where none may.</param>
/// <param name="Refused">Why none may; <see langword="null"/> where some may, or a place was met.</param>
/// <param name="Untold">
/// The place the walk could not see past that the machine that dispatched the leg met holding what was asked for - its slot
/// records leading past one - which the process raises as its own ask would meet it (<see cref="UntoldPlace"/>), so the
/// leg's one keeper of the place keeps it and its run ends refused naming it (<see cref="Execution.UnansweredSlots"/>):
/// never a refusal, which would leave the leg's down commands asking those records again. <see langword="null"/> where
/// none was met.
/// </param>
internal sealed record ShardsLet(int? Shards = null, string? Refused = null, UntoldPlace? Untold = null)
{
    /// <summary>The answer's text.</summary>
    public string Write() => JsonSerializer.Serialize(this, JsonStateFile.LineOptions);

    /// <summary>Reads an answer's text: one this build does not write lets none run, and says so.</summary>
    /// <param name="text">The text.</param>
    public static ShardsLet Read(string text)
    {
        try
        {
            var let = JsonSerializer.Deserialize<ShardsLet>(text, JsonStateFile.LineOptions);

            if (let is { Shards: > 0, Refused: null, Untold: null } or { Shards: null, Refused.Length: > 0, Untold: null }
                or { Shards: null, Refused: null, Untold: { Path: not null, Place: not null, Why: not null } })
            {
                return let;
            }
        }
        catch (JsonException)
        {
            // Said below.
        }

        return new ShardsLet(Refused: $"the machine that dispatched the leg did not say how many of its shards may run at once, but '{text}'");
    }
}
