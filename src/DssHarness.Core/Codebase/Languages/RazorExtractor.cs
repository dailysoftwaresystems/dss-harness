using System.Buffers;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A Razor view (<c>.cshtml</c>) or a Blazor component (<c>.razor</c>): the class its build compiles it to, a <c>type</c>
/// over every line of the file, since all of it is the class's code. What that class is and what the file's code and its
/// markup name is the compiler's to say: the build's own compiler binds the C# the SDK's Razor generator writes of the file,
/// and what it binds is given back as the file's (<see cref="CSharpRazor"/>), by C#'s resolver. This reads what the file says
/// by itself, which no compiler does: the file as Razor's own parser reads it, in one walk (<see cref="Syntax"/>); the class,
/// named by the file in its <c>@namespace</c> - as its build names it where that is told (<see cref="CodeFileInput.Type"/>),
/// else by its directory's path - generic by its <c>@typeparam</c>s; what that class declares, read by the C# reader as one
/// class (<see cref="CSharpEmbedded.Read"/>): the code of its <c>@code</c> and <c>@functions</c> blocks its members, an
/// <c>@inject</c> a property; each piece of C# its markup holds, for the strings it writes and the paths it makes; and of its
/// markup - what is no markup taken out, read by the markup reader every markup file shares (<see cref="MarkupText"/>,
/// <see cref="MarkupDialect.Razor"/>) - each class and id, a use of the rule that styles it, and each file an attribute names
/// by an address (<see cref="MarkupAddresses"/>) a path, looked for anywhere, since the address begins where the application
/// serves its files and not where the file stands - what code its value holds not seen.
/// </summary>
public sealed class RazorExtractor : ICodeGraphExtractor
{
    /// <summary>The directives a line of Razor begins with: what it says of the file, never markup.</summary>
    private static readonly HashSet<string> DirectiveNames = new(StringComparer.Ordinal)
    {
        "using", "model", "inherits", "inject", "namespace", "layout", "attribute", "page", "implements", "typeparam", "preservewhitespace",
        "rendermode", "addTagHelper", "removeTagHelper", "tagHelperPrefix",
    };

    /// <summary>The statements Razor reads after an <c>@</c> as C#: each a word, a parenthesis where it has one, and a block.</summary>
    private static readonly HashSet<string> StatementWords = new(StringComparer.Ordinal) { "if", "for", "foreach", "while", "switch", "lock", "using", "do", "try" };

    /// <inheritdoc/>
    public string Language => Name;

    /// <summary>The language's name.</summary>
    internal const string Name = "razor";

    /// <inheritdoc/>
    /// <remarks>
    /// Its own reading's (<see cref="OwnVersion"/>) and C#'s, whose reading reads the C# its views hold and whose lists its
    /// extracts carry (<see cref="CSharpExtractor.Current"/>), held as <see cref="ReadingVersions"/> holds them: a raise of
    /// either raises it.
    /// </remarks>
    public int Version => ReadingVersions.Holding(OwnVersion, CSharpExtractor.Current);

    /// <summary>
    /// The version of its own reading of a view (<see cref="Version"/>). 6: its C# binds a value's members as C# binds them
    /// (<see cref="FileExtract.InstancesByValue"/>). 7: the function a region of its code is read as, and each function that
    /// code makes, folded into the node the region stands for with the field that holds it (<see cref="CSharpEmbedded.Read"/>).
    /// 8: what names a declaration is bound by the build's compiler, never read of the file (<see cref="CSharpRazor"/>).
    /// </summary>
    internal const int OwnVersion = 8;

    /// <summary>The sub-kind of the class a <c>.razor</c> file is compiled to.</summary>
    private const string Component = "component";

    /// <summary>The sub-kind of the class a <c>.cshtml</c> file is compiled to.</summary>
    private const string View = "view";

    /// <inheritdoc/>
    public IReadOnlyList<string> SharesNamesWith { get; } = ["csharp"];

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions(".cshtml", ".razor");

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    public IReadOnlyList<string>? BuiltBy { get; } = ["msbuild"];

    /// <inheritdoc/>
    public bool BindsInProject => true;

    /// <inheritdoc/>
    public string? CompiledTo => CSharpExtractor.Name;

