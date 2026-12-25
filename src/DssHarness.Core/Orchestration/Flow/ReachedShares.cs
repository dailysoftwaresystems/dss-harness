namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What each node asked for (<see cref="Reach{T}"/>) is given by every <see cref="Reached"/> that holds it: a share given to
/// one goes to each of its nodes, and what a node was given is asked by its number, none of them listed - what
/// <see cref="ReachedWeights"/> adds up of the nodes, given back to them. Each part of the runs is gone through once, however
/// many share it: it waits for the last of those that hold it, and takes what they were given together.
/// </summary>
/// <param name="asked">How many nodes are asked for (<see cref="Reach{T}.Asked"/>).</param>
internal sealed class ReachedShares(int asked)
{
    /// <summary>Where what the numbers are given rises and falls, each as the sum of a stretch of numbers ending at it, as long as the number's lowest bit: what a number is given is the sum of as few of them as it has bits.</summary>
    private readonly Int128[] _turns = new Int128[asked + 2];

    /// <summary>Of each part expected, how many that hold it have not been given yet, and what those given were given together.</summary>
    private readonly Dictionary<Reached, (int Waiting, Int128 Share)> _parts = new(ReferenceEqualityComparer.Instance);

    /// <summary>Says that <paramref name="reached"/> is to be given a share once more (<see cref="Give"/>): said of every one before the first is given.</summary>
    /// <param name="reached">Nodes of the graph.</param>
    public void Expect(Reached reached)
    {
        ArgumentNullException.ThrowIfNull(reached);

        var pending = new Stack<Reached>([reached]);

        while (pending.TryPop(out var part))
        {
            if (!part.Any)
            {
                continue;
            }

            Work.Step();

            var met = _parts.TryGetValue(part, out var held);
            _parts[part] = (held.Waiting + 1, Int128.Zero);

            if (!met)
            {
                pending.Push(part.Below);
                pending.Push(part.Above);
            }
        }
    }

    /// <summary>Gives each node <paramref name="reached"/> holds <paramref name="share"/>: they have it once everything expected that holds them was given its own.</summary>
    /// <param name="reached">What was expected (<see cref="Expect"/>).</param>
    /// <param name="share">What each is given.</param>
    public void Give(Reached reached, long share)
    {
        ArgumentNullException.ThrowIfNull(reached);

        var pending = new Stack<(Reached Part, Int128 Share)>([(reached, share)]);

        while (pending.TryPop(out var given))
        {
            if (!given.Part.Any)
            {
                continue;
            }

            Work.Step();

            var (waiting, whole) = _parts[given.Part];
            whole += given.Share;

            if (waiting > 1)
            {
                _parts[given.Part] = (waiting - 1, whole);
                continue;
            }

            _ = _parts.Remove(given.Part);
            Turn(given.Part.Run.First, whole);
            Turn(given.Part.Run.Last + 1, -whole);
            pending.Push((given.Part.Below, whole));
            pending.Push((given.Part.Above, whole));
        }
    }

    /// <summary>What the node numbered <paramref name="number"/> was given, once everything expected that holds it was given its share.</summary>
    /// <param name="number">The node's number, from 1; 0 for a node not asked for, which is given nothing.</param>
    public Int128 Of(int number)
    {
        Work.Step();

        var given = Int128.Zero;

        for (var at = number; at > 0; at -= at & -at)
        {
            given += _turns[at];
        }

        return given;
    }

    /// <summary>Raises what every number from <paramref name="number"/> on is given by <paramref name="by"/>.</summary>
    private void Turn(int number, Int128 by)
    {
        for (var at = number; at < _turns.Length; at += at & -at)
        {
            _turns[at] += by;
        }
    }
}
