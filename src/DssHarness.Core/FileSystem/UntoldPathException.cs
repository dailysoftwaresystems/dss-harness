namespace DssHarness.Core.FileSystem;

/// <summary>
/// Where a path leads cannot be told: the walk of its links (<see cref="HeldLinkWalk"/>) met a place it could not see past
/// - a directory this process could not hold or may not pass through or look a name up in, a place that could not be opened
/// for a fault of the system's, a link it may not or could not read or that leads to no place it can follow, a root
/// or a volume it could not hold or whose name the system gives could not be taken, a path from a root its text cannot
/// place - past which a name may be a link that leads anywhere. Never taken for a place that is not there, nor the rest
/// read as spelt, nor a failure to read: whoever asks where the path leads to tell whether it is let through refuses it,
/// naming that place, and whoever asks for anything else lets it through, to end the command 13 naming it.
/// </summary>
/// <remarks>
/// A type of its own, never an <see cref="IOException"/>: no catch of a file failure takes it by its type, and the one rule
/// a file failure is read by (<see cref="DssHarness.Core.Results.KnownCauses.FileFailure"/>) is never true of it. A catch that means to take
/// it names it.
/// </remarks>
/// <param name="path">The path walked.</param>
/// <param name="place">The place the walk could not see past, as the walk reached it.</param>
/// <param name="why">What the place is that the walk could not see past it, as a clause after "which".</param>
/// <param name="inner">What the system said of the place, where it said something.</param>
public sealed class UntoldPathException(string path, string place, string why, Exception? inner = null)
    : Exception($"Where {LeadsOf(path, place, why)}.", inner)
{
    /// <summary>The path walked, as it was asked: what carries the refusal elsewhere raises it again from the three.</summary>
    public string Path { get; } = path;

    /// <summary>The place the walk could not see past, as the walk reached it.</summary>
    public string Place { get; } = place;

    /// <summary>What the place is that the walk could not see past it, as a clause after "which".</summary>
    public string Why { get; } = why;

    /// <summary>
    /// The links being followed as the walk ended, each by its path as the walk reached it: what stands at any of them says
    /// where the path leads, so whoever may write one may lead it anywhere. Set by the walk; none where no walk raised this.
    /// </summary>
    public IReadOnlyList<string> Following { get; internal set; } = [];

    /// <summary>
    /// What cannot be told, as a clause after where a path leads - "cannot be told past '&lt;place&gt;', which &lt;why&gt;":
    /// the one spelling of it, which this message and every refusal that names the place read.
    /// </summary>
    public string Past => Clause(Place, Why);

    /// <summary>
    /// Where the path leads, as a clause after "where" - "'&lt;path&gt;' leads cannot be told past '&lt;place&gt;', which
    /// &lt;why&gt;": the one spelling of it, which this message (<c>Where {Leads}.</c>), the refusal of the place - the words
    /// every end that names the place after its own says it in - and the last record of a session the place ended read, so
    /// none is recased to fit another.
    /// </summary>
    public string Leads => LeadsOf(Path, Place, Why);

    /// <summary>
    /// Whether the system denied this process the place (<see cref="UnauthorizedAccessException"/>) - as its own look there,
    /// a program's stat among them, would be denied - rather than the place could not be held or named.
    /// </summary>
    public bool Denied => InnerException is UnauthorizedAccessException;

    private static string Clause(string place, string why) => $"cannot be told past '{place}', which {why}";

    private static string LeadsOf(string path, string place, string why) => $"'{path}' leads {Clause(place, why)}";
}
