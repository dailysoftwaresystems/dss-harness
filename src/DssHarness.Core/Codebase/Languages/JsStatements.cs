using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Where the statements of a scan of JavaScript or TypeScript begin and end, as the language ends one with a <c>;</c> or with
/// none: the one owner of it, for what reads the code (<see cref="JsReading"/>) and what tells its tokens
/// (<see cref="JsTokens"/>).
/// </summary>
/// <param name="scan">The code.</param>
/// <param name="typescript">Whether it is TypeScript, whose types the ends are read with.</param>
internal sealed class JsStatements(ScannedText scan, bool typescript)
{
    /// <summary>The words after which a line break does not end a statement: an expression or a declaration goes on.</summary>
    private static readonly HashSet<string> GoesOn = new(StringComparer.Ordinal)
    {
        "in", "of", "instanceof", "typeof", "new", "delete", "void", "await", "yield", "extends", "implements", "as", "satisfies",
        "keyof", "is", "asserts", "case", "export", "import", "default", "async", "else", "do", "try", "finally", "const", "let",
        "var", "function", "class", "interface", "type", "enum", "namespace", "module", "declare", "abstract", "static", "public",
        "private", "protected", "readonly", "override", "get", "set",
    };

    /// <summary>The words that, first on a line, go on with the expression before it.</summary>
    private static readonly HashSet<string> Continuing = new(StringComparer.Ordinal) { "instanceof", "in", "of", "as", "satisfies", "extends", "implements" };

    private readonly ScanTypeArguments? _types = typescript ? JsReading.TsTypes : null;

    /// <summary>Where the statement each token of the scan stands in ends, once one is asked for (<see cref="Ends"/>).</summary>
    private int[]? _ends;

    /// <summary>Whether an <c>import</c> or <c>export</c> statement - <paramref name="word"/> - begins at <paramref name="at"/>: neither a call of <c>import(...)</c>, nor <c>import.meta</c>, nor a key or a member so named.</summary>
    public bool Begins(int at, string word)
    {
        if (!scan.Is(at, word) || JsReading.IsMember(scan, scan.Previous(at)))
        {
            return false;
        }

        var next = scan.Next(at);
        return next < scan.Count && !scan.Is(next, "(") && !scan.Is(next, ".") && !scan.Is(next, ":") && !scan.Is(next, "?.");
    }

    /// <summary>
    /// The index past the statement that begins at <paramref name="at"/>, within <paramref name="end"/>, as JavaScript
    /// ends one: past its <c>;</c> - or its <c>,</c> where <paramref name="commas"/>, as a type's members end - at the
    /// bracket that closes what holds it, or at a line break that ends it, where what is before it may end a statement and
    /// what is after it goes on with none; its groups passed over. Where <paramref name="typed"/> - a type's member, a
    /// field with a type - a list of type arguments is passed over as a group, and a bracket or a parenthesis first on a
    /// line begins another member, as TypeScript reads a type: no type goes on with one after a line break. Past a
    /// member's <c>=</c> neither holds: its value is code.
    /// </summary>
    public int End(int at, int end, bool commas = false, bool typed = false)
    {
        var stop = Math.Min(end, scan.Count);

        // Where nothing but the file's end stops it, its end is found with every other's, however many begin in one.
        if (at < stop && stop == scan.Count && !commas && !typed)
        {
            return Math.Max((_ends ??= Ends())[at], at + 1);
        }

        for (var index = at; index < stop;)
        {
            // A typed member's value is code, as any statement's, a comma in it no member's end: private ok: boolean = this.n < 3,
            // [KEY] = new Map<string, number>().
            typed &= !scan.Is(index, "=");
            commas &= !scan.Is(index, "=");

            var (past, ends) = Past(index, stop, commas, typed);

            if (ends)
            {
                return Math.Max(past, at + 1);
            }

            index = past;
        }

        return stop;
    }

    /// <summary>Where a statement goes on past the token at <paramref name="index"/>, a group whole, as <see cref="End"/> reads one - or, where that token ends it, where it ends.</summary>
    private (int Past, bool Ends) Past(int index, int stop, bool commas, bool typed)
    {
        if (scan.Is(index, ";") || (commas && scan.Is(index, ",")))
        {
            return (index + 1, true);
        }

        if (scan.Is(index, "}") || scan.Is(index, ")") || scan.Is(index, "]"))
        {
            return (index, true);
        }

        var past = scan.Opens(index) ? Math.Min(scan.Bounds(index, stop).Past, stop)
            : typed && scan.Is(index, "<") ? Math.Min(JsReading.Angle(scan, index, stop), stop)
            : index + 1;

        return (past, past >= stop
            || (scan[past].Line > scan[past - 1].EndLine && MayEnd(past - 1) && (!GoesOnAt(past) || (typed && (scan.Is(past, "[") || scan.Is(past, "(") || scan.Is(past, "<"))))));
    }

    /// <summary>For each token of the file, where the statement it stands in ends, in the group it stands in: read from the file's end back, each by the one after it.</summary>
    private int[] Ends()
    {
        var ends = new int[scan.Count];

        for (var at = scan.Count - 1; at >= 0; at--)
        {
            var (past, last) = Past(at, scan.Count, commas: false, typed: false);
            ends[at] = last ? past : ends[past];
        }

        return ends;
    }

    /// <summary>
    /// Whether a statement may end at the token at <paramref name="at"/>: a name but a word an expression goes on after - a
    /// member's name whatever word it spells, TypeScript's <c>void</c>, which ends a type, and <c>as const</c> - a number, a
    /// text, a group's closer, a postfix <c>++</c> or <c>--</c>, a closed list of type arguments.
    /// </summary>
    private bool MayEnd(int at)
    {
        var token = scan[at];

        return token.Kind switch
        {
            ScanTokenKind.Name => !GoesOn.Contains(scan.Text(at)) || JsReading.IsMember(scan, scan.Previous(at)) || (typescript && scan.Is(at, "void"))
                || (scan.Is(at, "const") && scan.Is(scan.Previous(at), "as")),
            ScanTokenKind.Number or ScanTokenKind.Text => true,
            _ => scan.Is(at, ")") || scan.Is(at, "]") || scan.Is(at, "}") || scan.Is(at, "!")
                || ((scan.Is(at, "+") || scan.Is(at, "-")) && scan.Is(scan.Previous(at), scan.Text(at)) && scan[scan.Previous(at)].End == token.Start)
                || (_types is not null && scan.Is(at, ">") && ScanCalls.TypeArgumentsStart(scan, at, _types) is var less and >= 0 && scan.IsName(scan.Previous(less))),
        };
    }

    /// <summary>Whether the token at <paramref name="at"/>, first on its line, goes on with the expression before it: an operator, a member's dot, an argument list, a word such as <c>instanceof</c>.</summary>
    private bool GoesOnAt(int at)
    {
        var token = scan[at];

        if (token.Kind == ScanTokenKind.Name)
        {
            return Continuing.Contains(scan.Text(at));
        }

        if (token.Kind != ScanTokenKind.Punctuation)
        {
            return false;
        }

        if (scan.Is(at, "{"))
        {
            return scan.Is(scan.Previous(at), ")") || scan.Is(scan.Previous(at), "=>");
        }

        return !(scan.Is(at, "!") || scan.Is(at, "~") || scan.Is(at, "@") || scan.Is(at, "#") || scan.Is(at, ";") || scan.Is(at, "}")
            || ((scan.Is(at, "+") || scan.Is(at, "-")) && scan.Is(scan.Next(at), scan.Text(at))));
    }
}
