using DssHarness.Core.Git;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

/// <summary>That no git of the tool's is one git goes into the repository's submodules for by itself.</summary>
public sealed partial class ArchitectureTests
{
    /// <summary>
    /// No source writes a git command that goes into submodules whatever it is told of comparisons - it starts a status there, which runs
    /// what the submodule's own configuration names, and work over that submodule writes it - and neither does the publisher's closed
    /// list. Over a mirror, which holds no submodule's repository, git finds none to go into. Read from every source of the tool by the
    /// compiler's own parser.
    /// </summary>
    [Fact]
    public void NoGitOfTheTools_IsOneThatGoesIntoSubmodules()
    {
        var going = new List<string>();
        var verbs = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (relative, lines) in SourcesUnderSrc())
        {
            var root = CSharpSyntaxTree.ParseText(string.Join('\n', lines), cancellationToken: TestContext.Current.CancellationToken).GetRoot(TestContext.Current.CancellationToken);

            foreach (var written in root.DescendantNodes().OfType<CollectionExpressionSyntax>())
            {
                // What is no literal is a word of its own, which begins with no dash.
                string[] words = [.. written.Elements.Select(element => element is ExpressionElementSyntax { Expression: LiteralExpressionSyntax literal } ? literal.Token.ValueText : "value")];

                if (GitHooks.SubcommandAt(words) is >= 0 and var at)
                {
                    verbs.Add(words[at]);
                }

                if (GoesIntoSubmodules(words))
                {
                    going.Add($"{relative}:{written.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: git {string.Join(' ', words)}");
                }
            }
        }

        Assert.Equal([], going);
        Assert.All(PublisherCommands.All.Where(command => command.Program == "git"), command => Assert.False(GoesIntoSubmodules([.. command.Leading, "lib"]), command.Shown));

        // The reading sees what it is to hold: a source's git commands, by their verbs.
        Assert.Superset(new HashSet<string>(["add", "commit", "update-index", "status", "diff"], StringComparer.Ordinal), verbs);
    }

    /// <summary>
    /// A command that goes into submodules is told from one that does not, as git 2.56 was traced to do each: what stages the work tree
    /// unnamed, a stash and an <c>rm</c> do; what names files, a listing of stashes and an entry of the index alone do not.
    /// </summary>
    [Theory]
    [InlineData(true, "add", "-A")]
    [InlineData(true, "add", "-vu", "--", "a.txt")]
    [InlineData(true, "stage", "--all")]
    [InlineData(true, "--literal-pathspecs", "add", "--", ".")]
    [InlineData(true, "commit", "-a", "-m", "x")]
    [InlineData(true, "-c", "a=b", "commit", "-qam", "x")]
    [InlineData(true, "stash")]
    [InlineData(true, "stash", "push", "-q")]
    [InlineData(true, "rm", "--cached", "--", "lib")]
    [InlineData(false, "add", "--", "-A", "a.txt")]
    [InlineData(false, "commit", "-F", "message.txt", "-s")]
    [InlineData(false, "commit", "-ma")]
    [InlineData(false, "stash", "list")]
    [InlineData(false, "update-index", "--force-remove", "--", "lib")]
    [InlineData(false, "status", "--porcelain")]
    public void ACommandThatGoesIntoSubmodules_IsTold(bool goes, params string[] arguments) => Assert.Equal(goes, GoesIntoSubmodules(arguments));

    /// <summary>
    /// Whether git goes into submodules for <paramref name="arguments"/> by itself. Two more depend on what stands, which the publisher
    /// answers before it asks: an <c>add</c> that names a submodule, and a commit with nothing staged.
    /// </summary>
    private static bool GoesIntoSubmodules(IReadOnlyList<string> arguments)
    {
        if (GitHooks.SubcommandAt(arguments) is not (>= 0 and var at))
        {
            return false;
        }

        var rest = arguments.Skip(at + 1).ToList();
        var options = rest.TakeWhile(argument => argument != "--").ToList();

        return arguments[at] switch
        {
            "add" or "stage" => rest.Contains(".") || options.Any(option => option is "--all" or "--update" or "--no-ignore-removal" || Short(option, "Au", string.Empty)),
            "commit" => options.Any(option => option == "--all" || Short(option, "a", "mFCctSu")),
            "stash" => rest is not ["list" or "show" or "drop" or "clear" or "store", ..],
            "rm" => true,
            _ => false,
        };

        // One of the letters wanted in a word of short options, before one that takes the rest of the word as its value.
        static bool Short(string option, string wanted, string valued)
            => option is ['-', not '-', ..] && option.Skip(1).TakeWhile(letter => !valued.Contains(letter, StringComparison.Ordinal)).Any(letter => wanted.Contains(letter, StringComparison.Ordinal));
    }
}
