using System.Net.Http.Headers;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Web;

/// <summary>
/// The name a file downloaded from the web is kept by: half of its content's hash, then the name its server gave it, else
/// the last part of its address. That name is a stranger's word, so of it only letters, digits, <c>.</c>, <c>_</c> and
/// <c>-</c> are kept: it holds no part of a path, no control or direction character, nothing a shell or a program reads as
/// its own, and is one an agent gives any of its tools as it is. The hash before it keeps two files apart whatever their
/// names, in any letter case, and keeps a name from beginning with a dot or being one Windows gives a device.
/// </summary>
internal static class WebFileName
{
    /// <summary>What a file with no name of its own is called.</summary>
    public const string Unnamed = "download";

    /// <summary>A name of the form every file is kept by, asked of git before there is one: a plain word would be ignored by a pattern that names no file kept.</summary>
    public static readonly string Probe = $"{new string('0', FileContentHash.HalfLength)}-{Unnamed}";

    /// <summary>The most characters of a file's own name kept: what a file system's longest name (<see cref="Repository.RunDownloads.LongestName"/>) leaves after the hash and its dash.</summary>
    internal const int MostOfAName = Repository.RunDownloads.LongestName - FileContentHash.HalfLength - 1;

    /// <summary>The longest ending, its dot included, kept whole where a name is cut: a longer one is no file type's.</summary>
    private const int MostOfAnEnding = 16;

    private static readonly char[] Separators = ['/', '\\'];

    /// <summary>The name of the file whose bytes hash to <paramref name="content"/>.</summary>
    /// <param name="content">The hash (<see cref="FileContentHash"/>).</param>
    /// <param name="address">The address that answered.</param>
    /// <param name="headers">What it was answered with, whose <c>Content-Disposition</c> may name the file.</param>
    /// <param name="secret">Whether a text holds a secret of the run's, which no name does.</param>
    public static string Of(string content, string address, IReadOnlyDictionary<string, string> headers, Func<string, bool> secret)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(secret);

        var name = new[] { Said(headers), LastPart(address) }
            .Where(given => !string.IsNullOrEmpty(given) && !secret(given))
            .Select(given => Kept(given!))
            .FirstOrDefault(kept => kept.Length > 0);

        return $"{FileContentHash.HalfOf(content)}-{name ?? Unnamed}";
    }

    /// <summary>Whether <paramref name="name"/> is of the form every file is kept by: half a hash, a dash, and a name.</summary>
    /// <param name="name">A file's name.</param>
    public static bool Is(string name)
        => name.Length > FileContentHash.HalfLength + 1 && name[FileContentHash.HalfLength] == '-' && FileContentHash.SpellsPrefix(name.AsSpan(0, FileContentHash.HalfLength));

    /// <summary>What is kept of a name given by a stranger; empty where nothing of it is.</summary>
    /// <param name="given">The name, as it was given.</param>
    internal static string Kept(string given)
    {
        // Its last part alone, whichever system's separator it was written with.
        var last = given[(given.LastIndexOfAny(Separators) + 1)..];
        var kept = new System.Text.StringBuilder(last.Length);

        foreach (var letter in last)
        {
            if (char.IsAsciiLetterOrDigit(letter) || letter is '.' or '_' or '-')
            {
                kept.Append(letter);
            }
            else if (kept.Length == 0 || kept[^1] != '-')
            {
                // One dash for each run of what is not kept.
                kept.Append('-');
            }
        }

        // Windows drops a name's last dots, and a name of dots and dashes alone says nothing.
        var name = kept.ToString().Trim('.', '-');

        if (name.Length <= MostOfAName)
        {
            return name;
        }

        var ending = Path.GetExtension(name);

        return ending.Length is > 1 and <= MostOfAnEnding ? name[..(MostOfAName - ending.Length)] + ending : name[..MostOfAName].TrimEnd('.', '-');
    }

    /// <summary>The name <c>Content-Disposition</c> gives the file, its encoded form before its plain one; null where it gives none that reads.</summary>
    private static string? Said(IReadOnlyDictionary<string, string> headers)
        => headers.TryGetValue("Content-Disposition", out var said) && ContentDispositionHeaderValue.TryParse(said, out var disposition)
            ? disposition.FileNameStar ?? disposition.FileName?.Trim('"')
            : null;

    /// <summary>The last part of the address's path, its escapes read; empty where the path has none.</summary>
    private static string LastPart(string address)
    {
        var path = new Uri(address).AbsolutePath;

        return Uri.UnescapeDataString(path[(path.LastIndexOf('/') + 1)..]);
    }
}
