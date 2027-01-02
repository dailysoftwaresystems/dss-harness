namespace DssHarness.Core.Codebase;

/// <summary>
/// What reads a variable of a file whose tests a change leaves another value in as the file is loaded: a group's body, and in
/// Python a class's, runs then, before any test does, so what it gives a variable declared outside it - itself, or by a
/// function of the file it calls there (<see cref="ExtractNode.AtLoad"/>) - every test that reads that variable meets, whichever group it is in. Where the
/// statements that give it one are others than they were, or in another order, a group taken out or added among that, each
/// node of the file that reads it is reached.
/// </summary>
/// <remarks>
/// What a hook or a test gives a variable reaches another test only by the order they run in: that is not followed. Neither is
/// a variable another file declares. What the file's own top does changes the file itself, and needs none of this.
/// </remarks>
internal static class CodebaseAffectedLoaded
{
    /// <summary>What reads such a variable, by id, by the change of each file it is in: one of a node that gives it otherwise, where a change names that.</summary>
    /// <param name="before">The view before the changes.</param>
    /// <param name="after">The view after them.</param>
    /// <param name="changes">The changes.</param>
    public static IReadOnlyDictionary<GraphAffecting, IReadOnlyList<string>> Of(CodebaseGraphQueries before, CodebaseGraphQueries after, IReadOnlyList<GraphAffecting> changes)
    {
        var reading = new Dictionary<GraphAffecting, IReadOnlyList<string>>();

        foreach (var file in changes.Where(change => !change.Rebound).GroupBy(change => change.Path, StringComparer.Ordinal))
        {
            Work.Step();

            if (before.ExtractOf(file.Key) is not { } then || after.ExtractOf(file.Key) is not { } now)
            {
                continue;
            }

            var (was, made) = (Given(then), Given(now));
            var otherwise = was.Keys.Union(made.Keys).Where(name => !Values(was, name).SequenceEqual(Values(made, name), StringComparer.Ordinal)).ToHashSet();

            if (otherwise.Count == 0)
            {
                continue;
            }

            var members = new ExtractMembers(now.Nodes, now.References);

            // What only gives it one meets the one it had in some languages alone.
            var meets = otherwise.Where(member => after.Files[file.Key].Language is { } language && CodeGraphExtractors.OfThisBuild.Find(language) is { } reader && members[member].Any(reader.GivingMeets)).ToHashSet();

            // One of a type's, reached through what the file says no type of, is told by its name.
            var reached = otherwise.Where(member => member.On is not null).Select(member => member.Name).ToHashSet(StringComparer.Ordinal);
            var readers = Work.Each(now.References)
                .Where(reference => members.Of(reference).Any((reference.Gives ? meets : otherwise).Contains) || (!reference.Gives && (reference.Qualifier is { Kind: CodeQualifierKinds.Value, Name: null } && reached.Contains(reference.Name))))
                .Select(reference => reference.From.Whole())
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (readers.Count > 0)
            {
                var giving = otherwise.SelectMany(name => (was.GetValueOrDefault(name) ?? []).Concat(made.GetValueOrDefault(name) ?? [])).Select(one => one.Node).ToHashSet(StringComparer.Ordinal);
                reading[file.FirstOrDefault(change => change.Id is { } id && giving.Contains(id)) ?? file.First()] = readers;
            }
        }

        return reading;

        static IEnumerable<string> Values(Dictionary<ExtractMember, List<(string Node, string Of)>> given, ExtractMember name) => (given.GetValueOrDefault(name) ?? []).Select(one => one.Of);
    }

    /// <summary>
    /// Each statement that gives a variable of <paramref name="extract"/> a value as the file is loaded, by the variable, in the
    /// order of the groups and the classes, with what holds it: its own, then those of each function it calls, one once however many
    /// call it. What a test's own code does it does as the test runs, never then.
    /// </summary>
    private static Dictionary<ExtractMember, List<(string Node, string Of)>> Given(FileExtract extract)
    {
        var given = new Dictionary<ExtractMember, List<(string Node, string Of)>>();
        var groups = Work.Each(extract.Nodes).Where(node => node.AtLoad is not null && (node.SubKind == "testGroup" || node.Kind == CodeNodeKinds.Type)).ToList();

        if (groups.Count == 0)
        {
            return given;
        }

        var members = new ExtractMembers(extract.Nodes, extract.References);

        foreach (var node in Walks.Walk.Visit(groups, node => node.Id.Whole(), node => node.AtLoad!.Where(does => does.Of is null).SelectMany(does => members[new(does.On, does.Name)]).Where(called => called.AtLoad is not null), comparer: StringComparer.Ordinal))
        {
            foreach (var does in Work.Each(node.AtLoad!))
            {
                if (does.Of is { } of)
                {
                    var name = new ExtractMember(does.On, does.Name);
                    (given.TryGetValue(name, out var statements) ? statements : given[name] = []).Add((node.Id.Whole(), of));
                }
            }
        }

        return given;
    }
}
