using System.Text.RegularExpressions;
using System.Xml;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>What an XML file is for, where its extension says: what its own elements and attributes mean.</summary>
internal enum XmlKind
{
    /// <summary>Any other: its elements mean what their namespaces say.</summary>
    Data,

    /// <summary>A <c>.props</c> or a <c>.targets</c>, which MSBuild projects import.</summary>
    Build,

    /// <summary>A .NET <c>.config</c>.</summary>
    Configuration,

    /// <summary>A <c>.nuspec</c>.</summary>
    Package,

    /// <summary>A <c>.resx</c>.</summary>
    Resources,

    /// <summary>A view, in <c>.xaml</c> or Avalonia's <c>.axaml</c>.</summary>
    View,

    /// <summary>A WiX <c>.wxs</c> or <c>.wxi</c>.</summary>
    Installer,
}

/// <summary>
/// The references to other files an XML file makes, told as its reader goes through it: those its elements' namespaces
/// define - XInclude's, a schema's, WSDL's, a style sheet's, RELAX NG's and WiX's - the schemas an element says it is
/// written by, the style sheet its instructions name, what a PHPUnit configuration loads before its tests, and those of
/// the formats an extension tells - and, of a file refused for its document type, as each but a project's is, those its
/// declarations name, none of which is ever opened. Where one begins is its format's to say: beside the file, or at a root, in an assembly or below
/// a value only its build knows, which makes it a path looked for anywhere.
/// </summary>
/// <param name="kind">What the file is for.</param>
/// <param name="links">What keeps what each names.</param>
internal sealed class XmlReferences(XmlKind kind, FileLinks links)
{
    /// <summary>The namespace of the attributes an element says by which schemas it is written with.</summary>
    private const string Instance = "http://www.w3.org/2001/XMLSchema-instance";

    private const string Schema = "http://www.w3.org/2001/XMLSchema";
    private const string Transform = "http://www.w3.org/1999/XSL/Transform";
    private const string Service = "http://schemas.xmlsoap.org/wsdl/";
    private const string Service2 = "http://www.w3.org/ns/wsdl";
    private const string RelaxNg = "http://relaxng.org/ns/structure/1.0";

    /// <summary>The attribute each element that refers to another file names it by, by the element's namespace - none where its format has none - and name.</summary>
    private static readonly Dictionary<(string Namespace, string Element), string> Referring = new()
    {
        [("http://www.w3.org/2001/XInclude", "include")] = "href",
        [(Schema, "include")] = "schemaLocation",
        [(Schema, "import")] = "schemaLocation",
        [(Schema, "redefine")] = "schemaLocation",
        [(Schema, "override")] = "schemaLocation",
        [(Transform, "import")] = "href",
        [(Transform, "include")] = "href",
        [(Transform, "import-schema")] = "schema-location",
        [(Service, "import")] = "location",
        [(Service2, "import")] = "location",
        [(Service2, "include")] = "location",
        [(RelaxNg, "include")] = "href",
        [(RelaxNg, "externalRef")] = "href",
        [(string.Empty, "phpunit")] = "bootstrap",
    };

    /// <summary>The attributes a view names a file by: a dictionary's, an image's, a page's, a window's icon.</summary>
    private static readonly string[] Viewed = ["Source", "ImageSource", "UriSource", "StartupUri", "NavigateUri", "Icon"];

    /// <summary>What an instruction's data gives as its <c>href</c>.</summary>
    private static readonly Regex Href = LinearRegex.Compile("""(?:^|\s)href\s*=\s*(?<quoted>"[^"]*"|'[^']*')""");

    /// <summary>A value a WiX compiler or binder puts in a path: <c>$(var.Name)</c>, <c>!(bindpath.Name)</c>.</summary>
    private static readonly Regex WixValue = LinearRegex.Compile(@"[$!]\([^)]*\)");

