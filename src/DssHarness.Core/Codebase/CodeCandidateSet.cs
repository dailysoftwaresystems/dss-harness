using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The declarations one reference, or one key of data, may be, where the linker is left with several of them, as one node
/// of the graph (<see cref="CodeNodeKinds.Candidates"/>): each reference that may be any of them one edge of its kind to the
/// node, and the node one edge of that kind to each of them, made once a link however many references name the same ones -
/// so a name a thousand declarations share and a thousand references name is two thousand edges, never a million. The
/// node is named by its kind and its members (<see cref="IdOf"/>), so the same declarations are the same node in every
/// view, and a set a declaration joins or leaves is another node.
/// </summary>
public sealed class CodeCandidateSet
{
    /// <summary>What the id of a set of candidates begins with: no language's name is <see cref="CodeNodeKinds.Candidates"/>.</summary>
    private const string Prefix = CodeNodeKinds.Candidates + ":";

    /// <summary>Makes the set of <paramref name="members"/> that an edge of <paramref name="kind"/> stands for.</summary>
    /// <param name="kind">The kind of the edges into it and out of it (<see cref="CodeEdgeKinds"/>): one a set may stand in (<see cref="MayStandIn"/>).</param>
    /// <param name="members">Its members, by id: two or more, each once, in ordinal order.</param>
    public CodeCandidateSet(string kind, IReadOnlyList<string> members)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentNullException.ThrowIfNull(members);

        if (!MayStandIn(kind))
        {
            throw new ArgumentException($"A set of candidates stands in no edge of '{kind}': only in one a reference may ask for, or a test's.", nameof(kind));
        }

        if (members.Count < 2)
        {
            throw new ArgumentException("A set of candidates holds two declarations or more.", nameof(members));
        }

        Kind = kind;
        Members = members;
        Id = IdOf(kind, members);
    }

    /// <summary>Its id: <see cref="IdOf"/> of its kind and its members.</summary>
    public string Id { get; }

    /// <summary>The kind of the edges into it and out of it (<see cref="CodeEdgeKinds"/>).</summary>
    public string Kind { get; }

    /// <summary>Its members, by id: two or more, each once, in ordinal order.</summary>
    public IReadOnlyList<string> Members { get; }

    /// <summary>
    /// The id of the set of <paramref name="members"/> an edge of <paramref name="kind"/> stands for:
    /// <c>candidates:&lt;kind&gt;:&lt;digest&gt;</c>, the digest the SHA-256 of the members' ids in ordinal order, a line
    /// each - so it says the same set the same way in every view and another set otherwise, and is as long whatever the
    /// set holds.
    /// </summary>
    /// <param name="kind">The kind of the edges into it and out of it.</param>
    /// <param name="members">Its members, by id, each once, in ordinal order.</param>
    public static string IdOf(string kind, IReadOnlyList<string> members)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentNullException.ThrowIfNull(members);

        return $"{Prefix}{kind}:{FileContentHash.OfText(string.Join('\n', members))}";
    }

    /// <summary>
    /// Whether a set of candidates may stand in an edge of <paramref name="kind"/>: one a reference may ask for
    /// (<see cref="CodeEdgeKinds.Referenced"/>), which the link finds by name, or a test's, which it makes of a call - the
    /// one rule of which kinds a set is of, which a walk that goes on from a set by its kind reads too.
    /// </summary>
    /// <param name="kind">An edge's kind.</param>
    public static bool MayStandIn(string kind) => kind == CodeEdgeKinds.Tests || CodeEdgeKinds.Referenced.Contains(kind, StringComparer.Ordinal);

    /// <summary>Whether <paramref name="id"/> is the id of a set of candidates (<see cref="IdOf"/>).</summary>
    /// <param name="id">A node's id.</param>
    public static bool IsId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id.StartsWith(Prefix, StringComparison.Ordinal);
    }
}
