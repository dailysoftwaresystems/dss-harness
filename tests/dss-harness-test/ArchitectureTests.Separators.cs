using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

public sealed partial class ArchitectureTests
{
    /// <summary>
    /// MSBuild's reading of a backslash - a separator on every system, made this system's by its <c>FixFilePath</c> - is
    /// spelt once (<c>MSBuildPaths.Fixed</c>): no other source of the tool's core turns a backslash into this system's
    /// separator, so every reader of MSBuild's text - a response file, a property's path, what a build reads beyond the tree,
    /// the witness, a project's outputs, the codebase graph - takes one reading of it. Read from every source of the core as
    /// the compiler binds it, each argument by what it means (<see cref="Argument"/>).
    /// </summary>
    [Fact]
    public void MSBuildsReadingOfABackslash_IsSpeltByItsOneOwner()
    {
        Assert.Equal([@"DssHarness.Core\Build\MSBuildPaths.cs: Fixed: path"], TurnsOfABackslash(to => to.IsThisSystemsSeparator));
        Assert.Equal($"a{Path.DirectorySeparatorChar}b/c", MSBuildPaths.Fixed(@"a\b/c"));
        Assert.Equal("a/b/c", MSBuildPaths.Forward(@"a\b/c"));
    }

    /// <summary>
    /// No source of the tool's core turns a backslash into <c>/</c> by hand: a path is written with <c>/</c> by the owner of
    /// where it comes from - a path of this machine by <c>PathContainment.Forward</c>, which turns only this system's
    /// separators, MSBuild's text by <c>MSBuildPaths</c> - and the only turns of every backslash are each a format's one
    /// owner, listed here with why (<see cref="SlashOwners"/>): a turn added anywhere else, or one of theirs gone or moved,
    /// goes red. Read from every source of the core as the compiler binds it, each argument by what it means
    /// (<see cref="Argument"/>), a turn by a text's <c>Replace</c> or by the names a <c>Split</c> parts joined with
    /// <c>/</c>, whether the <c>Split</c> is written in the <c>Join</c> or stored in a local it reads (<see cref="Turns"/>).
    /// </summary>
    [Fact]
    public void EveryBackslashTurnedIntoASlash_IsTurnedByItsFormatsOneOwner()
    {
        Assert.Equal(SlashOwners.Keys.Order(StringComparer.Ordinal), TurnsOfABackslash(to => to.IsSlash));
        Assert.Equal<(string?, string?)>(("a/b/c", null), (CodeGraphIds.Slashed(@"a\b/c"), CodeGraphIds.Slashed(null)));
        Assert.Equal(("a/b/c", "a/b/c"), (SpeltPath.WindowsForward(@"a\b/c"), PathPatterns.Slashed(@"a\b/c")));
    }

    /// <summary>
    /// This system's separators are written <c>/</c> in one place (<c>PathContainment.Forward</c>): no other source of the
    /// tool's core turns <see cref="Path.DirectorySeparatorChar"/> or <see cref="Path.AltDirectorySeparatorChar"/> - the
    /// fields themselves, however they are named, or a local or a field holding one - into <c>/</c> by hand - written out,
    /// a constant holding it or <see cref="Path.AltDirectorySeparatorChar"/>, which is <c>/</c> on every system - so every
    /// path of this machine is written forward by the one rule, on Linux and macOS a backslash a character of a name. Read
    /// from every source of the core as the compiler binds it (<see cref="Turns"/>).
    /// </summary>
    [Fact]
    public void ThisSystemsSeparatorTurnedIntoASlash_IsTurnedByItsOneOwner()
        => Assert.Equal(
            [@"DssHarness.Core\FileSystem\PathContainment.cs: Forward: path"],
            Turns(from => from.IsThisSystemsSeparator, to => to.IsSlash));

