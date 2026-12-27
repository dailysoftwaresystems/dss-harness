namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Whether a version of TypeScript is in a range as TypeScript's own
/// <c>VersionRange.tryParse</c> and <c>test</c> read one (<c>src/compiler/semver.ts</c>): the text, trimmed, split at each
/// <c>||</c> into alternatives, an empty one passed over and none at all holding every version - one of blanks alone is none
/// it can read, so the whole is none; an alternative
/// <c>a - b</c> a hyphen range, else split at its blanks into comparators, each an operator (<c>~</c>, <c>^</c>, <c>&lt;</c>,
/// <c>&lt;=</c>, <c>&gt;</c>, <c>&gt;=</c>, <c>=</c> or none) before a partial version - a major, then a minor, then a
/// patch, each <c>x</c>, <c>X</c>, <c>*</c> or a number with no leading zero, a prerelease and a build after a patch
/// alone - every comparator of one alternative holding. A text it cannot read holds no version, nor does one whose
/// prerelease or build its <c>Version</c> refuses (it throws there). What the versioned <c>types@</c> conditions of a
/// package's <c>exports</c> are read by (<c>src/compiler/moduleNameResolver.ts</c>, <c>isApplicableVersionedTypesKey</c>),
/// and the ranges of its <c>typesVersions</c> (<c>getPackageJsonTypesVersionsPaths</c>).
/// Each bound is TypeScript's own, less what can make no difference against a release of a major above 0: the prerelease <c>0</c> a bound made of a
/// partial version is given, which could only tell a prerelease from it, and the upper bound of a <c>^</c> range
/// of a 0 major below 1.0.0, which excludes every such release as 1.0.0 does.
/// </summary>
internal static class TypeScriptVersionRange
{
    /// <summary>What a number longer than any a <see langword="long"/> holds is read as: one above every version's part, as JavaScript's <c>parseInt</c> reads it above any of them.</summary>
    private const long Huge = 1_000_000_000_000_000_000;

    /// <summary>One bound of a range: its operator and the version it compares with, whether that has a prerelease.</summary>
    private readonly record struct Bound(string Operator, long Major, long Minor, long Patch, bool Prerelease)
    {
        /// <summary>Whether <paramref name="release"/> meets it - a version with no prerelease after any of the same three numbers with one.</summary>
        public bool Holds(Version release)
        {
            var order = release.Major != Major ? ((long)release.Major).CompareTo(Major)
                : release.Minor != Minor ? ((long)release.Minor).CompareTo(Minor)
                : release.Build != Patch ? ((long)release.Build).CompareTo(Patch)
                : Prerelease ? 1 : 0;

            return Operator switch
            {
                "<" => order < 0,
                "<=" => order <= 0,
                ">" => order > 0,
                ">=" => order >= 0,
                _ => order == 0,
            };
        }
    }

    /// <summary>A partial version as <c>parsePartial</c> reads it: each of its three parts as written - an absent one a wildcard - and its numbers, a wildcard's and every one after it 0.</summary>
    private readonly record struct Partial(string MajorText, string MinorText, string PatchText, long Major, long Minor, long Patch, bool Prerelease)
    {
        public bool MajorWild => Wild(MajorText);

        public bool MinorWild => Wild(MinorText);

        public bool PatchWild => Wild(PatchText);

        /// <summary>The bound of <paramref name="operator"/> at this version, its prerelease as written.</summary>
        public Bound At(string @operator) => new(@operator, Major, Minor, Patch, Prerelease);

        /// <summary>The bound of <paramref name="operator"/> at the version that increments the major (<paramref name="minor"/> false) or the minor, each part after it 0.</summary>
        public Bound Incremented(string @operator, bool minor)
            => minor ? new(@operator, Major, Minor + 1, 0, Prerelease: false) : new(@operator, Major + 1, 0, 0, Prerelease: false);
    }

    /// <summary>Whether <paramref name="release"/> of TypeScript is in <paramref name="range"/>, as TypeScript reads the range.</summary>
    /// <param name="range">The range, as a package writes it.</param>
    /// <param name="release">The release, by its three numbers.</param>
    public static bool Holds(string range, Version release)
    {
        ArgumentNullException.ThrowIfNull(range);
        ArgumentNullException.ThrowIfNull(release);

        var alternatives = range.Trim().Split("||").Where(alternative => alternative.Length > 0).Select(alternative => alternative.Trim()).ToList();

        if (alternatives.Count == 0)
        {
            return true;
        }

        var any = false;

        // Every alternative is read, as parseRange reads each before any is tested: one it cannot read makes the whole none.
        foreach (var alternative in alternatives)
        {
            if (Bounds(alternative) is not { } bounds)
            {
                return false;
            }

            any |= bounds.All(bound => bound.Holds(release));
        }

        return any;
    }

