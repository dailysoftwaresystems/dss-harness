using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Execution;
using DssHarness.Core.Json;

namespace DssHarness.Core.Agents;

/// <summary>
/// What a run gives its <c>run_program</c> and <c>run_programs</c> calls beyond the step's own ground: the operating
/// system's isolation each program runs inside, whether it writes the tree, the machine's process slot a heavy one holds,
/// and which files this machine starts. Built where the run's leg tools are (<see cref="Orchestration.Flow.FlowLegTools"/>),
/// for a reason step and a side-task alike.
/// </summary>
/// <param name="Tree">The tree the agent works in: its own worktree, or the main checkout.</param>
/// <param name="WritesTree">
/// Whether a program writes the tree: where the agent writes it, narrowed to no paths, for a program's writes cannot be
/// held to them. Where it does not, the isolation gives the program the tree to read alone, and with no isolation on this
/// machine nothing holds it to that, so no program is run, whatever <c>agentPolicy.isolation</c> says - but where
/// <see cref="WritesNamed"/>.
/// </param>
/// <param name="AgentPlaces">Every place an agent's work can write on this machine, but what one program's own isolation gives it: no program is found there by its name, and no script there that a shell runs is run.</param>
/// <param name="Isolate">Decides the isolation one program runs inside, given the program as the call names it, as every build and test of agents' work is decided one.</param>
/// <param name="IsExecutable">Whether a file is one this machine starts.</param>
public sealed record AgentPrograms(
    string Tree,
    bool WritesTree,
    IReadOnlyList<string> AgentPlaces,
    Func<string?, CancellationToken, Task<ExecutionIsolation>> Isolate,
    Func<string, bool> IsExecutable)
{
    /// <summary>Whether a file only stands in the place of a program that is not installed (<see cref="Platform.IFilePermissions.StandsIn"/>), which a refusal then names; none does where nothing says so.</summary>
    public Func<string, bool> StandsIn { get; init; } = _ => false;

    /// <summary>
    /// Whether the agent writes named paths alone of a tree of its own, which no other step works in meanwhile and whose fold
    /// takes nothing outside them. Where the machine has no isolation a program is run there all the same, as the step's builds
    /// are, and what it changed outside them is put right and said once it ended.
    /// </summary>
    public bool WritesNamed { get; init; }

    /// <summary>
    /// Takes one of this machine's process slots for a program that builds or runs tests, for exactly its run, given where it
    /// starts, why it is heavy where its words do not say, and what says where a wait stands; null where the machine's load
    /// is held by nothing here.
    /// </summary>
    public Func<string, string?, Action<string>, CancellationToken, Task<Admission?>>? TakeSlot { get; init; }
}

/// <summary>One program a call names: the program, its words, and the file its output is written to where one is named.</summary>
/// <param name="Program">The program, by its name on the PATH or by a path.</param>
/// <param name="Arguments">Its arguments, each one word.</param>
/// <param name="Out">The file its output is written to; null where the answer holds it.</param>
/// <param name="Directory">The folder of the agent's own tree it starts in; null for the agent's working directory.</param>
public sealed record AgentProgramCall(string Program, IReadOnlyList<string> Arguments, string? Out, string? Directory = null);

/// <summary>What <c>run_program</c> and <c>run_programs</c> are named, told they do and take.</summary>
public static class AgentProgramCalls
{
    /// <summary><c>run_program</c>'s name: one program.</summary>
    public const string ToolName = "run_program";

    /// <summary><c>run_programs</c>' name: a list of programs, in turn.</summary>
    public const string ListToolName = "run_programs";

    /// <summary>The member of <c>run_programs</c>' input that holds its list.</summary>
    public const string ListMember = "programs";

    /// <summary>What parts how each program of a list came out from what each printed, in <c>run_programs</c>' answer.</summary>
    internal const string WhatEachPrinted = "What each printed:";

    /// <summary>Whether <paramref name="tool"/> is one of the two.</summary>
    /// <param name="tool">The tool, by the runtime's name.</param>
    public static bool IsOne(string tool) => tool is ToolName or ListToolName;

