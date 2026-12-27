using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.Text;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A condition imports and exports of a tree's files choose what they name by (<c>if (dart.library.io) 'io.dart'</c>). The analyzer reads each such import
/// as the address its own configuration takes, one of several an app takes by where it runs, so it is asked again with each condition as though it held:
/// each import that asks it written as naming that address alone, at the very place that is written, and every other place of the text where it was.
/// </summary>
internal sealed class DartCondition
{
    /// <summary>A declaration's own words up to its name, where no type stands among them.</summary>
    private static readonly Regex Untyped = LinearRegex.Compile(@"^(?:@\S+\s+)*(?:(?:external|static|late|final|const|var|covariant|abstract)\s+)*(?:get\s+)?\w+\s*(?:[=,;({]|$)");

    private readonly string _condition;
    private readonly IReadOnlyDictionary<string, List<DartChoice>> _choices;

    /// <summary>Each file that reaches one that asks it, by imports at any remove: no other is bound otherwise by it.</summary>
    private readonly HashSet<string> _seeing;

    /// <summary>Each file whose declarations another's stand in place of, and each whose declarations are of types the analyzer infers, which may be another's then.</summary>
    private readonly HashSet<string> _moving;

    /// <summary>Whether one stands in place of a file outside the tree, whose names no file of the tree says.</summary>
    private readonly bool _outside;

    private DartCondition(string condition, IReadOnlyDictionary<string, List<DartChoice>> choices, HashSet<string> seeing, HashSet<string> moving, bool outside)
        => (_condition, _choices, _seeing, _moving, _outside) = (condition, choices, seeing, moving, outside);

    /// <summary>The files that ask it.</summary>
    public IReadOnlyCollection<string> Files => [.. _choices.Keys];

    /// <summary>Each condition the files of a tree ask, in order. Work linear in the files and their imports for each; one look at each file where none asks any.</summary>
    /// <param name="paths">The files.</param>
    /// <param name="factsOf">What is kept of one; null of one that is not there.</param>
    /// <param name="importsOf">Each file of the tree one names, with the address it writes.</param>
    /// <param name="choicesOf">Each import of one whose file a condition chooses.</param>
    public static IReadOnlyList<DartCondition> Of(IReadOnlyList<string> paths, Func<string, DartFileFacts?> factsOf, Func<string, IReadOnlyList<(string Address, string Path)>> importsOf, Func<string, List<DartChoice>> choicesOf)
    {
        var choices = Work.Each(paths).Where(path => factsOf(path) is { Chooses: true }).ToDictionary(path => path, choicesOf, StringComparer.Ordinal);
        var conditions = choices.Values.SelectMany(each => each).SelectMany(choice => choice.Branches).Select(branch => branch.Condition).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        if (conditions.Count == 0)
        {
            return [];
        }

        var importing = Work.Each(paths).SelectMany(path => importsOf(path).Select(import => (import.Path, By: path))).ToLookup(import => import.Path, import => import.By, StringComparer.Ordinal);
        var inferring = Work.Each(paths).Where(path => factsOf(path) is { Infers: true }).ToHashSet(StringComparer.Ordinal);

        return [.. conditions.Select(condition =>
        {
            var asking = choices.Select(file => (file.Key, Choices: file.Value.Where(choice => choice.Branches.Any(branch => branch.Condition == condition)).ToList())).Where(file => file.Choices.Count > 0)
                .ToDictionary(file => file.Key, file => file.Choices, StringComparer.Ordinal);

            // A part sees what its library imports, which it names as its own.
            var seeing = Walked(asking.Keys, path => importing[path].Concat(importsOf(path).Select(import => import.Path).Where(part => factsOf(part) is { Part: true })));
            var stood = asking.SelectMany(file => file.Value.Select(choice => importsOf(file.Key).FirstOrDefault(import => import.Address == choice.Address).Path as string)).ToList();
            var moving = Walked(stood.OfType<string>(), path => importsOf(path).Where(import => factsOf(path)!.Exports.Contains(import.Address, StringComparer.Ordinal) || factsOf(import.Path) is { Part: true }).Select(import => import.Path));
            moving.UnionWith(seeing.Where(inferring.Contains));

            return new DartCondition(condition, asking, seeing, moving, stood.Exists(path => path is null));
        })];

        static HashSet<string> Walked(IEnumerable<string> from, Func<string, IEnumerable<string>> next)
            => Walk.Visit(from, path => path, next, comparer: StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Whether the file at <paramref name="path"/> may be bound otherwise where it holds: it names something of a file another stands in place of, or something the analyzer bound to nothing.</summary>
    /// <param name="path">The file.</param>
    /// <param name="answer">What the analyzer says of it.</param>
    /// <param name="loose">Each place of it that Dart looks up as it runs.</param>
    /// <param name="root">Where the tree stands.</param>
    public bool Moves(string path, DartAnswer answer, IReadOnlySet<int> loose, CodeGraphTreeRoot root)
        => _seeing.Contains(path) && (_outside || loose.Count > 0 || answer.Faults.Count > 0
            || Work.Each(answer.Links.Values).SelectMany(targets => targets).Select(target => target.Place.File).Distinct(StringComparer.Ordinal).Any(file => root.PathOf(file) is { } held && _moving.Contains(held)));

    /// <summary><paramref name="text"/>, of the file at <paramref name="path"/>, as it reads where the condition holds: its other addresses blank, each place and each line where it was.</summary>
    /// <param name="path">One of <see cref="Files"/>.</param>
    /// <param name="text">Its text.</param>
    public string Chosen(string path, string text)
    {
        var chosen = new StringBuilder(text);

        foreach (var choice in _choices[path])
        {
            var branch = choice.Branches.First(branch => branch.Condition == _condition);
            Blank(choice.Start, branch.Start);
            Blank(branch.End, choice.Branches[^1].End);
        }

        return chosen.ToString();

        void Blank(int from, int to)
        {
            for (var at = from; at < to; at++)
            {
                if (chosen[at] is not ('\r' or '\n'))
                {
                    chosen[at] = ' ';
                }
            }
        }
    }

    /// <summary>Whether <paramref name="node"/> is a declaration with no type written, which is of the type the analyzer infers for it.</summary>
    /// <param name="node">A declaration.</param>
    public static bool Infers(ExtractNode node) => node is { Kind: CodeNodeKinds.Member, SubKind: "field" or "getter" or "function" or "method" } && Untyped.IsMatch(node.Signature);
}
