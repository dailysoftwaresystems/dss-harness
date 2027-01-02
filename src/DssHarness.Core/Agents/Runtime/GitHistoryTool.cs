using System.Text.Json.Nodes;
using DssHarness.Core.Json;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// What <c>git_history</c> is told it does and takes: its operations, each with the typed members it reads and those it
/// needs, and its schema - an <c>op</c> and those members alone, never an option or a word git would read as one, and a
/// commit named only as <see cref="AgentCommit"/> names one. The runtime runs each operation through the harness's own
/// git (<see cref="AgentToolRuntime"/>).
/// </summary>
public static class GitHistoryTool
{
    /// <summary>Each operation, by its name, with the members it reads and those of them it needs.</summary>
    public static IReadOnlyList<(string Op, IReadOnlyList<string> Reads, IReadOnlyList<string> Needs)> Operations { get; } =
    [
        ("log", ["from", "to", "paths", "format"], []),
        ("diff", ["from", "to", "paths", "names_only"], []),
        ("show", ["commit", "paths"], ["commit"]),
        ("file", ["commit", "path", "start_line", "end_line"], ["commit", "path"]),
        ("grep", ["commit", "pattern", "path", "glob", "case_insensitive", "context"], ["commit", "pattern"]),
        ("blame", ["path", "commit", "start_line", "end_line"], ["path"]),
        ("status", [], []),
        ("refs", [], []),
    ];

    /// <summary>The members that name a commit, each held to <see cref="AgentCommit"/>.</summary>
    public static IReadOnlyList<string> Commits { get; } = ["from", "to", "commit"];

    /// <summary>What the model is told the tool does.</summary>
    public static string Description { get; } =
        "Reads the history of the git repository your working directory is in, through this harness's own git - never a shell, never an option you write: "
        + "log - the commits of from..to (to is HEAD where it is left out; every commit to reaches where from is left out), or of those that change paths: each its short hash, date, author and subject, or with format full its whole message; "
        + "diff - the unified diff from the commit from (HEAD where both are left out) to the commit to, or to your tree's tracked files as they stand where to is left out, of paths where they are given, or with names_only each changed path and how (A added, D deleted, M modified, T its type changed); "
        + "show - a commit's message and its change against its first parent (against nothing for a first commit), of paths where they are given; "
        + "file - a file as a commit holds it, each line as '<line>\\t<text>', from start_line to end_line where they are given; "
        + "grep - every line of a commit's files a .NET regular expression matches, as search_files gives them (each file's path once, beneath it 'line: text', context lines as 'line- text'), path narrowing it to a file or a directory and glob the files, the harness's own files left out as search_files leaves them out, the pattern matched in time linear in each line; "
        + "blame - each line of a file at a commit (HEAD where it is left out) with the commit that last changed it, its date and author, then each of those commits' subject; "
        + "status - your tree's changes: staged, changed and untracked, each by path; "
        + "refs - HEAD and every ref of the repository's, each by its full name with the short id of what it names, a tag peeled to what the tag names. "
        + $"A commit is named by {AgentCommit.Named}: no member takes git's revision grammar. "
        + "Each of paths is a file, a directory with all beneath it, or a pattern, read as a work item's owned paths are: '*' and '?' within a name, '**' for any directories, '{a,b}', '[a-z]' and '[!x]', from the directory the path is written from, so '*.md' is that directory's own and '**/*.md' names any depth. One that takes no changed file is named at the answer's end. "
        + "A path in a submodule is read in that submodule's own history: a commit of your repository stands there for the one it records of it, and with no path given, or one above the submodule, diff and show tell what changed in it after your repository's own change, where log and grep read your repository alone, grep naming each submodule it did not search. An answer that begins with 'not whole' names there each submodule that could not be read, with why: it tells nothing of what changed in one. "
        + "A path you give is relative to your working directory, or absolute within your roots; every path an answer gives is from the repository's root, as git names it. A file you may not read is left out of every answer and counted. "
        + AgentTools.PagedAnswer;

    /// <summary>The schema of its input: <c>op</c> one of the operations, every member any of them reads optional, nothing else taken.</summary>
    public static string Schema { get; } = new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["op"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. Operations.Select(operation => (JsonNode)operation.Op)]), ["description"] = "What to read." },
            ["from"] = AgentCommit.Schema("log, diff: the commit to read from; for diff, HEAD where to is left out too, and needed beside to."),
            ["to"] = AgentCommit.Schema("log, diff: the commit to read to; HEAD for log, your tree as it stands for diff, where it is left out."),
            ["commit"] = AgentCommit.Schema("show, file, grep, blame: the commit read; HEAD for blame where it is left out."),
            ["paths"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "log, diff, show: the paths read alone, each a file, a directory or a pattern ('src/**', 'src/*.{c,h}')." },
            ["path"] = Member("string", "file, blame: the file; grep: the file or the directory searched alone, the whole commit where it is left out."),
            ["format"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("subject", "full"), ["description"] = "log: subject (where it is left out) or full, each commit's whole message." },
            ["names_only"] = Member("boolean", "diff: each changed path and how, in place of the diff."),
            ["start_line"] = AgentTools.WholeNumber("file, blame: the first line, from 1.", 1),
            ["end_line"] = AgentTools.WholeNumber("file, blame: the last line, inclusive.", 1),
            ["pattern"] = Member("string", "grep: the regular expression, in .NET's grammar."),
            ["glob"] = AgentTools.Glob("grep: narrows the files searched to those whose path from the repository's root matches it."),
            ["case_insensitive"] = Member("boolean", "grep: whether case is folded."),
            ["context"] = AgentTools.WholeNumber("grep: how many lines before and after each hit are given, 0 or more.", 0),
        },
        ["required"] = new JsonArray("op"),
        ["additionalProperties"] = false,
    }.ToText(AgentEnvelope.Written);

    /// <summary>
    /// Why <paramref name="input"/> is no call of operation <paramref name="op"/>: a member it does not read, or one it
    /// needs left out, each named with the members it reads, a <c>diff</c> to a commit from none, or a commit's member whose form names none
    /// (<see cref="AgentCommit.Problem"/>) - all before git is asked; null where it is one.
    /// </summary>
    /// <param name="op">The operation, as the schema holds it.</param>
    /// <param name="input">The call's input, held to the schema.</param>
    public static string? Problem(string op, JsonObject input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var (_, reads, needs) = Operations.Single(operation => operation.Op == op);
        var takes = reads.Count == 0 ? "takes no other member" : $"takes {string.Join(", ", reads)}";

        if (input.Select(member => member.Key).FirstOrDefault(name => name != "op" && !reads.Contains(name, StringComparer.Ordinal)) is { } unread)
        {
            return $"{op} does not take {unread}: it {takes}";
        }

        if (needs.FirstOrDefault(name => !input.ContainsKey(name)) is { } missing)
        {
            return $"{op} needs {missing}: it {takes}";
        }

        // A diff to a commit compares it with one the call alone can name; with neither end it is what the tree changed.
        if (op == "diff" && input.ContainsKey("to") && !input.ContainsKey("from"))
        {
            return "diff to a commit needs from, the commit to compare it with: give from beside to, or leave both out for what your tree changed since HEAD";
        }

        foreach (var name in Commits)
        {
            if (input[name] is JsonObject commit && AgentCommit.Problem(commit) is { } problem)
            {
                return $"{name} {problem}";
            }
        }

        return null;
    }

    private static JsonObject Member(string type, string description) => new() { ["type"] = type, ["description"] = description };
}
