using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Platform;

/// <summary>
/// A machine's home directory written as <c>~</c>, in what DssHarness writes for another machine to read.
/// </summary>
/// <remarks>
/// A host answering another machine writes into that machine's output: its terminal, its <c>--json</c>, and
/// every transcript and file that keeps them. A path under the host's home names the account the host was
/// reached as, which is the host's own business and not the run's. Written from <c>~</c> the path names
/// nobody, and still works in bash, zsh and PowerShell, which all read a leading <c>~</c> as the home -
/// though not in cmd.exe, OpenSSH's default shell on Windows, which reads no <c>~</c> at all. Only the home
/// is replaced, and the rest is left as it was written, separators included: a path inside a message has no
/// end anybody can find, so nothing after the home can be rewritten safely.
/// <para>
/// The home is only ever a whole path segment. <c>/home/al</c> is not the start of <c>/home/alice/x</c>, and
/// <c>/home/alice</c> is not the home inside <c>/data/home/alice/x</c>. A separator, or a character that
/// continues a directory's name, just before the home means the text names somewhere else, and so does a
/// character that continues the name just after it - a space among them there: a Windows profile is often
/// named for a person, and <c>C:\Users\alice smith</c> is not <c>C:\Users\alice</c>. A separator after the
/// home, or the end of the text, is where the home ends.
/// </para>
/// </remarks>
public sealed class HomeShorthand
{
    /// <summary>What continues a directory's name, besides a letter or a digit.</summary>
    private const string NameCharacters = "._-~@+$%#";

    private static readonly char[] WindowsSeparators = ['/', '\\'];

    private static readonly char[] Separators = ['/'];

    /// <summary>Every spelling of the home, the longest first, so a longer spelling is never cut short by a shorter one.</summary>
    private readonly IReadOnlyList<string> _homes;

    /// <summary>Whether the home is a Windows one: either separator, and case ignored.</summary>
    private readonly bool _windows;

    private HomeShorthand(IReadOnlyList<string> homes, bool windows)
    {
        _homes = homes;
        _windows = windows;
    }

    /// <summary>
    /// Why where the links along the home lead could not be told, so it is written as <c>~</c> only as the platform names it
    /// and a path spelt by where they lead is written as it stands: what a command whose lines this writes says of itself
    /// (<see cref="Application.CommandSession"/>); <see langword="null"/> where they were followed, or the home is none to
    /// follow.
    /// </summary>
    public string? Unfollowed { get; private init; }

    /// <summary>
    /// Writes every text as it is: for a command somebody typed on the machine it runs on, whose own paths
    /// are theirs to see.
    /// </summary>
    public static HomeShorthand None { get; } = new([], windows: false);

