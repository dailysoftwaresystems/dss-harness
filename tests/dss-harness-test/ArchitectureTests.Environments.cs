using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

public sealed partial class ArchitectureTests
{
    /// <summary>The one owner of how an environment's names compare, by its path relative to <c>src</c>.</summary>
    private const string EnvironmentType = @"DssHarness.Core\Platform\EnvironmentVariables.cs";

    /// <summary>A comparison in any case: a <c>StringComparer</c> or <c>StringComparison</c> ignoring case, however spelt.</summary>
    private static readonly Regex InAnyCase = new(
        @"\bString(Comparer|Comparison)\s*\.\s*\w*IgnoreCase\b",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture);

    /// <summary>An identifier, a keyword alike.</summary>
    private static readonly Regex AnIdentifier = new(@"[A-Za-z_][A-Za-z0-9_]*", RegexOptions.CultureInvariant);

    /// <summary>The words of an identifier, as its letter case and digits part them.</summary>
    private static readonly Regex IdentifierWord = new(@"[A-Z]+(?=[A-Z][a-z])|[A-Z]?[a-z]+|[A-Z]+|[0-9]+", RegexOptions.CultureInvariant);

    /// <summary>
    /// How an environment's names compare has one owner, the environment type (<c>EnvironmentVariables</c>): no comparison
    /// in any case is spelt outside it over an environment - a <c>StringComparer</c> or <c>StringComparison</c> ignoring case
    /// in a statement that names one, an identifier whose last word is <c>env</c> or <c>environment</c> (a developer
    /// environment's aside, which names a set-up, not variables). A reader of an environment takes the type, which compares
    /// its names itself, or the type's own rule (<c>ConfiguredNames</c>, <c>ConfiguredComparison</c>, <c>NamesOn</c>); a copy
    /// of one made with a comparer of its own, which once lost the rule for the one written as the copy's, is refused here
    /// alike. Read from every source of the tool as the compiler's parser reads it, its comments, literals and directives
    /// aside, each statement taken from the line after the last one that ends a statement or a block's brace before it, to
    /// the first such line from its own. And none is found by what it compares (<see cref="NamesCompared"/>), however its
    /// statement names it: a set-up command's variables compared by a helper over two maps, the key slot's names asked
    /// through a parameter, were each spelt where no word of theirs named an environment - nor is a name folded to one case
    /// by hand, found by what it folds alike: a developer environment's capture once keyed its variables so.
    /// </summary>
    [Fact]
    public void NoComparisonOfAnEnvironmentsNames_IsSpeltOutsideItsType()
    {
        var spelt = new List<string>();

        foreach (var (relative, lines) in SourcesUnderSrc())
        {
            if (string.Equals(relative, EnvironmentType, StringComparison.Ordinal))
            {
                continue;
            }

            var code = CodeLines(string.Join('\n', lines));

            for (var i = 0; i < code.Length; i++)
            {
                if (!InAnyCase.IsMatch(code[i]))
                {
                    continue;
                }

                var first = i;

                while (first > 0 && !EndsAStatement(code[first - 1]))
                {
                    first--;
                }

                var last = i;

                while (last + 1 < code.Length && !EndsAStatement(code[last]))
                {
                    last++;
                }

                var named = code[first..(last + 1)]
                    .SelectMany(line => AnIdentifier.Matches(line))
                    .Select(match => match.Value)
                    .Where(NamesAnEnvironment)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)
                    .ToList();

                if (named.Count > 0)
                {
                    spelt.Add($"{relative}:{i + 1}: {string.Join(", ", named)}");
                }
            }
        }

        spelt.AddRange(EnvironmentNamesComparedInAnyCase(
            ToolCompiled.Value,
            tree => Path.IsPathFullyQualified(tree.FilePath)
                && Path.GetRelativePath(Src(), tree.FilePath).Replace('/', '\\') is var relative
                && !string.Equals(relative, EnvironmentType, StringComparison.Ordinal)
                    ? relative
                    : null));

