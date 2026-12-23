using DssHarness.Core.Agents;
using DssHarness.Core.Configuration;

namespace DssHarness.Core.Anchors;

/// <summary>
/// The row an issue is, made of what an agent's calls said of it onto the registries' own row as it stands: the one owner of
/// how a call changes a row, which each call and the agent's fold ask alike. Nothing of it is kept: the record of the calls
/// is (<see cref="AgentIssueSaid"/>), so what the registries took meanwhile stays, and two agents' additions both do. Nothing
/// the registries' row says is taken away but its priority and its status, which say what is so now, and the mark of a
/// closure that is opened again. The row is made once, as it is asked for, so an issue costs what the calls and its row say,
/// however many calls there are (<see cref="GrownCell"/>).
/// </summary>
public sealed record ComposedIssue
{
    /// <summary>The row, once made: never carried to the issue another call makes of this one.</summary>
    private AnchorRowDeclaration? _row;

    /// <summary>The issue <paramref name="id"/> as the registries hold it, before any call.</summary>
    /// <param name="id">The issue's id.</param>
    /// <param name="there">The registries' row; null where they hold none.</param>
    public ComposedIssue(string id, AnchorRow? there)
    {
        ArgumentNullException.ThrowIfNull(id);

        (Id, There, Priority, Status) = (id, there, there?.Priority, there?.Status);
        Shown = there?.Trigger;
        Trigger = new GrownCell(AnchorStatus.WithoutClosedMark(there?.Trigger ?? string.Empty));
        Closing = new GrownCell(there?.ClosingWork ?? string.Empty);
        CrossRefs = new GrownCell(there?.CrossRefs ?? string.Empty);

        if (there is not null)
        {
            AnchorStatus.TryParse(there.Status, out var state);
            (Before, Waits) = (state == AnchorState.Disclosed, state == AnchorState.Gated);
        }
    }

    /// <summary>The issue's id.</summary>
    public string Id { get; }

    /// <summary>The registries' row; null where they hold none.</summary>
    public AnchorRow? There { get; }

    /// <summary>Whether the calls leave anything to hold beside what the registries do.</summary>
    public bool Says { get; private init; }

    /// <summary>The row, as the calls so far leave it; null where they leave none to hold.</summary>
    public AnchorRowDeclaration? Row => Holds ? _row ??= Made() : null;

    /// <summary>What the agent filed, a change's words said over it field by field; null once they only add, and for an issue it did not file.</summary>
    private AgentIssueFields? Fields { get; init; }

    /// <summary>How the agent closed it, which opening it again takes back where the row beneath is open; null where it did not, or opened it since.</summary>
    private AgentIssueClosed? Close { get; init; }

    /// <summary>Whether a closed row's Trigger carries its verdict, as the settings said at the last call.</summary>
    private bool Verdicts { get; init; }

    /// <summary>The Trigger the registries hold, as they hold it, while its row's closure stands: <see cref="Trigger"/> begins with it, without the mark. Null where that is what is shown.</summary>
    private string? Shown { get; init; }

    private GrownCell Trigger { get; init; }

    private GrownCell Closing { get; init; }

    private GrownCell CrossRefs { get; init; }

    private string? Priority { get; init; }

    /// <summary>The registries' status while no call says another; null where it is told by <see cref="Before"/>, <see cref="Waits"/> and what the Trigger says.</summary>
    private string? Status { get; init; }

    /// <summary>Whether it was there before the work that wrote it down.</summary>
    private bool Before { get; init; }

    /// <summary>Whether the registries say it waits, whatever its Trigger says.</summary>
    private bool Waits { get; init; }

    private bool Holds => There is not null || Fields is not null;

    /// <summary>Whether the row is closed beneath what the agent's own close adds.</summary>
    private bool ClosedBeneath => Status is { } status && AnchorStatus.IsClosed(status);

    /// <summary>The issue <paramref name="id"/> composed under the registries' lock, of every call no fold took in.</summary>
    /// <param name="id">The issue's id.</param>
    /// <param name="said">The calls, in order.</param>
    /// <param name="settings">The repository's anchor settings.</param>
    public static AnchorComposedRow RowOf(string id, IReadOnlyList<AgentIssueSaid> said, AnchorSettings settings)
        => new(id, there => said.Aggregate(new ComposedIssue(id, there), (issue, each) => issue.With(each, settings)) is { Says: true, Row: { } row } ? row : null);

