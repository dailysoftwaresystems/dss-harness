using DssHarness.Core.Testing.Shards;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

public sealed partial class ArchitectureTests
{
    /// <summary>The one owner of how clauses that may hold clauses of their own are joined, by its path relative to <c>src</c>.</summary>
    private const string ClausesOwner = @"DssHarness.Core\Output\ReportText.cs";

    /// <summary>The help topics, by their folder relative to <c>src</c>: prose said whole, each of its sentences held by rows of its own.</summary>
    private const string HelpTopicsFolder = @"DssHarness.Core\Help\";

    /// <summary>What stands between clauses that may hold clauses of their own, as its owner joins them (<c>ReportText.Clauses</c>).</summary>
    private const string ClausesApart = "; and ";

    /// <summary>
    /// Clauses one after another are joined by their one owner (<c>ReportText.Clauses</c>, <c>ReportText.ClauseAfter</c>),
    /// never by a site spelling the separator: no string of the tool's begins or ends with it - a message joined to a clause
    /// after it (<c>$"{a}; and {b}"</c>), a clause handed on to be put after another's words (<c>$"; and {why}"</c>) - nor is
    /// the separator itself, but the one declaration of it in the owner's own file (<c>ClausesApart</c>), whose every join
    /// goes through it. A string that says it inside its own words says a sentence, not a join; and the help topics, prose
    /// said whole and wrapped across strings, each sentence held by rows of its own, are read by their own rows. Read from
    /// every source of the tool as the compiler's parser reads it.
    /// </summary>
    [Fact]
    public void ClausesOneAfterAnother_AreJoinedByTheirOneOwnerAlone()
    {
        var spelt = SourcesUnderSrc()
            .Where(source => !source.Relative.StartsWith(HelpTopicsFolder, StringComparison.Ordinal))
            .SelectMany(source => CSharpSyntaxTree.ParseText(string.Join('\n', source.Lines)).GetRoot(TestContext.Current.CancellationToken)
                .DescendantTokens()
                .Where(token => token.IsKind(SyntaxKind.StringLiteralToken)
                    || token.IsKind(SyntaxKind.InterpolatedStringTextToken)
                    || token.IsKind(SyntaxKind.SingleLineRawStringLiteralToken)
                    || token.IsKind(SyntaxKind.MultiLineRawStringLiteralToken))
                .Where(token => token.ValueText.StartsWith(ClausesApart, StringComparison.Ordinal)
                    || token.ValueText.EndsWith(ClausesApart, StringComparison.Ordinal))
                .Select(token => string.Equals(source.Relative, ClausesOwner, StringComparison.Ordinal) && Declares(token)
                    ? $"{source.Relative}: the separator's declaration, '{token.ValueText}'"
                    : $"{source.Relative}:{token.GetLocation().GetLineSpan().StartLinePosition.Line + 1}"))
            .ToList();

        // The owner's declaration of the separator is the one string holding it at an end, so a site that spells it - the
        // owner's own among them - is the only way this row goes red.
        Assert.Equal([$"{ClausesOwner}: the separator's declaration, '{ClausesApart}'"], spelt);

        // Whether the string is the value the separator's constant is declared with.
        static bool Declares(SyntaxToken token)
            => token.Parent?.Parent?.Parent is VariableDeclaratorSyntax { Identifier.ValueText: "ClausesApart" };
    }

