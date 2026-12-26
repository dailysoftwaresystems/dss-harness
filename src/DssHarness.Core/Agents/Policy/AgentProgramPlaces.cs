using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// Whether a word an agent gives a program names a place under the directory what was fetched from the web is kept in: the
/// one finding of it, by the place and not by the program's grammar. A word names one where its text holds that directory's
/// name as a path's, or where it, or a part of it, is opened there by the system - through links, a <c>..</c> after one,
/// another drive's letter or a short name. A part stands between any two characters that part words in a list, an option or a
/// line of code, and may be glued to an option's letters.
/// </summary>
/// <param name="files">Says where the system opens a path.</param>
/// <param name="directory">Where the program starts, whole.</param>
/// <param name="downloads">The directory, as its links lead.</param>
/// <param name="windows">Whether the program starts on Windows.</param>
internal sealed class AgentProgramPlaces(IFileSystem files, string directory, string downloads, bool windows)
{
    private readonly string _name = Path.GetFileName(downloads);
    private readonly Lazy<string?> _final = new(() => files.KindOf(downloads) == PathKind.Directory ? files.FinalPathAt(downloads) : null);
    private readonly Lazy<HashSet<string>> _here = new(() => new(files.EnumerateNames(directory), PathCase.Comparer));

    /// <summary>Whether <paramref name="word"/>, whole, is a path the system opens under the directory.</summary>
    /// <param name="word">The word, or an option's value.</param>
    /// <exception cref="UntoldPathException">Where it leads cannot be told past a place, which is named.</exception>
    public bool Leads(string word) => PlaceOf(word) is { } place && Holds(place);

    /// <summary>Whether <paramref name="word"/> names a place under the directory, whole or in a part of it. Linear in the word.</summary>
    /// <param name="word">The word.</param>
    /// <exception cref="UntoldPathException">Where a part leads cannot be told past a place, which is named.</exception>
    public bool Named(string word) => Spelt(word) || Parts(word).Any(Leads);

    /// <summary>Whether <paramref name="word"/>, whole or in a part of it, is a directory that holds the directory itself, a pattern read as the directory its names are looked for in.</summary>
    /// <param name="word">The word.</param>
    /// <exception cref="UntoldPathException">Where a part leads cannot be told past a place, which is named.</exception>
    public bool Above(string word) => Parts(word).Any(part => PlaceOf(Matched(part)) is { } place && PathContainment.IsInsideOrSame(place, downloads, PathCase.Compared));

    /// <summary>The directory a pattern's names are looked for in, before its first name that holds a wildcard; <paramref name="part"/> itself where none does.</summary>
    private string Matched(string part)
    {
        if (part.IndexOfAny(['*', '?']) is var wild && wild < 0)
        {
            return part;
        }

        var end = part.LastIndexOfAny(windows ? ['/', '\\'] : ['/'], wild);

        return end < 0 ? "." : part[..(end + 1)];
    }

    /// <summary>Where the system opens <paramref name="spelt"/>; null where it is no path, or one of another machine, which is asked for nothing.</summary>
    /// <param name="spelt">The path.</param>
    /// <exception cref="UntoldPathException">Where it leads cannot be told past a place, which is named.</exception>
    public string? PlaceOf(string spelt) => spelt.Length == 0 || (windows && PlatformPaths.NamesAShare(spelt)) ? null : Opened(files, directory, spelt);

    /// <summary>Where the system opens <paramref name="spelt"/>, a share's among them, for whoever knows it for a place that may be asked; null where it is no path.</summary>
    /// <param name="files">Says where the system opens a path.</param>
    /// <param name="directory">Where the program starts, whole.</param>
    /// <param name="spelt">The path.</param>
    /// <exception cref="UntoldPathException">Where it leads cannot be told past a place, which is named.</exception>
    public static string? Opened(IFileSystem files, string directory, string spelt)
    {
        try
        {
            return files.Opened(spelt, directory).Path;
        }
        catch (Exception nowhere) when (KnownCauses.TheAskersPath(nowhere))
        {
            // No path the system opens anything by: a word of another kind.
            return null;
        }
    }

    /// <summary>Whether <paramref name="place"/> lies under the directory: by its text, and on Windows by the name the system gives it where a short name or another drive's letter may hide it.</summary>
    private bool Holds(string place)
        => PathContainment.IsInsideOrSame(downloads, place, PathCase.Compared)
            || (windows && (place.Contains('~', StringComparison.Ordinal) || !string.Equals(Path.GetPathRoot(place), Path.GetPathRoot(downloads), StringComparison.OrdinalIgnoreCase))
                && _final.Value is { } final && FinalOf(place) is { } named && PathContainment.IsInsideOrSame(final, named, PathCase.Compared));

