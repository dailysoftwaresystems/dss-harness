// Writes the table of how Unicode's characters fold that DssHarness.Core embeds (UnicodeFolding), from
// three files of the Unicode Character Database, downloaded by hand and never committed:
//
//     dotnet run .github/scripts/unicode-folding.cs <ucd>/UnicodeData.txt <ucd>/CaseFolding.txt <ucd>/DerivedCoreProperties.txt <version> src/DssHarness.Core/FileSystem/unicode-folding.bin
//
// A check that refuses keys a name by Unicode's compatibility caseless match - a name decomposed
// canonically, folded in full, decomposed for compatibility, folded and decomposed again - with every
// default-ignorable code point left out, so two names any file system takes for one have one key. .NET
// holds no folding to ask, and under invariant globalization normalizes nothing and loads no ICU, whose
// data would be whichever Unicode version the machine carries. So the data is read from the files once,
// here, and the table is committed: a name has the same key on every machine, and a newer Unicode is
// taken by generating the table again from its files. They are
// https://www.unicode.org/Public/<version>/ucd/UnicodeData.txt, CaseFolding.txt and
// DerivedCoreProperties.txt, each under the Unicode License v3, whose text and copyright line
// THIRD-PARTY-NOTICES carries beside the data this table is made of. What the key makes coarser
// than Unicode's folding - a dotless i, the Georgian scripts, an iota among marks - is the reader's, never
// the table's: the table is the database's data as the database gives it.
//
// What the table holds, in order, every number an LEB128 varint and each list after its count: the magic
// DSUF and the format byte 1; the version, as its length and its ASCII bytes; the canonical class of each
// code point whose class is not 0 and that is not default-ignorable, by code point, each as the
// difference from the one before and the class as a byte; the canonical decomposition of each code point
// that has one, whole - decomposed again until nothing in it decomposes - the same way, each with how
// many code points it is and each of them; what folding each code point with no canonical decomposition in
// full (CaseFolding's C and F mappings) and decomposing that for compatibility, whole, makes of it, where
// that is not itself, the same way; and the default-ignorable code points (DerivedCoreProperties'
// Default_Ignorable_Code_Point) as ranges in order, the ranges that meet joined, each as its first's
// distance from the end of the one before and its length less one. A Hangul syllable is decomposed by
// Unicode's arithmetic, where any decomposition meets one, and never held; a default-ignorable code point
// is held in none of the mappings, as the key leaves it out before it would map it.
//
// A line the files should never hold refuses the whole table, naming it.

using System.Text;

if (args.Length != 5)
{
    return Fail("usage: unicode-folding <UnicodeData.txt> <CaseFolding.txt> <DerivedCoreProperties.txt> <version> <out.bin>");
}

var (dataFile, foldingFile, propertiesFile, version, outputFile) = (args[0], args[1], args[2], args[3], args[4]);
const int last = 0x10FFFF;

// The version the table is labelled with is the one two of the files say of themselves - the first lines
// of CaseFolding.txt and DerivedCoreProperties.txt - so a table is never labelled with a version those two
// are not; UnicodeData.txt says none, so its version is the word of whoever runs this.
var foldingLines = Read(foldingFile);
var propertyLines = Read(propertiesFile);

if (foldingLines.Length == 0 || !foldingLines[0].Equals($"# CaseFolding-{version}.txt", StringComparison.Ordinal))
{
    return Fail($"the first line of {foldingFile} is not '# CaseFolding-{version}.txt': the version given is not the one the files are");
}

if (propertyLines.Length == 0 || !propertyLines[0].Equals($"# DerivedCoreProperties-{version}.txt", StringComparison.Ordinal))
{
    return Fail($"the first line of {propertiesFile} is not '# DerivedCoreProperties-{version}.txt': the version given is not the one the files are");
}

// UnicodeData.txt holds one line a code point, in its order: its canonical class in the fourth field and
// its decomposition in the sixth - code points alone for a canonical one, after a <tag> for one of
// compatibility. A range's First and Last lines hold neither, as no code point of a range has either.
var classes = new Dictionary<int, int>();
var decompositions = new Dictionary<int, (bool Canonical, int[] Points)>();
var given = new HashSet<int>();
var dataLines = Read(dataFile);

