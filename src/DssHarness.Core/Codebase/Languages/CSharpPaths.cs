using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The paths a C# file's code makes, read beside its strings in the walk that reads its members
/// (<see cref="CSharpExtractor"/>): each expression that only makes a path - strings joined by <c>+</c>, by
/// <c>string.Concat</c> and in an interpolated string, <c>System.IO</c>'s path calls, its <c>FileInfo</c> and
/// <c>DirectoryInfo</c>, its listings of a directory, and the globs a <c>FileSystemGlobbing</c> matcher is given - worked
/// out once, from the widest of them, as <see cref="PathText"/> does, each string of it then part of a path and no name
/// of its own.
/// </summary>
/// <remarks>
/// <para>
/// What is seen is what the expression writes: its strings, the names its <c>nameof</c> gives, the separators <c>Path</c>
/// names, and its characters and whole numbers where C# makes text of them. Anything else - a variable, a constant,
/// another call, what a cast makes of a value that is no text, a number whose text its culture says, where the program
/// runs from - is a value not seen, and whatever it holds an expression of its own. What a path call gives is the rest of
/// a text joined by <c>+</c> only after a separator: after any other text, a message's words say, it is a path of its own.
/// </para>
/// <para>
/// A sum is text from its first text on, and so is the one value before that where that is its second. What else stands
/// before the first text is added before it is joined to it - <c>1 + 2 + "a"</c> is <c>3a</c> - and no value of it is
/// seen, but for a separator after a value that may be a text itself, which nothing else has one written after. A sum in
/// parentheses is one value of the sum it stands in, read so itself.
/// </para>
/// <para>
/// The classes are told by their names as the file writes them - alone, after <c>System.IO</c> or <c>System</c>, by an
/// alias, or left out after a <c>using static</c> - since no reference is resolved; but of a file a compiler binds, a
/// search's option and a path's separators are what it binds them to, by documentation id (<see cref="IsNamed"/>): a
/// member of the code's own that shares their names is none of them. An expression is worked out on a stack
/// of its own into one text, each call's part the end of it, so it costs what it writes however it nests.
/// </para>
/// </remarks>
/// <param name="usings">Every using directive of the file, its namespaces' among them.</param>
/// <param name="lines">Where the file's lines begin.</param>
/// <param name="model">The semantic model of the file's tree, where a compiler binds it; none of a file read by its text alone.</param>
internal sealed class CSharpPaths(IReadOnlyList<UsingDirectiveSyntax> usings, CodeLineIndex lines, SemanticModel? model = null)
{
    /// <summary>How many names the longest name read here has: of one that writes more, no more are read.</summary>
    private const int MostNames = 3;

    /// <summary>How a path that begins at an ASP.NET application's own directory begins.</summary>
    private const string ApplicationRoot = "~/";

    /// <summary>The namespace of the matcher whose patterns are globs.</summary>
    private const string Globbing = "Microsoft.Extensions.FileSystemGlobbing";

    /// <summary>What each call read here means to a path, by its class and its name.</summary>
    private static readonly Dictionary<(string Class, string Name), Call> Calls = new()
    {
        [("Path", "Combine")] = Call.Joins,
        [("Path", "Join")] = Call.Joins,
        [("Path", "GetFullPath")] = Call.Resolves,
        [("Path", "TrimEndingDirectorySeparator")] = Call.Trims,
        [("Path", "GetDirectoryName")] = Call.Rises,
        [("string", "Concat")] = Call.Concatenates,
        [("String", "Concat")] = Call.Concatenates,
        [("Directory", "CreateDirectory")] = Call.Makes,
        [("Directory", "GetParent")] = Call.MakesParent,
        [("Directory", "EnumerateFiles")] = Call.ListsFiles,
        [("Directory", "GetFiles")] = Call.ListsFiles,
        [("Directory", "EnumerateFileSystemEntries")] = Call.ListsFiles,
        [("Directory", "GetFileSystemEntries")] = Call.ListsFiles,
        [("Directory", "EnumerateDirectories")] = Call.ListsDirectories,
        [("Directory", "GetDirectories")] = Call.ListsDirectories,
        [("Path", "GetTempPath")] = Call.Elsewhere,
        [("Path", "GetTempFileName")] = Call.Elsewhere,
        [("Directory", "CreateTempSubdirectory")] = Call.Elsewhere,
        [("Environment", "GetFolderPath")] = Call.Elsewhere,
        [("File", "WriteAllText")] = Call.Writes,
        [("File", "WriteAllTextAsync")] = Call.Writes,
        [("File", "WriteAllBytes")] = Call.Writes,
        [("File", "WriteAllBytesAsync")] = Call.Writes,
        [("File", "WriteAllLines")] = Call.Writes,
        [("File", "WriteAllLinesAsync")] = Call.Writes,
        [("File", "AppendAllText")] = Call.Writes,
        [("File", "AppendAllTextAsync")] = Call.Writes,
        [("File", "AppendAllLines")] = Call.Writes,
        [("File", "AppendAllLinesAsync")] = Call.Writes,
        [("File", "Create")] = Call.Writes,
        [("File", "CreateText")] = Call.Writes,
        [("File", "AppendText")] = Call.Writes,
        [("File", "OpenWrite")] = Call.Writes,
        [("File", "Delete")] = Call.Writes,
        [("Directory", "Delete")] = Call.Writes,
    };

