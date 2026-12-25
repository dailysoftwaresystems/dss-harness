using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

/// <summary>
/// A stand-in of the SDK's Razor generator, which the double's compiler run runs where a project's SDK is a Razor one
/// (<see cref="MsbuildDouble"/>): of each Razor file the build gives its compiler it writes the C# the real one writes of what
/// the rows' files hold, in the real one's layout and shape - the class, by the build's root namespace and the file's path; its
/// checksum's line, which names the file; each piece of code the file writes under a <c>#line</c> of its own place; what sets
/// Razor itself up under none -, a tag a component's or a tag helper's only where the compiler finds one of that name by the
/// file's usings. It knows no markup the rows do not write; the machine's own generator is what
/// <see cref="CSharpRazorTests"/> holds it to.
/// </summary>
internal static class RazorDouble
{
    /// <summary>The name of the real generator's assembly.</summary>
    public const string Assembly = "Microsoft.CodeAnalysis.Razor.Compiler";

    /// <summary>The full name of the real generator's type.</summary>
    public const string Type = "Microsoft.NET.Sdk.Razor.SourceGenerators.RazorSourceGenerator";

    /// <summary>The name of the assembly that stands for ASP.NET Core's own.</summary>
    public const string Library = "Microsoft.AspNetCore.Components";

    private const string LibrarySource = """
        using System;
        using System.Diagnostics.CodeAnalysis;
        using System.Threading.Tasks;

        namespace Microsoft.AspNetCore.Components
        {
            public interface IComponent { }
            public abstract class ComponentBase : IComponent { protected virtual void BuildRenderTree(Rendering.RenderTreeBuilder __builder) { } protected virtual void OnInitialized() { } }
            public delegate void RenderFragment(Rendering.RenderTreeBuilder builder);
            public delegate RenderFragment RenderFragment<TValue>(TValue value);
            public abstract class LayoutComponentBase : ComponentBase { [Parameter] public RenderFragment? Body { get; set; } }
            public sealed class LayoutAttribute(Type layoutType) : Attribute { public Type LayoutType { get; } = layoutType; }
            public sealed class ParameterAttribute : Attribute { public bool CaptureUnmatchedValues { get; set; } }
            public sealed class InjectAttribute : Attribute { }
            public sealed class RouteAttribute(string template) : Attribute { public string Template { get; } = template; }
            public struct EventCallback { public static readonly EventCallbackFactory Factory = new(); }
            public struct EventCallback<TValue> { public Task InvokeAsync(TValue value) => Task.CompletedTask; }
            public sealed class EventCallbackFactory
            {
                public EventCallback Create(object receiver, Action callback) => default;
                public EventCallback<TValue> Create<TValue>(object receiver, Action<TValue> callback) => default;
                public EventCallback<TValue> Create<TValue>(object receiver, Action callback) => default;
            }
        }

        namespace Microsoft.AspNetCore.Components.Rendering
        {
            public sealed class RenderTreeBuilder
            {
                public void OpenElement(int sequence, string name) { }
                public void CloseElement() { }
                public void OpenComponent<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TComponent>(int sequence) where TComponent : notnull, IComponent { }
                public void CloseComponent() { }
                public void AddAttribute(int sequence, string name, object? value) { }
                public void AddComponentParameter(int sequence, string name, object? value) { }
                public void AddContent(int sequence, object? value) { }
                public void AddContent(int sequence, RenderFragment? value) { }
                public void AddMarkupContent(int sequence, string? value) { }
            }
        }

        namespace Microsoft.AspNetCore.Razor.TagHelpers
        {
            public interface ITagHelper { }
            public abstract class TagHelper : ITagHelper { public virtual void Process() { } }
        }

        namespace Microsoft.AspNetCore.Mvc.Razor
        {
            public sealed class HtmlHelper { public object Partial(string view, object? model = null) => view; }
            public sealed class TagHelperScopeManager { public void Begin(string tag, int mode) { } public void End() { } }
            public abstract class RazorPage<TModel>
            {
                public TModel Model => default!;
                public HtmlHelper Html => new();
                protected TagHelperScopeManager __tagHelperScopeManager => new();
                public abstract Task ExecuteAsync();
                public virtual void Write(object? value) { }
                public virtual void WriteLiteral(object? value) { }
                protected TTagHelper CreateTagHelper<TTagHelper>() where TTagHelper : class, global::Microsoft.AspNetCore.Razor.TagHelpers.ITagHelper => default!;
            }
        }
        """;