    /// <summary>The bounds of one alternative; <see langword="null"/> where it cannot be read.</summary>
    private static List<Bound>? Bounds(string alternative)
    {
        if (alternative.Length == 0)
        {
            return null;
        }

        var bounds = new List<Bound>();

        // hyphenRegExp: one token, blanks, a -, blanks, one token - the whole alternative.
        var words = alternative.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        if (words is [var left, "-", var right])
        {
            if (Read(left) is not { } low || Read(right) is not { } high)
            {
                return null;
            }

            if (!low.MajorWild)
            {
                bounds.Add(low.At(">="));
            }

            if (!high.MajorWild)
            {
                bounds.Add(high.MinorWild ? high.Incremented("<", minor: false) : high.PatchWild ? high.Incremented("<", minor: true) : high.At("<="));
            }

            return bounds;
        }

        foreach (var word in words)
        {
            // rangeRegExp: an operator - <= and >= before < and > - blanks, then one token.
            var @operator = word.StartsWith("<=", StringComparison.Ordinal) || word.StartsWith(">=", StringComparison.Ordinal) ? word[..2]
                : "~^<>=".Contains(word[0], StringComparison.Ordinal) ? word[..1]
                : string.Empty;

            if (Read(word[@operator.Length..]) is not { } partial)
            {
                return null;
            }

            if (partial.MajorWild)
            {
                // A wildcard's < or > holds no version (< 0.0.0-0); any other bound of it every one.
                if (@operator is "<" or ">")
                {
                    bounds.Add(new Bound("<", 0, 0, 0, Prerelease: false));
                }

                continue;
            }

            switch (@operator)
            {
                case "~":
                    bounds.Add(partial.At(">="));
                    bounds.Add(partial.Incremented("<", minor: !partial.MinorWild));
                    break;
                case "^":
                    bounds.Add(partial.At(">="));
                    bounds.Add(partial.Incremented("<", minor: false));
                    break;
                case "<" or ">=":
                    bounds.Add(partial.At(@operator));
                    break;
                case "<=" or ">":
                    var made = @operator == "<=" ? "<" : ">=";
                    bounds.Add(partial.MinorWild ? partial.Incremented(made, minor: false) : partial.PatchWild ? partial.Incremented(made, minor: true) : partial.At(@operator));
                    break;
                default:
                    if (partial.MinorWild || partial.PatchWild)
                    {
                        bounds.Add(partial.At(">="));
                        bounds.Add(partial.Incremented("<", minor: !partial.MinorWild));
                    }
                    else
                    {
                        bounds.Add(partial.At("="));
                    }

                    break;
            }
        }

        return bounds;
    }

    /// <summary>
    /// The partial version <paramref name="text"/> is, as partialRegExp reads it and the Version made of it takes it;
    /// <see langword="null"/> where it is none - any text rangeRegExp and hyphenRegExp take no token for among them.
    /// </summary>
    private static Partial? Read(string text)
    {
        // A build after a +, then a prerelease after the first -, each after a patch alone.
        var plus = text.IndexOf('+', StringComparison.Ordinal);
        var build = plus < 0 ? null : text[(plus + 1)..];
        var head = plus < 0 ? text : text[..plus];
        var dash = head.IndexOf('-', StringComparison.Ordinal);
        var prerelease = dash < 0 ? null : head[(dash + 1)..];
        var parts = (dash < 0 ? head : head[..dash]).Split('.');

        if (parts.Length > 3 || !parts.All(Part) || ((prerelease is not null || build is not null) && parts.Length < 3))
        {
            return null;
        }

        if ((prerelease is not null && !Identifiers(prerelease, numbered: true)) || (build is not null && !Identifiers(build, numbered: false)))
        {
            return null;
        }

        var (major, minor, patch) = (parts[0], parts.Length > 1 ? parts[1] : "*", parts.Length > 2 ? parts[2] : "*");
        var majorNumber = Wild(major) ? 0 : Number(major);
        var minorNumber = Wild(major) || Wild(minor) ? 0 : Number(minor);
        var patchNumber = Wild(major) || Wild(minor) || Wild(patch) ? 0 : Number(patch);

        return new Partial(major, minor, patch, majorNumber, minorNumber, patchNumber, prerelease is not null);
    }

    /// <summary>Whether <paramref name="part"/> is one part partialRegExp takes: <c>x</c>, <c>X</c>, <c>*</c>, <c>0</c>, or a number with no leading zero.</summary>
    private static bool Part(string part) => Wild(part) || part == "0" || (part.Length > 0 && part[0] is >= '1' and <= '9' && part.All(char.IsAsciiDigit));

    /// <summary>The number the digits <paramref name="digits"/> are, any too long for a <see langword="long"/> read as <see cref="Huge"/>.</summary>
    private static long Number(string digits)
        => digits.Length >= 19 ? Huge : long.Parse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Whether <paramref name="text"/> is the prerelease or the build the Version takes (prereleaseRegExp, buildRegExp):
    /// identifiers joined by dots, a build's each of letters, digits and <c>-</c>, one at least; a prerelease's each
    /// <c>0</c>, a number with no leading zero, or a letter or <c>-</c> before letters, digits and <c>-</c>.
    /// </summary>
    private static bool Identifiers(string text, bool numbered)
        => text.Split('.').All(identifier => identifier.Length > 0
            && identifier.All(character => char.IsAsciiLetterOrDigit(character) || character == '-')
            && (!numbered || identifier == "0" || (identifier[0] is >= '1' and <= '9' && identifier.All(char.IsAsciiDigit)) || char.IsAsciiLetter(identifier[0]) || identifier[0] == '-'));

    /// <summary>Whether a part is a wildcard: <c>x</c>, <c>X</c> or <c>*</c>.</summary>
    private static bool Wild(string part) => part is "x" or "X" or "*";
}