    /// <summary>The classes read here, which are all a <c>using static</c> or an alias is read for, however many a file writes.</summary>
    private static readonly HashSet<string> Classes = Calls.Keys.Select(call => call.Class).Concat(["SearchOption", "FileInfo", "DirectoryInfo"]).ToHashSet(StringComparer.Ordinal);

    /// <summary>What each member of a <c>DirectoryInfo</c> that lists it lists, by its name.</summary>
    private static readonly Dictionary<string, Call> Listings = new(StringComparer.Ordinal)
    {
        ["EnumerateFiles"] = Call.ListsFiles,
        ["GetFiles"] = Call.ListsFiles,
        ["EnumerateFileSystemInfos"] = Call.ListsFiles,
        ["GetFileSystemInfos"] = Call.ListsFiles,
        ["EnumerateDirectories"] = Call.ListsDirectories,
        ["GetDirectories"] = Call.ListsDirectories,
    };

    /// <summary>The class read here, or the namespace of one, each alias of the file stands for, as its directive writes it; none where it stands for anything else.</summary>
    private readonly Dictionary<string, string?> _aliases = Aliases(usings);

    /// <summary>The classes read here whose members the file names without them, by their own names.</summary>
    private readonly HashSet<string> _statics = usings.Where(directive => directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
        .Select(directive => Names(directive.NamespaceOrType) is { } names ? Own(names) : null).OfType<string>().Where(Classes.Contains).ToHashSet(StringComparer.Ordinal);

    /// <summary>Whether the file uses the matcher's namespace.</summary>
    private readonly bool _globs = usings.Any(directive => Names(directive.NamespaceOrType) == Globbing);

    private readonly List<ExtractPath> _made = [];

    /// <summary>Where among <see cref="_made"/> the path made at each expression is.</summary>
    private readonly Dictionary<SyntaxNode, int> _madeAt = new(ReferenceEqualityComparer.Instance);

    /// <summary>The expressions worked out as parts of a wider one, which begin none.</summary>
    private readonly HashSet<SyntaxNode> _read = new(ReferenceEqualityComparer.Instance);

    /// <summary>The strings that are part of a path.</summary>
    private readonly HashSet<SyntaxNode> _joined = new(ReferenceEqualityComparer.Instance);

    /// <summary>The expressions found to be no file's or directory's value, each read down once (<see cref="Info"/>).</summary>
    private readonly HashSet<SyntaxNode> _others = new(ReferenceEqualityComparer.Instance);

    /// <summary>What each sum asked of is, each read once (<see cref="KindOfSum"/>).</summary>
    private readonly Dictionary<SyntaxNode, Kind> _sums = new(ReferenceEqualityComparer.Instance);

    /// <summary>The paths made so far, in the order the code was read; <see langword="null"/> where there is none.</summary>
    public IReadOnlyList<ExtractPath>? Made => _made.Count > 0 ? _made : null;

    /// <summary>
    /// Reads <paramref name="node"/>, where it is an expression that makes a path and is no part of a wider one read
    /// before: asked of every node, each before those inside it, so an expression is read before its strings are.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="holder">The id of the node of the extract whose code it is.</param>
    public void Read(SyntaxNode node, QualifiedName? holder)
    {
        if (node is not ExpressionSyntax expression || _read.Contains(node))
        {
            return;
        }

        // What the code writes, makes anew or deletes it reads nothing of: the path it names that by is none, and none of its
        // strings names a file of its own either.
        if (WrittenTo(expression))
        {
            var written = Worked(expression);
            _read.UnionWith(written.Parts);
            _joined.UnionWith(written.Texts);
            return;
        }

        if (expression is InvocationExpressionSyntax invocation)
        {
            if (Listing(invocation) is { } listing)
            {
                var directory = Worked(listing.Directory);

                if (Make(directory, holder, invocation, listing.Below) && listing.Pattern is { } pattern)
                {
                    _joined.UnionWith(pattern.Texts);
                }

                _read.UnionWith(listing.Pattern?.Parts ?? []);
                return;
            }

            foreach (var glob in Globs(invocation))
            {
                Make(Worked(glob), holder, (SyntaxNode?)glob ?? invocation, pattern: true);
            }
        }

        if (IsMade(expression))
        {
            Make(Worked(expression), holder, expression);
        }
    }

    /// <summary>Whether <paramref name="text"/> - a string literal, an interpolated string - is part of a path the code makes, as far as it is read.</summary>
    /// <param name="text">The string's node.</param>
    public bool Joins(SyntaxNode text) => _joined.Contains(text);

    /// <summary>
    /// The text <paramref name="expression"/> comes to where every part of it is seen - a constant's, an attribute's
    /// argument - and <see langword="null"/> where any is not. Nothing of it is kept as read.
    /// </summary>
    /// <param name="expression">The expression.</param>
    public string? Constant(ExpressionSyntax? expression)
        => expression is not null && Worked(expression) is { Start: not null, Whole: true } worked ? worked.Text.ToString() : null;

    /// <summary>
    /// Whether <paramref name="expression"/> itself makes a path's text: more than one string as it is written, a path
    /// call, or a path that begins at its application's directory.
    /// </summary>
    private bool IsMade(ExpressionSyntax expression) => expression switch
    {
        LiteralExpressionSyntax literal => literal.IsKind(SyntaxKind.StringLiteralExpression) && literal.Token.ValueText.StartsWith(ApplicationRoot, StringComparison.Ordinal),
        InterpolatedStringExpressionSyntax interpolated => interpolated.Contents.Any(content => content is InterpolationSyntax),
        BinaryExpressionSyntax binary => binary.IsKind(SyntaxKind.AddExpression),
        InvocationExpressionSyntax invocation => CallOf(invocation) == Call.Concatenates || Operation(invocation) is not null,
        ObjectCreationExpressionSyntax or MemberAccessExpressionSyntax => Operation(expression) is not null,
        _ => false,
    };

    /// <summary>
    /// Makes the path <paramref name="worked"/> came to, where it says one, as made at <paramref name="at"/>: its strings are
    /// part of it, and its expressions begin none of their own either way.
    /// </summary>
    private bool Make(Working worked, QualifiedName? holder, SyntaxNode at, string? below = null, bool pattern = false)
    {
        _read.UnionWith(worked.Parts);

        if (worked.Start is not { } start)
        {
            return false;
        }

        // A path that begins at a folder of the machine's own - its temporary one, a user's or the system's - names nothing
        // of the tree; its strings are part of it all the same.
        if (worked.Elsewhere)
        {
            _joined.UnionWith(worked.Texts);
            return true;
        }

        var text = worked.Marked();

        // The application's own directory may be any.
        text = text.StartsWith(ApplicationRoot, StringComparison.Ordinal) ? PathText.Unseen + text[1..] : text;

        if (PathText.Of(text, lines.LineAt(start), holder, below, pattern) is not { } path)
        {
            return false;
        }

        _madeAt[at] = _made.Count;
        _made.Add(path);
        _joined.UnionWith(worked.Texts);
        return true;
    }

    /// <summary>
    /// Says of the path made at <paramref name="node"/>, where one is, the type its code reads each file it names into
    /// (<see cref="ExtractPath.Binds"/>); answers whether one is.
    /// </summary>
    /// <param name="node">An expression the code writes.</param>
    /// <param name="binds">The type.</param>
    public bool Bind(SyntaxNode node, ExtractBinding binds)
    {
        if (!_madeAt.TryGetValue(node, out var at))
        {
            return false;
        }

        _made[at] = _made[at] with { Binds = binds };
        return true;
    }

    /// <summary>
    /// The directory <paramref name="invocation"/> lists, the glob of what of it is read and, where its code says one, the
    /// pattern it gives; <see langword="null"/> where it lists none: a call of <c>Directory</c>'s, or of a value that
    /// visibly is a directory's.
    /// </summary>
    private (ExpressionSyntax Directory, string Below, Working? Pattern)? Listing(InvocationExpressionSyntax invocation)
    {
        var arguments = invocation.ArgumentList;

        if (CallOf(invocation) is { } call && call is Call.ListsFiles or Call.ListsDirectories)
        {
            return Given(arguments, 0, "path") is { } path ? Listed(path, call, 1) : null;
        }

        return invocation.Expression is MemberAccessExpressionSyntax access && access.IsKind(SyntaxKind.SimpleMemberAccessExpression)
            && Listings.TryGetValue(access.Name.Identifier.ValueText, out var listed) && Info(access.Expression) is not null
                ? Listed(access.Expression, listed, 0)
                : null;

        // What the arguments from the pattern's place on say of the listing.
        (ExpressionSyntax Directory, string Below, Working? Pattern) Listed(ExpressionSyntax directory, Call lists, int place)
        {
            // The code goes on to read whatever is in the directories it lists.
            if (lists == Call.ListsDirectories)
            {
                return (directory, "**", null);
            }

            var pattern = Given(arguments, place, "searchPattern") is { } given ? Worked(given) : null;
            var option = Given(arguments, place + 1, "searchOption") ?? Given(arguments, place + 1, "enumerationOptions");
            var deep = option is not null && !IsNamed(option, "SearchOption", "TopDirectoryOnly", CSharpLibraries.TopDirectoryOnly);
            var seen = pattern is { Whole: true } ? CodeGraphIds.Slashed(pattern.Text.ToString()) : string.Empty;

            // The directories a pattern begins with are the directory's, as .NET reads it; what it ends with is each name's,
            // where nothing, a dot and *.* are every one.
            var name = seen[(seen.LastIndexOf('/') + 1)..];
            var within = seen[..^name.Length];
            var every = name is "" or "." or "*.*" or "*";

            return (directory, within + (deep ? every ? "**" : $"**/{name}" : every ? "*" : name), pattern);
        }
    }

    /// <summary>The globs <paramref name="invocation"/> gives a matcher to look for, where the file uses its namespace.</summary>
    private IReadOnlyList<ExpressionSyntax?> Globs(InvocationExpressionSyntax invocation)
    {
        if (!_globs || invocation.Expression is not MemberAccessExpressionSyntax access)
        {
            return [];
        }

        return access.Name.Identifier.ValueText switch
        {
            "AddInclude" => Operands(invocation.ArgumentList),
            "AddIncludePatterns" => [.. invocation.ArgumentList.Arguments.SelectMany(argument => Elements(argument.Expression) ?? [])],
            _ => [],
        };
    }

    /// <summary>
    /// <paramref name="expression"/> worked out: each call, each text joined to others and each value they wrap a group of
    /// its own on a stack, whose operands are put after what is written already, in order.
    /// </summary>
    private Working Worked(ExpressionSyntax? expression)
    {
        var working = new Working();
        Put(working, expression);

        while (working.Open.TryPeek(out var group))
        {
            // An empty operand is no name, so nothing parts it from those before it.
            if (group.Parted is { } parted && parted == working.Text.Length)
            {
                working.Cut(parted - 1);
            }

            group.Parted = null;

            if (group.Next == group.Of.Operands.Count)
            {
                working.Open.Pop();

                if (group.Of.Trims && working.Text.Length > group.Start && Separates(working.Text[^1]))
                {
                    working.Cut(working.Text.Length - 1);
                }

                Rise(working, group);
                continue;
            }

            // Names a separator ends are parted already.
            if (group.Run is null && working.Text.Length > group.Start && !Separates(working.Text[^1]))
            {
                working.Put("/");
                group.Parted = working.Text.Length;
            }

            Put(working, group.Of.Operands[group.Next++]);
        }

        return working;
    }

    /// <summary>Puts what <paramref name="written"/> comes to after what is written already: a value seen, a value not seen, or a group whose operands are still to be put.</summary>
    private void Put(Working working, ExpressionSyntax? written)
    {
        var expression = CSharpExtractor.Bare(written);

        // A cast leaves a text as it is, and makes another value of any other: (char)47 is a separator, (int)'/' is 47.
        if (expression is CastExpressionSyntax)
        {
            expression = KindOf(expression) == Kind.Text ? Bare(expression) : null;
        }

        if (Seen(working, expression))
        {
            return;
        }

        switch (expression)
        {
            case InterpolatedStringExpressionSyntax interpolated:
                working.Texts.Add(interpolated);
                working.Parts.Add(interpolated);

                foreach (var content in interpolated.Contents)
                {
                    if (content is InterpolatedStringTextSyntax part)
                    {
                        working.Start ??= part.TextToken.SpanStart;
                        working.Put(part.TextToken.ValueText);
                    }
                    else if (content is not InterpolationSyntax { AlignmentClause: null, FormatClause: null } hole || !Seen(working, hole.Expression))
                    {
                        Hide(working, (content as InterpolationSyntax)?.Expression);
                    }
                }

                return;

            case BinaryExpressionSyntax sum when sum.IsKind(SyntaxKind.AddExpression):
                working.Enter(new Making(Added(sum, working.Parts), []), concatenates: true);
                return;

            case InvocationExpressionSyntax invocation when CallOf(invocation) == Call.Concatenates:
                working.Parts.Add(invocation);
                working.Enter(new Making(Operands(invocation.ArgumentList), []), concatenates: true);
                return;
        }

        var apart = working.Open.TryPeek(out var around) && around.Run is { } run && working.Text.Length > run && !Separates(working.Text[^1]);

        if (apart || expression is null || Operation(expression) is not { } operation)
        {
            Hide(working, expression);
            return;
        }

        working.Parts.AddRange(operation.Parts);
        working.Enter(operation);
    }

    /// <summary>
    /// What <paramref name="sum"/> joins, in order, each a value not seen where it is added to others before the first text.
    /// A sum is as deep to its left as it is long, so it is read along that on a loop.
    /// </summary>
    /// <param name="sum">The sum.</param>
    /// <param name="parts">What each sum read along it is put into.</param>
    private List<ExpressionSyntax?> Added(BinaryExpressionSyntax sum, List<SyntaxNode> parts)
    {
        var operands = new List<ExpressionSyntax?>();
        ExpressionSyntax at = sum;

        for (; at is BinaryExpressionSyntax add && add.IsKind(SyntaxKind.AddExpression); at = add.Left)
        {
            parts.Add(add);
            operands.Add(add.Right);
        }

        operands.Add(at);
        operands.Reverse();

        var first = operands.FindIndex(operand => KindOf(operand) == Kind.Text);
        var added = first < 0 ? operands.Count : first > 1 ? first : 0;
        var text = false;

        for (var place = 0; place < added; place++)
        {
            // After a value that may be a text, a separator says it is one.
            if (text && CSharpExtractor.Bare(operands[place]) is { } operand && IsSeparator(operand))
            {
                continue;
            }

            text |= KindOf(operands[place]) == Kind.Any;
            operands[place] = null;
        }

        return operands;
    }

    /// <summary>What <paramref name="written"/> is to a sum it is part of: what its outermost cast to a text or a number says, else what it is past its casts.</summary>
    private Kind KindOf(ExpressionSyntax? written)
    {
        var expression = CSharpExtractor.Bare(written);
        var cast = false;

        for (; expression is CastExpressionSyntax made; expression = CSharpExtractor.Bare(made.Expression))
        {
            var type = made.Type is NullableTypeSyntax nullable ? nullable.ElementType : made.Type;

            if (ClassOf(type) is "string" or "String")
            {
                return Kind.Text;
            }

            if (type is PredefinedTypeSyntax predefined && !predefined.Keyword.IsKind(SyntaxKind.ObjectKeyword))
            {
                return Kind.Number;
            }

            cast = true;
        }

        var kind = expression switch
        {
            BinaryExpressionSyntax sum when sum.IsKind(SyntaxKind.AddExpression) => KindOfSum(sum),
            LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.CharacterLiteralExpression) || literal.IsKind(SyntaxKind.NumericLiteralExpression) => Kind.Number,
            LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression) => Kind.Text,
            InterpolatedStringExpressionSyntax => Kind.Text,
            InvocationExpressionSyntax invocation when CSharpExtractor.NamedBy(invocation) is not null || CallOf(invocation) == Call.Concatenates => Kind.Text,
            { } named when IsSeparatorNamed(named) => Kind.Number,
            { } made when Operation(made) is not null => Kind.Text,
            _ => Kind.Any,
        };

