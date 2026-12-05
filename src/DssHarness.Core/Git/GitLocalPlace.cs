using System.Text;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Git;

/// <summary>
/// What a git's places of an address are worked out with: the home it reads a leading <c>~</c> as
/// (<see cref="Platform.GitHome"/>), null where it reads none; and the directory a <c>.git</c> file at a path names, as git
/// follows one (<see cref="GitFile.Followed"/>) - null where the path holds no such file.
/// </summary>
/// <param name="Home">The home git reads a leading <c>~</c> as; null where it reads none.</param>
/// <param name="Followed">The directory a <c>.git</c> file at a path names, made whole; null where none is there.</param>
internal sealed record GitPlacing(string? Home, Func<string, string?> Followed);

/// <summary>
/// The places git may open for an address it reaches as a path on this machine (<see cref="GitLocalPlace.Of"/>), or why
/// the tool cannot work them out.
/// </summary>
/// <param name="Whole">The path itself, made whole as git makes it; null where it cannot be placed.</param>
/// <param name="Relative">Whether git read it from the work tree's top: a path it was given that is not whole.</param>
/// <param name="Places">Each place git may open for it, whole: each its repository opening tries, and where a <c>.git</c> file at one leads.</param>
/// <param name="Unplaced">Why the tool cannot work out where git opens it; null where it can.</param>
internal sealed record GitPlaced(string? Whole, bool Relative, IReadOnlyList<string> Places, string? Unplaced);

/// <summary>
/// Where git opens a repository it reaches as a path on this machine (<see cref="GitTransport.Of"/> says <c>file</c>),
/// worked out as git works it out - the one owner of it. The address is read as git's <c>connect.c</c> reads one
/// (<c>parse_connect_url</c>): a URL decoded of its <c>%</c> escapes (<c>url_decode</c>, git's <c>url.c</c>) and a
/// <c>file://</c> URL's host passed over - where the system reads a path that starts with two separators as a share on a
/// host, as Windows does, it is that share - a drive after it kept whole; a path's leading <c>~</c> as git's
/// <c>interpolate_path</c> (<c>path.c</c>) reads it; a relative path from the work tree's top, where git runs every command
/// that reaches a remote, its <c>setup.c</c> having moved there; and each place git's <c>enter_repo</c> (<c>setup.c</c>,
/// as <c>upload-pack</c> and <c>receive-pack</c> open a repository) tries, in its order - <c>&lt;p&gt;/.git</c>,
/// <c>&lt;p&gt;</c>, <c>&lt;p&gt;.git/.git</c>, <c>&lt;p&gt;.git</c> - with where a <c>.git</c> file at any of them leads.
/// What it cannot place - a share on a host, a user's home by name, a home git reads none of, a bracketed host, escapes
/// that spell no UTF-8, a path a drive alone makes relative - is said, never passed.
/// </summary>
internal static class GitLocalPlace
{
    /// <summary>The start of an address of a repository at a path on this machine (git's <c>file</c> scheme).</summary>
    private const string FileScheme = "file://";

    /// <summary>What git's <c>enter_repo</c> appends to a path, each in turn, to find the repository it opens.</summary>
    private static readonly string[] Tried = ["/.git", string.Empty, ".git/.git", ".git"];

    /// <summary>
    /// The places git may open for <paramref name="address"/>, an address it reaches as a path on this machine, from a work
    /// tree whose top is <paramref name="top"/> - or why the tool cannot work them out.
    /// </summary>
    /// <param name="address">The address, as git lists it.</param>
    /// <param name="top">The work tree's top, whole: where git reads a relative path from.</param>
    /// <param name="placing">The home git reads <c>~</c> as, and how a <c>.git</c> file is followed.</param>
    public static GitPlaced Of(string address, string top, GitPlacing placing)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(top);
        ArgumentNullException.ThrowIfNull(placing);

        if (Written(address) is not { } written)
        {
            return Unplaced("its %-escapes spell no UTF-8 name");
        }

        if (written.Unplaced is { } said)
        {
            return Unplaced(said);
        }

        var path = written.Path!;

        // enter_repo: its trailing slashes dropped, one kept; then a leading '~' read as a home.
        while (path.Length > 1 && path[^1] == '/')
        {
            path = path[..^1];
        }

        if (path.StartsWith('~'))
        {
            // The name up to its first '/' (interpolate_path): none, this user's home; any, that user's.
            var slash = path.IndexOf('/', StringComparison.Ordinal);
            var named = path[..(slash < 0 ? path.Length : slash)];

            if (named.Length > 1)
            {
                return Unplaced($"git reads '{named}' as that user's home, which the tool does not look up");
            }

            if (placing.Home is not { Length: > 0 } home)
            {
                return Unplaced("git reads its '~' as a home, and it reads none");
            }

            path = home + path[1..];
        }

