using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.Codebase.Lexing;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What the compiler is shown of what Vue's tools made of a component, told by the tokens of it in one walk of them.
/// <para>
/// A component that gives out another's name - its script is a file of its own (<c>&lt;script src&gt;</c>), its default export is a name, or a class it declares - gives itself out, of that one's
/// type. The compiler goes on from a name given out to what it names, and so said of whatever takes the component that it takes the other, and of the component nothing: its template and its
/// styles would be run by no one. Version 3 of the tools writes a name so itself, where the script stands in the component.
/// </para>
/// <para>
/// The types version 2.2 of the tools declares to every file, which it writes past what it makes, stand in one file beside all the components of its options, and each names that one: a function
/// declared again by each component is one more overload of it, every one of which the compiler would weigh at each element of each template.
/// </para>
/// </summary>
internal static class VueShown
{
    /// <summary>What a script of another file's is imported as, where the tools give it out by no name.</summary>
    private const string Given = "__VLS_given";

    /// <summary>What the component is named where it gives itself out: its value, and what one made of it is, which a class's name is where it stands as a type.</summary>
    public const string Itself = "__VLS_itself";

    /// <summary>What begins the component's own value, where it is TypeScript and where it is JavaScript: up to the name whose type it is.</summary>
    private const string Typed = $"const {Itself} = {{}} as typeof ", Commented = $"const {Itself} = /** @type {{typeof ";

    /// <summary>What goes on past that name: the type, and the component given out as both.</summary>
    private static string After(string name, bool script)
        => script ? $"}} */ ({{}}); /** @typedef {{InstanceType<typeof {name}>}} {Itself} */ export default {Itself}" : $"; type {Itself} = InstanceType<typeof {name}>; export default {Itself}";

    /// <summary>Words that begin an expression or a declaration, and are no name.</summary>
    private static readonly HashSet<string> Words = new(StringComparer.Ordinal)
    {
        "abstract", "async", "await", "class", "delete", "enum", "false", "function", "interface", "new", "null", "super", "this", "true", "typeof", "void", "yield",
    };

    /// <summary>What was made, as the compiler is shown it.</summary>
    /// <param name="path">The component's path from the root.</param>
    /// <param name="holding">
    /// The folder, by its path from the root, whose packages a file in the component's finds the one of that name in: the types the tools declare name Vue as a module, and are found nothing of
    /// where it is not found from where they stand.
    /// </param>
    /// <param name="extension">The ending of a file of its kind.</param>
    /// <param name="text">What Vue's tools made.</param>
    /// <param name="places">What of it stands where in the component's file.</param>
    public static VueMade Of(string path, Func<string, string> holding, string extension, string text, IReadOnlyList<VuePlace> places)
    {
        var scan = JsLexer.Scan(CodeText.Of(text), extension is ".jsx" or ".tsx").Scan;
        var edits = new List<Edit>();
        VueTypes? types = null;
        var given = false;

        for (var at = 0; at + 2 < scan.Count; at++)
        {
            Work.Step();

            if (given && scan.Is(at, "export") && scan.Is(at + 1, "default"))
            {
                // Version 3 takes a class for no component, and gives out an empty one past it.
                edits.Add(new(StartOf(scan, at), EndOf(scan, at + 1), "void"));
            }
            else if (!given && scan.Is(at, "export"))
            {
                var giving = Giving(scan, at, text.Length, extension is ".js" or ".jsx").ToList();
                given = giving.Count > 0;
                edits.AddRange(giving);
            }
            else if (types is null && scan.Is(at, "declare") && scan.Is(at + 1, "global") && scan.Is(at + 2, "{") && scan.Match(at + 2) is var close and >= 0
                && text.AsSpan(StartOf(scan, at), EndOf(scan, close) - StartOf(scan, at)) is var block && block.Contains(Tools, StringComparison.Ordinal))
            {
                types = new($"export {{}};\n{block}\n", holding(Package.Match(block.ToString()) is { Success: true } named ? named.Groups["name"].Value : "vue"));
                edits.Add(new(0, 0, $"/// <reference path=\"./{string.Concat(Enumerable.Repeat("../", path.Count(letter => letter == '/') - types.Path.Count(letter => letter == '/')))}{CodeGraphIds.FileName(types.Path)}\" />\n"));
                edits.Add(new(StartOf(scan, at), EndOf(scan, close), string.Empty));
                at = close;
            }
        }

        return edits.Count == 0 ? new(extension, text, places) : Changed(extension, text, places, [.. edits.OrderBy(edit => edit.Start)], types);
    }

    /// <summary>What a function the tools declare to every file is named by, which no code of a project's is.</summary>
    private const string Tools = "function __VLS_";

    /// <summary>The package the tools' types take Vue from: <c>vue</c>, or what the project's options name in its place.</summary>
    private static readonly Regex Package = LinearRegex.Compile(@"\bimport\('(?<name>(?:@[^/']+/)?[^/']+)");

