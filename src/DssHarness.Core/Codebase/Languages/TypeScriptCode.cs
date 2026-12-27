using System.Text;
using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The code of each name a file declares at its top, for what a type with no name is made of: such a type says what members it has and not where they are from, which is wherever the code that made it has
/// them. So it is made of that code (<see cref="ExtractShape.Code"/>), and that of each name it uses, one a row of its own: an edit of another's body moves it nowhere.
/// </summary>
internal sealed class TypeScriptCode
{
    /// <summary>The words a statement that declares names begins with, whatever stands before them.</summary>
    private static readonly HashSet<string> Declaring = new(StringComparer.Ordinal) { "const", "let", "var", "function", "class", "enum", "namespace", "module", "interface", "type", "import" };

    /// <summary>The words that may stand before one.</summary>
    private static readonly HashSet<string> Before = new(StringComparer.Ordinal) { "export", "default", "declare", "async", "abstract" };

    /// <summary>The words first in what goes on with the declaration before it, where a line ends inside one.</summary>
    private static readonly HashSet<string> GoingOn = new(StringComparer.Ordinal) { "extends", "implements", "as", "satisfies" };

    private readonly ScannedText _scan;
    private readonly Func<string, string?> _ofOther;
    private readonly Func<string, bool> _shown;
    private readonly IReadOnlyList<string> _always;
    private readonly bool _typescript;

    /// <summary>The statements each name is declared, or given something, by.</summary>
    private readonly Dictionary<string, List<(int From, int End)>> _by = new(StringComparer.Ordinal);

    private readonly HashSet<string> _asked = new(StringComparer.Ordinal);
    private readonly Queue<string> _open = new();

    /// <summary>The code of <paramref name="scan"/>. A step each token.</summary>
    /// <param name="scan">The file's code.</param>
    /// <param name="typescript">Whether it is TypeScript's.</param>
    /// <param name="ofOther">What of another file a name of the code is, by a clause that takes it (<see cref="ExtractShapeRow.Of"/>); null where no clause takes it, empty where it is none of the tree's.</param>
    /// <param name="shown">Whether the file shows a name by a row of its own, which says whatever it is made of.</param>
    /// <param name="always">What any code of the file may be made of: what no clause names.</param>
    public TypeScriptCode(ScannedText scan, bool typescript, Func<string, string?> ofOther, Func<string, bool> shown, IReadOnlyList<string> always)
    {
        (_scan, _ofOther, _shown, _always, _typescript) = (scan, ofOther, shown, always, typescript);
        var statements = new JsStatements(scan, typescript);
        IReadOnlyCollection<string> last = [];

        for (int at = 0, end; at < scan.Count; at = end)
        {
            Work.Step();
            end = Math.Max(statements.End(at, scan.Count), at + 1);
            var names = NamesOf(at, end);

            // One a line cut from the declaration before it is that one's too: a body or a base on the next line, a decorator.
            foreach (var name in scan.IsName(at) && !GoingOn.Contains(scan.Text(at)) ? names : names.Union(last))
            {
                (_by.TryGetValue(name, out var by) ? by : _by[name] = []).Add((at, end));
            }

            last = names.Count > 0 ? names : last;
        }
    }

    /// <summary>What a type with no name that <paramref name="name"/> has is made of: its own code, or all of the file's where none declares it by that name.</summary>
    /// <param name="name">The name the compiler's declarations have it by.</param>
    public string Of(string name) => Ask(_by.ContainsKey(name) ? name : name == "_default" && _by.ContainsKey("default") ? "default" : string.Empty);

