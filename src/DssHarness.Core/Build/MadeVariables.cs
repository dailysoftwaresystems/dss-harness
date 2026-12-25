using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.Platform;
using DssHarness.Core.Text;

namespace DssHarness.Core.Build;

/// <summary>
/// The reads of the environment the files of a tree make whose variable no one text of them tells, file by file
/// (<see cref="IBuildAdapter.VariablesNamedIn"/>), and the values those files give each name (<see cref="MadeValues"/>): what
/// a read's variable can be where its name is made of names alone (<c>GetEnvironmentVariable('$(Prefix)_HOME')</c>,
/// <c>ExpandEnvironmentVariables('$(Root)\%X%')</c>, CMake's <c>$ENV{${X}}</c>), which a build system's own rules settle
/// (<see cref="Settle"/>, <see cref="Track"/>).
/// </summary>
/// <remarks>
/// MSBuild's are told where each property is one the tree's files, or what a build gives a project beside them
/// (<see cref="MSBuildGlobals"/>), define, every value they write for it text and such properties, and nothing else gives it
/// one that can be seen - an assignment of it in a list of properties, the build's arguments, one by a name
/// made of what is read among them, which can be any property's, MSBuild itself, and, of what is read in a target, a task's
/// output: that is given as a target runs, once every file is read (dotnet/msbuild main's <c>Evaluator.Evaluate</c>, whose
/// passes read the properties, imports and items before any target), so no read outside one, and no import, sees it. A
/// property is told by every value it is written with, whatever condition it is written under, each the environment gives
/// its name in any letter case, and none, as a definition's condition or its place can leave it. Where one read is not
/// told, or reads the whole environment, or an import names a file that cannot be told (<see cref="MadeImports"/>), the
/// files read every variable, and the first such is said.
/// </remarks>
public sealed class MadeVariables
{
    /// <summary>
    /// The functions of a task's code that read the environment, each by its whole name as .NET names it: those of
    /// <c>System.Environment</c>, and Visual Basic's own (<see cref="OfVisualBasic"/>).
    /// </summary>
    private static readonly Regex Calls = LinearRegex.Compile($@"\b(ExpandEnvironmentVariables|GetEnvironmentVariables?|GetFolderPath|{OfVisualBasic})\b", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture);

    /// <summary>
    /// Visual Basic's function that answers the variable of a name, the blanks around it left out, or the one at a place among
    /// all of them (dotnet/runtime main's <c>Microsoft.VisualBasic.Interaction.Environ</c>): a word of other texts, so read in a
    /// task's code alone.
    /// </summary>
    private const string OfVisualBasic = "Environ";

    /// <summary>The properties given a value no definition writes, by an assignment in a list of properties.</summary>
    private readonly HashSet<string> _otherwise = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The properties a task's output is given to, which what is read in a target alone can see.</summary>
    private readonly HashSet<string> _outputs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Each read whose variable's name is made of names: its argument - none where nothing tells what it is made of -, whether
    /// it expands each <c>%X%</c> of it, whether it stands in a target, and how it is said, made where it is; not where
    /// another that is said holds it.
    /// </summary>
    private readonly List<(MadeText? Argument, bool Expands, bool InTarget, Func<string>? Said)> _reads = [];

    /// <summary>The file read now, as it is said.</summary>
    private string _file = string.Empty;

    /// <summary>The file read now, whole; none where its place is not told.</summary>
    private string? _path;

    /// <summary>Each file of the tree read, whole, whose place is told.</summary>
    private readonly List<string> _files = [];

    /// <summary>Each file read, as a sentence names it: from the tree's root.</summary>
    private readonly List<string> _named = [];

    /// <summary>The SDKs the files name (<see cref="Kits"/>).</summary>
    private readonly List<string> _kits = [];

    /// <summary>Each file taken whose whole text is a task's code (<see cref="Sources"/>).</summary>
    private readonly HashSet<string> _code = new(StringComparer.Ordinal);

    /// <summary>The first read of every variable, or of one whose name no property tells, as it is said; none where there is none.</summary>
    private string? _every;

    /// <summary>Whether a list of properties gives one whose name is made of what is read a value: any property can be it.</summary>
    private bool _anyOtherwise;

    /// <summary>Whether a task's output is given to one whose name is: any property can be it, where what reads it stands in a target.</summary>
    private bool _anyOutput;

    /// <summary>The reads of a tree whose files name properties as MSBuild does: in any letter case.</summary>
    public MadeVariables()
        : this(StringComparer.OrdinalIgnoreCase)
    {
    }

    /// <summary>The reads of a tree whose files' names <paramref name="names"/> compares.</summary>
    /// <param name="names">How the build system whose files they are compares names.</param>
    public MadeVariables(StringComparer names) => Given = new(names);

    /// <summary>Each value the files give each of their names.</summary>
    internal MadeValues Given { get; }

    /// <summary>The files of the tree its files import by a name of no kind read by itself, and those they import beyond it.</summary>
    internal MadeImports Imports { get; } = new();

    /// <summary>The files of the tree its files say a task's code is in.</summary>
    internal MadeImports Sources { get; } = new(code: true);

    /// <summary>Each SDK a file says its projects are built by, or imports a file of, by its name, in order.</summary>
    internal IReadOnlyList<string> Kits => _kits;

    /// <summary>Each file of the tree read, whole, whose place was told, in order.</summary>
    internal IReadOnlyList<string> Files => _files;

