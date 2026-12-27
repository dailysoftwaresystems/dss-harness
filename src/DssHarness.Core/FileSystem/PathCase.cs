using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// How names compare wherever the tool asks whether two paths are one place, or one inside another: the one owner of
/// the rule. Where a check that lets something through asks it of a place (<see cref="Permitting"/>),
/// the file system there answers for itself, per volume and per directory - macOS's default volume finds a name in any
/// case where a case-sensitive one does not, and a directory on Windows, or on Linux folded, can be made case-sensitive,
/// or not, apart from those above it, so each name is answered for by the directory that looks it up, and the names
/// beneath a place by the place - and where it cannot answer, the check compares exactly, so no spelling of another place
/// passes; where the tool asks how names compare where a place is (<see cref="In"/>, <see cref="Nearest"/>,
/// <see cref="InListed"/>) and the file system cannot say, the system's rule answers (<see cref="Compared"/>), so on a
/// system that finds names in any case two spellings are taken for one place - never two kept apart that land as one;
/// a check that refuses compares by a key no file system's matching is finer than, wherever it is (<see cref="Refusing"/>), so no
/// spelling of the place escapes. Where no file system is asked - a name or a key the tool makes of a place, its pins, its
/// mirrors and their locks - the system's rule (<see cref="Compared"/>).
/// </summary>
public static class PathCase
{
    /// <summary>
    /// How names compare where no file system is asked of a place - a path told below an anchor, the pins, the mirrors and
    /// their locks, the agents' repositories inside the main checkout, the places a launch's isolation names: in any letter
    /// case where the system takes one for another, as Windows and macOS do, and on any system whose rule the tool does not
    /// know, where taking two spellings for one place errs safe; letter by letter on Linux alone. The machine's comparison of
    /// paths (<see cref="Platform.IHostPlatform.PathComparison"/>) answers it; a check that permits asks the file system
    /// instead (<see cref="Permitting"/>), for on a case-sensitive volume of macOS two spellings are two places.
    /// </summary>
    internal static readonly StringComparison Compared = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// The same rule as a comparer (<see cref="Compared"/>): what a set or a dictionary of places is keyed by, so one place
    /// spelt in two cases is one key where the system takes one for the other.
    /// </summary>
    internal static readonly StringComparer Comparer = StringComparer.FromComparison(Compared);

    /// <summary>
    /// What a check that refuses compares a path by - whether a launch's work writes it, whether a git's own option reaches a
    /// pinned git directory, whether it is in a hidden place: its key (<see cref="UnicodeFolding.Key"/>), alike for two
    /// spellings any file system takes for one place, wherever the check is - in either Unicode normalization, as macOS
    /// finds a name; in any case by Unicode's full folding, as a folded directory on Linux (<c>chattr +F</c>) finds one, where
    /// an ignore-case comparison of the runtime's tells <c>ß</c> from <c>ss</c>; by each unit upper-cased, as Windows finds
    /// one - for a directory may find names so where its system does not, as one on Windows may be made to find them
    /// exactly, apart from those above it. So no spelling of the place escapes the check: two places whose keys are alike
    /// are both refused, never let through. Two keys are compared exactly (<see cref="RefusingAtOrBelow"/>), and only keys
    /// are: a key is a type of its own (<see cref="RefusingKey"/>), so an unkeyed path cannot be passed for one.
    /// </summary>
    /// <param name="path">A path, whole, or a name.</param>
    internal static RefusingKey Refusing(string path) => RefusingKey.Of(path);

    /// <summary>
    /// Whether the path keyed <paramref name="path"/> is the place keyed <paramref name="place"/> or below it, as a check that
    /// refuses compares (<see cref="Refusing"/>): the keys alike, or the path's beginning with the place's and a separator.
    /// </summary>
    /// <param name="place">A place, whole, keyed.</param>
    /// <param name="path">A path, whole, keyed.</param>
    internal static bool RefusingAtOrBelow(RefusingKey place, RefusingKey path)
        => place == path || PathContainment.IsBelow(place.Text, path.Text, StringComparison.Ordinal);