    /// <summary>
    /// The dots and spaces Windows drops from the end of a path's last name are dropped by their one owner
    /// (<see cref="PlatformPaths.WindowsEndless"/>), which drops what this Windows does: no other source of the tool's core
    /// takes both off a text's end, but the two that read a sentence and a name of code, no path. Each place is told, so one
    /// more in the owner's own file is too. Red where another spells the rule, which a change of the first would leave behind.
    /// </summary>
    [Fact]
    public void WhatWindowsDropsFromANamesEnd_IsDroppedByItsOneOwner()
    {
        var core = Path.Combine(Prose.RepositoryRoot(), "src", "DssHarness.Core");
        var dropping = Directory.EnumerateFiles(core, "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => File.ReadLines(file)
                .Where(line => line.Contains("TrimEnd('.', ' ')", StringComparison.Ordinal) || line.Contains("TrimEnd(' ', '.')", StringComparison.Ordinal))
                .Select(_ => Path.GetRelativePath(core, file).Replace('\\', '/')))
            .Order(StringComparer.Ordinal);

        Assert.Equal(["Anchors/IssueRows.cs", "Codebase/CodebaseGraphQueries.cs", "Platform/PlatformPaths.cs"], dropping);

        foreach (var name in new[] { "npm.cmd", "npm.cmd.", "npm.cmd ", "npm.cmd. .", "k .. " }.Where(_ => OperatingSystem.IsWindows()))
        {
            Assert.Equal(Path.GetFileName(Path.GetFullPath(Path.Combine(core, name))), PlatformPaths.WindowsEndless(name));
        }
    }

    /// <summary>
    /// The characters this system holds in no name are asked of the runtime in one place (<c>HeldDirectory.NotOneNameHere</c>):
    /// no other source of the tool's core calls <see cref="Path.GetInvalidFileNameChars"/> beside it, so a sync's gate, a held
    /// directory's names, git's legacy remotes and a Cypress spec file's name take one answer of what a name here cannot
    /// hold - a source naming the member without calling it, as the MSBuild property functions a project may call list it,
    /// asks nothing. Red where another source held a set of its own, which a change of the first would leave behind.
    /// </summary>
    [Fact]
    public void TheCharactersThisSystemHoldsInNoName_AreAskedByTheirOneOwner()
    {
        var core = Path.Combine(Prose.RepositoryRoot(), "src", "DssHarness.Core");
        var asking = Directory.EnumerateFiles(core, "*.cs", SearchOption.AllDirectories)
            .Where(file => File.ReadLines(file).Any(line => !line.TrimStart().StartsWith("///", StringComparison.Ordinal)
                && line.Contains(nameof(Path.GetInvalidFileNameChars) + "()", StringComparison.Ordinal)))
            .Select(file => Path.GetRelativePath(core, file).Replace('\\', '/'));

        Assert.Equal(["FileSystem/HeldDirectory.cs"], asking);
        Assert.Equal((true, false), (HeldDirectory.NotOneNameHere("a\0b"), HeldDirectory.NotOneNameHere("a.b")));
    }