    /// <summary>Each file read, as a sentence names it (<see cref="In"/>).</summary>
    internal IReadOnlyList<string> Named => _named;

    /// <summary>Whether a read, an import, or the file of a task's code is by a name made of others, and none is of every variable already, so that what those names are is asked.</summary>
    internal bool Asks => _every is null && Imports.Every is null && Sources.Every is null && (_reads.Count > 0 || Imports.Asks || Sources.Asks);

    /// <summary>Whether what is read from here on of the file stands in a target, which runs once every file is read.</summary>
    internal bool InTarget { get; set; }

    /// <summary>The file read now, as a sentence names it; nothing before the first.</summary>
    internal string File => _file;

    /// <summary>Whether the file read now is, whole, a task's code, not a project's file (<see cref="Sources"/>).</summary>
    internal bool IsCode => _code.Contains(_file);

    /// <summary>The files of the tree its files can name, to be read too (<see cref="Take"/>).</summary>
    /// <param name="files">The tree's files, each from its root.</param>
    /// <param name="isRead">Whether a file of that name is of a kind read by itself.</param>
    internal void Among(IReadOnlyCollection<string> files, Func<string, bool> isRead)
    {
        Imports.Among(files, isRead);
        Sources.Among(files, isRead);
    }

    /// <summary>Takes a file those read so far name that is of no kind read by itself, once each: one imported, or one a task's code is in.</summary>
    /// <param name="path">The file, from the tree's root.</param>
    internal bool Take([NotNullWhen(true)] out string? path)
    {
        if (Imports.Take(out path))
        {
            return true;
        }

        if (!Sources.Take(out path))
        {
            return false;
        }

        _code.Add(path);
        return true;
    }

    /// <summary>What is read from here on is read of <paramref name="file"/>.</summary>
    /// <param name="file">The file, as a sentence names it.</param>
    /// <param name="path">The file, whole: what it says of its own place is read by it; none where it has none to tell.</param>
    public void In(string file, string? path = null)
    {
        (_file, _path, InTarget) = (file, path, false);
        _named.Add(file);

        if (path is not null)
        {
            _files.Add(path);
        }
    }

    /// <summary>Adds a read of every variable, or of one whose name nothing tells; only the first is kept, as it alone is said.</summary>
    /// <param name="read">The read, as written: asked of the first alone, so reads nested in each other are never copied each.</param>
    internal void Every(Func<string> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        _every ??= Saying(read)();
    }

    /// <summary>Adds a read of the variable <paramref name="argument"/> is the name of, which no text alone tells.</summary>
    /// <param name="argument">The name, as what it is made of; none where nothing tells that.</param>
    /// <param name="read">The read, as written; none where another that is said holds it.</param>
    internal void Add(MadeText? argument, Func<string>? read) => _reads.Add((argument, false, InTarget, read is null ? null : Saying(read)));

    /// <summary>Adds what a property function reads of the environment that its text alone does not tell.</summary>
    /// <param name="read">The read.</param>
    internal void Add(CSharpMadeRead read)
    {
        if (read.Every)
        {
            Every(() => read.Written);
            return;
        }

        // No argument, an empty one or no value names no variable: the function reads none, or stops the evaluation.
        if (read.Argument is not { } argument)
        {
            return;
        }

        if (Of(read.Text, argument.Start, argument.End) is { } made)
        {
            _reads.Add((made, read.Expands, InTarget, Saying(() => read.Written)));
            return;
        }

        Every(() => read.Written);
    }

    /// <summary>
    /// A text of the file read now as what it is made of (<see cref="MadeText.Of"/>), each property that is the file's own
    /// place (<see cref="CSharpPropertyPass.FileOwn"/>) the value it has there, and nowhere else.
    /// </summary>
    private MadeText? Of(string text, int start, int end, bool escaped = true)
    {
        var made = MadeText.Of(text, start, end, escaped);

        if (made is null || _path is not { } path)
        {
            return made;
        }

        var written = new MadeTextWriter();

        foreach (var term in made.Terms)
        {
            written.Write(term.Property is { } name && CSharpPropertyPass.OwnOf(name, path) is { } own ? MadeText.Writes(own) : new([term]));
        }

        return written.Take();
    }