for (var at = 0; at < dataLines.Length; at++)
{
    var number = at + 1;
    var line = dataLines[at];

    // An empty line holds nothing.
    if (line.Length == 0)
    {
        continue;
    }

    var fields = line.Split(';');

    if (fields.Length != 15)
    {
        return Fail($"{dataFile}:{number}: a line of UnicodeData.txt holds 15 fields; this one holds {fields.Length}");
    }

    if (!TryCode(fields[0], out var code))
    {
        return Fail($"{dataFile}:{number}: '{fields[0]}' is no code point: up to six hexadecimal digits, none greater than 10FFFF");
    }

    // Each code point is given once: a second line of one would say another class or decomposition of it.
    if (!given.Add(code))
    {
        return Fail($"{dataFile}:{number}: {code:X} is given twice");
    }

    if (!int.TryParse(fields[3], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var @class) || @class > 254)
    {
        return Fail($"{dataFile}:{number}: '{fields[3]}' is no canonical class: a number from 0 to 254");
    }

    if (@class != 0)
    {
        classes.Add(code, @class);
    }

    if (fields[5].Length == 0)
    {
        continue;
    }

    var parts = fields[5].Split(' ');
    var canonical = !parts[0].StartsWith('<');

    if (!canonical && !parts[0].EndsWith('>'))
    {
        return Fail($"{dataFile}:{number}: '{fields[5]}' is no decomposition: a <tag> it begins with is not closed");
    }

    var points = new List<int>();

    foreach (var part in canonical ? parts : parts[1..])
    {
        if (!TryCode(part, out var point))
        {
            return Fail($"{dataFile}:{number}: '{fields[5]}' is no decomposition: '{part}' is no code point");
        }

        points.Add(point);
    }

    if (points.Count == 0)
    {
        return Fail($"{dataFile}:{number}: '{fields[5]}' decomposes to nothing");
    }

    decompositions.Add(code, (canonical, [.. points]));
}

// CaseFolding.txt holds one line a mapping: a code point, its status and what it folds to. The full
// folding is its common (C) and full (F) mappings; the simple (S) and Turkic (T) ones are not read.
var folds = new Dictionary<int, int[]>();

for (var at = 1; at < foldingLines.Length; at++)
{
    var number = at + 1;
    var line = foldingLines[at];

    if (line.Length == 0 || line.StartsWith('#'))
    {
        continue;
    }

    var fields = line.Split(';');

    if (fields.Length != 4 || !TryCode(fields[0].Trim(), out var code))
    {
        return Fail($"{foldingFile}:{number}: '{line}' is no mapping: a code point, a status, what it folds to and a comment");
    }

    var status = fields[1].Trim();

    if (status is not ("C" or "F" or "S" or "T"))
    {
        return Fail($"{foldingFile}:{number}: '{status}' is no status: C, F, S or T");
    }

    if (status is "S" or "T")
    {
        continue;
    }

    var points = new List<int>();

    foreach (var part in fields[2].Trim().Split(' '))
    {
        if (!TryCode(part, out var point))
        {
            return Fail($"{foldingFile}:{number}: '{part}' is no code point");
        }

        points.Add(point);
    }

    if (!folds.TryAdd(code, [.. points]))
    {
        return Fail($"{foldingFile}:{number}: {code:X} is folded a second time by C or F");
    }
}

// DerivedCoreProperties.txt holds one line a code point or a range, with the property it has.
var ignorable = new List<(int First, int Last)>();

for (var at = 1; at < propertyLines.Length; at++)
{
    var number = at + 1;
    var line = propertyLines[at];
    var comment = line.IndexOf('#');
    var data = (comment >= 0 ? line[..comment] : line).Trim();

    if (data.Length == 0)
    {
        continue;
    }

    var fields = data.Split(';');

    if (fields.Length < 2)
    {
        return Fail($"{propertiesFile}:{number}: '{line}' names no property");
    }

    if (!fields[1].Trim().Equals("Default_Ignorable_Code_Point", StringComparison.Ordinal))
    {
        continue;
    }

    var range = fields[0].Trim().Split("..");

    if (range.Length > 2 || !TryCode(range[0], out var first) || !TryCode(range[^1], out var end) || end < first)
    {
        return Fail($"{propertiesFile}:{number}: '{fields[0].Trim()}' is no code point and no range of them");
    }

    ignorable.Add((first, end));
}

if (ignorable.Count == 0)
{
    return Fail($"{propertiesFile} names no default-ignorable code point");
}

ignorable.Sort();
var joined = new List<(int First, int Last)>();

foreach (var range in ignorable)
{
    if (joined.Count > 0 && range.First <= joined[^1].Last + 1)
    {
        joined[^1] = (joined[^1].First, Math.Max(joined[^1].Last, range.Last));
    }
    else
    {
        joined.Add(range);
    }
}

bool IsIgnorable(int point) => joined.Exists(range => point >= range.First && point <= range.Last);

// Every code point the key may meet, in order: each but a surrogate's half, a default-ignorable one and a
// Hangul syllable, which the reader decomposes by Unicode's arithmetic.
var canonicals = new List<(int Point, List<int> Parts)>();
var mappings = new List<(int Point, List<int> Parts)>();

