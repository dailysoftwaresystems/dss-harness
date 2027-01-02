using System.CommandLine;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness query-codebase-graph</c>.</summary>
internal static class QueryCodebaseGraphCommand
{
    internal const string Name = CodebaseGraphQueryService.CommandName;

    private static readonly Argument<string?> RunArgument = new("run")
    {
        Description = "The run whose codebase graph to read, as its orchestrator is named; the checkout's own graph, synced first, where it is left out.",
        Arity = ArgumentArity.ZeroOrOne,
    };

    private static readonly Option<string[]> UsesOption = new("--uses")
    {
        Description = "Every use of one or more names, by file: each declaration that uses one, with its line numbers and what it does. A type is asked with its members; a quoted text gives the lines that hold it.",
        Arity = ArgumentArity.OneOrMore,
        AllowMultipleArgumentsPerToken = true,
    };

    private static readonly Option<string[]> AlsoOption = new("--also")
    {
        Description = "Of --uses, only the members that use each of these names too, their uses in the order of their lines, and those that reach one through what they call, with the way.",
        Arity = ArgumentArity.OneOrMore,
        AllowMultipleArgumentsPerToken = true,
    };

    private static readonly Option<string> FindOption = new("--find")
    {
        Description = "Find the nodes that match a query, best first.",
    };

    private static readonly Option<string> NodeOption = new("--node")
    {
        Description = "Give a node's card and its edges by kind - a handle, id, path:line, or a qualified or simple name.",
    };

    private static readonly Option<string> RelatedOption = new("--related")
    {
        Description = "Walk from a node over one relation.",
    };

    private static readonly Option<string> RelationOption = new("--relation")
    {
        Description = $"Which edge --related follows: one of {string.Join(", ", GraphRelations.All)}.",
    };

    private static readonly Option<string> DepthOption = new("--depth")
    {
        Description = "How many hops --related walks, from 1.",
    };

    private static readonly Option<string> PathOption = new("--path")
    {
        Description = "Narrow the answer to a file or a directory of the tree, by its path from the root, where the operation reads one.",
    };

    private static readonly Option<string> OutlineOption = new("--outline")
    {
        Description = "Outline a directory - every file under it with its language, lines, whether it is a test and what it tests, and its top declarations - a file or a type, by its path or symbol, or the repository where none is given.",
        Arity = ArgumentArity.ZeroOrOne,
    };

    private static readonly Option<string> AroundOption = new("--around")
    {
        Description = "Give a node's place: what it is declared in, its siblings, its members, the declarations before and after it, its callers and callees.",
    };

    private static readonly Option<string> ImpactOption = new("--impact")
    {
        Description = "Give what a change of a node reaches: its callers at every distance, overrides both ways, implementations, dispatchers and derived types, what reads, imports or takes in a file, and every test that reaches any of them, each with its path.",
    };

    private static readonly Option<string[]> BodyOption = new("--body")
    {
        Description = "Give the exact lines of nodes, read fresh: one or more handles, ids or names.",
        Arity = ArgumentArity.OneOrMore,
        AllowMultipleArgumentsPerToken = true,
    };

    private static readonly Option<string> SitesOption = new("--sites")
    {
        Description = "Every place that decides data - a name, a key path (dotted - a name holding a dot or a bracket quoted in brackets, A[\"B.C\"] or A['B.C'], or its dots as they are, A.B.C, asking of every key it may mean; or as .NET's configuration writes one: A:B, A__B), a diagnostic id, or a quoted literal asked by its value alone: what defines, calls, uses, makes, references, inherits, implements or overrides it, every literal that holds it and every key it names, with the coverage lines.",
    };

    private static readonly Option<string> PageOption = new("--page")
    {
        Description = "Which page of the answer to give, from 1; the first where it is left out.",
    };

    private static readonly Option<string> AgentOption = new("--agent")
    {
        Description = "The agent of the run whose view to read; the base where it is left out.",
    };

