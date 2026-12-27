using System.Text.RegularExpressions;
using System.Xml;
using DssHarness.Core.Build;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// An XML data file - <c>.xml</c>, <c>.config</c>, <c>.props</c>, <c>.targets</c>, <c>.resx</c>, <c>.xaml</c>,
/// <c>.axaml</c>, <c>.manifest</c>, <c>.nuspec</c>, <c>.xsd</c>, <c>.xsl</c>, <c>.xslt</c>, <c>.rng</c>, <c>.wsdl</c>,
/// <c>.wxs</c> and <c>.wxi</c>, but an MSBuild project or solution, which its own extractor reads - read as the
/// data it holds, its nodes made as every data file's are (<see cref="DataNodes"/>): the root element a <c>section</c>
/// over the file, each element with an id-like attribute - <c>name</c>, <c>key</c>, <c>id</c>, <c>x:Name</c> - a
/// <c>member</c> SubKind <c>element</c> named by its path and that attribute, a <c>.resx</c>'s <c>data name=</c>, a
/// <c>.props</c> or <c>.targets</c>'s <c>PropertyGroup</c> children and a <c>.config</c>'s <c>appSettings</c>
/// <c>&lt;add key&gt;</c> and <c>connectionStrings</c> <c>&lt;add name&gt;</c> members SubKind <c>key</c> named by the key
/// they are - each key's path written by the one owner of the join (the DataNodes.Key a reader hands places to), a key
/// holding a dot one
/// place quoted in brackets, <c>appSettings["Serilog.MinimumLevel"]</c> and a <c>.resx</c>'s <c>["button1.Text"]</c>. Each
/// reference it makes of another file is kept as its format means it (<see cref="XmlReferences"/>), and a <c>.props</c>
/// or <c>.targets</c> says of other files what a project does (<see cref="MsbuildItems"/>). A view's root's
/// <c>x:Class</c> makes the root a <c>type</c> marked a part of that C# type, which the linker joins
/// to it, and each element it names by <c>x:Name</c> a field of that type, of the element's type, as the build generates
/// one - which its code-behind reaches by the field's name, as it reaches any field of its own. Every element is read,
/// however deep; a <c>.props</c> or <c>.targets</c> as MSBuild reads it, a DTD of it read past
/// (<see cref="MSBuildXml"/>), and any other file with a DTD is refused, nothing in it read but the files its DTD names,
/// none of which is opened; where a file stops reading as XML, what was read before is kept and the line it stops at is
/// marked dynamic, with the reader's reason.
/// </summary>
public sealed class XmlExtractor : ICodeGraphExtractor
{
    /// <summary>The attributes an element is named by, in the order they are looked for.</summary>
    private static readonly string[] Named = ["name", "key", "id"];

    /// <summary>The kind of the mark of a DTD the reader refuses, the sign of the limit of the help that says so (<see cref="CodeGraphLimit.Signs"/>).</summary>
    internal const string RefusedDtd = "dtd";

    /// <summary>How a DTD begins.</summary>
    private const string DocumentType = "<!DOCTYPE";

    /// <summary>What the id of each node of a view begins with, as every id does with its language's name.</summary>
    private const string Prefix = "xml:";

    /// <inheritdoc/>
    public string Language => "xml";

    /// <inheritdoc/>
    /// <remarks>A <c>.props</c> or <c>.targets</c>'s <c>Using</c> item's names, read as C# reads a using directive's (<see cref="MsbuildItems"/>); every other XML file writes none.</remarks>
    public IReadOnlyList<string> NamesReadBy(string path) => KindOf(path) == XmlKind.Build ? [UsingNames.CSharp.Language] : [];