    /// <summary>A row for each name asked for, and for each those use.</summary>
    public IEnumerable<ExtractShapeRow> Rows()
    {
        while (_open.TryDequeue(out var name))
        {
            using var hash = FileContentHash.Running();
            var of = new SortedSet<string>(_always, StringComparer.Ordinal);

            foreach (var (from, end) in name.Length == 0 ? [(0, _scan.Count)] : _by[name])
            {
                for (var at = from; at < end; at++)
                {
                    Work.Step();

                    // JavaScript writes its types in comments.
                    if (!_typescript && _scan.Source.Slice(at == 0 ? 0 : _scan[at - 1].End, _scan[at].Start).ToString() is var before && !string.IsNullOrWhiteSpace(before))
                    {
                        foreach (var word in WordsOf(before))
                        {
                            hash.Append(Encoding.UTF8.GetBytes(word + "\n"));
                            Use(word);
                        }
                    }

                    var written = _scan.Text(at);
                    hash.Append(Encoding.UTF8.GetBytes(written + "\n"));

                    if (_scan.IsName(at))
                    {
                        Use(_scan.Is(at - 1, ".") || _scan.Is(at - 1, "?.") ? string.Empty : written);
                    }
                    else if (written is [not ('"' or '\''), _, ..])
                    {
                        // A template's code and an element's stand in one token.
                        foreach (var word in WordsOf(written))
                        {
                            Use(word);
                        }
                    }
                }
            }

            yield return new ExtractShapeRow(ExtractShape.Code(name), FileContentHash.HalfOf(hash.Content()), [.. of]);

            void Use(string used)
            {
                if (used.Length == 0 || used == name)
                {
                    return;
                }

                if (_ofOther(used) is { } other)
                {
                    if (other.Length > 0)
                    {
                        of.Add(other);
                    }
                }
                else if (_shown(used))
                {
                    of.Add(used);
                }
                else if (_by.ContainsKey(used))
                {
                    of.Add(Ask(used));
                }
            }
        }
    }

    private string Ask(string name)
    {
        if (_asked.Add(name))
        {
            _open.Enqueue(name);
        }

        return ExtractShape.Code(name);
    }

    /// <summary>The names the statement from <paramref name="at"/> declares, or gives something: <c>make.more = one</c>.</summary>
    private HashSet<string> NamesOf(int at, int end)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var word = at;

        while (word < end && Before.Contains(_scan.Text(word)))
        {
            if (_scan.Is(word, "default"))
            {
                names.Add("default");
            }

            word++;
        }

        if (word < end && _scan.Is(word, "const") && _scan.Is(word + 1, "enum"))
        {
            word++;
        }

        if (word >= end || !Declaring.Contains(_scan.Text(word)))
        {
            for (var cursor = word; cursor < end; cursor = Next(cursor))
            {
                Add(cursor);
            }

            return names;
        }

        if (!(_scan.Is(word, "const") || _scan.Is(word, "let") || _scan.Is(word, "var")))
        {
            for (var cursor = word + 1; cursor < end && !_scan.Opens(cursor); cursor++)
            {
                Work.Step();

                if (_scan.IsName(cursor))
                {
                    names.Add(_scan.Text(cursor));
                    break;
                }
            }

            return names;
        }

        // Each before its value, and each a pattern takes apart.
        var naming = true;

        for (var cursor = word + 1; cursor < end; cursor = Next(cursor))
        {
            naming = !_scan.Is(cursor, "=") && (naming || _scan.Is(cursor, ","));

            if (naming && _scan.Opens(cursor))
            {
                for (var inner = cursor; inner < Math.Min(_scan.Past(cursor), end); inner++)
                {
                    Add(inner);
                }
            }
            else if (naming)
            {
                Add(cursor);
            }
        }

        return names;

        int Next(int cursor) => _scan.Opens(cursor) ? Math.Max(_scan.Past(cursor), cursor + 1) : cursor + 1;

        void Add(int cursor)
        {
            Work.Step();

            if (_scan.IsName(cursor) && !_scan.Is(cursor - 1, "."))
            {
                names.Add(_scan.Text(cursor));
            }
        }
    }

    private static IEnumerable<string> WordsOf(string text)
    {
        for (var at = 0; at < text.Length; at++)
        {
            var from = at;

            while (at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] is '_' or '$'))
            {
                at++;
            }

            var word = text[from..at];

            if (word.Length > 0)
            {
                yield return word;
            }
        }
    }
}