    /// <summary>
    /// Adds what the calls of a task's code in <paramref name="text"/>, or of any other text that can hold some, read - each
    /// stands in no property MSBuild's expander makes of the text (<see cref="MSBuildArguments.Properties"/>), but where the
    /// code is handed on as written (<see cref="MadeCode.AsWritten"/>), where each call is the code's own - and answers the
    /// variables they name: the one reader of them. A name is told where the call's first argument (<see cref="MSBuildArguments.Placed"/>) is a string the code
    /// writes whole (<see cref="Literal"/>): the text it writes, and each it can come to by the properties in it, whose values
    /// MSBuild puts there before the code is compiled (<see cref="MadeText"/>). MSBuild leaves a task's code escaped (its
    /// <c>EvaluateTaskBody</c>'s <c>ExpandIntoStringLeaveEscaped</c>, dotnet/msbuild main's
    /// src/Build/Instance/TaskRegistry.cs) and a task's parameter not, so a text with a <c>%XX</c> is read as both; the code a
    /// file holds (<see cref="MadeCode.File"/>) is handed on by none of them, and a string in it is what it writes. Every other
    /// call is one of every variable - the whole environment, a name the code makes of its own values, a string whose escapes
    /// write one, a call no parenthesis here closes, and, of a task's code and a command, the function handed on by its name,
    /// never called here, which is a word of any other text; but one given nothing, or the bare word <c>null</c>, names none,
    /// and one that reads its own variables whatever it is given names those (<see cref="CSharpFunctions.Whatever"/>). A step
    /// a character.
    /// </summary>
    /// <param name="text">The text, as MSBuild's expander is handed it; a file's, as it is written.</param>
    /// <param name="code">What code it is.</param>
    internal IReadOnlyList<string> Coded(string text, MadeCode code)
    {
        ArgumentNullException.ThrowIfNull(text);

        var named = new List<string>();
        MSBuildArguments.Properties? properties = null;

        foreach (Match call in Calls.Matches(text))
        {
            properties ??= new MSBuildArguments.Properties(text, toTheEnd: false);
            properties.To(call.Index);

            if (properties.Depth > 0 && code is not (MadeCode.AsWritten or MadeCode.File))
            {
                continue;
            }

            var after = call.Index + call.Length;
            var visualBasic = call.ValueSpan.Equals(OfVisualBasic, StringComparison.OrdinalIgnoreCase);

            // A word of what is said, where nothing runs what the text holds and it calls nothing, or where it is another's.
            if ((code == MadeCode.None && !properties.IsCalled(after)) || (visualBasic && code is MadeCode.None or MadeCode.Command))
            {
                continue;
            }

            if (CSharpFunctions.Whatever(call.Value) is { } own)
            {
                named.AddRange(own);
                continue;
            }

            var walked = properties;
            var expands = call.Value.StartsWith("Expand", StringComparison.OrdinalIgnoreCase);

            string Written() => walked.Call(call.Index, after);

            if ((!expands && call.Value[^1] is 's' or 'S') || walked.Placed(after) is not { } argument)
            {
                Every(Written);
                continue;
            }

            if (argument.Start == argument.End || MSBuildArguments.IsNull(text.AsSpan(argument.Start, argument.End - argument.Start)))
            {
                continue;
            }

            var literal = Literal(text, argument.Start, argument.End, expands);

            if (visualBasic)
            {
                literal = literal?.Trim(' ');
            }

            if (literal is null || (code == MadeCode.File ? MadeText.Writes(literal) : Of(literal, 0, literal.Length, escaped: false)) is not { } written)
            {
                Every(Written);
                continue;
            }

            Read(written);

            if (code != MadeCode.File && Of(literal, 0, literal.Length) is { } unescaped && !MadeText.Spelling.Equals(unescaped, written))
            {
                Read(unescaped);
            }

            void Read(MadeText name)
            {
                if (name.Text is not { } told)
                {
                    _reads.Add((name, expands, InTarget, Saying(Written)));
                }
                else if (expands)
                {
                    named.AddRange(MSBuildResponseFiles.Named(told));
                }
                else if (told.Length > 0)
                {
                    named.Add(told);
                }
            }
        }

        return named;
    }

    /// <summary>
    /// The text of the string the expression of a task's code from <paramref name="from"/> to <paramref name="end"/> is, whole:
    /// one its double quotes or its apostrophes write - C#'s, whose backslash escapes the character after it - or C#'s verbatim
    /// string (<c>@"X"</c>), where two double quotes are one. None where it is any other expression, and where an escape in it
    /// can write what is read: any, of a variable's name; one by a character's number (<c>\x</c>, <c>\u</c>), of a text that is
    /// expanded (<paramref name="expands"/>), whose other escapes write no letter a name between two <c>%</c> holds. A step a
    /// character, to the string's close.
    /// </summary>
    private static string? Literal(string text, int from, int end, bool expands)
    {
        var verbatim = text[from] == '@';
        var open = verbatim ? from + 1 : from;

        if (open == end || (text[open] != '"' && (verbatim || text[open] != '\'')))
        {
            return null;
        }

        var written = new StringBuilder();

        for (var at = open + 1; at < end; at++)
        {
            Work.Step();

            if (text[at] == text[open])
            {
                if (!verbatim || at + 1 == end || text[at + 1] != text[open])
                {
                    return at == end - 1 ? written.ToString() : null;
                }

                at++;
            }
            else if (text[at] == '\\' && !verbatim)
            {
                if (!expands || at + 1 == end || text[at + 1] is 'x' or 'u' or 'U')
                {
                    return null;
                }

                written.Append(text[at++]);
            }

            written.Append(text[at]);
        }

        return null;
    }

    /// <summary>
    /// Adds each value <paramref name="text"/>, a project's file, writes for a property - each element a
    /// <c>PropertyGroup</c> holds, in a target or not, as MSBuild's XML reader (<see cref="MSBuildXml"/>) gives its text; one
    /// that holds an element is none that can be told -, each property a task's output is given to, each file it imports
    /// (<see cref="MadeImports"/>) and each SDK it names (<see cref="Kits"/>); and, of a solution, each configuration and
    /// platform it builds a project as (<see cref="MSBuildGlobals"/>). Any other file that is no XML defines none.
    /// </summary>
    /// <param name="text">The file's text, as written.</param>
    internal void Values(string text) => Values(text, toolset: false, (project, names, said) => Imports.Add(project, _path, said, names));

