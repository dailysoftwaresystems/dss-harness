using DssHarness.Core.Output;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase;

/// <summary>What a resolver keeps running while one tree is bound, held by that bind alone (<see cref="CodeGraphBind"/>).</summary>
public interface IKeptWhileBound
{
    /// <summary>
    /// Ends it, whatever it is doing; what is to be said of it, each a whole sentence but its end. What could not be ended is among that, raised by nothing but a stop of the sync's.
    /// </summary>
    Task<IReadOnlyList<string>> LetGoAsync();
}

/// <summary>
/// One bind of one tree (<see cref="CodeGraphResolvers.BindAsync"/>), as the resolver bound by finds it from any question asked under it: what it keeps running for the tree is the bind's, made in it,
/// ended with it and shared with no other. A resolver is one for the whole process and binds several trees at once, each in the isolation, and until the stop, of its own sync: a process that answered for two of
/// them would run one's code where the other's is told, and end with whichever ended first.
/// </summary>
public sealed class CodeGraphBind
{
    private static readonly AsyncLocal<CodeGraphBind?> Ambient = new();

    private readonly Lock _gate = new();
    private readonly Dictionary<object, IKeptWhileBound> _kept = new(ReferenceEqualityComparer.Instance);
    private readonly List<string> _said = [];

    private CodeGraphBind()
    {
    }

    /// <summary>The bind this flow is of; null under none, where nothing is kept running.</summary>
    public static CodeGraphBind? Current => Ambient.Value;

    /// <summary>Begins one, for everything this flow does from here on: ended by who began it (<see cref="EndAsync"/>).</summary>
    public static CodeGraphBind Begin() => Ambient.Value = new CodeGraphBind();

    /// <summary>What <paramref name="owner"/> keeps in this bind, made at its first ask.</summary>
    /// <typeparam name="T">What it keeps.</typeparam>
    /// <param name="owner">Who keeps it: one thing each.</param>
    /// <param name="make">Makes it.</param>
    public T Kept<T>(object owner, Func<T> make)
        where T : class, IKeptWhileBound
    {
        ArgumentNullException.ThrowIfNull(make);

        lock (_gate)
        {
            if (!_kept.TryGetValue(owner, out var kept))
            {
                _kept[owner] = kept = make();
            }

            return (T)kept;
        }
    }

    /// <summary>Tells what is to be said of the bind once it is over, a whole sentence but its end: a program of a tool that failed, or did not end well. Said once, however often it is told.</summary>
    /// <param name="what">What.</param>
    public void Say(string what)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(what);

        lock (_gate)
        {
            if (!_said.Contains(what, StringComparer.Ordinal))
            {
                _said.Add(what);
            }
        }
    }

    /// <summary>Tells the bind under way, where <paramref name="why"/> says one, why what <paramref name="language"/> was bound from could not be kept: the answers stand, and the next sync has nothing to go on from.</summary>
    /// <param name="language">The language.</param>
    /// <param name="why">Why; null where it was kept.</param>
    internal static void Unkept(string language, string? why)
    {
        if (why is not null)
        {
            Current?.Say($"what {language} was bound from could not be kept, so the next sync binds all of it again: {OnOneLine(why)}");
        }
    }

    /// <summary>The first line of <paramref name="why"/> that says anything, as one line and without its end: what a program or a project's own error wrote is told over as many as that is.</summary>
    internal static string OnOneLine(string why)
        => ReportText.Printable(LineSplitter.LinesOf(why).Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0) ?? "it said nothing").TrimEnd('.');

    /// <summary>Ends everything kept in it, each whatever the end of another met, and answers what is to be said of them, after what the bind was told (<see cref="Say"/>); what one of them raised, a stop among it, is raised once all have ended, the first alone.</summary>
    public async Task<IReadOnlyList<string>> EndAsync()
    {
        List<IKeptWhileBound> kept;

        lock (_gate)
        {
            kept = [.. _kept.Values];
            _kept.Clear();
        }

        // All of them are waited for, whatever one of them raises.
        var ended = (await Task.WhenAll(kept.Select(one => one.LetGoAsync())).ConfigureAwait(false)).SelectMany(said => said).ToList();

        lock (_gate)
        {
            return [.. _said, .. ended];
        }
    }
}
