using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Runs;

/// <summary>
/// What the process that runs a leg on another machine says of the leg's shards to the machine that dispatched it, as a
/// note of one line of JSON: that they are ready to start, asking how many of them may run at once, which is answered by a
/// <see cref="ShardsLet"/>; and that none of those it was let run runs any more, which is not answered.
/// </summary>
/// <param name="Ask">What tells one ask from any other, one word: told again, it is the same ask.</param>
/// <param name="Shards">How many could run at once, at least one; <see langword="null"/> where none runs any more.</param>
/// <param name="Agent">
/// Where it asks, the process on its machine that serves the leg's command, which outlives all that command starts.
/// </param>
internal sealed record ShardsNote(string Ask, int? Shards = null, HostProcess? Agent = null)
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

            return note is { Shards: null, Agent: null } or { Shards: > 0, Agent: not null } ? note : null;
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
    public static async Task<ShardGrant> AskAsync(HostAsks asks, int shards, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asks);
        ArgumentOutOfRangeException.ThrowIfLessThan(shards, 1);

        var ask = HostAgentProtocol.NewNonce();
        ShardsLet let;

        try
        {
            let = ShardsLet.Read(await asks.AskAsync(Kind, ask, new ShardsNote(ask, shards, asks.Agent).Write(), cancellationToken).ConfigureAwait(false));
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

        return ShardGrant.Refused(let.Refused!);

        void Ended() => asks.Tell(Kind, new ShardsNote(ask).Write());
    }
}

/// <summary>What a leg's process on another machine is answered where it asks how many of its shards may run at once (<see cref="ShardsNote"/>).</summary>
/// <param name="Shards">How many may, until it says that none runs any more; <see langword="null"/> where none may.</param>
/// <param name="Refused">Why none may; <see langword="null"/> where some may.</param>
internal sealed record ShardsLet(int? Shards = null, string? Refused = null)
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

            if (let is { Shards: > 0, Refused: null } or { Shards: null, Refused.Length: > 0 })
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
