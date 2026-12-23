using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The index of the views of the run's codebase graph (<see cref="CodeGraphView"/>): of each agent's view it took on, the name of
/// the writing of its record it took on (<see cref="CodeGraphView.Writing"/>) and each path its record holds an entry naming an
/// extract at, with that extract - so the sweep of a sync by paths asks the paths it dropped an extract at alone, never every
/// view's record (<see cref="CodeGraphViewsNaming"/>), and tells a view's record it does not name by the record's head alone.
/// Kept beside the views as a record and a journal after it, by the one owner of a record and its journal
/// (<see cref="IJournaledRecord{TSelf, TLine}"/>): a line for each view written or taken out (<see cref="CodeGraphViewsIndexChange"/>),
/// and made whole of every view's record where none reads and at each whole sync - so a view an earlier release wrote, which
/// kept none, is never taken as naming nothing.
/// </summary>
/// <param name="Schema">The index's schema.</param>
/// <param name="Views">Of each agent whose view it took on, what it holds of it, in ordinal order.</param>
public sealed record CodeGraphViewsIndex(int Schema, IReadOnlyDictionary<string, CodeGraphIndexedView> Views)
    : IJournaledRecord<CodeGraphViewsIndex, CodeGraphViewsIndexChange>
{
    /// <summary>The schema this build writes and reads.</summary>
    public const int CurrentSchema = 2;

    /// <summary>The name its journal's lines carry, made anew by each whole writing (<see cref="JournalLines.MadeName"/>); written first.</summary>
    [JsonPropertyOrder(-1)]
    public string? Journal { get; init; }

    /// <summary>What names the writing it holds: its journal, which a line leaves as it was.</summary>
    [JsonIgnore]
    public string Writing => Journal ?? string.Empty;

    /// <inheritdoc/>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(CurrentSchema)
            ?? (Views is null || Views.Any(view => string.IsNullOrWhiteSpace(view.Key) || view.Value is null) ? "it misses a list"
            : Views.Values.Select(view => view.Problem()).FirstOrDefault(problem => problem is not null));

    /// <summary>Whether <paramref name="names"/> names an extract at each path it holds: never null, and neither a path nor an extract blank.</summary>
    /// <param name="names">Each path, with its extract.</param>
    internal static bool Named(IReadOnlyDictionary<string, string>? names)
        => names is not null && !names.Any(entry => string.IsNullOrWhiteSpace(entry.Key) || string.IsNullOrWhiteSpace(entry.Value));

    /// <summary>
    /// This index as the lines of its own journal are taken on after it (<see cref="JournalLines.Replayed"/>): what it holds
    /// of each view held once the first is, then what each line changes of one, a step each path it names. This index itself
    /// where no line is taken on.
    /// </summary>
    IJournalReplay<CodeGraphViewsIndex, CodeGraphViewsIndexChange> IJournaledRecord<CodeGraphViewsIndex, CodeGraphViewsIndexChange>.Replaying() => new Replay(this);

    /// <summary>An index as the lines of its journal are taken on after it, what it holds of each view held once the first is.</summary>
    /// <param name="index">The index the lines follow.</param>
    private sealed class Replay(CodeGraphViewsIndex index) : IJournalReplay<CodeGraphViewsIndex, CodeGraphViewsIndexChange>
    {
        private CodeGraphViewsNaming? _naming;

        /// <inheritdoc/>
        public string? Take(CodeGraphViewsIndexChange line)
        {
            (_naming ??= CodeGraphViewsNaming.Of(index)).Apply(line);
            return null;
        }

        /// <inheritdoc/>
        public CodeGraphViewsIndex Left(out string? problem)
        {
            problem = null;
            return _naming?.Record(index.Journal) ?? index;
        }
    }
}

