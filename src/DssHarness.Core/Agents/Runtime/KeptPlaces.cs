using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Output;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// How a step is told where a thing the engine keeps for it is - the one owner of it: a step that reads files, one offered
/// <c>view_file</c>, is told the thing's path; any other step is told the id its <c>read_result</c> reads the thing by - so
/// a step is never told a path it cannot open, and every thing it is told of is read by what it is told. These are the
/// places of its own conversation's calls - a call's whole result by the call's id (<see cref="OfCall"/>,
/// <see cref="WholeIn"/>) - which a record names without its conversation's directory; any other file the engine hands
/// the conversation is named by the places of that directory (<see cref="HandedPlaces"/>), made of these.
/// </summary>
public sealed class KeptPlaces
{
    private KeptPlaces(bool paths) => Paths = paths;

    /// <summary>The places of a conversation told no path, whatever its step may open: each thing by the id <c>read_result</c> reads it by.</summary>
    internal static KeptPlaces ByIds { get; } = new(paths: false);

    /// <summary>Whether the step is told paths: it is offered <c>view_file</c>, which opens them.</summary>
    public bool Paths { get; }

    /// <summary>How the step whose ground is <paramref name="ground"/> is told where its own conversation's calls' whole results are.</summary>
    /// <param name="ground">The step's ground.</param>
    public static KeptPlaces OfCalls(AgentPolicyGround ground)
    {
        ArgumentNullException.ThrowIfNull(ground);

        return new(AgentTools.GivenOn(ground, AgentTools.ViewFile));
    }

    /// <summary>
    /// What the first page of a call's own answer says after its counts of where the whole is: the file, to a step told
    /// paths; nothing to any other, the page's header already naming the id <c>read_result</c> gives the next page by
    /// (<see cref="KeptResults.AskOf"/>).
    /// </summary>
    /// <param name="file">The call's file.</param>
    public string? WholeIn(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return Paths ? $"the whole is '{file}'" : null;
    }

    /// <summary>Where the whole result of the conversation's own call <paramref name="id"/>, kept in <paramref name="file"/>, is: its file, or its call's id.</summary>
    /// <param name="id">The call's id.</param>
    /// <param name="file">The call's file (<see cref="AgentCallRecords.ResultFile"/>).</param>
    public string OfCall(string id, string file)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return Paths ? $"'{file}'" : ById(id);
    }

    /// <summary>A thing named by the id <c>read_result</c> reads it by.</summary>
    /// <param name="id">The id.</param>
    internal static string ById(string id) => $"'{ReportText.Printable(id)}', which {AgentTools.ReadResult} gives page by page";
}