    /// <summary>The system's own name for <paramref name="place"/>, what is not there kept after the nearest directory that is.</summary>
    private string? FinalOf(string place)
    {
        for (var at = place; at is not null; at = Path.GetDirectoryName(at))
        {
            if (files.KindOf(at) != PathKind.None)
            {
                return Path.Join(files.FinalPathAt(at), place[at.Length..]);
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="word"/> holds the directory's name as a path's name: after no character of a longer name - but an option's letters, which may be glued to it - and before the end of one.</summary>
    private bool Spelt(string word)
    {
        for (var at = word.IndexOf(_name, StringComparison.OrdinalIgnoreCase); at >= 0; at = word.IndexOf(_name, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + _name.Length;

            if ((at == 0 || word[0] == '-' || !IsOfAName(word[at - 1])) && (end == word.Length || !IsOfAName(word[end])))
            {
                return true;
            }
        }

        return false;

        static bool IsOfAName(char letter) => char.IsLetterOrDigit(letter) || letter is '_' or '-' or '.';
    }

    /// <summary><paramref name="word"/> with each <c>..</c> and the name before it taken off; null where it holds none.</summary>
    private static string? Collapsed(string word)
    {
        var names = new List<string>();
        var taken = false;

        foreach (var name in word.Split('/', '\\'))
        {
            if (name == ".." && names.Count > 0 && names[^1] != "..")
            {
                names.RemoveAt(names.Count - 1);
                taken = true;
            }
            else
            {
                names.Add(name);
            }
        }

        return taken ? Path.Combine([.. names]) : null;
    }

    /// <summary>The parts of <paramref name="word"/> that may be a path, itself among them, each once.</summary>
    private HashSet<string> Parts(string word)
    {
        var parts = new HashSet<string>(StringComparer.Ordinal) { word };

        Part(word);

        if (word.Contains('%', StringComparison.Ordinal))
        {
            Part(Uri.UnescapeDataString(word));
        }

        // Windows takes a .. and the name before it off the text, an option's letters glued to that name with it.
        if (windows && Collapsed(word) is { } collapsed)
        {
            Part(collapsed);
        }

        return parts;

        void Part(string text)
        {
            // Whole first, for a link's name may hold a character that parts words elsewhere.
            if (text.Length > 0)
            {
                Add(text);
            }

            if (text.IndexOf('=', StringComparison.Ordinal) is var equals and >= 0)
            {
                parts.Add(text[(equals + 1)..]);
            }

            var from = 0;

            for (var at = 0; at <= text.Length; at++)
            {
                if (at == text.Length || (IsSeparator(text[at]) && !IsADrives(text, at)))
                {
                    if (at > from)
                    {
                        Add(text[from..at]);
                    }

                    from = at + 1;
                }
            }
        }

        void Add(string part)
        {
            parts.Add(part);

            // A file: address' path keeps its slashes before the drive.
            var bare = part.TrimStart('/', '\\');

            if (windows && bare.Length < part.Length && PlatformPaths.NamesADrive(bare))
            {
                parts.Add(bare);
            }

            if (part[0] != '-')
            {
                return;
            }

            var end = part.IndexOfAny(windows ? ['/', '\\'] : ['/']);
            var first = end < 0 ? part : part[..end];

            // Glued to the option's letters: a whole path, or a name that stands where the program starts.
            if (end >= 0)
            {
                parts.Add(windows && end >= 2 && part[end - 1] == ':' ? part[(end - 2)..] : part[end..]);
            }

            for (var at = 1; at < first.Length; at++)
            {
                var name = first[at..];

                if (name is "." or ".." || _here.Value.Contains(name) || (windows && name.Contains('~', StringComparison.Ordinal)))
                {
                    parts.Add(part[at..]);
                }
            }
        }

        // The ':' of a drive's letter parts nothing.
        bool IsADrives(string text, int at)
            => windows && text[at] == ':' && at > 0 && char.IsAsciiLetter(text[at - 1]) && at + 1 < text.Length && text[at + 1] is '/' or '\\' && (at == 1 || !char.IsAsciiLetterOrDigit(text[at - 2]) || text[0] == '-');

        static bool IsSeparator(char letter)
            => char.IsWhiteSpace(letter) || letter is '=' or ',' or ';' or ':' or '@' or '!' or '\'' or '"' or '`' or '(' or ')' or '[' or ']' or '{' or '}' or '<' or '>' or '|' or '&';
    }
}
