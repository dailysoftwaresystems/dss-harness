namespace DssHarness.Core.Worktrees;

/// <summary>
/// Where a worktree sits under the worktrees root, and so what it is called: a plain worktree by its own name, and an
/// orchestrator's agent by both names, <c>orchestrator/agent</c>, as the directories it sits in are named. One
/// definition for every place a worktree is named or found - creating, deleting and listing it, the record of the
/// commit it was made from, and the name its copies on hosts are kept under - so no worktree is spelled two ways.
/// </summary>
public sealed record WorktreeAddress
{
    /// <summary>What joins an orchestrator's name to its agent's in an address, as their directories are joined.</summary>
    public const char Separator = '/';

    /// <summary>
    /// What joins them where a single path component is needed: the directory a host keeps a copy in, beside its main
    /// copy. A name never holds two hyphens together, and a copy's name is spelt so it never does either, so the two
    /// can never be read as one name.
    /// </summary>
    public const string CopySeparator = "--";

    /// <summary>What a copy's name begins with (<see cref="OfCopy"/>): no agent's and no worktree's name holds two hyphens together, so none is ever one.</summary>
    private const string CopyPrefix = "copy" + CopySeparator;

    private WorktreeAddress(IReadOnlyList<string> segments, bool isCopy = false)
    {
        Segments = segments;
        IsCopy = isCopy;
    }

    /// <summary>Whether this is a copy of a commit the engine keeps in a run's directory, nobody's worktree (<see cref="OfCopy"/>).</summary>
    public bool IsCopy { get; }

    /// <summary>The names, outermost first: one for a plain worktree; an orchestrator's and its agent's for an agent's.</summary>
    public IReadOnlyList<string> Segments { get; }

    /// <summary>What the worktree is called wherever a person reads or types it: <c>name</c>, or <c>orchestrator/agent</c>.</summary>
    public string Name => string.Join(Separator, Segments);

    /// <summary>Whether this is an orchestrator's agent's worktree.</summary>
    public bool IsNested => !IsCopy && Segments.Count == 2;

    /// <summary>The name the worktree's copies on hosts are kept under: <c>name</c>, or <c>orchestrator--agent</c>.</summary>
    public string CopyName => string.Join(CopySeparator, Segments);

    /// <summary>A plain worktree's address.</summary>
    /// <param name="name">A name that passed <see cref="WorktreeName.ValidateFormat"/>.</param>
    public static WorktreeAddress Plain(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new WorktreeAddress([name]);
    }

    /// <summary>An orchestrator's agent's address.</summary>
    /// <param name="orchestrator">The orchestrator's name, which passed <see cref="WorktreeName.ValidateFormat"/>.</param>
    /// <param name="agent">The agent's name, which passed it too.</param>
    public static WorktreeAddress Nested(string orchestrator, string agent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        return new WorktreeAddress([orchestrator, agent]);
    }

    /// <summary>
    /// The address of the copy of a commit the engine keeps at <paramref name="path"/>: by the run in whose directory it is, below
    /// <paramref name="orchestratorsDirectory"/>, and its own directory's name - or, where that name can be no part of a ref's, or the
    /// copy is in no run's directory, a digest of its place - so what keeps its commit alive is named for it alone, and a run's copies are found by the
    /// run's name once its directory is gone (<see cref="CopiesOf"/>). It is no address a person types, and never an agent's.
    /// </summary>
    /// <param name="orchestratorsDirectory">The directory the runs' own are in.</param>
    /// <param name="path">The copy's directory.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    public static WorktreeAddress OfCopy(string orchestratorsDirectory, string path, StringComparison comparison)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(orchestratorsDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var whole = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var name = Path.GetFileName(whole);
        var own = CopyPrefix + (name.Length is > 0 and < 100 && name.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_') ? name : FileSystem.HeldDirectory.KeyOf(whole));

        return RunOf(orchestratorsDirectory, whole, comparison) is { } run ? new([run, own], isCopy: true) : new([CopyPrefix + FileSystem.HeldDirectory.KeyOf(whole)], isCopy: true);
    }

    /// <summary>What the name of every copy in the directory of a run begins with (<see cref="OfCopy"/>), where <paramref name="directory"/> is a run's or in one; null where it is not.</summary>
    /// <param name="orchestratorsDirectory">The directory the runs' own are in.</param>
    /// <param name="directory">The directory.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    public static string? CopiesOf(string orchestratorsDirectory, string directory, StringComparison comparison)
        => RunOf(orchestratorsDirectory, Path.GetFullPath(directory), comparison) is { } run ? $"{run}{Separator}{CopyPrefix}" : null;

    /// <summary>The run whose directory <paramref name="whole"/> is or is in, by its name; null where it is in none, or that name is no run's.</summary>
    private static string? RunOf(string orchestratorsDirectory, string whole, StringComparison comparison)
        => FileSystem.PathContainment.IsStrictlyInside(orchestratorsDirectory, whole, comparison)
            && WorktreeName.ValidateFormat(FileSystem.PathContainment.Forward(Path.GetRelativePath(Path.GetFullPath(orchestratorsDirectory), whole)).Split(Separator)[0]).TryGetName(out var run, out _)
                ? run
                : null;