        Assert.Empty(spelt);
        Assert.Contains(
            Prose.Words(
                "One type holds that rule, `EnvironmentVariables`: every environment the configuration declares, the host agent's "
                + "requests carry and a leg, a step, a test command or a set-up command is given is one of it"),
            Prose.Words(Prose.Document("docs", "architecture.md")),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words("found by the names its statement holds and by what it compares"),
            Prose.Words(Prose.Document("docs", "architecture.md")),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The lines of <paramref name="text"/> as code alone: each token the compiler's parser reads kept at its place, and
    /// everything else - comments, directives, string and character literals, an interpolation's braces - blanked, every
    /// line kept where it stands.
    /// </summary>
    /// <param name="text">A source file's text, its lines parted by <c>\n</c>.</param>
    private static string[] CodeLines(string text)
    {
        var code = text.Select(character => character == '\n' ? '\n' : ' ').ToArray();
        var root = CSharpSyntaxTree.ParseText(text).GetRoot(TestContext.Current.CancellationToken);

        foreach (var token in root.DescendantTokens())
        {
            if (IsCode(token))
            {
                token.Text.CopyTo(0, code, token.SpanStart, token.Text.Length);
            }
        }

        return new string(code).Split('\n');
    }

    /// <summary>Whether <paramref name="token"/> is code: no literal's text, nor an interpolation's brace.</summary>
    /// <param name="token">A token the parser read.</param>
    private static bool IsCode(SyntaxToken token)
    {
        var kind = token.Kind();
        var name = kind.ToString();

        return !(name.Contains("String", StringComparison.Ordinal) && name.EndsWith("Token", StringComparison.Ordinal))
            && kind != SyntaxKind.CharacterLiteralToken
            && !(token.Parent is InterpolationSyntax && (kind == SyntaxKind.OpenBraceToken || kind == SyntaxKind.CloseBraceToken));
    }

    /// <summary>Whether a line of code ends a statement or a block's brace, or holds none.</summary>
    /// <param name="line">A line of code (<see cref="CodeLines"/>).</param>
    private static bool EndsAStatement(string line)
    {
        var trimmed = line.TrimEnd();

        return trimmed.Length == 0 || trimmed[^1] is ';' or '{' or '}';
    }

    /// <summary>
    /// Whether <paramref name="identifier"/> names an environment: its last word is <c>env</c> or <c>environment</c>, in any
    /// case, and not a developer environment's.
    /// </summary>
    /// <param name="identifier">An identifier.</param>
    private static bool NamesAnEnvironment(string identifier)
    {
        var words = IdentifierWord.Matches(identifier).Select(match => match.Value.ToUpperInvariant()).ToList();

        return words.Count > 0
            && words[^1] is "ENV" or "ENVIRONMENT"
            && !(words.Count > 1 && words[^2] == "DEVELOPER");
    }

    /// <summary>
    /// What holds an environment's names besides the type, each by its type and its member: a process's whole environment as
    /// a start gives it, as a phase layers one, as the harness's own are set over one and as this process holds its own; the
    /// names the agents' key slot declares, and the one an agent's model entry reads its key by; and the names of a runner's
    /// value directories, plain and secret, which a step is handed in its environment.
    /// </summary>
    private static readonly (string Type, string Member)[] EnvironmentSources =
    [
        ("DssHarness.Core.Processes.ProcessRunner", "Sees"),
        ("DssHarness.Core.Processes.IProcessRunner", "Sees"),
        ("DssHarness.Core.Execution.PhaseRunner", "Sees"),
        ("DssHarness.Core.SetUps.LegSetUps", "Sees"),
        ("DssHarness.Core.Execution.PhaseEnvironment", "Layered"),
        ("DssHarness.Core.Execution.PhaseEnvironment", "WithOwn"),
        ("DssHarness.Core.Platform.EnvironmentVariables", "Started"),
        ("DssHarness.Core.Agents.AgentModelEntry", "Key"),
        ("DssHarness.Core.Runners.ActionValues", "Values"),
        ("DssHarness.Core.Runners.ActionValues", "SecretNames"),
        ("DssHarness.Core.Secrets.AgentSlotPresent", "Names"),
        ("DssHarness.Core.Secrets.AgentSlotPresent", "Origins"),
        ("System.Environment", "GetEnvironmentVariables"),
        ("System.Diagnostics.ProcessStartInfo", "Environment"),
    ];

    /// <summary>The tool's sources read as its build reads them: the newest language, its implicit usings.</summary>
    private static readonly CSharpParseOptions AsBuilt = new(LanguageVersion.Preview);

    /// <summary>
    /// A comparison of an environment's names is found by what it compares, wherever that comes from: an environment's own
    /// names; a method's parameter that a caller hands one, read through a lambda over it; a member that holds names of
    /// variables, through a parameter; a map an environment's names are written to one by one; a runner's value directories'
    /// names; a pattern's variable that names an agent model entry's key, which a cache asks - and never an environment's
    /// values, nor what holds no variable's name. A name folded to one case by hand is found alike, and a word that is no
    /// variable's is not. Read of a source compiled against the tool as it is built.
    /// </summary>
    [Fact]
    public void AComparisonOfAnEnvironmentsNames_IsFound_ByWhatItCompares()
    {
        string[] lines =
        [
            "namespace Control;",
            "using DssHarness.Core.Agents;",
            "using DssHarness.Core.Execution;",
            "using DssHarness.Core.Platform;",
            "using DssHarness.Core.Runners;",
            "using DssHarness.Core.Secrets;",
            "public static class Shapes",
            "{",
            "    public static bool Typed(EnvironmentVariables env) => env.Keys.Contains(\"a\", StringComparer.OrdinalIgnoreCase); // found",
            "    public static bool Through(EnvironmentVariables env) => Same(env, env);",
            "    private static bool Same(IReadOnlyDictionary<string, string> one, IReadOnlyDictionary<string, string> other)",
            "        => one.All(pair => other.Any(given => string.Equals(given.Key, pair.Key, StringComparison.OrdinalIgnoreCase))); // found",
            "    public static bool Slot(AgentSlotPresent slot) => Held(slot.Names, \"a\");",
            "    private static bool Held(IReadOnlyCollection<string> held, string name) => held.Contains(name, StringComparer.OrdinalIgnoreCase); // found",
            "    public static int Copied(EnvironmentVariables env)",
            "    {",
            "        var copy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // found",
            "        foreach (var (name, value) in env)",
            "        {",
            "            copy[name] = value;",
            "        }",
            string.Empty,
            "        return copy.Count;",
            "    }",
            "    public static bool Valued(EnvironmentVariables env) => env.Values.Contains(\"a\", StringComparer.OrdinalIgnoreCase)",
            "        || env.Any(pair => string.Equals(pair.Value, \"a\", StringComparison.OrdinalIgnoreCase));",
            "    public static bool Worded(IReadOnlyList<string> words) => words.Contains(\"a\", StringComparer.OrdinalIgnoreCase);",
            "    public static bool Directory(ActionValues values, string name) => values.Values.Keys.Any(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase)); // found",
            "    public static bool Secret(ActionValues values) => values.SecretNames.Contains(\"a\", StringComparer.OrdinalIgnoreCase); // found",
            "    public static bool Own() => PhaseEnvironment.WithOwn([]).Keys.Contains(\"a\", StringComparer.OrdinalIgnoreCase); // found",
            "    public static bool Patterned(AgentModelEntry entry)",
            "    {",
            "        var held = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // found",
            "        return entry.Key is not { Length: > 0 } key || held.ContainsKey(key);",
            "    }",
            "    public static string Folded(EnvironmentVariables env) => string.Join(\",\", env.Select(pair => pair.Key.ToUpperInvariant())); // found",
            "    public static string Spoken(IReadOnlyList<string> words) => words[0].ToUpperInvariant() + string.Concat(words.Select(word => word.ToLowerInvariant()));",
            "}",
        ];
        var compilation = Compiled(
            [CSharpSyntaxTree.ParseText(string.Join('\n', lines), AsBuilt, "Control.cs", cancellationToken: TestContext.Current.CancellationToken)],
            typeof(DssHarness.Core.Platform.EnvironmentVariables).Assembly.Location);

        Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        Assert.Equal(
            lines.Select((line, at) => (Line: line, At: at + 1)).Where(line => line.Line.EndsWith("// found", StringComparison.Ordinal)).Select(line => $"Control.cs:{line.At}"),
            EnvironmentNamesComparedInAnyCase(compilation, tree => tree.FilePath));
        Assert.All(EnvironmentSources, source => Assert.NotEmpty(
            (typeof(DssHarness.Core.Platform.EnvironmentVariables).Assembly.GetType(source.Type)
                ?? typeof(Environment).Assembly.GetType(source.Type)
                ?? typeof(System.Diagnostics.ProcessStartInfo).Assembly.GetType(source.Type))!
            .GetMember(source.Member, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static)));
    }

    /// <summary>The tool's own sources, those under <c>src</c> its projects build, compiled as one against what it is built with.</summary>
    private static CSharpCompilation SourcesCompiled()
        => Compiled(
            Directory.EnumerateFiles(Src(), "*.cs", SearchOption.AllDirectories)
                .Where(path => !Path.GetRelativePath(Src(), path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "obj" or "bin"))
                .Order(StringComparer.Ordinal)
                .Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path), AsBuilt, path, cancellationToken: TestContext.Current.CancellationToken)),
            also: null);

    /// <summary>
    /// <paramref name="trees"/> compiled as one, with the implicit usings the tool's projects have, against the assemblies
    /// this test runs with but the tool's own and the test's, and <paramref name="also"/> where it is given.
    /// </summary>
    /// <param name="trees">The sources.</param>
    /// <param name="also">An assembly more to compile against, by its path; <see langword="null"/> for none.</param>
    private static CSharpCompilation Compiled(IEnumerable<SyntaxTree> trees, string? also)
    {
        string[] own = ["DssHarness.Core.dll", "DssHarness.CSharp.dll", "dssharness.dll", "dss-harness-test.dll"];
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => !own.Contains(Path.GetFileName(path), StringComparer.Ordinal))
            .Concat(also is null ? [] : [also])
            .Order(StringComparer.Ordinal)
            .Select(path => MetadataReference.CreateFromFile(path));
        var usings = CSharpSyntaxTree.ParseText(
            string.Concat(new[] { "System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks" }
                .Select(space => $"global using {space};\n")),
            AsBuilt,
            "ImplicitUsings.cs",
            cancellationToken: TestContext.Current.CancellationToken);

        return CSharpCompilation.Create(
            "Read",
            [usings, .. trees],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, allowUnsafe: true));
    }

    /// <summary>
    /// Every comparison in any case of <paramref name="compilation"/>'s sources that compares an environment's names, found
    /// by what it compares (<see cref="NamesCompared"/>): each as <paramref name="named"/> names its source, with its line,
    /// a source it names none of passed over - in the order of the sources and of their lines.
    /// </summary>
    /// <param name="compilation">The sources, compiled.</param>
    /// <param name="named">The name a source is said by; <see langword="null"/> for one that is not read.</param>
    private static List<string> EnvironmentNamesComparedInAnyCase(CSharpCompilation compilation, Func<SyntaxTree, string?> named)
        => new NamesCompared(compilation).Found(named);

    /// <summary>
    /// Finds a comparison of an environment's names by what it compares: each <c>StringComparer</c> or
    /// <c>StringComparison</c> ignoring case, followed to the call or the map it is handed to - through a local it is kept
    /// in, a choice between it and another, <c>StringComparer.FromComparison</c> - and each value that call or map
    /// compares traced back to where it comes from: a local's value, a loop's element, the first of a deconstruction's,
    /// a lambda's element of what it is asked of, a method's argument at each of its callers and where it is handed as a
    /// method, a key of what holds keys, what a method that keeps its elements keeps and what one that makes them makes,
    /// each key written to a map that is compared - to an environment (<c>EnvironmentVariables</c>) or a member that holds
    /// one or names of variables (<see cref="EnvironmentSources"/>). A variable's value is no name, nor is any other member
    /// of what holds one. Each value is traced once.
    /// </summary>
    /// <param name="compilation">The sources, compiled.</param>
    private sealed class NamesCompared(CSharpCompilation compilation)
    {
        /// <summary>The methods that keep the elements they are asked of, so a name among them is one still.</summary>
        private static readonly HashSet<string> Keeping = new(StringComparer.Ordinal)
        {
            "Where", "Order", "OrderBy", "OrderByDescending", "OrderDescending", "ThenBy", "ThenByDescending", "Distinct", "DistinctBy",
            "Concat", "Append", "Prepend", "Union", "UnionBy", "Except", "ExceptBy", "Intersect", "IntersectBy", "Skip", "SkipLast",
            "SkipWhile", "Take", "TakeLast", "TakeWhile", "Reverse", "ToList", "ToArray", "ToHashSet", "AsEnumerable", "AsReadOnly",
            "Cast", "OfType", "First", "FirstOrDefault", "Last", "LastOrDefault", "Single", "SingleOrDefault", "ElementAt",
            "ElementAtOrDefault", "ToImmutableArray", "ToImmutableList", "ToImmutableHashSet", "ToFrozenSet",
        };

        /// <summary>The methods whose elements, or keys, are what the first lambda they are given makes of each.</summary>
        private static readonly HashSet<string> Making = new(StringComparer.Ordinal)
        {
            "Select", "SelectMany", "ToDictionary", "ToLookup", "GroupBy", "ToImmutableDictionary", "ToFrozenDictionary",
        };

        /// <summary>The methods of a map or a set that write a key to it or ask one of it, the key first.</summary>
        private static readonly HashSet<string> Asking = new(StringComparer.Ordinal)
        {
            "Add", "TryAdd", "ContainsKey", "Contains", "TryGetValue", "Remove", "GetValueOrDefault", "GetOrAdd", "AddOrUpdate", "UnionWith",
        };

        private readonly Dictionary<SyntaxTree, SemanticModel> _models = [];

        private readonly Dictionary<ISymbol, bool?> _held = new(SymbolEqualityComparer.Default);

        private Dictionary<string, List<SyntaxNode>>? _uses;

        private static CancellationToken Token => TestContext.Current.CancellationToken;

        /// <summary>
        /// Each comparison found, as <see cref="EnvironmentNamesComparedInAnyCase"/> says it, and each name folded to one case by
        /// hand (<see cref="Folds"/>), found by what it folds as a comparison is by what it compares.
        /// </summary>
        /// <param name="named">The name a source is said by; <see langword="null"/> for one that is not read.</param>
        public List<string> Found(Func<SyntaxTree, string?> named)
        {
            var found = new List<string>();
            var said = new HashSet<string>(StringComparer.Ordinal);

            foreach (var tree in compilation.SyntaxTrees)
            {
                if (named(tree) is not { } name
                    || !new[] { "IgnoreCase", "ToUpper", "ToLower" }.Any(word => tree.GetText(Token).ToString().Contains(word, StringComparison.Ordinal)))
                {
                    continue;
                }

                foreach (var node in tree.GetRoot(Token).DescendantNodes().Where(node => node is MemberAccessExpressionSyntax spelt ? InAnyCase(spelt) : node is InvocationExpressionSyntax call && Folds(call)))
                {
                    var line = $"{name}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";

                    if (!said.Contains(line)
                        && (node is InvocationExpressionSyntax folding
                            ? Holds(Receiver(folding))
                            : Consumers((ExpressionSyntax)node).Any(comparison => Operands(comparison.Node, comparison.Comparer).Any(Holds))))
                    {
                        said.Add(line);
                        found.Add(line);
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// Whether <paramref name="call"/> folds a string to one case - <c>ToUpperInvariant</c>, <c>ToLowerInvariant</c>,
        /// <c>ToUpper</c> or <c>ToLower</c> of the string itself - which, of a variable's name, spells the one name of every
        /// spelling of it by hand.
        /// </summary>
        private bool Folds(InvocationExpressionSyntax call)
            => Invoked(call) is "ToUpperInvariant" or "ToLowerInvariant" or "ToUpper" or "ToLower"
                && Bound(call) is IMethodSymbol { IsStatic: false, ContainingType.SpecialType: SpecialType.System_String };

        /// <summary>Whether <paramref name="access"/> is a <c>StringComparer</c> or a <c>StringComparison</c> ignoring case.</summary>
        private bool InAnyCase(MemberAccessExpressionSyntax access)
            => access.Name.Identifier.Text.EndsWith("IgnoreCase", StringComparison.Ordinal)
                && Bound(access) is { ContainingType: { } type }
                && type.ToDisplayString() is "System.StringComparer" or "System.StringComparison";

        /// <summary>Each call or map <paramref name="comparer"/> is handed to, with the expression it is handed as.</summary>
        private IEnumerable<(SyntaxNode Node, ExpressionSyntax Comparer)> Consumers(ExpressionSyntax comparer)
        {
            switch (comparer.Parent)
            {
                case ParenthesizedExpressionSyntax or CastExpressionSyntax:
                    return Consumers((ExpressionSyntax)comparer.Parent);
                case ConditionalExpressionSyntax conditional when conditional.Condition != comparer:
                    return Consumers(conditional);
                case ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax call } when string.Equals(Invoked(call), "FromComparison", StringComparison.Ordinal):
                    return Consumers(call);
                case ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax call } argument:
                    return [(call, argument.Expression)];
                case ArgumentSyntax { Parent.Parent: BaseObjectCreationExpressionSyntax made } argument:
                    return [(made, argument.Expression)];
                case MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax call } access when access.Expression == comparer:
                    return [(call, comparer)];
                case EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator }
                    when Model(declarator).GetDeclaredSymbol(declarator, Token) is ILocalSymbol local:
                    return References(local, Body(declarator)).SelectMany(Consumers);
                default:
                    return [];
            }
        }

        /// <summary>The values <paramref name="comparison"/> compares by <paramref name="comparer"/>.</summary>
        private IEnumerable<ExpressionSyntax> Operands(SyntaxNode comparison, ExpressionSyntax comparer)
        {
            var arguments = comparison switch
            {
                InvocationExpressionSyntax call => call.ArgumentList.Arguments,
                BaseObjectCreationExpressionSyntax { ArgumentList: { } list } => list.Arguments,
                _ => default,
            };

            foreach (var argument in arguments.Where(argument => argument.Expression != comparer))
            {
                if (argument.Expression is AnonymousFunctionExpressionSyntax lambda)
                {
                    foreach (var result in Results(lambda))
                    {
                        yield return result;
                    }
                }
                else
                {
                    yield return argument.Expression;
                }
            }

            if (comparison is InvocationExpressionSyntax invoked && Receiver(invoked) is { } receiver && receiver != comparer)
            {
                yield return receiver;
            }

            if (comparison is BaseObjectCreationExpressionSyntax created)
            {
                foreach (var key in Written(created))
                {
                    yield return key;
                }
            }
        }

        /// <summary>Whether <paramref name="value"/> is, or holds, an environment's names.</summary>
        private bool Holds(ExpressionSyntax? value)
        {
            switch (value)
            {
                case null:
                    return false;
                case ParenthesizedExpressionSyntax inner:
                    return Holds(inner.Expression);
                case CastExpressionSyntax cast:
                    return Holds(cast.Expression);
                case PostfixUnaryExpressionSyntax suppressed when suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                    return Holds(suppressed.Operand);
                case ConditionalExpressionSyntax conditional:
                    return Holds(conditional.WhenTrue) || Holds(conditional.WhenFalse);
                case BinaryExpressionSyntax coalesced when coalesced.IsKind(SyntaxKind.CoalesceExpression):
                    return Holds(coalesced.Left) || Holds(coalesced.Right);
                case CollectionExpressionSyntax collection:
                    return collection.Elements.Any(element => element switch
                    {
                        ExpressionElementSyntax one => Holds(one.Expression),
                        SpreadElementSyntax spread => Holds(spread.Expression),
                        _ => false,
                    });
            }

            if (IsEnvironment(Model(value).GetTypeInfo(value, Token).Type))
            {
                return true;
            }

            var symbol = Bound(value);

            if (IsSource(symbol))
            {
                return true;
            }

            return value switch
            {
                MemberAccessExpressionSyntax access => IsKey(access.Name) && Holds(access.Expression),
                ConditionalAccessExpressionSyntax { WhenNotNull: MemberBindingExpressionSyntax binding } access => IsKey(binding.Name) && Holds(access.Expression),
                InvocationExpressionSyntax call => Elements(call),
                IdentifierNameSyntax => symbol is ILocalSymbol or IParameterSymbol && HoldsSymbol(symbol),
                _ => false,
            };
        }

        /// <summary>Whether what <paramref name="call"/> answers holds an environment's names, as its elements or its keys.</summary>
        private bool Elements(InvocationExpressionSyntax call)
        {
            var name = Invoked(call);

            if (name is not null && Keeping.Contains(name))
            {
                return (Receiver(call) is { } receiver && Holds(receiver))
                    || call.ArgumentList.Arguments.Any(argument => argument.Expression is not AnonymousFunctionExpressionSyntax && Holds(argument.Expression));
            }

            return name is not null
                && Making.Contains(name)
                && call.ArgumentList.Arguments.Select(argument => argument.Expression).OfType<AnonymousFunctionExpressionSyntax>().FirstOrDefault() is { } making
                && Results(making).Any(Holds);
        }

        /// <summary>Whether the local or the parameter <paramref name="symbol"/> holds an environment's names, each traced once.</summary>
        private bool HoldsSymbol(ISymbol symbol)
        {
            if (_held.TryGetValue(symbol, out var known))
            {
                return known ?? false;
            }

            _held[symbol] = null;

            var holds = symbol switch
            {
                ILocalSymbol local => LocalHolds(local),
                IParameterSymbol parameter => ParameterHolds(parameter),
                _ => false,
            };

            _held[symbol] = holds;

            return holds;
        }

        private bool LocalHolds(ILocalSymbol local)
            => local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(Token) switch
            {
                VariableDeclaratorSyntax { Initializer.Value: var value } => Holds(value) || (value is BaseObjectCreationExpressionSyntax made && Written(made).Any(Holds)),
                ForEachStatementSyntax loop => Holds(loop.Expression),
                SingleVariableDesignationSyntax { Parent: ParenthesizedVariableDesignationSyntax parts } first when parts.Variables.IndexOf(first) == 0 => parts.Parent switch
                {
                    DeclarationExpressionSyntax { Parent: ForEachVariableStatementSyntax loop } => Holds(loop.Expression),
                    DeclarationExpressionSyntax { Parent: AssignmentExpressionSyntax assigned } => Holds(assigned.Right),
                    _ => false,
                },
                SingleVariableDesignationSyntax designation => Holds(Matched(designation)),
                _ => false,
            };

        /// <summary>
        /// What the pattern variable <paramref name="designation"/> is, where it names the whole of what is matched - the value
        /// an <c>is</c> tests, or a switch's, through <c>not</c> and parentheses; <see langword="null"/> for a part of one.
        /// </summary>
        private static ExpressionSyntax? Matched(SingleVariableDesignationSyntax designation)
        {
            SyntaxNode? pattern = designation.Parent as PatternSyntax;

            while (pattern?.Parent is UnaryPatternSyntax or ParenthesizedPatternSyntax)
            {
                pattern = pattern.Parent;
            }

            return pattern?.Parent switch
            {
                IsPatternExpressionSyntax tested => tested.Expression,
                CasePatternSwitchLabelSyntax { Parent.Parent: SwitchStatementSyntax switched } => switched.Expression,
                SwitchExpressionArmSyntax { Parent: SwitchExpressionSyntax switched } => switched.GoverningExpression,
                _ => null,
            };
        }

        private bool ParameterHolds(IParameterSymbol parameter)
        {
            if (parameter.ContainingSymbol is not IMethodSymbol method)
            {
                return false;
            }

            if (method.MethodKind == MethodKind.AnonymousFunction)
            {
                return parameter.Ordinal == 0
                    && parameter.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(Token).FirstAncestorOrSelf<AnonymousFunctionExpressionSyntax>()
                        is { Parent: ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax asked } }
                    && (Receiver(asked) is { } receiver ? Holds(receiver) : Holds(asked.ArgumentList.Arguments.FirstOrDefault()?.Expression));
            }

            foreach (var use in Uses(method.Name))
            {
                if (use is InvocationExpressionSyntax call && Bound(call) is IMethodSymbol called && Calls(called, method))
                {
                    if (Given(call, called, parameter).Any(Holds))
                    {
                        return true;
                    }
                }
                else if (use is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax taking } handed
                    && parameter.Ordinal == 0
                    && Bound(handed.Expression) is IMethodSymbol passed
                    && Calls(passed, method)
                    && Receiver(taking) is { } receiver
                    && Holds(receiver))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>What <paramref name="call"/> hands <paramref name="parameter"/> of <paramref name="called"/>.</summary>
        private IEnumerable<ExpressionSyntax> Given(InvocationExpressionSyntax call, IMethodSymbol called, IParameterSymbol parameter)
        {
            var reduced = called.ReducedFrom is not null;

            if (reduced && parameter.Ordinal == 0)
            {
                return Receiver(call) is { } receiver ? [receiver] : [];
            }

            var arguments = call.ArgumentList.Arguments;

            if (arguments.FirstOrDefault(argument => string.Equals(argument.NameColon?.Name.Identifier.Text, parameter.Name, StringComparison.Ordinal)) is { } named)
            {
                return [named.Expression];
            }

            var at = reduced ? parameter.Ordinal - 1 : parameter.Ordinal;
            var positional = arguments.Where(argument => argument.NameColon is null).Select(argument => argument.Expression).ToList();

            return parameter.IsParams ? positional.Skip(at) : at < positional.Count ? [positional[at]] : [];
        }

        /// <summary>Whether a call that binds to <paramref name="called"/> runs <paramref name="method"/>.</summary>
        private static bool Calls(IMethodSymbol called, IMethodSymbol method)
        {
            var asked = (called.ReducedFrom ?? called).OriginalDefinition;
            var own = method.OriginalDefinition;

            for (var over = own; over is not null; over = over.OverriddenMethod?.OriginalDefinition)
            {
                if (SymbolEqualityComparer.Default.Equals(asked, over))
                {
                    return true;
                }
            }

            return asked.ContainingType.TypeKind == TypeKind.Interface
                && own.ContainingType.FindImplementationForInterfaceMember(asked) is { } implemented
                && SymbolEqualityComparer.Default.Equals(implemented.OriginalDefinition, own);
        }

        /// <summary>
        /// The keys a map <paramref name="created"/> makes is written or asked: those its initializer writes, and those each
        /// write or ask of the local or the field it is kept in gives - in the body it is made in, or the type that holds it.
        /// </summary>
        private IEnumerable<ExpressionSyntax> Written(BaseObjectCreationExpressionSyntax created)
        {
            foreach (var element in created.Initializer is { } initializer ? initializer.Expressions : default)
            {
                yield return element switch
                {
                    AssignmentExpressionSyntax { Left: ImplicitElementAccessSyntax access } => access.ArgumentList.Arguments[0].Expression,
                    InitializerExpressionSyntax { Expressions: [var key, ..] } => key,
                    _ => element,
                };
            }

            var target = created.Parent switch
            {
                EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator } => Model(declarator).GetDeclaredSymbol(declarator, Token),
                AssignmentExpressionSyntax assigned when assigned.Right == created => Bound(assigned.Left),
                _ => null,
            };

            if (target is not (ILocalSymbol or IFieldSymbol))
            {
                yield break;
            }

            foreach (var use in References(target, target is ILocalSymbol ? Body(created) : created.FirstAncestorOrSelf<TypeDeclarationSyntax>()))
            {
                switch (use.Parent)
                {
                    case ElementAccessExpressionSyntax access when access.Expression == use:
                        yield return access.ArgumentList.Arguments[0].Expression;
                        break;
                    case MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax call } member
                        when member.Expression == use && Asking.Contains(member.Name.Identifier.Text) && call.ArgumentList.Arguments.Count > 0:
                        yield return call.ArgumentList.Arguments[0].Expression;
                        break;
                }
            }
        }

        /// <summary>What <paramref name="lambda"/> answers: its expression, or each value its own returns give.</summary>
        private static IEnumerable<ExpressionSyntax> Results(AnonymousFunctionExpressionSyntax lambda)
        {
            if (lambda.ExpressionBody is { } body)
            {
                return [body];
            }

            return (lambda.Block?.DescendantNodes() ?? [])
                .OfType<ReturnStatementSyntax>()
                .Where(returned => returned.Ancestors().FirstOrDefault(node => node is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax) == lambda)
                .Select(returned => returned.Expression)
                .OfType<ExpressionSyntax>();
        }

        /// <summary>What <paramref name="call"/> is asked of: the value it is a method of, never a type it is a static one of.</summary>
        private ExpressionSyntax? Receiver(InvocationExpressionSyntax call) => call.Expression switch
        {
            MemberAccessExpressionSyntax access when Bound(access.Expression) is not (ITypeSymbol or INamespaceSymbol) => access.Expression,
            MemberBindingExpressionSyntax => call.FirstAncestorOrSelf<ConditionalAccessExpressionSyntax>()?.Expression,
            _ => null,
        };

        /// <summary>The name <paramref name="call"/> calls by.</summary>
        private static string? Invoked(InvocationExpressionSyntax call) => call.Expression switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier.Text,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.Text,
            SimpleNameSyntax name => name.Identifier.Text,
            _ => null,
        };

        private static bool IsKey(SimpleNameSyntax name) => name.Identifier.Text is "Key" or "Keys";

        private static bool IsEnvironment(ITypeSymbol? type)
        {
            for (var at = type as INamedTypeSymbol; at is not null; at = at.BaseType)
            {
                if (string.Equals(at.ToDisplayString(), "DssHarness.Core.Platform.EnvironmentVariables", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsSource(ISymbol? symbol)
        {
            var member = symbol is IMethodSymbol method ? (method.ReducedFrom ?? method).OriginalDefinition : symbol?.OriginalDefinition;

            return member is IMethodSymbol or IPropertySymbol or IFieldSymbol
                && EnvironmentSources.Any(source => string.Equals(source.Member, member.Name, StringComparison.Ordinal)
                    && string.Equals(source.Type, member.ContainingType.ToDisplayString(), StringComparison.Ordinal));
        }

        /// <summary>Every call by the name <paramref name="name"/>, and every argument that names a method by it, of every source.</summary>
        private List<SyntaxNode> Uses(string name)
        {
            if (_uses is null)
            {
                _uses = new Dictionary<string, List<SyntaxNode>>(StringComparer.Ordinal);

                foreach (var node in compilation.SyntaxTrees.SelectMany(tree => tree.GetRoot(Token).DescendantNodes()))
                {
                    var by = node switch
                    {
                        InvocationExpressionSyntax call => Invoked(call),
                        ArgumentSyntax { Expression: SimpleNameSyntax simple } => simple.Identifier.Text,
                        ArgumentSyntax { Expression: MemberAccessExpressionSyntax access } => access.Name.Identifier.Text,
                        _ => null,
                    };

                    if (by is null)
                    {
                        continue;
                    }

                    if (!_uses.TryGetValue(by, out var uses))
                    {
                        _uses[by] = uses = [];
                    }

                    uses.Add(node);
                }
            }

            return _uses.TryGetValue(name, out var found) ? found : [];
        }

        private IEnumerable<IdentifierNameSyntax> References(ISymbol symbol, SyntaxNode? scope)
            => (scope?.DescendantNodes() ?? [])
                .OfType<IdentifierNameSyntax>()
                .Where(name => string.Equals(name.Identifier.Text, symbol.Name, StringComparison.Ordinal)
                    && SymbolEqualityComparer.Default.Equals(Bound(name), symbol));

        private static SyntaxNode Body(SyntaxNode node) => (SyntaxNode?)node.FirstAncestorOrSelf<MemberDeclarationSyntax>() ?? node.SyntaxTree.GetRoot(Token);

        private ISymbol? Bound(ExpressionSyntax expression)
        {
            var info = Model(expression).GetSymbolInfo(expression, Token);

            return info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        }

        private SemanticModel Model(SyntaxNode node)
        {
            if (!_models.TryGetValue(node.SyntaxTree, out var model))
            {
                _models[node.SyntaxTree] = model = compilation.GetSemanticModel(node.SyntaxTree);
            }

            return model;
        }
    }
}