for (var point = 0; point <= last; point++)
{
    if (point is >= 0xD800 and <= 0xDFFF || IsIgnorable(point) || Syllable(point) is not null)
    {
        continue;
    }

    var decomposed = Whole(point, compatibility: false);

    if (decomposed is not [var alone] || alone != point)
    {
        canonicals.Add((point, decomposed));
        continue;
    }

    var made = new List<int>();

    foreach (var folded in folds.TryGetValue(point, out var fold) ? fold : [point])
    {
        made.AddRange(Whole(folded, compatibility: true));
    }

    if (made is not [var same] || same != point)
    {
        mappings.Add((point, made));
    }
}

var bytes = new List<byte>(1 << 16);
bytes.AddRange("DSUF"u8);
bytes.Add(1);
Text(version);
var held = classes.Where(entry => !IsIgnorable(entry.Key)).OrderBy(entry => entry.Key).ToList();
Number(held.Count);
var previous = 0;

foreach (var (point, @class) in held)
{
    Number(point - previous);
    bytes.Add((byte)@class);
    previous = point;
}

Mappings(canonicals);
Mappings(mappings);
Number(joined.Count);
var ended = 0;

foreach (var (first, end) in joined)
{
    Number(first - ended);
    Number(end - first);
    ended = end + 1;
}

try
{
    File.WriteAllBytes(outputFile, [.. bytes]);
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
{
    return Fail($"cannot write {outputFile}: {ex.Message}");
}

Console.WriteLine($"Unicode {version}: {held.Count} classes, {canonicals.Count} canonical decompositions, {mappings.Count} foldings, {joined.Sum(range => range.Last - range.First + 1)} default-ignorable code points in {joined.Count} ranges; {bytes.Count} bytes into {outputFile}");
return 0;

// The Hangul syllable's decomposition by Unicode's arithmetic - its leading consonant, its vowel, and its
// trailing consonant where it has one - or none where the code point is no syllable.
List<int>? Syllable(int point)
{
    var syllable = point - 0xAC00;

    if (syllable is < 0 or >= 11172)
    {
        return null;
    }

    var parts = new List<int> { 0x1100 + (syllable / 588), 0x1161 + (syllable % 588 / 28) };

    if (syllable % 28 != 0)
    {
        parts.Add(0x11A7 + (syllable % 28));
    }

    return parts;
}

// The code point decomposed whole: canonically alone, or for compatibility too; itself where it does not decompose.
List<int> Whole(int point, bool compatibility)
{
    if (Syllable(point) is { } syllable)
    {
        return syllable;
    }

    if (!decompositions.TryGetValue(point, out var decomposition) || (!decomposition.Canonical && !compatibility))
    {
        return [point];
    }

    var whole = new List<int>();

    foreach (var part in decomposition.Points)
    {
        whole.AddRange(Whole(part, compatibility));
    }

    return whole;
}

void Mappings(List<(int Point, List<int> Parts)> entries)
{
    Number(entries.Count);
    var before = 0;

    foreach (var (point, parts) in entries)
    {
        Number(point - before);
        Number(parts.Count);

        foreach (var part in parts)
        {
            Number(part);
        }

        before = point;
    }
}

string[] Read(string path)
{
    try
    {
        return File.ReadAllLines(path, Encoding.UTF8);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        // Reported as an annotation like every other failure here, rather than as an unhandled
        // exception whose stack trace buries the cause.
        Fail($"cannot read {path}: {ex.Message}");
        throw;
    }
}

bool TryCode(string field, out int code)
{
    code = 0;

    if (field.Length is 0 or > 6)
    {
        return false;
    }

    foreach (var digit in field)
    {
        if (!char.IsAsciiHexDigit(digit))
        {
            return false;
        }

        code = (code * 16) + (char.IsAsciiDigit(digit) ? digit - '0' : (digit | 0x20) - 'a' + 10);
    }

    return code <= last;
}

void Number(int value)
{
    // A negative number is a defect of this program, never of the files: it is not written as the
    // five bytes its bits would take.
    if (value < 0)
    {
        throw new InvalidOperationException($"a negative number in the table: {value}");
    }

    var rest = (uint)value;

    do
    {
        var low = (byte)(rest & 0x7F);
        rest >>= 7;
        bytes.Add(rest > 0 ? (byte)(low | 0x80) : low);
    }
    while (rest > 0);
}

void Text(string text)
{
    Number(text.Length);
    bytes.AddRange(Encoding.ASCII.GetBytes(text));
}

int Fail(string message)
{
    Console.Error.WriteLine($"::error::{message}");
    Environment.Exit(1);
    return 1;
}
