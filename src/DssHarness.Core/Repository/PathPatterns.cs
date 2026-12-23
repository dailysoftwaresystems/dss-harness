namespace DssHarness.Core.Repository;

/// <summary>
/// How a configured list of paths names what it covers, and the one place that decides whether a
/// path is covered.
/// </summary>
/// <remarks>
/// One matcher for every list of this shape: <c>sync.neverTransfer</c>, <c>sync.exclude</c>,
/// <c>lineEndings.exclude</c> and the roots an anchor cites. The question is asked on both sides of
/// a sync as well — here to build the plan, and on the host where the walk is told what not to list
/// — and two implementations of it are how a file ends up transferred by one side and protected by
/// the other, or covered by one setting and not by another that is written the same way. A list of
/// patterns rather than paths - a test invocation's <c>keepOnFailure</c> - is <see cref="GlobPattern"/>'s,
/// whose grammar can say a name at any depth and a run beneath a directory in one entry.
/// <para>
/// An entry is rooted unless it says otherwise. <c>build</c> is the <c>build</c> beside the
/// repository and nothing else, which is what it has always meant and what a configuration written
/// before this still means. The alternative — a bare name covering that name at any depth, as
/// <c>.gitignore</c> reads it — would quietly stop transferring every nested directory of that name
/// to every host, and a build that needs <c>src/docs</c> would start failing on a host for a reason
/// nothing in the file changed to cause.
/// </para>
/// <para>
/// A name at any depth is spelled <c>**/name</c>, which says so. That is what a cache directory
/// needs: <c>__pycache__</c>, <c>node_modules</c> and <c>.venv</c> appear wherever their language
/// put them, and a list that can only name them one path at a time is a list nobody can keep
/// correct.
/// </para>
/// </remarks>
public static class PathPatterns
{
    /// <summary>What a misspelt path or pattern holds, as its refusal says it.</summary>
    internal const string Misspelt = "holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does";

    /// <summary>What an entry starts with to mean "this name, at any depth".</summary>
    public const string AnyDepth = "**/";

    /// <summary>
    /// Puts a path in the one form both sides of a sync agree on: forward separators, no leading or
    /// trailing separator, no <c>./</c> prefix. A Windows source and a Linux copy otherwise share no
    /// spelling and every comparison misses.
    /// </summary>
    /// <param name="path">The path or pattern as written.</param>
    public static string Normalize(string? path) => Trimmed(Slashed(path ?? string.Empty));

    /// <summary>
    /// <paramref name="written"/> - an entry, a pattern or a path of the harness's own configuration: <c>config.json</c>, a
    /// workflow's definition and the files it names, a runner's action file, a configured command's words - with each
    /// backslash written <c>/</c>: either slash parts its names on every system, for one configuration serves every system
    /// it runs on, and a Windows path written in it is read so on Linux and macOS too. The one owner of that reading
    /// (<see cref="Normalize"/> reads through it); a path of this system is <see cref="NormalizePath"/>'s. Its exceptions
    /// are <c>test.inputs</c>: a list of the tree's own paths, fingerprinted, listed and watched as this machine's file system
    /// names them, so read as this machine spells a path (<see cref="FileSystem.PathContainment.Forward"/>,
    /// <see cref="Testing.TestService.PatternsDirectory"/>) - on Linux and macOS a <c>\</c> in one a character of a name, as
    /// the files it matches are named; and a project's <c>path</c> and each <c>workingDirectory</c>, joined to the tree as
    /// this machine spells a path wherever they are read, as a step's is filled with this machine's places.
    /// </summary>
    /// <param name="written">The text, as the configuration writes it.</param>
    internal static string Slashed(string written)
    {
        ArgumentNullException.ThrowIfNull(written);

        return written.Replace('\\', '/');
    }

    /// <summary>
    /// A path of this system put in the form <see cref="Normalize"/> puts one in, its names separated as this system's file
    /// system separates them (<see cref="FileSystem.PathContainment.Forward"/>): on Windows as <see cref="Normalize"/> puts
    /// it, and on Linux and macOS with each <c>\</c> kept as the character of a name it is there - <c>a\b</c> one name,
    /// never <c>a</c> and <c>b</c>. How a path a pattern is matched against is read (<see cref="GlobPattern.Reads"/>), where
    /// <see cref="Normalize"/> reads a pattern or a configured entry, which may be written either way on every system.
    /// </summary>
    /// <param name="path">A path of this system, as it spells it.</param>
    internal static string NormalizePath(string? path) => Trimmed(FileSystem.PathContainment.Forward(path ?? string.Empty));

    /// <summary><paramref name="forward"/>, separated by <c>/</c>, with no leading or trailing separator and no <c>./</c> prefix.</summary>
    private static string Trimmed(string forward)
    {
        var normalized = forward.Trim('/');

        return normalized.StartsWith("./", StringComparison.Ordinal) ? normalized[2..] : normalized;
    }

