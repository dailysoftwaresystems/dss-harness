using System.Globalization;
using System.Text;
using DssHarness.Core.Codebase.Lexing;
using YamlDotNet.Core;

namespace DssHarness.Core.Codebase;

/// <summary>One token of a file's code as its reader reads it, comments and white space being none.</summary>
/// <param name="Text">What it says; one break of a line for whatever ends one in it.</param>
/// <param name="Line">The line it begins on, from 1.</param>
public readonly record struct CodeToken(string Text, int Line)
{
    /// <summary>
    /// Whether it is no code but what the file says beside it - a comment, the documentation a declaration begins with -, which
    /// changes no declaration's own code and is told apart (<see cref="FileExtract.BesideCode"/>).
    /// </summary>
    public bool Beside { get; init; }

    /// <summary>Where it begins in the text, where its reader says it: what a declaration told by its place holds it by (<see cref="ExtractNode.Written"/>).</summary>
    public long Place { get; init; }

    /// <summary>
    /// Whether it is of a statement that only binds names: no declaration's own code, for its references tell what it changes,
    /// and yet what the file writes (<see cref="FileExtract.CodeWritten"/>).
    /// </summary>
    public bool Binds { get; init; }
}

/// <summary>
/// The tokens of a file by the reader of its language: what a change of the file is told by (<see cref="CodebaseCodeChanges"/>),
/// so a comment, white space, where a line is broken and how lines end are no change. A statement that only binds names -
/// an import, a <c>use</c>, an include -, to its own end and no further, gives none: what it changes is what a reference binds to,
/// told by the reference. The
/// work is linear in the text.
/// </summary>
internal static class CodeTokens
{
    /// <summary>
    /// Python's: with where each statement's line begins and how deep it stands, which its code hangs on, a break inside
    /// brackets or after a backslash none; a file's own imports, and the documentation a file, a class or a function begins
    /// with, none.
    /// </summary>
    /// <param name="text">The text.</param>
    public static IEnumerable<CodeToken> Python(CodeText text)
    {
        var scan = PythonLexer.Scan(text).Scan;

        foreach (var comment in Comments(scan))
        {
            yield return comment;
        }

        var indents = new Stack<long>([0]);

        // Whether the code at each depth is a class's or a function's: an import a module tries, or makes under a condition, is the file's own.
        var declares = new Stack<bool>([false]);
        var began = 0;
        var brackets = 0;
        var said = 0;

        // Whether a statement begins past the <c>;</c> an import of the file's ends with, on its line.
        var past = false;

        for (var at = 0; at < scan.Count; at++)
        {
            if (Begins(at) || past)
            {
                past = false;
                var column = Begins(at) ? scan[at].Start - text.LineIndex.StartOf(scan[at].Line) : indents.Peek();

                while (indents.Peek() > column)
                {
                    indents.Pop();
                    declares.Pop();
                }

                if (indents.Peek() < column)
                {
                    indents.Push(column);
                    declares.Push(declares.Peek() || scan.Is(began, "def") || scan.Is(began, "class") || (scan.Is(began, "async") && scan.Is(began + 1, "def")));
                }

                began = at;

                var imports = !declares.Peek() && (scan.Is(at, "import") || scan.Is(at, "from"));

                if (imports || (scan[at].Kind == ScanTokenKind.Text && (said == 0 || scan.Is(at - 1, ":")) && (at + 1 == scan.Count || Begins(at + 1))))
                {
                    Count(at);

                    yield return imports ? Token(scan, at) with { Binds = true } : Beside(scan.Text(at), scan[at].Line);

                    while (at + 1 < scan.Count && !Begins(at + 1) && !past)
                    {
                        Work.Step();
                        Count(++at);
                        past = imports && brackets <= 0 && scan.Is(at, ";");

                        if (imports)
                        {
                            yield return Token(scan, at) with { Binds = true };
                        }
                    }

                    continue;
                }

                yield return new CodeToken(string.Create(CultureInfo.InvariantCulture, $"\n{indents.Count}"), scan[at].Line);
            }

            Count(at);
            said++;
            yield return Token(scan, at);
        }

        void Count(int at) => brackets += scan.Opens(at) ? 1 : scan.Is(at, ")") || scan.Is(at, "]") || scan.Is(at, "}") ? -1 : 0;

        // Whether a statement's line begins there: past the line of the token before it, in no bracket, with no backslash between.
        bool Begins(int at)
            => at == 0 || (brackets <= 0 && scan[at - 1].EndLine < scan[at].Line && text.Find('\\', scan[at - 1].End, scan[at].Start) < 0);
    }

