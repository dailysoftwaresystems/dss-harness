using System.Text.RegularExpressions;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What a framework's template says, read alike for a Vue component's template block and an Angular template file, its
/// dialect's table saying each framework's own syntax and this reader naming none: each element by the markup's one rule
/// (<see cref="MarkupDialect.Read"/> - its tag, its classes and its id), and the code its attributes and its texts hold given
/// the JavaScript reader for the literals and the paths it holds (<see cref="EmbeddedCode.Script"/>): a handler, a binding's, a loop's
/// and a structural directive's expressions, a <c>{{ }}</c> in a text and, where the dialect interpolates them, in an attribute's value, each with its
/// pipes an instantiates of the pipe by its name (<see cref="MarkupDialect.Expression"/>), and each control-flow block's
/// header. What the names of that code mean is no reader's to say.
/// </summary>
internal static class MarkupTemplates
{
    /// <summary>
    /// The code the template holds, in one walk over its elements and its texts in the order they are written - every element
    /// where <paramref name="inside"/> is null, else those written inside it: each element read by the markup's one rule, its
    /// tag and its classes and id references of the node <paramref name="within"/> gives it; each text's and each attribute's
    /// code, each piece the body of a function of its own, the code of the node the innermost element around it is held by - a text's as its element's is - and each
    /// pipe it names an instantiates of the pipe. Answers those functions.
    /// </summary>
    /// <param name="markup">The markup read.</param>
    /// <param name="dialect">The kind of markup, whose table is read.</param>
    /// <param name="component">The node the template's code is the code of where no element around it says another: a Vue component, an Angular template file's own node.</param>
    /// <param name="references">Where the elements' and the pipes' references go.</param>
    /// <param name="inside">The element the template is written inside, a Vue template block; null for the whole markup.</param>
    /// <param name="within">The node each element's references and the code it holds are the code of, where the markup's own sections say - a page's landmarks and ids; null for the component's alone.</param>
    public static List<CodeRegion> Read(MarkupText markup, MarkupDialect dialect, QualifiedName component, List<ExtractReference> references, MarkupElement? inside, Func<MarkupElement, QualifiedName>? within = null)
    {
        ArgumentNullException.ThrowIfNull(markup);
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(references);

        var elements = markup.Elements;
        var regions = new List<CodeRegion>();
        var texts = markup.Texts.Where(text => inside is null || text.Start >= inside.OpenEnd && text.End <= inside.Close).ToList();
        var blocks = dialect.Blocks(markup).ToList();

        // The elements open where the walk stands, the innermost on top: what holds a text's code.
        var holding = new Stack<MarkupElement>();
        var nextBlock = 0;
        var nextText = 0;

        for (var at = 0; at <= elements.Count; at++)
        {
            var start = at < elements.Count ? elements[at].Start : long.MaxValue;

            // Each run of text before the element, in the elements around it: its blocks and its {{ }}, in the order they are written.
            for (; nextText < texts.Count && texts[nextText].Start < start; nextText++)
            {
                var (textStart, textEnd) = texts[nextText];
                Leave(textStart);
                var holder = holding.Count > 0 ? Holder(holding.Peek()) : component;
                var mustaches = Mustaches.Matches(markup.Text.Slice(textStart, textEnd)).Select(match => (At: textStart + match.Groups["code"].Index, match.Groups["code"].Value)).ToList();
                var headers = new List<MarkupBlock>();

                for (; nextBlock < blocks.Count && blocks[nextBlock].At < textEnd; nextBlock++)
                {
                    headers.Add(blocks[nextBlock]);
                }

                var mustache = 0;
                var header = 0;

                while (mustache < mustaches.Count || header < headers.Count)
                {
                    if (header < headers.Count && (mustache >= mustaches.Count || headers[header].At < mustaches[mustache].At))
                    {
                        Block(headers[header], holder);
                        header++;
                        continue;
                    }

                    Code(holder, mustaches[mustache].At, mustaches[mustache].Value);
                    mustache++;
                }
            }

            if (at == elements.Count)
            {
                break;
            }

            var element = elements[at];

            if (inside is not null && !markup.Inside(element, inside))
            {
                continue;
            }

            Leave(element.Start);
            var holds = Holder(element);
            dialect.Read(element, holds, references);

            foreach (var attribute in element.Attributes)
            {
                var role = dialect.Role(attribute);

                if (string.IsNullOrWhiteSpace(attribute.Value))
                {
                    continue;
                }

                switch (role)
                {
                    case MarkupRole.Loop:
                        foreach (var piece in dialect.Bound(attribute.Value)?.Codes ?? [])
                        {
                            Code(holds, attribute.ValueAt + piece.At, piece.Code);
                        }

                        break;

                    case MarkupRole.Handler:
                        regions.Add(new CodeRegion(holds, attribute.ValueAt, attribute.Value));
                        break;

                    case MarkupRole.Binding:
                        Code(holds, attribute.ValueAt, attribute.Value);
                        break;

                    // An attribute's own {{ }} - title="{{ name }}" - where the dialect reads one as code.
                    case MarkupRole.None when dialect.InterpolatesAttributes:
                        foreach (Match match in Mustaches.Matches(attribute.Value))
                        {
                            Code(holds, attribute.ValueAt + match.Groups["code"].Index, match.Groups["code"].Value);
                        }

                        break;

                    default:
                        break;
                }
            }

            if (element.Close > element.OpenEnd)
            {
                holding.Push(element);
            }
        }

        return regions;

        // Leaves the elements that end at or before the place.
        void Leave(long offset)
        {
            while (holding.Count > 0 && Math.Max(holding.Peek().Close, holding.Peek().OpenEnd) <= offset)
            {
                holding.Pop();
            }
        }

        QualifiedName Holder(MarkupElement element) => within?.Invoke(element) ?? component;

        // One control-flow block's header: its code read around it, its names and its view's declared over its body, and the code
        // its header reads with them.
        void Block(MarkupBlock block, QualifiedName holder)
        {
            foreach (var piece in block.Binding?.Codes ?? [])
            {
                Code(holder, block.ExpressionAt + piece.At, piece.Code);
            }
        }

        // An expression of the markup, the code of <paramref name="node"/>: its pipes each an instantiates of the pipe it names, the
        // code its dialect compiles it to a piece of its own.
        void Code(QualifiedName node, long offset, string written)
        {
            var expression = dialect.Expression(written);

            foreach (var pipe in expression.Pipes)
            {
                references.Add(new ExtractReference(node, CodeEdgeKinds.Instantiates, $"|{pipe.Name}", markup.LineAt(offset + pipe.At)));
            }

            if (!string.IsNullOrWhiteSpace(expression.Code))
            {
                regions.Add(new CodeRegion(node, offset, $"({expression.Code});"));
            }
        }
    }

    /// <summary>A <c>{{ }}</c> a template's text or an attribute's value holds, over lines or on one: an Angular template's tag, which a class attribute writes a name into (<see cref="MarkupDialect.Angular"/>).</summary>
    internal static readonly Regex Mustaches = LinearRegex.Compile(@"\{\{(?<code>.*?)\}\}", RegexOptions.Singleline);
}
