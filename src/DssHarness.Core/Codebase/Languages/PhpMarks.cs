using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>One attribute a PHP file writes.</summary>
/// <param name="Name">The index of its name; -1 where none is written.</param>
/// <param name="From">The index its arguments begin at, inside its parentheses.</param>
/// <param name="To">The index past them: <paramref name="From"/> where it writes none.</param>
internal readonly record struct PhpAttribute(int Name, int From, int To);

/// <summary>
/// What the marks of a class, a function or a method say: its attributes, and the annotations of its documentation.
/// PHPUnit's say the same in both, by one name (<c>#[DataProvider('rows')]</c>, <c>@dataProvider rows</c>), so each is
/// read by one rule. Every other mark hands what it marks to code that does not name it, but those that only describe it.
/// A mark is of the class it names, by that class's whole name where the file itself says it - writes it out, or gives it
/// by a <c>use</c> - and by its last name only where the file says none.
/// </summary>
internal sealed class PhpMarks
{
    /// <summary>What the whole name of each attribute of PHPUnit's begins with.</summary>
    private const string PhpUnit = "PHPUnit.";

    /// <summary>The name of PHP's attribute of a method that overrides another.</summary>
    private const string Override = "Override";

    /// <summary>PHP's own attributes, classes of the global namespace, each of which only describes what it marks.</summary>
    private static readonly HashSet<string> Own = new(StringComparer.OrdinalIgnoreCase)
    {
        "AllowDynamicProperties", "Attribute", "DelayedTargetValidation", "Deprecated", "NoDiscard", Override, "ReturnTypeWillChange", "SensitiveParameter",
    };

    /// <summary>
    /// The words that begin a line of a documentation as a library's annotation does and hand nothing on, whatever their
    /// case: the names of PHP's own attributes, those that say what an annotation is or keep a checker quiet, a
    /// documentation's own tags, and what a note to whoever reads the code begins with.
    /// </summary>
    private static readonly HashSet<string> Words = new(Own, StringComparer.OrdinalIgnoreCase)
    {
        "Annotation", "Attributes", "NamedArgumentConstructor", "SuppressWarnings", "Target",
        "Author", "Copyright", "InheritDoc", "Internal", "License", "Package", "Param", "Return", "See", "Subpackage", "Throws", "Var",
        "BUG", "FIXME", "HACK", "IMPORTANT", "NB", "NOTE", "OPTIMIZE", "REVIEW", "TBD", "TODO", "WARNING", "WIP", "XXX",
    };

    /// <summary>
    /// The namespaces whose marks hand nothing on: PHPUnit's, which mark tests, PhpStorm's, which describe, and Doctrine's
    /// of the marks that say what an annotation is.
    /// </summary>
    private static readonly string[] Aside = [PhpUnit, "JetBrains.PhpStorm.", "Doctrine.Common.Annotations."];

    /// <summary>
    /// The annotations of PHPUnit's that this reads, each as PHPUnit writes it: it takes none in another case, in which a
    /// library's class may be named.
    /// </summary>
    private static readonly HashSet<string> Annotated = new(StringComparer.Ordinal)
    {
        "after", "afterClass", "before", "beforeClass", "dataProvider", "depends", "group", "large", "medium", "postCondition", "preCondition", "small",
        "test", "testWith", "testdox", "ticket",
    };

    private readonly List<string> _tags = [];
    private readonly List<(QualifiedName? Type, string? Name, int Line)> _uses = [];

    /// <summary>Reads the marks of the declaration at <paramref name="at"/>.</summary>
    /// <param name="scan">The text.</param>
    /// <param name="at">The index of the declaration's first token, its attributes among it.</param>
    /// <param name="head">The index of its first token past them.</param>
    /// <param name="attributes">Its attributes.</param>
    /// <param name="type">The class a name names, as the model names it; <see langword="null"/> where it names none.</param>
    /// <param name="known">Whether the file itself says which class a name names.</param>
    public PhpMarks(ScannedText scan, int at, int head, IReadOnlyList<PhpAttribute> attributes, Func<string, QualifiedName?> type, Func<string, bool> known)
    {
        foreach (var attribute in attributes)
        {
            if (attribute.Name < 0 || type(scan.Text(attribute.Name))?.Whole() is not { } whole)
            {
                continue;
            }

            var name = whole[(whole.LastIndexOf('.') + 1)..];
            var said = known(scan.Text(attribute.Name));
            var taken = false;

            if (!said || whole.StartsWith(PhpUnit, StringComparison.OrdinalIgnoreCase))
            {
                var (text, of) = Arguments(scan, attribute);

                // #[DataProviderExternal(Rows::class, 'all')]: the class first, then the method of it; one of the class itself
                // else. A class alone - #[DependsOnClass(Rows::class)] - is one its arguments name, which are read as code.
                taken = Take(name, text, text is null ? null : (of is null ? null : type(of), text), scan[attribute.Name].Line);
            }

            // PHP's own are in the global namespace, so the whole name of one is its last too.
            var by = said ? whole : name;

            Overrides |= by.Equals(Override, StringComparison.OrdinalIgnoreCase);
            Found |= !taken && !Own.Contains(by) && !IsAside(whole);
        }

        foreach (var (written, line) in Documentation(scan, at, head))
        {
            if (Annotation(written) is var (name, value) && Annotated.Contains(name))
            {
                _ = Take(name, value, Named(value), line);
            }

            Found |= ClassOf(written) is { } of && type(of)?.Whole() is { } whole && !(known(of) ? Own.Contains(whole) : Words.Contains(of)) && !IsAside(whole);
        }
    }

