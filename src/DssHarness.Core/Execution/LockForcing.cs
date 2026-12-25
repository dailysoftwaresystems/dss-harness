namespace DssHarness.Core.Execution;

/// <summary>
/// What a command's <c>--force-lock</c> takes: each hold of a lock, and each owner of a directory, that stood as the command
/// began, and nothing taken since. The option is a person's decision about what they saw, and a run that began while this
/// one read what changed, copied a tree or waited for its machine is one they never saw: it is waited for, or refuses this
/// one, as it does a command without the option. Told by the entry whole - what it holds, who holds it and when it was
/// taken, compared for being the same and never for its order, so no clock is weighed - for a run that gave a lock up and
/// took it again holds it anew.
/// </summary>
public sealed class LockForcing
{
    private readonly HashSet<LockEntry> _holds;
    private readonly HashSet<(string File, LogOwner Owner)> _owners;

    private LockForcing(LockForce asked, IEnumerable<LockEntry> holds, IEnumerable<(string File, LogOwner Owner)> owners)
        => (Asked, _holds, _owners) = (asked, [.. holds.Select(Told)], [.. owners.Select(owner => (owner.File, Told(owner.Owner)))]);

    /// <summary>A command that has no <c>--force-lock</c>: it takes nothing another holds.</summary>
    public static LockForcing Unoffered { get; } = new(LockForce.Unoffered, [], []);

    /// <summary>A command that has <c>--force-lock</c>, not given: it takes nothing another holds, and is told of the option.</summary>
    public static LockForcing Offered { get; } = new(LockForce.Offered, [], []);

    /// <summary><c>--force-lock</c> given, over what stood as its command began.</summary>
    /// <param name="holds">Each hold of the locks it may take (<see cref="RunLock.Stood"/>).</param>
    /// <param name="owners">Each owner of a directory it may claim, by its owner file (<see cref="DirectoryClaims.Stood"/>).</param>
    internal static LockForcing Given(IEnumerable<LockEntry> holds, IEnumerable<(string File, LogOwner Owner)> owners) => new(LockForce.Given, holds, owners);

    /// <summary>What the asking command's <c>--force-lock</c> comes to, which tells the way out a holder is named with (<see cref="WayOut"/>).</summary>
    public LockForce Asked { get; }

    /// <summary>This, over <paramref name="owners"/> too, where the option was given.</summary>
    /// <param name="owners">Each owner of a directory the command may claim beside those it knew of already.</param>
    internal LockForcing With(IEnumerable<(string File, LogOwner Owner)> owners)
        => Asked == LockForce.Given ? new(Asked, _holds, _owners.Concat(owners)) : this;

    /// <summary>Whether the option takes <paramref name="entry"/>: it was given, and that hold stood as the command began.</summary>
    /// <param name="entry">An entry in the way.</param>
    internal bool Takes(LockEntry entry) => _holds.Contains(Told(entry));

    /// <summary>Whether the option takes a directory from <paramref name="owner"/>: it was given, and that owner had it as the command began.</summary>
    /// <param name="file">The directory's owner file.</param>
    /// <param name="owner">Who owns it now.</param>
    internal bool Takes(string file, LogOwner owner) => _owners.Contains((file, Told(owner)));

    // The system a holder runs on is kept beside its record, in a file of its own: not part of what tells one hold from another.
    private static LockEntry Told(LockEntry entry) => entry with { Holder = entry.Holder with { System = null } };

    private static LogOwner Told(LogOwner owner) => owner with { System = null };
}
