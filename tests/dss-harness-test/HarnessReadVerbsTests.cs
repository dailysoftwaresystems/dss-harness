using System.Reflection;
using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Tests;

/// <summary>
/// <c>harness_read</c>'s one table held to the tool's own commands: each served verb's members are its command's options
/// and argument, as the command declares them, and every verb the tool has is served or says why it is not.
/// </summary>
public sealed class HarnessReadVerbsTests
{
    /// <summary>The options every command takes, which no member gives: the verb runs where the agent works, quietly, and never asks.</summary>
    private static readonly string[] GlobalOptions = ["--verbose", "--directory", "--no-prompt"];

    /// <summary>
    /// Each served verb's members are its command's own: an option of the verb's is a member named for it, of the kind its
    /// value is, needed where the option is, or withheld with why - <c>--json</c>, but of a verb with both forms, and the options every command takes
    /// apart - and its argument is a member named as it is, of its kind, needed where the argument is; the verb answers in
    /// its own document exactly where its command takes <c>--json</c>. Read from the commands as the tool builds them.
    /// </summary>
    [Fact]
    public void EachServedVerbsMembers_AreItsCommandsOptions()
    {
        var commands = Commands();

        Assert.All(HarnessReadVerbs.Served, verb =>
        {
            Assert.True(commands.TryGetValue(verb.Name, out var command), $"the tool has no command '{verb.Name}'");

            var options = Symbols(command, "Options").ToList();
            var own = options.Where(option => !GlobalOptions.Contains(Name(option)) && (Name(option) != "--json" || verb.Form == HarnessReadForm.Either)).ToList();
            var arguments = Symbols(command, "Arguments").ToList();

            Assert.Equal(verb.Form != HarnessReadForm.Text, options.Any(option => Name(option) == "--json"));
            Assert.Equal(
                own.Select(Name).Order(StringComparer.Ordinal),
                verb.Members.Where(member => member.Option is not null).Select(member => member.Option!)
                    .Concat(verb.Withheld.Select(withheld => withheld.Option))
                    .Order(StringComparer.Ordinal));

            foreach (var member in verb.Members.Where(member => member.Option is not null))
            {
                var option = own.Single(option => Name(option) == member.Option);

                Assert.Equal(
                    (HarnessReadVerbs.Snake(member.Option!), KindOf(option), Value<bool>(option, "Required")),
                    (member.Name, member.Kind, member.Needed));
            }

            Assert.Equal(
                arguments.Select(argument => (Name(argument), KindOf(argument), Value<int>(Value<object>(argument, "Arity"), "MinimumNumberOfValues") > 0)),
                verb.Members.Where(member => member.Option is null).Select(member => (member.Name, member.Kind, member.Needed)));
        });
    }

    /// <summary>
    /// What a plan update's document holds and its lines do not is named by the member that asks for the document, so an agent
    /// the text leaves short knows where the rest is: a member added to the document is said there, or in the lines and here.
    /// </summary>
    [Fact]
    public void WhatOfAPlanUpdateTheTextLeavesOut_IsNamedByTheMemberThatAsksForTheDocument()
    {
        string[] inTheLines = ["id", "cause", "state", "why", "pieces", "addedIteration", "askedAtBound", "addedWithdrawnBy", "checkedAgain"];
        var held = DssHarness.Core.Orchestration.Flow.FlowReports.UpdateOf(new("u1", "amendment", "underWay", DateTimeOffset.UnixEpoch), DssHarness.Core.Orchestration.Flow.FlowInstanceTree.Of(null));
        var says = HarnessReadVerbs.Served.Single(verb => verb.Name == "list-orchestrator").Members.Single(member => member.Name == HarnessReadVerbs.JsonMember).Says;

        Assert.All(held.Select(member => member.Key).Except(inTheLines), member => Assert.Matches($@"\b{member}\b", says));
    }