    private static readonly Lazy<byte[]> Emitted = new(() => MsbuildDouble.Emit(Library, LibrarySource));

    private static readonly Regex Directive = LinearRegex.Compile("^@(?<word>[a-zA-Z]+)[ \\t]*(?<rest>[^\\r\\n]*?)[ \\t]*\\r?$", RegexOptions.Multiline);

    private static readonly HashSet<string> Directives = new(StringComparer.Ordinal) { "page", "using", "inherits", "implements", "inject", "typeparam", "namespace", "model", "attribute", "addTagHelper", "layout" };

    /// <summary>The image of the assembly that stands for ASP.NET Core's own.</summary>
    public static byte[] Image => Emitted.Value;

    /// <summary>Whether <paramref name="path"/> is a file Razor compiles.</summary>
    public static bool Is(string path) => path.EndsWith(".razor", StringComparison.Ordinal) || path.EndsWith(".cshtml", StringComparison.Ordinal);

    /// <summary>What the generator writes of <paramref name="files"/>, the Razor files of a build, by the hint name of each.</summary>
    /// <param name="files">Each file's full path as the compiler is given it, its path from the project's folder with forward separators, and its text.</param>
    /// <param name="root">The build's root namespace.</param>
    /// <param name="build">The build's compilation, of its own sources and references.</param>
    /// <param name="older">Whether as the SDK's 8.0.1xx writes it: a parameter by its name's text, and what a directive names - a base, a layout, an injected property - with no line of its own.</param>
    public static IReadOnlyList<(string Hint, string Text)> Of(IReadOnlyList<(string Full, string Path, string Text)> files, string root, CSharpCompilation build, bool older = false)
    {
        var options = (CSharpParseOptions?)build.SyntaxTrees.FirstOrDefault()?.Options ?? CSharpParseOptions.Default;
        var declared = build.AddSyntaxTrees(files.Select(file => CSharpSyntaxTree.ParseText(new Writer(file, files, root, null, older).Text(), options)));
        return [.. files.Select(file => (file.Path[..^Path.GetExtension(file.Path).Length] + "_" + Path.GetExtension(file.Path)[1..] + ".g.cs", new Writer(file, files, root, declared, older).Text()))];
    }

    /// <summary>Writes one file's class; its members and its bases alone, no markup, where <paramref name="known"/>, which the types its tags name are found in, is null.</summary>
    private sealed class Writer((string Full, string Path, string Text) file, IReadOnlyList<(string Full, string Path, string Text)> files, string root, CSharpCompilation? known, bool older)
    {
        private readonly StringBuilder _out = new();
        private readonly string _text = file.Text;
        private readonly bool _view = file.Path.EndsWith(".cshtml", StringComparison.Ordinal);
        private readonly List<(int Start, int End)> _members = [];
        private readonly List<string> _spaces = [];
        private int _sequence;
        private int _depth = 1;

        private string Builder => _depth == 1 ? "__builder" : $"__builder{_depth}";

        /// <summary>A file's or a folder's name as Razor makes a class's or a namespace's of it: each character C# takes in none an underscore, one put before a digit it begins with.</summary>
        private static string Name(string written)
            => (written[0] is >= '0' and <= '9' ? "_" : string.Empty) + string.Concat(written.Select(letter => SyntaxFacts.IsIdentifierPartCharacter(letter) ? letter : '_'));

        public string Text()
        {
            var stem = file.Path[..^Path.GetExtension(file.Path).Length];
            var folder = stem.Contains('/', StringComparison.Ordinal) ? stem[..stem.LastIndexOf('/')] : string.Empty;
            var importing = files.Where(other => Path.GetFileName(other.Path) == (_view ? "_ViewImports.cshtml" : "_Imports.razor") && other.Path != file.Path && Under(folder, other.Path)).OrderBy(other => other.Path.Length).ToList();
            var own = DirectivesOf(_text).ToList();
            var space = own.FirstOrDefault(one => one.Word == "namespace").Said
                ?? importing.AsEnumerable().Reverse().SelectMany(from => DirectivesOf(from.Text).Where(one => one.Word == "namespace").Select(one => Below(one.Said, from.Path, folder))).FirstOrDefault()
                ?? (_view ? "AspNetCoreGeneratedDocument" : string.Join('.', folder.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Name).Prepend(root)));
            var name = Name(_view ? stem : stem[(stem.LastIndexOf('/') + 1)..]);
            var imports = Path.GetFileNameWithoutExtension(file.Path) is "_Imports";