    /// <inheritdoc/>
    /// <remarks>
    /// A <c>.props</c> or a <c>.targets</c>'s keys - each a child of a <c>PropertyGroup</c>, a property - by MSBuild's rule, without
    /// regard to case (<see cref="MsbuildItems.OfBuildFile"/>); every other file's names as they are written.
    /// </remarks>
    public NameCase NameCaseOf(string path, CodeText? text = null) => KindOf(path) == XmlKind.Build ? MsbuildItems.OfBuildFile : NameCase.Exact;

    /// <inheritdoc/>
    public bool SaysWhatProjectsTakeIn(string path) => IsBuild(path);

    /// <summary>Whether the file at <paramref name="path"/> is one projects import, a <c>.props</c> or a <c>.targets</c>, whose items say what they take in.</summary>
    internal static bool IsBuild(string path) => KindOf(path) == XmlKind.Build;

    /// <summary>The kind of XML file the file at <paramref name="path"/> is, by its extension.</summary>
    /// <param name="path">The file's path.</param>
    private static XmlKind KindOf(string path)
    {
        var name = CodeGraphIds.FileName(path);
        return name[Math.Max(name.LastIndexOf('.'), 0)..].ToLowerInvariant() switch
        {
            ".props" or ".targets" => XmlKind.Build,
            ".resx" => XmlKind.Resources,
            ".xaml" or ".axaml" => XmlKind.View,
            ".config" => XmlKind.Configuration,
            ".nuspec" => XmlKind.Package,
            ".wxs" or ".wxi" => XmlKind.Installer,
            _ => XmlKind.Data,
        };
    }

    /// <inheritdoc/>
    public int Version => 8;