    /// <summary>The only places of the core that turn every backslash into <c>/</c>, each the one owner of a format's reading, with why.</summary>
    private static readonly Dictionary<string, string> SlashOwners = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\Codebase\CodeGraphModel.cs: Slashed: written?"] =
            "the codebase graph's reading of a path a language's code writes or an asker gives: every language it reads is read so on Windows, and a tree's graph is one on every system",
        [@"DssHarness.Core\Execution\SpeltPath.cs: WindowsForward: path"] =
            "a path as Windows spells one, read on any system: a process's program, a WSL mount's place, a share's URL, a device's name, what make and ninja write on Windows",
        [@"DssHarness.Core\Repository\PathPatterns.cs: Slashed: written"] =
            "the harness's own configuration, which serves every system: config.json, a workflow's definition, an action file, a configured command's words",
        [@"DssHarness.Core\Testing\Shards\PestShards.cs: ClassOf: path"] =
            "Pest's own rule for a file's class, which joins its names with a backslash: a name's backslash and a separator alike, on every system",
    };

    /// <summary>
    /// Each place a source of the tool's core turns a backslash - written out, or a constant that holds one - into what
    /// <paramref name="into"/> accepts, as <see cref="Turns"/> finds and says one.
    /// </summary>
    /// <param name="into">Whether what the backslash is turned into is the one the question asks for.</param>
    private static List<string> TurnsOfABackslash(Func<Argument, bool> into)
        => Turns(from => from.IsBackslash, into);

    /// <summary>
    /// Each place a source of the tool's core turns what <paramref name="from"/> accepts into what <paramref name="into"/>
    /// does, read from the tool's sources as the compiler binds them (<c>ToolCompiled</c>), each argument by what it means
    /// (<see cref="Argument"/>): a call of a text's <c>Replace</c> with two arguments or three - the third how it compares -
    /// whose first is the one turned and whose second what it is turned into; or a <c>Join</c> whose separator is what it
    /// is turned into, of the names a <c>Split</c> parts at the one turned - written among its other arguments, or in what a
    /// local they read is set to, through every local that one reads in turn (<see cref="Splits"/>). Each said as its file
    /// relative to <c>src</c>, the member of its type it is in (<see cref="MemberOf"/>) and what it turns, sorted.
    /// </summary>
    /// <param name="from">Whether a call's argument is the one the question asks to be turned.</param>
    /// <param name="into">Whether a call's argument is what the question asks it to be turned into.</param>
    private static List<string> Turns(Func<Argument, bool> from, Func<Argument, bool> into)
    {
        var compilation = ToolCompiled.Value;
        var found = new List<string>();

        foreach (var tree in compilation.SyntaxTrees.Where(tree => Path.IsPathFullyQualified(tree.FilePath)))
        {
            var relative = Path.GetRelativePath(Src(), tree.FilePath).Replace('/', '\\');

            if (!relative.StartsWith(@"DssHarness.Core\", StringComparison.Ordinal))
            {
                continue;
            }

            SemanticModel? model = null;
            Argument Read(ExpressionSyntax expression) => new(expression, model ??= compilation.GetSemanticModel(tree));

            foreach (var call in tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var arguments = call.ArgumentList.Arguments;

                if (Called(call) == "Replace"
                    && arguments.Count is 2 or 3
                    && from(Read(arguments[0].Expression))
                    && into(Read(arguments[1].Expression)))
                {
                    found.Add($"{relative}: {MemberOf(call)}: {Turned(call)}");
                }
                else if (Called(call) == "Join"
                    && arguments.Count >= 2
                    && into(Read(arguments[0].Expression))
                    && Splits(arguments.Skip(1), model ??= compilation.GetSemanticModel(tree))
                        .FirstOrDefault(split => split.ArgumentList.DescendantNodes().OfType<ExpressionSyntax>().Any(parted => from(Read(parted)))) is { } split)
                {
                    found.Add($"{relative}: {MemberOf(call)}: {Turned(split)} joined");
                }
            }
        }

        return [.. found.Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The calls of <c>Split</c> whose names <paramref name="read"/> holds: those written in it, and those written in what
    /// each local it reads is set to where it is declared, through every local that reads in turn - each local followed
    /// once, so the walk is linear in the locals it meets.
    /// </summary>
    /// <param name="read">What is read: a <c>Join</c>'s arguments after its separator.</param>
    /// <param name="model">The source they are in, as the compiler binds it.</param>
    private static IEnumerable<InvocationExpressionSyntax> Splits(IEnumerable<SyntaxNode> read, SemanticModel model)
    {
        var followed = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var waiting = new Queue<SyntaxNode>(read);

        while (waiting.TryDequeue(out var node))
        {
            foreach (var each in node.DescendantNodesAndSelf())
            {
                if (each is InvocationExpressionSyntax call && Called(call) == "Split")
                {
                    yield return call;
                }
                else if (each is IdentifierNameSyntax name
                    && model.GetSymbolInfo(name, TestContext.Current.CancellationToken).Symbol is ILocalSymbol local
                    && followed.Add(local))
                {
                    foreach (var declared in local.DeclaringSyntaxReferences)
                    {
                        if (declared.GetSyntax(TestContext.Current.CancellationToken) is VariableDeclaratorSyntax { Initializer.Value: { } value })
                        {
                            waiting.Enqueue(value);
                        }
                    }
                }
            }
        }
    }

    /// <summary>The name of the member <paramref name="call"/> calls, however it is reached; null where it calls no member by name.</summary>
    private static string? Called(InvocationExpressionSyntax call)
        => call.Expression switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
            SimpleNameSyntax name => name.Identifier.ValueText,
            _ => null,
        };

    /// <summary>What <paramref name="call"/> turns, as written: the text it is called on, with a <c>?</c> after it where it is called only on one that is there.</summary>
    private static string Turned(InvocationExpressionSyntax call)
        => call.Expression is MemberAccessExpressionSyntax access
            ? access.Expression.ToString()
            : $"{call.Ancestors().OfType<ConditionalAccessExpressionSyntax>().First().Expression}?";

    /// <summary>
    /// One argument of a call, as the separator rows read it - by what it means, never by how it is spelt: a separator by
    /// the constant value the compiler gives it (<c>SemanticModel.GetConstantValue</c>),
    /// a character or a text written out or a constant holding one, and this system's separator by the field of
    /// <see cref="Path"/> the compiler binds it to (<c>SemanticModel.GetSymbolInfo</c>) - however it is qualified or named,
    /// or read through a local or a field that holds it.
    /// </summary>
    /// <param name="Expression">The argument.</param>
    /// <param name="Model">Its source, as the compiler binds it.</param>
    private sealed record Argument(ExpressionSyntax Expression, SemanticModel Model)
    {
        /// <summary>Whether the argument is a backslash, as a character or as a text.</summary>
        public bool IsBackslash => Holds('\\');

        /// <summary>
        /// Whether the argument is <c>/</c>, as a character or as a text - or <see cref="Path.AltDirectorySeparatorChar"/>,
        /// which is <c>/</c> on every system.
        /// </summary>
        public bool IsSlash => Holds('/') || SeparatorField?.Name == nameof(Path.AltDirectorySeparatorChar);

        /// <summary>
        /// Whether the argument is this system's separator: <see cref="Path.DirectorySeparatorChar"/> or
        /// <see cref="Path.AltDirectorySeparatorChar"/> (<see cref="SeparatorField"/>).
        /// </summary>
        public bool IsThisSystemsSeparator => SeparatorField is not null;

        /// <summary>
        /// The field of <see cref="Path"/> holding one of this system's separators that the argument reads, as the compiler
        /// binds it - within any parentheses or casts, however it is qualified or named, or through a local or a field set to
        /// it where it is declared, each followed once; <see langword="null"/> where it reads neither.
        /// </summary>
        private IFieldSymbol? SeparatorField
        {
            get
            {
                var followed = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
                var (expression, model) = (Expression, Model);

                while (true)
                {
                    while (expression is ParenthesizedExpressionSyntax or CastExpressionSyntax)
                    {
                        expression = expression is ParenthesizedExpressionSyntax parenthesized ? parenthesized.Expression : ((CastExpressionSyntax)expression).Expression;
                    }

                    var symbol = model.GetSymbolInfo(expression, TestContext.Current.CancellationToken).Symbol;

                    if (symbol is IFieldSymbol { Name: nameof(Path.DirectorySeparatorChar) or nameof(Path.AltDirectorySeparatorChar) } separator
                        && separator.ContainingType.ToDisplayString() == typeof(Path).FullName)
                    {
                        return separator;
                    }

                    if (symbol is not (ILocalSymbol or IFieldSymbol)
                        || !followed.Add(symbol)
                        || symbol.DeclaringSyntaxReferences is not [var declared]
                        || declared.GetSyntax(TestContext.Current.CancellationToken) is not VariableDeclaratorSyntax { Initializer.Value: { } value })
                    {
                        return null;
                    }

                    (expression, model) = (value, model.Compilation.GetSemanticModel(declared.SyntaxTree));
                }
            }
        }

        /// <summary>Whether the compiler gives the argument the constant value <paramref name="separator"/>, as a character or as a text of it alone.</summary>
        private bool Holds(char separator)
            => Model.GetConstantValue(Expression, TestContext.Current.CancellationToken) is { HasValue: true, Value: var value }
                && (value is char character ? character == separator : value is string text && text.Length == 1 && text[0] == separator);
    }
}
