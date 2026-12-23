namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// One prompt as the run fills it, with what each of its names reads kept as it is read, so it can be filled again
/// (<see cref="Close"/>).
/// </summary>
/// <param name="template">The template, as the prompt's file holds it.</param>
/// <param name="read">Reads one path of a name, as the run stands.</param>
/// <param name="spell">What a placeholder that reads nothing is filled with, where what it names left no output; null where nothing is.</param>
/// <param name="check">
/// Gives each placeholder's expression back before anything of it is read, or raises why it is refused for what it reads: the
/// engine's and the advisor's, which read the run's own and texts (<see cref="FlowRefusedReads.Checked"/>); null where nothing
/// is asked.
/// </param>
public sealed class FlowPromptFill(string template, Func<FlowExpression.Path, FlowExpression.PathRead> read, Func<string, string?> spell, Func<FlowExpression, FlowExpression>? check = null)
{
    private readonly FlowReads _reads = new(read);
    private readonly Dictionary<string, string?> _spelled = new(StringComparer.Ordinal);

    /// <summary>What ends the prompt after the template's own words; null where nothing does.</summary>
    public FlowTemplate.Piece? End { get; init; }

    /// <summary>Each value the prompt's names read, as the run held it, and each the values carried to it were made of.</summary>
    internal IEnumerable<FlowValue> Values => _reads.Kept.Values();

    /// <summary>Fills the prompt as the run stands, every name read once and kept (<see cref="FlowTemplate.FillAroundSkills(string, Func{FlowExpression.Path, FlowExpression.PathRead}, Func{string, string?}, ICollection{string}, out string?)"/>).</summary>
    /// <param name="values">Where each value filled in is added, in order.</param>
    /// <param name="problem">Why it could not be filled; null where it was.</param>
    /// <returns>The prompt in its pieces; null where it could not be filled.</returns>
    public IReadOnlyList<FlowTemplate.Piece>? Fill(ICollection<string> values, out string? problem)
        => FlowPromptFilled.Ended(
            FlowTemplate.FillAroundSkills(
                template,
                _reads.Read,
                name =>
                {
                    if (!_spelled.TryGetValue(name, out var sentence))
                    {
                        _spelled[name] = sentence = spell(name);
                    }

                    return sentence;
                },
                values,
                check,
                out problem),
            End);

    /// <summary>
    /// What fills the prompt again for the step's runner, which alone knows what the step may be told (<see cref="Close"/>),
    /// where it must be: where a name read a log of a red entry <paramref name="logs"/> names, or a value the run carried on,
    /// however it was carried - one nothing says the making of any more among them, which is told as null, with why; null where
    /// its names read neither, and the prompt stands as the run filled it. The one decision of it, for a reason step's prompt
    /// and an advisor's alike.
    /// </summary>
    /// <param name="logs">The logs the run's red entries name.</param>
    internal FlowPromptFilled? Retold(RedLogs logs)
    {
        ArgumentNullException.ThrowIfNull(logs);

        var named = logs.In(Values);

        return named.Count > 0 || _reads.Kept.Carries ? Close(named) : null;
    }

    /// <summary>
    /// Reads each name of the prompt its fill passed over - the side of a <c>??</c> or a join it did not need, which a finished
    /// value may - and gives what fills the prompt again whole, which asks the run for nothing.
    /// </summary>
    /// <param name="reds">The red entries whose logs its names read of.</param>
    public FlowPromptFilled Close(IReadOnlyList<RedRead> reds)
        => new(template, _reads.Close(FlowTemplate.Named(template)), _spelled, End, reds);
}

/// <summary>
/// One prompt the run filled, with all its names read: so the step's runner, which alone knows what the step may be told, fills
/// the prompt again with those values finished (<see cref="Over"/>) - every placeholder read of the finished value, a member of
/// it alone among them, and a value carried on made again of what it read - and reads nothing of the run, which has gone on by
/// then. Made by <see cref="FlowPromptFill.Close"/> alone.
/// </summary>
public sealed class FlowPromptFilled
{
    private readonly string _template;
    private readonly FlowReadsKept _reads;
    private readonly IReadOnlyDictionary<string, string?> _spelled;
    private readonly FlowTemplate.Piece? _end;

    internal FlowPromptFilled(string template, FlowReadsKept reads, IReadOnlyDictionary<string, string?> spelled, FlowTemplate.Piece? end, IReadOnlyList<RedRead> reds)
        => (_template, _reads, _spelled, _end, Reds) = (template, reads, spelled, end, reds);

    /// <summary>The red entries whose logs its names read of, whatever part of one the prompt says.</summary>
    public IReadOnlyList<RedRead> Reds { get; }

    /// <summary>
    /// The prompt filled again, each value its names read said as <paramref name="said"/> says it. A name that read something of
    /// the value as it was, and reads nothing of the finished one - an operator of it refusing one among them - is filled as
    /// null, but for an id of a handed thing, which names no place and stands, a value of the run's as any other.
    /// </summary>
    /// <param name="said">What a value the run held is for the step; asked once of each.</param>
    /// <returns>The prompt in its pieces, each value filled in, in order, and why each value told as null for what the step is not told was (<see cref="FlowOriginsTold.Untold"/>).</returns>
    public (IReadOnlyList<FlowTemplate.Piece> Pieces, IReadOnlyList<string> Values, IReadOnlyList<string> Untold) Over(Func<FlowValue, FlowValue> said)
    {
        ArgumentNullException.ThrowIfNull(said);

        var values = new List<string>();
        var told = new FlowOriginsTold(said);
        var read = told.Of(_reads);
        var pieces = Ended(
            FlowTemplate.FillAroundSkills(
                _template,
                name => told.Of(name, _reads, read),
                name => _spelled.GetValueOrDefault(name) ?? FlowValue.Null.AsTemplateText(),
                values,
                out var problem),
            _end);

        return (pieces ?? throw new InvalidOperationException($"a prompt that was filled cannot be filled again: {problem}"), values, told.Untold);
    }

    /// <summary><paramref name="pieces"/> with what ends the prompt after them.</summary>
    internal static IReadOnlyList<FlowTemplate.Piece>? Ended(IReadOnlyList<FlowTemplate.Piece>? pieces, FlowTemplate.Piece? end)
        => pieces is not null && end is { } last ? [.. pieces, last] : pieces;
}
