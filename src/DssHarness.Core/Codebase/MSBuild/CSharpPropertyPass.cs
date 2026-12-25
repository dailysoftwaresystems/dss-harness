using System.Net;
using System.Text;
using System.Xml;
using DssHarness.Core.Build;

namespace DssHarness.Core.Codebase.MSBuild;

/// <summary>
/// The property pass of a C# project's evaluation, copied of its preprocessed project (<c>-pp</c>), which the build tool
/// evaluates to tell what each property a probe of the pass reads - a look at the disk or the registry, a call of the
/// machine - held where the pass makes it (<see cref="Copy"/>), and what the pass left of each property read once every
/// property is set (<see cref="Finals"/>) - never what a target sets after it: the project's own evaluation reports no such thing - MSBuild's property tracking tells only writes, placed by the line of
/// a file the preprocessed text does not carry, and only to its loggers. The copy holds what the build tool's first pass
/// reads - properties, their groups, <c>Choose</c> and its <c>When</c>s - and nothing it reads after every property is set
/// (targets, items, item definitions, tasks), with each base the evaluation implies of where a file stands made explicit by
/// one table (<see cref="FileOwn"/>, <see cref="ProjectOwn"/>, <see cref="Copy"/>'s <c>Exists</c> and
/// <c>GetPathOfFileAbove</c>), read from MSBuild's source.
/// </summary>
internal static class CSharpPropertyPass
{
    /// <summary>What the name of each property the copy tells where a probe stands begins with: <c>{At}{capture}</c> that the probe was made, <c>{At}{capture}_{input}</c> each property it reads.</summary>
    public const string At = "_DssHarnessAt";

    /// <summary>What the value of a capture's own property is where its call was made.</summary>
    public const string Reached = ".";

    /// <summary>What the name of each property the copy gives an <c>Exists</c> of a condition its argument by begins with.</summary>
    private const string Exists = "_DssHarnessExists";

    /// <summary>What the name of each property the copy tells a condition held by - where it is read, as the build tool reads it - begins with.</summary>
    private const string Held = "_DssHarnessHeld";

    /// <summary>What the name of each property the copy tells a <c>Choose</c> took one of its <c>When</c>s by begins with.</summary>
    private const string Chose = "_DssHarnessChose";

    /// <summary>What the name of each property standing for a file's own value begins with.</summary>
    private const string This = "_DssHarnessThis";

    /// <summary>What the name of each property standing for the project's own value begins with.</summary>
    private const string Project = "_DssHarnessProject_";

    /// <summary>The elements the build tool reads after every property is set, which the property pass never reads (MSBuild's <c>Evaluator</c>: pass 1 reads properties, imports and <c>Choose</c>, gathering the rest).</summary>
    private static readonly HashSet<string> Dropped = new(StringComparer.Ordinal) { "Target", "ItemGroup", "ItemDefinitionGroup", "UsingTask", "ProjectExtensions" };

    /// <summary>
    /// The values a file's evaluation gives of itself, by the file's full path - as MSBuild's expander makes each where no
    /// property of the name is set (<c>ExpandMSBuildThisFileProperty</c>), raw, not escaped: the table's part of the file.
    /// </summary>
    public static IReadOnlyList<(string Name, Func<string, string> Value)> FileOwn { get; } =
    [
        ("MSBuildThisFile", Path.GetFileName),
        ("MSBuildThisFileName", Path.GetFileNameWithoutExtension),
        ("MSBuildThisFileFullPath", file => MSBuildPaths.Fixed(Path.GetFullPath(file))),
        ("MSBuildThisFileExtension", Path.GetExtension),
        ("MSBuildThisFileDirectory", file => TrailingSlash(Path.GetDirectoryName(file) ?? string.Empty)),
        ("MSBuildThisFileDirectoryNoRoot", file => Path.GetDirectoryName(file) is { } folder ? TrailingNoLeadingSlash(folder, Path.GetPathRoot(folder)?.Length ?? 0) : string.Empty),
    ];

    /// <summary>
    /// The values the project's evaluation gives of the project's own place, by its full path - reserved, as MSBuild's evaluator
    /// sets them of the project file once, before any is read (<c>Evaluator.AddBuiltInProperties</c>): the table's part of the
    /// project.
    /// </summary>
    public static IReadOnlyList<(string Name, Func<string, string> Value)> ProjectOwn { get; } =
    [
        ("MSBuildProjectDirectory", project => Path.GetDirectoryName(project) ?? string.Empty),
        ("MSBuildProjectDirectoryNoRoot", project => Path.GetDirectoryName(project) is { } folder ? NoLeadingOrTrailingSlash(folder, Path.GetPathRoot(folder)?.Length ?? 0) : string.Empty),
        ("MSBuildProjectFile", Path.GetFileName),
        ("MSBuildProjectExtension", Path.GetExtension),
        ("MSBuildProjectFullPath", Path.GetFullPath),
        ("MSBuildProjectName", Path.GetFileNameWithoutExtension),
    ];