    /// <summary>
    /// The options by which a test application of Microsoft.Testing.Platform reads a file are named in one list
    /// (<see cref="DotnetOptions.FileNames"/>), which what the build's targets file says, what a record is read by and what a
    /// command line is held to are all made from: no other string of the .NET runners' own names one, so one added there is
    /// read by each. Red where one spells a name of its own, which the next option added would leave behind. The other strings
    /// found are other runners' options and a record's own names, listed with why.
    /// </summary>
    [Fact]
    public void AnOptionThatNamesAFileATestApplicationReads_IsNamedByItsOneOwner()
    {
        var dotnets = new[] { @"DssHarness.Core\Build\", @"DssHarness.Core\Testing\" };
        var spelt = SourcesUnderSrc()
            .Where(source => dotnets.Any(folder => source.Relative.StartsWith(folder, StringComparison.Ordinal)))
            .SelectMany(source => CSharpSyntaxTree.ParseText(string.Join('\n', source.Lines)).GetRoot(TestContext.Current.CancellationToken)
                .DescendantTokens()
                .Where(token => token.IsKind(SyntaxKind.StringLiteralToken) || token.IsKind(SyntaxKind.InterpolatedStringTextToken)
                    || token.IsKind(SyntaxKind.SingleLineRawStringLiteralToken) || token.IsKind(SyntaxKind.MultiLineRawStringLiteralToken))
                .Where(token => DotnetOptions.FileNames.Any(name => token.ValueText == name || token.ValueText.Contains($"--{name}", StringComparison.Ordinal)
                    || token.ValueText.Contains($"{name}|", StringComparison.Ordinal) || token.ValueText.Contains($"|{name}", StringComparison.Ordinal)))
                .Select(_ => Path.GetFileName(source.Relative.Replace('\\', '/'))))
            .GroupBy(file => file, StringComparer.Ordinal)
            .Select(file => (file.Key, file.Count()))
            .Order();

        Assert.Equal(
            [
                ("CypressShards.cs", 3), // Cypress's own --config-file
                ("DotnetOptions.cs", 2), // the owner: each name once
                ("MSBuildWitness.cs", 3), // a record's line of the run settings, written and read, and the --settings of dotnet test itself
                ("PytestShards.cs", 2), // pytest's own --config-file
                ("VstestAssembly.cs", 1), // that line, as VSTest's own record holds it
                ("VstestShards.cs", 1), // the --settings of dotnet test itself, as a refusal advises it
            ],
            spelt);
    }

    /// <summary>
    /// The separator of clauses one after another is never put together of two strings outside its owner either: no string
    /// put after another ends with its start where that other begins with its rest - added (<c>"a;" + " and b"</c>), or
    /// one argument of <c>string.Concat</c> after another - and no list joined by a string ending with its start holds,
    /// beside what it already holds, a string beginning with its rest: one handed to it in the member that joins it
    /// (<c>problems.Add($"and {why}")</c>, <c>Insert</c>, or an element of what <c>AddRange</c> is given beside
    /// <c>string.Join("; ", problems)</c>), an element after the first of a collection the join is given - a collection
    /// expression, an array or an object made with its items, as <c>AddRange</c>'s is read - or an argument after the first
    /// of a join given its items one by one - each a clause joined behind the separator by hand, which
    /// <see cref="ClausesOneAfterAnother_AreJoinedByTheirOneOwnerAlone"/> sees in no one string. A string's text is read as
    /// written, a constant's - a field's or a local's, named alone or through its type - as it is declared in the same
    /// file, and each arm of a conditional for what it may be; a separator a value made at run time brings is neither
    /// row's to see. Read as that row reads, the help topics left to their own rows; each file walked once, every member's
    /// joins held to what that member hands its lists, so the row's work grows with the source alone.
    /// </summary>
    [Fact]
    public void ASeparatorOfClausesSplitAcrossTwoStrings_IsSpeltNowhere()
    {
        var split = SourcesUnderSrc()
            .Where(source => !source.Relative.StartsWith(HelpTopicsFolder, StringComparison.Ordinal))
            .SelectMany(source =>
            {
                var root = CSharpSyntaxTree.ParseText(string.Join('\n', source.Lines)).GetRoot(TestContext.Current.CancellationToken);
                var walker = new SplitSeparators(root);
                walker.Visit(root);
                return walker.Found.Select(node => $"{source.Relative}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}");
            })
            .ToList();

        Assert.Empty(split);
    }

    /// <summary>
    /// The split-separator row's work grows with the source alone: a member that hands its list N clauses and joins it N
    /// times takes steps in proportion to N, each text reduced once to the places the separator may be split at and each
    /// join tested against what its list was handed by one intersection - never each join against each clause handed.
    /// Red where the walk's work grows as the joins times the clauses.
    /// </summary>
    [Fact]
    public void ASeparatorOfClausesSplitAcrossTwoStrings_IsLookedForInWorkLinearInTheSource()
    {
        static long StepsOf(int clauses)
        {
            var body = string.Concat(Enumerable.Range(0, clauses).Select(at => $"problems.Add(\"clause {at}\"); string.Join(\"; \", problems);\n"));
            var root = CSharpSyntaxTree.ParseText($"class C {{ void M(System.Collections.Generic.List<string> problems) {{\n{body}}} }}\n").GetRoot(TestContext.Current.CancellationToken);
            var walker = new SplitSeparators(root);
            var steps = DssHarness.Core.Work.Counted(() => walker.Visit(root));

            Assert.Empty(walker.Found);
            return steps;
        }

        var small = StepsOf(500);

        Assert.Equal((3 * 500L, 2 * small, 4 * small), (small, StepsOf(1000), StepsOf(2000)));
    }

    /// <summary>
    /// A constant read on the way of a cycle of constants - two types each declaring one under a name the other's names -
    /// may end the separator wherever any constant of its cycle may, whichever of them is read first: what it was worked out
    /// to be while the cycle was cut short at the constant being read is never kept as all it may be. Red where the
    /// constant read partway is kept as its own, and a site that puts it before the separator's rest is not found.
    /// </summary>
    [Fact]
    public void AConstantReadOnTheWayOfACycle_MayEndWhereverItsCycleMay_WhicheverIsReadFirst()
    {
        var root = CSharpSyntaxTree.ParseText("""
            class One { const string Q = flag ? P : "a;"; void M() { var first = Q + "x"; var site = P + " and c"; } }
            class Two { const string P = flag ? Q : "b"; }
            """, cancellationToken: TestContext.Current.CancellationToken).GetRoot(TestContext.Current.CancellationToken);
        var walker = new SplitSeparators(root);

        walker.Visit(root);

        // The premise: Q is read first, by the first sum, and P on its way; P may be Q, which may end with the separator's start.
        Assert.Equal(["P + \" and c\""], walker.Found.Select(node => node.ToString()));
    }

    /// <summary>
    /// One file's sites that put the separator of clauses together of two strings
    /// (<see cref="ASeparatorOfClausesSplitAcrossTwoStrings_IsSpeltNowhere"/>), each node visited once: every member's joins
    /// are held, as the member ends, to the strings that member hands the lists they join. Each text is reduced once to the
    /// places the separator may be split at - where it may end with the separator's start, or begin with its rest - a step
    /// each (<see cref="Mask"/>), a constant's once a direction, each list's handed clauses to one such set, so each join is
    /// one intersection: the work grows with the source alone.
    /// </summary>
    private sealed class SplitSeparators : CSharpSyntaxWalker
    {
        /// <summary>Each string constant of the file, by its name, with what it is declared as: a name two types declare is either.</summary>
        private readonly Dictionary<string, List<ExpressionSyntax>> _constants = new(StringComparer.Ordinal);

        /// <summary>The places each constant may end (true) or begin the separator split at (<see cref="Mask"/>), read once a direction.</summary>
        private readonly Dictionary<(string Name, bool Last), int> _read = [];

        /// <summary>
        /// What each member being walked hands its lists - the places the clauses handed to each may begin the separator split
        /// at, by the list's name - and the joins it makes, each with the places its separator may end it at, innermost last.
        /// </summary>
        private readonly Stack<(Dictionary<string, int> Handed, List<(InvocationExpressionSyntax Join, int Apart, string List)> Joins)> _members = new();

        /// <summary>Reads the file's constants, one walk, before its sites are looked at.</summary>
        /// <param name="root">The file's root.</param>
        public SplitSeparators(SyntaxNode root)
        {
            foreach (var declarator in root.DescendantNodes().OfType<VariableDeclaratorSyntax>())
            {
                var modifiers = declarator.Parent?.Parent switch
                {
                    FieldDeclarationSyntax field => field.Modifiers,
                    LocalDeclarationStatementSyntax local => local.Modifiers,
                    _ => default,
                };

                if (declarator.Initializer is { } initializer && modifiers.Any(SyntaxKind.ConstKeyword))
                {
                    if (!_constants.TryGetValue(declarator.Identifier.ValueText, out var values))
                    {
                        _constants[declarator.Identifier.ValueText] = values = [];
                    }

                    values.Add(initializer.Value);
                }
            }
        }

        /// <summary>Each site found, in the order the walk met it.</summary>
        public List<SyntaxNode> Found { get; } = [];

        /// <inheritdoc/>
        public override void DefaultVisit(SyntaxNode node)
        {
            if (node is not MemberDeclarationSyntax)
            {
                base.DefaultVisit(node);
                return;
            }

            _members.Push((new Dictionary<string, int>(StringComparer.Ordinal), []));
            base.DefaultVisit(node);
            var (handed, joins) = _members.Pop();

            foreach (var (join, apart, list) in joins)
            {
                DssHarness.Core.Work.Step();

                if ((apart & handed.GetValueOrDefault(list)) != 0)
                {
                    Found.Add(join);
                }
            }
        }

        /// <inheritdoc/>
        public override void VisitBinaryExpression(BinaryExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.AddExpression) && (Edges(node.Left, last: true) & Edges(node.Right, last: false)) != 0)
            {
                Found.Add(node);
            }

            base.VisitBinaryExpression(node);
        }