            _out.Append(CultureInfo.InvariantCulture, $"#pragma checksum \"{file.Full}\" \"{{8829d00f-11b8-4213-878b-770e8597ac16}}\" \"00\"\n// <auto-generated/>\n#pragma warning disable 1591\nnamespace {space}\n{{\n    #line default\n");

            foreach (var space_ in new[] { "System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Threading.Tasks" }.Concat(_view ? [] : new[] { "Microsoft.AspNetCore.Components" }))
            {
                _out.Append(CultureInfo.InvariantCulture, $"    using global::{space_};\n");
                _spaces.Add(space_);
            }

            foreach (var (full, text, one) in importing.Append(file).SelectMany(from => DirectivesOf(from.Text).Where(one => one.Word == "using").Select(one => (from.Full, from.Text, one))))
            {
                Mapped(full, text, one.At + 1, one.At + 6 + one.Said.Length + (one.SaidAt - one.At - 6), string.Empty);
                _out.Append("    ;\n");
                _spaces.Add(one.Said);
            }

            for (var within = space; within.Length > 0; within = within.Contains('.', StringComparison.Ordinal) ? within[..within.LastIndexOf('.')] : string.Empty)
            {
                _spaces.Add(within);
            }

            _out.Append("    #line default\n    #line hidden\n");

            foreach (var page in own.Where(one => one.Word == "page" && one.Said.Length > 0))
            {
                _out.Append("    [global::Microsoft.AspNetCore.Components.RouteAttribute(\n");
                Own(page.SaidAt, page.SaidAt + page.Said.Length, string.Empty);
                _out.Append("    )]\n");
            }

            foreach (var layout in own.Where(one => one.Word == "layout"))
            {
                _out.Append("    [global::Microsoft.AspNetCore.Components.LayoutAttribute(typeof(\n");
                Directed(layout.SaidAt, layout.SaidAt + layout.Said.Length);
                _out.Append("    ))]\n");
            }

            foreach (var (full, text, one) in importing.Append(file).SelectMany(from => DirectivesOf(from.Text).Where(one => one.Word == "attribute").Select(one => (from.Full, from.Text, one))))
            {
                Mapped(full, text, one.SaidAt, one.SaidAt + one.Said.Length, string.Empty);
            }

            var generic = own.Where(one => one.Word == "typeparam").Select(one => one.Said).ToList();
            _out.Append(CultureInfo.InvariantCulture, $"    {(_view ? "internal sealed" : "public partial")} class {name}{(generic.Count == 0 ? string.Empty : $"<{string.Join(", ", generic)}>")} : ");

            if (_view)
            {
                _out.Append("global::Microsoft.AspNetCore.Mvc.Razor.RazorPage<\n");

                if (own.FirstOrDefault(one => one.Word == "model") is { Said: { } } model)
                {
                    Own(model.SaidAt, model.SaidAt + model.Said.Length, string.Empty);
                }
                else
                {
                    _out.Append("dynamic\n");
                }

                _out.Append("    >\n");
            }
            else if (own.FirstOrDefault(one => one.Word == "inherits") is { Said: { } } inherits)
            {
                _out.Append('\n');
                Directed(inherits.SaidAt, inherits.SaidAt + inherits.Said.Length);
            }
            else
            {
                _out.Append(imports ? "object\n" : "global::Microsoft.AspNetCore.Components.ComponentBase\n");
            }

            foreach (var implements in own.Where(one => one.Word == "implements"))
            {
                _out.Append("    , \n");
                Directed(implements.SaidAt, implements.SaidAt + implements.Said.Length);
            }

            _out.Append("    {\n");

            if (!imports)
            {
                _out.Append(_view ? "        public async override global::System.Threading.Tasks.Task ExecuteAsync()\n        {\n" : "        protected override void BuildRenderTree(global::Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder __builder)\n        {\n");
                Markup(0, '\0');
                _out.Append("        }\n");
            }

            foreach (var (start, end) in _members)
            {
                Own(start, end, string.Empty);
            }