    /// <summary>
    /// Whether <paramref name="relativePath"/> is covered by any of <paramref name="patterns"/>,
    /// which includes everything beneath a covered directory.
    /// </summary>
    /// <param name="patterns">The entries, as written.</param>
    /// <param name="relativePath">A path relative to the tree root, spelled either way.</param>
    /// <param name="comparison">How a path and an entry are compared, where the tree's own file system tells names apart in another way.</param>
    public static bool Matches(IReadOnlyList<string> patterns, string relativePath, StringComparison comparison = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(patterns);

        var candidate = Normalize(relativePath);

        if (candidate.Length == 0)
        {
            return false;
        }

        foreach (var written in patterns)
        {
            var pattern = Normalize(written);

            if (pattern.Length == 0)
            {
                continue;
            }

            if (pattern.StartsWith(AnyDepth, StringComparison.Ordinal))
            {
                if (CoversAnyDepth(pattern[AnyDepth.Length..], candidate, comparison))
                {
                    return true;
                }

                continue;
            }

            if (string.Equals(candidate, pattern, comparison)
                || candidate.StartsWith(pattern + "/", comparison))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Why <paramref name="pattern"/> cannot be used, or <see langword="null"/> when it can.
    /// </summary>
    /// <param name="pattern">The entry, as written.</param>
    /// <remarks>
    /// Only the leading form is supported, and anything else holding <c>*</c> is refused rather
    /// than matched literally, and so is a choice (<c>{a,b}</c>, <see cref="HoldsAChoice"/>), which a
    /// <see cref="GlobPattern"/> reads and these lists do not. A pattern that looks like a glob and is compared as text matches
    /// nothing, so a reader who writes <c>src/**/cache</c> gets a message naming the line instead of
    /// a list that silently protects nothing.
    /// </remarks>
    public static string? Problem(string? pattern)
    {
        var normalized = Normalize(pattern);

        if (normalized.Length == 0)
        {
            return "is empty";
        }

        var rest = normalized.StartsWith(AnyDepth, StringComparison.Ordinal)
            ? normalized[AnyDepth.Length..]
            : normalized;

        if (rest.Length == 0)
        {
            return $"is '{AnyDepth}' with no name after it; write the name it should match at any depth";
        }

        // The whole pattern, not what follows '**/': './' just after it is inside the pattern.
        if (MisspellingOf(normalized) is { } misspelled)
        {
            return misspelled;
        }

        return rest.Contains('*', StringComparison.Ordinal)
            ? $"holds '*', which is only understood as a leading '{AnyDepth}' meaning that name at any depth"
            : HoldsAChoice(rest)
                ? "holds a choice '{a,b}', which a list of paths does not read: write one entry each"
                : null;
    }

    /// <summary>
    /// Whether <paramref name="entry"/> holds a choice: a pair of braces with a comma between its alternatives. A brace
    /// alone, and a pair that holds no comma of its own (<c>{{cookiecutter.slug}}</c>), are characters of a name.
    /// </summary>
    private static bool HoldsAChoice(string entry)
    {
        // Whether each pair of braces open here holds a comma so far, the innermost last.
        var open = new Stack<bool>();

        foreach (var character in entry)
        {
            switch (character)
            {
                case '{':
                    open.Push(false);
                    break;

                case ',' when open.TryPop(out _):
                    open.Push(true);
                    break;

                case '}' when open.TryPop(out var chooses) && chooses:
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Why <paramref name="path"/> is spelled so that no path it names compares equal to it, or
    /// <see langword="null"/> where it is not: a <c>.</c> segment or a doubled separator inside it,
    /// which the file system reads past and a comparison of paths as written never does.
    /// </summary>
    /// <param name="path">The path, as written.</param>
    /// <remarks>
    /// A leading <c>./</c> and a trailing separator are not counted: every reading of a path here
    /// drops them first. Refused rather than read past: the same spelling is read elsewhere as written
    /// - init writes the worktrees root into <c>.gitignore</c> as given - so tidying it here would only
    /// make the two disagree. The one spelling rule of both matchers, this one and
    /// <see cref="GlobPattern"/>'s. A <c>..</c> segment is no misspelling here: a path that climbs out
    /// is refused by the rule that owns that (<see cref="Platform.PlatformPaths.ClimbsOut"/>), which
    /// each reader asks for itself.
    /// </remarks>
    public static string? Misspelling(string? path) => MisspellingOf(Normalize(path));

    /// <summary><see cref="Misspelling"/> of a path of this system, its names separated as <see cref="NormalizePath"/> separates them.</summary>
    /// <param name="path">A path of this system, as it spells it.</param>
    internal static string? PathMisspelling(string? path) => MisspellingOf(NormalizePath(path));

    /// <summary><see cref="Misspelling"/> of a path already normalised.</summary>
    private static string? MisspellingOf(string normalized)
    {
        var segments = normalized.Split('/');

        return segments.Length > 1 && segments.Any(segment => segment is "" or ".")
            ? $"{Misspelt}; write '{string.Join('/', segments.Where(segment => segment is not ("" or ".")))}'"
            : null;
    }

    /// <summary>
    /// Whether <paramref name="candidate"/> is <paramref name="name"/> at any depth, or anything
    /// beneath one.
    /// </summary>
    /// <param name="name">The name the pattern gave, which may itself hold separators.</param>
    /// <param name="candidate">The normalised path being tested.</param>
    /// <param name="comparison">How a path and the name are compared.</param>
    private static bool CoversAnyDepth(string name, string candidate, StringComparison comparison)
    {
        if (string.Equals(candidate, name, comparison)
            || candidate.StartsWith(name + "/", comparison))
        {
            return true;
        }

        // Matched on whole segments. Without that, '**/cache' would cover 'src/mycache', which is a
        // different directory with a similar name, and the reader would never see it go.
        var needle = "/" + name;
        var at = candidate.IndexOf(needle, comparison);

        while (at >= 0)
        {
            var after = at + needle.Length;

            if (after == candidate.Length || candidate[after] == '/')
            {
                return true;
            }

            at = candidate.IndexOf(needle, at + 1, comparison);
        }

        return false;
    }
}
