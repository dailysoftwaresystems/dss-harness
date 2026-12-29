using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Codebase;
using DssHarness.Core.Output;

namespace DssHarness.Core.Agents.Runtime;

public sealed partial class CodebaseGraphTool
{
    /// <summary>The files an answer keeps: what a <c>path</c> narrows it to.</summary>
    /// <param name="Said">What the count of what is kept says of it; empty where nothing is narrowed.</param>
    /// <param name="Files">The files kept, in order; null for every one.</param>
    /// <param name="Holds">Whether a file is kept.</param>
    private sealed record Narrowed(string Said, IReadOnlyList<string>? Files, Func<string, bool> Holds);

    /// <summary>Said of a node nothing written reaches, where code only a generator or the compiler makes names it: that code, by its names, so it is not read as one nothing uses.</summary>
    private static IEnumerable<string> MadeAlone(CodebaseGraphQueries on, GraphCard card, IReadOnlyList<(GraphSide Side, string Kind)> edges)
        => on.MadeNaming(card.Id, edges) is { Count: > 0 } made
            ? [$"named only by code a generator or the compiler makes, in no file here: {string.Join(", ", made.Select(one => ReportText.Printable(one.Name)))}"]
            : [];

    /// <summary><paramref name="card"/> as a file <paramref name="kept"/> holds declares it - itself, or another part of it that stands in one -; null where none does.</summary>
    private static GraphCard? PartIn(CodebaseGraphQueries on, GraphCard card, Narrowed kept)
        => kept.Holds(card.Path) ? card
            : on.PartsOf(card.Id).Where(part => kept.Holds(part.Path)).Select(part => on.Part(card.Id, part.Path)).FirstOrDefault(part => part is not null);

    /// <summary>
    /// What <paramref name="given"/>, a file or a directory relative to the tree, narrows an answer of <paramref name="view"/> to - every file where
    /// it is null -; null where the view holds no file there.
    /// </summary>
    private Narrowed? Narrow(CodebaseGraphQueries view, string? given)
    {
        if (given is null)
        {
            return new(string.Empty, null, _ => true);
        }

        if (Held(view, given) is { } file)
        {
            return new($" in {ReportText.Printable(file)}", [file], path => string.Equals(path, file, StringComparison.Ordinal));
        }

        if (view.FilesUnder(given, _case ??= _places.Paths.ComparisonIn(view.Tree)) is not { } under)
        {
            return null;
        }

        var files = under.ToHashSet(StringComparer.Ordinal);
        return new($" under {DirectoryShown(CodebaseGraphQueries.DirectoryNamed(given))}", [.. files.Order(StringComparer.Ordinal)], files.Contains);
    }

    /// <summary>What an answer narrowed to <paramref name="path"/> says where the view holds no file there.</summary>
    private static string NoFileAt(string path) => $"the view holds no file at '{ReportText.Printable(path)}', nor one under it";