            foreach (var inject in own.Where(one => one.Word == "inject"))
            {
                var at = inject.Said.LastIndexOf(' ');
                _out.Append("        [global::Microsoft.AspNetCore.Components.InjectAttribute] private \n");
                Directed(inject.SaidAt, inject.SaidAt + at);
                Directed(inject.SaidAt + at + 1, inject.SaidAt + inject.Said.Length);
                _out.Append("         { get; set; } = default!;\n");
            }

            return _out.Append("    }\n}\n#pragma warning restore 1591\n").ToString();
        }

        /// <summary>Writes the markup from <paramref name="at"/> to <paramref name="close"/>, or the text's end; what follows it.</summary>
        private int Markup(int at, char close)
        {
            var open = new Stack<(string Tag, bool Component)>();

            while (at < _text.Length && !(_text[at] == close && close != '\0'))
            {
                if (_text[at] == '@' && at + 1 < _text.Length)
                {
                    at = Code(at);
                }
                else if (_text[at] == '<' && at + 1 < _text.Length && (char.IsLetter(_text[at + 1]) || _text[at + 1] == '/'))
                {
                    at = Tag(at, open);
                }
                else
                {
                    at++;
                }
            }

            return at;
        }

        /// <summary>Writes what the <c>@</c> at <paramref name="at"/> begins; what follows it.</summary>
        private int Code(int at)
        {
            var word = new string([.. _text.Skip(at + 1).TakeWhile(char.IsLetter)]);

            if (Directives.Contains(word))
            {
                return _text.IndexOf('\n', at) is var end and >= 0 ? end : _text.Length;
            }

            if (word is "code" or "functions")
            {
                var brace = _text.IndexOf('{', at);
                var end = Closing(brace);
                _members.Add((brace + 1, end));
                return end + 1;
            }

            if (_text[at + 1] == '{')
            {
                var end = Closing(at + 1);
                Own(at + 2, end, string.Empty);
                return end + 1;
            }

            if (word is "if" or "foreach")
            {
                var brace = _text.IndexOf('{', at);
                Own(at + 1, brace + 1, string.Empty);
                var end = Markup(brace + 1, '}');
                Own(end, end + 1, string.Empty);
                return end + 1;
            }

            var (start, stop) = Expression(at);
            Content(start, stop);
            return _text[at + 1] == '(' ? stop + 1 : stop;
        }

        private void Content(int start, int stop)
        {
            Own(start, stop, _view ? "Write(" : $"{Builder}.AddContent({_sequence++}, ");
            _out.Append("            );\n");
        }

        /// <summary>The expression the <c>@</c> at <paramref name="at"/> begins, its parentheses no part of it.</summary>
        private (int Start, int End) Expression(int at)
        {
            if (_text[at + 1] == '(')
            {
                return (at + 2, Closing(at + 1));
            }

            var end = at + 1;

            while (end < _text.Length)
            {
                if (char.IsLetterOrDigit(_text[end]) || _text[end] == '_' || (_text[end] == '.' && end + 1 < _text.Length && char.IsLetter(_text[end + 1])))
                {
                    end++;
                }
                else if (_text[end] is '(' or '[')
                {
                    end = Closing(end) + 1;
                }
                else
                {
                    break;
                }
            }

            return (at + 1, end);
        }