    /// <summary>Whether it says it overrides a method of what its class is built on: PHP's <c>#[\Override]</c>.</summary>
    public bool Overrides { get; private set; }

    /// <summary>Whether it is marked a test: <c>#[Test]</c>, <c>@test</c>.</summary>
    public bool Test { get; private set; }

    /// <summary>Whether a runner makes several cases of it: a data provider gives them, or the mark does (<c>#[TestWith]</c>).</summary>
    public bool Cases { get; private set; }

    /// <summary>The title it is given (<c>#[TestDox]</c>); <see langword="null"/> where it is given none, or one its arguments are part of.</summary>
    public string? Title { get; private set; }

    /// <summary>Whether PHPUnit runs it around the tests: <c>#[Before]</c>, <c>@afterClass</c> and the rest.</summary>
    public bool Around { get; private set; }

    /// <summary>Whether a mark of it hands it to code that does not name it: a route, a command, a listener.</summary>
    public bool Found { get; private set; }

    /// <summary>The groups it is in, in order: those it names, and its size's.</summary>
    public IReadOnlyList<string> Tags => _tags;

    /// <summary>
    /// The methods it names by a text - its data providers, the tests it depends on, what writes its title - each with the
    /// class that holds it, none where that is its own, and the line it is named on; and, with no method, each class it
    /// names so, one whose every test it depends on.
    /// </summary>
    public IReadOnlyList<(QualifiedName? Type, string? Name, int Line)> Uses => _uses;

    /// <summary>Takes a mark; answers whether it is one of PHPUnit's that this reads.</summary>
    /// <param name="name">Its name, whatever its case.</param>
    /// <param name="text">The text it gives; <see langword="null"/> where it gives none.</param>
    /// <param name="used">What that text names, as <see cref="Uses"/> says it, where the mark names a method or a class.</param>
    /// <param name="line">The line it is written on.</param>
    private bool Take(string name, string? text, (QualifiedName? Type, string? Name)? used, int line)
    {
        var mark = name.ToLowerInvariant();

        switch (mark)
        {
            case "test":
                Test = true;
                return true;

            case "dataprovider" or "dataproviderexternal":
                Cases = true;
                break;

            case "testwith" or "testwithjson":
                Cases = true;
                return true;

            case "testdox":
                // $name stands for an argument of the test's.
                Title = string.IsNullOrEmpty(text) || text.Contains('$', StringComparison.Ordinal) ? null : text;
                return true;

            case "group" or "ticket":
                if (!string.IsNullOrEmpty(text))
                {
                    _tags.Add(text);
                }

                return true;

            case "small" or "medium" or "large":
                _tags.Add(mark);
                return true;

            case "before" or "after" or "beforeclass" or "afterclass" or "precondition" or "postcondition":
                Around = true;
                return true;

            case "testdoxformatter" or "testdoxformatterexternal":
                break;

            default:
                if (!mark.StartsWith("depends", StringComparison.Ordinal))
                {
                    return false;
                }

                break;
        }

        if (used is var (type, method))
        {
            _uses.Add((type, method, line));
        }

        return true;
    }

    /// <summary>Whether the class of the whole name <paramref name="whole"/> is in a namespace whose marks hand nothing on.</summary>
    private static bool IsAside(string whole) => Array.Exists(Aside, aside => whole.StartsWith(aside, StringComparison.OrdinalIgnoreCase));