    /// <summary>
    /// Adds what <paramref name="file"/>, one beyond the tree, as the toolset's own are (<see cref="MSBuildBeyond"/>), gives
    /// each property (<see cref="Values(string)"/>): each value it writes, where a property MSBuild does not set itself that
    /// no file defines is given none but by the environment; and each property its targets hand a project they build, as a
    /// list of properties does (<see cref="Assigned"/>), but those whose values are told
    /// (<see cref="MSBuildGlobals.Handed"/>). What it reads itself is no read of the tree's.
    /// </summary>
    /// <param name="file">The file, whole.</param>
    /// <param name="text">Its text, as written.</param>
    /// <param name="imported">Told each file it imports: what it names, as written and as what that is made of, and how it is said; none where every file it can import is read whatever it says.</param>
    internal void Toolset(string file, string text, Action<string, MadeText?, Func<string>>? imported = null)
    {
        (_file, _path) = (file, file);
        Imports.Read(file);
        Values(text, toolset: true, imported);
    }

    /// <summary>Adds what a file gives each property.</summary>
    /// <param name="text">The file's text, as written.</param>
    /// <param name="toolset">Whether it is one beyond the tree (<see cref="Toolset"/>).</param>
    /// <param name="imported">Told each file it imports; none where none is asked of.</param>
    private void Values(string text, bool toolset, Action<string, MadeText?, Func<string>>? imported)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (!text.AsSpan().TrimStart().StartsWith("<"))
        {
            MSBuildGlobals.Solution(text, Given);
            return;
        }

        using var reader = MSBuildXml.Reader(new StringReader(text));
        var open = new Stack<Element>();
        var solution = false;