        /// <summary>Writes the tag at <paramref name="at"/>, in the tags <paramref name="open"/> holds; what follows it.</summary>
        private int Tag(int at, Stack<(string Tag, bool Component)> open)
        {
            var end = at + 1;

            if (_text[end] == '/')
            {
                end = _text.IndexOf('>', end);

                if (open.TryPop(out var closed))
                {
                    Close(closed.Component);
                }

                return end + 1;
            }

            while (char.IsLetterOrDigit(_text[end]) || _text[end] is '.' or '-' or '_')
            {
                end++;
            }

            var tag = _text[(at + 1)..end];
            var component = char.IsUpper(tag[0]) && !_view ? Find(tag, "ComponentBase") : null;
            var helper = _view ? Find($"{char.ToUpperInvariant(tag[0])}{tag[1..]}TagHelper", "TagHelper") : null;

            if (component is not null)
            {
                _out.Append(CultureInfo.InvariantCulture, $"            {Builder}.OpenComponent<{Whole(component)}>({_sequence++});\n");
            }
            else if (!_view)
            {
                _out.Append(CultureInfo.InvariantCulture, $"            {Builder}.OpenElement({_sequence++}, \"{tag}\");\n");
            }

            if (helper is not null)
            {
                _out.Append(CultureInfo.InvariantCulture, $"            __tagHelperScopeManager.Begin(\"{tag}\", 0);\n            var __{_sequence} = CreateTagHelper<{Whole(helper)}>();\n");
            }

            while (_text[end] is not ('>' or '/'))
            {
                if (char.IsWhiteSpace(_text[end]))
                {
                    end++;
                    continue;
                }

                var name = end;

                while (_text[end] is not ('=' or '>' or '/') && !char.IsWhiteSpace(_text[end]))
                {
                    end++;
                }

                var named = _text[name..end];
                var (value, stop) = (end, end);

                if (_text[end] == '=')
                {
                    value = end + 2;
                    stop = _text.IndexOf('"', value);
                    end = stop + 1;
                }

                Attribute(component, helper, name, named, value, stop);
            }

            var alone = _text[end] == '/';
            end = _text.IndexOf('>', end) + 1;

            if (helper is not null)
            {
                _out.Append("            __tagHelperScopeManager.End();\n");
                _sequence++;
            }

            if (alone)
            {
                Close(component is not null, content: false);
            }
            else
            {
                if (component is not null)
                {
                    _out.Append(CultureInfo.InvariantCulture, $"            {Builder}.AddAttribute({_sequence++}, \"ChildContent\", (global::Microsoft.AspNetCore.Components.RenderFragment)((__builder{_depth + 1}) => {{\n");
                    _depth++;
                }

                open.Push((tag, component is not null));
            }

            return end;
        }

        private void Close(bool component) => Close(component, content: component);

        private void Close(bool component, bool content)
        {
            if (content)
            {
                _depth--;
                _out.Append("            }));\n");
            }

            if (!_view)
            {
                _out.Append(CultureInfo.InvariantCulture, $"            {Builder}.{(component ? "CloseComponent" : "CloseElement")}();\n");
            }
        }

        private void Attribute(INamedTypeSymbol? component, INamedTypeSymbol? helper, int at, string name, int value, int stop)
        {
            var text = _text[value..stop];
            var parameter = component is null ? null : Members(component).OfType<IPropertySymbol>().FirstOrDefault(member => member.Name == name);

            if (helper is not null && Members(helper).OfType<IPropertySymbol>().FirstOrDefault(member => string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase)) is { } set)
            {
                _out.Append(CultureInfo.InvariantCulture, $"            __{_sequence}.{set.Name} = \"{text}\";\n");
                return;
            }

            if (parameter is null && name[0] != '@')
            {
                // What no parameter of a component is named for is given it by its name all the same.
                if (component is not null && !text.Contains('@', StringComparison.Ordinal))
                {
                    _out.Append(CultureInfo.InvariantCulture, $"            {Builder}.AddAttribute({_sequence++}, \"{name}\", \"{text}\");\n");
                }

                for (var next = _text.IndexOf('@', value); next >= 0 && next < stop; next = _text.IndexOf('@', next + 1))
                {
                    var (start, end) = Expression(next);
                    Content(start, end);
                }

                return;
            }

            var (from, to) = text.StartsWith('@') ? Expression(value) : (value, stop);
            var literal = parameter?.Type.SpecialType == SpecialType.System_String && !text.StartsWith('@');

            if (parameter is not null && older)
            {
                _out.Append(CultureInfo.InvariantCulture, $"            {Builder}.AddComponentParameter({_sequence++}, \"{name}\", ");
            }
            else if (parameter is not null)
            {
                _out.Append(CultureInfo.InvariantCulture, $"            {Builder}.AddComponentParameter({_sequence++}, nameof({Whole(component!)}.\n");
                Own(at, at + name.Length, string.Empty);
                _out.Append("            ), ");
            }
            else
            {
                _out.Append(CultureInfo.InvariantCulture, $"            {Builder}.AddAttribute({_sequence++}, \"{name[1..]}\", ");
            }

            var handler = parameter is null ? name.StartsWith("@on", StringComparison.Ordinal) : parameter.Type.Name == "EventCallback";

            if (literal)
            {
                _out.Append(CultureInfo.InvariantCulture, $"\"{text}\");\n");
                return;
            }

