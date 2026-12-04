using System.Text.Json.Nodes;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// What <c>git_history</c> is told it does and takes: its operations, each with the typed members it reads and those it
/// needs, and its schema - an <c>op</c> and those members alone, never an option or a word git would read as one. The
/// runtime runs each operation through the harness's own git (<see cref="AgentToolRuntime"/>).
/// </summary>
public static class GitHistoryTool
{
    /// <summary>Each operation, by its name, with the members it reads and those of them it needs.</summary>
    public static IReadOnlyList<(string Op, IReadOnlyList<string> Reads, IReadOnlyList<string> Needs)> Operations { get; } =
    [
        ("log", ["from", "to", "paths", "format"], []),
        ("diff", ["from", "to", "paths", "names_only"], ["from"]),
        ("show", ["commit", "paths"], ["commit"]),
        ("file", ["commit", "path", "start_line", "end_line"], ["commit", "path"]),
        ("grep", ["commit", "pattern", "glob", "case_insensitive", "context"], ["commit", "pattern"]),
        ("blame", ["path", "commit", "start_line", "end_line"], ["path"]),
        ("status", [], []),
    ];

    /// <summary>What the model is told the tool does.</summary>
    public const string Description =
        "Reads the history of the git repository your working directory is in, through this harness's own git - never a shell, never an option you write: "
        + "log - the commits of from..to (to is HEAD where it is left out; every commit to reaches where from is left out), or of those that change paths: each its short hash, date, author and subject, or with format full its whole message; "
        + "diff - the unified diff from the commit from to the commit to, or to your tree's tracked files as they stand where to is left out, of paths where they are given, or with names_only each changed path and how (A added, D deleted, M modified, T its type changed); "
        + "show - a commit's message and its change against its first parent (against nothing for a first commit), of paths where they are given; "
        + "file - a file as a commit holds it, each line as '<line>\\t<text>', from start_line to end_line where they are given; "
        + "grep - every line of a commit's files a .NET regular expression matches, as search_files gives them ('path:line: text', context lines as 'path-line- text'), glob narrowing the files, the pattern matched in time linear in each line; "
        + "blame - each line of a file at a commit (HEAD where it is left out) with the commit that last changed it, its date and author, then each of those commits' subject; "
        + "status - your tree's changes: staged, changed and untracked, each by path. "
        + $"A commit is named by {Git.GitRefName.CommitNamed}, never by another form of git's revision grammar - a search of the messages (:/text), a reflog's entry (@{{...}}), a range - nor by a word that begins with '-'. "
        + "A path you give is relative to your working directory, or absolute within your roots; every path an answer gives is from the repository's root, as git names it. A file you may not read is left out of every answer and counted. "
        + AgentTools.PagedAnswer;

    /// <summary>The schema of its input: <c>op</c> one of the operations, every member any of them reads optional, nothing else taken.</summary>
    public static string Schema { get; } = new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["op"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. Operations.Select(operation => (JsonNode)operation.Op)]), ["description"] = "What to read." },
            ["from"] = Member("string", "log, diff: the commit to read from - a hash, a branch, a tag or HEAD."),
            ["to"] = Member("string", "log, diff: the commit to read to; HEAD for log, your tree as it stands for diff, where it is left out."),
            ["commit"] = Member("string", "show, file, grep, blame: the commit read; HEAD for blame where it is left out."),
            ["paths"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "log, diff, show: the paths read alone, files or directories." },
            ["path"] = Member("string", "file, blame: the file."),
            ["format"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("subject", "full"), ["description"] = "log: subject (where it is left out) or full, each commit's whole message." },
            ["names_only"] = Member("boolean", "diff: each changed path and how, in place of the diff."),
            ["start_line"] = Member("integer", "file, blame: the first line, from 1."),
            ["end_line"] = Member("integer", "file, blame: the last line, inclusive."),
            ["pattern"] = Member("string", "grep: the regular expression, in .NET's grammar."),
            ["glob"] = Member("string", "grep: narrows the files searched to those whose path from the repository's root matches it, in gitignore's grammar."),
            ["case_insensitive"] = Member("boolean", "grep: whether case is folded."),
            ["context"] = Member("integer", "grep: how many lines before and after each hit are given, 0 or more."),
        },
        ["required"] = new JsonArray("op"),
        ["additionalProperties"] = false,
    }.ToJsonString(AgentEnvelope.Written);

    /// <summary>
    /// Why <paramref name="input"/> is no call of operation <paramref name="op"/>: a member it does not read, or one it
    /// needs left out, each named with the members it reads; null where it is one.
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

        return needs.FirstOrDefault(name => !input.ContainsKey(name)) is { } missing ? $"{op} needs {missing}: it {takes}" : null;
    }

    private static JsonObject Member(string type, string description) => new() { ["type"] = type, ["description"] = description };
}
