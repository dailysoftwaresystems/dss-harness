using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>The tokens of JavaScript and TypeScript a change of a file is told by, as <see cref="CodeTokens"/> has every other language's.</summary>
internal static class JsTokens
{
    /// <summary>The words after which JavaScript ends a statement at a line's end: a break there is code.</summary>
    private static readonly HashSet<string> Restricted = new(StringComparer.Ordinal) { "return", "break", "continue", "throw", "yield", "async" };

    /// <summary>Those of a file: an import that binds names, and an export of another file's, none, one made for what loading its file does code as any other.</summary>
    /// <param name="text">The text.</param>
    /// <param name="markup">Whether it may hold JSX.</param>
    /// <param name="typescript">Whether it is TypeScript.</param>
    public static IEnumerable<CodeToken> Of(CodeText text, bool markup, bool typescript = false) => Of(JsLexer.Scan(text, markup).Scan, typescript);

    /// <summary>Those of the script a page's element holds, from <paramref name="start"/> to <paramref name="end"/> of the page's text.</summary>
    /// <param name="text">The page's text.</param>
    /// <param name="start">Where it begins.</param>
    /// <param name="end">Where it ends.</param>
    public static IEnumerable<CodeToken> Embedded(CodeText text, long start, long end) => Of(JsLexer.Scan(text, start, end, text.LineIndex, markup: false).Scan, typescript: false);

    private static IEnumerable<CodeToken> Of(ScannedText scan, bool typescript)
    {
        foreach (var comment in CodeTokens.Comments(scan))
        {
            yield return comment;
        }

        var statements = new JsStatements(scan, typescript);
        var depth = 0;

        for (var at = 0; at < scan.Count; at++)
        {
            // An import that binds names, or an export of another file's, to where its statement ends as the language ends it: what stands past that is code.
            if (depth == 0 && ((statements.Begins(at, "import") && scan[at + 1].Kind != ScanTokenKind.Text) || ExportsFrom(at)))
            {
                for (var end = statements.End(at, scan.Count); at < end; at++)
                {
                    yield return CodeTokens.Token(scan, at) with { Binds = true };
                }

                at--;
                continue;
            }

            depth = scan.Opens(at) ? depth + 1 : depth > 0 && (scan.Is(at, "}") || scan.Is(at, ")") || scan.Is(at, "]")) ? depth - 1 : depth;

            if (at > 0 && scan[at - 1].EndLine < scan[at].Line && (Restricted.Contains(Word(at - 1)) || Steps(at)))
            {
                yield return new CodeToken("\n", scan[at].Line) { Place = scan[at].Start };
            }

            yield return CodeTokens.Token(scan, at);
        }

        // Whether an export begins there of names another file has: export * from './a', export { a } from './a', and a type's.
        bool ExportsFrom(int at)
        {
            if (!statements.Begins(at, "export"))
            {
                return false;
            }

            var next = scan.Next(at);
            next = scan.Is(next, "type") ? scan.Next(next) : next;
            return scan.Is(next, "*") || (scan.Is(next, "{") && scan.Is(scan.Past(next), "from"));
        }

        // A ++ or a -- first on a line is the next name's: each of its signs is a token of its own.
        bool Steps(int at) => (scan.Is(at, "+") || scan.Is(at, "-")) && scan.Is(at + 1, scan.Text(at)) && scan[at + 1].Start == scan[at].End;

        string Word(int at) => scan[at].Kind == ScanTokenKind.Name ? scan.Text(at) : string.Empty;
    }
}
