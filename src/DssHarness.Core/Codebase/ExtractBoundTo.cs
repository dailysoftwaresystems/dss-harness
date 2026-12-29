namespace DssHarness.Core.Codebase;

/// <summary>
/// What of a file's last binding says that a change elsewhere may bind the file otherwise (<see cref="ExtractBoundTo"/>), each beside the text it is said of.
/// </summary>
internal enum ExtractBoundToKind
{
    /// <summary>A name a reference of the file names.</summary>
    Name,

    /// <summary>A declaration, by its id, the file is bound to, or gives or takes an edge its compiler says.</summary>
    Id,

    /// <summary>A place where a type the file shows is declared, by the id of what is declared there.</summary>
    Type,

    /// <summary>A test framework's collection the file uses. Of no text.</summary>
    Fixture,

    /// <summary>A reference in error, or to what the graph holds no node of, or the whole file bound to nothing. Of no text.</summary>
    InError,

    /// <summary>That nothing here says what the file is bound to: no extract is held of it, or one that tells no surface. Of no text.</summary>
    Untold,
}

/// <summary>
/// The one reading of what a file is bound to that a choice of the files to bind again asks: the choice asks it of an extract, and the graph's lookups hold each file under it
/// (<see cref="LinkKeeping.HoldsOf"/>), so that a file they do not name is one the choice would not take.
/// </summary>
internal static class ExtractBoundTo
{
    /// <summary>All of it <paramref name="extract"/> says, one of it as often as it does.</summary>
    public static IEnumerable<(ExtractBoundToKind Kind, string Text)> Of(FileExtract extract)
    {
        ArgumentNullException.ThrowIfNull(extract);

        if (extract.Surface is null)
        {
            yield return (ExtractBoundToKind.Untold, string.Empty);
        }

        if (Work.Each(extract.Dynamic).Any(IsInError))
        {
            yield return (ExtractBoundToKind.InError, string.Empty);
        }

        foreach (var reference in Work.Each(extract.References))
        {
            yield return (ExtractBoundToKind.Name, reference.Name);

            if (UsesFixture(reference))
            {
                yield return (ExtractBoundToKind.Fixture, string.Empty);
            }

            foreach (var id in IdsOf(reference))
            {
                yield return (ExtractBoundToKind.Id, id);
            }
        }

        foreach (var edge in Work.Each(extract.Edges ?? []))
        {
            yield return (ExtractBoundToKind.Id, edge.From);
            yield return (ExtractBoundToKind.Id, edge.To);
        }

        foreach (var (id, _) in TypesOf(extract))
        {
            yield return (ExtractBoundToKind.Type, id);
        }
    }

    /// <summary>Whether <paramref name="mark"/> says a reference is in error, or bound to what the graph holds no node of, or that the whole file is bound to nothing.</summary>
    public static bool IsInError(ExtractDynamic mark) => mark.Kind is CodeGraphResolverMarks.InError or CodeGraphResolverMarks.Unplaced or CodeGraphResolverMarks.Unbound;

    /// <summary>Whether <paramref name="reference"/> is a use of a test framework's collection.</summary>
    public static bool UsesFixture(ExtractReference reference) => reference.Qualifier is { Kind: CodeQualifierKinds.Fixture };

    /// <summary>The declarations <paramref name="reference"/> is bound to, by id.</summary>
    public static IEnumerable<string> IdsOf(ExtractReference reference) => (reference.Targets ?? []).Concat(reference.Constructor ?? []);

    /// <summary>Where each node of <paramref name="extract"/> is declared, and each other place one is (<see cref="ExtractSurface.Also"/>).</summary>
    public static IEnumerable<ExtractPlace> PlacesOf(FileExtract extract)
        => Work.Each(extract.Nodes).Where(node => node.At is not null).Select(node => new ExtractPlace(node.Id.Whole(), node.At!.Value)).Concat(Work.Each(extract.Surface?.Also ?? []));

    /// <summary>Those of the places (<see cref="PlacesOf"/>) at which <paramref name="extract"/> shows a type.</summary>
    public static IEnumerable<ExtractPlace> TypesOf(FileExtract extract)
    {
        var at = Work.Each(extract.Surface?.Rows ?? []).Where(row => row.Kind == ExtractSurfaceKinds.Type).Select(row => row.At).ToHashSet();
        return at.Count == 0 ? [] : PlacesOf(extract).Where(place => at.Contains(place.At));
    }
}