    /// <summary>
    /// Reads an address as typed: one name, or an orchestrator's and its agent's joined by <see cref="Separator"/>,
    /// each shaped as <see cref="WorktreeName.ValidateFormat"/> requires. Only the shape: the length each may have is
    /// the configuration's.
    /// </summary>
    /// <param name="text">What was typed.</param>
    /// <param name="address">The address, when it reads as one.</param>
    /// <param name="error">Why it does not, when it does not.</param>
    public static bool TryParse(string? text, out WorktreeAddress? address, out string error)
    {
        address = null;

        if (string.IsNullOrWhiteSpace(text) || !text.Contains(Separator, StringComparison.Ordinal))
        {
            if (!WorktreeName.ValidateFormat(text).TryGetName(out var name, out var nameError))
            {
                error = nameError;
                return false;
            }

            address = Plain(name);
            error = string.Empty;
            return true;
        }

        var segments = text.Split(Separator);

        if (segments.Length != 2)
        {
            error = $"'{text}' names more than an orchestrator and one of its agents: a worktree is named 'name', or 'orchestrator/agent'.";
            return false;
        }

        foreach (var segment in segments)
        {
            if (!WorktreeName.ValidateFormat(segment).TryGetName(out _, out var segmentError))
            {
                error = $"'{text}' is not a valid address: {segmentError}";
                return false;
            }
        }

        address = Nested(segments[0], segments[1]);
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// The agent's name, where <paramref name="name"/> is the address of an agent of <paramref name="orchestrator"/>;
    /// null for a plain worktree's, another orchestrator's agent's, or text that is no address.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="name">An address, as a listing names a worktree.</param>
    public static string? AgentOf(string orchestrator, string name)
        => AgentAddress(name) is { } agent && string.Equals(agent.Orchestrator, orchestrator, StringComparison.Ordinal)
            ? agent.Agent
            : null;

    /// <summary>
    /// The orchestrator and the agent <paramref name="name"/> addresses, where it is the address of an agent; null for a
    /// plain worktree's, or text that is no address.
    /// </summary>
    /// <param name="name">An address, as a listing names a worktree.</param>
    public static (string Orchestrator, string Agent)? AgentAddress(string name)
        => TryParse(name, out var address, out _) && address!.IsNested ? (address.Segments[0], address.Segments[1]) : null;

    /// <summary>
    /// The agents' worktrees among <paramref name="listed"/>, by the orchestrator whose agent each is - each address read
    /// once, in the order listed - so a reader of many orchestrators takes each one's own by its name: the cost is the
    /// orchestrators and the worktrees, never their product.
    /// </summary>
    /// <typeparam name="T">What is listed.</typeparam>
    /// <param name="listed">What is listed, each a worktree.</param>
    /// <param name="name">The address a listed worktree goes by.</param>
    public static ILookup<string, (string Agent, T Listed)> AgentsByOrchestrator<T>(IEnumerable<T> listed, Func<T, string> name)
    {
        ArgumentNullException.ThrowIfNull(listed);
        ArgumentNullException.ThrowIfNull(name);

        return listed
            .Select(item => (Address: AgentAddress(name(item)), Listed: item))
            .Where(item => item.Address is not null)
            .ToLookup(item => item.Address!.Value.Orchestrator, item => (item.Address!.Value.Agent, item.Listed), StringComparer.Ordinal);
    }

    /// <summary>The worktree's directory under <paramref name="worktreesDirectory"/>.</summary>
    /// <param name="worktreesDirectory">The worktrees root, as a full path.</param>
    public string PathUnder(string worktreesDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreesDirectory);
        return Path.Combine([worktreesDirectory, .. Segments]);
    }

    /// <summary>
    /// The address of the tree at <paramref name="treeRoot"/>, where it is a worktree's directory under
    /// <paramref name="worktreesDirectory"/> - a name, or an orchestrator's and an agent's - and otherwise
    /// <see langword="null"/>. Both paths are compared as given: spelt both with links resolved, or neither.
    /// </summary>
    /// <param name="worktreesDirectory">The worktrees root.</param>
    /// <param name="treeRoot">The tree.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    public static WorktreeAddress? OfTree(string worktreesDirectory, string treeRoot, StringComparison comparison)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreesDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);

        if (!FileSystem.PathContainment.IsStrictlyInside(worktreesDirectory, treeRoot, comparison))
        {
            return null;
        }

        var relative = FileSystem.PathContainment.Forward(Path.GetRelativePath(Path.GetFullPath(worktreesDirectory), Path.GetFullPath(treeRoot)))
            .TrimEnd(Separator);

        return TryParse(relative, out var address, out _) ? address : null;
    }

    /// <summary>
    /// The address a copy's name stands for, as a person types it: <c>orchestrator/agent</c> for
    /// <c>orchestrator--agent</c>, and a plain worktree's name as it is.
    /// </summary>
    /// <param name="copyName">A name copies are kept under.</param>
    public static string OfCopyName(string copyName)
    {
        ArgumentNullException.ThrowIfNull(copyName);
        return copyName.Replace(CopySeparator, Separator.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Whether <paramref name="other"/> names the same worktree.</summary>
    /// <param name="other">Another address.</param>
    public bool Equals(WorktreeAddress? other) => other is not null && string.Equals(Name, other.Name, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Name);

    /// <inheritdoc/>
    public override string ToString() => Name;
}
