namespace DssHarness.Core.Codebase.Languages;

/// <summary>What an element does with the file an address of it names.</summary>
internal enum MarkupAddressUse
{
    /// <summary>It makes the file part of the page - a script, a style sheet - so what that declares is the page's to name.</summary>
    Loads,

    /// <summary>It shows the file - an image, a film, a drawing - which declares nothing the page names.</summary>
    Shows,

    /// <summary>It goes to a page, or holds one of its own: one whose names are not this page's, and which a folder's address may name.</summary>
    Opens,
}

/// <summary>One address an element names a file by.</summary>
/// <param name="Written">The address, its character references read.</param>
/// <param name="Line">The line its attribute's name stands on.</param>
/// <param name="Use">What the element does with the file.</param>
internal readonly record struct MarkupAddress(string Written, int Line, MarkupAddressUse Use);

/// <summary>
/// The addresses an element names files by, as HTML and SVG define its attributes: the one table of them, read for a page
/// and for the HTML a Markdown document writes. An address a browser only tells of or sends to - a form's <c>action</c>, a
/// quotation's <c>cite</c>, a <c>ping</c> - names what a server answers with, and is none.
/// </summary>
internal static class MarkupAddresses
{
    /// <summary>The address SVG writes on any element, as its <c>href</c> before SVG 2.</summary>
    private const string Linked = "xlink:href";

    /// <summary>The attributes whose value is one address, by the elements HTML and SVG give them to.</summary>
    private static readonly Dictionary<(string Element, string Attribute), MarkupAddressUse> Single = new()
    {
        [("script", "src")] = MarkupAddressUse.Loads,
        [("script", "href")] = MarkupAddressUse.Loads,
        [("script", Linked)] = MarkupAddressUse.Loads,
        [("link", "href")] = MarkupAddressUse.Loads,
        [("audio", "src")] = MarkupAddressUse.Shows,
        [("body", "background")] = MarkupAddressUse.Shows,
        [("feimage", "href")] = MarkupAddressUse.Shows,
        [("image", "href")] = MarkupAddressUse.Shows,
        [("img", "src")] = MarkupAddressUse.Shows,
        [("input", "src")] = MarkupAddressUse.Shows,
        [("source", "src")] = MarkupAddressUse.Shows,
        [("table", "background")] = MarkupAddressUse.Shows,
        [("td", "background")] = MarkupAddressUse.Shows,
        [("th", "background")] = MarkupAddressUse.Shows,
        [("track", "src")] = MarkupAddressUse.Shows,
        [("use", "href")] = MarkupAddressUse.Shows,
        [("video", "poster")] = MarkupAddressUse.Shows,
        [("video", "src")] = MarkupAddressUse.Shows,
        [("a", "href")] = MarkupAddressUse.Opens,
        [("a", Linked)] = MarkupAddressUse.Opens,
        [("area", "href")] = MarkupAddressUse.Opens,
        [("embed", "src")] = MarkupAddressUse.Opens,
        [("frame", "src")] = MarkupAddressUse.Opens,
        [("iframe", "src")] = MarkupAddressUse.Opens,
        [("object", "data")] = MarkupAddressUse.Opens,
    };

    /// <summary>The attributes whose value is a list of addresses, each with the size it is for, and the elements HTML gives them to.</summary>
    private static readonly HashSet<(string Element, string Attribute)> Sized = [("img", "srcset"), ("source", "srcset"), ("link", "imagesrcset")];

    /// <summary>The addresses <paramref name="element"/> names files by, in the order its tag writes them: its <c>style</c>'s among them.</summary>
    /// <param name="element">An element of a page, its names as HTML has them.</param>
    public static IEnumerable<MarkupAddress> Of(MarkupElement element)
    {
        ArgumentNullException.ThrowIfNull(element);

        foreach (var attribute in element.Attributes)
        {
            if (Single.TryGetValue((element.Name, attribute.Name), out var use))
            {
                yield return new MarkupAddress(attribute.Value, attribute.Line, use);
                continue;
            }

            IEnumerable<string> shown = attribute.Name == Linked ? [attribute.Value]
                : attribute.Name == "style" ? CssReading.Addresses(attribute.Value)
                : Sized.Contains((element.Name, attribute.Name)) ? Candidates(attribute.Value)
                : [];

            foreach (var address in shown)
            {
                yield return new MarkupAddress(address, attribute.Line, MarkupAddressUse.Shows);
            }
        }
    }

    /// <summary>
    /// The addresses of <paramref name="written"/>, a <c>srcset</c>'s value, as HTML parses one: each the text up to a
    /// blank, so it may hold commas - but those it ends with, which end its entry - and then, up to a comma outside
    /// parentheses, the size it is for.
    /// </summary>
    private static IEnumerable<string> Candidates(string written)
    {
        for (var at = 0; ;)
        {
            while (at < written.Length && (written[at] == ',' || char.IsWhiteSpace(written[at])))
            {
                at++;
            }

            if (at == written.Length)
            {
                yield break;
            }

            var start = at;

            while (at < written.Length && !char.IsWhiteSpace(written[at]))
            {
                at++;
            }

            var address = written[start..at].TrimEnd(',');
            yield return address;

            if (address.Length < at - start)
            {
                continue;
            }

            for (var inside = false; at < written.Length && (inside || written[at] != ','); at++)
            {
                inside = written[at] == '(' || (inside && written[at] != ')');
            }
        }
    }
}
