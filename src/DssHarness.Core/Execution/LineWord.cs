namespace DssHarness.Core.Execution;

/// <summary>
/// A word a step's program is handed - of a runner's step's line, its host's, its runner's or its own env, a test
/// invocation's command or env or its host's, or the one build value the tool reads as a file (a CMake toolchain's
/// <c>CMAKE_TOOLCHAIN_FILE</c>) - as it is filled in, and as written before it was (<see cref="WrittenAs"/>),
/// with what the tool knows of the places in it: where in it each path a directory's name begins
/// (<see cref="LegPathNames.ExpandWord"/>), and whether it is <see cref="Configured"/> - a word as its action file or the
/// configuration writes it, which its program may read as a path from where it starts - or a value the tool hands as it
/// is given: an input's words, what the leg's build is given, a filter, an exclusion, a label, a core count. What a run
/// given a commit hands a program for it is read by that (<see cref="Repository.CommittedHarness.Handed"/> for a step's,
/// <see cref="Repository.CommittedHarness.HandedToTheBuild"/> for a build's), never guessed from its text.
/// </summary>
public sealed class LineWord
{
    private LineWord(string text, string writtenAs, IReadOnlyList<int> paths, bool configured)
    {
        Text = text;
        WrittenAs = writtenAs;
        Paths = paths;
        Configured = configured;
    }

    /// <summary>The word, filled in.</summary>
    public string Text { get; }

    /// <summary>
    /// The word as its line, its configuration or its giver writes it, before any name in it is filled in: what a refusal
    /// of it quotes (<see cref="Repository.CommittedHarness.Started"/>), which holds no value a name fills into it - a
    /// secret among them.
    /// </summary>
    public string WrittenAs { get; }

    /// <summary>
    /// Where in <see cref="Text"/> each path a directory's name begins, in order - each runs from there to the word's end;
    /// none for a word that holds none. Recorded against this text alone, by the one filler of a configured word.
    /// </summary>
    public IReadOnlyList<int> Paths { get; }

    /// <summary>
    /// Whether the word is one of the line as configured, which its program may read as a path from where it starts; false
    /// for a value handed as it is given, which names a place only where a directory's name begins one in it.
    /// </summary>
    public bool Configured { get; }

    /// <summary>
    /// A configured word filled in by no name - a test invocation's, a runner's, its step's or a host's <c>env</c> value, a
    /// CMake toolchain's <c>CMAKE_TOOLCHAIN_FILE</c> - which holds no directory's path.
    /// </summary>
    /// <param name="text">The word, as configured.</param>
    public static LineWord Written(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return new(text, text, [], configured: true);
    }

    /// <summary>A value handed as it is given, which no rule reads as a path: an input's word, what the leg's build is given.</summary>
    /// <param name="text">The value.</param>
    public static LineWord Given(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return new(text, text, [], configured: false);
    }

    /// <summary>
    /// This word as a value handed as it is given - a filter, an exclusion, a label or a core count filled in by the one
    /// filler - each path a directory's name begins in it kept, the whole never read as a path.
    /// </summary>
    public LineWord AsGiven() => new(Text, WrittenAs, Paths, configured: false);

    /// <summary>A configured word as the one filler fills it (<see cref="LegPathNames.ExpandWord"/>), with where each path in it begins.</summary>
    /// <param name="text">The word, filled in.</param>
    /// <param name="writtenAs">The word as configured, before it was filled in.</param>
    /// <param name="paths">Where in <paramref name="text"/> each path a directory's name begins, in order.</param>
    internal static LineWord Filled(string text, string writtenAs, IReadOnlyList<int> paths) => new(text, writtenAs, paths, configured: true);
}
