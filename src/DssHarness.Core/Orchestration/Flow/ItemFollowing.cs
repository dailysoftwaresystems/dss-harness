using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A work item of a run as it is followed: its records read once, then only as they change - the run's facts where their file
/// was written since, and of its step log the lines past the last one read. A run whose records an earlier release writes keeps
/// all of them in one file, written whole at each change, and is read as it is written.
/// </summary>
internal sealed class ItemFollowing
{
    private readonly IFileSystem _fileSystem;
    private readonly OrchestrationStore _store;
    private readonly OrchestratorLayout _layout;

    /// <summary>The steps that may say more, in the order they began: each leaves once it ended and is told whole.</summary>
    private readonly LinkedList<ItemViewStep> _open = [];

    /// <summary>The place of each in <see cref="_open"/>, by its instance.</summary>
    private readonly Dictionary<string, LinkedListNode<ItemViewStep>> _places = new(StringComparer.Ordinal);

    private FlowItems _items = null!;
    private ItemViewReader _reader = null!;
    private FileStanding? _stamp;
    private FlowStepsHeld? _held;
    private LogPlace _place;

    /// <summary>What <see cref="FlowItems.ItemOf"/> named the item by as it was last read whole: found one with another since, both are read again.</summary>
    private string? _item;

    /// <summary>The item <paramref name="named"/> as the run's records hold it now.</summary>
    /// <param name="fileSystem">Reads the run's facts' standing and its step log.</param>
    /// <param name="store">Reads the run's records.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="named">The item.</param>
    public ItemFollowing(IFileSystem fileSystem, OrchestrationStore store, OrchestratorLayout layout, FlowNamedItem named)
    {
        (_fileSystem, _store, _layout) = (fileSystem, store, layout);
        _stamp = fileSystem.StandingOf(layout.FlowFile);
        ReadWhole(named);
    }

    /// <summary>The item, as the run's records hold it.</summary>
    public FlowNamedItem Named => _reader.Named;

    /// <summary>How it stands, by its record's word; null where it has not begun.</summary>
    public string? State => _reader.State;

    /// <summary>Whether it ended.</summary>
    public bool Ended => _reader.Ended;

    /// <summary>The run's facts as last read.</summary>
    public FlowState Run { get; private set; } = null!;

    /// <summary>The steps that may say more, in the order they began.</summary>
    public IEnumerable<ItemViewStep> Open => _open;

    /// <summary>Lets go of the steps told whole.</summary>
    /// <param name="settled">Their instances.</param>
    public void Settle(IReadOnlySet<string> settled)
    {
        foreach (var instance in settled)
        {
            Leaves(instance);
        }
    }

    /// <summary>Takes what the run recorded since, where it recorded anything.</summary>
    public void Refresh()
    {
        // The stamp before the read: what is written as it is read is a change the next look finds.
        var stamp = _fileSystem.StandingOf(_layout.FlowFile);

        if (stamp == _stamp && stamp is not null)
        {
            return;
        }

        // Taken for read only once it is: a look a file another program holds ended part way reads all of it again at the next.
        _stamp = null;
        TakeChanges();
        _stamp = stamp;
    }

    /// <summary>Takes what the run recorded since the last look that read all it asked.</summary>
    private void TakeChanges()
    {
        if (_held is null)
        {
            ReadWhole(Named);
            return;
        }

        var run = Facts();

        if (run is FlowFile || run.Log!.Through < _place.Bytes)
        {
            ReadWhole(Named);
            return;
        }

        var anew = false;
        var before = _held;

        // Read whole again by whatever look comes next, where this one ends part way through the lines.
        _held = null;

        try
        {
            (_held, _place) = FileHeld.Said(_layout.StepsFile, () => FlowStepsLog.ReadOn(_fileSystem, _layout.StepsFile, before, _place, run.Log.Through, (held, line) => anew |= !Take(held, line)));
            Run = run;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.Unreadable)
        {
            // A log made again since is no rest of the one read: what stands is read from its start, which says whether it reads.
            anew = true;
        }

        if (anew)
        {
            ReadWhole(Named);
        }
    }

    private FlowState Facts() => _store.ReadFlowState(_layout) ?? throw new HarnessException(HarnessExit.Refused, $"'{_layout.FlowFile}', the run's state, is gone.");

    /// <summary>Takes one line of the step log.</summary>
    /// <returns>Whether it could be: false where what it says is told only by the run's records read whole.</returns>
    private bool Take(FlowStepsHeld held, FlowStepsLine line)
    {
        foreach (var dropped in line.Drop ?? [])
        {
            _reader.Drop(dropped);
            _items.Forgets(dropped);
            Leaves(dropped);
        }

        foreach (var put in line.Put ?? [])
        {
            var record = held.Steps.Of(put.Instance) ?? put;

            if (_items.Ids.Keyed && _items.Ids.Hold([(record.Instance, record.Parent, record.Mark)]) is not null)
            {
                return false;
            }

            if (record.Group && _items.Ids.ItemOrNone(record.Instance) == record.Instance)
            {
                // Whose an item is that its record does not settle, and one planned and followed before it began, are told by
                // reading every item together.
                if (record is { CarriesOn: null, MayCarryOn: null } || (_item is null && FlowWorkItems.NameOf(record.Item) == Named.Name))
                {
                    return false;
                }

                _items.Take(FlowItemStep.Of(record, began: false));
            }

            _items.Names(record.Instance, record.Agent, record.Made, FlowItems.MakesOne(record.Type, record.State == nameof(FlowInstanceState.Done)));

            if (_item is not null && _items.ItemOf(_item) != _item)
            {
                return false;
            }

            if (_reader.Take(record) is { } step && ItemViewReader.HasBegun(record))
            {
                Opens(step);
            }
        }

        return true;
    }

    private void Opens(ItemViewStep step)
    {
        if (_places.TryGetValue(step.Record.Instance, out var at))
        {
            at.Value = step;
        }
        else
        {
            _places[step.Record.Instance] = _open.AddLast(step);
        }
    }

    private void Leaves(string instance)
    {
        if (_places.Remove(instance, out var at))
        {
            _open.Remove(at);
        }
    }

    private void ReadWhole(FlowNamedItem named)
    {
        var run = Facts();
        FlowFile flow;

        if (run is FlowFile whole)
        {
            (flow, _held, _place) = (whole, null, default);
        }
        else
        {
            (_held, _place) = FileHeld.Said(_layout.StepsFile, () => FlowStepsLog.ReadOn(_fileSystem, _layout.StepsFile, held: null, from: default, run.Log!.Through, each: null));
            flow = FlowFile.Of(run, _held!.Inputs, _held.Steps, [], _held.Redirects);
        }

        Run = run;
        _items = FlowItems.Of(flow);

        // One found one with another since, or begun since it was planned, is the item its instance or its name now says.
        var now = named.Item is { } item
            ? named with { Item = _items.ItemOf(item) ?? item }
            : FlowNamedItems.Of(flow, _items).Find(named.Name).Item ?? named;

        _item = now.Item;
        _reader = ItemViewReader.Of(flow, _items, now);
        _open.Clear();
        _places.Clear();

        foreach (var step in _reader.View().Steps.Where(step => ItemViewReader.HasBegun(step.Record)))
        {
            Opens(step);
        }
    }
}