    /// <summary>The issue with <paramref name="said"/> taken in; this one stays as it was.</summary>
    /// <param name="said">What a call said.</param>
    /// <param name="settings">The repository's anchor settings.</param>
    public ComposedIssue With(AgentIssueSaid said, AnchorSettings settings)
    {
        ArgumentNullException.ThrowIfNull(said);
        ArgumentNullException.ThrowIfNull(settings);

        var issue = said switch
        {
            // Kept for another agent that filed it first, and the registries hold it: theirs stands.
            { Filed: not null, KeptFor: not null } when There is not null => this,
            { Filed: { } filed } => FiledAs(filed),
            _ when !Holds => this,
            { Closed: { } closed } => Flushed() with { Close = closed },
            { Changed: { } change } => ChangedBy(change, settings.TriggerCarriesVerdict),
            _ => this,
        };

        return ReferenceEquals(issue, this) ? this : issue with { Says = true, Verdicts = settings.TriggerCarriesVerdict, _row = null };
    }

    /// <summary>The issue filed: where the registries came to hold its id, the same issue, for its id is its title - theirs its status and its priority, what the filing says and theirs does not added.</summary>
    private ComposedIssue FiledAs(AgentIssueFields filed)
        => There is null
            ? this with { Fields = filed, Close = null, Priority = filed.Priority, Status = null, Before = filed.WasThereBefore is true }
            : this with { Fields = filed, Close = null };

    private ComposedIssue ChangedBy(AgentIssueFields change, bool verdicts)
    {
        var issue = this;

        if (change.OpenAgain is { } why)
        {
            // Its own close of an open row, which no fold took: taken back whole. One that is in is opened, and says why.
            issue = Close is not null && !ClosedBeneath ? this with { Close = null } : OpenedAgain(why, verdicts);

            if ((change with { OpenAgain = null }).IsEmpty)
            {
                return issue;
            }
        }

        issue = issue.Fields is { } fields ? issue with { Fields = IssueRows.Over(fields, change) } : issue.Adding(change);

        // What a change says of the issue's state is so now, on a row the registries came to hold as on any other.
        if (!issue.ClosedBeneath)
        {
            var before = change.WasThereBefore ?? issue.Before;
            issue = issue with { Status = null, Before = before, Waits = issue.Waits && !before };
        }

        return issue with { Priority = change.Priority ?? issue.Priority };
    }

    /// <summary>The issue open again, <paramref name="why"/> added and nothing taken away but the mark of its closure: waiting where it says what is in its way.</summary>
    private ComposedIssue OpenedAgain(string why, bool verdicts)
    {
        var issue = (Fields is { } fields ? Adding(fields) with { Fields = null } : this).Flushed();
        var said = $"Open again: {IssueRows.Cell(why)}";

        return issue with
        {
            Shown = verdicts ? null : issue.Shown,
            Trigger = issue.Trigger.IsBlank ? issue.Trigger.Adding(said) : issue.Trigger,
            Closing = issue.Closing.Adding(said),
            Status = issue.ClosedBeneath ? null : issue.Status,
            Before = !issue.ClosedBeneath && issue.Before,
            Waits = !issue.ClosedBeneath && issue.Waits,
        };
    }

    /// <summary>The issue with what the agent's close said among what the row says, and no close of its own left to take back.</summary>
    private ComposedIssue Flushed() => Close is null ? this : this with { Closing = Closing.Adding(IssueRows.DoneSaid(Close)), Close = null };

    /// <summary>The issue with what <paramref name="fields"/> say added to its cells, each after what is there and only where it is not.</summary>
    private ComposedIssue Adding(AgentIssueFields fields)
        => this with
        {
            Trigger = IssueRows.TriggerSaid(fields).Aggregate(Trigger, (cell, said) => cell.Adding(said)),
            Closing = Closing.Adding(fields.Remaining is { } remaining ? IssueRows.Cell(remaining) : null),
            CrossRefs = IssueRows.CrossRefsSaid(fields).Aggregate(CrossRefs, (cell, said) => cell.Adding(said, IssueRows.CrossRefSeparator)),
        };

    private AnchorRowDeclaration Made()
    {
        var closed = Close is not null;
        var issue = (Fields is { } fields ? Adding(fields) : this).Flushed();
        var trigger = issue.Trigger.Text(Shown);
        var status = Status ?? AnchorStatus.Render(Before ? AnchorState.Disclosed : Waits || IssueRows.SaysWhatIsInTheWay(trigger) ? AnchorState.Gated : AnchorState.Open);

        if (closed && !ClosedBeneath)
        {
            status = AnchorStatus.Render(AnchorState.Closed);
        }

        if (closed && Verdicts && !AnchorStatus.IsClosed(trigger))
        {
            trigger = $"{AnchorStatus.Render(AnchorState.Closed)}. {trigger}".TrimEnd();
        }

        return new AnchorRowDeclaration(Id, status, trigger, issue.Closing.Text(), issue.CrossRefs.Text()) { Priority = Priority };
    }
}
