using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Build;

/// <summary>
/// A path an option names - where a test application writes a report, and a file it reads, a configuration, run settings
/// or response file - as the targets file says it: never the value it is given - a value may be a secret, and a record
/// lies in the build directory - but, in its place, a digest of the path the value names, keyed by a key of the witness's
/// own that no file holds (<see cref="MSBuildWitness.DigestKey"/>). The harness never reads a digest
/// back: it only asks whether a path it knows - a file the leg's results read after the run, a directory a process was
/// given - is the one a digest was made of (<see cref="Names(string, string, bool)"/>), and whether two digests name one
/// path. The form a digest is made of: of a file the application reads, the file whole from where it starts (MSBuild's
/// <c>NormalizePath</c>), which the harness finds by the digest of each file of the tree it walks; of a results
/// directory, the directory whole from where the application starts,
/// with a separator after it (MSBuild's <c>NormalizeDirectory</c>); of a file's name, that name whole from the witness's
/// directory, which stands in for the directory the report is written under, so the names two projects give compare
/// whatever directory each starts in (MSBuild's <c>NormalizePath</c>); each by SHA-256 of the key and the form as UTF-8,
/// in lower-case hexadecimal, as MSBuild's <c>StableStringHash</c> makes it, of the form as it is and of it in upper case.
/// </summary>
/// <param name="Kind">
/// What the value was: a whole path (<see cref="WholeKind"/>), which names its file wherever the report would be written;
/// one that is not (<see cref="PartKind"/>); or a run settings file of the old kinds, which VSTest never reads as one
/// (<see cref="LegacyKind"/>).
/// </param>
/// <param name="Exact">The digest of the form as it is.</param>
/// <param name="Upper">The digest of the form in upper case: what a file system that compares names in any case is asked by.</param>
internal sealed record ReportDigest(string Kind, string Exact, string Upper)
{
    /// <summary>What a value said as a digest begins with, which no path or option the platform reads begins with.</summary>
    public const string Mark = "#";

    /// <summary>The kind of a value that was a whole path.</summary>
    public const string WholeKind = "w";

    /// <summary>The kind of a value that was not.</summary>
    public const string PartKind = "r";

    /// <summary>The kind of a run settings file of the old kinds, by its extension, which is all of it that is said.</summary>
    public const string LegacyKind = "l";

    /// <summary>Whether the value was a whole path: every kind but <see cref="PartKind"/>.</summary>
    public bool Whole => Kind != PartKind;

    /// <summary>Whether it is a run settings file of the old kinds (<see cref="LegacyKind"/>).</summary>
    public bool Legacy => Kind == LegacyKind;

    /// <summary>What stands between the two digests.</summary>
    public const string Apart = ".";

    /// <summary>
    /// The text MSBuild makes a digest of, under the witness's key and as it makes every other, beside its version in each
    /// record, for the harness to make one of too and compare (<see cref="MSBuildWitness.DigestsSince"/>): where the two are
    /// one, as it is and in upper case, MSBuild makes its digests as <see cref="Hash"/> does - SHA-256 of the key and the form
    /// as UTF-8, in lower-case hexadecimal - and upper-cases as .NET's invariant culture does, so each of its digests is
    /// believed; where they are not, none is. It holds a character of each length UTF-8 gives one and letters of both cases,
    /// and nothing MSBuild reads as its own in a property function or an XML file, nor anything one system holds in a form
    /// another does not, such as a separator of paths but the one every system takes.
    /// </summary>
    public const string Calibration = "Calibration/dssharness é ω 中 \U0001F600";

    /// <summary>How long each digest is: SHA-256 in hexadecimal, as the one owner of a digest's shape spells one.</summary>
    private const int Length = FileContentHash.Length;

    /// <summary>
    /// A value said as a digest, as a pattern that matches it within what a record says: what <see cref="Of"/> reads as one,
    /// each half the pattern of a digest's one owner (<see cref="FileContentHash.Pattern"/>). No character of its mark,
    /// kinds or separator is one a pattern reads as its own but the dot, which is escaped.
    /// </summary>
    public static string Pattern => $"{Mark}[{WholeKind}{PartKind}{LegacyKind}]{FileContentHash.Pattern}[{Apart}]{FileContentHash.Pattern}";

    /// <summary>The digest <paramref name="value"/>, a value the targets file said, is; <see langword="null"/> where it is none.</summary>
    /// <param name="value">A value, as the record holds it.</param>
    public static ReportDigest? Of(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (value.Length != Mark.Length + 1 + Length + Apart.Length + Length
            || !value.StartsWith(Mark, StringComparison.Ordinal)
            || value[Mark.Length].ToString() is not (WholeKind or PartKind or LegacyKind)
            || value.Substring(Mark.Length + 1 + Length, Apart.Length) != Apart)
        {
            return null;
        }

        var exact = value.Substring(Mark.Length + 1, Length);
        var upper = value[^Length..];

        return FileContentHash.Spells(exact) && FileContentHash.Spells(upper)
            ? new ReportDigest(value[Mark.Length].ToString(), exact, upper)
            : null;
    }

    /// <summary>The digest of <paramref name="form"/> under <paramref name="key"/>, as the targets file makes one.</summary>
    /// <param name="key">The witness's key.</param>
    /// <param name="form">The form.</param>
    public static string Hash(string key, string form)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(form);