    /// <summary>Dart's: an import none.</summary>
    /// <param name="text">The text.</param>
    public static IEnumerable<CodeToken> Dart(CodeText text)
    {
        var scan = DartLexer.Scan(text).Scan;
        return Statements(scan, at => scan.Is(at, "import") && at + 1 < scan.Count && scan[at + 1].Kind == ScanTokenKind.Text);
    }

    /// <summary>PHP's: a file's or a namespace's own <c>use</c> none, a class's use of a trait and a closure's of a variable code as any other.</summary>
    /// <param name="text">The text.</param>
    public static IEnumerable<CodeToken> Php(CodeText text)
    {
        var scan = PhpLexer.Scan(text).Scan;

        // Whether each brace open where the reading stands opens a namespace's body.
        var open = new Stack<bool>();
        var spaced = false;

        return Statements(scan, at =>
        {
            if (scan.Is(at, "namespace"))
            {
                spaced = true;
            }
            else if (scan.Is(at, "{"))
            {
                open.Push(spaced);
                spaced = false;
            }
            else if (scan.Is(at, "}"))
            {
                open.TryPop(out _);
            }
            else if (scan.Is(at, ";"))
            {
                spaced = false;
            }

            return scan.Is(at, "use") && !(at + 1 < scan.Count && scan.Is(at + 1, "(")) && open.All(space => space);
        });
    }

    /// <summary>C's and C++'s: an include, a region's pragma and a <c>using namespace</c> none, any other directive by its own tokens.</summary>
    /// <param name="text">The text.</param>
    /// <param name="cpp">Whether it is C++.</param>
    public static IEnumerable<CodeToken> CFamily(CodeText text, bool cpp)
    {
        var scan = CFamilyLexer.Scan(text, cpp);

        foreach (var comment in Comments(scan))
        {
            yield return comment;
        }

        for (var at = 0; at < scan.Count; at++)
        {
            Work.Step();

            if (scan[at].Kind == ScanTokenKind.Directive)
            {
                var (name, after) = CFamilyLexer.DirectiveName(text, scan[at].Start, scan[at].End);
                var said = CFamilyLexer.ScanDirective(text, text.LineIndex, after, scan[at].End, cpp);

                foreach (var comment in Comments(said))
                {
                    yield return comment;
                }

                if (name is "include" or "import" or "include_next" || (name == "pragma" && (said.Is(0, "region") || said.Is(0, "endregion"))))
                {
                    // A region says nothing of the code; an include names what is.
                    if (name != "pragma")
                    {
                        yield return new CodeToken($"#{name}", scan[at].Line) { Place = scan[at].Start, Binds = true };

                        for (var inner = 0; inner < said.Count; inner++)
                        {
                            yield return Token(said, inner) with { Line = scan[at].Line, Place = scan[at].Start, Binds = true };
                        }
                    }

                    continue;
                }

                yield return new CodeToken($"#{name}", scan[at].Line) { Place = scan[at].Start };

                for (var inner = 0; inner < said.Count; inner++)
                {
                    yield return Token(said, inner) with { Line = scan[at].Line, Place = scan[at].Start };
                }

                // Where the directive ends is code: the next line is none of it.
                yield return new CodeToken("\n", scan[at].Line) { Place = scan[at].Start };
                continue;
            }

            if (cpp && scan.Is(at, "using") && at + 1 < scan.Count && scan.Is(at + 1, "namespace"))
            {
                yield return Token(scan, at) with { Binds = true };

                while (at + 1 < scan.Count && !scan.Is(at, ";"))
                {
                    yield return Token(scan, ++at) with { Binds = true };
                }

                continue;
            }

            yield return Token(scan, at);
        }
    }