        try
        {
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        var within = open.Count > 0 ? open.Peek() : null;
                        var element = new Element(reader.LocalName, within?.Name == "PropertyGroup", hands: toolset && reader.LocalName is "Properties" or "AdditionalProperties");

                        if (within is not null)
                        {
                            within.Holds = true;
                        }
                        else
                        {
                            solution = element.Name == "Solution";
                        }

                        if (imported is not null && (element.Name == "Sdk" ? reader.GetAttribute("Name") : element.Name is "Project" or "Import" ? reader.GetAttribute("Sdk") : null) is { } kits)
                        {
                            // Several, parted as a list is, each with the version asked for after its name.
                            _kits.AddRange(Work.Each(kits.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).Select(kit => kit.Split('/')[0]));
                        }
                        else if (imported is not null && element.Name == "Import" && reader.GetAttribute("Project") is { } project)
                        {
                            imported(project, Of(project, 0, project.Length), Saying(() => $"<Import Project=\"{project}\" />"));
                        }
                        else if (!toolset && element.Name == "Code" && within?.Name == "Task" && reader.GetAttribute("Source") is { } source)
                        {
                            Sources.Add(source, _path, Saying(() => $"<Code Source=\"{source}\" />"), Of(source, 0, source.Length));
                        }

                        if (solution && element.Name is "BuildType" or "Platform")
                        {
                            foreach (var mapped in new[] { reader.GetAttribute("Name"), reader.GetAttribute("Project") }.OfType<string>())
                            {
                                MSBuildGlobals.Mapped(Given, element.Name == "Platform" ? MSBuildGlobals.Platform : MSBuildGlobals.Configuration, mapped);
                            }
                        }

                        foreach (var handed in toolset ? new[] { reader.GetAttribute("Properties"), reader.GetAttribute("AdditionalProperties") }.OfType<string>() : [])
                        {
                            Assigned(handed, toolset);
                        }

                        if (element.Name == "Output" && reader.GetAttribute("PropertyName") is { Length: > 0 } given)
                        {
                            _anyOutput |= !CSharpFunctions.IsName(given);
                            _outputs.Add(given);
                        }

                        if (reader.IsEmptyElement)
                        {
                            Closed(element);
                        }
                        else
                        {
                            open.Push(element);
                        }

                        break;

                    case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace when open.Count > 0 && (open.Peek().Property || open.Peek().Hands):
                        open.Peek().Value.Append(reader.Value);
                        break;

                    case XmlNodeType.EndElement:
                        Closed(open.Pop());
                        break;
                }
            }
        }
        catch (XmlException)
        {
            // MSBuild loads no such file either: what it wrote before stands, and gives a build nothing.
        }

        void Closed(Element element)
        {
            var value = element.Value.ToString();

            if (element.Hands)
            {
                Assigned(value, toolset);
            }

            if (!element.Property)
            {
                return;
            }

            var made = element.Holds ? null : Of(value, 0, value.Length);

            Given.Give(element.Name, new(made));

            foreach (var files in new[] { Imports, Sources })
            {
                files.Give(element.Name, element.Holds ? null : value, _path);
            }

            // A property one of the toolset's values is made of, that no file defines, is the environment's or none.
            foreach (var read in toolset && made is not null ? made.Properties.Where(read => !MSBuildGlobals.IsReserved(read!)) : [])
            {
                Given.Define(read!);
            }
        }
    }

    /// <summary>Adds each property <paramref name="text"/> assigns, as a list of properties a task or the command line is given does.</summary>
    /// <param name="text">The text.</param>
    /// <param name="toolset">Whether one of the toolset's own files writes it: some of what those hand on is told (<see cref="MSBuildGlobals.Handed"/>).</param>
    internal void Assigned(string text, bool toolset = false)
    {
        foreach (var name in AssignedIn(text))
        {
            if (name is null)
            {
                _anyOtherwise = true;
            }
            else if (!toolset || !MSBuildGlobals.Handed(name))
            {
                _otherwise.Add(name);
            }
        }
    }

    /// <summary>
    /// The names <paramref name="text"/> writes before an <c>=</c>, blanks between them passed over: each property a list of
    /// them assigns (<c>Properties="A=1;B=2"</c>, <c>-p:A=1</c>) is among them, and what else stands there assigns none; and
    /// <see langword="null"/> for one whose name is made of a property, an item list or an item's metadata
    /// (<c>Properties="$(Which)=2"</c>, <c>%(Pair.Identity)=%(Pair.Value)</c>, <c>$(A)B=2</c>), which no text tells: any
    /// property can be it. A step a character looked back over, each between one <c>=</c> and the one before it, and one
    /// walk of the text's parentheses where a name follows one.
    /// </summary>
    /// <param name="text">The text.</param>
    internal static IEnumerable<string?> AssignedIn(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var past = 0;
        HashSet<int>? read = null;

        for (var at = text.IndexOf('=', StringComparison.Ordinal); at >= 0; at = text.IndexOf('=', past))
        {
            var end = at;

            while (end > past && char.IsWhiteSpace(text[end - 1]))
            {
                Work.Step();
                end--;
            }

            var start = end;

            while (start > past && (char.IsAsciiLetterOrDigit(text[start - 1]) || text[start - 1] is '_' or '-'))
            {
                Work.Step();
                start--;
            }

            if (start > past && text[start - 1] == ')' && (read ??= Closes(text)).Contains(start - 1))
            {
                yield return null;
                past = at + 1;
                continue;
            }

            // A switch's own dash before a name is none of it.
            while (start < end && text[start] is not '_' && !char.IsAsciiLetter(text[start]))
            {
                Work.Step();
                start++;
            }

            if (start < end)
            {
                yield return text[start..end];
            }

            past = at + 1;
        }

        // Where each property, item list and item's metadata the text reads closes.
        static HashSet<int> Closes(string text)
        {
            var whole = MSBuildArguments.Walks.Whole(text);
            var closes = new HashSet<int>();

            for (var at = whole.Read(0); at < text.Length; at = whole.Read(at + 1))
            {
                closes.Add(whole.Close(at + 2));
            }

            return closes;
        }
    }

    /// <summary>
    /// What MSBuild's reads come to: the first that is of every variable, or whose name cannot be told; else the variables they
    /// can name.
    /// </summary>
    /// <param name="environment">Each value the environment the build starts in gives a property by its name (<see cref="EnvironmentVariables.AsProperties"/>).</param>
    /// <param name="otherwise">The properties the build's arguments, and the response files it reads, assign (<see cref="AssignedIn"/>).</param>
    /// <param name="unread">Why what gives a property a value could not all be read (<see cref="MSBuildGlobals.Give"/>), which every read not told is said with: any property can be given one then. None where it could.</param>
    internal SettledVariables Settle(Func<string, IEnumerable<string>> environment, IReadOnlyCollection<string?> otherwise, string? unread = null)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(otherwise);

        // What gives a property a value no definition of the tree's files writes: one named so, any at all, or MSBuild itself.
        var any = _anyOtherwise || unread is not null || otherwise.Contains(null);
        var given = new HashSet<string>(_otherwise.Concat(otherwise.OfType<string>()), StringComparer.OrdinalIgnoreCase);

        var asks = Asks;

        foreach (var (name, list) in asks ? MSBuildGlobals.Items : [])
        {
            Given.GiveItems(name, list, environment, Otherwise);
        }

        var settled = Settled(environment, Otherwise, _anyOutput || _outputs.Count > 0 ? name => _anyOutput || _outputs.Contains(name) || Otherwise(name) : null);

        // A file an import, or a task, can name that nothing tells was read for nothing it reads or gives a property.
        return (_every ?? (Imports.Every ?? Sources.Every)?.Invoke() ?? settled.Untold.FirstOrDefault() ?? (asks ? (Imports.Untold(environment, Otherwise) ?? Sources.Untold(environment, Otherwise))?.Invoke() : null)) is { } every
            ? new SettledVariables(unread is null ? every : $"{every}, as {unread}")
            : settled;

        bool Otherwise(string name) => any || given.Contains(name) || MSBuildGlobals.IsUntold(name);
    }

    /// <summary>
    /// What CMake's reads come to (<see cref="CMakeFile"/>): the variables they can name, and each read whose name cannot be
    /// told, or not of every value it can have (<see cref="SettledVariables.Untold"/>): one made of a variable CMake itself
    /// can give a value is so (<see cref="CMakeGlobals"/>), and so is one of any variable where <c>project()</c> or
    /// <c>enable_language()</c> runs a file that is none read (<see cref="MadeValues.GiveOfUnread"/>). The environment gives no
    /// variable of CMake's a value but the toolchain's file: the build's where no <c>-D</c> gives one, and a preset's there where
    /// that preset gives it no other way (<see cref="CMakeFile.OfEnvironment"/>).
    /// </summary>
    /// <param name="directory">The configured project's directory, from the tree's root as its files are named (<see cref="CMakeFile.OfRun"/>).</param>
    /// <param name="paths">How the tree's paths compare.</param>
    internal SettledVariables Track(string directory, StringComparison paths)
    {
        CMakeFile.OfRun(this, directory, paths);

        return Settled(_ => [], CMakeGlobals.Gives);
    }

    /// <summary>The reads, with what each name they are made of can come to.</summary>
    /// <param name="environment">Each value the environment gives a name.</param>
    /// <param name="otherwise">Whether what no file writes gives a name a value too.</param>
    /// <param name="inTarget">The same where what reads it stands in a target; none where that is no other.</param>
    private SettledVariables Settled(Func<string, IEnumerable<string>> environment, Func<string, bool> otherwise, Func<string, bool>? inTarget = null)
    {
        var values = Given.Settle(_reads.Select(read => read.Argument).OfType<MadeText>(), otherwise);
        var run = inTarget is null ? values : Given.Settle(_reads.Where(read => read.InTarget).Select(read => read.Argument).OfType<MadeText>(), inTarget);

        return new(
            [.. _reads.Where(read => read.Argument is not null).Select(read => (read.Argument!, read.Expands))],
            values,
            environment,
            _reads.Where(read => read.Argument is not { } argument || !(read.InTarget ? run : values).Told(argument)).Select(read => read.Said?.Invoke()).OfType<string>().Distinct(StringComparer.Ordinal));
    }

    /// <summary>How a read of the file read now is said, made where it is: as written, and where.</summary>
    /// <param name="read">The read, as written.</param>
    private Func<string> Saying(Func<string> read)
    {
        var file = _file;
        return () => file.Length == 0 ? $"'{read()}'" : $"'{read()}' in '{file}'";
    }

    /// <summary>One element of a project's file, open.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="property">Whether it defines a property.</param>
    /// <param name="hands">Whether its text is a list of properties a project is handed.</param>
    private sealed class Element(string name, bool property, bool hands)
    {
        /// <summary>Its name.</summary>
        public string Name { get; } = name;

        /// <summary>Whether it defines a property.</summary>
        public bool Property { get; } = property;

        /// <summary>Whether its text is a list of properties a project is handed.</summary>
        public bool Hands { get; } = hands;

        /// <summary>Whether it holds an element: a property's value is then that XML, which nothing here tells.</summary>
        public bool Holds { get; set; }

        /// <summary>Its text so far, of a property or a list of them alone.</summary>
        public StringBuilder Value { get; } = new();
    }
}