        // A number cast to a type that is none may be anything.
        return cast && kind == Kind.Number ? Kind.Any : kind;
    }

    /// <summary>
    /// What <paramref name="sum"/> is: a text where it joins one, else any value where one of its own may be, else a number.
    /// It and the sums in it are read once, on a list of their own, so one that nests any depth is no call deeper.
    /// </summary>
    private Kind KindOfSum(BinaryExpressionSyntax sum)
    {
        if (_sums.TryGetValue(sum, out var known))
        {
            return known;
        }

        var sums = new List<BinaryExpressionSyntax> { sum };

        for (var at = 0; at < sums.Count; at++)
        {
            Inside(sums[at].Left);
            Inside(sums[at].Right);
        }

        // Each stands before those in it, so what those are is known first from the end.
        for (var at = sums.Count - 1; at >= 0; at--)
        {
            _sums[sums[at]] = (Kind)Math.Max((int)KindOf(sums[at].Left), (int)KindOf(sums[at].Right));
        }

        return _sums[sum];

        void Inside(ExpressionSyntax side)
        {
            if (Bare(side) is BinaryExpressionSyntax inner && inner.IsKind(SyntaxKind.AddExpression) && !_sums.ContainsKey(inner))
            {
                sums.Add(inner);
            }
        }
    }

    /// <summary>Puts <paramref name="expression"/>, where it is one value seen: a string, a character, a whole number, the name a <c>nameof</c> gives, a separator <c>Path</c> names.</summary>
    private bool Seen(Working working, ExpressionSyntax? expression)
    {
        switch (expression)
        {
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression):
                working.Texts.Add(literal);
                working.Parts.Add(literal);
                working.Start ??= literal.Token.SpanStart;
                working.Put(literal.Token.ValueText);
                return true;

            // A whole number's text is its value's, whatever its base and its suffix; any other's is its culture's.
            case LiteralExpressionSyntax { Token.Value: char or int or uint or long or ulong } literal:
                working.Put(literal.Token.ValueText);
                return true;

            case InvocationExpressionSyntax invocation when CSharpExtractor.NamedBy(invocation) is { } name:
                working.Start ??= invocation.ArgumentList.OpenParenToken.SpanStart;
                working.Put(name);
                return true;

            case ExpressionSyntax named when IsSeparatorNamed(named):
                working.Put("/");
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// Puts <paramref name="unseen"/>, a value not seen: where it is the first of the text and a folder of the machine's own
    /// (<see cref="Call.Elsewhere"/>), the whole path begins there.
    /// </summary>
    private void Hide(Working working, ExpressionSyntax? unseen)
    {
        if (working.Text.Length == 0 && CSharpExtractor.Bare(unseen) is { } value
            && (value is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "FullName" } info && info.IsKind(SyntaxKind.SimpleMemberAccessExpression) ? CSharpExtractor.Bare(info.Expression) : value) is InvocationExpressionSyntax called
            && CallOf(called) == Call.Elsewhere)
        {
            working.Elsewhere = true;
        }

        working.Hide();
    }

    /// <summary>
    /// Whether <paramref name="expression"/> is the path a call writes, makes anew or deletes by (<see cref="Call.Writes"/>):
    /// its first argument, or the one named so.
    /// </summary>
    private bool WrittenTo(ExpressionSyntax expression)
        => expression.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax invocation } list }
            && CallOf(invocation) == Call.Writes
            && ReferenceEquals(Given(list, 0, "path"), expression);

    /// <summary>What <paramref name="expression"/> makes a path of; <see langword="null"/> where it makes none.</summary>
    private Making? Operation(ExpressionSyntax expression)
    {
        switch (expression)
        {
            case InvocationExpressionSyntax invocation:
            {
                var arguments = invocation.ArgumentList;

                switch (CallOf(invocation))
                {
                    case Call.Joins:
                        return new Making(Operands(arguments), [invocation]);

                    case Call.Resolves when Given(arguments, 0, "path") is { } path:
                        return Given(arguments, 1, "basePath") is { } basePath
                            ? new Making([basePath, path], [invocation])
                            : new Making([path], [invocation]);

                    case Call.Trims when Given(arguments, 0, "path") is { } path:
                        return new Making([path], [invocation]) { Trims = true };

                    case Call.Rises when Given(arguments, 0, "path") is { } path:
                        return new Making([path], [invocation]) { Levels = 1, Textual = true };
                }

                // Which separator parts its names changes no path.
                if (arguments.Arguments.Count == 2 && IsSeparator(arguments.Arguments[0].Expression) && IsSeparator(arguments.Arguments[1].Expression)
                    && invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Replace" } replaced && replaced.IsKind(SyntaxKind.SimpleMemberAccessExpression))
                {
                    return new Making([replaced.Expression], [invocation]);
                }

                break;
            }

            // The path of a file's or a directory's value, or of the directory a file is in.
            case MemberAccessExpressionSyntax { Name.Identifier.ValueText: "FullName" or "DirectoryName" } access
                when access.IsKind(SyntaxKind.SimpleMemberAccessExpression) && Info(access.Expression) is { } of:
                return of with { Parts = [access, .. of.Parts], Levels = access.Name.Identifier.ValueText == "DirectoryName" ? of.Levels + 1 : of.Levels };
        }

        return Info(expression);
    }

    /// <summary>
    /// What <paramref name="expression"/>, which visibly is a file's or a directory's value, is made of - a
    /// <c>FileInfo</c>, a <c>DirectoryInfo</c>, what <c>Directory</c> answers with one - and as many directories above it as
    /// each <c>Parent</c> and <c>Directory</c> written on it says; <see langword="null"/> where it is no such value. Read
    /// down on a loop, and where it is none each expression on the way known for it, so a chain of any length is read
    /// down once.
    /// </summary>
    private Making? Info(ExpressionSyntax expression)
    {
        var above = new List<SyntaxNode>();

        for (var at = Bare(expression); ;)
        {
            switch (at)
            {
                case MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Parent" or "Directory" } access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression) && !_others.Contains(access):
                    above.Add(access);
                    at = Bare(access.Expression);
                    continue;

                // A file's directory is taken of its path as text; a directory's parent of the directory, whatever ends its path.
                case ObjectCreationExpressionSyntax { ArgumentList.Arguments: { Count: > 0 } given } created when ClassOf(created.Type) is ("FileInfo" or "DirectoryInfo") and var made:
                    return new Making([given[0].Expression], [.. above, created]) { Levels = above.Count, Textual = made == "FileInfo" };

                case InvocationExpressionSyntax invocation when CallOf(invocation) is { } call && call is Call.Makes or Call.MakesParent && Given(invocation.ArgumentList, 0, "path") is { } path:
                    return new Making([path], [.. above, invocation]) { Levels = call == Call.MakesParent ? above.Count + 1 : above.Count, Textual = call == Call.MakesParent };
            }

            _others.UnionWith(above);
            return null;
        }
    }

    /// <summary>What <paramref name="invocation"/> means to a path, by its class and its name; <see langword="null"/> where it means nothing to one.</summary>
    private Call? CallOf(InvocationExpressionSyntax invocation)
    {
        switch (invocation.Expression)
        {
            case MemberAccessExpressionSyntax access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression) && ClassOf(access.Expression) is { } named:
                return Calls.TryGetValue((named, access.Name.Identifier.ValueText), out var call) ? call : null;

            case IdentifierNameSyntax called:
                foreach (var used in _statics)
                {
                    Work.Step();

                    if (Calls.TryGetValue((used, called.Identifier.ValueText), out var meant))
                    {
                        return meant;
                    }
                }

                return null;

            default:
                return null;
        }
    }

    /// <summary>
    /// Whether <paramref name="expression"/> names the member <paramref name="member"/> of the class <paramref name="type"/>:
    /// of a file a compiler binds, the one of documentation id <paramref name="id"/> as the compiler binds it; of one none
    /// binds, by the names it writes.
    /// </summary>
    private bool IsNamed(ExpressionSyntax expression, string type, string member, string id) => expression switch
    {
        MemberAccessExpressionSyntax or IdentifierNameSyntax when model is not null
            => (expression is MemberAccessExpressionSyntax access ? access.Name : (SimpleNameSyntax)expression).Identifier.ValueText == member
                && CSharpLibraries.IdOf(model.GetSymbolInfo(expression).Symbol) == id,
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText == member && access.IsKind(SyntaxKind.SimpleMemberAccessExpression) && ClassOf(access.Expression) == type,
        IdentifierNameSyntax name => name.Identifier.ValueText == member && _statics.Contains(type),
        _ => false,
    };

    /// <summary>Whether <paramref name="expression"/> is a separator of a path: one written out, or one <c>Path</c> names.</summary>
    private bool IsSeparator(ExpressionSyntax expression) => expression is LiteralExpressionSyntax { Token.ValueText: "/" or "\\" } || IsSeparatorNamed(expression);

    /// <summary>Whether <paramref name="expression"/> is a separator <c>Path</c> names.</summary>
    private bool IsSeparatorNamed(ExpressionSyntax expression)
        => IsNamed(expression, "Path", "DirectorySeparatorChar", CSharpLibraries.DirectorySeparator) || IsNamed(expression, "Path", "AltDirectorySeparatorChar", CSharpLibraries.AltDirectorySeparator);

    /// <summary>
    /// The class <paramref name="written"/> names, by its own name, an alias read as what it stands for; <see langword="null"/>
    /// where it names none of <c>System</c>'s or <c>System.IO</c>'s.
    /// </summary>
    private string? ClassOf(ExpressionSyntax? written)
    {
        if (Names(written) is not { } names)
        {
            return null;
        }

        var dot = names.IndexOf('.', StringComparison.Ordinal);

        return !_aliases.TryGetValue(dot < 0 ? names : names[..dot], out var target) ? Own(names)
            : target is null ? null
            : Own(dot < 0 ? target : target + names[dot..]);
    }

    /// <summary>The last of <paramref name="names"/>, where it is the only one or stands in <c>System</c> or <c>System.IO</c>; <see langword="null"/> in any other namespace.</summary>
    private static string? Own(string names)
    {
        var dot = names.LastIndexOf('.');

        return dot < 0 ? names : IsNamespace(names[..dot]) ? names[(dot + 1)..] : null;
    }

    /// <summary>Whether <paramref name="names"/> are a namespace of the classes read here, whole or after one it is in.</summary>
    private static bool IsNamespace(string names) => names is "System" or "System.IO" or "IO";

    /// <summary>
    /// The names <paramref name="written"/> writes, joined by dots, <c>global::</c> left out; <see langword="null"/> where
    /// it is anything else, or more names than any read here has - so a chain of names of any length costs those alone.
    /// </summary>
    private static string? Names(ExpressionSyntax? written)
    {
        var after = string.Empty;

        for (var count = 0; count < MostNames; count++)
        {
            switch (written)
            {
                case IdentifierNameSyntax name:
                    return name.Identifier.ValueText + after;

                case PredefinedTypeSyntax predefined:
                    return predefined.Keyword.ValueText + after;

                case AliasQualifiedNameSyntax aliased:
                    return aliased.Name.Identifier.ValueText + after;

                case QualifiedNameSyntax qualified:
                    after = $".{qualified.Right.Identifier.ValueText}{after}";
                    written = qualified.Left;
                    break;

                case MemberAccessExpressionSyntax access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression):
                    after = $".{access.Name.Identifier.ValueText}{after}";
                    written = access.Expression;
                    break;

                default:
                    return null;
            }
        }

        return null;
    }

    /// <summary>What each alias <paramref name="usings"/> declare stands for (<see cref="_aliases"/>): none where that is nothing read here, as it is no class of its own name.</summary>
    private static Dictionary<string, string?> Aliases(IReadOnlyList<UsingDirectiveSyntax> usings)
    {
        var aliases = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var directive in usings)
        {
            if (directive.Alias is { } alias)
            {
                aliases[alias.Name.Identifier.ValueText] = Names(directive.NamespaceOrType) is { } names && (IsNamespace(names) || (Own(names) is { } own && Classes.Contains(own))) ? names : null;
            }
        }

        return aliases;
    }

    /// <summary>What a call gives the parameter <paramref name="name"/>: by that name, else at <paramref name="place"/>; <see langword="null"/> where it gives nothing.</summary>
    private static ExpressionSyntax? Given(ArgumentListSyntax list, int place, string name)
        => list.Arguments.FirstOrDefault(argument => argument.NameColon?.Name.Identifier.ValueText == name) is { } named ? named.Expression
            : place < list.Arguments.Count && list.Arguments[place].NameColon is null ? list.Arguments[place].Expression
            : null;

    /// <summary>What a call is given to put together, in order: each argument, or where its one argument writes a collection out, each value of that.</summary>
    private static IReadOnlyList<ExpressionSyntax?> Operands(ArgumentListSyntax list)
        => list.Arguments.Count == 1 && Elements(list.Arguments[0].Expression) is { } elements ? elements : [.. list.Arguments.Select(argument => argument.Expression)];

    /// <summary>The values of the collection <paramref name="expression"/> writes out, each it takes from another none; <see langword="null"/> where it writes none.</summary>
    private static List<ExpressionSyntax?>? Elements(ExpressionSyntax expression) => expression switch
    {
        CollectionExpressionSyntax collection => [.. collection.Elements.Select(element => (element as ExpressionElementSyntax)?.Expression)],
        ImplicitArrayCreationExpressionSyntax array => [.. array.Initializer.Expressions],
        ArrayCreationExpressionSyntax { Initializer: { } initializer } => [.. initializer.Expressions],
        _ => null,
    };

    /// <summary><paramref name="expression"/> past what changes nothing of its text - parentheses, null-forgiving marks and casts - on a loop, however many there are.</summary>
    private static ExpressionSyntax? Bare(ExpressionSyntax? expression)
    {
        var bare = CSharpExtractor.Bare(expression);

        while (bare is CastExpressionSyntax cast)
        {
            bare = CSharpExtractor.Bare(cast.Expression);
        }

        return bare;
    }

    /// <summary>
    /// Makes what <paramref name="group"/> put the directory its levels above it, as <see cref="PathText.Up"/> makes one: it
    /// takes away a name for each, up to the first that is not seen whole, which it keeps with all before it, or that
    /// climbs, after which each level left climbs once more, as it does where no name is left. A name is read as it is
    /// taken away, and one that is kept is read once, so a path gone up any number of times costs its length once.
    /// </summary>
    private static void Rise(Working working, Group group)
    {
        var (start, levels) = (group.Start, group.Of.Levels);

        if (levels == 0)
        {
            return;
        }

        var text = working.Text;
        var end = Parted(text, start, text.Length);

        // Read as text, a path its separators end has an empty name after them, which is the first to go.
        if (group.Of.Textual && end < text.Length)
        {
            levels--;
        }

        for (; levels > 0 && end > start; levels--)
        {
            // A name that goes on from where the text is kept to is not seen whole.
            var kept = Math.Max(start, working.Kept);
            var name = kept + text[kept..end].LastIndexOfAny('/', '\\') + 1;

            if (name == kept && kept > start)
            {
                working.Kept = end;
                levels = 0;
                break;
            }

            if (text[name..end] is "." or "..")
            {
                break;
            }

            end = Parted(text, start, name);
        }

        working.Cut(end);

        if (levels > 0)
        {
            working.Put(end > start ? "/" : string.Empty);
            working.Put(PathText.Up(string.Empty, levels));
        }
    }

    /// <summary>Where the names of <paramref name="text"/> from <paramref name="start"/> to <paramref name="end"/> end, without the separators after them.</summary>
    private static int Parted(ReadOnlySpan<char> text, int start, int end)
    {
        while (end > start && Separates(text[end - 1]))
        {
            end--;
        }

        return end;
    }

    /// <summary>Whether <paramref name="character"/> parts the names of a path.</summary>
    private static bool Separates(char character) => character is '/' or '\\';

    /// <summary>What a value is to a sum, in order: a sum is the last of these that a value of it is.</summary>
    private enum Kind
    {
        /// <summary>A number, or a character, which is added as one.</summary>
        Number,

        /// <summary>Any value, a text among them.</summary>
        Any,

        /// <summary>A text, or a value no sum adds - a directory's - so a text is joined to it.</summary>
        Text,
    }

    /// <summary>What a call of the base library's means to a path.</summary>
    private enum Call
    {
        /// <summary>Its arguments, each names of a path.</summary>
        Joins,

        /// <summary>Its arguments, one after another.</summary>
        Concatenates,

        /// <summary>Its first argument, from the directory its second names, where it has one.</summary>
        Resolves,

        /// <summary>Its argument, without a separator that ends it.</summary>
        Trims,

        /// <summary>The directory its argument is in.</summary>
        Rises,

        /// <summary>The directory its argument names, as a value of one.</summary>
        Makes,

        /// <summary>The directory its argument is in, as a value of one.</summary>
        MakesParent,

        /// <summary>The files of a directory, those below its directories among them where an argument says so.</summary>
        ListsFiles,

        /// <summary>The directories of a directory.</summary>
        ListsDirectories,

        /// <summary>A folder of the machine's own - its temporary one, a user's or the system's - which is never the tree.</summary>
        Elsewhere,

        /// <summary>What it writes, makes anew or deletes by the path its first argument names, which it reads nothing of.</summary>
        Writes,
    }

    /// <summary>What an expression makes a path of.</summary>
    /// <param name="Operands">The names it joins, or the one path it keeps, each none where it is a value not seen.</param>
    /// <param name="Parts">The expressions from it to those.</param>
    private sealed record Making(IReadOnlyList<ExpressionSyntax?> Operands, IReadOnlyList<SyntaxNode> Parts)
    {
        /// <summary>How many directories up it goes from what they come to.</summary>
        public int Levels { get; init; }

        /// <summary>Whether the first of those is taken of a path's text: a separator that ends it is all that goes.</summary>
        public bool Textual { get; init; }

        /// <summary>Whether it leaves out a separator that ends what they come to.</summary>
        public bool Trims { get; init; }
    }

    /// <summary>An expression being worked out.</summary>
    private sealed class Working
    {
        private readonly List<char> _text = [];

        /// <summary>Where each value not seen stands in the text.</summary>
        private readonly List<int> _unseen = [];

        /// <summary>What is put so far, each open group's part the end of it, and one character for each value not seen: what it is until more is put or any is cut.</summary>
        public ReadOnlySpan<char> Text => CollectionsMarshal.AsSpan(_text);

        /// <summary>Whether every value put is seen.</summary>
        public bool Whole => _unseen.Count == 0;

        /// <summary>Whether it begins at a folder of the machine's own, which is never the tree (<see cref="Call.Elsewhere"/>).</summary>
        public bool Elsewhere { get; set; }

        /// <summary>
        /// Where the text is kept to: where its last value not seen ends, or where a name that holds one was last found to
        /// end. Nothing before that is cut, and a name that goes on from there holds a value not seen too.
        /// </summary>
        public int Kept { get; set; }

        /// <summary>The groups with operands still to be put, the innermost on top.</summary>
        public Stack<Group> Open { get; } = new();

        /// <summary>The strings it is made of.</summary>
        public List<SyntaxNode> Texts { get; } = [];

        /// <summary>The expressions it is made of, its strings among them.</summary>
        public List<SyntaxNode> Parts { get; } = [];

        /// <summary>Where the first string it is made of begins; none where it holds none, and so no path's text.</summary>
        public int? Start { get; set; }

        /// <summary>Puts <paramref name="text"/>, a value seen.</summary>
        public void Put(ReadOnlySpan<char> text) => _text.AddRange(text);

        /// <summary>Puts a value not seen.</summary>
        public void Hide()
        {
            _unseen.Add(_text.Count);
            _text.Add(PathText.Unseen[0]);
            Kept = _text.Count;
        }

        /// <summary>Takes away all but the first <paramref name="length"/> characters of the text, which hold every value not seen.</summary>
        public void Cut(int length) => _text.RemoveRange(length, _text.Count - length);

        /// <summary>
        /// The text as a path's (<see cref="PathText.Of"/>), in which each value not seen is its mark, and each character of a
        /// value seen that would be read as a mark is a null character, which no path holds.
        /// </summary>
        public string Marked()
        {
            char[] text = [.. _text];

            text.AsSpan().Replace(PathText.Unseen[0], '\0');
            text.AsSpan().Replace(PathText.Here[0], '\0');

            foreach (var at in _unseen)
            {
                text[at] = PathText.Unseen[0];
            }

            return new string(text);
        }

        /// <summary>Opens a group of what <paramref name="making"/> makes a path of where the text ends: each put after the other where it <paramref name="concatenates"/>, else as names of one path.</summary>
        public void Enter(Making making, bool concatenates = false)
            => Open.Push(new Group(_text.Count, making, concatenates ? (Open.TryPeek(out var around) ? around.Run : null) ?? _text.Count : null));
    }

    /// <summary>A part of an expression being worked out whose operands are put in order: a call's, a sum's, or the one a value wraps.</summary>
    /// <param name="start">Where its part of the text begins.</param>
    /// <param name="of">Its operands, and what is made of them once all are put.</param>
    /// <param name="run">Where they are put one after another, where the text they go on begins: its own start, or where that of the group it is in does where that puts its own so too; none where they are names of one path.</param>
    private sealed class Group(int start, Making of, int? run)
    {
        public int Start { get; } = start;

        public Making Of { get; } = of;

        public int? Run { get; } = run;

        /// <summary>How many of its operands are put.</summary>
        public int Next { get; set; }

        /// <summary>Where the text ended once a separator parted the operand put last from those before it; none where none did.</summary>
        public int? Parted { get; set; }
    }
}