        return FileContentHash.OfText(key + form);
    }

    /// <summary>
    /// Whether this was made of <paramref name="form"/> under <paramref name="key"/>: as it is, or in upper case where
    /// <paramref name="anyCase"/> - where the file system the path is on compares names so.
    /// </summary>
    /// <param name="key">The witness's key.</param>
    /// <param name="form">The form a path is asked by: <see cref="DirectoryForm"/> or <see cref="NameForm"/>.</param>
    /// <param name="anyCase">Whether names are compared in any case there.</param>
    public bool Names(string key, string form, bool anyCase)
        => anyCase ? Upper == Hash(key, form.ToUpperInvariant()) : Exact == Hash(key, form);

    /// <summary>The digest a path is asked by: of its form in upper case where <paramref name="anyCase"/>, else as it is.</summary>
    /// <param name="anyCase">Whether names are compared in any case there.</param>
    public string In(bool anyCase) => anyCase ? Upper : Exact;

    /// <summary>Whether this and <paramref name="other"/> name one path, compared as <paramref name="anyCase"/> says.</summary>
    /// <param name="other">Another digest, under the same key.</param>
    /// <param name="anyCase">Whether names are compared in any case there.</param>
    public bool IsOf(ReportDigest other, bool anyCase)
    {
        ArgumentNullException.ThrowIfNull(other);

        return anyCase ? Upper == other.Upper : Exact == other.Exact;
    }

    /// <summary>The form a directory is asked by: whole, with a separator after it, as MSBuild's <c>NormalizeDirectory</c> makes it.</summary>
    /// <param name="directory">The directory, whole.</param>
    public static string DirectoryForm(string directory)
    {
        var whole = Path.GetFullPath(directory);

        return Path.EndsInDirectorySeparator(whole) ? whole : whole + Path.DirectorySeparatorChar;
    }

    /// <summary>
    /// The form a file is asked by, as a value that named it is made: a whole one as it is; one under <paramref name="under"/>
    /// by its path from there, whole from <paramref name="standIn"/>, as MSBuild's <c>NormalizePath</c> makes it.
    /// </summary>
    /// <param name="file">The file, whole.</param>
    /// <param name="under">The directory it was written under; <see langword="null"/> for a whole name.</param>
    /// <param name="standIn">What stands in for that directory: the witness's own.</param>
    public static string NameForm(string file, string? under, string standIn)
        => under is null ? Path.GetFullPath(file) : Path.GetFullPath(Path.GetRelativePath(under, file), DirectoryForm(standIn));
}

/// <summary>What the digests one witness's records hold are asked by (<see cref="ReportDigest"/>).</summary>
/// <param name="Key">The witness's key (<see cref="MSBuildWitness.DigestKey"/>).</param>
/// <param name="StandIn">The witness's directory, which stands in for where a file's name is written under.</param>
internal sealed record ReportDigests(string Key, string StandIn)
{
    /// <summary>
    /// What a form is hashed by under <see cref="Key"/>: <see cref="ReportDigest.Hash"/>, which a test that counts the work
    /// of placing reports wraps.
    /// </summary>
    public Func<string, string, string> Hashing { get; init; } = ReportDigest.Hash;

    /// <summary>The digest a results directory said of <paramref name="directory"/> would be (<see cref="ReportDigest.In"/>).</summary>
    /// <param name="directory">A directory, whole.</param>
    /// <param name="anyCase">Whether names are compared in any case there.</param>
    public string OfDirectory(string directory, bool anyCase) => Hashed(ReportDigest.DirectoryForm(directory), anyCase);

    /// <summary>
    /// The digest a file's name said of <paramref name="file"/> would be (<see cref="ReportDigest.In"/>): a whole name, where
    /// <paramref name="under"/> is <see langword="null"/>, else its path from <paramref name="under"/>.
    /// </summary>
    /// <param name="file">The file, whole.</param>
    /// <param name="under">The directory it is written under, whole; <see langword="null"/> for a whole name.</param>
    /// <param name="anyCase">Whether names are compared in any case there.</param>
    public string OfFile(string file, string? under, bool anyCase) => Hashed(ReportDigest.NameForm(file, under, StandIn), anyCase);

    private string Hashed(string form, bool anyCase) => Hashing(Key, anyCase ? form.ToUpperInvariant() : form);

    /// <summary>Whether <paramref name="digest"/> was made of the directory <paramref name="directory"/>.</summary>
    /// <param name="digest">A results directory's digest.</param>
    /// <param name="directory">A directory, whole.</param>
    /// <param name="anyCase">Whether names are compared in any case there.</param>
    public bool IsDirectory(ReportDigest digest, string directory, bool anyCase)
    {
        ArgumentNullException.ThrowIfNull(digest);

        return digest.In(anyCase) == OfDirectory(directory, anyCase);
    }

    /// <summary>
    /// Whether <paramref name="digest"/>, a file's name, names <paramref name="file"/> written under
    /// <paramref name="under"/>: a whole name the file itself, any other the file's path from there.
    /// </summary>
    /// <param name="digest">A file's name's digest.</param>
    /// <param name="file">The file, whole.</param>
    /// <param name="under">The directory it is written under, whole.</param>
    /// <param name="anyCase">Whether names are compared in any case there.</param>
    public bool IsFile(ReportDigest digest, string file, string under, bool anyCase)
    {
        ArgumentNullException.ThrowIfNull(digest);

        return digest.In(anyCase) == OfFile(file, digest.Whole ? null : under, anyCase);
    }
}
