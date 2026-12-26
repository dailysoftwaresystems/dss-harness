using System.Text.Json;
using DssHarness.Core.Json;

namespace DssHarness.Core.Execution;

/// <summary>
/// The heavy leg a command of this tool runs within, as what the leg starts is told it (<see cref="LegAdmission.HeavyLegVariable"/>):
/// the leg waits for that command, so the command's legs never wait for the leg.
/// </summary>
/// <param name="Record">The slots' record the leg's entry is in: another machine's, or another user's, tells nothing here.</param>
/// <param name="ProcessId">The process that asked for it.</param>
/// <param name="RunId">Its run.</param>
/// <param name="Leg">The leg, or a unit of its work, as its entry names it.</param>
internal sealed record HeavyLegTold(string Record, int ProcessId, string RunId, string Leg)
{
    private static readonly JsonSerializerOptions Options = JsonDepth.Serializer(JsonSerializerOptions.Default);

    /// <summary>What the children of the leg <paramref name="entry"/> records in <paramref name="record"/> are told.</summary>
    /// <param name="record">The slots' record.</param>
    /// <param name="entry">The leg's entry.</param>
    public static string Of(string record, SlotEntry entry)
        => JsonSerializer.Serialize(new HeavyLegTold(record, entry.ProcessId, entry.RunId, entry.Leg), Options);

    /// <summary>What <paramref name="told"/> says; <see langword="null"/> where it says nothing this tool wrote.</summary>
    /// <param name="told">The variable's value.</param>
    public static HeavyLegTold? Read(string? told)
    {
        if (string.IsNullOrEmpty(told))
        {
            return null;
        }

        try
        {
            var document = JsonDepth.ParseDocument(told);

            // A member left out is read as null whatever its type says, and names no entry.
            return document.RootElement.Deserialize<HeavyLegTold>(Options) is { Record: not null, RunId: not null, Leg: not null } leg ? leg : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="told"/> is there and says nothing this tool wrote: no leg, which the leg that asks says.</summary>
    /// <param name="told">The variable's value.</param>
    public static bool Unread(string? told) => !string.IsNullOrEmpty(told) && Read(told) is null;

    /// <summary>Whether <paramref name="entry"/> is the leg's.</summary>
    /// <param name="entry">An entry of the record.</param>
    public bool Names(SlotEntry entry)
        => entry.ProcessId == ProcessId && string.Equals(entry.RunId, RunId, StringComparison.Ordinal) && string.Equals(entry.Leg, Leg, StringComparison.Ordinal);
}

/// <summary>
/// How long a leg that asks its machine more than once - its slot given back while another run held what it builds in - has
/// waited to be let start so far: its next ask goes on from there, so its line says the whole and its limit is over the whole.
/// </summary>
public sealed class AdmissionWaited
{
    /// <summary>How long its asks waited.</summary>
    public TimeSpan Whole { get; set; }

    /// <summary>How much of it was behind its own command's legs alone, which its limit does not count.</summary>
    public TimeSpan Excused { get; set; }
}
