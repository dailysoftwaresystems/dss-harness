namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How a runner's command line is read: which of its options take what follows them, so that what is left over is what it
/// is told to test. The one reading of it for the runners whose targets a shard's are given in place of, or beside.
/// </summary>
/// <remarks>
/// An option neither set names may take the argument after it, or not, and nothing but the runner can tell: where one is
/// followed by what may be its value, the command cannot be read (<see cref="RunnerWords.Unclear"/>). So a set may lack
/// what a later version adds, and no argument is ever taken for what it is not. <c>true</c> or <c>false</c> after an
/// option that takes no value is one all the same to the parsers of jest's and vitest's command lines, and cannot be read
/// either.
/// </remarks>
internal sealed record RunnerOptions
{
    /// <summary>What ends a runner's options, every argument after it being what it is told to test.</summary>
    public const string Ends = "--";

    /// <summary>Those that take a value: in the same argument, or the one after.</summary>
    public required IReadOnlySet<string> Valued { get; init; }

    /// <summary>Those that take none.</summary>
    public required IReadOnlySet<string> Flags { get; init; }

    /// <summary>Those that take every argument up to the next option.</summary>
    public IReadOnlySet<string> Lists { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>What stands between an option and the value in its own argument.</summary>
    public string Joins { get; init; } = "=";

    /// <summary>Whether an option takes the argument after it even where that looks like an option.</summary>
    public bool TakesOptions { get; init; }

    /// <summary>
    /// Whether its options end at the first argument that is none, as a program's own do before what it runs: that one and
    /// every argument after it is what it is told to test, an option's spelling among them.
    /// </summary>
    public bool EndsAtTarget { get; init; }

    /// <summary>How an option is named, of every way the runner reads it spelled.</summary>
    public Func<string, string> Named { get; init; } = option => option;

    /// <summary>
    /// Where the runner reads a name it is given in place of its command's own targets - a file's path, a test's id - as that
    /// name, and never as an option or a file of its arguments (<see cref="Placed(string)"/>): said by every runner's
    /// options, <see cref="TargetPlace.Unsaid"/> by one that is handed no such name, so none is left to a default.
    /// </summary>
    public required TargetPlace Place { get; init; }

    /// <summary>
    /// <paramref name="target"/> as the runner is given it to read it as that name (<see cref="Place"/>): a relative path that
    /// begins as an option or a file of arguments does, from <c>./</c> where it is read as a path, which names the same file.
    /// The one rule of it, as a shard's command is made and as its line is measured.
    /// </summary>
    /// <param name="target">The name.</param>
    /// <exception cref="InvalidOperationException">The runner says nowhere it reads such a name as itself.</exception>
    public PlacedTarget Placed(string target) => PlacedTarget.At(Place, target);

    /// <summary>
    /// A relative path as a runner that reads it as a path is given it: from <c>./</c> where it begins with <c>-</c>, which an
    /// option does, or <c>@</c>, which a file of arguments does; as it is otherwise.
    /// </summary>
    /// <param name="path">The path, as it is given from where the runner starts.</param>
    public static string FromHere(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Unread(path) ? "./" + path : path;
    }

    /// <summary>Whether a name begins as an option or a file of arguments does.</summary>
    internal static bool Unread(string target) => target.StartsWith('-') || target.StartsWith('@');

    /// <summary>A set of options.</summary>
    /// <param name="options">Their names, with a blank between.</param>
    public static IReadOnlySet<string> Set(string options) => options.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// An option by the one spelling of it a set holds, for a runner that takes it with its words parted by dashes as well
    /// as by capitals; one that says no to another is left as it is.
    /// </summary>
    /// <param name="option">The option, as it is given.</param>
    public static string Camel(string option)
    {
        ArgumentNullException.ThrowIfNull(option);

        if (!option.StartsWith("--", StringComparison.Ordinal) || option.StartsWith("--no-", StringComparison.Ordinal))
        {
            return option;
        }

        var words = option[2..].Split('-');

        return "--" + words[0] + string.Concat(words.Skip(1).Where(word => word.Length > 0).Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
    }

    /// <summary>
    /// How an option is named for a runner that takes one by its beginning, where only one begins so: by its whole name,
    /// where <paramref name="sets"/> hold one such.
    /// </summary>
    /// <param name="sets">Every option, whole.</param>
    public static Func<string, string> Begun(params IReadOnlyList<IReadOnlySet<string>> sets)
    {
        ArgumentNullException.ThrowIfNull(sets);

        IReadOnlyList<string> whole = [.. sets.SelectMany(set => set)];

        return option => option.StartsWith("--", StringComparison.Ordinal)
            && !whole.Contains(option, StringComparer.Ordinal)
            && whole.Where(name => name.StartsWith(option, StringComparison.Ordinal)).Take(2).ToList() is [var only]
                ? only
                : option;
    }

    /// <summary>Reads <paramref name="arguments"/>.</summary>
    /// <param name="arguments">The runner's own arguments.</param>
    public RunnerWords Read(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var options = new List<RunnerWord>();
        var targets = new List<string>();
        string? unclear = null;

        for (var at = 0; at < arguments.Count; at++)
        {
            var argument = arguments[at];

            if (argument == Ends)
            {
                return new RunnerWords(options, [.. targets, .. arguments.Skip(at + 1)], unclear) { Ended = true, Place = Place };
            }

            if (!IsOption(argument))
            {
                if (EndsAtTarget)
                {
                    return new RunnerWords(options, [.. targets, .. arguments.Skip(at)], unclear) { Place = Place };
                }

                targets.Add(argument);
                continue;
            }

            var joined = argument.AsSpan(1).IndexOfAny(Joins) + 1;
            var name = Named(joined > 0 ? argument[..joined] : argument);

            // A letter that takes a value after one dash takes all of its argument after it, what joins a value among it, where
            // what stands before that is no option of its own: -oaddopts=-q is -o given addopts=-q.
            if (joined > 0 && !Valued.Contains(name) && !Flags.Contains(name) && !Lists.Contains(name) && Short(argument) is [{ Values.Count: > 0 }] letter)
            {
                options.AddRange(letter);
                continue;
            }

            if (joined > 0)
            {
                options.Add(new RunnerWord([argument], name, [argument[(joined + 1)..]]));
            }
            else if (Lists.Contains(name))
            {
                var values = arguments.Skip(at + 1).TakeWhile(value => !IsOption(value)).ToList();

                options.Add(new RunnerWord([argument, .. values], name, values));
                at += values.Count;
            }
            else if (Valued.Contains(name))
            {
                if (at + 1 < arguments.Count && (TakesOptions || !IsOption(arguments[at + 1])))
                {
                    options.Add(new RunnerWord([argument, arguments[++at]], name, [arguments[at]]));
                }
                else
                {
                    options.Add(new RunnerWord([argument], name, []));
                }
            }
            else
            {
                // An option the runner spells with several letters after one dash is that option, never letters read apart.
                var together = Flags.Contains(name) ? null : Short(argument);
                var known = together is not null || Flags.Contains(name) || name.StartsWith("--no-", StringComparison.Ordinal);

                options.AddRange(together ?? [new RunnerWord([argument], name, [])]);

                // A letter that takes a value has it in its own argument.
                if (together is not [{ Values.Count: > 0 }]
                    && at + 1 < arguments.Count
                    && !IsOption(arguments[at + 1])
                    && (!known || arguments[at + 1] is "true" or "false"))
                {
                    unclear ??= $"'{argument} {arguments[at + 1]}'";
                }
            }
        }

        return new RunnerWords(options, targets, unclear) { Place = Place };
    }

    private static bool IsOption(string argument) => argument.Length > 1 && argument[0] == '-';

    /// <summary>
    /// What an argument of one dash and several letters gives: an option of one letter and its value, or several that take
    /// none, said as the one argument they are; null where it is neither.
    /// </summary>
    private IReadOnlyList<RunnerWord>? Short(string argument)
    {
        if (argument.Length < 3 || argument[1] == '-')
        {
            return null;
        }

        var name = Named(argument[..2]);

        if (Valued.Contains(name))
        {
            return [new RunnerWord([argument], name, [argument[2..]])];
        }

        var letters = argument.Skip(1).Select(letter => Named($"-{letter}")).ToList();

        return letters.All(Flags.Contains) ? [.. letters.Select((letter, at) => new RunnerWord(at == 0 ? [argument] : [], letter, []))] : null;
    }
}

/// <summary>An option as a command gives it.</summary>
/// <param name="Arguments">The arguments that give it; none where one before it in its own argument holds it.</param>
/// <param name="Name">The option.</param>
/// <param name="Values">What it is given: one value, as many as a list holds, or none.</param>
internal sealed record RunnerWord(IReadOnlyList<string> Arguments, string Name, IReadOnlyList<string> Values);

/// <summary>A runner's command line, read (<see cref="RunnerOptions.Read"/>).</summary>
/// <param name="Options">Its options, in order.</param>
/// <param name="Targets">What it is told to test, in order.</param>
/// <param name="Unclear">The first option no one knows, with what may be its value, quoted; <see langword="null"/> where there is none.</param>
internal sealed record RunnerWords(IReadOnlyList<RunnerWord> Options, IReadOnlyList<string> Targets, string? Unclear)
{
    /// <summary>Whether a lone <c>--</c> ends its options.</summary>
    public bool Ended { get; init; }

    /// <summary>Where its runner reads a name it is given as that name (<see cref="RunnerOptions.Place"/>), as its options say it.</summary>
    public required TargetPlace Place { get; init; }

    /// <summary>Why a command that <see cref="Unclear"/> says something of cannot be read, to end a sentence that names the leg's tests.</summary>
    public string? UnclearProblem
        => Unclear is null ? null : $"its args give {Unclear}, and nothing says whether that is an option and its value or a test beside it: join the two with '=', or give the test first";

    /// <summary>Every value given to an option.</summary>
    /// <param name="names">Every name of it.</param>
    public IReadOnlyList<string> Values(params IReadOnlyList<string> names) => [.. Options.Where(option => names.Contains(option.Name, StringComparer.Ordinal)).SelectMany(option => option.Values)];

    /// <summary>Whether an option is given, with a value or without.</summary>
    /// <param name="names">Every name of it.</param>
    public bool Gives(params IReadOnlyList<string> names) => Options.Any(option => names.Contains(option.Name, StringComparer.Ordinal));

    /// <summary>
    /// Why the first option here that <paramref name="refused"/> names cannot be given to a leg whose tests are split, to
    /// end a sentence that names them; <see langword="null"/> where there is none.
    /// </summary>
    /// <param name="refused">What each does, by its name, to follow it.</param>
    public string? Refused(IReadOnlyDictionary<string, string> refused)
    {
        ArgumentNullException.ThrowIfNull(refused);

        return Options.FirstOrDefault(option => refused.ContainsKey(option.Name)) is { } found
            ? $"its args give '{found.Name}', {refused[found.Name]}"
            : null;
    }

    /// <summary>
    /// The command line with <paramref name="added"/> after its own options and before what it is told to test, which
    /// <paramref name="targets"/> stands in place of where it is given - after a lone <c>--</c> where its runner reads such a
    /// name there (<see cref="Place"/>), so that none is read as an option, or as a file of arguments whose words it would
    /// read in its place. Its own targets stand where its command gives them.
    /// </summary>
    /// <param name="added">What is added: at least one argument, the last of them an option that takes nothing after it.</param>
    /// <param name="targets">
    /// What it is told to test instead, each placed as its runner reads it (<see cref="PlacedTarget"/>, made only by
    /// <see cref="RunnerOptions.Placed(string)"/>), as the line it makes was counted: given as they are, never placed again.
    /// </param>
    /// <param name="without">The options left out: none of one letter, which may share its argument with another.</param>
    public IReadOnlyList<string> With(IReadOnlyList<string> added, IReadOnlyList<PlacedTarget>? targets = null, params IReadOnlyList<string> without)
    {
        ArgumentNullException.ThrowIfNull(added);

        var ended = targets is null ? Ended : Place is TargetPlace.AfterEnds or TargetPlace.PathAfterEnds;

        return
        [
            .. Options.Where(option => !without.Contains(option.Name, StringComparer.Ordinal)).SelectMany(option => option.Arguments),
            .. added,
            .. ended ? [RunnerOptions.Ends] : Array.Empty<string>(),
            .. targets?.Select(target => target.Text) ?? Targets,
        ];
    }
}

/// <summary>
/// A name a runner is told to test in place of its command's own targets - a file's path, a test's id - placed as the
/// runner reads it as that name (<see cref="TargetPlace"/>), and never as an option or a file of arguments whose words it
/// would read in its place. Made only by the one rule of it (<see cref="RunnerOptions.Placed(string)"/>), so a command is
/// never handed a name unplaced (<see cref="RunnerWords.With"/>), and a run's line is counted by the text it is given as
/// (<see cref="GivenText.Runs(string, IReadOnlyList{TestUnit}, Func{TestUnit, PlacedTarget}, int, Func{IReadOnlyList{PlacedTarget}, ShardRun})"/>).
/// </summary>
internal sealed class PlacedTarget
{
    private PlacedTarget(string text) => Text = text;

    /// <summary>The name as the runner is given it.</summary>
    public string Text { get; }

    /// <summary>
    /// <paramref name="target"/> as a runner that reads it at <paramref name="place"/> is given it: a relative path that begins
    /// as an option or a file of arguments does, from <c>./</c> where it is read as a path, which names the same file.
    /// </summary>
    /// <param name="place">Where the runner reads it.</param>
    /// <param name="target">The name.</param>
    /// <exception cref="InvalidOperationException">The runner says nowhere it reads such a name as itself.</exception>
    internal static PlacedTarget At(TargetPlace place, string target)
    {
        ArgumentNullException.ThrowIfNull(target);

        return new(place switch
        {
            TargetPlace.Path or TargetPlace.PathAfterEnds => RunnerOptions.FromHere(target),
            TargetPlace.AfterEnds => target,
            _ => RunnerOptions.Unread(target)
                ? throw new InvalidOperationException($"'{target}' would be read as an option or a file of arguments, and the runner given it says nowhere it is read as itself.")
                : target,
        });
    }

    /// <inheritdoc />
    public override string ToString() => Text;
}

/// <summary>
/// Where a runner reads a name it is given in place of its command's own targets as that name, and never as an option or
/// a file of arguments whose words it reads in its place (<see cref="RunnerOptions.Place"/>). A runner that reads such a
/// name nowhere as itself is given it inside an option's value, or in a file, and never by this.
/// </summary>
internal enum TargetPlace
{
    /// <summary>Said nowhere: a name that begins with <c>-</c> or <c>@</c> is given to none, the harness's own fault.</summary>
    Unsaid,

    /// <summary>Among its options, as the path of a file below where it starts (<see cref="RunnerOptions.FromHere"/>).</summary>
    Path,

    /// <summary>After a lone <c>--</c>, as it is: the runner's parser takes nothing after it for an option, and reads no file of arguments.</summary>
    AfterEnds,

    /// <summary>
    /// After a lone <c>--</c>, as the path of a file below where it starts: the runner's parser takes no option after it, but
    /// reads a file of arguments there all the same, and its plugins may look for an option among every word.
    /// </summary>
    PathAfterEnds,
}
