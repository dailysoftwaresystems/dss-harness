namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What an address a page, a document, a style sheet or a data file writes says of a file: its names, and whether they
/// begin at a root. The one reading of an address, whatever writes it; where one begins is its reader's to say
/// (<see cref="FileLinks"/>).
/// </summary>
/// <param name="Names">
/// Its names, cleaned (<see cref="CodeGraphIds.Clean"/>) and never none: a <c>..</c> kept only where it climbs from where
/// they begin, and none where that is a root, above which nothing is.
/// </param>
/// <param name="Rooted">Whether they begin at a root: a separator begins the address.</param>
/// <param name="Folder">Whether it says a folder: a separator ends the address.</param>
internal readonly record struct FileAddress(string Names, bool Rooted, bool Folder)
{
    /// <summary>
    /// Whether its last name has an extension, which a file's has and a route's has not, as far as a name says: what tells
    /// the two apart at a root that may be no folder of the tree.
    /// </summary>
    public bool HasExtension => !Folder && CodeGraphIds.FileName(Names).LastIndexOf('.') > 0;

    /// <summary>
    /// What <paramref name="written"/>, a URI reference, says: its query and its fragment taken off and its percent-escapes
    /// read. <see langword="null"/> where it names no file of the tree: an address of another place - one with a scheme, or
    /// that begins with two separators - or no name of its own - nothing but a fragment, or a folder it only climbs to - or
    /// one that holds a control character, escaped or not.
    /// </summary>
    /// <param name="written">
    /// The address, with no escape of the language that writes it left; <see cref="PathText.Unseen"/> where its reader
    /// does not see what stands there, which no escape of the address itself is ever read as.
    /// </param>
    public static FileAddress? Of(string written)
    {
        ArgumentNullException.ThrowIfNull(written);

        var address = written.Trim();
        var end = address.AsSpan().IndexOfAny('?', '#');
        address = end < 0 ? address : address[..end];

        // A colon before every separator ends a scheme, or a drive.
        var slash = address.IndexOf('/', StringComparison.Ordinal);
        var colon = address.IndexOf(':', StringComparison.Ordinal);

        return colon >= 0 && (slash < 0 || colon < slash) ? null : Read(address, Uri.UnescapeDataString(address));
    }

    /// <summary>
    /// What <paramref name="written"/>, a path that is no URI, says: each of its characters a name's or a separator.
    /// <see langword="null"/> where it names no file of the tree, as <see cref="Of"/> says, or is a drive's.
    /// </summary>
    /// <param name="written">The path, <see cref="PathText.Unseen"/> where its reader does not see what stands there.</param>
    public static FileAddress? OfPath(string written)
    {
        ArgumentNullException.ThrowIfNull(written);

        var path = written.Trim();

        return path.Contains("://", StringComparison.Ordinal) || (path.Length > 1 && path[1] == ':' && char.IsAsciiLetter(path[0])) ? null : Read(path, path);
    }

    /// <summary>What <paramref name="path"/>, written as <paramref name="written"/>, says: a separator is one only where it is written as one.</summary>
    private static FileAddress? Read(string written, string path)
    {
        // A control character is in no name. The one a reader marks a value by is in what is written: read from an escape,
        // it would be taken for that mark, and what an address names for a value nobody sees.
        if (written.Length == 0 || path.Count(character => character < ' ') != written.Count(character => character == PathText.Unseen[0]))
        {
            return null;
        }

        var rooted = written[0] is '/' or '\\';

        // Two separators begin another host's address, or a share's path.
        if (rooted && written.Length > 1 && written[1] is '/' or '\\')
        {
            return null;
        }

        var names = ExtractText.Whole(CodeGraphIds.Clean(path));

        if (rooted)
        {
            names = string.Join('/', names.Split('/').SkipWhile(name => name == ".."));
        }

        return string.IsNullOrWhiteSpace(names) || names is "." or ".." || names.EndsWith("/..", StringComparison.Ordinal)
            ? null
            : new FileAddress(names, rooted, written[^1] is '/' or '\\');
    }
}