            _out.Append(handler ? $"global::Microsoft.AspNetCore.Components.EventCallback.Factory.Create{(parameter?.Type is INamedTypeSymbol { TypeArguments: [var of] } ? $"<{of.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}>" : string.Empty)}(this, \n" : "(\n");
            Own(from, to, string.Empty);
            _out.Append("            ));\n");
        }

        private static IEnumerable<ISymbol> Members(INamedTypeSymbol type)
        {
            for (INamedTypeSymbol? at = type; at is not null; at = at.BaseType)
            {
                foreach (var member in at.GetMembers())
                {
                    yield return member;
                }
            }
        }

        private static string Whole(INamedTypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        /// <summary>The type of the name <paramref name="name"/>, built on <paramref name="on"/>, the file's namespaces hold; null where none does.</summary>
        private INamedTypeSymbol? Find(string name, string on)
            => known is null ? null
                : (_view ? known.GetSymbolsWithName(name, SymbolFilter.Type).OfType<INamedTypeSymbol>() : _spaces.Select(space => known.GetTypeByMetadataName($"{space}.{name}")).OfType<INamedTypeSymbol>())
                    .FirstOrDefault(type => Bases(type).Any(at => at.Name == on));

        private static IEnumerable<INamedTypeSymbol> Bases(INamedTypeSymbol type)
        {
            for (var at = type.BaseType; at is not null; at = at.BaseType)
            {
                yield return at;
            }
        }

        /// <summary>The place of what closes the bracket at <paramref name="open"/>, by the C# lexer: a string's is none.</summary>
        private int Closing(int open)
        {
            var depth = 0;

            foreach (var token in SyntaxFactory.ParseTokens(_text, open))
            {
                depth += token.Kind() switch
                {
                    SyntaxKind.OpenBraceToken or SyntaxKind.OpenParenToken or SyntaxKind.OpenBracketToken => 1,
                    SyntaxKind.CloseBraceToken or SyntaxKind.CloseParenToken or SyntaxKind.CloseBracketToken => -1,
                    _ => 0,
                };

                if (depth == 0)
                {
                    return open + token.SpanStart;
                }
            }

            throw new InvalidOperationException($"'{file.Path}' closes nothing at {open}");
        }

        /// <summary>Writes what a directive names from <paramref name="start"/> to <paramref name="end"/>: under a line of its own place, but as the older generator does with none.</summary>
        private void Directed(int start, int end)
        {
            if (older)
            {
                _out.Append(CultureInfo.InvariantCulture, $"        {_text[start..end]}\n");
                return;
            }

            Own(start, end, string.Empty);
        }

        private void Own(int start, int end, string before) => Mapped(file.Full, _text, start, end, before);

        /// <summary>Writes <paramref name="text"/>'s characters from <paramref name="start"/> to <paramref name="end"/>, after <paramref name="before"/>, under a line of their own place.</summary>
        private void Mapped(string full, string text, int start, int end, string before)
        {
            var (from, to) = (Place(text, start), Place(text, end));
            _out.Append(CultureInfo.InvariantCulture, $"#nullable restore\n#line ({from.Line},{from.Column})-({to.Line},{to.Column}) {(before.Length == 0 ? string.Empty : $"{before.Length} ")}\"{full}\"\n{before}{text[start..end]}\n\n#line default\n#line hidden\n#nullable disable\n");
        }

        private static (int Line, int Column) Place(string text, int at)
        {
            var line = text.AsSpan(0, at).Count('\n') + 1;
            return (line, at - (line == 1 ? 0 : text.LastIndexOf('\n', at - 1) + 1) + 1);
        }

        /// <summary>The namespace <paramref name="space"/>, which the imports file at <paramref name="from"/> names, as a file of <paramref name="folder"/> is in it: each folder between the two a name after it.</summary>
        private static string Below(string space, string from, string folder)
            => string.Join('.', folder[(from.Contains('/', StringComparison.Ordinal) ? from.LastIndexOf('/') : 0)..].Split('/', StringSplitOptions.RemoveEmptyEntries).Prepend(space));

        private static bool Under(string folder, string path) => !path.Contains('/', StringComparison.Ordinal) || $"{folder}/".StartsWith(path[..(path.LastIndexOf('/') + 1)], StringComparison.Ordinal);

        private static IEnumerable<(string Word, string Said, int At, int SaidAt)> DirectivesOf(string text)
            => Directive.Matches(text).Where(match => Directives.Contains(match.Groups["word"].Value)).Select(match => (match.Groups["word"].Value, match.Groups["rest"].Value, match.Index, match.Groups["rest"].Index));
    }
}
