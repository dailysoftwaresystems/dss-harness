using System.Text.Json;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;

namespace DssHarness.Tests;

/// <summary>
/// Holds two givers of a view's lookups to each other (<see cref="IGraphLookups"/>): every question of the seam, asked of both of
/// each node, name, word, path and handle one of them holds and of some neither does, answered alike and in the same order.
/// </summary>
internal static class GraphLookupsAlike
{
    /// <summary>
    /// The whole link that the lookups on disk hold of the graph as its manifest stands: every node and edge, each count and sign; null
    /// where no record of them is there.
    /// </summary>
    public static CodeGraphSymbolsFile? Whole(IFileSystem files, OrchestratorLayout run, string graph)
    {
        if (!File.Exists(run.GraphLookupsFile(graph)))
        {
            return null;
        }

        var record = JsonStateFile.Read<GraphLookupsRecord>(files, run.GraphLookupsFile(graph))!;
        var kept = new GraphLookupsKept([.. record.Files.Select(file => new GraphLookupsLayer(file.Name, new GraphTables(files, Path.Combine(run.GraphLookupsDirectory, file.Name))))], record.Made);
        return Whole(kept);
    }

    /// <summary>The whole link that <paramref name="kept"/> holds.</summary>
    public static CodeGraphSymbolsFile Whole(GraphLookupsKept kept)
    {
        var lookups = new GraphLookupsFile(kept, _ => null, () => throw new InvalidOperationException("the lookups do not read"), why => throw new InvalidDataException(why));
        var nodes = lookups.EveryNode().ToList();

        return CodeGraphSymbolsFile.Of(
            CodeGraphManifest.CurrentSchema,
            kept.Made.Graph,
            kept.Made.Linker,
            nodes.Select(node => new CodeGraphSymbol(node.Id, node.Kind, [.. node.Paths.Select(lookups.PathAt)]) { Names = node.Names, Set = node.Set }),
            [.. nodes.SelectMany(node => lookups.Out(node.Id))],
            nodes.Where(node => node.External > 0).ToDictionary(node => node.Id, node => node.External, StringComparer.Ordinal),
            nodes.Where(node => node.Signs.Count > 0).ToDictionary(node => node.Id, node => node.Signs, StringComparer.Ordinal));
    }

