namespace DssHarness.Core.Build;

/// <summary>What a changed file was before the change, as the ask of what the change affects carries it to where a leg's build is made.</summary>
/// <param name="Path">The file, from the tree's root with <c>/</c> between.</param>
/// <param name="Stood">Whether it stood there.</param>
/// <param name="Content">What it held; null where it did not stand, where it was no text, and where that is not known (<paramref name="Why"/>).</param>
/// <param name="Why">Why what it was is not known, as a clause; null where it is.</param>
public sealed record FileBefore(string Path, bool Stood, byte[]? Content, string? Why = null)
{
    /// <summary>
    /// Whether a file of this name may say how CMake makes a build: one that says what there is to build
    /// (<see cref="IBuildAdapter.DefinitionKinds"/>), or a template <c>configure_file</c> fills in.
    /// </summary>
    /// <param name="path">The file, from the tree's root.</param>
    public static bool MaySay(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.EndsWith(".in", StringComparison.OrdinalIgnoreCase) || BuildAdapters.For("cmake").DefinitionKinds!.Names(path);
    }

    /// <summary>What <paramref name="bytes"/>, a file's whole content, is carried as: a file that is no text says that it stood alone, for what CMake configures by is text.</summary>
    /// <param name="path">The file.</param>
    /// <param name="bytes">What it held.</param>
    public static FileBefore Of(string path, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        return bytes.AsSpan().Contains((byte)0) ? new(path, true, null, "it is no text, so what it held is not carried") : new(path, true, bytes);
    }

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Path) ? "it says what a file was before the change, and not which"
            : Content is null == (Stood && Why is null) || (Content is not null && !Stood) ? $"it says not what '{Path}' was before the change"
            : null;
}

/// <summary>A file of a build that comes to be otherwise by a change of how the build is made.</summary>
/// <param name="From">What it comes to be so by, whole; null where its own making changed.</param>
/// <param name="Said">How it stands to that, or what of its making changed.</param>
public sealed record BuildChanged(string? From, string Said);

/// <summary>
/// What a change of how a CMake build is made changes of what it makes, as the build itself says it before and after the change (<see cref="IBuildService.ChangedAsync"/>): never
/// read of CMake's language.
/// </summary>
/// <param name="Why">Why it is not told, as a clause, so that nothing is known not to be changed; null where it is.</param>
public sealed record BuildChanges(string? Why)
{
    /// <summary>The build directory of the side before, configured and not built, whole; empty where it is not told, and where none of the changes may say how the build is made.</summary>
    public string Before { get; init; } = string.Empty;

    /// <summary>Each file the build makes, or its configure writes, that is otherwise, whole.</summary>
    public IReadOnlyDictionary<string, BuildChanged> Made { get; init; } = new Dictionary<string, BuildChanged>();

    /// <summary>By each of <see cref="Made"/>, every file it is otherwise by, whole: one of those, or a changed file of the tree; empty for its own making.</summary>
    public IReadOnlyDictionary<string, List<string>> From { get; init; } = new Dictionary<string, List<string>>();

    /// <summary>Each changed file, from the tree's root, that a step of the project's own takes in - a schema, a grammar - and that says nothing of how the build is made.</summary>
    public IReadOnlyList<string> Taken { get; init; } = [];

    /// <summary>Each program of the build, whole, that runs what changed and that a step of the project's own takes in, as one that generates code: what that makes is among <see cref="Made"/>.</summary>
    public IReadOnlyList<string> Programs { get; init; } = [];

    /// <summary>Each such file, or such a program, with a step the build runs whose use of it is not told: it names no file it makes, or its command names a directory that holds the file, and nothing says what it reads there.</summary>
    public IReadOnlyList<(string File, string Step, string? Directory)> Hidden { get; init; } = [];

    /// <summary>Those of <see cref="Made"/> that no step of the build takes in - a program, a library that is loaded as a program runs, what a command of the project's own makes or its configure writes: who runs or reads one, the build does not say.</summary>
    public IReadOnlyList<string> Unread { get; init; } = [];

    /// <summary>Each changed file the build is asked of, from the tree's root: one a configure of it read, or that may say how CMake makes one (<see cref="FileBefore.MaySay"/>).</summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>Those of <see cref="Files"/> that neither side's configure read and no step takes in: who reads one, the build does not say.</summary>
    public IReadOnlyList<string> Unasked { get; init; } = [];

    /// <summary>What of the build is not read that may take in a changed source, as a clause; null where nothing is. It leaves no test to run.</summary>
    public string? NotRead { get; init; }

    /// <summary>What reads as one text of both sides: a text of the side before, or of this one, with each side's own places taken out of it.</summary>
    public Func<string, string> Said { get; init; } = text => text;

    /// <summary>Not told, for <paramref name="why"/>.</summary>
    /// <param name="why">Why, as a clause.</param>
    public static BuildChanges Untold(string why) => new(why);
}