/// <summary>What code a text that calls the functions of .NET's environment is (<see cref="MadeVariables.Coded"/>).</summary>
internal enum MadeCode
{
    /// <summary>None it says it is: an element's text or an attribute's value, whose calls are read as code's are, as a property can be a command's.</summary>
    None,

    /// <summary>A command's, which a shell runs: it can hand a function on by its name, as a task's code does.</summary>
    Command,

    /// <summary>A task's, as MSBuild's expander is handed it: the properties in it are made before it is compiled.</summary>
    Task,

    /// <summary>A task's that MSBuild may hand on as it is written, its properties never made.</summary>
    AsWritten,

    /// <summary>A file's, whole, which a task says its code is in: the factory reads it, and MSBuild's expander is handed none of it.</summary>
    File,
}

/// <summary>A text made of nothing but what it writes and properties' whole values, in order.</summary>
/// <param name="Terms">Each text it writes, and each property it reads by its name.</param>
internal sealed record MadeText(IReadOnlyList<(string Literal, string? Property)> Terms)
{
    /// <summary>A text that writes nothing.</summary>
    public static MadeText Empty { get; } = new([]);

    /// <summary>The whole value of the property <paramref name="name"/>.</summary>
    /// <param name="name">Its name.</param>
    public static MadeText ValueOf(string name) => new([(string.Empty, name)]);

    /// <summary>A text that is what it writes.</summary>
    /// <param name="text">The text.</param>
    public static MadeText Writes(string text) => text.Length == 0 ? Empty : new([(text, null)]);

    /// <summary>Compares texts by their spelling - the same texts written and properties read, in the same order -, none alike only to none.</summary>
    public static IEqualityComparer<MadeText?> Spelling { get; } = new Spelt();

    /// <summary>The property whose whole value alone it is; none where it is anything else.</summary>
    public string? Only => Terms is [{ Property: { } only }] ? only : null;

    /// <summary>The text it is, where it reads no property; none where it reads one.</summary>
    public string? Text => Terms.Count == 0 ? string.Empty : Terms is [{ Property: null, Literal: var only }] ? only : null;

    /// <summary>Each item of the list it is, as MSBuild parts one at each <c>;</c> it writes: the blanks around one, and one of nothing, left out.</summary>
    public IEnumerable<MadeText> Items()
    {
        var text = new MadeTextWriter();

        foreach (var term in Terms)
        {
            if (term.Property is not null)
            {
                text.Write(new MadeText([term]));
                continue;
            }

            foreach (var character in term.Literal)
            {
                Work.Step();

                if (character == ';')
                {
                    if (Item() is { } item)
                    {
                        yield return item;
                    }
                }
                else if (!text.Empty || !char.IsWhiteSpace(character))
                {
                    text.Write(character);
                }
            }
        }

        if (Item() is { } last)
        {
            yield return last;
        }

        // What was written since the one before, without the blanks it ends with; none of nothing.
        MadeText? Item()
        {
            if (text.Take() is not { Terms.Count: > 0 } item)
            {
                return null;
            }

            return item.Terms[^1] is { Property: null, Literal: var ends } ? new([.. item.Terms.Take(item.Terms.Count - 1), .. Writes(ends.TrimEnd()).Terms]) : item;
        }
    }

