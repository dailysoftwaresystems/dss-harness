using AngleSharp.Html.Parser;

namespace DssHarness.Core.Web.Html;

/// <summary>What HTML says of an element by its name, each a question a reader asks of the elements open around a tag.</summary>
[Flags]
internal enum HtmlKinds
{
    /// <summary>Nothing a reader asks for.</summary>
    None = 0,

    /// <summary>One of HTML's special elements, which an end tag of another name never closes on its way.</summary>
    Special = 1,

    /// <summary>One an end tag looks no further than for the element it closes.</summary>
    Scope = 1 << 1,

    /// <summary>One a paragraph's closing looks no further than.</summary>
    ButtonScope = 1 << 2,

    /// <summary>One an item's end tag looks no further than.</summary>
    ListScope = 1 << 3,

    /// <summary>One a table's parts look no further than.</summary>
    TableScope = 1 << 4,

    /// <summary>One an item's closing by the next item looks no further than: a special element but those an item may be written in, and the items themselves.</summary>
    ItemBarrier = 1 << 5,

    /// <summary>One that says how what is written in it is read: a table and its parts, a select, a template, the page's own parts.</summary>
    Mode = 1 << 6,

    /// <summary>One whose start tag closes a paragraph left open.</summary>
    ClosesParagraph = 1 << 7,
}

/// <summary>
/// What HTML says of its elements by their names - which hold nothing, whose text is raw, and what each is to the elements
/// open around it: the one table of it, for every reader of markup's tokens - a fetched page's (<see cref="PageTree"/>) and
/// the graph's reading of a markup file.
/// </summary>
internal static class HtmlElements
{
    /// <summary>The elements no end tag closes, as HTML has them.</summary>
    private static readonly HashSet<string> Void = new(StringComparer.Ordinal)
    {
        "area", "base", "basefont", "bgsound", "br", "col", "embed", "frame", "hr", "img", "input", "keygen", "link", "meta", "param", "source",
        "track", "wbr",
    };

    /// <summary>The elements whose text is raw, each with how the tokenizer reads it.</summary>
    private static readonly Dictionary<string, HtmlParseMode> Raw = new(StringComparer.Ordinal)
    {
        ["script"] = HtmlParseMode.Script,
        ["style"] = HtmlParseMode.Rawtext,
        ["xmp"] = HtmlParseMode.Rawtext,
        ["iframe"] = HtmlParseMode.Rawtext,
        ["noembed"] = HtmlParseMode.Rawtext,
        ["noframes"] = HtmlParseMode.Rawtext,
        ["textarea"] = HtmlParseMode.RCData,
        ["title"] = HtmlParseMode.RCData,
        ["plaintext"] = HtmlParseMode.Plaintext,
    };

    /// <summary>What each element is to those open around it; one not here is none of it.</summary>
    private static readonly Dictionary<string, HtmlKinds> Kinds = Table();

    /// <summary>Whether no end tag closes <paramref name="name"/>.</summary>
    public static bool IsVoid(string name) => Void.Contains(name);

    /// <summary>How the tokenizer reads the text of <paramref name="name"/>, whose text is raw; <see langword="null"/> where it is markup.</summary>
    public static HtmlParseMode? RawText(string name) => Raw.TryGetValue(name, out var mode) ? mode : null;

    /// <summary>What <paramref name="name"/> is to the elements open around it.</summary>
    public static HtmlKinds KindsOf(string name) => Kinds.GetValueOrDefault(name);

    /// <summary>Whether the start tag of <paramref name="name"/> closes a paragraph left open.</summary>
    public static bool ClosesParagraph(string name) => KindsOf(name).HasFlag(HtmlKinds.ClosesParagraph);

    private static Dictionary<string, HtmlKinds> Table()
    {
        var table = new Dictionary<string, HtmlKinds>(StringComparer.Ordinal);

        void Say(HtmlKinds kinds, string names)
        {
            foreach (var name in names.Split(' '))
            {
                table[name] = table.GetValueOrDefault(name) | kinds;
            }
        }

        const string Barriers =
            "applet area article aside base basefont bgsound blockquote body br button caption center col colgroup details dir dl embed fieldset "
            + "figcaption figure footer form frame frameset h1 h2 h3 h4 h5 h6 head header hgroup hr html iframe img input keygen link listing main "
            + "marquee menu meta nav noembed noframes noscript object ol param plaintext pre script search section select source style summary table "
            + "tbody td template textarea tfoot th thead title tr track ul wbr xmp";

        Say(HtmlKinds.Special | HtmlKinds.ItemBarrier, Barriers);
        Say(HtmlKinds.Special, "address div p li dd dt");
        Say(HtmlKinds.Scope | HtmlKinds.ButtonScope | HtmlKinds.ListScope, "applet caption html table td th marquee object template");
        Say(HtmlKinds.ButtonScope, "button svg math");
        Say(HtmlKinds.ListScope, "ol ul");
        Say(HtmlKinds.TableScope, "html table template");
        Say(HtmlKinds.Mode, "select td th tr tbody thead tfoot caption colgroup table template head body frameset html");
        Say(
            HtmlKinds.ClosesParagraph,
            "address article aside blockquote center details dialog dir div dl fieldset figcaption figure footer form h1 h2 h3 h4 h5 h6 header hgroup "
                + "hr main menu nav ol p pre listing search section summary table ul plaintext xmp li dd dt");
        return table;
    }
}