    /// <summary>A value NuGet puts in a path: <c>$configuration$</c>.</summary>
    private static readonly Regex Token = LinearRegex.Compile(@"\$[^$\s]+\$");

    /// <summary>An address of a file of the program itself, at its root, or of the assembly or the package it names.</summary>
    private static readonly Regex Packed = LinearRegex.Compile(@"^(?:pack://application:,,,|pack://siteoforigin:,,,|ms-appx(?:-web)?://)(?<rest>/.*)$", RegexOptions.IgnoreCase);

    /// <summary>The assembly a WPF address names before the path of a file in it: <c>/Name;component/a.xaml</c>, a version or a key between them or none.</summary>
    private static readonly Regex Component = LinearRegex.Compile("^/?(?<assembly>[^/;]+);(?:[^/]*;)?component/(?<file>.+)$", RegexOptions.IgnoreCase);

    /// <summary>The assembly an Avalonia address names, with the path of a file in it.</summary>
    private static readonly Regex Avalonia = LinearRegex.Compile("^avares://(?<assembly>[^/]+)/(?<file>.+)$", RegexOptions.IgnoreCase);

    /// <summary>Reads the instruction <paramref name="target"/> with <paramref name="data"/>, on <paramref name="line"/>: the style sheet a file names itself, and what a WiX one includes.</summary>
    public void Instruction(string target, string data, int line)
    {
        if (target == "xml-stylesheet" && Href.Match(data) is { Success: true } sheet)
        {
            Refer(sheet.Groups["quoted"].Value[1..^1], line);
        }
        else if (target == "include" && kind == XmlKind.Installer)
        {
            Path(WixValue.Replace(data.Trim().Trim('"', '\''), PathText.Unseen), line);
        }
    }