    private static readonly Option<bool> ServeOption = new(CodebaseGraphServer.Option)
    {
        Description = "Serve the checkout's own graph as an MCP server over standard input and output, for your own agent: one tool, graph, with its read operations, until the input is closed. Given alone.",
    };

    private static readonly Option<bool> JsonOption = new("--json")
    {
        Description = "Write the answer as JSON: the run, the view, the commit, the digest of the graph answered from, the directory it is kept in, the operation, the answer, and its page, pages, total and entries.",
    };

    internal static Command Create()
    {
        var command = new Command(
            Name,
            "Read a codebase graph - the checkout's own, kept in it and synced before it answers, or with a run that run's: one of the graph tool's read operations - uses, lines, find, node, related, outline, around, impact, body or sites, printing the answer an agent would be given, in pages of whole entries with any page asked by --page. A run's graph, its base or an agent's view, is read only: no sync but of an agent's view left standing on a base that is gone, made again by the workflow as the run froze it and in the agent's worktree, or refused naming which of them is not there or does not read, nothing else written but an extract found that does not read, taken out and said, which the graph's next sync makes again, or said with why it could not be taken out, and marked for the graph's next sync to make again where the mark could be written (said why where it could not), as a stop (Ctrl+C) leaves it where its take-out waits while another program holds its file, each wait told.");

        command.Arguments.Add(RunArgument);
        command.Options.Add(UsesOption);
        command.Options.Add(AlsoOption);
        command.Options.Add(FindOption);
        command.Options.Add(NodeOption);
        command.Options.Add(RelatedOption);
        command.Options.Add(RelationOption);
        command.Options.Add(DepthOption);
        command.Options.Add(PathOption);
        command.Options.Add(OutlineOption);
        command.Options.Add(AroundOption);
        command.Options.Add(ImpactOption);
        command.Options.Add(BodyOption);
        command.Options.Add(SitesOption);
        command.Options.Add(PageOption);
        command.Options.Add(AgentOption);
        command.Options.Add(ServeOption);
        command.Options.Add(JsonOption);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(
            command,
            (context, cancellationToken) => context.ParseResult.GetValue(ServeOption)
                ? context.Get<CodebaseGraphServer>()
                    .ServeAsync(context.Directory, Query(context.ParseResult), context.Json, Console.OpenStandardInput(), Console.OpenStandardOutput(), cancellationToken)
                : context.Get<CodebaseGraphQueryService>()
                    .QueryAsync(context.Directory, Query(context.ParseResult), context.Json, cancellationToken),
            new JsonAnswer(JsonOption, (_, exitCode, summary, _, _) => CodebaseGraphQueryReports.Stopped(exitCode, summary)),
            serves: parseResult => parseResult.GetValue(ServeOption));

        return command;
    }

    private static CodebaseGraphQuery Query(ParseResult parseResult)
        => new(parseResult.GetValue(RunArgument), parseResult.GetValue(AgentOption))
        {
            Uses = parseResult.GetResult(UsesOption) is { Implicit: false } ? parseResult.GetValue(UsesOption) : null,
            Also = parseResult.GetResult(AlsoOption) is { Implicit: false } ? parseResult.GetValue(AlsoOption) : null,
            Find = parseResult.GetValue(FindOption),
            Node = parseResult.GetValue(NodeOption),
            Related = parseResult.GetValue(RelatedOption),
            Relation = parseResult.GetValue(RelationOption),
            Depth = parseResult.GetValue(DepthOption),
            Path = parseResult.GetValue(PathOption),
            Outline = parseResult.GetResult(OutlineOption) is { Implicit: false },
            OutlineOf = parseResult.GetValue(OutlineOption),
            Around = parseResult.GetValue(AroundOption),
            Impact = parseResult.GetValue(ImpactOption),
            Body = parseResult.GetResult(BodyOption) is { Implicit: false } ? parseResult.GetValue(BodyOption) : null,
            Sites = parseResult.GetValue(SitesOption),
            Page = parseResult.GetValue(PageOption),
        };
}