    /// <summary>
    /// The names PHPUnit looks for its configuration by, in the order it looks: what it loads before any test - its
    /// <c>bootstrap</c> (<see cref="XmlReferences"/>) - is what the package that looks for it is tested with.
    /// </summary>
    internal static IReadOnlyList<string> PhpUnitConfigurations { get; } = ["phpunit.xml", "phpunit.dist.xml", "phpunit.xml.dist"];

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = new(
        [new("phpunit.xml.dist")],
        CodeGraphClaims.OfExtensions(".xml", ".config", ".props", ".targets", ".resx", ".xaml", ".axaml", ".manifest", ".nuspec", ".xsd", ".xsl", ".xslt", ".rng", ".wsdl", ".wxs", ".wxi").Extensions);

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "XML data files (.xml, .config, .props, .targets, .resx, .xaml, .axaml, .manifest, .nuspec, .xsd, .xsl, .xslt, .rng, .wsdl, .wxs, .wxi, and PHPUnit's phpunit.xml.dist), every element however deep: the root element as a section, each element with a name, key, id or x:Name attribute as an element node named by its path and that attribute, a .resx's data name=, a .props or .targets's PropertyGroup children and a .config's appSettings <add key> and connectionStrings <add name> as keys named by the key they are (appSettings.Timeout, connectionStrings.Main, a key holding a dot quoted in brackets: appSettings[\"Serilog.MinimumLevel\"]), their value or connection string as the summary, a .xaml or .axaml root's x:Class as a part of that C# type, and each element the view names by x:Name as a field of that type, of the element's type, which its code-behind reaches by the field's name; and each reference its format defines as an import of the file it names: an xi:include's href, a schema's include, import, redefine and override, a WSDL's import and include, an XSLT's import, include and import-schema, a RELAX NG include and externalRef, a phpunit element's bootstrap, the schemas xsi:schemaLocation and xsi:noNamespaceSchemaLocation give, an xml-stylesheet instruction's href, the files a DTD names itself and its entities by, a .config's configSource and appSettings file=, and the file a .resx keeps a resource in (ResXFileRef); a .props or .targets's Import Project= and what its items take in, as a project's, of what it names from its own directory; what each source a .nuspec's file src= lists matches; and as paths looked for anywhere, since only a build knows where they begin, a .nuspec source past a $...$ it begins with, what begins with a / and has an extension, a view's Source, ImageSource, UriSource, StartupUri, NavigateUri and Icon (pack:, ms-appx: and avares: addresses among them, one in an assembly it names also below a folder of that name), and a .wxs or .wxi's Source, SourceFile and <?include ?>, what a $(...), a !(...) or a nuspec's $...$ writes any text",
        [
            ("msbuild-files", "MSBuild projects and solutions (.csproj, .fsproj, .vbproj, .slnx), which the msbuild extractor reads"),
            new CodeGraphLimit("dtd", "a file with a DTD, but a .props or a .targets, whose DTD is read past as MSBuild reads past it: refused, nothing in it read but the files the DTD names, which are never opened, the line of the DTD marked dynamic") { Signs = [RefusedDtd] },
            new CodeGraphLimit("unseen-usings", "a .props or .targets's Using item whose namespace, type or alias needs a value the reader does not read, or whose names the tree's C# reading reads where it cannot be had - said with its why: what every C# file of the projects that import it imports is not told") { Signs = [MsbuildItems.UnseenUsing] },
            new CodeGraphLimit("broken-xml", "what follows the point a file stops reading as XML, a line its extract marks dynamic with the reader's reason") { Signs = [DataNodes.Stop] },
            ("unnamed-elements", "an attribute named otherwise than name, key, id or x:Name, and an element with none of them: no node of its own, its lines its parent's"),
            ("other-keys", "a key that is no .resx's data, .props's property or .config's appSettings or connectionStrings entry - an <add key> of a custom configuration section among them: an element node, which the keys' join does not reach"),
            ("xaml-names", "an element a XAML view names by Name alone, without the x: prefix, and an x:Name of a view with no x:Class: an element node, which no code reaches"),
            ("other-imports", "an Import Project= of any file but a .props or a .targets, a file a document names in code (XSLT's document()) or a program's own configuration by an element of its own (Spring's, Maven's, NLog's), one xml:base moves, one a view names by a property element, a setter's value, a font family or a markup extension, and one an XML catalog stands for: no import"),
            ("plain-strings", "a path any other attribute or text holds - a file is one only to the code that reads it, whose own join of it is read there: no edge from this file"),
        ]);

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.Markup(input.Text);
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var lines = input.Lines;
        var name = CodeGraphIds.FileName(input.Path);
        var kind = KindOf(input.Path);
        var nodes = new DataNodes(Language, input.Path, lines.Count);
        var links = new FileLinks(input.Path, lines.Count);
        var references = new XmlReferences(kind, links);
        var files = new ProjectFiles(input.Path, lines.Count);
        var items = kind == XmlKind.Build ? new MsbuildItems(input.Path, project: false, files, input.Names) : null;
        var stack = new Stack<Frame>();

        // What an element is known to be once it is read whole, or as far as the file is: its last line, and the file its
        // text names, every piece of that together.
        void Close(Frame closed, int line)
        {
            if (closed.Node is { } ended)
            {
                nodes.Ends(ended, line);
            }

            if (closed.Pieces is { } pieces)
            {
                references.Resource(string.Concat(pieces.Select(piece => piece.Text)), pieces[0].Line);
            }
        }

        try
        {
            using var reader = kind == XmlKind.Build
                ? MSBuildXml.Reader(input.Text.Reader())
                : XmlReader.Create(input.Text.Reader(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true });
            var at = (IXmlLineInfo)reader;

            for (var more = reader.Read(); more;)
            {
                Work.Step();
                var line = FileExtract.LineWithin(at.LineNumber, lines.Count);
                stack.TryPeek(out var parent);

                switch (reader.NodeType)
                {
                    // Character data is text, however it is written.
                    case XmlNodeType.Text or XmlNodeType.CDATA:
                        // The first text an element holds is its node's summary: a key's value, a header's description.
                        if (parent?.Nearest is { } holder)
                        {
                            nodes.Summarize(holder, reader.Value);
                        }

                        if (parent is { Name: "value", Parent.OfFile: true })
                        {
                            (parent.Pieces ??= []).Add((reader.Value, line));
                        }

                        items?.Add(reader.Value);
                        break;

                    case XmlNodeType.ProcessingInstruction:
                        references.Instruction(reader.Name, reader.Value, line);
                        break;

                    case XmlNodeType.EndElement:
                        if (stack.TryPop(out var ended))
                        {
                            Close(ended, line);
                        }

                        items?.Close();
                        break;

                    case XmlNodeType.Element:
                        references.Element(reader, parent?.Name, line);
                        items?.Open(reader, line);

                        var frame = Open(reader, kind, parent, line, nodes);

                        if (reader.IsEmptyElement)
                        {
                            items?.Close();
                            Close(frame, line);
                        }
                        else
                        {
                            stack.Push(frame);
                        }

                        break;
                }

                more = reader.Read();
            }
        }
        catch (XmlException ex)
        {
            // What follows the first fault is not read: the file is graphed as far as it parses, and its extract says where
            // it stopped, so a reference missing after it is never taken for one the file does not make.
            var stopped = Stopped(ex, lines, refusesDtd: kind != XmlKind.Build);
            var declared = stopped.Kind == RefusedDtd ? Declared(lines) : null;

            // What PHPUnit's configuration has it load past that - its bootstrap among it - may be any file of its project.
            nodes.Stopped(declared?.Line ?? ex.LineNumber, stopped.Why, stopped.Kind);

            if (declared is { } at)
            {
                references.DocumentType(input.Text, input.Text.LineIndex.StartOf(at.Line) + at.Place);
            }
        }

        items?.End();

        // Whatever is still open - a file that stopped reading among them - ends at the file's last line: a parent holds
        // the children it read before it stopped.
        while (stack.TryPop(out var open))
        {
            Close(open, Math.Max(lines.Count, 1));
        }

        return new FileExtract([.. nodes.Nodes])
        {
            Imports = [.. files.Imports, .. links.Imports, .. items?.Usings ?? []],
            Paths = links.Paths,
            Items = files.Items,
            Dynamic = [.. nodes.Dynamic, .. files.Doubts],
            Generates = items?.Generates,
            Analyzers = items?.Analyzers,
            SaysOfCode = items?.SaysOfCode ?? false,
            TakesUnseenCode = items?.TakesUnseenCode ?? false,
            ProjectsUnseen = items?.ProjectsUnseen ?? false,
        };
    }

    /// <summary>
    /// Why a reader of XML stopped at <paramref name="exception"/>, as an extract marks it, and the mark's kind: a DTD the file
    /// declares, where the reader refuses one (<see cref="RefusedDtd"/>), or the reader's own reason, made whole, since it
    /// repeats what it could not read, and without the place it says - the mark's line says it (<see cref="DataNodes.Stop"/>).
    /// </summary>
    /// <param name="exception">What the reader threw.</param>
    /// <param name="lines">The file's lines.</param>
    /// <param name="refusesDtd">Whether the reader refuses a DTD, so one the file declares (<see cref="Declared"/>) is why it stopped there, or at no place it says, as it says none of one it refuses.</param>
    internal static (string Why, string Kind) Stopped(XmlException exception, IReadOnlyList<string> lines, bool refusesDtd)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(lines);

        return refusesDtd && Declared(lines) is { } declared && (exception.LineNumber == 0 || exception.LineNumber == declared.Line)
            ? ("the file declares a DTD, which is never read, and nothing after it is read", RefusedDtd)
            : ($"the file stops reading as XML here ({ExtractText.Whole(Place.Replace(exception.Message, string.Empty)).Trim().TrimEnd('.')}), and nothing after it is read", DataNodes.Stop);
    }

    /// <summary>
    /// Where the DTD a file of <paramref name="lines"/> declares begins - its line, from 1, and its place there: after
    /// white space, instructions and comments alone, what any of which holds is none. <see langword="null"/> where the file
    /// declares none.
    /// </summary>
    private static (int Line, int Place)? Declared(IReadOnlyList<string> lines)
    {
        // What closes the instruction or the comment open.
        string? closes = null;

        for (var line = 0; line < lines.Count; line++)
        {
            var text = lines[line];

            for (var at = 0; at < text.Length;)
            {
                if (closes is not null)
                {
                    var closed = text.IndexOf(closes, at, StringComparison.Ordinal);

                    if (closed < 0)
                    {
                        break;
                    }

                    (at, closes) = (closed + closes.Length, null);
                }
                else if (char.IsWhiteSpace(text[at]))
                {
                    at++;
                }
                else if (string.CompareOrdinal(text, at, DocumentType, 0, DocumentType.Length) == 0)
                {
                    return (line + 1, at);
                }
                else if (text.AsSpan(at) is var rest && (rest.StartsWith("<?", StringComparison.Ordinal) || rest.StartsWith("<!--", StringComparison.Ordinal)))
                {
                    (at, closes) = rest[1] == '?' ? (at + 2, "?>") : (at + 4, "-->");
                }
                else
                {
                    return null;
                }
            }
        }

        return null;
    }

    /// <summary>The place a reader of XML writes at the end of its message.</summary>
    private static readonly Regex Place = LinearRegex.Compile(@"\s*Line \d+, position \d+\.?\s*$");

    /// <summary>
    /// The element the reader stands on, opened: its node where it is one - the root's section or a XAML view's type, a key,
    /// a field of the view's type, an element named by an id-like attribute; its frame, the node nearest that holds it and
    /// the view's type carried down from <paramref name="parent"/>.
    /// </summary>
    private Frame Open(XmlReader reader, XmlKind kind, Frame? parent, int line, DataNodes nodes)
    {
        var element = reader.LocalName;
        var holder = parent?.Nearest;

        // The path of the element, each element's name from the root parted by a slash: carried down, so an element
        // named by its path holds the path of what holds it and its own part (<see cref="QualifiedName"/>), never the
        // whole path written out again.
        var path = parent?.Path.Under(element, "/") ?? QualifiedName.Of(element);

        // The root's x:Class makes the root a part of the C# type it names; every other root - one whose x:Class names no
        // type, ending in a dot among them - is a section.
        var xClass = parent is null && kind == XmlKind.View && Attribute(reader, "x:Class") is { } named && !named.EndsWith('.') ? OneLine(named) : null;
        var view = parent is null ? null : parent.View;
        QualifiedName? node;

        if (xClass is not null)
        {
            var name = QualifiedName.Of(xClass);

            node = nodes.Node(new ExtractNode(name.Prepend(Prefix), CodeNodeKinds.Type, xClass[(xClass.LastIndexOf('.') + 1)..], name, line, line, xClass) { SubKind = "view", Part = true });
            view = (node, name);
        }
        else if (parent is null)
        {
            node = nodes.Section([DataPlace.Named(element)], line, line, null);
        }
        else if (element == "data" && kind == XmlKind.Resources && Attribute(reader, "name") is { } data)
        {
            node = nodes.Key([DataPlace.Named(data)], line, null, holder);
        }
        else if (parent.Name == "PropertyGroup" && kind == XmlKind.Build)
        {
            node = nodes.Key([DataPlace.Named(element)], line, null, holder);
        }
        else if (kind == XmlKind.Configuration && element == "add" && Setting(reader, parent.Name) is { } setting)
        {
            // .NET's configuration names a setting by its key alone - AppSettings["Timeout"], ConnectionStrings["Main"] - and
            // the section it is read from by its own name. Its path is written by the one owner of the join (DataNodes.Key
            // given places), a key holding a dot one place quoted in brackets: appSettings["Serilog.MinimumLevel"].
            node = nodes.Key([DataPlace.Named(setting.Section), DataPlace.Named(setting.Key)], line, setting.Value, holder);
        }
        else if (view is { } type && Attribute(reader, "x:Name") is { } given)
        {
            // The build makes each element a view names a field of the view's type, of the element's type: its code-behind
            // reaches it by the field's name, as it reaches any member of its own. Its names hold the type's as the one
            // before theirs, never written out again.
            var field = OneLine(given);
            var name = type.Class.Under(field);

            node = nodes.Node(new ExtractNode(name.Prepend(Prefix), CodeNodeKinds.Member, field, name, line, line, $"{element} {field}")
            {
                SubKind = "field",
                Scope = type.Class,
                Parent = type.Node,
                ValueType = element,
            });
        }
        else if ((Attribute(reader, Named) ?? Attribute(reader, "x:Name")) is { } id)
        {
            node = nodes.Element(OneLine(id), path.Under(OneLine(id), "/"), line, holder);
        }
        else
        {
            node = null;
        }

        return new Frame(element, parent, node, node ?? holder, view, path)
        {
            OfFile = kind == XmlKind.Resources && element == "data" && Attribute(reader, "type")?.StartsWith("System.Resources.ResXFileRef", StringComparison.Ordinal) == true,
        };
    }

    /// <summary>
    /// The setting a <c>.config</c>'s <c>&lt;add&gt;</c> is inside the element <paramref name="section"/>: an
    /// <c>appSettings</c> one's key and value, a <c>connectionStrings</c> one's name and connection string; <see langword="null"/>
    /// in any other section, or where it names none.
    /// </summary>
    private static (string Section, string Key, string? Value)? Setting(XmlReader reader, string section) => section switch
    {
        "appSettings" when Attribute(reader, "key") is { } key => (section, key, Attribute(reader, "value")),
        "connectionStrings" when Attribute(reader, "name") is { } name => (section, name, Attribute(reader, "connectionString")),
        _ => null,
    };

    /// <summary>
    /// One open element: its name, the element it is open inside, its node among the extract's, the nearest node that holds
    /// what is inside it, the XAML view it is inside - its type's node and the C# type it names - where it is in one, and
    /// the path its parts are named by.
    /// </summary>
    private sealed class Frame(string name, Frame? parent, QualifiedName? node, QualifiedName? nearest, (QualifiedName Node, QualifiedName Class)? view, QualifiedName path)
    {
        public string Name => name;

        public Frame? Parent => parent;

        public QualifiedName? Node => node;

        public QualifiedName? Nearest => nearest;

        public (QualifiedName Node, QualifiedName Class)? View => view;

        public QualifiedName Path => path;

        /// <summary>Whether it is a <c>.resx</c>'s <c>data</c> whose value names the file the resource is kept in.</summary>
        public bool OfFile { get; init; }

        /// <summary>Each piece of text it holds of its own, with its line, where that text names a file; <see langword="null"/> where it holds none, or names none.</summary>
        public List<(string Text, int Line)>? Pieces { get; set; }
    }

    /// <summary>
    /// The attribute <paramref name="name"/> names, trimmed, or null where the element has none, or one of white space alone,
    /// which names nothing a node or an import could be.
    /// </summary>
    private static string? Attribute(XmlReader reader, string name)
        => reader.GetAttribute(name) is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    /// <summary>
    /// <paramref name="name"/> on one line, each line break a space: what a node that is no key is named by. An attribute
    /// holds one where a character reference writes it, which a key's path alone writes as an escape
    /// (<see cref="CodeKeyPaths.Name"/>).
    /// </summary>
    private static string OneLine(string name) => name.ReplaceLineEndings(" ");

    /// <summary>The first of <paramref name="names"/> the element holds (<see cref="Attribute(XmlReader, string)"/>), or null where it holds none.</summary>
    private static string? Attribute(XmlReader reader, string[] names)
        => names.Select(name => Attribute(reader, name)).FirstOrDefault(value => value is not null);
}