    /// <summary>Each question <paramref name="held"/> and <paramref name="read"/> answer otherwise, with what each says; none where they are alike.</summary>
    /// <param name="held">The lookups of a view made in this process.</param>
    /// <param name="read">The other giver's.</param>
    /// <param name="handles">The handle of each node, by its id.</param>
    /// <param name="files">The path of each file of the view.</param>
    public static IEnumerable<string> Differences(GraphLookupsHeld held, IGraphLookups read, IReadOnlyDictionary<string, string> handles, IEnumerable<string> files)
    {
        const string None = "none:such.thing";

        string[] ids = [.. handles.Keys, None];
        string[] paths = [.. files, "no/such.file"];
        var asked = new List<(string Question, Func<IGraphLookups, object?> Of)>
        {
            ("graph", of => of.Graph),
            ("ids", of => of.Ids),
            ("sets", of => of.Sets.Select(Text)),
            ("kinds", of => CodeNodeKinds.Extracted.Concat([CodeNodeKinds.File, CodeNodeKinds.Project, CodeNodeKinds.Files, CodeNodeKinds.Candidates, "none"]).Select(kind => $"{kind}: {string.Join(",", of.OfKind(kind))}")),
            ("named", of => of.Named),
            ("like", of => of.Like(name => name.Contains('a'), name => name.Contains("te", StringComparison.Ordinal))),
            ("like none", of => of.Like(_ => false, _ => false)),
            ("literals", of => of.Literals.OrderBy(file => file.Path, StringComparer.Ordinal).Select(file => $"{file.Path}: {string.Join(" ", file.Literals.Select(literal => $"{literal.Value}@{string.Join(",", literal.Places)}"))}")),
            ("extracts", of => of.Extracts.Select(file => file.Key).Order(StringComparer.Ordinal)),
            ("unheld", of => of.Unheld.Order(StringComparer.Ordinal)),
            ("untold", of => of.Untold),
            ("answering", of => Enum.GetValues<GraphFileAnswers>().Where(asked => asked != GraphFileAnswers.Generators).Select(asked => $"{asked}: {string.Join(",", of.Answering(asked))}")),
        };

        foreach (var id in ids)
        {
            asked.Add(($"kind of {id}", of => $"{of.KindOf(id)} {of.Holds(id)}"));
            asked.Add(($"symbol {id}", of => new[] { of.Symbol(id), of.SetOf(id), of.CandidatesOf(id), of.GeneratedOf(id) }.Select(Text)));
            asked.Add(($"declared {id}", of => of.Declared(id).Select(Text)));
            asked.Add(($"speaking {id}", of => Text(of.Speaking(id))));
            asked.Add(($"declared in its files {id}", of => (held.Symbol(id)?.Paths ?? ["no/such.file"]).Select(path => $"{of.IsPartIn(id, path)} {Text(of.DeclaredIn(id, path))}")));
            asked.Add(($"parts {id}", of => of.OtherParts(id)));
            asked.Add(($"out {id}", of => of.Out(id)));
            asked.Add(($"in {id}", of => of.In(id)));
            asked.Add(($"saying {id}", of => of.Saying(id)));
            asked.Add(($"says {id}", of => $"{of.External(id)} {string.Join(",", of.Signs(id))} {of.IsTestByType(id)} {string.Join(",", of.Words(id))} {string.Join(",", of.MarksOf(id))}"));
        }

        foreach (var path in paths)
        {
            asked.Add(($"file {path}", of => $"{of.IsTestFile(path)} {string.Join(",", of.InFile(path))} {string.Join(",", of.Unplaced(path))}"));
            asked.Add(($"said of {path}", of => of.Said(path) is { } said ? $"{said.Bound} {said.Dynamic} {string.Join(",", said.Marks)} {string.Join(",", said.Lacks)}" : "none"));
            asked.Add(($"unsaid in {path}", of => of.Unsaid(path) is var unsaid ? new[] { unsaid.Makes, unsaid.Names, unsaid.Runs }.Select(kind => string.Join(" ", kind.Order())).Append(string.Join(" ", unsaid.Foreign.Order(StringComparer.Ordinal))) : null));
            asked.Add(($"saying what {path} declares none of", of => held.Unsaid(path).Foreign.Order(StringComparer.Ordinal).Select(id => $"{id}: {string.Join(",", of.Saying(id))}")));
            asked.Add(($"making in {path}", of => of.Making(path)));
        }

        asked.AddRange(handles.Values.Append("none").Select(handle => ($"handle {handle}", (Func<IGraphLookups, object?>)(of => of.Handled(handle)))));
        asked.AddRange(Names(held.ByQualified).Select(name => ($"qualified {name}", (Func<IGraphLookups, object?>)(of => of.Qualified(name)))));
        asked.AddRange(Names(held.BySimple).Select(name => ($"simple {name}", (Func<IGraphLookups, object?>)(of => of.Simple(name)))));
        asked.AddRange(Names(held.ByLoose).Select(name => ($"loose {name}", (Func<IGraphLookups, object?>)(of => of.Loose(name)))));
        asked.AddRange(held.EveryReference.Select(name => name.Key).Append(None).Select(name => ($"references {name}", (Func<IGraphLookups, object?>)(of => of.References(name)))));
        asked.AddRange(held.EveryReference.Select(name => name.Key).Append(None).Select(name => ($"files naming {name}", (Func<IGraphLookups, object?>)(of => of.FilesNaming(name)))));
        asked.AddRange(held.EveryLeftOut.Select(name => name.Key).Append(None).Select(name => ($"files leaving out {name}", (Func<IGraphLookups, object?>)(of => of.FilesLeavingOut(name)))));
        asked.AddRange(held.EveryOutsideAsked.Select(name => name.Key).Append(None).Select(name => ($"outside asked {name}", (Func<IGraphLookups, object?>)(of => of.OutsideAsked(name)))));
        asked.AddRange(held.EveryOutsideMade.Keys.Append(None).Select(name => ($"outside made {name}", (Func<IGraphLookups, object?>)(of => of.OutsideMade(name)))));
        asked.AddRange(held.Frequencies.Keys.Append("nosuchword").Select(word => ($"weight {word}", (Func<IGraphLookups, object?>)(of => of.WeightOf(word)))));

        // The words of every so many nodes, asked together, a word none holds beside them, and two of two nodes.
        var words = held.Named.Where((_, at) => at % (1 + (handles.Count / 20)) == 0).Select(named => GraphLookupsHeld.WordsOf(named).Distinct(StringComparer.Ordinal).ToArray()).Where(each => each.Length > 0).ToList();
        asked.AddRange(words.Select(each => ($"worded {string.Join(" ", each)}", (Func<IGraphLookups, object?>)(of => of.Worded(each)))));
        asked.AddRange(words.Zip(words.Skip(1), (one, next) => new[] { one[0], next[0] }).Append(["nosuchword"]).Select(each => ($"worded {string.Join(" ", each)}", (Func<IGraphLookups, object?>)(of => of.Worded(each)))));

        foreach (var (question, of) in asked)
        {
            var (one, other) = (Said(of(held)), Said(of(read)));

            if (one != other)
            {
                yield return $"{question}: '{one}' and '{other}'";
            }
        }

        static IEnumerable<string> Names(ILookup<string, string> by) => by.Select(name => name.Key).Append(None);
    }

    private static string Said(object? answer) => answer is System.Collections.IEnumerable each and not string ? string.Join('\n', each.Cast<object>()) : $"{answer}";

    private static string Text(CodeGraphSymbolEntry? symbol) => symbol is null ? "none" : JsonSerializer.Serialize(symbol, JsonStateFile.LineOptions);

    private static string Text(CodebaseGraphQueries.NodeAt? at) => at is null ? "none" : $"{at.Path} {JsonSerializer.Serialize(at.Node, JsonStateFile.LineOptions)}";
}