    /// <summary>The properties it reads, in order.</summary>
    public IEnumerable<string?> Properties => Terms.Select(term => term.Property).Where(property => property is not null);

    /// <summary>
    /// <paramref name="text"/> from <paramref name="start"/> to <paramref name="end"/> as what it is made of; none where it
    /// holds a property function's answer, the registry's, an item list or an item's metadata, which no property's value
    /// tells. Read to the first of those alone, so reads nested in each other are read in work linear in their text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="start">Where it begins.</param>
    /// <param name="end">Where it ends.</param>
    /// <param name="escaped">Whether each <c>%XX</c> it writes is the character it escapes.</param>
    public static MadeText? Of(string text, int start, int end, bool escaped = true)
    {
        ArgumentNullException.ThrowIfNull(text);

        var terms = new List<(string Literal, string? Property)>();
        var past = start;

        for (var at = start; at < end; at++)
        {
            Work.Step();

            if (text[at] is not ('$' or '@' or '%') || at + 1 >= end || text[at + 1] != '(')
            {
                continue;
            }

            if (text[at] != '$' || CSharpFunctions.PropertyReadAt(text, at) is not { Kind: CSharpPropertyRead.Value, Name: { } name } || name.End >= end || text[name.End] != ')')
            {
                return null;
            }

            Written(at);
            terms.Add((string.Empty, text[name.Start..name.End]));
            at = name.End;
            past = at + 1;
        }

        Written(end);
        return new(terms);

        void Written(int to)
        {
            if (to > past)
            {
                terms.Add((escaped ? MSBuildArguments.Unescaped(text[past..to]) : text[past..to], null));
            }
        }
    }

    /// <summary>Texts compared by their spelling (<see cref="Spelling"/>): in work linear in what they write.</summary>
    private sealed class Spelt : IEqualityComparer<MadeText?>
    {
        /// <inheritdoc/>
        public bool Equals(MadeText? x, MadeText? y) => ReferenceEquals(x, y) || (x is not null && y is not null && x.Terms.SequenceEqual(y.Terms));

        /// <inheritdoc/>
        public int GetHashCode(MadeText? obj)
        {
            var hash = new HashCode();

            foreach (var (literal, property) in obj?.Terms ?? [])
            {
                hash.Add(literal, StringComparer.Ordinal);
                hash.Add(property, StringComparer.Ordinal);
            }

            hash.Add(obj is null);
            return hash.ToHashCode();
        }
    }
}

/// <summary>
/// The variables the reads of a tree's files (<see cref="MadeVariables"/>) are of, once every file is read: every one, by the
/// read that is (<see cref="Every"/>), or those their names can come to (<see cref="Names"/>), and the reads that can be of
/// another too (<see cref="Untold"/>).
/// </summary>
internal sealed class SettledVariables
{
    /// <summary>Each read's argument, and whether it expands each <c>%X%</c> of it.</summary>
    private readonly IReadOnlyList<(MadeText Argument, bool Expands)> _reads;

    /// <summary>What each name the reads are made of can come to; none where none is asked of.</summary>
    private readonly MadeValues.Settled? _values;

    /// <summary>Each value the environment gives a property by its name.</summary>
    private readonly Func<string, IEnumerable<string>> _environment;

    /// <summary>The reads of the variables the tree's files name by names.</summary>
    /// <param name="reads">Each read's argument, and whether it expands each <c>%X%</c> of it.</param>
    /// <param name="values">What each name they are made of can come to.</param>
    /// <param name="environment">Each value the environment gives a property by its name.</param>
    /// <param name="untold">Each read whose name cannot be told, or not of every value it can have, as a sentence says it.</param>
    public SettledVariables(
        IReadOnlyList<(MadeText Argument, bool Expands)> reads,
        MadeValues.Settled values,
        Func<string, IEnumerable<string>> environment,
        IEnumerable<string> untold)
        => (_reads, _values, _environment, Untold) = (reads, values, environment, untold);

    /// <summary>Reads of every variable.</summary>
    /// <param name="every">The read that is, as a sentence says it.</param>
    public SettledVariables(string every) => (_reads, _environment, Untold, Every) = ([], _ => [], [], every);

    /// <summary>The first read that is of every variable, as a sentence says it; none where each is of those it names.</summary>
    public string? Every { get; }

    /// <summary>Each read whose name cannot be told, or not of every value it can have, as a sentence says it: once each, made as they are gone through.</summary>
    public IEnumerable<string> Untold { get; }

    /// <summary>
    /// Whether a read can be of <paramref name="variable"/>: any at all where one is of every variable (<see cref="Every"/>);
    /// else whether one of the texts its argument can come to is that name - or, of one that expands its argument, holds it
    /// between two <c>%</c>. The name is looked for in the values, never each
    /// text they can come to made, which can be as many as the products of their values: where in the name each value can
    /// begin and end, found once for each, so the work is linear in the values the files write, and a value made of itself is
    /// each text it can come to so.
    /// </summary>
    /// <param name="variable">The variable's name, compared as the environment compares names.</param>
    public bool Names(string variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return Every is not null || Comes(variable, expands: false) || Comes($"%{variable}%", expands: true);
    }

