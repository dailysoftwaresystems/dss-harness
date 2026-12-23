using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>Reads the action files a test writes: the real file system, this platform, and output nobody reads.</summary>
internal static class ActionKit
{
    /// <summary>The parser a test reads an action file with.</summary>
    public static ActionFileParser Parser()
        => new(
            new PhysicalFileSystem(FilePermissionsFactory.Create()),
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false),
            new HostPlatform());

    /// <summary><paramref name="text"/>, read as the action file at <paramref name="path"/>.</summary>
    public static ActionFile Parse(string path, string text) => Parser().Parse(path, text);

    /// <summary>
    /// Place tables an agent's value is judged by that let every path through: for a test of an agent's values that name
    /// no path, or whose places are not what it holds - an agent's value is never given without a judge of its places.
    /// </summary>
    public static Func<string, PathAccess, string?> Anywhere { get; } = (_, _) => null;

    /// <summary><paramref name="values"/>, given by an agent's call whose place tables let every path through (<see cref="Anywhere"/>).</summary>
    /// <param name="values">The values, by input name.</param>
    public static InputsGiven ByAnAgent(IReadOnlyDictionary<string, string> values) => InputsGiven.Agent(values, Anywhere);

    /// <summary>
    /// <paramref name="values"/>, given by <paramref name="by"/> - an agent's call, or a run step that read
    /// <paramref name="agentMade"/> from what an agent produced, each judged by place tables that let every path through
    /// (<see cref="Anywhere"/>) - for a test that reads each giver alike.
    /// </summary>
    /// <param name="by">Who gave them.</param>
    /// <param name="values">The values, by input name.</param>
    /// <param name="agentMade">For a run step's, the names it read from what an agent produced.</param>
    public static InputsGiven GivenBy(InputsGivenBy by, IReadOnlyDictionary<string, string> values, params string[] agentMade) => by switch
    {
        InputsGivenBy.Agent => ByAnAgent(values),
        InputsGivenBy.Step => InputsGiven.Step(values, agentMade, Anywhere),
        _ => InputsGiven.Person(values),
    };
}