    /// <summary>A style sheet's, of a syntax that writes its blocks with braces.</summary>
    /// <param name="text">The text.</param>
    /// <param name="syntax">The syntax.</param>
    public static IEnumerable<CodeToken> Css(CodeText text, StyleSyntax syntax)
        => syntax == StyleSyntax.Sass ? Written(text, "//") : Css(CssLexer.Scan(text, syntax).Scan);

    private static IEnumerable<CodeToken> Css(ScannedText scan)
    {
        foreach (var comment in Comments(scan))
        {
            yield return comment;
        }

        for (var at = 0; at < scan.Count; at++)
        {
            // White space between two of a selector's parts is code; how much of it is none.
            if (at > 0 && scan[at].Start > scan[at - 1].End)
            {
                yield return new CodeToken(" ", scan[at].Line);
            }

            yield return Token(scan, at);
        }
    }

    /// <summary>JSON's, and that of its kin that may hold comments: each string whole, each bracket, comma and colon, each other run.</summary>
    /// <param name="text">The text.</param>
    public static IEnumerable<CodeToken> Json(CodeText text)
    {
        for (var at = 0L; at < text.Length;)
        {
            Work.Step();
            var start = at;
            var character = text[at];

            if (char.IsWhiteSpace(character) || character == '\uFEFF')
            {
                at++;
                continue;
            }

            if (character == '/' && at + 1 < text.Length && text[at + 1] is '/' or '*')
            {
                var block = text[at + 1] == '*';
                var end = block ? text.Find("*/", at + 2, text.Length) : text.IndexOf('\n', at);
                at = end < 0 ? text.Length : block ? end + 2 : end;
                yield return Beside(text.Slice(start, at), text.LineIndex.LineAt(start));
                continue;
            }

            if (character == '"')
            {
                for (at++; at < text.Length && text[at] is not ('"' or '\n'); at++)
                {
                    at += text[at] == '\\' ? 1 : 0;
                }

                at = Math.Min(at + 1, text.Length);
            }
            else if (character is '{' or '}' or '[' or ']' or ',' or ':')
            {
                at++;
            }
            else
            {
                while (at < text.Length && !char.IsWhiteSpace(text[at]) && text[at] is not ('{' or '}' or '[' or ']' or ',' or ':' or '"' or '/'))
                {
                    at++;
                }

                at = Math.Max(at, start + 1);
            }

            yield return new CodeToken(text.Slice(start, at), text.LineIndex.LineAt(start));
        }
    }

    /// <summary>YAML's, as its scanner reads them; those of its lines where it does not read.</summary>
    /// <param name="text">The text.</param>
    public static IReadOnlyList<CodeToken> Yaml(CodeText text)
    {
        var tokens = new List<CodeToken>();

        // What closes a block is no token of what follows it: how deep each key and item stands says it.
        var depth = 0;

        try
        {
            var scanner = new Scanner(text.Reader(), skipComments: true);

            while (scanner.MoveNext())
            {
                Work.Step();
                var token = scanner.Current!;
                depth += token is YamlDotNet.Core.Tokens.BlockMappingStart or YamlDotNet.Core.Tokens.BlockSequenceStart ? 1 : token is YamlDotNet.Core.Tokens.BlockEnd ? -1 : 0;

                if (token is YamlDotNet.Core.Tokens.StreamStart or YamlDotNet.Core.Tokens.StreamEnd or YamlDotNet.Core.Tokens.BlockEnd)
                {
                    continue;
                }

                var value = token switch
                {
                    YamlDotNet.Core.Tokens.Scalar scalar => $"{(scalar.Style == ScalarStyle.Plain ? string.Empty : "'")}{scalar.Value}",
                    YamlDotNet.Core.Tokens.Anchor anchor => anchor.Value.Value,
                    YamlDotNet.Core.Tokens.AnchorAlias alias => alias.Value.Value,
                    YamlDotNet.Core.Tokens.Tag tag => $"{tag.Handle}{tag.Suffix}",
                    YamlDotNet.Core.Tokens.Key or YamlDotNet.Core.Tokens.BlockEntry => depth.ToString(CultureInfo.InvariantCulture),
                    _ => string.Empty,
                };
                tokens.Add(new CodeToken(Broken($"{token.GetType().Name} {value}"), checked((int)Math.Max(token.Start.Line, 1))));
            }

            return [.. tokens, .. YamlComments(text)];
        }
        catch (YamlException)
        {
            return [.. Written(text, "#")];
        }
    }

