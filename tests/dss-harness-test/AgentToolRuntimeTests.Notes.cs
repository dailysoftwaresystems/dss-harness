using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Tests;

/// <summary><c>note_slice</c> as an agent meets it: offered to a step that writes where the run gives it, its fields typed and masked.</summary>
public sealed partial class AgentToolRuntimeTests
{
    /// <summary>
    /// note_slice is offered where the run gives it and the step writes, and nowhere else; what the agent wrote is handed on
    /// with the run's secrets masked, the path as the tree names it, and a kind that is none of the tool's is no note.
    /// </summary>
    [Fact]
    public async Task NoteSlice_IsOfferedToAStepThatWrites_AndHandsItsFieldsOnMasked()
    {
        var notes = new NotesSent();
        var runtime = Open(mask: new Masking("s3cr3t-value", "***"), notes: notes);

        Assert.Contains(AgentTools.NoteSlice, runtime.Tools.Select(tool => tool.Name));
        Assert.DoesNotContain(AgentTools.NoteSlice, Open(capabilities: [AgentCapability.Read], notes: notes).Tools.Select(tool => tool.Name));
        Assert.DoesNotContain(AgentTools.NoteSlice, Open().Tools.Select(tool => tool.Name));

        var sent = await Call(runtime, AgentTools.NoteSlice, "sent", ("slice", "parser"), ("kind", "renamed"), ("path", Path.Combine(_worktree, "src", "a.cs")), ("name", "Old"), ("note", "It is New now, s3cr3t-value."));
        Assert.Equal((true, "sent to ***"), (sent.Ok, sent.Text));
        Assert.Equal([new AgentNote("parser", "renamed", "src/a.cs", "Old", "It is New now, ***.")], notes.Sent);

        Assert.False((await Call(runtime, AgentTools.NoteSlice, "kind", ("slice", "parser"), ("kind", "thanks"), ("path", "src/a.cs"), ("note", "Thanks."))).Ok);
        var said = await Call(runtime, AgentTools.NoteSlice, "blank", ("slice", "parser"), ("kind", "changed"), ("path", "src/a.cs"), ("note", " \n"));
        Assert.Equal((false, "'note' is blank: say what the other agent has to know; nothing was sent"), (said.Ok, said.Text));
        var unnamed = await Call(runtime, AgentTools.NoteSlice, "unnamed", ("slice", "parser"), ("kind", "changed"), ("path", "src/a.cs"), ("name", ""), ("note", "It raises."));
        Assert.Equal((false, "'name' is blank: name the declaration, or leave it out where the note is about the whole file; nothing was sent"), (unnamed.Ok, unnamed.Text));
        Assert.Single(notes.Sent);
    }

    private sealed class NotesSent : IAgentNotes
    {
        public List<AgentNote> Sent { get; } = [];

        public Task<AgentNoteAnswer> SendAsync(AgentNote note, CancellationToken cancellationToken)
        {
            Sent.Add(note);
            return Task.FromResult(new AgentNoteAnswer(true, "sent to s3cr3t-value"));
        }
    }
}