        /// <inheritdoc/>
        public override void VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            var arguments = node.ArgumentList.Arguments;

            switch (node.Expression)
            {
                case MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Concat", Expression: var type } when OfString(type):
                    if (Enumerable.Range(1, Math.Max(arguments.Count - 1, 0)).Any(at => (Edges(arguments[at - 1].Expression, last: true) & Edges(arguments[at].Expression, last: false)) != 0))
                    {
                        Found.Add(node);
                    }

                    break;

                case MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Join", Expression: var type } when OfString(type) && arguments.Count > 1:
                    var apart = Edges(arguments[0].Expression, last: true);
                    var after = arguments.Count > 2
                        ? arguments.Skip(2).Select(argument => argument.Expression)
                        : Written(arguments[1].Expression).Where(element => element.At > 0).Select(element => element.Expression);

                    if ((apart & Starts(after)) != 0)
                    {
                        Found.Add(node);
                    }
                    else if (arguments.Count == 2 && arguments[1].Expression is IdentifierNameSyntax list && _members.TryPeek(out var member))
                    {
                        member.Joins.Add((node, apart, list.Identifier.ValueText));
                    }

                    break;

                case MemberAccessExpressionSyntax { Name.Identifier.ValueText: ("Add" or "Insert" or "AddRange") and var name, Expression: IdentifierNameSyntax to }
                    when arguments.Count > 0 && _members.TryPeek(out var handing):
                    var handed = string.Equals(name, "AddRange", StringComparison.Ordinal) ? Written(arguments[^1].Expression).Select(element => element.Expression) : [arguments[^1].Expression];
                    handing.Handed[to.Identifier.ValueText] = handing.Handed.GetValueOrDefault(to.Identifier.ValueText) | Starts(handed);
                    break;
            }