    /// <summary>The first text the arguments of <paramref name="attribute"/> give alone, and the class the first <c>X::class</c> of them names, as it is written; each none where none is.</summary>
    private static (string? Text, string? Of) Arguments(ScannedText scan, PhpAttribute attribute)
    {
        string? text = null;
        string? of = null;

        foreach (var (start, end) in ScanCalls.Split(scan, attribute.From, attribute.To, null))
        {
            // methodName: 'rows': the argument's name, and a colon.
            var at = scan.IsName(start) && scan.Is(scan.Next(start), ":") ? scan.Next(scan.Next(start)) : start;

            text ??= WrittenStrings.Of(scan, at, end);

            if (at < end && scan.IsName(at) && scan.Is(scan.Next(at), "::") && scan.Is(scan.Next(scan.Next(at)), "class"))
            {
                of ??= scan.Text(at);
            }
        }

        return (text, of);
    }

    /// <summary>
    /// What an annotation's <paramref name="value"/> names, up to white space or a parenthesis, as <see cref="Uses"/> says
    /// it: a method of the class it is written in, or after <c>::</c> one of the class whose whole name stands before that,
    /// and before <c>::class</c> that class alone. How a test it depends on gives its result - <c>clone</c>,
    /// <c>shallowClone</c> - may stand before it.
    /// </summary>
    private static (QualifiedName? Type, string? Name)? Named(string value)
    {
        var word = value.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(part => part.TrimStart('!') is not ("clone" or "shallowClone"));
        var named = word?.Split('(')[0];
        var holder = named?.LastIndexOf("::", StringComparison.Ordinal) ?? -1;

        return named is null ? null
            : holder < 0 ? (null, named)
            : named[..holder].Trim('\\') is { Length: > 0 } type ? (QualifiedName.Of(type.Replace('\\', '.')), named[holder..] == "::class" ? null : named[(holder + 2)..])
            : null;
    }

    /// <summary>
    /// The annotation a documentation's <paramref name="written"/> line holds as PHPUnit reads one, and its value: the first
    /// <c>@</c> before a name with nothing after it, or a blank, and then the rest of the line, which holds no other.
    /// <see langword="null"/> where the line holds none.
    /// </summary>
    private static (string Name, string Value)? Annotation(string written)
    {
        for (var mark = written.IndexOf('@'); mark >= 0; mark = written.IndexOf('@', mark + 1))
        {
            var end = mark + 1;

            while (end < written.Length && (char.IsAsciiLetter(written[end]) || written[end] is '_' or '-'))
            {
                end++;
            }

            if (end > mark + 1 && (end == written.Length || written[end] is ' ' or '\t'))
            {
                return (written[(mark + 1)..end], written[end..].Trim());
            }
        }

        return null;
    }

    /// <summary>
    /// The name of the class whose annotation a documentation's <paramref name="written"/> line is, as it is written: one a
    /// library reads begins its line, and has its arguments after it in parentheses, where it has any -
    /// <c>@Route("/users")</c> - or nothing. <see langword="null"/> where the line is none: a word of the comment's own.
    /// </summary>
    private static string? ClassOf(string written)
    {
        var mark = written.AsSpan().IndexOfAnyExcept(" \t/*");

        if (mark < 0 || written[mark] != '@')
        {
            return null;
        }

        var end = mark + 1;

        while (end < written.Length && (char.IsLetterOrDigit(written[end]) || written[end] is '_' or '\\'))
        {
            end++;
        }

        var name = written[(mark + 1)..end];
        return name.TrimStart('\\') is [>= 'A' and <= 'Z', ..] && written.AsSpan(end).TrimStart() is [] or ['(', ..] ? name : null;
    }

    /// <summary>
    /// The lines of the documentation of the declaration at <paramref name="at"/>, in order, each with its number. It is
    /// the one comment PHP gives of a declaration, and so the one whatever reads annotations reads: the last that
    /// <c>/**</c> and white space begin, of those between it and the code before it and between its
    /// <paramref name="head"/> and the code before that - a blank line between parts none of them, as PHP keeps the
    /// last it read until a declaration takes it or a brace closes.
    /// </summary>
    private static IEnumerable<(string Written, int Line)> Documentation(ScannedText scan, int at, int head)
    {
        var documentation = scan.CommentsBefore(at).Concat(scan.CommentsBefore(head))
            .LastOrDefault(comment => comment.Length > 3 && scan.Source.At(comment.Start, "/**") && char.IsWhiteSpace(scan.Source[comment.Start + 3]));

        if (documentation.Length == 0)
        {
            yield break;
        }

        var text = WrittenStrings.Kept(scan.Source.Slice(documentation.Start, documentation.Start + documentation.Length));
        var line = documentation.Line;

        foreach (var written in (text.EndsWith("*/", StringComparison.Ordinal) ? text[..^2] : text).Split('\n'))
        {
            yield return (written, line++);
        }
    }
}
