using System.Text.RegularExpressions;
using DssHarness.Core.Codebase.Lexing;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The names a Vue component's template writes, each where it stands, for the project's own compiler to be asked of: each
/// element's tag, what a directive's name holds - the prop, the event, the slot - and every name of its code, a directive's value,
/// a dynamic argument and a <c>{{ }}</c>. Nothing of what one means is told here: which are the template's own, which the component's
/// and which another's, the compiler says over the code Vue's tools write of it.
/// </summary>
internal static class VueTemplates
{
    /// <summary>The tags Vue compiles itself, which no component is.</summary>
    private static readonly HashSet<string> Compiled = new(StringComparer.Ordinal) { "template", "slot", "component" };

    /// <summary>Vue's own directives, past their <c>v-</c>.</summary>
    private static readonly HashSet<string> Directives = new(StringComparer.Ordinal)
    {
        "bind", "cloak", "else-if", "else", "for", "html", "if", "model", "on", "once", "pre", "show", "slot", "text", "memo",
    };

    /// <summary>The kind of the mark on a component named by a string: <c>&lt;component is="BaseButton"&gt;</c>.</summary>
    internal const string Named = "named-component";

    /// <summary>The kind of the mark on a component handed its props whole: <c>v-bind="held"</c>.</summary>
    internal const string Handed = "handed-props";

    /// <summary>The names the values of <paramref name="style"/> are written by, <c>v-bind(colour)</c> and <c>v-bind('theme.colour')</c>, but in its comments: linear in the block.</summary>
    /// <param name="markup">The component's file.</param>
    /// <param name="style">A style block of it.</param>
    /// <param name="typescript">Whether its code is TypeScript, as its script's is.</param>
    /// <param name="shapes">Told what else the grammar says of its code (<see cref="JsSites.Of"/>).</param>
    public static IEnumerable<JsSite> OfStyle(MarkupText markup, MarkupElement style, bool typescript, JsShapes shapes)
    {
        var css = markup.Text.Slice(style.OpenEnd, style.Close);

        foreach (Match match in Bindings.Matches(css))
        {
            if (!match.Groups["open"].Success)
            {
                continue;
            }

            var (from, end) = (match.Index + match.Length, match.Index + match.Length);
            var (open, quote) = (1, '\0');

            for (; end < css.Length; end++)
            {
                Work.Step();
                var character = css[end];

                if (quote != '\0')
                {
                    quote = character == quote ? '\0' : quote;
                }
                else if (character is '"' or '\'')
                {
                    quote = character;
                }
                else if ((open += character == '(' ? 1 : character == ')' ? -1 : 0) == 0)
                {
                    break;
                }
            }

            while (from < end && css[from] is ' ' or '\t' or '\n' or '"' or '\'')
            {
                from++;
            }

            while (from < end && css[end - 1] is ' ' or '\t' or '\n' or '"' or '\'')
            {
                end--;
            }

            foreach (var site in JsSites.Of(JsLexer.Scan(markup.Text, style.OpenEnd + from, style.OpenEnd + end, markup.Lines, markup: false, null), markup: false, typescript, shapes))
            {
                yield return site;
            }
        }
    }

    /// <summary>A comment, passed over whole, or a value a name of the component gives, up to what names it.</summary>
    private static readonly Regex Bindings = LinearRegex.Compile(@"/\*(?:[^*]|\*+[^*/])*\*+/|//[^\n]*|\bv-bind\s*(?<open>\()");

