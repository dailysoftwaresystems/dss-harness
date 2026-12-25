using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>What the units of a listing run of the programs the changes come to (<see cref="ITestShardStrategy.Reached"/>).</summary>
/// <param name="Units">Each unit that runs such a program, once.</param>
/// <param name="Said">What the runner does not say of a unit that may, or of a program none runs: each chooses nothing.</param>
public sealed record ProgramsReached(IReadOnlyList<UnitReached> Units, IReadOnlyList<AffectedDoubt> Said)
{
    /// <summary>Nothing reached, and nothing to say.</summary>
    public static ProgramsReached None { get; } = new([], []);
}

/// <summary>A unit that runs a program made of a file the changes come to.</summary>
/// <param name="Unit">The unit.</param>
/// <param name="Changes">The changes that come to a file the program is made of, each once.</param>
/// <param name="Path">The best way from a change to that file, then each step from there to the unit: what the file is a source of, the program that makes, and what runs it.</param>
public sealed record UnitReached(TestUnit Unit, IReadOnlyList<AffectedChange> Changes, IReadOnlyList<AffectedStep> Path);

/// <summary>What a unit's command starts that files of the tree make, as the leg's build says it.</summary>
/// <param name="File">The program, or the file of the tree, whole: what tells it from another.</param>
/// <param name="Name">How a line names it: a program by its file's name, a file of the tree by its path from the tree's root.</param>
/// <param name="Target">The target that makes the program; <see langword="null"/> of a file of the tree itself, which a unit's command names.</param>
/// <param name="Sources">The files of the tree it is compiled from, from the tree's root with <c>/</c> between.</param>
public sealed record StartedProgram(string File, string Name, string? Target, IReadOnlyList<string> Sources)
{
    /// <summary>The files its sources include that are compiled by themselves elsewhere too, or that a program begins in, as its compiles say what they read.</summary>
    public IReadOnlyList<string> Included { get; init; } = [];

    /// <summary>The files its compiles read that no target is compiled from and no program begins in, of those a change comes to: headers.</summary>
    public IReadOnlyList<string> Read { get; init; } = [];

    /// <summary>What it reads by a precompiled header, one object for all that read by the same.</summary>
    public IReadOnlyList<StartedReads> Through { get; init; } = [];

    /// <summary>
    /// Whether nothing says what one of its compiles read: a file no target is compiled from, and that nothing says is of another,
    /// may be its.
    /// </summary>
    public bool Untold { get; init; }

    /// <summary>The libraries of the build its link names, in its order, what a shared one links kept on that one.</summary>
    public IReadOnlyList<StartedLibrary> Links { get; init; } = [];

    /// <summary>Those it depends on that no word of its link names (<see cref="Build.CMakeProgram.Unnamed"/>).</summary>
    public IReadOnlyList<StartedLibrary> Unnamed { get; init; } = [];
}

/// <summary>A library of the leg's build that programs link, as the build says it.</summary>
/// <param name="Target">The target that makes it.</param>
/// <param name="Sources">The files of the tree it is compiled from, from the tree's root with <c>/</c> between.</param>
public sealed record StartedLibrary(string Target, IReadOnlyList<string> Sources)
{
    /// <summary>What it is to the programs of the build.</summary>
    public Build.CMakeLibraryKind Kind { get; init; }

    /// <summary>The files its sources include, as a program's are (<see cref="StartedProgram.Included"/>).</summary>
    public IReadOnlyList<string> Included { get; init; } = [];

    /// <summary>The files its compiles read, as a program's are (<see cref="StartedProgram.Read"/>).</summary>
    public IReadOnlyList<string> Read { get; init; } = [];

    /// <summary>What it reads by a precompiled header, as a program does (<see cref="StartedProgram.Through"/>).</summary>
    public IReadOnlyList<StartedReads> Through { get; init; } = [];

    /// <summary>Whether nothing says what one of its compiles read, as of a program (<see cref="StartedProgram.Untold"/>).</summary>
    public bool Untold { get; init; }

    /// <summary>The libraries of the build its own link names, in its order; none of a static one.</summary>
    public IReadOnlyList<StartedLibrary> Links { get; init; } = [];

    /// <summary>Those it depends on that no word of its link names, as a program's are (<see cref="StartedProgram.Unnamed"/>).</summary>
    public IReadOnlyList<StartedLibrary> Unnamed { get; init; } = [];
}

/// <summary>What one compile read that others read by what it made, a precompiled header, of the files a change comes to: held once, by all of them.</summary>
/// <param name="Included">The files that are compiled by themselves elsewhere too, or that a program begins in (<see cref="StartedProgram.Included"/>).</param>
/// <param name="Read">The others (<see cref="StartedProgram.Read"/>).</param>
public sealed record StartedReads(IReadOnlyList<string> Included, IReadOnlyList<string> Read);

/// <summary>What the units of a listing start, as the leg's build and the units' own commands say it.</summary>
/// <param name="Of">What each unit starts, by the unit's name; none of a unit neither says that of.</param>
/// <param name="Made">Every program the build makes, whether a unit starts it or none does.</param>
/// <param name="Untold">Why what a unit starts is not told, by the unit's name, each of those <paramref name="Of"/> does not hold.</param>
/// <param name="Files">How two paths of the tree compare.</param>
public sealed record StartedPrograms(
    IReadOnlyDictionary<string, IReadOnlyList<StartedProgram>> Of,
    IReadOnlyList<StartedProgram> Made,
    IReadOnlyDictionary<string, string> Untold,
    StringComparer Files)
{
    /// <summary>Nothing told of any unit, and nothing asked.</summary>
    public static StartedPrograms None { get; } = new(new Dictionary<string, IReadOnlyList<StartedProgram>>(), [], new Dictionary<string, string>(), StringComparer.Ordinal);

    /// <summary>Every library of the build, whether a program links it or none does.</summary>
    public IReadOnlyList<StartedLibrary> Libraries { get; init; } = [];

    /// <summary>Why it is not told what the build's compiles include, as a clause; <see langword="null"/> where it is, or was not asked.</summary>
    public string? Unread { get; init; }
}
