namespace DssHarness.Core.SetUps;

/// <summary>
/// One path a word handed to a program may name to it (<see cref="WordPaths.Of"/>).
/// </summary>
/// <param name="Path">The path, as the word spells it.</param>
/// <param name="Whole">
/// Whether the word gives it as a path of its own - the word itself, a value after an <c>=</c>, an <c>@</c> or a
/// <c>&lt;</c>, an option's after its <c>:</c>, a file URL's path, each part of a list of them - which a program may walk
/// where it is a directory; false for a value glued to a short option and a piece of text a word holds, which name a file
/// where they name one and are as often a separator, a field or a word of a message (<c>cut -d/</c>,
/// <c>git commit -m "a / b"</c>).
/// </param>
internal readonly record struct WordPath(string Path, bool Whole);

/// <summary>
/// Every path a word of a command may name to the program it is handed to, read by no grammar: no shell stands between,
/// so each word reaches its program as written, and what the program may read a place from is read from the word's
/// text alone. The one reading of which paths a word names, for a set-up's confinement (<see cref="SetUpConfinement"/>).
/// </summary>
internal static class WordPaths
{
    /// <summary>What ends a piece of text a word holds (<see cref="Of"/>): a blank, an operator's character, a quote.</summary>
    private static readonly System.Buffers.SearchValues<char> PieceEnds = System.Buffers.SearchValues.Create(" \t\n\r;|&()`'\"");

    /// <summary>
    /// Every path <paramref name="word"/> may name to the program it is handed to, each once: the word itself; the value
    /// after its first <c>=</c> (<c>--file=x</c>, <c>of=x</c>, a variable's); a value glued to a short option
    /// (<c>-i./key</c>, <c>-t.git/hooks</c>); each of these with the <c>@</c> or <c>&lt;</c> that makes curl, httpie and gh
    /// read a file's contents taken off (<c>@x</c>, <c>f=@x</c>, <c>f=&lt;x</c>); each piece of text inside it a blank or an
    /// operator's character ends; the path a file URL names; and each part of every one of these a <c>:</c> or a <c>;</c>
    /// separates, as a container engine's <c>source:target</c>, a search path's list of directories, an option's value
    /// after its <c>:</c> (<c>-p:x</c>, <c>-Path:x</c>) and curl's fields after a file (<c>f=@x;type=text/plain</c>) are
    /// read - a drive's own colon kept with its path (<c>C:\x</c>). Each said whole or not (<see cref="WordPath.Whole"/>).
    /// Each character looked at a bounded number of times: linear in the word.
    /// </summary>
    /// <param name="word">The word, as its program is handed it.</param>
    internal static IReadOnlyList<WordPath> Of(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        var named = new List<WordPath>();

        void Add(string path, bool whole)
        {
            Work.Step();

            if (path.Length == 0)
            {
                return;
            }

            named.Add(new WordPath(path, whole));

            // The file curl's, httpie's and gh's '@' and '<' read: what follows them, its parts read as every path's are.
            if (path[0] is '@' or '<' && path.Length > 1)
            {
                named.Add(new WordPath(path[1..], whole));
            }
        }

        Add(word, whole: true);

        if (word.IndexOf('=', StringComparison.Ordinal) is var equals and >= 0 && equals + 1 < word.Length)
        {
            Add(word[(equals + 1)..], whole: true);
        }

        // A short option's value glued to it, as getopt reads one (-i./key, -t.git/hooks); an option's after its ':' (-p:x,
        // /p:x, -Path:x) is a part of the word, read below.
        if (word.Length > 2 && word[0] == '-' && word[1] != '-')
        {
            Add(word[2..], whole: false);
        }

        if (word.AsSpan().IndexOfAny(PieceEnds) >= 0)
        {
            for (var start = 0; start < word.Length;)
            {
                var end = word.AsSpan(start).IndexOfAny(PieceEnds) is var next and >= 0 ? start + next : word.Length;
                Add(word[start..end], whole: false);
                start = end + 1;
            }
        }

        for (int at = 0, count = named.Count; at < count; at++)
        {
            if (named[at].Path.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(named[at].Path, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                Add(uri.LocalPath, named[at].Whole);
            }
        }

        for (int at = 0, count = named.Count; at < count; at++)
        {
            var listed = named[at];

            if (listed.Path.AsSpan().IndexOfAny(':', ';') < 0)
            {
                continue;
            }

            foreach (var (start, end) in ListParts(listed.Path))
            {
                if (start > 0 || end < listed.Path.Length)
                {
                    Add(listed.Path[start..end], listed.Whole);
                }
            }
        }

        // Each path once, given whole where any reading gives it whole.
        return [.. named.GroupBy(path => path.Path, StringComparer.Ordinal).Select(group => new WordPath(group.Key, group.Any(path => path.Whole)))];
    }

    /// <summary>
    /// The parts of <paramref name="path"/> a <c>:</c> or a <c>;</c> separates, each not empty and said by where it starts
    /// and ends in the path: a drive's letter and its colon kept with the part after it, where that part begins with a
    /// separator or there is none (<c>C:\x</c>, <c>C:</c>).
    /// </summary>
    private static IEnumerable<(int Start, int End)> ListParts(string path)
    {
        var start = 0;

        for (var at = 0; at <= path.Length; at++)
        {
            Work.Step();

            if (at < path.Length && path[at] is not (':' or ';'))
            {
                continue;
            }

            // A drive's colon: one letter before it, at a part's start, and a separator or nothing after it.
            if (at < path.Length && path[at] == ':' && at == start + 1 && char.IsAsciiLetter(path[start])
                && (at + 1 == path.Length || path[at + 1] is '\\' or '/' or ';'))
            {
                continue;
            }

            if (at > start)
            {
                yield return (start, at);
            }

            start = at + 1;
        }
    }
}