    /// <summary>The names <paramref name="template"/> writes: linear in the template.</summary>
    /// <param name="markup">The component's file.</param>
    /// <param name="template">Its template block.</param>
    /// <param name="typescript">Whether its code is TypeScript, as its script's is.</param>
    /// <param name="shapes">Told what else the grammar says of its code (<see cref="JsSites.Of"/>).</param>
    /// <param name="marks">Told of each component named in a way no compiler reads.</param>
    public static List<JsSite> Read(MarkupText markup, MarkupElement template, bool typescript, JsShapes shapes, List<ExtractDynamic> marks)
    {
        var sites = new List<JsSite>();
        var verbatim = 0L;
        var uncompiled = new List<(long Start, long End)>();

        foreach (var element in markup.Elements.Where(element => markup.Inside(element, template)))
        {
            // What v-pre stands on is written out as it is, and is no code.
            if (element.Start < verbatim)
            {
                continue;
            }

            if (element.Attribute("v-pre") is not null)
            {
                verbatim = Math.Max(element.Close, element.OpenEnd);
                uncompiled.Add((element.Start, verbatim));
                continue;
            }

            if (!Compiled.Contains(element.Tag))
            {
                Tag(element);
            }
            else if (element.Tag == "component" && element.Attribute("is") is { } named && (named.Contains('-', StringComparison.Ordinal) || named.Any(char.IsAsciiLetterUpper)))
            {
                marks.Add(new ExtractDynamic(element.Line, $"the component '{ExtractText.Whole(named)}' is named by a string, which Vue looks for as the template runs: linked to nothing - write it as ':is' the component", Named));
            }

            foreach (var attribute in element.Attributes)
            {
                Argument(attribute, element);

                if (MarkupDialect.Vue.Role(attribute) != MarkupRole.None && !string.IsNullOrWhiteSpace(attribute.Value))
                {
                    Code(attribute.ValueAt, EndOf(attribute, element));
                }
            }
        }

        var past = 0;

        foreach (var (start, end) in markup.Texts.Where(text => text.Start >= template.OpenEnd && text.End <= template.Close))
        {
            // Both in the order they are written, so each is passed once.
            while (past < uncompiled.Count && uncompiled[past].End <= start)
            {
                past++;
            }

            if (past < uncompiled.Count && uncompiled[past].Start <= start)
            {
                continue;
            }

            foreach (Match match in MarkupTemplates.Mustaches.Matches(markup.Text.Slice(start, end)))
            {
                var code = match.Groups["code"];
                Code(start + code.Index, start + code.Index + code.Length);
            }
        }

        return sites;

        // A tag of several names (Form.Input) is what the last one is of the ones before it.
        void Tag(MarkupElement element)
        {
            var (at, names) = (element.Start + 1, element.Tag.Split('.'));

            for (var part = 0; part < names.Length; at += names[part++].Length + 1)
            {
                Work.Step();

                if (names[part].Length > 0)
                {
                    sites.Add(new JsSite(names.Length == 1 ? element.Tag : names[part], part == names.Length - 1 ? JsSiteRole.Make : JsSiteRole.Read, at, element.Line) { Markup = names.Length == 1, Member = part > 0 });
                }
            }
        }

        // What the attribute's name says: a dynamic argument's code, else the prop, the event or the slot past the directive's sign.
        void Argument(MarkupAttribute attribute, MarkupElement element)
        {
            var written = attribute.Written;
            var open = written.IndexOf('[', StringComparison.Ordinal);
            var close = written.LastIndexOf(']');

            if (open > 0 && close > open + 1 && written[open - 1] is ':' or '@' or '#' or '.')
            {
                Code(attribute.NameAt + open + 1, attribute.NameAt + close);
                return;
            }

            // A directive of the project's own is a value of it, vFocus as v-focus.
            if (written.StartsWith("v-", StringComparison.Ordinal) && written[..(written.AsSpan().IndexOfAny(':', '.') is var said and >= 0 ? said : written.Length)] is { Length: > 2 } directive && !Directives.Contains(directive[2..]))
            {
                sites.Add(new JsSite(directive, JsSiteRole.Read, attribute.NameAt, attribute.Line));
                return;
            }

            // With no argument, v-model hands the component the prop modelValue, and v-bind each the value holds.
            if (written is "v-model" || written.StartsWith("v-model.", StringComparison.Ordinal))
            {
                sites.Add(new JsSite("modelValue", JsSiteRole.Read, attribute.NameAt, attribute.Line) { Markup = true, Member = true });
                return;
            }

            if (written is "v-bind" && element.Tag.Any(character => character is '-' or '.' || char.IsAsciiLetterUpper(character)))
            {
                marks.Add(new ExtractDynamic(attribute.Line, $"'{ExtractText.Whole(element.Tag)}' is handed the props a value holds, and which those are only its type tells: linked to none of them", Handed));
                return;
            }

            var from = written switch
            {
                [':' or '@' or '#', ..] => 1,
                ['v', '-', ..] => written.IndexOf(':', StringComparison.Ordinal) + 1,
                _ => -1,
            };
            var name = from < 0 ? written : from == 0 ? string.Empty : written[from..(written.IndexOf('.', from) is var modifier and >= 0 ? modifier : written.Length)];

            if (name.Length > 0)
            {
                sites.Add(new JsSite(name, JsSiteRole.Read, attribute.NameAt + Math.Max(from, 0), attribute.Line) { Markup = true, Member = true });
            }
        }

        // Where the attribute's value ends as the file writes it, whose references of characters its value holds read.
        long EndOf(MarkupAttribute attribute, MarkupElement element)
        {
            var quote = attribute.ValueAt > 0 ? markup.Text[attribute.ValueAt - 1] : ' ';
            var end = quote is '"' or '\'' ? markup.Text.Find(quote, attribute.ValueAt, element.OpenEnd) : attribute.ValueAt + attribute.Value.Length;
            return end < 0 ? element.OpenEnd : Math.Min(end, element.OpenEnd);
        }

        void Code(long start, long end)
        {
            foreach (var site in JsSites.Of(JsLexer.Scan(markup.Text, start, end, markup.Lines, markup: false, null), markup: false, typescript, shapes))
            {
                // A character written by its reference (&amp;amp;) is no name.
                if (site.At == 0 || markup.Text[site.At - 1] != '&' || site.At + site.Name.Length >= end || markup.Text[site.At + site.Name.Length] != ';')
                {
                    sites.Add(site);
                }
            }
        }
    }
}