    /// <summary>What to write for the component to give itself out, where the <c>export</c> at <paramref name="at"/> gives out another's name; nothing where it does not.</summary>
    private static IEnumerable<Edit> Giving(ScannedText scan, int at, int end, bool script)
    {
        var before = script ? Commented : Typed;

        if (scan.Is(at + 1, "default") && ClassAt(scan, at + 2) is { } word)
        {
            // Declared as it is, and given out past all of it: one with no name is given one.
            var named = scan.IsName(word + 1) && !scan.Is(word + 1, "extends") && !scan.Is(word + 1, "implements");
            yield return new(StartOf(scan, at), StartOf(scan, at + 2), string.Empty);

            if (!named)
            {
                yield return new(EndOf(scan, word), EndOf(scan, word), $" {Given}");
            }

            yield return new(end, end, $"\n{before}{(named ? scan.Text(word + 1) : Given)}{After(named ? scan.Text(word + 1) : Given, script)};\n");
        }
        else if (scan.Is(at + 1, "default") && scan.IsName(at + 2) && !scan.Is(at + 2, Itself) && !Words.Contains(scan.Text(at + 2)) && Ends(scan, at + 2))
        {
            yield return new(StartOf(scan, at), StartOf(scan, at + 2), before);
            yield return new(EndOf(scan, at + 2), EndOf(scan, at + 2), After(scan.Text(at + 2), script));
        }
        else if (scan.Is(at + 1, "{") && scan.Is(at + 2, "default") && scan.Is(at + 3, "}") && scan.Is(at + 4, "from") && at + 5 < scan.Count && scan.IsString(scan[at + 5]))
        {
            yield return new(StartOf(scan, at), EndOf(scan, at + 4), $"import {Given} from");
            yield return new(EndOf(scan, at + 5), EndOf(scan, at + 5), $";\n{before}{Given}{After(Given, script)}");
        }
    }

    /// <summary>The word <c>class</c> of the class declared from <paramref name="at"/>, past what decorates it; null where none is.</summary>
    private static int? ClassAt(ScannedText scan, int at)
    {
        while (scan.Is(at, "@"))
        {
            Work.Step();
            at++;

            while (scan.IsName(at) && scan.Is(at + 1, "."))
            {
                Work.Step();
                at += 2;
            }

            at = scan.Is(at, "(") ? scan.Past(at) : at + 1;
            at = scan.Is(at, "(") ? scan.Past(at) : at;
        }

        at = scan.Is(at, "abstract") ? at + 1 : at;
        return scan.Is(at, "class") ? at : null;
    }

    private static int StartOf(ScannedText scan, int at) => (int)scan[at].Start;

    private static int EndOf(ScannedText scan, int at) => (int)(scan[at].Start + scan[at].Length);

    /// <summary>Where the name stands whose type the component gives itself out by; null where it gives itself out by none.</summary>
    /// <param name="text">What was made.</param>
    public static int? NameOf(string text)
        => ((string[])[Typed, Commented]).Select(before => text.IndexOf(before, StringComparison.Ordinal) is var at and >= 0 ? at + before.Length : (int?)null).FirstOrDefault(at => at is not null);

    /// <summary>Whether what is given out ends with the name at <paramref name="name"/>: a semicolon, the text's end, or a line that begins another statement.</summary>
    private static bool Ends(ScannedText scan, int name)
        => name + 1 == scan.Count || scan.Is(name + 1, ";") || (scan[name + 1].Line > scan[name].EndLine && scan.IsName(name + 1) && !scan.Is(name + 1, "instanceof") && !scan.Is(name + 1, "in"));

    /// <summary>What was made with <paramref name="edits"/>, in their order, made to it, and each place where it then stands: one an edit stands in is what is left of it on each side.</summary>
    private static VueMade Changed(string extension, string text, IReadOnlyList<VuePlace> places, IReadOnlyList<Edit> edits, VueTypes? types)
    {
        var (written, from) = (new StringBuilder(), 0);

        foreach (var edit in edits)
        {
            written.Append(text, from, edit.Start - from).Append(edit.Text);
            from = edit.End;
        }

        return new(extension, written.Append(text, from, text.Length - from).ToString(), [.. places.SelectMany(place => Moved(place, edits))]) { Types = types };
    }

    private static IEnumerable<VuePlace> Moved(VuePlace place, IReadOnlyList<Edit> edits)
    {
        Work.Step();
        var (moved, from, end) = (0, place.MadeAt, place.MadeAt + place.MadeLength);

        foreach (var edit in edits)
        {
            if (edit.End <= from)
            {
                moved += edit.Text.Length - (edit.End - edit.Start);
            }
            else if (edit.Start < end)
            {
                // A name written another way there has no part that is a part of it here.
                if (place.Length != place.MadeLength)
                {
                    yield break;
                }

                if (edit.Start > from)
                {
                    yield return new(place.At + from - place.MadeAt, edit.Start - from, from + moved, edit.Start - from);
                }

                moved += edit.Text.Length - (edit.End - edit.Start);
                from = edit.End;
            }
        }

        if (from < end || place.MadeLength == 0)
        {
            yield return new(place.At + from - place.MadeAt, place.Length == place.MadeLength ? end - from : place.Length, from + moved, end - from);
        }
    }

    /// <summary>What stands between two characters of what was made, and what is written in its stead.</summary>
    private readonly record struct Edit(int Start, int End, string Text);
}

/// <summary>The types Vue's tools declare to every file, where they wrote them into what they made: shown to the compiler as a file of their own, on no disk.</summary>
/// <param name="Text">What it holds.</param>
/// <param name="Folder">The folder it stands in, by its path from the root: where the Vue is found that they name.</param>
internal sealed record VueTypes(string Text, string Folder)
{
    /// <summary>Its path from the root: named by what it holds, so that the components of like options and one Vue share it.</summary>
    public string Path => CodeGraphIds.In(Folder, $"vue-tools-types-{FileContentHash.HalfOf(FileContentHash.OfText(Text))}.d.ts");
}