/// <summary>What the index of the views holds of one agent's view (<see cref="CodeGraphViewsIndex"/>).</summary>
/// <param name="Writing">
/// The name of the writing of the view's record it took on (<see cref="CodeGraphView.Writing"/>); null where that record names
/// none - one an earlier release wrote, held by an index made whole of the records as they stand - which the index cannot
/// name: the sweep of a sync by paths, or a whole sync, that meets it writes it again under a writing of its own, which the
/// index names from then on; and where none is taken on yet, the view's first record still coming (<see cref="Coming"/>).
/// </param>
/// <param name="Names">Each path the view's record holds an entry naming an extract at, with the extract, in ordinal order.</param>
public sealed record CodeGraphIndexedView([property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Writing, IReadOnlyDictionary<string, string> Names)
{
    /// <summary>
    /// Each path the view's record a writing is about to write names an extract at that <see cref="Names"/> does not name it at,
    /// with that extract, in ordinal order: put in before that record is written, taken out once a record is taken on - so the
    /// index names more than the view's record while one is written, never less, whatever stops between. Null where none is.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Coming { get; init; }

    /// <summary>What is wrong with it; null where nothing is.</summary>
    public string? Problem()
        => !CodeGraphViewsIndex.Named(Names) || (Coming is not null && !CodeGraphViewsIndex.Named(Coming)) ? "it misses a list" : null;
}

/// <summary>
/// A line of the journal of the index of the views (<see cref="CodeGraphViewsIndex"/>): what one view's writing, or its taking
/// out, changed of what the index holds of it - before its record is written, what that record names anew, held beside what
/// is held; once it is, the writing of its record taken on, each path it names an extract at anew and each it names none at
/// any longer; or the view gone, once its record is. A line is of one of the three, and holds nothing of another's.
/// </summary>
/// <param name="Journal">The journal it is a line of: the index's, as its whole writing named it.</param>
/// <param name="Agent">The agent whose view it is.</param>
/// <param name="Writing">The name of the writing of the view's record taken on (<see cref="CodeGraphView.Writing"/>); null where it names none, the view is gone, or its record is coming.</param>
/// <param name="Gone">Whether the view was taken out: the index holds nothing of it after the line, which names no path.</param>
/// <param name="Coming">
/// Whether its record is about to be written: <paramref name="Put"/> is what that record names that the record taken on does
/// not, held beside it in place of any coming before (<see cref="CodeGraphIndexedView.Coming"/>), and the writing taken on stays.
/// </param>
/// <param name="Put">Each path the view names an extract at anew, with the extract, in ordinal order.</param>
/// <param name="Removed">Each path the view names no extract at any longer, in ordinal order.</param>
/// <param name="Mark">A name made anew for this line (<see cref="JournalLines.MadeName"/>), written last on it.</param>
public sealed record CodeGraphViewsIndexChange(
    string Journal,
    string Agent,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Writing,
    bool Gone,
    bool Coming,
    IReadOnlyDictionary<string, string> Put,
    IReadOnlyList<string> Removed,
    [property: JsonPropertyOrder(1)] string Mark) : IJournalLine
{
    /// <summary>What it adds to its journal (<see cref="JournalLines.Takes"/>): itself and each path it puts in or takes out.</summary>
    [JsonIgnore]
    public int Units => 1 + (Put?.Count ?? 0) + (Removed?.Count ?? 0);

    /// <summary>What names the writing of the index after it: its journal, which a line leaves as it was.</summary>
    string IJournalLine.Writing => Journal;

    /// <summary>What is wrong with it; null where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Journal) || string.IsNullOrWhiteSpace(Agent) ? "it names no journal or agent"
            : JournalLines.MarkProblem(Mark) is { } mark ? mark
            : !CodeGraphViewsIndex.Named(Put) || Removed is null || Removed.Any(string.IsNullOrWhiteSpace) ? "it misses a list"
            : Gone && (Coming || Writing is not null || Put.Count > 0 || Removed.Count > 0) ? "it takes a view out and holds more"
            : Coming && (Writing is not null || Removed.Count > 0) ? "it is of a record coming and holds one taken on"
            : null;
}

/// <summary>
/// What the views of the run's codebase graph name, as the store holds their index (<see cref="CodeGraphViewsIndex"/>): of each
/// agent, the writing of its view's record taken on, the extract its view names at each path and what the record a writing is
/// about to write names beside, and of each path, the agents whose view names one there - so whether any view names an
/// extract at a path is asked in steps of the agents naming one there, whether the index names a view's record in a step, and
/// a view's writing changes what is held in steps of its entries, never of every view's.
/// </summary>
internal sealed class CodeGraphViewsNaming
{
    private readonly Dictionary<string, Held> _views = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _agents = new(StringComparer.Ordinal);

    /// <summary>How much the index holds: each view, and each path a view names an extract at or a coming record does, a view's each.</summary>
    public int Size { get; private set; }

    /// <summary>Each agent whose view it holds, in no order.</summary>
    public IReadOnlyCollection<string> Agents => _views.Keys;

    /// <summary>What <paramref name="index"/> holds, a step each view and each path a view names an extract at or a coming record does.</summary>
    /// <param name="index">The index.</param>
    public static CodeGraphViewsNaming Of(CodeGraphViewsIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);

        var naming = new CodeGraphViewsNaming();

        foreach (var (agent, view) in Work.Each(index.Views))
        {
            naming.Hold(agent, view.Writing);

            foreach (var (path, extract) in Work.Each(view.Names))
            {
                naming.Put(agent, path, extract);
            }

            foreach (var (path, extract) in Work.Each(view.Coming ?? ImmutableSortedDictionary<string, string>.Empty))
            {
                naming.PutComing(agent, path, extract);
            }
        }

        return naming;
    }

    /// <summary>What <paramref name="views"/> name, a step each view and each of their entries: the index made whole of every view's record.</summary>
    /// <param name="views">Every view's record.</param>
    public static CodeGraphViewsNaming Of(IEnumerable<CodeGraphView> views)
    {
        ArgumentNullException.ThrowIfNull(views);

        var naming = new CodeGraphViewsNaming();

        foreach (var view in Work.Each(views))
        {
            naming.Hold(view.Agent, view.Writing);

            foreach (var (path, entry) in Work.Each(view.Files))
            {
                if (entry.Extract is { } extract)
                {
                    naming.Put(view.Agent, path, extract);
                }
            }
        }

        return naming;
    }

    /// <summary>
    /// Whether a view names <paramref name="extract"/> at <paramref name="path"/> - its record taken on, or one a writing is about
    /// to write: a step each agent whose view names one there.
    /// </summary>
    /// <param name="path">The path, from the tree's root.</param>
    /// <param name="extract">The extract's name.</param>
    public bool Names(string path, string extract)
        => _agents.TryGetValue(path, out var agents)
            && Work.Each(agents).Any(agent => _views[agent].Names(path, extract));

    /// <summary>
    /// Whether it names the record of <paramref name="agent"/>'s view whose head names the writing <paramref name="writing"/>
    /// (<see cref="CodeGraphView.Writing"/>): that very writing taken on - never a record that names none, which an earlier
    /// release wrote and no writing of this build's took on, nor one a writing that stopped before it was taken on wrote.
    /// </summary>
    /// <param name="agent">The agent.</param>
    /// <param name="writing">The writing the record's head names; null where it names none.</param>
    public bool Holds(string agent, string? writing)
        => writing is not null && _views.TryGetValue(agent, out var held) && string.Equals(held.Writing, writing, StringComparison.Ordinal);

    /// <summary>
    /// Whether it holds what a record of <paramref name="agent"/>'s view a writing was about to write names, beside its record
    /// taken on (<see cref="CodeGraphIndexedView.Coming"/>): that writing is under way, or stopped, or failed, before its record
    /// was taken on.
    /// </summary>
    /// <param name="agent">The agent.</param>
    public bool IsComing(string agent) => _views.TryGetValue(agent, out var held) && held.Coming.Count > 0;

    /// <summary>
    /// The line of the journal named <paramref name="journal"/> of what the record <paramref name="view"/>, about to be written,
    /// names that the record taken on does not - written before it is, so the index never names less than the views' records:
    /// a step each of its entries; null where it names nothing more.
    /// </summary>
    /// <param name="journal">The journal the line is of.</param>
    /// <param name="view">The record about to be written.</param>
    public CodeGraphViewsIndexChange? ComingOf(string journal, CodeGraphView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        var put = PutOf(_views.GetValueOrDefault(view.Agent), view);

        return put.Count == 0 ? null : new CodeGraphViewsIndexChange(journal, view.Agent, null, Gone: false, Coming: true, put, [], JournalLines.MadeName());
    }

    /// <summary>Each path <paramref name="view"/>'s record names an extract at that the record of it taken on, <paramref name="held"/>, does not name it at, with that extract: a step each of its entries.</summary>
    private static ImmutableSortedDictionary<string, string> PutOf(Held? held, CodeGraphView view)
    {
        var put = ImmutableSortedDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);

        foreach (var (path, entry) in Work.Each(view.Files))
        {
            if (entry.Extract is { } extract && !string.Equals(held?.Taken.GetValueOrDefault(path), extract, StringComparison.Ordinal))
            {
                put[path] = extract;
            }
        }

        return put.ToImmutable();
    }

    /// <summary>
    /// The line of the journal named <paramref name="journal"/> of what <paramref name="agent"/>'s view, whose record is
    /// <paramref name="view"/> now - none where it is taken out -, holds otherwise than is held: a step each of its entries now
    /// and each path held of it; null where it holds what is held, or is taken out and none is held.
    /// </summary>
    /// <param name="journal">The journal the line is of.</param>
    /// <param name="agent">The agent whose view it is.</param>
    /// <param name="view">Its record now; null where it is taken out.</param>
    public CodeGraphViewsIndexChange? LineOf(string journal, string agent, CodeGraphView? view)
    {
        var held = _views.GetValueOrDefault(agent);

        if (view is null)
        {
            return held is null ? null : new CodeGraphViewsIndexChange(journal, agent, null, Gone: true, Coming: false, ImmutableSortedDictionary<string, string>.Empty, [], JournalLines.MadeName());
        }

        var put = PutOf(held, view);
        var removed = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var path in Work.Each(held?.Taken.Keys ?? Enumerable.Empty<string>()))
        {
            if (view.Files.GetValueOrDefault(path)?.Extract is null)
            {
                removed.Add(path);
            }
        }

        return held is not null && string.Equals(held.Writing, view.Writing, StringComparison.Ordinal) && held.Coming.Count == 0 && put.Count == 0 && removed.Count == 0
            ? null
            : new CodeGraphViewsIndexChange(journal, agent, view.Writing, Gone: false, Coming: false, put, [.. removed], JournalLines.MadeName());
    }

    /// <summary>
    /// Takes <paramref name="line"/> on: the view gone, each path it named taken out; what a record about to be written names
    /// held beside what is held, in place of any held before; else the writing it names held, what was coming taken out, each
    /// path it takes out gone from its view, then each it puts in held - a step each.
    /// </summary>
    /// <param name="line">The line.</param>
    public void Apply(CodeGraphViewsIndexChange line)
    {
        ArgumentNullException.ThrowIfNull(line);

        if (line.Gone)
        {
            Drop(line.Agent);
            return;
        }

        if (line.Coming)
        {
            Hold(line.Agent, _views.GetValueOrDefault(line.Agent)?.Writing);
            Unput(line.Agent);

            foreach (var (path, extract) in Work.Each(line.Put))
            {
                PutComing(line.Agent, path, extract);
            }

            return;
        }

        Hold(line.Agent, line.Writing);
        Unput(line.Agent);

        foreach (var path in Work.Each(line.Removed))
        {
            Take(line.Agent, path);
        }

        foreach (var (path, extract) in Work.Each(line.Put))
        {
            Put(line.Agent, path, extract);
        }
    }

    /// <summary>The index of what is held, whole, under <paramref name="journal"/>: a step each view and each path a view names an extract at or a coming record does.</summary>
    /// <param name="journal">The journal it is named under.</param>
    public CodeGraphViewsIndex Record(string? journal)
        => new(
            CodeGraphViewsIndex.CurrentSchema,
            Work.Each(_views).ToImmutableSortedDictionary(
                view => view.Key,
                view => new CodeGraphIndexedView(view.Value.Writing, Work.Each(view.Value.Taken).ToImmutableSortedDictionary(StringComparer.Ordinal))
                {
                    Coming = view.Value.Coming.Count == 0 ? null : Work.Each(view.Value.Coming).ToImmutableSortedDictionary(StringComparer.Ordinal),
                },
                StringComparer.Ordinal))
        {
            Journal = journal,
        };

    /// <summary>Holds <paramref name="agent"/>'s view, its record's writing <paramref name="writing"/>.</summary>
    private void Hold(string agent, string? writing)
    {
        if (_views.TryGetValue(agent, out var held))
        {
            held.Writing = writing;
            return;
        }

        _views[agent] = new Held { Writing = writing };
        Size++;
    }

    /// <summary>Holds nothing of <paramref name="agent"/>'s view: each path it or a coming record named taken out, a step each.</summary>
    private void Drop(string agent)
    {
        if (!_views.Remove(agent, out var held))
        {
            return;
        }

        Size -= 1 + held.Taken.Count + held.Coming.Count;

        foreach (var path in Work.Each(held.Taken.Keys.Concat(held.Coming.Keys)))
        {
            if (_agents.TryGetValue(path, out var agents) && agents.Remove(agent) && agents.Count == 0)
            {
                _agents.Remove(path);
            }
        }
    }

    /// <summary>Holds that <paramref name="agent"/>'s view, held, names <paramref name="extract"/> at <paramref name="path"/>.</summary>
    private void Put(string agent, string path, string extract)
    {
        var names = _views[agent].Taken;

        if (names.TryAdd(path, extract))
        {
            Size++;
            List(agent, path);
            return;
        }

        names[path] = extract;
    }

    /// <summary>Holds that the record of <paramref name="agent"/>'s view, held, about to be written names <paramref name="extract"/> at <paramref name="path"/>.</summary>
    private void PutComing(string agent, string path, string extract)
    {
        var coming = _views[agent].Coming;

        if (coming.TryAdd(path, extract))
        {
            Size++;
            List(agent, path);
            return;
        }

        coming[path] = extract;
    }

    /// <summary>Holds that <paramref name="agent"/>'s view, held, names no extract at <paramref name="path"/>.</summary>
    private void Take(string agent, string path)
    {
        var held = _views[agent];

        if (held.Taken.Remove(path))
        {
            Size--;
            Unlist(agent, held, path);
        }
    }

    /// <summary>Holds nothing a record of <paramref name="agent"/>'s view, held, was about to write names: a step each path it named.</summary>
    private void Unput(string agent)
    {
        var held = _views[agent];

        foreach (var path in Work.Each(held.Coming.Keys.ToList()))
        {
            held.Coming.Remove(path);
            Size--;
            Unlist(agent, held, path);
        }
    }

    /// <summary>Holds that <paramref name="agent"/>'s view names one at <paramref name="path"/>.</summary>
    private void List(string agent, string path)
    {
        if (!_agents.TryGetValue(path, out var agents))
        {
            _agents[path] = agents = new HashSet<string>(StringComparer.Ordinal);
        }

        agents.Add(agent);
    }

    /// <summary>Holds that <paramref name="agent"/>'s view names none at <paramref name="path"/> where neither its record taken on nor a coming one does.</summary>
    private void Unlist(string agent, Held held, string path)
    {
        if (!held.Taken.ContainsKey(path) && !held.Coming.ContainsKey(path) && _agents.TryGetValue(path, out var agents) && agents.Remove(agent) && agents.Count == 0)
        {
            _agents.Remove(path);
        }
    }

    /// <summary>What is held of one view: the writing of its record taken on, the extract it names at each path, and what a record about to be written names beside.</summary>
    private sealed class Held
    {
        /// <summary>The writing of its record taken on; null where it names none.</summary>
        public string? Writing { get; set; }

        /// <summary>The extract its record taken on names at each path.</summary>
        public Dictionary<string, string> Taken { get; } = new(StringComparer.Ordinal);

        /// <summary>The extract a record about to be written names at each path its record taken on names another, or none, at.</summary>
        public Dictionary<string, string> Coming { get; } = new(StringComparer.Ordinal);

        /// <summary>Whether it names <paramref name="extract"/> at <paramref name="path"/>: its record taken on, or a coming one.</summary>
        public bool Names(string path, string extract)
            => string.Equals(Taken.GetValueOrDefault(path), extract, StringComparison.Ordinal) || string.Equals(Coming.GetValueOrDefault(path), extract, StringComparison.Ordinal);
    }
}