    /// <summary>
    /// What of <paramref name="path"/> lies beneath <paramref name="place"/>, as the path spells it, where a check that
    /// refuses finds the path there (<see cref="Refusing"/>): the key of the path below the key of the place; null where it
    /// is not, and for the place itself. The key keeps each separator where it stands and makes none - a separator a
    /// mapping for compatibility would make is keyed as its fullwidth form (<see cref="UnicodeFolding.Key"/>) - so the
    /// names of the path past as many separators as the place's key spends are the ones beneath it.
    /// </summary>
    /// <param name="place">A place, whole.</param>
    /// <param name="path">A path, whole.</param>
    internal static string? RefusingBeneath(string place, string path)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(path);

        var keyed = Refusing(place).Text;

        if (!PathContainment.IsBelow(keyed, Refusing(path).Text, StringComparison.Ordinal))
        {
            return null;
        }

        // The separators the place's key holds, and the one after it where it ends in a name.
        var spent = keyed.Count(PathContainment.IsSeparator) + (PathContainment.IsSeparator(keyed[^1]) ? 0 : 1);
        var at = 0;

        for (; spent > 0; at++)
        {
            spent -= PathContainment.IsSeparator(path[at]) ? 1 : 0;
        }

        return path[at..];
    }

    /// <summary>
    /// How a list of places to guard - hidden from every isolated child and refused to every file tool - holds each once on
    /// <paramref name="platform"/>: two spellings are one place in any letter case on Windows, whose isolation keeps a place
    /// from a child by its name in any case; letter by letter on every other system, for a case-sensitive volume of macOS,
    /// or a Linux directory, holds both spellings as two places, and taking them for one would leave one unguarded. Unlike
    /// <see cref="Compared"/>, which errs to taking two spellings for one place, a list of places to guard errs to keeping
    /// both. The one rule of it, for every list of places a launch or an execution hides.
    /// </summary>
    /// <param name="platform">The system the places are read on.</param>
    public static StringComparer Guarded(Platform.PlatformId platform)
        => platform == Platform.PlatformId.Windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// How a check that lets something through - a write inside a writable root, a name beneath it a pattern matches -
    /// compares a path with <paramref name="place"/>: in any case only where every directory that looks up a name of it
    /// finds a name in another case - each name of the place by the directory that holds it, the place's own by the one
    /// above it and never by the place itself (<see cref="Asked"/>), once each however deep the place is - and the place
    /// finds the names beneath it so too: asked itself, alone, where it is there; where it is not yet, as the nearest
    /// directory of it that exists answers for itself (<see cref="Answered"/>), for one made in it takes after it - its names
    /// from its root as the system reads every root (<see cref="PlatformPaths.Root"/>). Exactly where one does not, or a
    /// directory asked cannot be asked - it is not there yet, holds no name to ask by, or cannot be listed - or the place is
    /// from a root its text cannot place, so the check errs to refusal. A name with no letter whose case can change compares alike either way, and
    /// asks nothing.
    /// </summary>
    /// <param name="fileSystem">The file system to ask.</param>
    /// <param name="place">A path, whole, that need not exist yet.</param>
    public static StringComparison Permitting(IFileSystem fileSystem, string place) => new Asking(fileSystem).Permitting(place);

    /// <summary><see cref="PathCase.Permitting"/>, each directory asked through <paramref name="asking"/>, once a decision.</summary>
    /// <param name="asking">What the decision asked already.</param>
    /// <param name="place">A path, whole, that need not exist yet.</param>
    private static StringComparison PermittedBy(Asking asking, string place)
    {
        ArgumentNullException.ThrowIfNull(place);

        var fileSystem = asking.FileSystem;

        var whole = Path.GetFullPath(place);

        // Its names from its root as the system reads every root (PlatformPaths.Root): one its text cannot place has no
        // directory to ask, so it compares exactly.
        if (PlatformPaths.Root(whole) is not { } directory)
        {
            return StringComparison.Ordinal;
        }

        foreach (var name in whole[directory.Length..].Split(PathContainment.Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (OtherCase(name) is not null && asking.Of(directory) is not true)
            {
                return StringComparison.Ordinal;
            }

            directory = Path.Combine(directory, name);
        }

        // The names beneath a place that is there are its own to find: as it finds them, asked alone - exactly where it cannot
        // be asked, never by the directories above it. One not there yet takes after the nearest directory of it that is.
        if (fileSystem.IsDirectoryOrUnlooked(whole))
        {
            return asking.Of(whole) is true ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        }

        // Asked of the nearest directory that is, exactly where it cannot say: a check that permits never takes the
        // system's rule (Compared) for an answer, as a comparison of where a place is does (Nearest).
        var nearest = NearestDirectory(fileSystem, whole);
        return (asking.Of(nearest) ?? AskedAbove(fileSystem, nearest)) is true ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }

    /// <summary>
    /// What one decision asks of the directories above and at its places (<see cref="PathCase.Permitting"/>): each directory once,
    /// however many of the places stand beneath it, for an answer takes a look at every name the directory holds, and a
    /// system's temporary directory, or a user's own, holds tens of thousands. Of one decision alone, made and let go of
    /// with it: a directory can be made to tell names apart by their case, so what one decision was answered is never the
    /// next's.
    /// </summary>
    /// <param name="fileSystem">The file system to ask.</param>
    internal sealed class Asking(IFileSystem fileSystem)
    {
        /// <summary>What each directory asked answered, by its path as it was asked, letter by letter.</summary>
        private readonly Dictionary<string, bool?> _answers = new(StringComparer.Ordinal);

        /// <summary>The file system asked.</summary>
        internal IFileSystem FileSystem { get; } = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));

        /// <summary>How a check that lets something through compares a path with <paramref name="place"/> (<see cref="PathCase.Permitting"/>).</summary>
        /// <param name="place">A path, whole, that need not exist yet.</param>
        public StringComparison Permitting(string place) => PermittedBy(this, place);

        /// <summary>What <paramref name="directory"/> answers (<see cref="Asked"/>): asked the first time, and its answer after.</summary>
        internal bool? Of(string directory)
        {
            if (!_answers.TryGetValue(directory, out var answer))
            {
                _answers[directory] = answer = Asked(FileSystem, directory);
            }

            return answer;
        }
    }

    /// <summary>
    /// How paths compare where <paramref name="directory"/> is: ignoring case where the file system
    /// finds that directory by its name in another case - Windows', and macOS's by default - and
    /// exactly where it does not; where it cannot say, as the system finds names (<see cref="Compared"/>, <see cref="Reading"/>).
    /// </summary>
    /// <remarks>
    /// Asked of the file system rather than decided by the operating system: macOS's default volume
    /// finds a file by its name in any case where one of its case-sensitive volumes does not, and a
    /// directory on Windows - or on Linux, folded - can be made case-sensitive, or not, apart from the
    /// folders above it. So the directory itself is asked, by a name it holds, in another case, that
    /// it does not hold so spelled as well; only where it holds no such name is its own path asked of
    /// the folder above it. A directory that holds no such name, on a path with no letter whose case can change, cannot say,
    /// and compares as the system finds names.
    /// </remarks>
    /// <param name="fileSystem">The file system to ask.</param>
    /// <param name="directory">A directory that exists, whose file system is asked.</param>
    public static StringComparer In(IFileSystem fileSystem, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(directory);

        return Reading(Answered(fileSystem, directory));
    }

    /// <summary>
    /// How paths compare where a directory's file system answered <paramref name="answered"/>: ignoring case where it finds
    /// a name in another case, exactly where it does not, and where it cannot say (none) as the system finds names
    /// (<see cref="Compared"/>) - ignoring case on Windows and macOS, so a place spelt two ways is taken for one where its
    /// system would take it so, never silently told apart. The one reading of an answer, for <see cref="In"/>,
    /// <see cref="Nearest"/> and <see cref="InListed"/> alike.
    /// </summary>
    private static StringComparer Reading(bool? answered)
        => answered switch
        {
            true => StringComparer.OrdinalIgnoreCase,
            false => StringComparer.Ordinal,
            null => Comparer,
        };

    /// <summary>
    /// How paths compare where <paramref name="path"/> is, or will be: as <see cref="In"/> asks the nearest directory of it
    /// that exists - itself where it does - for a directory that is to be made is made on the file system of the one it is
    /// made in. Asked once, of one directory, however deep the path is.
    /// </summary>
    /// <param name="fileSystem">The file system to ask.</param>
    /// <param name="path">A path, whole, that need not exist yet.</param>
    public static StringComparer Nearest(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(path);

        return In(fileSystem, NearestDirectory(fileSystem, path));
    }

    /// <summary><paramref name="path"/>, made whole, or the nearest directory above it that exists - its root where none does.</summary>
    internal static string NearestDirectory(IFileSystem fileSystem, string path)
    {
        var at = Path.GetFullPath(path);

        while (!fileSystem.DirectoryExists(at) && Path.GetDirectoryName(at) is { } above)
        {
            at = above;
        }

        return at;
    }

    /// <summary>
    /// How paths compare in <paramref name="directory"/>, as <see cref="In"/> asks it, by <paramref name="names"/>, the names
    /// of what it was found holding as it was listed - its directories first, then its files - never listing it again: for
    /// whoever has just listed it whole, so a directory tens of thousands wide is listed once, not once more for this.
    /// </summary>
    /// <param name="fileSystem">The file system to ask.</param>
    /// <param name="directory">A directory that exists, whole, whose file system is asked.</param>
    /// <param name="names">The names it holds, as it was listed.</param>
    public static StringComparer InListed(IFileSystem fileSystem, string directory, IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(names);

        return Reading(AskedBy(fileSystem, directory, names, listAgain: null) ?? AskedAbove(fileSystem, directory));
    }

    /// <summary>
    /// Whether the file system finds names in another case where <paramref name="directory"/> is: asked of the directory by
    /// a name it holds (<see cref="Asked"/>), else of the folder above it by its own path in another case; null where
    /// neither can answer - it holds no name to ask by, and its path has no letter whose case can change.
    /// </summary>
    private static bool? Answered(IFileSystem fileSystem, string directory)
        => Asked(fileSystem, directory) ?? AskedAbove(fileSystem, directory);

    /// <summary>Whether the folder above <paramref name="directory"/> finds it by its own path in another case; null where that path has no letter whose case can change.</summary>
    private static bool? AskedAbove(IFileSystem fileSystem, string directory)
        => OtherCase(directory) is { } otherCase ? fileSystem.DirectoryExists(otherCase) : null;

    /// <summary>How the start of one path compares with another's where two whole ones compare as <paramref name="paths"/> does.</summary>
    /// <param name="paths">How paths compare (<see cref="In"/>).</param>
    public static StringComparison ComparisonOf(StringComparer paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        return paths.Equals("a", "A") ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }

    /// <summary>
    /// Whether <paramref name="directory"/> finds a name it holds in another case, asked by one it holds whose other case
    /// it does not hold as well - a directory holding both spellings tells them apart; null where it holds no name to ask
    /// by, or cannot be listed.
    /// </summary>
    private static bool? Asked(IFileSystem fileSystem, string directory)
    {
        try
        {
            if (!fileSystem.IsDirectoryOrUnlooked(directory))
            {
                return null;
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }

        return AskedBy(fileSystem, directory, NamesIn(fileSystem, directory), () => NamesIn(fileSystem, directory));
    }

    /// <summary>The names <paramref name="directory"/> holds, its directories first, each read as it is asked for.</summary>
    private static IEnumerable<string> NamesIn(IFileSystem fileSystem, string directory)
    {
        foreach (var path in fileSystem.EnumerateDirectories(directory))
        {
            yield return Path.GetFileName(path);
        }

        foreach (var path in fileSystem.EnumerateFiles(directory, recursive: false))
        {
            yield return Path.GetFileName(path);
        }
    }

    /// <summary>
    /// Whether <paramref name="directory"/> finds a name it holds in another case, asked by the first of
    /// <paramref name="names"/> - what it was found holding - whose other case it does not hold as well (<see cref="Asked"/>)
    /// and that is still there: one gone since it was listed - a temporary directory's come and go by the moment - is found
    /// in no case, which says nothing of how names compare, so the next is asked by. Null where none of them can be asked by,
    /// or where they could not be read to the end an answer needs.
    /// </summary>
    /// <remarks>
    /// Read no further than the answer needs. A name its other case does not find tells names apart by itself. One found both
    /// ways is one name found in any case only where the directory lists no entry spelt the other way: that the two are one
    /// file would not say it, for two names in a directory that tells them apart may be hard links of one file, and not every
    /// file system gives each file a number of its own - and a check that permits, read so, would take another place for the
    /// one it was given. And a directory changes as it is read, so the listing that lacks the other spelling is a whole one
    /// begun once a look found it, and a look after it finds it still: a spelling made or taken away meanwhile is held by the
    /// one or missed by the other, and names compare exactly - but where the name itself went meanwhile, which says nothing, so
    /// the next is asked by. A listing its caller made is read as it was given, whole before
    /// any look.
    /// </remarks>
    /// <param name="fileSystem">The file system to ask.</param>
    /// <param name="directory">The directory.</param>
    /// <param name="names">The names it was found holding.</param>
    /// <param name="listAgain">Lists it anew; null where the names are a listing its caller made, never made again for this.</param>
    private static bool? AskedBy(IFileSystem fileSystem, string directory, IEnumerable<string> names, Func<IEnumerable<string>>? listAgain)
    {
        var read = new HashSet<string>(StringComparer.Ordinal);
        var othersOfTheGone = new HashSet<string>(StringComparer.Ordinal);
        var unread = false;

        using var listed = names.GetEnumerator();

        while (Next(listed) is { } name)
        {
            // Both spellings were listed, one of them gone since: the directory held the two apart.
            if (othersOfTheGone.Contains(name))
            {
                return false;
            }

            _ = read.Add(name);

            if (OtherCase(name) is not { } other)
            {
                continue;
            }

            if (read.Contains(other))
            {
                return false;
            }

            if (IsFound(other))
            {
                using var anew = listAgain?.Invoke().GetEnumerator();

                while (Next(anew ?? listed) is { } beside)
                {
                    // This name's other spelling, or that of one gone meanwhile: either way both of a name were listed.
                    if (string.Equals(beside, other, StringComparison.Ordinal) || othersOfTheGone.Contains(beside))
                    {
                        return false;
                    }
                }

                if (unread)
                {
                    return null;
                }

                if (anew is null || IsFound(other))
                {
                    return true;
                }

                // Neither spelling is there any more: the name went while the directory was listed anew.
            }

            if (IsFound(name))
            {
                return false;
            }

            _ = othersOfTheGone.Add(other);
        }

        return null;

        bool IsFound(string spelling) => fileSystem.KindOf(Path.Combine(directory, spelling)) != PathKind.None;

        // The next name of a listing; null at its end, and where it failed, which leaves the directory unread.
        string? Next(IEnumerator<string> listing)
        {
            try
            {
                return listing.MoveNext() ? listing.Current : null;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                unread = true;
                return null;
            }
        }
    }

    /// <summary><paramref name="name"/> in upper case, or in lower case where it is all upper already; null where it has no letter whose case can change.</summary>
    internal static string? OtherCase(string name)
    {
        var other = name.ToUpperInvariant();

        if (other == name)
        {
            other = name.ToLowerInvariant();
        }

        return other == name ? null : other;
    }

    /// <summary>
    /// <paramref name="path"/> as the tree at <paramref name="root"/> spells it, part by part as each directory lists its
    /// names - the very spelling where the tree holds one so spelled, and otherwise, where its file system finds a name in
    /// any case, the one it holds in another case - or null where it holds nothing there.
    /// </summary>
    /// <param name="fileSystem">The file system to ask.</param>
    /// <param name="root">The tree's root, a directory that exists.</param>
    /// <param name="path">A path relative to it, with forward separators.</param>
    public static string? Spelled(IFileSystem fileSystem, string root, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(path);

        var names = In(fileSystem, root);
        var parts = path.Split('/');
        var directory = root;

        for (var index = 0; index < parts.Length; index++)
        {
            if (!fileSystem.IsDirectoryOrUnlooked(directory))
            {
                return null;
            }

            // What a directory along the path holds is a directory; the path itself may be anything.
            var held = fileSystem.EnumerateDirectories(directory);
            var listed = (index == parts.Length - 1 ? held.Concat(fileSystem.EnumerateFiles(directory, recursive: false)) : held).Select(Path.GetFileName).ToList();
            var name = listed.Find(name => string.Equals(name, parts[index], StringComparison.Ordinal)) ?? listed.Find(name => names.Equals(name, parts[index]));

            if (name is null)
            {
                return null;
            }

            parts[index] = name;
            directory = Path.Combine(directory, name);
        }

        return string.Join('/', parts);
    }
}