    /// <summary>
    /// The section that shows <paramref name="references"/>, the first of <paramref name="kept"/>: how many there are, in how many files, by the
    /// project or the top directory of each; then, a file once, each node of it that makes one by its handle, and beneath it each line that does,
    /// as its code reads now. Those of a file the step may not read are left out, counted by <paramref name="left"/>. Null where none is kept.
    /// </summary>
    /// <param name="on">The view the answer is made of.</param>
    /// <param name="of">What is counted, as the first line begins; empty where that line begins with the count.</param>
    /// <param name="references">The references, by path, then by the node that makes each, then by line.</param>
    /// <param name="kept">What the answer is narrowed to.</param>
    /// <param name="left">Told of each node left out.</param>
    /// <param name="cancellationToken">Stops the reads of the files.</param>
    private async Task<GraphSection?> ReferencesAsync(CodebaseGraphQueries on, string of, IEnumerable<GraphReference> references, Narrowed kept, Action<GraphCard> left, CancellationToken cancellationToken)
    {
        var files = new List<(string Path, List<GraphReference> References)>();

        foreach (var file in references.Where(reference => kept.Holds(reference.Path)).GroupBy(reference => reference.Path, StringComparer.Ordinal))
        {
            if (MayRead(file.Key))
            {
                files.Add((file.Key, [.. file]));
                continue;
            }

            foreach (var holder in file.DistinctBy(reference => reference.Holder.Id))
            {
                left(holder.Holder);
            }
        }

        if (files.Count == 0)
        {
            return null;
        }

        var count = files.Sum(file => file.References.Count);
        var tiers = files.Select(file => on.TierOf(file.Path)).Distinct(StringComparer.Ordinal).Count();

        // By the project of each file; by its top directory where one project, or none, holds them all.
        var places = files.GroupBy(file => tiers > 1 ? on.TierNameOf(file.Path) : CodebaseGraphQueries.TopDirectory(file.Path), StringComparer.Ordinal)
            .OrderBy(tier => tier.Key, StringComparer.Ordinal)
            .Select(tier => $"{tier.Key} {tier.Sum(file => file.References.Count).ToString(CultureInfo.InvariantCulture)}");
        var entries = new List<GraphEntry>
        {
            new($"{of}{ReportText.Counted(count, "reference")} in {ReportText.Counted(files.Count, "file")}{kept.Said}: {string.Join(", ", places)}", Lines: 0),
        };

        var charsets = CharsetsNow();

        foreach (var (path, made) in files)
        {
            var (lines, _, _) = await ReadLinesAsync(path, cancellationToken, charsets).ConfigureAwait(false);
            var printed = ReportText.Printable(path);
            var block = CodeGraphIds.FileId(path);
            entries.Add(new(printed, GoesOn: printed, Node: block));
            string? holder = null;

            foreach (var reference in made)
            {
                if (holder != reference.Holder.Id)
                {
                    holder = reference.Holder.Id;
                    var sure = CodeConfidences.Unsure(reference.Confidence) ? $" | {reference.Confidence}" : string.Empty;
                    entries.Add(new($"  {reference.Holder.Handle} {ReportText.Printable(on.NameInType(reference.Holder))}{sure}{GraphLines.Through(reference.Through)}", Lines: 0, GoesOn: printed, Node: block));
                }

                if (reference.Line > 0)
                {
                    var code = lines is not null && reference.Line <= lines.Count ? $" {ReportText.Printable(lines[reference.Line - 1].Trim())}" : string.Empty;
                    entries.Add(new($"    {reference.Line.ToString(CultureInfo.InvariantCulture)}{code}", Lines: 0, GoesOn: printed, Node: block));
                }
            }
        }

        return Section(null, entries, RelatedLines);
    }

    /// <summary>
    /// What names <paramref name="symbol"/>, a declaration no node of the view is and that stands outside the repository, by each reference as its
    /// compiler or its file's imports name it (<see cref="CodebaseGraphQueries.OutsideNamed"/>): those <paramref name="relation"/> follows, or, of a
    /// <c>node</c>, every one; each name to ask by where it is several. Null where it is none.
    /// </summary>
    private async Task<GraphToolAnswer?> OutsideAsync(JsonObject input, CodebaseGraphQueries view, GraphOp op, string symbol, string? relation, CancellationToken cancellationToken)
    {
        if (view.Resolve(symbol) is not GraphResolve.NotFound || view.OutsideNamed(symbol) is not { Count: > 0 } names)
        {
            return null;
        }

        var path = Str(input, "path");
        var ask = new JsonObject { ["symbol"] = symbol, ["relation"] = relation, ["path"] = path };

        return await PagedAsync(input, view, op, ask, $"{NameOf(op)} {ReportText.Printable(symbol)}", async (on, token) =>
        {
            if (names.Count > 1)
            {
                return new GraphAnswer(
                    [$"'{ReportText.Printable(symbol)}' is not one name outside the repository: {ReportText.Counted(names.Count, "declaration")} carry it - ask again by one of them"],
                    [Section(null, [.. names.Select(name => new GraphEntry($"  {ReportText.Printable(name)}"))], FindLines)],
                    [],
                    [],
                    []);
            }

            if (Narrow(on, path) is not { } kept)
            {
                return new GraphAnswer([NoFileAt(path!)], [], [], [], []);
            }

            var left = new HashSet<string>(StringComparer.Ordinal);
            var shown = await ReferencesAsync(
                on,
                $"{(relation is null ? string.Empty : $"{relation} of ")}{ReportText.Printable(names[0])}, outside the repository: ",
                on.ReferencesToOutside(names[0], relation is null ? GraphRelations.Naming : GraphRelations.Edges(relation)),
                kept,
                card => left.Add(card.Id),
                token).ConfigureAwait(false);

            var partly = on.NotBound.Of(new(null) { Names = [names[0].Split('.', ':', '\\')[^1]], Holds = kept.Holds, MayRead = MayRead, IsNone = shown is null });

            // One relation gives none of a declaration something names: said, for another way of naming it is no reason to search by text.
            return shown is null
                ? new GraphAnswer([$"{(relation is null ? "nothing names" : $"no node is {relation} of")} '{ReportText.Printable(names[0])}', outside the repository{kept.Said}{(relation is null ? string.Empty : "; node gives whatever names it")}"], [], Notes(left.Count), [], []).Partly(partly, 0)
                : new GraphAnswer([], [shown], Notes(left.Count), [], []).Partly(partly, 0);
        }, cancellationToken).ConfigureAwait(false);
    }
}