    /// <summary>YAML's comments, by a reading of their own that keeps them: as far as it reads.</summary>
    private static List<CodeToken> YamlComments(CodeText text)
    {
        var comments = new List<CodeToken>();

        try
        {
            var scanner = new Scanner(text.Reader(), skipComments: false);

            while (scanner.MoveNext())
            {
                Work.Step();

                if (scanner.Current is YamlDotNet.Core.Tokens.Comment comment)
                {
                    comments.Add(Beside(comment.Value, checked((int)Math.Max(comment.Start.Line, 1))));
                }
            }
        }
        catch (YamlException)
        {
            // Its code read without them; those past where this reading stops are not told.
        }

        return comments;
    }

    /// <summary>
    /// Markup's: each run of characters no white space parts, a comment none; in an element that holds a script or a style sheet
    /// that one's own, where <paramref name="script"/> reads the one, the other read as CSS; and in each of <paramref name="code"/>'s ranges that one's,
    /// in order and apart.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="script">Reads what a script's element holds, from where it begins in the text to where it ends; null where its script and style elements hold no code of their own.</param>
    /// <param name="code">The ranges another reader reads, each with its tokens.</param>
    public static IEnumerable<CodeToken> Markup(CodeText text, Func<CodeText, long, long, IEnumerable<CodeToken>>? script = null, IReadOnlyList<(long Start, long End, IEnumerable<CodeToken> Tokens)>? code = null)
    {
        var next = 0;

        for (var at = 0L; at < text.Length;)
        {
            Work.Step();

            while (code is not null && next < code.Count && code[next].Start < at)
            {
                next++;
            }

            if (code is not null && next < code.Count && code[next].Start == at)
            {
                foreach (var token in code[next].Tokens)
                {
                    yield return token;
                }

                at = Math.Max(code[next++].End, at);
                continue;
            }

            if (char.IsWhiteSpace(text[at]))
            {
                at++;
                continue;
            }

            if (text.At(at, "<!--") || (code is not null && text.At(at, "@*")))
            {
                var closes = text[at] == '@' ? "*@" : "-->";
                var end = text.Find(closes, at + 2, text.Length);
                var from = at;
                at = end < 0 ? text.Length : end + closes.Length;
                yield return Beside(text.Slice(from, at), text.LineIndex.LineAt(from));
                continue;
            }

            var start = at;
            var stops = code is not null && next < code.Count ? code[next].Start : text.Length;

            while (at < stops && !char.IsWhiteSpace(text[at]) && !(at > start && (text.At(at, "<!--") || text[at - 1] == '>')))
            {
                at++;
            }

            yield return new CodeToken(text.Slice(start, at), text.LineIndex.LineAt(start));

            // The start tag of a script or a style sheet, to its end: what it holds is read as its own.
            foreach (var name in script is not null ? Embedding : [])
            {
                if (!text.At(start, $"<{name}", StringComparison.OrdinalIgnoreCase) || !(start + name.Length + 1 == at || text[start + name.Length + 1] == '>'))
                {
                    continue;
                }

                var opened = text[at - 1] == '>' ? at - 1 : text.Find('>', at, text.Length);

                if (opened < 0 || text.Find($"</{name}", opened, text.Length) is not (>= 0 and var closed))
                {
                    break;
                }

                if (at <= opened)
                {
                    yield return new CodeToken(string.Join(' ', text.Slice(at, opened + 1).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), text.LineIndex.LineAt(at));
                }

                var inner = name == "script"
                    ? script!(text, opened + 1, closed)
                    : Css(CssLexer.Scan(text, opened + 1, closed, text.LineIndex, StyleSyntax.Scss).Scan);

                foreach (var token in inner)
                {
                    yield return token;
                }

                at = closed;
                break;
            }
        }
    }