            base.VisitInvocationExpression(node);
        }

        /// <summary>Whether <paramref name="type"/> names the string type, by its keyword or its name.</summary>
        private static bool OfString(ExpressionSyntax type)
            => type is PredefinedTypeSyntax predefined ? predefined.Keyword.IsKind(SyntaxKind.StringKeyword) : type is IdentifierNameSyntax { Identifier.ValueText: "String" };

        /// <summary>
        /// The one reader of a collection written out: each element it holds but a spread's, with its place among all it holds -
        /// a spread's place counted - so an element after the first is told whatever stands before it. A collection
        /// expression, an array made with its items, or an object made with its initializer's; none where it is no collection
        /// written out.
        /// </summary>
        private static IEnumerable<(int At, ExpressionSyntax Expression)> Written(ExpressionSyntax collection) => collection switch
        {
            CollectionExpressionSyntax expression => expression.Elements
                .Select((element, at) => (At: at, Element: element as ExpressionElementSyntax))
                .Where(element => element.Element is not null)
                .Select(element => (element.At, element.Element!.Expression)),
            ImplicitArrayCreationExpressionSyntax implicitArray => Placed(implicitArray.Initializer),
            ArrayCreationExpressionSyntax { Initializer: { } initializer } => Placed(initializer),
            BaseObjectCreationExpressionSyntax { Initializer: { } initializer } => Placed(initializer),
            _ => [],
        };

        /// <summary>Each expression of <paramref name="initializer"/>, with its place.</summary>
        private static IEnumerable<(int At, ExpressionSyntax Expression)> Placed(InitializerExpressionSyntax initializer)
            => initializer.Expressions.Select((expression, at) => (at, expression));

        /// <summary>The places any of <paramref name="clauses"/> may begin the separator split at (<see cref="Mask"/>), as one set.</summary>
        private int Starts(IEnumerable<ExpressionSyntax> clauses) => clauses.Aggregate(0, (places, clause) => places | Edges(clause, last: false));

        /// <summary>
        /// The places <paramref name="text"/> may end the separator split at (<paramref name="last"/>) - its end the separator's
        /// start up to the place - or begin it - its start the separator's rest from the place - as a set of bits, the place
        /// one to one short of the separator's length, a step: one text read against the separator once, so two texts split it
        /// where their sets meet.
        /// </summary>
        private static int Mask(string text, bool last)
        {
            DssHarness.Core.Work.Step();
            var places = 0;

            for (var at = 1; at < ClausesApart.Length; at++)
            {
                if (last ? text.EndsWith(ClausesApart[..at], StringComparison.Ordinal) : text.StartsWith(ClausesApart[at..], StringComparison.Ordinal))
                {
                    places |= 1 << (at - 1);
                }
            }

            return places;
        }

        /// <summary>
        /// The places a string expression may end (last) or begin the separator split at (<see cref="Mask"/>), as written: a
        /// constant's as it is declared in the file, each arm of a conditional's; none where a value made at run time stands there.
        /// </summary>
        private int Edges(ExpressionSyntax expression, bool last) => Edges(expression, last, new ConstantsRead());

        /// <summary>
        /// The places <paramref name="expression"/> may end or begin the separator split at: a constant's read once a direction
        /// and kept. A constant met again on its own way - a cycle of constants naming each other, which only names two types
        /// declare alike can make - adds nothing more there, and what the constants of its cycle may be is kept for each of them
        /// only once the cycle's first is read whole (<see cref="ConstantsRead"/>), every one of them the places of all: one
        /// worked out partway, while the cycle was cut short at a name being read, is never kept as its own.
        /// </summary>
        private int Edges(ExpressionSyntax expression, bool last, ConstantsRead reading)
        {
            switch (expression)
            {
                case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression) || literal.IsKind(SyntaxKind.CharacterLiteralExpression):
                    return Mask(literal.Token.ValueText, last);
                case InterpolatedStringExpressionSyntax interpolated:
                    return (last ? interpolated.Contents.LastOrDefault() : interpolated.Contents.FirstOrDefault()) is InterpolatedStringTextSyntax text ? Mask(text.TextToken.ValueText, last) : 0;
                case BinaryExpressionSyntax sum when sum.IsKind(SyntaxKind.AddExpression):
                    return Edges(last ? sum.Right : sum.Left, last, reading);
                case ParenthesizedExpressionSyntax parenthesized:
                    return Edges(parenthesized.Expression, last, reading);
                case ConditionalExpressionSyntax conditional:
                    return Edges(conditional.WhenTrue, last, reading) | Edges(conditional.WhenFalse, last, reading);
                case IdentifierNameSyntax or MemberAccessExpressionSyntax:
                    var name = expression is MemberAccessExpressionSyntax access ? access.Name.Identifier.ValueText : ((IdentifierNameSyntax)expression).Identifier.ValueText;

                    if (_read.TryGetValue((name, last), out var read))
                    {
                        return read;
                    }

                    if (!_constants.TryGetValue(name, out var values) || reading.MetAgain(name))
                    {
                        return 0;
                    }

                    reading.Open(name);
                    read = values.Aggregate(0, (places, value) => places | Edges(value, last, reading));

                    foreach (var member in reading.Close(name))
                    {
                        _read[(member, last)] = read;
                    }

                    return read;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// The constants one read of an expression is reading, in one direction - the cycles among them found as they are met,
        /// each constant once (Tarjan's strongly connected components): each open constant with the order it was opened in and
        /// the earliest open constant its reading met again; the constants opened and not yet kept, in that order; and the
        /// constant being read now, innermost last. A cycle's first constant, read whole, closes every constant opened after
        /// it and not yet kept: those are its cycle, whose places are the first's - each of theirs flowed into it as it was read.
        /// </summary>
        private sealed class ConstantsRead
        {
            private readonly Dictionary<string, (int Opened, int Earliest)> _open = new(StringComparer.Ordinal);
            private readonly Stack<string> _unkept = new();
            private readonly Stack<string> _reading = new();
            private int _opened;

            /// <summary>
            /// Whether <paramref name="name"/> is open - met again on its own way - the constant being read now then reaching
            /// back to it, so neither is kept before the one opened first is read whole.
            /// </summary>
            public bool MetAgain(string name)
            {
                if (!_open.TryGetValue(name, out var met))
                {
                    return false;
                }

                var now = _reading.Peek();
                _open[now] = (_open[now].Opened, Math.Min(_open[now].Earliest, met.Opened));
                return true;
            }

            /// <summary>Opens <paramref name="name"/>, as its reading begins.</summary>
            public void Open(string name)
            {
                _open[name] = (_opened, _opened);
                _opened++;
                _unkept.Push(name);
                _reading.Push(name);
            }

            /// <summary>
            /// Closes <paramref name="name"/>, read whole: where it is its cycle's first, the constants of its cycle, to be kept
            /// with its places; none where it reached back to one opened before it, which is read further.
            /// </summary>
            public IReadOnlyList<string> Close(string name)
            {
                _reading.Pop();
                var (opened, earliest) = _open[name];

                if (earliest < opened)
                {
                    var reader = _reading.Peek();
                    _open[reader] = (_open[reader].Opened, Math.Min(_open[reader].Earliest, earliest));
                    return [];
                }

                List<string> cycle = [];
                string member;

                do
                {
                    member = _unkept.Pop();
                    _open.Remove(member);
                    cycle.Add(member);
                }
                while (!string.Equals(member, name, StringComparison.Ordinal));

                return cycle;
            }
        }
    }
}
