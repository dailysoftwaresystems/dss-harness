using DssHarness.Core.Codebase.Lexing;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What a declaration file registers for every template: of each member of a type it writes, the names whose value the member's type is, by the grammar alone. The
/// file is scanned once, and a member is a step each word of its type.
/// </summary>
/// <param name="text">The file's text.</param>
internal sealed class VueRegistering(CodeText text)
{
    private readonly ScannedText _scan = JsLexer.Scan(text, markup: false).Scan;

    /// <summary>What a type goes on after, on whichever line.</summary>
    private static readonly HashSet<string> Open = new(StringComparer.Ordinal) { ":", "|", "&", ".", ",", "<", "=>", "typeof", "keyof", "extends", "is", "?", "import", "new", "readonly" };

    /// <summary>
    /// Where the last name of each <c>typeof</c> stands in the type of the member of a type that is declared at <paramref name="at"/>: <c>Button</c> of <c>typeof Button</c> and of
    /// <c>typeof ui.Button</c>, <c>default</c> of <c>typeof import('./Button.vue')['default']</c>, past a quote. None where it writes none; null where no member with a type is declared there.
    /// </summary>
    /// <param name="at">A place of the text.</param>
    public IReadOnlyList<long>? NamesAt(long at)
    {
        var member = Index(at);

        if (member < 0 || (member > 0 && !(_scan.Is(member - 1, "{") || _scan.Is(member - 1, ";") || _scan.Is(member - 1, ",") || _scan.Is(member - 1, "readonly") || _scan[member].Line > _scan[member - 1].EndLine)))
        {
            return null;
        }

        var next = _scan.Is(member + 1, "?") ? member + 2 : member + 1;

        if (!_scan.Is(next, ":"))
        {
            return null;
        }

        var names = new List<long>();
        var (depth, angles) = (0, 0);

        for (var token = next + 1; token < _scan.Count; token++)
        {
            Work.Step();

            if (depth == 0 && angles == 0 && (_scan.Is(token, ";") || _scan.Is(token, ",") || (_scan[token].Line > _scan[token - 1].EndLine && !Open.Contains(_scan.Text(token - 1)) && !_scan.Is(token, "|") && !_scan.Is(token, "&"))))
            {
                break;
            }

            if (_scan.Opens(token))
            {
                depth++;
            }
            else if ((_scan.Is(token, "}") || _scan.Is(token, ")") || _scan.Is(token, "]")) && --depth < 0)
            {
                break;
            }
            else if (_scan.Is(token, "<"))
            {
                angles++;
            }
            else if (_scan.Is(token, ">"))
            {
                angles--;
            }
            else if (_scan.Is(token, "typeof") && token + 1 < _scan.Count)
            {
                token = Named(token + 1, names);
            }
        }

        return names;
    }

    /// <summary>Tells <paramref name="names"/> where the last name of what is written from <paramref name="first"/> stands; answers its last token.</summary>
    private int Named(int first, List<long> names)
    {
        var (named, last) = (first, first);

        if (_scan.Is(first, "import") && _scan.Is(first + 1, "(") && _scan.Match(first + 1) is var close and > 0)
        {
            (named, last) = (first + 2, close);
        }

        while (true)
        {
            Work.Step();

            if (_scan.Is(last + 1, ".") && last + 2 < _scan.Count)
            {
                named = last += 2;
            }
            else if (_scan.Is(last + 1, "[") && last + 3 < _scan.Count && _scan[last + 2].Kind == ScanTokenKind.Text && _scan.Is(last + 3, "]"))
            {
                (named, last) = (last + 2, last + 3);
            }
            else
            {
                break;
            }
        }

        names.Add(_scan[named].Start + (_scan[named].Kind == ScanTokenKind.Text ? 1 : 0));
        return last;
    }

    /// <summary>The token at <paramref name="at"/>, or the text whose quote is; -1 where none begins there.</summary>
    private int Index(long at)
    {
        var (low, high) = (0, _scan.Count);

        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = _scan[middle].Start < at ? (middle + 1, high) : (low, middle);
        }

        return low < _scan.Count && _scan[low].Start == at ? low : low > 0 && _scan[low - 1].Kind == ScanTokenKind.Text && _scan[low - 1].Start + 1 == at ? low - 1 : -1;
    }
}