    /// <summary>Reads the element <paramref name="reader"/> stands on, on <paramref name="line"/>, inside the element named <paramref name="within"/>, and leaves the reader there.</summary>
    public void Element(XmlReader reader, string? within, int line)
    {
        if (!reader.HasAttributes)
        {
            return;
        }

        // Each schema after the namespace it is of.
        foreach (var location in (reader.GetAttribute("schemaLocation", Instance) ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where((_, at) => at % 2 == 1))
        {
            Refer(location, line);
        }

        Refer(reader.GetAttribute("noNamespaceSchemaLocation", Instance), line);

        if (Referring.TryGetValue((reader.NamespaceURI, reader.LocalName), out var attribute))
        {
            Refer(reader.GetAttribute(attribute), line);
        }

        switch (kind)
        {
            case XmlKind.Configuration:
                Beside(reader.GetAttribute("configSource"), line);

                if (reader.LocalName == "appSettings")
                {
                    Beside(reader.GetAttribute("file"), line);
                }

                break;

            case XmlKind.Package when reader.LocalName == "file" && within == "files" && reader.GetAttribute("src") is { } packed:
                // NuGet puts its values in first, then reads each source a semicolon parts, the separators it begins with
                // taken off: one a value begins may begin in any folder (FileLinks.Pattern).
                foreach (var source in Token.Replace(packed, PathText.Unseen).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    links.Pattern(source.TrimStart('/', '\\'), line);
                }

                break;

            case XmlKind.View:
                foreach (var name in Viewed)
                {
                    View(reader.GetAttribute(name), line);
                }

                break;

            case XmlKind.Installer:
                Path(WixValue.Replace(reader.GetAttribute("Source") ?? reader.GetAttribute("SourceFile") ?? string.Empty, PathText.Unseen), line);
                break;
        }
    }

    /// <summary>
    /// Reads <paramref name="value"/>, which begins on <paramref name="line"/>: the whole of what a <c>.resx</c> that keeps
    /// a resource in a file gives for it - the file's path beside it, in quotes or none, before what the resource is.
    /// </summary>
    public void Resource(string value, int line)
        => Beside(value.Trim() is ['"', .. var quoted] ? quoted.Split('"', 2)[0] : value.Split(';', 2)[0], line);

    /// <summary>
    /// Reads the document type declaration that begins at <paramref name="at"/> of <paramref name="text"/> for the files it
    /// names - its own rest, and each entity it declares, parameters and data among them: the literal after
    /// <c>SYSTEM</c>, and the second after <c>PUBLIC</c>. It ends at the first <c>&gt;</c> outside its brackets; a comment
    /// and an instruction in it are passed over.
    /// </summary>
    /// <param name="text">The file's text.</param>
    /// <param name="at">Where its <c>&lt;!DOCTYPE</c> stands.</param>
    public void DocumentType(CodeText text, long at)
    {
        var inside = false;

        // How many literals on the next system identifier is: 0 where none is due.
        var due = 0;

        for (at++; at < text.Length; at++)
        {
            switch (text[at])
            {
                case '<' when text.At(at, "<!--") || text.At(at, "<?"):
                    var close = text.At(at, "<?") ? "?>" : "-->";
                    at = text.IndexOf(close, at + 2) is var closed and >= 0 ? closed + close.Length - 1 : text.Length;
                    break;

                case '[' or ']':
                    inside = text[at] == '[';
                    break;

                case '>' when !inside:
                    return;

                case '<' or '>':
                    due = 0;
                    break;

                case '"' or '\'':
                    var end = text.IndexOf(text[at], at + 1);

                    if (end < 0)
                    {
                        return;
                    }

                    if (due == 1)
                    {
                        Refer(text.Slice(at + 1, end), text.LineIndex.LineAt(at));
                    }

                    due = Math.Max(due - 1, 0);
                    at = end;
                    break;

                case 'S' or 'P' when char.IsWhiteSpace(text[at - 1]) && (text.At(at, "SYSTEM") || text.At(at, "PUBLIC")):
                    due = text[at] == 'S' ? 1 : 2;
                    break;
            }
        }
    }

    /// <summary>Adds what <paramref name="written"/>, a URI, names; nothing where there is none.</summary>
    private void Refer(string? written, int line)
    {
        if (written is not null && FileAddress.Of(written) is { } address)
        {
            links.Add(address, line);
        }
    }

    /// <summary>Adds the file <paramref name="written"/>, a path, names beside this one; nothing where there is none, or it is the machine's.</summary>
    private void Beside(string? written, int line)
    {
        if (written is not null && FileAddress.OfPath(written) is { Rooted: false } address)
        {
            links.Add(address, line);
        }
    }

    /// <summary>Adds what the path <paramref name="written"/> names from wherever its build begins, where it says a file or a value is part of its name.</summary>
    private void Path(string written, int line)
    {
        if (FileAddress.OfPath(written) is { } address && (address.HasExtension || address.Names.Contains(PathText.Unseen, StringComparison.Ordinal)))
        {
            links.Add(PathText.Of(address.Names, line, node: null));
        }
    }

    /// <summary>
    /// Adds what a view's <paramref name="written"/> names: no web address's, and nothing a markup extension gives
    /// (<c>{Binding x}</c>). Whether it begins beside the view, at its project's root or among what the build collects is
    /// its framework's to say; one in an assembly it names is looked for below a folder of that name, as a project's is
    /// called most often, and anywhere.
    /// </summary>
    private void View(string? written, int line)
    {
        if (written is null || written.TrimStart().StartsWith('{'))
        {
            return;
        }

        var local = Packed.Match(written.Trim()) is { Success: true } packed ? packed.Groups["rest"].Value : written.Trim();
        var named = Component.Match(local) is { Success: true } component ? component : Avalonia.Match(local);

        if (FileAddress.Of(named.Success ? named.Groups["file"].Value : local) is not { HasExtension: true } address)
        {
            return;
        }

        Path(address.Names, line);

        if (named.Success)
        {
            Path($"{named.Groups["assembly"].Value}/{address.Names}", line);
        }
    }
}