    /// <summary>
    /// This machine's home: as the platform names it, and with every link along it resolved.
    /// </summary>
    /// <param name="platform">The machine, whose home it is.</param>
    /// <param name="fileSystem">Resolves the links along the home.</param>
    /// <remarks>
    /// Both, because git names a repository by its path with every link resolved: on a machine whose home is
    /// reached through a link - <c>/home</c> linked to <c>/var/home</c> - every path the harness takes from git
    /// is spelt the second way, and a path built from the home itself, or from a directory it was given, the
    /// first. A home where its links lead cannot be told - one that leads round to itself, or could not be read or
    /// followed, or leads past a place the walk cannot see past (<see cref="UntoldPathException"/>) - is written as the
    /// platform names it, saying why (<see cref="Unfollowed"/>), never raised: everything a command says is written
    /// through this, its failure line among them, so it is built whatever the home is. One that is not a whole
    /// path is never resolved: made whole against wherever this process happens to be, it would name that
    /// directory as the home.
    /// </remarks>
    public static HomeShorthand Of(IHostPlatform platform, IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(fileSystem);

        var home = platform.HomeDirectory;
        var homes = new List<string> { home };
        string? unfollowed = null;

        if (!string.IsNullOrEmpty(home) && PlatformPaths.IsAbsoluteOn(home, platform.PlatformKey))
        {
            try
            {
                homes.Add(fileSystem.ResolveLinks(home));
            }
            catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex) || ex is ArgumentException)
            {
                // Written as the platform names it: a link nobody may read is still where the home is.
                unfollowed = ex.Message;
            }
        }

        return For(homes, platform.PlatformKey, unfollowed);
    }

    /// <summary>
    /// This machine's home, as <see cref="Of(IHostPlatform, IFileSystem)"/> takes it, where the machine is one
    /// this build runs on; <see cref="None"/> where it is not.
    /// </summary>
    /// <param name="platform">Tells which machine this is, which throws on one this build does not run on.</param>
    /// <param name="fileSystem">Resolves the links along the home.</param>
    /// <remarks>
    /// Such a machine refuses every request, and says why in its failure line. The line is written through the
    /// output this shorthand is part of, so a shorthand that refused to exist took the reason with it, and the
    /// machine that asked quoted a stack trace instead.
    /// </remarks>
    public static HomeShorthand Of(Func<IHostPlatform> platform, IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(platform);

        IHostPlatform machine;

        try
        {
            machine = platform();
        }
        catch (PlatformNotSupportedException)
        {
            return None;
        }

        return Of(machine, fileSystem);
    }

    /// <summary>
    /// <paramref name="homes"/>, each a spelling of one home directory, on a machine of
    /// <paramref name="platformKey"/>.
    /// </summary>
    /// <param name="homes">
    /// The home's spellings. One that is empty, is not absolute on that platform, or is a filesystem's root - on
    /// Windows in any spelling it reads as whole, a share's or by a device's prefix too, or one from a root its text
    /// cannot place, which may be one (<see cref="PlatformPaths.MayNameAWindowsRoot"/>) - is left out: shortening it
    /// would rewrite text that names no home, or every path there is.
    /// </param>
    /// <param name="platformKey">
    /// The platform the home is on, which decides how its text is read (see <see cref="PlatformPaths"/>): on
    /// Windows either separator, and case ignored; elsewhere <c>/</c> alone, and case kept.
    /// </param>
    public static HomeShorthand For(IEnumerable<string?> homes, string? platformKey) => For(homes, platformKey, unfollowed: null);

    /// <summary>As <see cref="For(IEnumerable{string?}, string?)"/>, with why where the links along the home lead could not be told (<see cref="Unfollowed"/>).</summary>
    private static HomeShorthand For(IEnumerable<string?> homes, string? platformKey, string? unfollowed)
    {
        ArgumentNullException.ThrowIfNull(homes);

        var windows = PlatformNames.Same(platformKey, PlatformNames.Windows);

        var usable = homes
            .OfType<string>()
            .Where(home => PlatformPaths.IsAbsoluteOn(home, platformKey))
            .Select(home => home.TrimEnd(windows ? WindowsSeparators : Separators))
            .Where(home => home.Length > 0 && !(windows && PlatformPaths.MayNameAWindowsRoot(home)))
            .Distinct(windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .OrderByDescending(home => home.Length)
            .ToList();

        return usable.Count == 0 ? None : new HomeShorthand(usable, windows) { Unfollowed = unfollowed };
    }

    /// <summary>
    /// <paramref name="text"/> with the home written as <c>~</c> wherever it stands as a whole path segment,
    /// and everything else as it was.
    /// </summary>
    /// <param name="text">A path, or a line naming any number of them.</param>
    public string Shown(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (_homes.Count == 0)
        {
            return text;
        }

        StringBuilder? shown = null;
        var copied = 0;

        for (var index = 0; index < text.Length; index++)
        {
            if (HomeAt(text, index) is not { } length)
            {
                continue;
            }

            shown ??= new StringBuilder(text.Length);
            shown.Append(text, copied, index - copied).Append('~');
            copied = index + length;
            index = copied - 1;
        }

        return shown is null ? text : shown.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>
    /// The length of the home as <paramref name="text"/> spells it from <paramref name="index"/> on, where it
    /// stands there as a whole path segment; <see langword="null"/> where it does not.
    /// </summary>
    private int? HomeAt(string text, int index)
    {
        if (index > 0 && (IsSeparator(text[index - 1]) || ContinuesAName(text[index - 1])))
        {
            return null;
        }

        foreach (var home in _homes)
        {
            var end = index + home.Length;

            if (end <= text.Length
                && Spells(text, index, home)
                && (end == text.Length || IsSeparator(text[end]) || !(ContinuesAName(text[end]) || text[end] == ' ')))
            {
                return home.Length;
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="text"/> spells <paramref name="home"/> from <paramref name="index"/> on.</summary>
    private bool Spells(string text, int index, string home)
    {
        for (var offset = 0; offset < home.Length; offset++)
        {
            var written = text[index + offset];
            var expected = home[offset];

            var same = _windows
                ? (IsSeparator(written) && IsSeparator(expected)) || char.ToUpperInvariant(written) == char.ToUpperInvariant(expected)
                : written == expected;

            if (!same)
            {
                return false;
            }
        }

        return true;
    }

    private bool IsSeparator(char character) => character == '/' || (_windows && character == '\\');

    /// <summary>
    /// Whether <paramref name="character"/> can be part of the name of a directory it stands beside. A
    /// backslash is, where it is no separator: a file name elsewhere may hold one.
    /// </summary>
    private bool ContinuesAName(char character)
        => char.IsLetterOrDigit(character) || NameCharacters.Contains(character, StringComparison.Ordinal) || (!_windows && character == '\\');
}