    /// <summary>Whether a text an argument can come to is <paramref name="sought"/>, or holds it where it is expanded.</summary>
    private bool Comes(string sought, bool expands)
    {
        if (_values is not { } values)
        {
            return false;
        }

        // Of each name, by how much of what is sought stands before it, how much can stand after it; found as it is asked.
        var known = new Dictionary<string, Reached?[]>(values.Names);
        var open = new Stack<(Walk Walk, int Term, int At)>();
        var found = false;

        foreach (var (argument, _) in _reads.Where(read => read.Expands == expands))
        {
            Begin(new(argument, 0, null));
        }

        while (open.TryPop(out var next))
        {
            var (walk, term, at) = next;

            if (!walk.Passed.Add((term, at)))
            {
                continue;
            }

            Work.Step();

            if (term == walk.Text.Terms.Count)
            {
                if (walk.Into is { } into)
                {
                    Reach(into, at);
                }
                else
                {
                    found |= at == sought.Length;
                }

                continue;
            }

            var (literal, property) = walk.Text.Terms[term];

            if (property is not null)
            {
                Ask(property, at, (walk, term + 1, Parts(walk.Text, property)));
            }
            else if (Past(at, literal) is >= 0 and var past)
            {
                open.Push((walk, term + 1, past));
            }
        }

        return found;

        // Whether a name parts a text it stands in, as a list it can hold does: an item of the text ends in it, and one begins.
        bool Parts(MadeText text, string name) => text.Terms.Count > 1 && values.Lists(name);

        // Goes into a text: where it begins, and where each item of it does.
        void Begin(Walk walk)
        {
            open.Push((walk, 0, walk.From));

            for (var term = 1; term < walk.Text.Terms.Count; term++)
            {
                if (walk.Text.Terms[term].Property is { } property && Parts(walk.Text, property))
                {
                    open.Push((walk, term, walk.From));
                }
            }
        }

        // Has what stands past a name, where before of what is sought stands before it, go on as it is found.
        void Ask(string name, int before, (Walk Walk, int Term, bool Parted) waits)
        {
            if (!known.TryGetValue(name, out var places))
            {
                known[name] = places = new Reached?[sought.Length + 1];
            }

            if (places[before] is not { } reached)
            {
                places[before] = reached = new Reached();

                // None, before a definition is read - but of a name whose value is never none where read (MadeValues.Standing:
                // a read of CMake's places it sets on entering a directory, from its CMakeLists.txt's start, and of where a project
                // stands after its project(), each in statement order, no text of the tree's own run before it); each the environment
                // gives; and each the files write.
                if (!values.Holds(name))
                {
                    Reach(reached, before);
                }

                foreach (var past in _environment(name).Select(value => Past(before, value)).Where(past => past >= 0))
                {
                    Reach(reached, past);
                }

                foreach (var text in values.Of(name).Select(value => value.Text).OfType<MadeText>())
                {
                    Begin(new(text, before, reached));
                }
            }

            reached.Waits.Add(waits);

            foreach (var past in reached.Ends)
            {
                Go(waits, past);
            }
        }

        // Has each that waits for what stands past a name go on with how much of what is sought can stand there.
        void Reach(Reached reached, int past)
        {
            if (reached.Ends.Add(past))
            {
                foreach (var waits in reached.Waits)
                {
                    Go(waits, past);
                }
            }
        }

        void Go((Walk Walk, int Term, bool Parted) waits, int past)
        {
            open.Push((waits.Walk, waits.Term, past));

            if (waits.Parted)
            {
                open.Push((waits.Walk, waits.Walk.Text.Terms.Count, past));
            }
        }

        // How much of it stands after a text written, where at of it stands before; -1 where it can no more. Looked for in a
        // text that is expanded, what does not go on begins again, at its % alone, as its name holds none.
        int Past(int at, string literal)
        {
            foreach (var character in literal)
            {
                Work.Step();

                if (expands && at == sought.Length)
                {
                    break;
                }

                if (at < sought.Length && MemoryExtensions.Equals([sought[at]], [character], EnvironmentVariables.ConfiguredComparison))
                {
                    at++;
                }
                else if (!expands)
                {
                    return -1;
                }
                else
                {
                    at = character == '%' ? 1 : 0;
                }
            }

            return at;
        }
    }

    /// <summary>A text gone through, where some of what is sought stands before it.</summary>
    /// <param name="text">The text.</param>
    /// <param name="from">How much of what is sought stands before it.</param>
    /// <param name="into">What is reached by its end; none where it is a read's argument.</param>
    private sealed class Walk(MadeText text, int from, Reached? into)
    {
        /// <summary>The text.</summary>
        public MadeText Text { get; } = text;

        /// <summary>How much of what is sought stands before it.</summary>
        public int From { get; } = from;

        /// <summary>What is reached by its end; none where it is a read's argument.</summary>
        public Reached? Into { get; } = into;

        /// <summary>Each term gone to, with how much of what is sought stood before it: once each.</summary>
        public HashSet<(int Term, int At)> Passed { get; } = [];
    }

    /// <summary>How much of what is sought can stand past a name, where some of it stands before.</summary>
    private sealed class Reached
    {
        /// <summary>How much of it can.</summary>
        public HashSet<int> Ends { get; } = [];

        /// <summary>The texts that go on from there, each at which term, and whether the name parts it.</summary>
        public List<(Walk Walk, int Term, bool Parted)> Waits { get; } = [];
    }
}
