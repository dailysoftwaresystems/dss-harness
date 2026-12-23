namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The room there is to start steps: how much of each tree is held in all, how much of each pool's limit is taken, how many
/// steps run and whether a step that runs alone is among them. The run keeps one as what holds and runs changes - the claims
/// of what runs, of a runner that outlived its attempt, of an advice the loop has neither read the end of nor let go of, the
/// limits what runs takes, the agents held open - each given back as it goes (<see cref="Hold"/>, <see cref="Runs"/>,
/// <see cref="Take"/>, each by a count that may be negative); and each admission walk asks one of its own over it
/// (<see cref="Walk"/>), which adds what the walk lets start and what waits on a claim and keeps it, and never changes the
/// kept one. Each tree is kept by how many claims hold it at
/// each level (<see cref="FlowClaims.LevelOf"/>), so its level is the highest that any holds and a claim given back lowers it
/// to what is still held, and whether a claim meets what is held is one look at its own tree (<see cref="FlowClaims.Meets"/>);
/// each pool is kept at the sum of what counts against it. A step asked costs what it claims and the one limit it counts
/// against, and a walk's room costs nothing to make: never what is held or how many run (<see cref="Work.Step"/>).
/// </summary>
internal sealed class FlowRoom
{
    /// <summary>The highest level a claim takes: a tree's counts hold one for each level from <see cref="FlowTreeLevel.Read"/> to it.</summary>
    private const int Levels = (int)FlowTreeLevel.Write;

    /// <summary>The room this one stands over, read beside its own; null for the run's kept one.</summary>
    private readonly FlowRoom? _under;

    /// <summary>For each tree, by its name as claims say it: how many claims hold it at each level above free; a tree not here is free.</summary>
    private readonly Dictionary<string, int[]> _levels = new(StringComparer.Ordinal);

    /// <summary>How much of each pool's limit is taken: by the limit, and the use whose limit it is - none for the run's own.</summary>
    private readonly Dictionary<(FlowUseKey Key, FlowScope.Placed? Pool), int> _taken = [];

    private int _running;
    private int _alone;

    /// <summary>A room with nothing held, taken or running: the one the run keeps.</summary>
    public FlowRoom()
    {
    }

    private FlowRoom(FlowRoom under) => _under = under;

    /// <summary>How many steps run, the ones a walk let start among them.</summary>
    public int Running => _running + (_under?.Running ?? 0);

    /// <summary>Whether a step that runs alone (<see cref="WorkflowStep.Alone"/>) is among what runs.</summary>
    public bool Alone => _alone > 0 || _under is { Alone: true };

    /// <summary>
    /// A room of one admission walk over this one: it reads all this one holds and takes, and what is held, taken or run in it
    /// stays its own. Made in one step, however much this one holds.
    /// </summary>
    public FlowRoom Walk()
    {
        Work.Step();
        return new(this);
    }

    /// <summary>
    /// Holds each of <paramref name="claims"/> from here - its tree held at least as much as the claim takes - or, where
    /// <paramref name="by"/> is negative, gives back each that was held so: its tree then held as much as the claims still on
    /// it take.
    /// </summary>
    /// <param name="claims">What runs, lingers, advises, starts or waits on a claim holds or keeps.</param>
    /// <param name="by">One to hold them; minus one to give them back.</param>
    public void Hold(IEnumerable<FlowClaim> claims, int by = 1)
    {
        ArgumentNullException.ThrowIfNull(claims);

        foreach (var claim in claims)
        {
            Work.Step();

            if (!_levels.TryGetValue(claim.Tree, out var counts))
            {
                _levels[claim.Tree] = counts = new int[Levels];
            }

            counts[(int)FlowClaims.LevelOf(claim.Kind) - 1] += by;
        }
    }

    /// <summary>
    /// Whether any of <paramref name="claims"/> cannot stand beside what is held of its tree: the run lock's lattice
    /// (<see cref="FlowClaim.Conflicts"/>), asked of the highest level held, which meets a claim wherever any one claim held
    /// beside it would.
    /// </summary>
    /// <param name="claims">What a step would claim as it starts.</param>
    public bool Meets(IReadOnlyList<FlowClaim> claims)
    {
        ArgumentNullException.ThrowIfNull(claims);

        foreach (var claim in claims)
        {
            Work.Step();

            if (FlowClaims.Meets(claim.Kind, LevelOf(claim.Tree)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Counts a step among what runs, one that runs alone or not; or, where <paramref name="by"/> is negative, no more.</summary>
    /// <param name="alone">Whether it runs alone.</param>
    /// <param name="by">One where it runs; minus one where it no longer does.</param>
    public void Runs(bool alone, int by = 1)
    {
        Work.Step();
        _running += by;
        _alone += alone ? by : 0;
    }

    /// <summary>Takes <paramref name="count"/> more of the limit <paramref name="key"/> of <paramref name="pool"/>; a negative count gives that much back.</summary>
    /// <param name="key">The limit.</param>
    /// <param name="pool">The use whose limit it is; null for the run's own.</param>
    /// <param name="count">How much of it: the processes a step took, or one; negative where they are given back.</param>
    public void Take(FlowUseKey key, FlowScope.Placed? pool, int count)
    {
        Work.Step();
        _taken[(key, pool)] = _taken.GetValueOrDefault((key, pool)) + count;
    }

    /// <summary>How much of the limit <paramref name="key"/> of <paramref name="pool"/> is taken.</summary>
    /// <param name="key">The limit.</param>
    /// <param name="pool">The use whose limit it is; null for the run's own.</param>
    public int Taken(FlowUseKey key, FlowScope.Placed? pool)
    {
        Work.Step();
        return _taken.GetValueOrDefault((key, pool)) + (_under?.Taken(key, pool) ?? 0);
    }

    /// <summary>How much of <paramref name="tree"/> is held in all: the highest level any claim on it holds, here or under.</summary>
    public FlowTreeLevel LevelOf(string tree)
    {
        var level = _under?.LevelOf(tree) ?? FlowTreeLevel.Free;

        if (_levels.TryGetValue(tree, out var counts))
        {
            for (var at = Levels; at > (int)level; at--)
            {
                if (counts[at - 1] > 0)
                {
                    return (FlowTreeLevel)at;
                }
            }
        }

        return level;
    }
}