    /// <summary>The value of the property <paramref name="name"/> of the file <paramref name="file"/> itself (<see cref="FileOwn"/>), its case ignored; null where it is no such property.</summary>
    /// <param name="name">The property's name.</param>
    /// <param name="file">The file, by its full path.</param>
    public static string? OwnOf(string name, string file)
        => Own(name) is { OfFile: true } own ? (file.Length == 0 ? string.Empty : own.Value(file)) : null;

    /// <summary>
    /// The value of the property <paramref name="name"/>, its case ignored, that is one value wherever it is read
    /// (<see cref="Constant"/>): a file's own of <paramref name="file"/> (<see cref="FileOwn"/>), the project's of
    /// <paramref name="project"/> (<see cref="ProjectOwn"/>); null where it is no such property.
    /// </summary>
    /// <param name="name">The property's name.</param>
    /// <param name="file">The file it is read in, by its full path.</param>
    /// <param name="project">The project file, by its full path.</param>
    public static string? OwnOf(string name, string file, string project)
        => Own(name) is { } own ? (own.OfFile ? OwnOf(name, file) : own.Value(project)) : null;

    /// <summary>
    /// The entry of the property <paramref name="name"/>, its case ignored, in the table of a file's own values
    /// (<see cref="FileOwn"/>) or the project's (<see cref="ProjectOwn"/>) - its name as the table writes it, its value, and
    /// which table it is of; none where it is of neither: the one lookup of the two.
    /// </summary>
    /// <param name="name">The property's name.</param>
    private static (string Name, Func<string, string> Value, bool OfFile)? Own(string name)
    {
        foreach (var (own, value) in FileOwn)
        {
            if (string.Equals(own, name, StringComparison.OrdinalIgnoreCase))
            {
                return (own, value, true);
            }
        }

        foreach (var (own, value) in ProjectOwn)
        {
            if (string.Equals(own, name, StringComparison.OrdinalIgnoreCase))
            {
                return (own, value, false);
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the property <paramref name="name"/>, its case ignored, is one the evaluation sets of the project's own place
    /// (<see cref="ProjectOwn"/>) - where the tree puts the project, so the tree's, as a property a file of it sets is. Never
    /// another of a like name: <c>MSBuildProjectExtensionsPath</c> is what a file or the environment sets.
    /// </summary>
    /// <param name="name">The property's name.</param>
    public static bool ProjectsOwn(string name)
        => Own(name) is { OfFile: false };

    /// <summary>
    /// Whether the property <paramref name="name"/>, its case ignored, holds one value wherever the evaluation reads it - a
    /// file's own (<see cref="FileOwn"/>), of the file it is read in, or the project's (<see cref="ProjectOwn"/>), set before
    /// any is read and never again - so a probe that reads it reads the value its file and the project give (<see cref="OwnOf(string, string, string)"/>).
    /// </summary>
    /// <param name="name">The property's name.</param>
    public static bool Constant(string name)
        => Own(name) is not null;

    /// <summary>
    /// Of an import's tag, or an import group's, as the preprocessor writes it in a comment - its attributes as XML holds them
    /// - its condition (<see cref="CSharpProbes.Attribute"/>, the one reading of such a tag's attributes) and the rest of the
    /// tag, each as the build tool reads it: the condition null where it has none.
    /// </summary>
    /// <param name="tag">The tag, as written in the comment.</param>
    public static (string? Condition, string Others) Guarded(string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);

        var (condition, at) = CSharpProbes.AttributeAt(tag, "Condition");
        return condition is null ? (null, WebUtility.HtmlDecode(tag)) : (condition, WebUtility.HtmlDecode(string.Concat(tag.AsSpan()[..at.Start], tag.AsSpan()[at.End..])));
    }

    /// <summary>
    /// What a preprocessed project's evaluation captures of <paramref name="probes"/> (a preprocessed project's probes):
    /// each probe its property pass makes at a site (<see cref="CSharpProbe.Site"/>) - a look at the disk or the registry, a
    /// call of the machine - by its probe's place in order, numbered in order, with each property it reads that is not one
    /// value wherever it is read (<see cref="CSharpProbes.Inputs(CSharpProbe)"/>), in order. Linear in the probes and their text.
    /// </summary>
    /// <param name="probes">The probes, as the preprocessed project lists them.</param>
    public static IReadOnlyList<(int Probe, CSharpCapture Capture)> Captures(IReadOnlyList<CSharpProbe> probes)
    {
        ArgumentNullException.ThrowIfNull(probes);

        var captures = new List<(int Probe, CSharpCapture Capture)>();

        for (var at = 0; at < probes.Count; at++)
        {
            Work.Step();

            if (probes[at].Site is { } site)
            {
                captures.Add((at, new(site, captures.Count, CSharpProbes.Inputs(probes[at]))));
            }
        }

        return captures;
    }

    /// <summary>
    /// The properties what the evaluation reads once every property is set reads, whose values are what the property pass
    /// left of them - each a probe made at no site reads (<see cref="CSharpProbes.Inputs(CSharpProbe)"/>: a call of the machine an item
    /// makes), and each a <c>Remove</c> of a list a look asks of reads (a preprocessed project's looks) - but one
    /// that is one value wherever it is read (<see cref="Constant"/>); each once, its case ignored, in order: what the copy's
    /// evaluation is asked beside its captures (what the property pass left). Linear in the probes, the looks and
    /// their text.
    /// </summary>
    /// <param name="probes">The probes, as the preprocessed project lists them.</param>
    /// <param name="looks">What a list's <c>Exists</c> asks, as the preprocessed project lists it: its name, then the file and the text of each <c>Remove</c> of it after.</param>
    public static IReadOnlyList<string> Finals(IReadOnlyList<CSharpProbe> probes, IReadOnlyList<string> looks)
    {
        ArgumentNullException.ThrowIfNull(probes);
        ArgumentNullException.ThrowIfNull(looks);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var finals = new List<string>();

        foreach (var probe in probes)
        {
            Work.Step();

            if (probe.Site is null)
            {
                finals.AddRange(CSharpProbes.Inputs(probe).Where(seen.Add));
            }
        }

        // The text of each Remove a look asks after, every other part from its third.
        finals.AddRange(CSharpProbes.Inputs(looks.SelectMany(look => CSharpProbes.Parts(look).Where((_, at) => at >= 2 && at % 2 == 0))).Where(seen.Add));
        return finals;
    }

    /// <summary>
    /// The copy of the preprocessed project <paramref name="preprocessed"/> of <paramref name="project"/> that holds its property
    /// pass alone, with each capture of <paramref name="captures"/> written where its probe is made and only where the build
    /// tool makes it (<see cref="CSharpPlace"/>), whose properties tell that the probe was made (<see cref="At"/>) and each
    /// property it reads as it stood there; and each base the evaluation implies made explicit: each value of a file's own
    /// (<see cref="FileOwn"/>) and of the project's (<see cref="ProjectOwn"/>) a property of the copy's own holding it, defined
    /// first; each <c>Exists</c> of a condition the pass reads found from the folder the build tool finds it from - a property
    /// group's and an import's of its own file's folder, a property's or a <c>When</c>'s of the project's (MSBuild's
    /// <c>GetCurrentDirectoryForConditionEvaluation</c>) - its argument, fixed as the build tool fixes a path, a property of
    /// the copy's own set where the condition stands; and each <c>GetPathOfFileAbove</c> given one argument given the folder
    /// of its element's file, as the build tool gives it; a namespace declared on any element but the root left out, as the
    /// build tool refuses one there. With the names to ask of its evaluation, in order. Read once, written once: linear in the
    /// text and the captures.
    /// </summary>
    /// <param name="preprocessed">The preprocessed project, read as the graph's run of the build tool reads it.</param>
    /// <param name="project">The project file, by its full path.</param>
    /// <param name="captures">Where each probe is captured, and the properties it reads.</param>
    /// <exception cref="XmlException">It is no XML.</exception>
    public static (string Text, IReadOnlyList<string> Asked) Copy(Stream preprocessed, string project, IReadOnlyList<CSharpCapture> captures)
    {
        ArgumentNullException.ThrowIfNull(preprocessed);
        ArgumentException.ThrowIfNullOrEmpty(project);
        ArgumentNullException.ThrowIfNull(captures);

        var at = new Dictionary<(int Line, int Position), List<CSharpCapture>>();
        var asked = new List<string>();

        foreach (var capture in captures)
        {
            Work.Step();
            (at.TryGetValue((capture.Site.Line, capture.Site.Position), out var standing) ? standing : at[(capture.Site.Line, capture.Site.Position)] = []).Add(capture);
            asked.Add($"{At}{capture.Index}");
            asked.AddRange(capture.Inputs.Select((_, input) => $"{At}{capture.Index}_{input}"));
        }

        // The text is written in parts: each Choose opens a part of its own before it, which what its Whens' conditions need
        // and their captures are written into as they are read, and the root a part first, which the copy's own values are
        // written into once every file is met.
        var parts = new List<StringBuilder> { new() };
        var chooses = new Stack<(StringBuilder Slot, string Chose)>();
        var groups = new Stack<string?>();
        StringBuilder? head = null;
        var files = new Dictionary<string, int>(StringComparer.Ordinal);
        var tracked = new CSharpImportFiles();
        var open = new Stack<string>();
        var dropping = 0;
        var exists = 0;
        var held = 0;
        var chose = 0;

        using var unread = new StreamReader(preprocessed, detectEncodingFromByteOrderMarks: true);
        using var reader = XmlReader.Create(unread, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var lines = (IXmlLineInfo)reader;

        while (reader.Read())
        {
            Work.Step();

            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    if (dropping > 0 || Dropped.Contains(reader.LocalName))
                    {
                        dropping += reader.IsEmptyElement ? 0 : 1;
                        break;
                    }

                    var parent = open.TryPeek(out var above) ? above : null;
                    var element = reader.LocalName;
                    var file = Standing();
                    var standing = at.GetValueOrDefault((lines.LineNumber, lines.LinePosition)) ?? [];
                    var before = new StringBuilder();
                    var inside = new StringBuilder();
                    var property = parent == "PropertyGroup";
                    var slot = !property && element == "When" && chooses.TryPeek(out var choosing) ? choosing : default;
                    var tag = new StringBuilder().Append('<').Append(reader.Name);
                    string? condition = null;

                    if (reader.MoveToFirstAttribute())
                    {
                        do
                        {
                            // A namespace an imported file's elements carry, which the preprocessor writes on each where the
                            // project's root names none: the build tool reads one on the root alone, and refuses the copy
                            // where another element holds one (MSB4066).
                            if ((reader.Name == "xmlns" || reader.Prefix == "xmlns") && element != "Project")
                            {
                                continue;
                            }

                            var value = reader.Value;

                            // A condition the property pass reads: a property group's - found from its own file's folder, its
                            // definitions in a group before it - a property's - from the project's, before it in its group -
                            // or a When's - from the project's, before its Choose.
                            if (reader.Name == "Condition" && (property || element == "PropertyGroup" || slot.Slot is not null))
                            {
                                value = condition = property ? Conditioned(value, file, Folder(project), inside)
                                    : slot.Slot is { } choice ? Conditioned(value, file, Folder(project), choice)
                                    : Conditioned(value, file, Folder(file), before);
                            }

                            tag.Append(' ').Append(reader.Name).Append("=\"").Append(Escaped(value, attribute: true)).Append('"');
                        }
                        while (reader.MoveToNextAttribute());

                        reader.MoveToElement();
                    }

                    // Each capture where its call is made: a property group's condition's before the group; a property's
                    // condition's before it in its group, and its value's there too, but only where its condition holds; a
                    // When's before its Choose, but only where no When before it was taken - then what this one takes told.
                    string? guard = null;

                    foreach (var capture in standing)
                    {
                        switch (capture.Site.Place)
                        {
                            case CSharpPlace.Before:
                                Captured(before, capture, file, null);
                                break;
                            case CSharpPlace.Condition:
                                Captured(inside, capture, file, null);
                                break;
                            case CSharpPlace.Value:
                                Captured(inside, capture, file, condition is null ? null : Holding(guard ??= Guard(inside, condition)));
                                break;
                            case CSharpPlace.When when slot.Slot is not null:
                                Captured(slot.Slot, capture, file, $"'$({slot.Chose})' != '{Reached}'");
                                break;
                        }
                    }

                    if (slot.Slot is not null && condition is not null)
                    {
                        Defined(slot.Slot, slot.Chose, Reached, raw: false, $"'$({slot.Chose})' != '{Reached}' and ({condition})");
                    }

                    parts[^1].Append(inside);

                    if (element == "Choose" && !reader.IsEmptyElement)
                    {
                        parts.Add(before);
                        parts.Add(new StringBuilder());
                        chooses.Push((before, $"{Chose}{chose++}"));
                    }
                    else
                    {
                        Wrap(before);
                        parts[^1].Append(before);
                    }

                    parts[^1].Append(tag);

                    if (reader.IsEmptyElement)
                    {
                        parts[^1].Append("/>");
                        break;
                    }

                    parts[^1].Append('>');

                    if (open.Count == 0)
                    {
                        head = new StringBuilder();
                        parts.Add(head);
                        parts.Add(new StringBuilder());
                    }

                    open.Push(element);
                    break;

                case XmlNodeType.EndElement:
                    if (dropping > 0)
                    {
                        dropping--;
                        break;
                    }

                    if (open.Pop() == "Choose")
                    {
                        Wrap(chooses.Pop().Slot);
                    }

                    parts[^1].Append("</").Append(reader.Name).Append('>');
                    break;

                case XmlNodeType.Text or XmlNodeType.CDATA when dropping == 0:
                    parts[^1].Append(Escaped(open.Count >= 2 && open.ElementAt(1) == "PropertyGroup" ? Valued(reader.Value, Standing()) : reader.Value, attribute: false));
                    break;

                case XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace when dropping == 0:
                    parts[^1].Append(reader.Value);
                    break;

                // An import's tag, and an import group's, the preprocessor writes as a comment: a capture of its condition is a
                // group of its own before it, where the import group it stands in holds, and one of the rest of its tag there
                // too, where its own condition holds as well; and the file what follows is written in.
                case XmlNodeType.Comment:
                    var importer = Standing();
                    var (read, _) = tracked.Read(reader.Value);

                    if (dropping > 0)
                    {
                        break;
                    }

                    var importing = read ?? reader.Value.Trim();
                    var comment = new StringBuilder();

                    if (importing == "</ImportGroup>")
                    {
                        groups.TryPop(out _);
                    }
                    else if (importing.StartsWith("<Import", StringComparison.Ordinal))
                    {
                        // What it stands under is told once where an import group opens, and of an import where a capture
                        // stands at it.
                        var within = groups.TryPeek(out var group) ? group : null;
                        var grouping = importing.StartsWith("<ImportGroup", StringComparison.Ordinal) && !importing.EndsWith("/>", StringComparison.Ordinal);
                        var tagged = at.GetValueOrDefault((lines.LineNumber, lines.LinePosition)) ?? [];
                        var holds = within;

                        if ((grouping || tagged.Count > 0) && Guarded(importing).Condition is { } own)
                        {
                            var made = Conditioned(own, importer, Folder(importer), comment);
                            holds = Guard(comment, within is null ? made : $"{Holding(within)} and ({made})");
                        }

                        foreach (var capture in tagged)
                        {
                            Captured(comment, capture, importer, Holding(capture.Site.Place == CSharpPlace.Imported ? holds : within));
                        }

                        if (grouping)
                        {
                            groups.Push(holds);
                        }
                    }

                    Wrap(comment);
                    parts[^1].Append(comment);
                    break;
            }
        }

        // The copy's own values, defined first: each file's met, and the project's.
        if (head is not null)
        {
            foreach (var (name, value) in ProjectOwn)
            {
                Defined(head, Project + name, value(project));
            }

            foreach (var (file, index) in files)
            {
                foreach (var (name, value) in FileOwn)
                {
                    Defined(head, $"{This}{index}_{name}", value(file));
                }
            }

            Wrap(head);
        }

        return (string.Concat(parts), asked);

        // Each capture's properties: that its call was made, where condition holds; then each property it reads as it stands
        // there.
        void Captured(StringBuilder into, CSharpCapture capture, string file, string? condition)
        {
            Defined(into, $"{At}{capture.Index}", Reached, raw: false, condition);

            for (var input = 0; input < capture.Inputs.Count; input++)
            {
                Defined(into, $"{At}{capture.Index}_{input}", Valued($"$({capture.Inputs[input]})", file), raw: false);
            }
        }

        // A property of the copy's own, defined into into, set where condition holds where it stands: its name.
        string Guard(StringBuilder into, string condition)
        {
            var name = $"{Held}{held++}";
            Defined(into, name, Reached, raw: false, condition);
            return name;
        }

        // The condition that the guard named holds; none where none is named.
        static string? Holding(string? guard) => guard is null ? null : $"'$({guard})' == '{Reached}'";

        // What a value the pass reads, written in file, is in the copy: each read of a file's own value or the project's a
        // read of the copy's own property holding it, and a GetPathOfFileAbove given one argument given file's folder - of
        // a condition, in each text it hands the expander, as MSBuild's condition scanner cuts it.
        string Valued(string text, string file, bool condition = false)
        {
            var renamed = new StringBuilder(text.Length);
            var from = 0;

            foreach (var (start, end) in CSharpFunctions.Named(text, condition))
            {
                if (Own(text[start..end]) is { } own)
                {
                    renamed.Append(text, from, start - from)
                        .Append(own.OfFile ? $"{This}{(files.TryGetValue(file, out var index) ? index : files[file] = files.Count)}_{own.Name}" : Project + own.Name);
                    from = end;
                }
            }

            renamed.Append(text, from, text.Length - from);
            return Above(renamed.ToString(), Folder(file), condition);
        }

        // A condition the pass reads, as the copy reads it (Valued), each Exists its argument a property of the copy's own -
        // defined into definitions - found from folder, and none where it names nothing, as the build tool finds none: the
        // Combine's arguments written with no mark around them, so no apostrophe stands in the Exists's quoted text, which
        // MSBuild's condition scanner ends at the first (its ParseQuotedString; one there is its error MSB4092).
        string Conditioned(string condition, string file, string folder, StringBuilder definitions)
        {
            var text = Valued(condition, file, condition: true);
            var made = new StringBuilder(text.Length);
            var from = 0;

            foreach (var (start, closing, argument) in Called(text))
            {
                var name = $"{Exists}{exists++}";
                Defined(definitions, name, MSBuildPaths.Fixed(argument), raw: false);
                made.Append(text, from, start - from)
                    .Append("('$(").Append(name).Append(".Trim())' != '' and Exists('$([System.IO.Path]::Combine(")
                    .Append(MSBuildArguments.Argued(folder)).Append(", $(").Append(name).Append(".Trim())))'))");
                from = closing + 1;
            }

            return made.Append(text, from, text.Length - from).ToString();
        }

        // The file what is read now is written in: the project's before the first comment names one.
        string Standing() => tracked.Current.Length > 0 ? tracked.Current : project;

        // A file's folder.
        static string Folder(string file) => Path.GetDirectoryName(file) ?? string.Empty;

        // Wraps what a part holds, where it holds any, in a property group of its own.
        static void Wrap(StringBuilder part)
        {
            if (part.Length > 0)
            {
                part.Insert(0, "<PropertyGroup>\n").Append("</PropertyGroup>\n");
            }
        }
    }

    /// <summary>
    /// Each call of <c>Exists</c> a condition makes of its own, as the one reader of a condition's own calls finds it
    /// (<see cref="CSharpFunctions.OwnCalls(string)"/>), which the probes of the condition read too (<see cref="CSharpProbes.Calls"/>),
    /// so the two read one call alike: by where its name starts, where its arguments close and what its first names. One
    /// never closed is none here, as it is a probe of the whole rest there, which makes no path. In order, a step a character.
    /// </summary>
    /// <param name="condition">The condition.</param>
    internal static IReadOnlyList<(int Start, int Close, string Argument)> Called(string condition)
    {
        var called = new List<(int Start, int Close, string Argument)>();

        foreach (var call in CSharpFunctions.OwnCalls(condition))
        {
            if (call is { Name: "Exists", Arguments: [var argument, ..] })
            {
                called.Add((call.Start, call.End - 1, argument));
            }
        }

        return called;
    }

    /// <summary>
    /// <paramref name="text"/> with each <c>[MSBuild]::GetPathOfFileAbove</c> given one argument given <paramref name="folder"/>
    /// as its second, as the build tool gives it the folder of its element's file (<see cref="CSharpFunctions.StaticCall.GivenItsFilesFolder"/>)
    /// - written with no mark around it, every
    /// character the expander reads as more than text escaped (<see cref="MSBuildArguments.Argued"/>), so the build tool
    /// reads it back as it is wherever the call stands, inside another's quoted argument too, and every other call reads as
    /// it did. Each call the expander makes: a property's static call (<see cref="CSharpFunctions.PropertyCall"/>), of a
    /// <c>$(</c> the expander reads as a property, none read to the text's end (<see cref="MSBuildArguments.Properties"/>) -
    /// so one in a quoted argument's text alone is left as it stands, as the build tool calls none there - one inside
    /// another's argument given it too, its one argument and its close as the one walk of the text tells them (a comma that
    /// parts its arguments, <see cref="MSBuildArguments.Walks"/>); none written or more than one left as they stand. Each
    /// folder written where its call closes, in order, the innermost first: <paramref name="text"/> read once, a step a
    /// character, however deep the calls nest. Of a condition (<paramref name="condition"/>), each text it hands the
    /// expander apart, as MSBuild's condition scanner cuts it (<see cref="MSBuildArguments.ConditionCut.Texts"/>): a
    /// <c>$(</c> a string leaves never closed hides no call after it.
    /// </summary>
    private static string Above(string text, string folder, bool condition)
    {
        if (condition)
        {
            var cut = new StringBuilder(text.Length);
            var at = 0;

            foreach (var (start, end) in new MSBuildArguments.ConditionCut(text).Texts)
            {
                cut.Append(text, at, start - at).Append(Above(text[start..end], folder, condition: false));
                at = end;
            }

            return cut.Append(text, at, text.Length - at).ToString();
        }

        var made = new StringBuilder(text.Length);
        var given = MSBuildArguments.Argued(folder);
        var properties = new MSBuildArguments.Properties(text, toTheEnd: false);
        var from = 0;

        // Where each call given the folder closes, waiting for the calls it stands in to close: the innermost on top.
        var closing = new Stack<int>();

        for (var at = text.IndexOf("$(", StringComparison.Ordinal); at >= 0; at = text.IndexOf("$(", at + 2, StringComparison.Ordinal))
        {
            Work.Step();
            properties.To(at + 2);

            if (properties.Top != at + 2 || CSharpFunctions.PropertyCall(text, at) is not { Open: >= 0, GivenItsFilesFolder: true } call)
            {
                continue;
            }

            // One argument, written: none closed, none written or more than one left as they stand.
            var close = properties.Close(call.Open + 1);

            if (close < 0 || properties.Parts(call.Open + 1).Count > 0 || Written(call.Open + 1) == close)
            {
                continue;
            }

            Given(at);
            closing.Push(close);
        }

        Given(text.Length);
        return made.Append(text, from, text.Length - from).ToString();

        // The folder written where each call waiting closes before at.
        void Given(int at)
        {
            while (closing.Count > 0 && closing.Peek() < at)
            {
                var close = closing.Pop();
                made.Append(text, from, close - from).Append(", ").Append(given);
                from = close;
            }
        }

        // Where the blanks from at end: the call's close where its one argument is none written.
        int Written(int at)
        {
            while (at < text.Length && char.IsWhiteSpace(text[at]))
            {
                Work.Step();
                at++;
            }

            return at;
        }
    }

    /// <summary>A property of the copy's own, set only where <paramref name="condition"/> holds where one is given, its value written as the build tool reads it back - raw, each <c>$</c> escaped so it is not read as a property's (<paramref name="raw"/>), else as given - and as XML holds it.</summary>
    private static void Defined(StringBuilder into, string name, string value, bool raw = true, string? condition = null)
    {
        into.Append('<').Append(name);

        if (condition is not null)
        {
            into.Append(" Condition=\"").Append(Escaped(condition, attribute: true)).Append('"');
        }

        into.Append('>').Append(Escaped(raw ? value.Replace("$", "%24", StringComparison.Ordinal) : value, attribute: false)).Append("</").Append(name).Append(">\n");
    }

    /// <summary><paramref name="text"/> as XML holds it in an attribute's value or an element's text, each character the reader would change written by its number.</summary>
    private static string Escaped(string text, bool attribute)
    {
        var escaped = new StringBuilder(text.Length);

        foreach (var character in text)
        {
            Work.Step();
            escaped.Append(character switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' when attribute => "&quot;",
                '\n' when attribute => "&#xA;",
                '\t' when attribute => "&#x9;",
                '\r' => "&#xD;",
                _ => character.ToString(),
            });
        }

        return escaped.ToString();
    }

    /// <summary>Whether <paramref name="character"/> is a separator of the system's (MSBuild's <c>IsSlash</c>).</summary>
    private static bool IsSlash(char character) => character == Path.DirectorySeparatorChar || character == Path.AltDirectorySeparatorChar;

    /// <summary><paramref name="path"/> ending with a separator (MSBuild's <c>EnsureTrailingSlash</c>).</summary>
    private static string TrailingSlash(string path)
    {
        var fixedPath = MSBuildPaths.Fixed(path);
        return fixedPath.Length > 0 && IsSlash(fixedPath[^1]) ? fixedPath : fixedPath + Path.DirectorySeparatorChar;
    }

    /// <summary><paramref name="path"/> from <paramref name="start"/>, past the separators there, ending with one (MSBuild's <c>EnsureTrailingNoLeadingSlash</c>).</summary>
    private static string TrailingNoLeadingSlash(string path, int start)
    {
        while (start < path.Length && IsSlash(path[start]))
        {
            start++;
        }

        return MSBuildPaths.Fixed(start < path.Length && IsSlash(path[^1]) ? path[start..] : path[start..] + Path.DirectorySeparatorChar);
    }

    /// <summary><paramref name="path"/> from <paramref name="start"/>, with no separator first or last (MSBuild's <c>EnsureNoLeadingOrTrailingSlash</c>).</summary>
    private static string NoLeadingOrTrailingSlash(string path, int start)
    {
        var stop = path.Length;

        while (start < stop && IsSlash(path[start]))
        {
            start++;
        }

        while (start < stop && IsSlash(path[stop - 1]))
        {
            stop--;
        }

        return MSBuildPaths.Fixed(path[start..stop]);
    }
}

/// <summary>
/// Where a probe a preprocessed project's property pass reads - a look at the disk or the registry, a call of the machine -
/// is made (<see cref="CSharpPropertyPass.Copy"/>):
/// the line and the position its reader gives the node it is captured at - a property, a property group, a <c>When</c>, an
/// import's tag - and where by that node the build tool makes it (<see cref="CSharpPlace"/>).
/// </summary>
/// <param name="Line">The node's line.</param>
/// <param name="Position">The node's position in its line.</param>
/// <param name="Place">Where by the node the call is made.</param>
internal readonly record struct CSharpSite(int Line, int Position, CSharpPlace Place);

/// <summary>Where by the node it is captured at a probe the property pass reads is made, as MSBuild's evaluator makes it (<see cref="CSharpSite"/>).</summary>
internal enum CSharpPlace
{
    /// <summary>A property group's condition, or an import's or an import group's: where it stands, wherever its parent is read.</summary>
    Before,