    /// <inheritdoc/>
    /// <remarks>Its unit, as C#'s (<see cref="CSharpExtractor.UnitOf(string)"/>).</remarks>
    public string? UnitOf(string id) => CSharpIds.AssemblyOf(id);

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "Razor views (.cshtml) and Blazor components (.razor), bound as C# is: by the compiler of the SDK the build runs, over the C# that SDK's own Razor generator writes of each file, every reference given back on the file's own line - a component a tag makes, a parameter an attribute sets, a handler, an @inherits, an @implements, an @inject, a @model, an @attribute, a tag helper that runs on an element, and whatever @code, a @{ } block and an expression name; and what names the component, by the class it compiles to: another component's tag, C# code, a test of it. Each file is that class, a type over every line of it, one node with its code-behind partial, its members those its @code and @functions write and its @injects; each _Imports.razor or _ViewImports.cshtml whose directives reach a file is one it names. Read of the file itself, no compiler reading it: each file an element's address names - a script's, an image's and a frame's src, a link's href, a srcset, a style attribute's url(), and an a's href where it has an extension - as a path looked for anywhere, with or without the ~/ it begins with and with what code it holds not seen, and each class and id as a use of the rule that styles it. A file no build's Razor generator wrote C# of is bound to nothing, with why",
        [
            ("found-views", "a view or a page found by its name, a convention or a route as it runs - return View(), Html.Partial(\"x\"), <partial name=\"x\">, _ViewStart's Layout, a view component by its name, a link to a page's route - which is no link; and the style sheet and the script Razor takes with a component by its name (Cart.razor.css)"),
            ("other-addresses", "an address given to a component, or to a tag helper by an attribute of its own (asp-src-include), and one of a route, whose last name has no extension"),
            ("unknown-tags", "an element no component and no tag helper the build knows is of: plain HTML to Razor, which names nothing"),
            ("dynamic-members", "a member called through dynamic - ViewBag's, a @model dynamic's - which the compiler binds to none, marked"),
            new CodeGraphLimit("huge-files", "a file of more than 2,147,483,647 characters, past the Int32 the HTML tokenizer (AngleSharp) counts a position in: nothing in it read, the line its count ends on marked dynamic, with why") { Signs = [MarkupText.HugeFile] },
            .. CSharpExtractor.CodeUnseen,
        ])
    {
        Holds = "AngleSharp's text source, which keeps every character the tokenizer decodes - its HTML tokenizer reads a source of its buffered kind alone (a TextSource over a stream), and the source that lets go of what it read is offered to its parser alone, which builds a document rather than the tokens this reader matches - so reading a file holds its markup's text once, in pieces, never as one string; and the C# compiler's syntax tree of each run of code, which the compiler is given as a string of its own and keeps whole, as the C# reader's says",
    };

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return Coded(input.Text.LineFed());
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Read under the units its build compiles it into (<see cref="CodeFileInput.Units"/>), the class it is compiled to is named
    /// as a compilation of each binds it (<see cref="CSharpIds.Assembly"/>): one reading for each, joined (<see cref="FileExtract.Joined"/>).
    /// </remarks>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        return input.Units.Count == 0
            ? Read(input, null).Whole
            : input.Units.Distinct(StringComparer.Ordinal).Select(unit => Read(input, unit).Whole).Aggregate((read, other) => read.Joined(other));
    }

    /// <summary>
    /// What <paramref name="input"/>, a Razor file, says by itself, read under <paramref name="unit"/>, the unit its build
    /// compiles it into - as no build's where null: its class and what that declares, each where the file writes it, and what of
    /// its markup no compiler reads. What its code names is the compiler's to say (<see cref="CSharpRazor"/>), over what the
    /// build's Razor compiler writes of it; read alone, every name of its is bound to nothing.
    /// </summary>
    /// <param name="input">The file, with the class its build compiles it to where that is known (<see cref="CodeFileInput.Type"/>).</param>
    /// <param name="unit">The unit, as an id names it (<see cref="CSharpIds.Unit"/>).</param>
    internal static RazorRead Read(CodeFileInput input, string? unit)
    {
        var text = input.Text.LineFed();

        if (MarkupText.Unread(text) is { } unread)
        {
            return new RazorRead(unread, null, [], [], []);
        }

        var lines = text.LineIndex;
        var lineCount = input.Lines.Count;
        var name = CodeGraphIds.FileName(input.Path);
        var component = name.EndsWith(".razor", StringComparison.OrdinalIgnoreCase);
        var razor = Syntax.Of(text);

        // The class as its build compiles it, where that is told; else as Razor names it by the file and its directory. The
        // namespace the file itself gives is its own either way.
        var told = input.Type is { } type ? QualifiedName.Of(type) : null;
        var className = told is null ? Identifier(name.LastIndexOf('.') is var dot and > 0 ? name[..dot] : name) : Simple(told.Whole());
        var ownNamespace = razor.Directives.FirstOrDefault(directive => directive.Name == "namespace" && Named(directive).Length > 0) is { } space ? Named(space) : null;
        var scope = ownNamespace ?? (told is null ? FolderNamespace(input.Path) : SpaceOf(told.Whole()));
        var scopeName = scope is null ? null : QualifiedName.Of(scope);

        // A generic component's class is named as the C# reader names a generic one: by its count of type parameters.
        var typeParameters = razor.Directives.Where(directive => directive.Name == "typeparam").Select(directive => TypeParameter.Match(directive.Rest)).Where(match => match.Success).ToList();
        var qualified = ExtractText.Qualify(scopeName, typeParameters.Count > 0 ? $"{className}`{typeParameters.Count}" : className);

        // The type the file is compiled to, as it is said until the class is read. Its id is made as its code's are, by
        // the one maker of the ids of C#.
        var last = Math.Max(lineCount, 1);
        var ids = unit is null ? CSharpIds.Unbound(Name) : CSharpIds.Assembly(unit);
        var whole = new ExtractNode(ids.Keyed(qualified, space: false), CodeNodeKinds.Type, className, qualified, 1, last, ExtractText.Signature(qualified.Whole()))
        {
            SubKind = component ? Component : View,
            Part = true,
        };

        // What the markup's references and its code's are made from.
        var from = whole.Id;

        // The markup with what is no markup taken out - comments, code, directives - so it is read where it stands.
        var markup = MarkupText.Read(EmbeddedCode.Blanked(text, razor.Code), MarkupDialect.Razor.ClosesAsHtml);
        var references = new List<ExtractReference>();
        var paths = new List<ExtractPath>();
        var regions = new List<CodeRegion>();
        var taken = razor.Code.OrderBy(range => range.Start).ToList();
        var passed = 0;

        foreach (var element in markup.Elements)
        {
            MarkupDialect.Razor.Read(element, from, references);
            paths.AddRange(Addressed(WithCode(markup.Text, element, taken, ref passed), from, lineCount));

            // A directive attribute's value is C#, an @ before it as an expression's left out.
            foreach (var attribute in element.Attributes.Where(attribute => attribute.Name.StartsWith('@') && MarkupDialect.Razor.Role(attribute) != MarkupRole.None && !string.IsNullOrWhiteSpace(attribute.Value)))
            {
                var value = attribute.Value;
                var at = attribute.ValueAt;
                var leading = value.Length - value.TrimStart().Length;

                if (value.AsSpan(leading).StartsWith("@"))
                {
                    at += leading + 1;
                    value = value[(leading + 1)..];
                }

                regions.Add(Region(at, $"_ = ({value});"));
            }
        }

        regions.AddRange(razor.Constructs.Select(construct => Region(construct.Start, Code(text, construct))));
        regions.AddRange(razor.Expressions.Select(expression => Region(expression.Start, $"_ = ({text.Slice(expression.Start, expression.End)});")));

        // A page's route is a string its class is given.
        regions.AddRange(razor.Directives.Where(directive => directive.Name == "page" && directive.Rest.StartsWith('"')).Select(directive => Region(directive.Start, $"_ = {directive.Rest};")));
        regions = [.. regions.OrderBy(region => region.Offset)];

        var members = Members(text, razor, className, typeParameters);
        var embedded = new List<FileExtract>();
        var nodes = new List<ExtractNode>();

        // The file is compiled into the namespace its directory's path gives it even where its markup declares no code of
        // its own, so that namespace is declared - what a use of its type's whole name from another file walks.
        if (members.Count > 0 || regions.Count > 0 || scope is not null)
        {
            var opened = $"{(scope is null ? string.Empty : $"namespace {scope}; ")}partial class {Head(className, typeParameters)} {{ ";
            var read = CSharpEmbedded.Read(Name, unit, input.Path, lines, lineCount, opened, members, regions);

            // Where the class the code is read as is the file's type, the class is the node, and the one made for it before
            // is not: one type, its members its own - named as a component's tags name it, a generic one too - over the
            // whole file, whose markup is its code as much as what it declares, and the namespace that holds it as far.
            if (read.Nodes.FirstOrDefault(node => node.Id == whole.Id && node.Kind == CodeNodeKinds.Type) is { } compiled)
            {
                embedded.Add(read with
                {
                    Nodes =
                    [
                        .. read.Nodes.Select(node => node.Id == compiled.Id ? node with { SubKind = whole.SubKind, Name = className, Start = 1, End = last }
                            : node.Id == compiled.Parent ? node with { Start = 1, End = last }
                            : node),
                    ],
                });
            }
            else
            {
                nodes.Add(whole);
                embedded.Add(read);
            }
        }
        else
        {
            nodes.Add(whole);
        }

        if (Usings(text, lines, razor) is { } usings)
        {
            embedded.Add(CSharpExtractor.Read(Name, new CodeFileInput(input.Path, usings)));
        }

        references = [.. references.OrderBy(reference => reference.Line)];
        return new RazorRead(
            EmbeddedCode.Merged(new FileExtract(nodes) { References = references, Paths = paths.Count > 0 ? paths : null }, embedded),
            from,
            references,
            paths,
            [.. markup.Elements.Select(element => new RazorTag(element.Tag, element.Line, [.. element.Attributes.Select(attribute => (attribute.Written, attribute.Line))]))]);

        CodeRegion Region(long at, string code) => new(from, string.Empty, at, code);
    }

    /// <summary>The whole name of the class a build compiles the file of <paramref name="extract"/> into; null where the extract says none.</summary>
    /// <param name="extract">The extract of a Razor file.</param>
    internal static string? ClassOf(FileExtract extract)
        => extract.Nodes.FirstOrDefault(node => node is { Kind: CodeNodeKinds.Type, SubKind: Component or View })?.Qualified.Whole();

    /// <summary>The last name of <paramref name="qualified"/>, a class's whole name, without its count of type parameters.</summary>
    private static string Simple(string qualified)
    {
        var name = qualified[(qualified.LastIndexOf('.') + 1)..];
        return name.IndexOf('`', StringComparison.Ordinal) is var tick and > 0 ? name[..tick] : name;
    }

    /// <summary>The namespace of <paramref name="qualified"/>, a class's whole name; null where it is in none.</summary>
    private static string? SpaceOf(string qualified) => qualified.LastIndexOf('.') is var dot and > 0 ? qualified[..dot] : null;

    /// <summary>
    /// The tokens of <paramref name="text"/>: its markup's, and those of each range of C# it holds as the compiler's lexer reads
    /// them; a comment none, nor a <c>@using</c> or a <c>@namespace</c>, which only bind names.
    /// </summary>
    private static IEnumerable<CodeToken> Coded(CodeText text)
    {
        var razor = Syntax.Of(text);
        var silent = razor.Comments.Concat(razor.Directives.Where(directive => directive.Name is "using" or "namespace").Select(directive => (directive.Start, directive.End))).Select(range => range.Item1).ToHashSet();
        var commented = razor.Comments.Select(comment => comment.Start).ToHashSet();
        var ranges = new List<(long Start, long End, IEnumerable<CodeToken> Tokens)>();
        var past = 0L;

        foreach (var (start, end) in razor.Code.Where(range => range.End > range.Start).OrderBy(range => range.Start).ThenByDescending(range => range.End))
        {
            if (start < past)
            {
                continue;
            }

            ranges.Add((start, end, commented.Contains(start) ? [] : silent.Contains(start) ? Lexed(start, end).Select(token => token with { Binds = true }) : Lexed(start, end)));
            past = end;
        }

        // A comment of the C# a range holds is the compiler's lexer's to tell: trivia of the token beside it.
        return CodeTokens.Markup(text, JsTokens.Embedded, ranges)
            .Concat(razor.Comments.Select(comment => CodeTokens.Beside(text.Slice(comment.Start, comment.End), text.LineIndex.LineAt(comment.Start))))
            .Concat(ranges.SelectMany(range => silent.Contains(range.Start) ? [] : Said(range.Start, range.End)));

        IEnumerable<CodeToken> Said(long start, long end)
            => SyntaxFactory.ParseTokens(text.Slice(start, end)).SelectMany(token => token.LeadingTrivia.Concat(token.TrailingTrivia))
                .Where(trivia => trivia.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia or SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia)
                .Select(trivia => CodeTokens.Beside(trivia.ToFullString(), text.LineIndex.LineAt(start)));

        IEnumerable<CodeToken> Lexed(long start, long end)
            => SyntaxFactory.ParseTokens(text.Slice(start, end)).Where(token => !token.IsKind(SyntaxKind.EndOfFileToken)).Select(token => new CodeToken(CSharpOwnCode.Said(token), text.LineIndex.LineAt(start + token.SpanStart)));
    }

    /// <summary>
    /// The files <paramref name="element"/>'s addresses name, as the paths its <paramref name="from"/> reads: the address
    /// begins where the application serves its files - with the <c>~</c> Razor takes off, a separator or neither - and so
    /// anywhere. One whose last name has no extension is a route, but where an element loads or shows what code names.
    /// </summary>
    private static IEnumerable<ExtractPath> Addressed(MarkupElement element, QualifiedName from, int lineCount)
        => MarkupAddresses.Of(element)
            .Select(written => FileAddress.Of(written.Written.StartsWith("~/", StringComparison.Ordinal) ? written.Written[1..] : written.Written) is { } address
                && (address.HasExtension || (written.Use != MarkupAddressUse.Opens && address.Names.Contains(PathText.Unseen, StringComparison.Ordinal)))
                    ? PathText.Of(address.Names, FileExtract.LineWithin(written.Line, lineCount), from)
                    : null)
            .OfType<ExtractPath>();

    /// <summary>
    /// <paramref name="element"/> with its attributes' values as text a path is read of: the code a quoted one holds, which
    /// <paramref name="text"/> - the markup - is read without, a value not seen (<see cref="PathText.Unseen"/>) where it
    /// stands, and no character the markup writes one (<see cref="Unmarked"/>). <paramref name="code"/>, every range read
    /// without, in order, is read from <paramref name="passed"/> on, which is left at the first that does not end before
    /// the tag, as the elements stand in the order the file writes them.
    /// </summary>
    private static MarkupElement WithCode(CodeText text, MarkupElement element, List<(long Start, long End)> code, ref int passed)
    {
        while (passed < code.Count && code[passed].End <= element.Start)
        {
            passed++;
        }

        var coded = passed < code.Count && code[passed].Start < element.OpenEnd;
        var attributes = new List<MarkupAttribute>();
        var next = passed;

        foreach (var attribute in element.Attributes)
        {
            var at = attribute.ValueAt;

            // An unquoted value ends at a blank, which its own code is read as: what it holds past one is not the value's.
            if (!coded || at < 1 || at >= element.OpenEnd || text[at - 1] is not ('"' or '\''))
            {
                attributes.Add(attribute with { Value = Unmarked(attribute.Value) });
                continue;
            }

            var end = text.Find(text[at - 1], at, element.OpenEnd) is var quote and >= 0 ? quote : element.OpenEnd;
            var value = new StringBuilder();

            while (next < code.Count && code[next].End <= at)
            {
                next++;
            }

            for (; next < code.Count && code[next].Start < end; next++)
            {
                if (code[next].Start >= at)
                {
                    value.Append(Unmarked(WebUtility.HtmlDecode(text.Slice(at, code[next].Start)))).Append(PathText.Unseen);
                }

                at = Math.Max(at, Math.Min(code[next].End, end));
            }

            attributes.Add(attribute with
            {
                Value = at == attribute.ValueAt ? Unmarked(attribute.Value) : value.Append(Unmarked(WebUtility.HtmlDecode(text.Slice(at, end)))).ToString(),
            });
        }

        return new MarkupElement(element.Tag, element.Name, element.Start, element.Line, element.Parent, attributes);
    }

    /// <summary><paramref name="value"/>, which the markup writes, with each character that would be read as a value not seen (<see cref="PathText.Unseen"/>) a null character, which no address holds (<see cref="FileAddress"/>).</summary>
    private static string Unmarked(string value) => value.Replace(PathText.Unseen, "\0", StringComparison.Ordinal);

    /// <summary>
    /// The C# of <paramref name="construct"/> as Razor compiles it, standing where the file writes it and every other
    /// character blank but a line feed: its statements' words, parentheses, blocks and code - a <c>@{ }</c>'s braces
    /// none, for they open no scope.
    /// </summary>
    private static string Code(CodeText text, Construct construct)
    {
        var code = new char[construct.End - construct.Start];

        for (var at = 0; at < code.Length; at++)
        {
            code[at] = text[construct.Start + at] == '\n' ? '\n' : ' ';
        }

        foreach (var (start, end) in construct.CSharp)
        {
            text.CopyTo(start, code.AsSpan((int)(start - construct.Start), (int)(end - start)));
        }

        return new string(code);
    }

    /// <summary>
    /// The class's members as the file writes them, each where it stands: each code block's code without its own braces;
    /// an <c>@inject</c> a property of the type it is given, and
    /// <c>@inherits</c>, <c>@implements</c> and <c>@attribute</c> a part of the class with that base or attribute.
    /// </summary>
    private static List<(long Offset, string Code)> Members(CodeText text, Syntax razor, string className, List<Match> typeParameters)
    {
        var members = new List<(long Offset, string Code)>();
        var named = Head(className, typeParameters);

        foreach (var (_, open, close) in razor.Blocks)
        {
            members.Add((open + 1, text.Slice(open + 1, Math.Max(open + 1, close))));
        }

        foreach (var directive in razor.Directives)
        {
            var written = Named(directive);

            if (directive.Name switch
            {
                "inject" when Injected.Match(written) is { Success: true } injected => $"{injected.Groups["type"].Value} {injected.Groups["name"].Value} {{ get; }}",
                "inherits" or "implements" when written.Length > 0 => $"}} partial class {named} : {written} {{",
                "attribute" when written.Length > 0 => $"}} {written} partial class {named} {{",
                _ => null,
            } is { } member)
            {
                members.Add((directive.Start, member));
            }
        }

        members.Sort((one, other) => one.Offset.CompareTo(other.Offset));
        return members;
    }

    /// <summary>The class's name as its declaration writes it: its type parameters, each <c>@typeparam</c>'s, and their constraints.</summary>
    private static string Head(string className, List<Match> typeParameters)
        => typeParameters.Count == 0
            ? className
            : $"{className}<{string.Join(", ", typeParameters.Select(parameter => parameter.Groups["name"].Value))}> {string.Join(' ', typeParameters.Select(parameter => parameter.Groups["where"].Value.Trim()).Where(where => where.Length > 0))}";

    /// <summary>
    /// Each <c>@using</c> as the C# directive it is, on the line it stands on, and nothing else; <see langword="null"/> where
    /// the file holds none.
    /// </summary>
    private static CodeText? Usings(CodeText text, CodeLineIndex lines, Syntax razor)
    {
        var usings = razor.Directives.Where(directive => directive.Name == "using" && directive.Rest.Length > 0).ToList();

        if (usings.Count == 0)
        {
            return null;
        }

        var written = new EmbeddedText(text, lines);

        foreach (var directive in usings)
        {
            written.Write(directive.Start, $"using {Named(directive)};");
        }

        return written.Text();
    }

    /// <summary>
    /// The namespace a component with no <c>@namespace</c> is given: its directory's path from the tree's root, each part
    /// made a C# name as Razor makes one; <see langword="null"/> at the root, where it is in none.
    /// </summary>
    private static string? FolderNamespace(string path)
        => path.LastIndexOf('/') is var slash and > 0 ? string.Join('.', path[..slash].Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Identifier)) : null;

    /// <summary>
    /// The whole name of the class a build compiles the Razor file at <paramref name="path"/> into, where no directive of the
    /// file's or above it says another: a component's its name in <paramref name="root"/>, each folder of its path a name after
    /// that; a view's its whole path as one name, in the namespace Razor compiles every view into.
    /// </summary>
    /// <param name="path">The file's path from its project's folder, with forward separators.</param>
    /// <param name="root">The build's root namespace; none where it is null or empty.</param>
    internal static string ClassAt(string path, string? root)
    {
        var stem = path[..^Path.GetExtension(path).Length];
        return path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)
            ? string.Join('.', stem.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Identifier).Prepend(root ?? string.Empty).Where(name => name.Length > 0))
            : $"AspNetCoreGeneratedDocument.{Identifier(stem)}";
    }

    /// <summary>
    /// <paramref name="name"/> made a C# name as Razor makes a file's or a folder's one: each character no name may hold an
    /// underscore, and an underscore before a first one a name may hold and not begin with - <c>my-app</c> is <c>my_app</c>.
    /// </summary>
    private static string Identifier(string name)
    {
        if (name.Length == 0)
        {
            return "_";
        }

        var built = new StringBuilder(name.Length + 1);

        if (!SyntaxFacts.IsIdentifierStartCharacter(name[0]) && SyntaxFacts.IsIdentifierPartCharacter(name[0]))
        {
            built.Append('_');
        }

        foreach (var character in name)
        {
            built.Append(SyntaxFacts.IsIdentifierPartCharacter(character) ? character : '_');
        }

        return built.ToString();
    }

    /// <summary>A statement Razor's markup writes at its top - an <c>@{ }</c> block, an <c>@if</c> and its kin - from its <c>@</c> to its end.</summary>
    private sealed class Construct(long start)
    {
        /// <summary>Where its <c>@</c> stands.</summary>
        public long Start { get; } = start;

        /// <summary>Where it ends: past its last block.</summary>
        public long End { get; set; }

        /// <summary>The ranges of it that are C# as written: the rest its markup, and the expressions its markup holds.</summary>
        public List<(long Start, long End)> CSharp { get; } = [];
    }

    /// <summary>What the directives of the Razor file whose text is <paramref name="input"/> name that its class is written with, in the file's order.</summary>
    /// <param name="input">The text.</param>
    internal static IReadOnlyList<RazorNamed> NamedIn(CodeText input)
    {
        var text = input.LineFed();
        var named = new List<RazorNamed>();

        foreach (var directive in Syntax.Of(text).Directives.Where(directive => directive.Name is "inherits" or "implements" or "layout" or "model" or "inject"))
        {
            Work.Step();
            var written = Named(directive);
            var injected = directive.Name == "inject" ? Injected.Match(written) : null;

            if (written.Length == 0 || injected is { Success: false })
            {
                continue;
            }

            var line = text.LineIndex.LineAt(directive.Start);
            var column = (int)(directive.Start - text.LineIndex.StartOf(line)) + text.Slice(directive.Start, directive.End).IndexOf(written, 1 + directive.Name.Length, StringComparison.Ordinal);
            named.Add(new RazorNamed(directive.Name, injected?.Groups["type"].Value ?? written, line, column, injected is null ? null : (injected.Groups["name"].Value, column + injected.Groups["name"].Index)));
        }

        return named;
    }

    /// <summary>What <paramref name="directive"/> names, a type or a namespace: its rest without the <c>;</c> Razor lets it end with.</summary>
    private static string Named(Directive directive) => directive.Rest.TrimEnd(';').Trim();

    /// <summary>A directive a line of Razor begins with.</summary>
    /// <param name="Name">Its name: <c>using</c>, <c>inject</c>.</param>
    /// <param name="Rest">What it says, the rest of its line.</param>
    /// <param name="Start">Where its <c>@</c> stands.</param>
    /// <param name="End">Where its line ends.</param>
    private sealed record Directive(string Name, string Rest, long Start, long End);

    /// <summary>
    /// What a Razor file holds, as Razor's own parser reads it from the top, in one walk over its text with a stack of what
    /// is open - the markup, the code, the markup that code switches to - so no nesting is too deep to read: its comments
    /// (<c>@* *@</c>); its class's code blocks (<c>@code</c>, <c>@functions</c>, the brace on their line or a later one);
    /// the directives a line begins with; each statement it writes - an <c>@{ }</c> block, an <c>@if</c>, <c>@foreach</c>,
    /// <c>@try</c> and their kin, with their <c>else</c>, <c>else if</c>, <c>catch</c>, <c>finally</c> and a <c>do</c>'s
    /// <c>while</c> - its C# read by C#'s own lexer, and the markup Razor switches to inside it - an element where a
    /// statement may begin, <c>&lt;text&gt;</c>, an <c>@:</c> line, an <c>@&lt;tag&gt;</c> template - each held to the end
    /// tag that closes it, the elements of its tag it holds counted; each expression - <c>@x.y(z)</c>, <c>@await x</c>,
    /// <c>@( )</c> - in a text or an attribute's value, but a directive attribute's, whose value is C# of its own, and an
    /// address's <c>@</c> and an <c>@@</c>, which are text; and each <c>@section</c>'s markup. What is no markup - each
    /// range of it - is what the markup reader is not given.
    /// </summary>
    private sealed class Syntax
    {
        /// <summary>The characters short of which the markup holds nothing the walk reads but text.</summary>
        private static readonly SearchValues<char> Special = SearchValues.Create("@<\n{}");

        private readonly CodeText _text;
        private readonly Stack<Frame> _frames = new();

        /// <summary>The statement at the markup's top whose code the walk is in; <see langword="null"/> where it is in none.</summary>
        private Construct? _construct;

        private Syntax(CodeText text) => _text = text;

        /// <summary>The comments.</summary>
        public List<(long Start, long End)> Comments { get; } = [];

        /// <summary>The class's code blocks: where each one's word, its opening brace and its closing brace stand.</summary>
        public List<(long Keyword, long Open, long Close)> Blocks { get; } = [];

        /// <summary>The directives.</summary>
        public List<Directive> Directives { get; } = [];

        /// <summary>The statements at the markup's top, each with the C# it holds - that of the markup it switches to among it.</summary>
        public List<Construct> Constructs { get; } = [];

        /// <summary>The expressions: where each one's C# begins and ends.</summary>
        public List<(long Start, long End)> Expressions { get; } = [];

        /// <summary>The sections' markup: where each begins and ends.</summary>
        public List<(long Start, long End)> Sections { get; } = [];

        /// <summary>What is no markup: the ranges the markup reader is not given.</summary>
        public List<(long Start, long End)> Code { get; } = [];

        private long Length => _text.Length;

        /// <summary>What <paramref name="text"/> holds.</summary>
        public static Syntax Of(CodeText text)
        {
            var syntax = new Syntax(text);
            syntax.Walk();
            return syntax;
        }

        private void Walk()
        {
            _frames.Push(new Frame { Root = true });

            for (var at = 0L; at < Length;)
            {
                var frame = _frames.Peek();
                at = frame.Code ? InCode(frame, at) : InMarkup(frame, at);
            }

            // What is open at the end of the text ends with it.
            foreach (var frame in _frames.Where(frame => frame.Code))
            {
                Run(frame, Length);
            }

            if (_construct is not null)
            {
                _construct.End = Length;
            }
        }

        /// <summary>One step of the walk in markup at <paramref name="at"/>: answers where the next begins.</summary>
        private long InMarkup(Frame frame, long at)
        {
            var character = _text[at];

            if (frame.Line && character == '\n')
            {
                Pop(at);
                return at;
            }

            // A comment's text and a raw element's - a script's, a title's - hold no tag, but code they may.
            if (at < frame.TextUntil)
            {
                return character == '@' ? Transition(frame, at, inAttribute: false) : at + 1;
            }

            switch (character)
            {
                case '@':
                    return Transition(frame, at, inAttribute: false);

                case '<':
                    return Tag(frame, at);

                case '{' when frame.Section:
                    frame.Braces++;
                    return at + 1;

                case '}' when frame.Section:
                    if (frame.Braces > 0)
                    {
                        frame.Braces--;
                        return at + 1;
                    }

                    Sections.Add((frame.Start, at));
                    NotMarkup(at, at + 1);
                    _frames.Pop();
                    return at + 1;

                default:
                    return at + 1 < Length && _text.FindAny(Special, at + 1, Length) is var next and >= 0 ? next : Length;
            }
        }

        /// <summary>An <c>@</c> in markup at <paramref name="at"/>: what Razor reads it as - in an attribute's value, an expression's alone.</summary>
        private long Transition(Frame frame, long at, bool inAttribute)
        {
            if (at + 1 >= Length)
            {
                return at + 1;
            }

            var next = _text[at + 1];

            // @@ writes an @, and one an address is written with - a letter or a digit on each side of it - is text.
            if (next == '@')
            {
                return at + 2;
            }

            if (next == '*')
            {
                return Comment(at);
            }

            if (at > 0 && char.IsLetterOrDigit(_text[at - 1]) && (char.IsLetterOrDigit(next) || next == '_'))
            {
                return at + 1;
            }

            if (next == '(')
            {
                var close = CSharpExtractor.Closing(_text, at + 1);
                Expressions.Add((at + 2, close));
                NotMarkup(at, Math.Min(close + 1, Length));
                return Math.Min(close + 1, Length);
            }

            if (!inAttribute && next == '{')
            {
                var owns = Begin(at);
                NotMarkup(at, at + 2);
                _frames.Push(new Frame { Code = true, Razor = true, RunStart = at + 2, Owns = owns });
                return at + 2;
            }

            if (!SyntaxFacts.IsIdentifierStartCharacter(next))
            {
                return at + 1;
            }

            var word = Word(at + 1);
            var after = at + 1 + word.Length;

            if (!inAttribute && frame.Root && _construct is null && StartsLine(at))
            {
                if (word is "code" or "functions" && Skipped(after) is var open && open < Length && _text[open] == '{')
                {
                    var close = CSharpExtractor.Closing(_text, open);
                    Blocks.Add((at, open, close));
                    NotMarkup(at, Math.Min(close + 1, Length));
                    return Math.Min(close + 1, Length);
                }

                if (DirectiveNames.Contains(word) && (after == Length || _text[after] is ' ' or '\t' or '\n') && LineEnd(at) is var end
                    && _text.Slice(after, end).Trim() is var rest && (word != "using" || !rest.StartsWith('(')))
                {
                    Directives.Add(new Directive(word, rest, at, end));
                    NotMarkup(at, end);
                    return end;
                }

                // A section's markup is held to the brace that closes it.
                if (word == "section" && Skipped(after) is var named && Word(named) is { Length: > 0 } section && Skipped(named + section.Length) is var brace && brace < Length && _text[brace] == '{')
                {
                    NotMarkup(at, brace + 1);
                    _frames.Push(new Frame { Section = true, Start = brace + 1 });
                    return brace + 1;
                }
            }

            if (!inAttribute && StatementWords.Contains(word))
            {
                return Statement(at, word, after);
            }

            // An implicit expression: a name, and what Razor reads after it with no space - members, calls, indexes.
            var start = at + 1;
            var past = word == "await" && after < Length && _text[after] == ' ' && Skipped(after) is var awaited && awaited < Length && SyntaxFacts.IsIdentifierStartCharacter(_text[awaited])
                ? Implicit(awaited)
                : Implicit(start);

            Expressions.Add((start, past));
            NotMarkup(at, past);
            return past;
        }

        /// <summary>Where the implicit expression whose first name begins at <paramref name="start"/> ends.</summary>
        private long Implicit(long start)
        {
            var end = start + Word(start).Length;

            while (end < Length)
            {
                var character = _text[end];

                if (character is '(' or '[')
                {
                    end = Math.Min(CSharpExtractor.Closing(_text, end) + 1, Length);
                }
                else if (character == '.' && end + 1 < Length && SyntaxFacts.IsIdentifierStartCharacter(_text[end + 1]))
                {
                    end += 1 + Word(end + 1).Length;
                }
                else if (character == '?' && end + 2 < Length && _text[end + 1] == '.' && SyntaxFacts.IsIdentifierStartCharacter(_text[end + 2]))
                {
                    end += 2 + Word(end + 2).Length;
                }
                else if (character == '?' && end + 1 < Length && _text[end + 1] == '[')
                {
                    end = Math.Min(CSharpExtractor.Closing(_text, end + 1) + 1, Length);
                }
                else
                {
                    break;
                }
            }

            return end;
        }

        /// <summary>A statement at <paramref name="at"/>, its word ending at <paramref name="after"/>: its parenthesis, where it has one, and its block.</summary>
        private long Statement(long at, string word, long after)
        {
            var owns = Begin(at);
            NotMarkup(at, at + 1);
            var past = after;

            if (word is not ("do" or "try"))
            {
                var open = Skipped(after);

                if (open >= Length || _text[open] != '(')
                {
                    CSharp(at + 1, after);
                    return Ended(owns, after);
                }

                past = Math.Min(CSharpExtractor.Closing(_text, open) + 1, Length);
            }

            CSharp(at + 1, past);
            return Body(past, word switch { "if" => "if", "try" => "try", "do" => "do", _ => null }, owns);
        }

        /// <summary>The block a statement's head ends before at <paramref name="at"/>, its code read in its turn; where none follows, the statement's end.</summary>
        private long Body(long at, string? continued, bool owns)
        {
            var brace = Skipped(at);

            if (brace >= Length || _text[brace] != '{')
            {
                return Ended(owns, at);
            }

            _frames.Push(new Frame { Code = true, RunStart = brace, Statement = continued, Owns = owns });
            return brace + 1;
        }

        /// <summary>
        /// One run of the walk in C# from <paramref name="at"/>, token by token as C#'s own lexer reads it: to the markup a
        /// statement switches to, a comment of Razor's, or the brace that closes the block; answers where the walk goes on.
        /// </summary>
        private long InCode(Frame frame, long at)
        {
            foreach (var (kind, start, _) in CSharpExtractor.TokensFrom(_text, at))
            {
                if (kind == SyntaxKind.EndOfFileToken)
                {
                    break;
                }


                if (_text[start] == '@' && start + 1 < Length)
                {
                    switch (_text[start + 1])
                    {
                        case '*':
                            Run(frame, start);
                            var end = Comment(start);
                            frame.RunStart = end;
                            return end;

                        case ':' when frame.StatementStart:
                            Run(frame, start);
                            NotMarkup(start, start + 2);
                            _frames.Push(new Frame { Line = true });
                            return start + 2;

                        case '<' when start + 2 < Length && char.IsLetter(_text[start + 2]):
                            Run(frame, start);
                            NotMarkup(start, start + 1);
                            _frames.Push(new Frame { Tag = TagName(start + 2) });
                            return start + 1;

                        // A block of Razor's in code is its code where it stands, its braces no scope.
                        case '{':
                            Run(frame, start);
                            NotMarkup(start, start + 2);
                            _frames.Push(new Frame { Code = true, Razor = true, RunStart = start + 2 });
                            return start + 2;

                        // A statement written with an @ in code is the statement: the @ Razor's, the word C#'s.
                        case var _ when frame.StatementStart && StatementWords.Contains(Word(start + 1)):
                            Run(frame, start);
                            NotMarkup(start, start + 1);
                            frame.RunStart = start + 1;
                            return start + 1;

                        default:
                            break;
                    }
                }

                // An element where a statement may begin is markup, to the end tag that closes it.
                if (_text[start] == '<' && frame.StatementStart && frame.Parens == 0 && start + 1 < Length && char.IsLetter(_text[start + 1]))
                {
                    Run(frame, start);
                    _frames.Push(new Frame { Tag = TagName(start + 1) });
                    return start;
                }

                switch (kind)
                {
                    case SyntaxKind.OpenBraceToken:
                        frame.Braces++;
                        frame.StatementStart = true;
                        break;

                    case SyntaxKind.CloseBraceToken when frame.Braces == 0:
                        return Closed(frame, start);

                    case SyntaxKind.CloseBraceToken:
                        frame.Braces--;
                        frame.StatementStart = true;
                        break;

                    case SyntaxKind.SemicolonToken or SyntaxKind.ColonToken:
                        frame.StatementStart = frame.Parens == 0;
                        break;

                    case SyntaxKind.OpenParenToken or SyntaxKind.OpenBracketToken:
                        frame.Parens++;
                        frame.StatementStart = false;
                        break;

                    case SyntaxKind.CloseParenToken or SyntaxKind.CloseBracketToken:
                        frame.Parens = Math.Max(frame.Parens - 1, 0);
                        frame.StatementStart = false;
                        break;

                    case SyntaxKind.ElseKeyword or SyntaxKind.DoKeyword:
                        frame.StatementStart = true;
                        break;

                    default:
                        frame.StatementStart = false;
                        break;
                }
            }

            Run(frame, Length);
            return Length;
        }

        /// <summary>The brace at <paramref name="close"/> that closes a block of code: a statement's goes on where its words say - <c>else</c>, <c>catch</c>, <c>finally</c>, a <c>do</c>'s <c>while</c>.</summary>
        private long Closed(Frame frame, long close)
        {
            _frames.Pop();

            if (frame.Razor)
            {
                Run(frame, close);
                NotMarkup(close, close + 1);
                Resume(close + 1);
                return Ended(frame.Owns, close + 1);
            }

            Run(frame, close + 1);
            var at = Skipped(close + 1);
            var word = Word(at);

            switch (frame.Statement, word)
            {
                case ("if", "else"):
                    var next = Skipped(at + word.Length);

                    if (Word(next) == "if" && Skipped(next + 2) is var open && open < Length && _text[open] == '(')
                    {
                        var past = Math.Min(CSharpExtractor.Closing(_text, open) + 1, Length);
                        CSharp(close + 1, past);
                        return Body(past, "if", frame.Owns);
                    }

                    CSharp(close + 1, at + word.Length);
                    return Body(at + word.Length, null, frame.Owns);

                case ("try", "catch"):
                    var caught = at + word.Length;

                    if (Skipped(caught) is var declared && declared < Length && _text[declared] == '(')
                    {
                        caught = Math.Min(CSharpExtractor.Closing(_text, declared) + 1, Length);
                    }

                    if (Skipped(caught) is var filter && Word(filter) == "when" && Skipped(filter + 4) is var condition && condition < Length && _text[condition] == '(')
                    {
                        caught = Math.Min(CSharpExtractor.Closing(_text, condition) + 1, Length);
                    }

                    CSharp(close + 1, caught);
                    return Body(caught, "try", frame.Owns);

                case ("try", "finally"):
                    CSharp(close + 1, at + word.Length);
                    return Body(at + word.Length, null, frame.Owns);

                case ("do", "while") when Skipped(at + word.Length) is var looped && looped < Length && _text[looped] == '(':
                    var ends = Math.Min(CSharpExtractor.Closing(_text, looped) + 1, Length);

                    if (Skipped(ends) is var semicolon && semicolon < Length && _text[semicolon] == ';')
                    {
                        ends = semicolon + 1;
                    }

                    CSharp(close + 1, ends);
                    return Ended(frame.Owns, ends);

                default:
                    return Ended(frame.Owns, close + 1);
            }
        }

        /// <summary>A tag in markup at <paramref name="at"/>, an end tag among them: the markup code switched to ends at the end tag that closes it.</summary>
        private long Tag(Frame frame, long at)
        {
            if (_text.At(at, "<!--"))
            {
                var end = _text.IndexOf("-->", at + 4);
                frame.TextUntil = end < 0 ? Length : end;
                return at + 4;
            }

            if (at + 1 < Length && _text[at + 1] == '/')
            {
                var name = TagName(at + 2);
                var past = _text.IndexOf('>', at) is var greater and >= 0 ? greater + 1 : Length;

                if (frame.Tag is not null && string.Equals(name, frame.Tag, StringComparison.OrdinalIgnoreCase) && --frame.Depth == 0)
                {
                    // <text> is Razor's, no markup of the page.
                    if (frame.Tag == "text")
                    {
                        NotMarkup(at, past);
                    }

                    Pop(past);
                }

                return past;
            }

            if (at + 1 >= Length || !char.IsLetter(_text[at + 1]))
            {
                return at + 1;
            }

            var tag = TagName(at + 1);
            var (closed, selfClosing) = Attributes(frame, at + 1 + tag.Length);

            if (frame.Tag is not null && string.Equals(tag, frame.Tag, StringComparison.OrdinalIgnoreCase))
            {
                if (frame.Tag == "text" && frame.Depth == 0)
                {
                    NotMarkup(at, closed);
                }

                if (!selfClosing && !MarkupText.IsVoid(tag))
                {
                    frame.Depth++;
                }

                if (frame.Depth == 0)
                {
                    Pop(closed);
                    return closed;
                }
            }

            if (!selfClosing && MarkupText.IsRaw(tag))
            {
                frame.TextUntil = EndTagOf(tag, closed) is var ends and >= 0 ? ends : Length;
            }

            return closed;
        }

        /// <summary>The attributes of a start tag from <paramref name="at"/>: answers where it ends and whether <c>/&gt;</c> ends it.</summary>
        private (long End, bool SelfClosing) Attributes(Frame frame, long at)
        {
            while (at < Length)
            {
                at = Skipped(at);

                if (at >= Length)
                {
                    break;
                }

                var character = _text[at];

                if (character == '>')
                {
                    return (at + 1, false);
                }

                if (character == '/' && at + 1 < Length && _text[at + 1] == '>')
                {
                    return (at + 2, true);
                }

                if (character == '@' && at + 1 < Length && _text[at + 1] == '*')
                {
                    at = Comment(at);
                    continue;
                }

                // A directive attribute - @onclick, @bind - is named with its @; its value is C# of its own.
                var name = at;

                while (at < Length && !char.IsWhiteSpace(_text[at]) && _text[at] is not ('=' or '>') && !(_text[at] == '/' && at + 1 < Length && _text[at + 1] == '>'))
                {
                    at++;
                }

                if (at == name)
                {
                    at++;
                    continue;
                }

                var directive = _text[name] == '@';
                var equals = Skipped(at);

                if (equals >= Length || _text[equals] != '=')
                {
                    continue;
                }

                var value = Skipped(equals + 1);

                if (value < Length && _text[value] is '"' or '\'')
                {
                    var quote = _text[value];

                    for (at = value + 1; at < Length && _text[at] != quote;)
                    {
                        at = !directive && _text[at] == '@' ? Transition(frame, at, inAttribute: true) : at + 1;
                    }

                    at = Math.Min(at + 1, Length);
                }
                else
                {
                    for (at = value; at < Length && !char.IsWhiteSpace(_text[at]) && _text[at] != '>';)
                    {
                        at = !directive && _text[at] == '@' ? Transition(frame, at, inAttribute: true) : at + 1;
                    }
                }
            }

            return (Length, false);
        }

        /// <summary>A comment of Razor's at <paramref name="at"/>: answers where it ends.</summary>
        private long Comment(long at)
        {
            var end = _text.IndexOf("*@", at + 2) is var stop and >= 0 ? stop + 2 : Length;
            Comments.Add((at, end));
            NotMarkup(at, end);
            return end;
        }

        /// <summary>Begins a statement at <paramref name="at"/>: one at the markup's top where none is under way; answers whether it is.</summary>
        private bool Begin(long at)
        {
            if (_construct is not null)
            {
                return false;
            }

            _construct = new Construct(at);
            Constructs.Add(_construct);
            return true;
        }

        /// <summary>Ends the statement at the markup's top at <paramref name="at"/>, where <paramref name="owns"/>; answers where the walk goes on.</summary>
        private long Ended(bool owns, long at)
        {
            if (owns && _construct is not null)
            {
                _construct.End = at;
                _construct = null;
            }

            return at;
        }

        /// <summary>Ends the markup code switched to at <paramref name="at"/>: the code goes on there, where a statement may begin.</summary>
        private void Pop(long at)
        {
            _frames.Pop();
            Resume(at);
        }

        /// <summary>Goes on with the code under what ended at <paramref name="at"/>, where one is: there, where a statement may begin.</summary>
        private void Resume(long at)
        {
            if (_frames.TryPeek(out var below) && below.Code)
            {
                below.RunStart = at;
                below.StatementStart = true;
            }
        }

        /// <summary>The C# of <paramref name="frame"/> from where it last began to <paramref name="end"/>.</summary>
        private void Run(Frame frame, long end)
        {
            if (end > frame.RunStart)
            {
                CSharp(frame.RunStart, end);
            }

            frame.RunStart = Math.Max(frame.RunStart, end);
        }

        /// <summary>C# of the statement under way, from <paramref name="start"/> to <paramref name="end"/>.</summary>
        private void CSharp(long start, long end)
        {
            if (end > start)
            {
                _construct?.CSharp.Add((start, end));
                NotMarkup(start, end);
            }
        }

        /// <summary>Holds that the text from <paramref name="start"/> to <paramref name="end"/> is no markup.</summary>
        private void NotMarkup(long start, long end)
        {
            if (end > start)
            {
                Code.Add((start, end));
            }
        }

        /// <summary>The name written at <paramref name="at"/>, as C# writes one; empty where none is.</summary>
        private string Word(long at)
        {
            if (at >= Length || !SyntaxFacts.IsIdentifierStartCharacter(_text[at]))
            {
                return string.Empty;
            }

            var end = at + 1;

            while (end < Length && SyntaxFacts.IsIdentifierPartCharacter(_text[end]))
            {
                end++;
            }

            return _text.Slice(at, end);
        }

        /// <summary>The tag's name written at <paramref name="at"/>: what stands to a space, a <c>/</c> or a <c>&gt;</c>.</summary>
        private string TagName(long at)
        {
            var end = at;

            while (end < Length && !char.IsWhiteSpace(_text[end]) && _text[end] is not ('/' or '>'))
            {
                end++;
            }

            return _text.Slice(at, end);
        }

        /// <summary>Where the first character from <paramref name="at"/> that is no white space stands, line breaks among it.</summary>
        private long Skipped(long at)
        {
            while (at < Length && char.IsWhiteSpace(_text[at]))
            {
                at++;
            }

            return at;
        }

        /// <summary>Where the end tag of <paramref name="tag"/> - <c>&lt;/</c> and its name, in any case - first stands from <paramref name="from"/> on; -1 where none does.</summary>
        private long EndTagOf(string tag, long from)
        {
            var written = $"</{tag}";

            for (var at = from < Length ? _text.Find('<', from, Length) : -1; at >= 0; at = at + 1 < Length ? _text.Find('<', at + 1, Length) : -1)
            {
                if (_text.At(at, written, StringComparison.OrdinalIgnoreCase))
                {
                    return at;
                }
            }

            return -1;
        }

        /// <summary>Where the line <paramref name="at"/> stands on ends.</summary>
        private long LineEnd(long at) => _text.IndexOf('\n', at) is var end and >= 0 ? end : Length;

        /// <summary>Whether nothing but white space is before <paramref name="at"/> on its line.</summary>
        private bool StartsLine(long at)
        {
            for (var before = at - 1; before >= 0 && _text[before] != '\n'; before--)
            {
                if (_text[before] is not (' ' or '\t'))
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>What is open where the walk stands: markup - the file's, a section's, what code switched to - or a block of code.</summary>
    private sealed class Frame
    {
        /// <summary>Whether it is code; markup otherwise.</summary>
        public bool Code { get; init; }

        /// <summary>Whether it is the file's markup, at its top.</summary>
        public bool Root { get; init; }

        /// <summary>The tag of the element code switched to markup at, whose end tag ends it.</summary>
        public string? Tag { get; init; }

        /// <summary>How many elements of <see cref="Tag"/> are open.</summary>
        public int Depth { get; set; }

        /// <summary>Whether it is an <c>@:</c> line, which its line's end ends.</summary>
        public bool Line { get; init; }

        /// <summary>Whether it is a section's markup, which the brace that closes it ends.</summary>
        public bool Section { get; init; }

        /// <summary>Where a section's markup begins.</summary>
        public long Start { get; init; }

        /// <summary>How many braces are open: a section's text's, a block's code's.</summary>
        public int Braces { get; set; }

        /// <summary>Where the text that holds no tag - a comment's, a raw element's - ends.</summary>
        public long TextUntil { get; set; }

        /// <summary>Whether it is a <c>@{ }</c> block, whose braces are no C#.</summary>
        public bool Razor { get; init; }

        /// <summary>Where its C# last began.</summary>
        public long RunStart { get; set; }

        /// <summary>The statement whose block it is, where words may go on with it: <c>if</c>, <c>try</c>, <c>do</c>.</summary>
        public string? Statement { get; init; }

        /// <summary>Whether its close ends the statement at the markup's top.</summary>
        public bool Owns { get; init; }

        /// <summary>How many parentheses and brackets are open.</summary>
        public int Parens { get; set; }

        /// <summary>Whether a statement may begin where the walk stands.</summary>
        public bool StatementStart { get; set; } = true;
    }

    /// <summary>An <c>@inject</c>'s rest: a type and the name it is given.</summary>
    private static readonly Regex Injected = LinearRegex.Compile(@"^(?<type>.+?)\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)$");

    /// <summary>A <c>@typeparam</c>'s rest: the parameter's name and the constraints its <c>where</c> gives.</summary>
    private static readonly Regex TypeParameter = LinearRegex.Compile(@"^(?<name>[A-Za-z_][A-Za-z0-9_]*)(?<where>\s+where\s+.*)?$");
}

/// <summary>A Razor file as it reads by itself (<see cref="RazorExtractor.Read(CodeFileInput, string?)"/>).</summary>
/// <param name="Whole">All of it: its class and what that declares, with what the C# it holds writes.</param>
/// <param name="Class">The id of the class it is compiled to; null of a file nothing of which is read.</param>
/// <param name="Styled">What its markup names that no compiler reads: a class or an id, of the rule that styles it.</param>
/// <param name="Addresses">The files its markup's addresses name.</param>
/// <param name="Tags">Its elements, in the order the file writes them.</param>
internal sealed record RazorRead(FileExtract Whole, QualifiedName? Class, IReadOnlyList<ExtractReference> Styled, IReadOnlyList<ExtractPath> Addresses, IReadOnlyList<RazorTag> Tags);

/// <summary>An element a Razor file's markup writes.</summary>
/// <param name="Name">Its tag, as written.</param>
/// <param name="Line">The line it begins on.</param>
/// <param name="Attributes">Each attribute it writes, by its name as written, with the line that stands on.</param>
internal sealed record RazorTag(string Name, int Line, IReadOnlyList<(string Name, int Line)> Attributes)
{
    private const string Bind = "@bind-";

    /// <summary>The line of the first attribute that sets each parameter, by the parameter's name.</summary>
    private readonly Lazy<Dictionary<string, int>> _lines = new(() =>
    {
        var lines = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, line) in Work.Each(Attributes))
        {
            if (!name.StartsWith(Bind, StringComparison.OrdinalIgnoreCase))
            {
                lines.TryAdd(name.TrimStart('@'), line);
                continue;
            }

            var set = name[Bind.Length..].Split(':')[0];
            lines.TryAdd(set, line);
            lines.TryAdd($"{set}Changed", line);
            lines.TryAdd($"{set}Expression", line);
        }

        return lines;
    });

    /// <summary>
    /// The line of the attribute that sets the parameter <paramref name="parameter"/>: one of its name, in any case, as Blazor finds a
    /// parameter, or the <c>@bind-</c> of it, which sets the two of its change and its expression too; the tag's where none is written.
    /// </summary>
    /// <param name="parameter">The name what sets it says.</param>
    public int LineOf(string parameter) => _lines.Value.GetValueOrDefault(parameter, Line);
}

/// <summary>What a directive of a Razor file names that its class is written with: a type, and, of an <c>@inject</c>, the property it is given as.</summary>
/// <param name="Directive">The directive's name: <c>inherits</c>, <c>implements</c>, <c>layout</c>, <c>model</c>, <c>inject</c>.</param>
/// <param name="Type">The type, as written.</param>
/// <param name="Line">The line it stands on.</param>
/// <param name="Column">Where on that line the type begins, from 0.</param>
/// <param name="Property">The property's name, with where on the line it begins; null of any other directive.</param>
internal sealed record RazorNamed(string Directive, string Type, int Line, int Column, (string Name, int Column)? Property);
