using DssHarness.Core.Agents.Policy;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// How a step may reach a file the engine names to it (<see cref="HandedPlaces.Named"/>): by its path, by the id its
/// <c>read_result</c> reads it by, or not at all.
/// </summary>
public enum FileReach
{
    /// <summary>The step's roots hold the file and its policy lets it read it: a step that reads files opens it by its path.</summary>
    Opened,

    /// <summary>
    /// The step's roots do not hold the file - a record of the harness's beside them - and its policy's own rules do not deny
    /// it: it is read by the id its conversation's results keep it under, never by a path the step cannot open.
    /// </summary>
    Kept,

    /// <summary>The step's policy's own rules deny the file: it is named to the step by nothing.</summary>
    Denied,
}

/// <summary>
/// The one decision of how a step may reach a file the engine names or hands to it, whoever does - a leg tool's answer, a red
/// entry of its prompt, its continuation record.
/// </summary>
public static class FileReaches
{
    /// <summary>
    /// How a step whose roots and policy are <paramref name="places"/>' may reach <paramref name="file"/>: opened where its roots
    /// hold it and its policy lets it read it (<see cref="DecidedPlaces.Read"/>); denied where its policy's own rules deny it;
    /// else kept - a record of the harness's its roots do not hold.
    /// </summary>
    /// <param name="file">The file, absolute.</param>
    /// <param name="places">Where the step's tools reach and what its policy refuses.</param>
    public static FileReach Of(string file, DecidedPlaces places)
    {
        ArgumentNullException.ThrowIfNull(places);

        return places.Read(file).Full is not null ? FileReach.Opened
            : places.Policy.Read(file) is AgentPolicyAnswer.Denied ? FileReach.Denied
            : FileReach.Kept;
    }
}