    /// <summary>A property's condition: in its group, before it, wherever the group is read.</summary>
    Condition,

    /// <summary>A property's value: in its group, before it, but only where its condition holds.</summary>
    Value,

    /// <summary>A <c>When</c>'s condition: before its <c>Choose</c>, but only where no <c>When</c> before it was taken.</summary>
    When,

    /// <summary>An import's tag but its condition - the file it names, an SDK's version: where it stands, but only where its condition holds.</summary>
    Imported,
}

/// <summary>A probe of the property pass captured where it stands (<see cref="CSharpPropertyPass.Copy"/>).</summary>
/// <param name="Site">Where it stands.</param>
/// <param name="Index">The capture's number, which names its properties.</param>
/// <param name="Inputs">Each property the probe reads that is not one value wherever it is read, in order (<see cref="CSharpProbes.Inputs(CSharpProbe)"/>).</param>
internal sealed record CSharpCapture(CSharpSite Site, int Index, IReadOnlyList<string> Inputs);

/// <summary>
/// The file a preprocessed project's text stands in, as the comments its preprocessor writes tell it: a comment between two
/// lines of <c>=</c> opens an import - its tag, then the file what follows is written in - or closes one (<c>&lt;/Import&gt;</c>),
/// back in the file it stands in; the first names the project itself.
/// </summary>
internal sealed class CSharpImportFiles
{
    private readonly Stack<string> _within = new();