    private const string Bounds =
        "Never a shell: no pipe, no variable, no wildcard, and a shell, a shell script of the repository or of yours, a batch file, and a program that only starts another (env, xargs, sudo) "
        + "are refused, as are git and dssharness, which have tools of their own. The program is found on the PATH, or by a path; it starts in your working "
        + "directory, or in the folder directory names, given no input. What web_download kept is data: a program that only reads takes it (cat, grep, jq), and so does a script or a program of your own, named by its path, as its arguments. "
        + "It is never run, built, loaded, installed, copied or unpacked by one: web_download itself unpacks an archive, with unpack: true. An argument that is a path must lead inside your roots, and code written out as one (python -c, node -e) is run as a script of yours is, so keep scripts and outputs under " + Policy.AgentScratch.DirectoryName + "/, and write options "
        + "with -, for a word beginning with / is a path. It runs inside the isolation every build of agents' work runs in, and all it started ends with it.";

    /// <summary>What a program does that does not take a refused write for its end, as Python's <c>tempfile</c> does on Windows: it goes on to the next name, two thousand million times.</summary>
    internal const string TriesOn = "a program that takes a refusal for a name already taken, as Python's tempfile does on Windows, tries the next name without end";

    /// <summary>What a program may write of the agent's tree, and where its temporary files go: the one owner of it, for what the two tools say beforehand and for what an answer says of a program that does not end.</summary>
    /// <param name="writesTree">Whether it writes the tree (<see cref="AgentPrograms.WritesTree"/>).</param>
    internal static string MayWrite(bool writesTree) => writesTree
        ? $"A program may write your tree; its temporary files go where its language puts them by itself, or below {Policy.AgentScratch.DirectoryName}/."
        : $"Of your tree a program writes {Policy.AgentScratch.DirectoryName}/ alone and only reads the rest, whatever your other tools may write: its outputs go there, and its temporary files there or where its language puts "
            + $"them by itself, never into another folder of the tree - {TriesOn}.";

    /// <summary>What <c>run_program</c> is told it does.</summary>
    /// <param name="writesTree">Whether a program writes the tree (<see cref="AgentPrograms.WritesTree"/>).</param>
    public static string Told(bool writesTree)
        => "Runs one program with its arguments, each a word of its own handed to it exactly as given, and answers its exit code and its output - or, with out, "
            + "the exit code and the file the output was written to. " + Bounds + " " + MayWrite(writesTree) + " " + Runtime.AgentTools.PagedAnswer;

    /// <summary>What <c>run_programs</c> is told it does.</summary>
    /// <param name="writesTree">Whether a program writes the tree (<see cref="AgentPrograms.WritesTree"/>).</param>
    public static string ListTold(bool writesTree)
        => "Runs a list of programs one after another, each as run_program runs one. The first that exits other than 0, or is refused, stops the list: the "
            + "answer says each one's exit code, which were not run, and the output of each that ran. " + Bounds + " " + MayWrite(writesTree) + " " + Runtime.AgentTools.PagedAnswer;

    /// <summary>What <c>run_program</c> takes, as its input schema says it.</summary>
    public static string Asked { get; } = One().ToText(AgentEnvelope.Written);

    /// <summary>What <c>run_programs</c> takes, as its input schema says it.</summary>
    public static string ListAsked { get; } = new JsonObject
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray(ListMember),
        ["properties"] = new JsonObject
        {
            [ListMember] = new JsonObject { ["type"] = "array", ["items"] = One(), ["minItems"] = 1, ["description"] = "The programs, in the order they run." },
        },
    }.ToText(AgentEnvelope.Written);

    /// <summary>One program as either tool takes it.</summary>
    private static JsonObject One() => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray("program"),
        ["properties"] = new JsonObject
        {
            ["program"] = new JsonObject { ["type"] = "string", ["description"] = "The program: a name found on the PATH (python), or a path." },
            ["args"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "Its arguments, each one word; none where it is left out." },
            ["out"] = new JsonObject { ["type"] = "string", ["description"] = "A file you may write that its output is written to, such as " + Policy.AgentScratch.DirectoryName + "/found.txt; never one git tracks." },
            ["directory"] = new JsonObject { ["type"] = "string", ["description"] = "The folder of your own tree it starts in, such as tools/web, which relative paths in program and args are then read from; your working directory where it is left out. npm and composer are told their project's folder by this alone." },
        },
    };

    /// <summary>The program <paramref name="input"/> names, held to the schema already.</summary>
    /// <param name="input">A call's input, or one of a list's.</param>
    public static AgentProgramCall Read(JsonObject input)
    {
        ArgumentNullException.ThrowIfNull(input);

        return new AgentProgramCall(
            input["program"]!.GetValue<string>(),
            input["args"] is JsonArray given ? [.. given.Select(argument => argument!.GetValue<string>())] : [],
            input["out"]?.GetValue<string>(),
            input["directory"]?.GetValue<string>());
    }
}
