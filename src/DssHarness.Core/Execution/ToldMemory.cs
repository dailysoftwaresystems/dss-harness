using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;

namespace DssHarness.Core.Execution;

/// <summary>
/// What a leg takes of the memory in a WSL distribution, as the process that runs it there tells the machine that dispatched it, which holds its slot and claims its
/// memory (<see cref="CountedLeg.Hears"/>): a note of one line of JSON as it grew by a tenth, as it comes to rest, and as the leg's work ends - never at each look.
/// </summary>
/// <param name="Took">The most it held at once so far, in bytes; 0 where nothing of it was started or could be read.</param>
/// <param name="Rests">Whether it is at rest (<see cref="MemoryGrowth"/>).</param>
/// <param name="Ended">Whether the leg's work has ended there: no note of it follows.</param>
internal sealed record MemoryNote(long Took, bool Rests = false, bool Ended = false)
{
    /// <summary>The kind of the note.</summary>
    public const string Kind = "memory";

    /// <summary>The note's text.</summary>
    public string Write() => JsonSerializer.Serialize(this, JsonStateFile.LineOptions);

    /// <summary>Reads a note's text; <see langword="null"/> where it is none this build writes, as a damaged one is not: what was told before it stands.</summary>
    /// <param name="text">The text.</param>
    public static MemoryNote? Read(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<MemoryNote>(text, JsonStateFile.LineOptions) is { Took: >= 0 } note ? note : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Counts what the calling operation starts from here on, and tells it as <see cref="MemoryNote"/>s till it is disposed.</summary>
internal sealed class ToldMemory : IDisposable
{
    private readonly long _began = TimeProvider.System.GetTimestamp();
    private readonly MemoryGrowth _growth;
    private readonly Action<string, string> _tell;
    private readonly MemoryLooks _looks;

    /// <summary>Counts from here on.</summary>
    /// <param name="rests">How long it must not have grown to be at rest, as the machine that asked says (<see cref="HostAgentRequest.MemoryRestSeconds"/>).</param>
    /// <param name="tell">Tells that machine a note, given its kind and its text.</param>
    public ToldMemory(TimeSpan rests, Action<string, string> tell)
    {
        (_growth, _tell) = (new MemoryGrowth(rests), tell);
        _looks = new MemoryLooks(Look);
    }

    /// <summary>Ends the counting, and tells the most the leg took.</summary>
    public void Dispose()
    {
        using (_looks)
        {
            Tell(new MemoryNote(_looks.End() ?? 0, Ended: true));
        }
    }

    private void Look(long? peak)
    {
        if (_growth.Look(peak ?? 0, TimeProvider.System.GetElapsedTime(_began)) is (var took, var rests))
        {
            Tell(new MemoryNote(took, rests));
        }
    }

    private void Tell(MemoryNote note) => _tell(MemoryNote.Kind, note.Write());
}