    /// <summary>The file what is read now is written in, by its full path; empty before the first comment names one.</summary>
    public string Current { get; private set; } = string.Empty;

    /// <summary>Reads a comment: the tag it holds and the file it names (<see cref="Separated"/>), the file read now moved by it (<see cref="Move"/>).</summary>
    /// <param name="comment">The comment's text.</param>
    public (string? Tag, string? File) Read(string comment)
    {
        var (tag, file) = Separated(comment);
        Move(tag, file);
        return (tag, file);
    }

    /// <summary>
    /// Moves the file read now as a comment read once says (<see cref="Separated"/>): back to the file it stands in where it
    /// closes an import, to the file it names where it names one.
    /// </summary>
    /// <param name="tag">The tag the comment holds.</param>
    /// <param name="file">The file the comment names.</param>
    public void Move(string? tag, string? file)
    {
        if (tag == "</Import>")
        {
            Current = _within.TryPop(out var standing) ? standing : Current;
        }

        if (file is not null)
        {
            if (tag is not (null or "</Import>"))
            {
                _within.Push(Current);
            }

            Current = file;
        }
    }

    /// <summary>Of a comment between two lines of <c>=</c>: the first tag it holds, trimmed, and the file it names last, where it names one; nothing of any other.</summary>
    /// <param name="comment">The comment's text.</param>
    public static (string? Tag, string? File) Separated(string comment)
    {
        var lines = comment.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0).ToList();

        if (lines.Count < 3 || !Rule(lines[0]) || !Rule(lines[^1]))
        {
            return (null, null);
        }

        var tag = lines.Skip(1).Take(lines.Count - 2).Select(line => line.Trim()).FirstOrDefault(line => line.StartsWith('<'));
        return (tag, !lines[^2].TrimStart().StartsWith('<') ? lines[^2] : null);

        static bool Rule(string line) => line.All(character => character == '=');
    }
}