    /// <summary>
    /// Every verb the tool lists is served or says why it is not - left out with its reason, refused as one that reads a
    /// credential slot or writes the tool's state, or <c>run-side-task</c>, which no agent starts - never both; and no name
    /// any list holds is one the tool lacks but its hidden steps, which nobody types and which are refused all the same.
    /// </summary>
    [Fact]
    public async Task EveryVerb_IsServedOrSaysWhyNot()
    {
        var help = await CliRunner.RunAsync(["--help"], TestContext.Current.CancellationToken);
        var listed = help.StandardOutput.Split('\n')
            .SkipWhile(line => !line.StartsWith("Commands:", StringComparison.Ordinal))
            .Skip(1)
            .Where(line => line.StartsWith("  ", StringComparison.Ordinal) && line.Trim().Length > 0)
            .Select(line => line.Trim().Split(' ')[0])
            .ToList();
        IReadOnlyList<string> hidden = ["host-agent", "sync-serve", "host-hold", "host-keeper", "contain-exec", "isolate-exec", "graph-read"];
        var served = HarnessReadVerbs.Served.Select(verb => verb.Name).ToList();
        var leftOut = HarnessReadVerbs.LeftOut.Select(left => left.Verb).ToList();

        Assert.NotEmpty(listed);
        Assert.All(listed.Concat(hidden), verb => Assert.True(served.Contains(verb, StringComparer.Ordinal) != (HarnessReadVerbs.WhyNot(verb) is not null), verb));
        Assert.Empty(served.Concat(leftOut).Concat(HarnessReadVerbs.SlotOrStateVerbs).Except(listed).Except(hidden));
        Assert.Empty(served.Intersect(leftOut));
        Assert.Empty(served.Concat(leftOut).Intersect(HarnessReadVerbs.SlotOrStateVerbs));
    }

    /// <summary>
    /// The verbs that read a credential slot or write the tool's own state or install, which no agent runs: each spelt out
    /// here, so a verb that joins or leaves the list is a decision this test is changed for.
    /// </summary>
    [Fact]
    public void TheVerbsThatReadASlotOrWriteState_AreTheseAlone()
        => Assert.Equal(
            [
                "init", "create-worktree", "delete-worktree", "create-orchestrator", "delete-orchestrator", "list-agent-providers",
                "run-orchestrator", "resume-orchestrator", "answer-orchestrator", "amend-orchestrator-request", "note-agent", "pause-orchestrator",
                "stop-orchestrator", "ask-orchestrator-status", "ask-orchestrator", "analyze-orchestrator-report", "create-agent", "seed-agent", "refresh-agent",
                "rebase-agent", "fold-agent", "delete-agent", "legs", "install-missing-tools", "prebuild", "update-tool", "sync", "build", "test",
                "run", "check-mutations", "prove-affected-tests", "stop-run", "clean", "free-disk", "host-exec", "up", "down", "host-agent", "sync-serve", "host-hold",
                "host-keeper", "contain-exec", "isolate-exec", "graph-read", "workflow-cache",
            ],
            HarnessReadVerbs.SlotOrStateVerbs);

    /// <summary>The tool's commands that read only, by name, each built as the tool builds it: its assembly's own <c>Create</c>.</summary>
    private static Dictionary<string, object> Commands()
    {
        var cli = Assembly.LoadFrom(CliRunner.BuiltAssemblyPath);
        var wanted = HarnessReadVerbs.Served.Select(verb => verb.Name).ToHashSet(StringComparer.Ordinal);
        var commands = new Dictionary<string, object>(StringComparer.Ordinal);

        foreach (var type in cli.GetTypes().Where(type => type.Namespace == "DssHarness.Cli.Commands"))
        {
            if (type.GetField("Name", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public) is { IsLiteral: true } field
                && field.GetRawConstantValue() is string name
                && wanted.Contains(name)
                && type.GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, Type.EmptyTypes) is { } create)
            {
                commands.Add(name, create.Invoke(null, null)!);
            }
        }

        return commands;
    }

    /// <summary>A command's options or arguments, as it holds them.</summary>
    private static IEnumerable<object> Symbols(object command, string which) => ((System.Collections.IEnumerable)Value<object>(command, which)).Cast<object>();

    /// <summary>An option's or an argument's name.</summary>
    private static string Name(object symbol) => Value<string>(symbol, "Name");

    /// <summary>
    /// What a member giving <paramref name="symbol"/> is, by the type of its value: a text whose help name says it is a
    /// commit's name, which the verb hands git as a revision, is one, so no such member is served as a plain text.
    /// </summary>
    private static HarnessReadKind KindOf(object symbol)
    {
        var type = Value<Type>(symbol, "ValueType");

        return type == typeof(bool) ? HarnessReadKind.Flag
            : type == typeof(string) && symbol.GetType().GetProperty("HelpName")!.GetValue(symbol) is DssHarness.Core.Git.GitRefName.CommitHelpName ? HarnessReadKind.Commit
            : type == typeof(string) ? HarnessReadKind.Text
            : type == typeof(string[]) ? HarnessReadKind.Texts
            : type == typeof(int) || type == typeof(int?) ? HarnessReadKind.Number
            : throw new InvalidOperationException($"'{Name(symbol)}' takes a value of {type}, which no member gives");
    }

    /// <summary>A property's value, read by reflection: the test reads the commands without referencing the assembly that builds them.</summary>
    private static T Value<T>(object owner, string property) => (T)owner.GetType().GetProperty(property)!.GetValue(owner)!;
}