    private static readonly string[] Embedding = ["script", "style"];

    /// <summary>Those of a text no reader reads by tokens, which is no code: each line of it as it is, what ends it left out.</summary>
    /// <param name="text">The text.</param>
    public static IEnumerable<CodeToken> Lines(CodeText text) => Enumerable.Range(1, text.LineIndex.Count).Select(line => new CodeToken(text.Lines[line - 1], line));

    /// <summary>Those of code read by lines alone, whose indents say something: each line that is neither blank nor a comment whole, less the white space it ends with.</summary>
    /// <param name="text">The text.</param>
    /// <param name="comment">What a line that is a comment whole begins with.</param>
    public static IEnumerable<CodeToken> Written(CodeText text, string comment)
    {
        for (var line = 1; line <= text.LineIndex.Count; line++)
        {
            Work.Step();
            var said = text.Lines[line - 1].TrimEnd();

            if (said.Length > 0)
            {
                yield return said.AsSpan().TrimStart().StartsWith(comment, StringComparison.Ordinal) ? Beside(said, line) : new CodeToken(said, line);
            }
        }
    }

    /// <summary>Every token of <paramref name="scan"/> but those of each statement <paramref name="binds"/> says begins there only to bind names, to the <c>;</c> that ends it.</summary>
    private static IEnumerable<CodeToken> Statements(ScannedText scan, Func<int, bool> binds)
    {
        foreach (var comment in Comments(scan))
        {
            yield return comment;
        }

        for (var at = 0; at < scan.Count; at++)
        {
            Work.Step();

            if (!binds(at))
            {
                yield return Token(scan, at);
                continue;
            }

            while (at < scan.Count && !scan.EndsStatement(at))
            {
                yield return Token(scan, at++) with { Binds = true };
            }

            if (at < scan.Count)
            {
                yield return Token(scan, at) with { Binds = true };
            }
        }
    }

    /// <summary>What the file says beside its code: <paramref name="said"/> by its words, how it is laid out being nothing.</summary>
    /// <param name="said">A comment, its marks with it, or a declaration's documentation.</param>
    /// <param name="line">The line it begins on.</param>
    internal static CodeToken Beside(string said, int line)
    {
        Work.Step();
        return new CodeToken(string.Join(' ', said.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), line) { Beside = true };
    }

    /// <summary>The comments of <paramref name="scan"/>, in order.</summary>
    internal static IEnumerable<CodeToken> Comments(ScannedText scan)
        => scan.Comments.Select(comment => Beside(scan.Source.Substring(comment.Start, comment.Length), comment.Line));

    /// <summary>The token of <paramref name="scan"/> at <paramref name="at"/>, a counted step.</summary>
    internal static CodeToken Token(ScannedText scan, int at)
    {
        Work.Step();
        return new CodeToken(Broken(scan.Text(at)), scan[at].Line) { Place = scan[at].Start };
    }

    /// <summary><paramref name="said"/> with one break for whatever ends a line in it.</summary>
    internal static string Broken(string said) => said.Contains('\r', StringComparison.Ordinal) ? new StringBuilder(said).Replace("\r\n", "\n").Replace('\r', '\n').ToString() : said;
}