        // A path a drive alone makes relative - 'C:x' - git reads from that drive's own directory, which no tree's top says.
        if (Path.IsPathRooted(path) && !Path.IsPathFullyQualified(path) && path.Length > 1 && path[1] == ':')
        {
            return Unplaced("it names a drive's own directory, which the tool cannot tell");
        }

        try
        {
            var relative = !Path.IsPathFullyQualified(path);
            var whole = Path.GetFullPath(path, top);

            if (Share(whole))
            {
                return Unplaced($"it names a share on a host, '{whole}', which the tool cannot tell from a place on this machine");
            }

            var places = new List<string>();

            foreach (var suffix in Tried)
            {
                var place = Path.GetFullPath(path + suffix, top);
                places.Add(place);

                if (placing.Followed(place) is { } followed)
                {
                    places.Add(followed);
                }
            }

            return new GitPlaced(Path.TrimEndingDirectorySeparator(whole), relative, places, null);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Unplaced($"its path cannot be made whole ({ex.Message})");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Unplaced($"a .git file there could not be read ({ex.Message})");
        }

        static GitPlaced Unplaced(string why) => new(null, false, [], why);
    }

    /// <summary>
    /// The path git's <c>parse_connect_url</c> reads of <paramref name="address"/>: a <c>file://</c> URL decoded of its escapes,
    /// its host passed over - a share on a host where the system reads two separators so, a drive after it kept whole - and
    /// any other address as it stands; with why it cannot be read where git reads its host by brackets or finds no path.
    /// Null where its escapes spell no UTF-8.
    /// </summary>
    private static (string? Path, string? Unplaced)? Written(string address)
    {
        if (!address.StartsWith(FileScheme, StringComparison.Ordinal))
        {
            // A local path git reads as it stands, but where a bracket would mark a host's start (host_end).
            return Bracketed(address) ? (null, "git reads a bracketed host in it") : (address, null);
        }

        if (Decoded(address) is not { } url)
        {
            return null;
        }

        var host = url[FileScheme.Length..];

        if (Bracketed(host))
        {
            return (null, "git reads a bracketed host in it");
        }

        // A host that does not start with a separator or a drive, which the system reads after two separators as a share's
        // host, or a device's, as it reads every root (PlatformPaths.Root): the share, separators and all.
        if (!host.StartsWith('/') && !Drive(host) && PlatformPaths.Root("//" + host) is null or { Length: > 1 })
        {
            return ("//" + host, null);
        }

        if (Drive(host))
        {
            return (host, null);
        }

        var slash = host.IndexOf('/', StringComparison.Ordinal);

        if (slash < 0)
        {
            return (null, "git finds no path in it");
        }

        var path = host[slash..];

        // 'file:///C:/x': a drive after the URL's own separator is the drive's path.
        return (Drive(path[1..]) ? path[1..] : path, null);
    }

    /// <summary>Whether git's <c>host_end</c> reads a bracketed host in <paramref name="host"/>: one that starts with <c>[</c>, or holds <c>@[</c>.</summary>
    private static bool Bracketed(string host) => host.StartsWith('[') || host.Contains("@[", StringComparison.Ordinal);

    /// <summary>Whether <paramref name="path"/> starts with a drive, as the system reads one (git's <c>has_dos_drive_prefix</c>): never where it reads no drives.</summary>
    private static bool Drive(string path) => path.Length > 1 && char.IsAsciiLetter(path[0]) && path[1] == ':' && Path.IsPathRooted(path[..2]);

    /// <summary>
    /// Whether the system reads <paramref name="whole"/> as a share on a host, or a device's path: its root, as the system
    /// reads every root (<see cref="PlatformPaths.Root"/>), two separators and more, or one its text cannot place.
    /// </summary>
    private static bool Share(string whole)
        => PlatformPaths.Root(whole) is not { } root || (root.Length > 2 && root[0] is '/' or '\\' && root[1] is '/' or '\\');

    /// <summary>
    /// <paramref name="url"/> with each <c>%</c> and two hexadecimal digits made the byte they spell, as git's
    /// <c>url_decode</c> makes it - an escape of no byte, or of the NUL, left as it stands - read as UTF-8; null where the
    /// bytes spell none.
    /// </summary>
    private static string? Decoded(string url)
    {
        var bytes = new List<byte>(url.Length);
        var text = Encoding.UTF8.GetBytes(url);

        for (var at = 0; at < text.Length; at++)
        {
            if (text[at] == '%' && at + 2 < text.Length && Hex(text[at + 1]) is { } high && Hex(text[at + 2]) is { } low && ((high << 4) | low) > 0)
            {
                bytes.Add((byte)((high << 4) | low));
                at += 2;
                continue;
            }

            bytes.Add(text[at]);
        }

        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString([.. bytes]);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        static int? Hex(byte digit) => digit switch
        {
            >= (byte)'0' and <= (byte)'9' => digit - '0',
            >= (byte)'a' and <= (byte)'f' => digit - 'a' + 10,
            >= (byte)'A' and <= (byte)'F' => digit - 'A' + 10,
            _ => null,
        };
    }
}
