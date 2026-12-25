using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Anchors;

/// <summary>
/// Both registries as they were last read, for a caller that asks of them again and again
/// (<see cref="IAnchorRegistryService.HoldAsync"/>): each row by its id, found at the cost of one look. Nothing writes
/// through it, and nothing it holds is ever changed.
/// </summary>
public sealed class AnchorRegistriesHeld
{
    internal AnchorRegistriesHeld(HarnessContext context, StandingRead<Reading> kept) => (Context, Kept) = (context, kept);

    /// <summary>Every row, by its id: where an id has more than one, the first, pending before done.</summary>
    public IReadOnlyDictionary<string, AnchorRow> Rows => Kept.Read.Rows;

    /// <summary>The repository, as this asking found it.</summary>
    internal HarnessContext Context { get; }

    /// <summary>What was read, kept while the files stand.</summary>
    internal StandingRead<Reading> Kept { get; }

    /// <summary>
    /// One reading of both registries, as one moment: each row found by its id at the cost of one look. A batch puts each
    /// row it places through its own reading (<see cref="Add"/>, <see cref="Change"/>), so the rows after it are weighed
    /// against the registries as it left them, and neither is parsed again.
    /// </summary>
    internal sealed class Reading
    {
        private readonly Dictionary<string, List<(AnchorEntry Entry, AnchorRegistryDocument Document)>> _byId = new(AnchorIdMatch.Comparer);
        private readonly Dictionary<string, AnchorRow> _rows = new(AnchorIdMatch.Comparer);

        /// <summary>The ids of the rows by the two segments they begin with; null until asked for (<see cref="Beginning"/>).</summary>
        private Dictionary<string, HashSet<string>>? _beginning;

        /// <summary>Every row of <paramref name="pending"/> and <paramref name="done"/>, by its id.</summary>
        /// <param name="registries">Where they were read.</param>
        /// <param name="rules">How the ids of their rows were read.</param>
        /// <param name="pending">The pending registry.</param>
        /// <param name="done">The done registry.</param>
        public Reading(AnchorRegistries registries, AnchorIdRules rules, AnchorRegistryDocument pending, AnchorRegistryDocument done)
        {
            (Registries, Rules, Pending, Done) = (registries, rules, pending, done);

            foreach (var (registry, document) in new[] { (registries.Pending, pending), (registries.Done, done) })
            {
                foreach (var row in Work.Each(document.Rows))
                {
                    Put(row, registry, document);
                }
            }
        }

        /// <summary>Where they were read.</summary>
        public AnchorRegistries Registries { get; }

        /// <summary>How the ids of their rows were read.</summary>
        public AnchorIdRules Rules { get; }

        /// <summary>The pending registry.</summary>
        public AnchorRegistryDocument Pending { get; }

        /// <summary>The done registry.</summary>
        public AnchorRegistryDocument Done { get; }

        /// <summary>The first row of each id.</summary>
        public IReadOnlyDictionary<string, AnchorRow> Rows => _rows;

        /// <summary>Every row of <paramref name="id"/>, and the document each is in.</summary>
        /// <param name="id">The id.</param>
        public IReadOnlyList<(AnchorEntry Entry, AnchorRegistryDocument Document)> Of(string id) => _byId.GetValueOrDefault(id) ?? [];

        /// <summary>The ids of the rows whose first two segments are those of <paramref name="id"/>, in order: gone over once, as it is first asked.</summary>
        /// <param name="id">The id.</param>
        public IReadOnlyList<string> Beginning(string id)
        {
            if (_beginning is null)
            {
                _beginning = new(StringComparer.Ordinal);

                foreach (var held in Work.Each(_rows.Keys))
                {
                    Begins(held);
                }
            }

            return NamespaceOf(id) is { } named && _beginning.TryGetValue(named, out var ids) ? [.. ids.Order(StringComparer.Ordinal)] : [];
        }

        /// <summary>Adds the line <paramref name="row"/>, a new row's, to <paramref name="registry"/>.</summary>
        /// <param name="registry">The registry.</param>
        /// <param name="row">The row's line.</param>
        public void Add(AnchorRegistry registry, string row)
        {
            var document = DocumentOf(registry);
            Put(document.AppendRow(row), registry, document);
        }

        /// <summary>Makes <paramref name="existing"/>, the one row of its id, the line <paramref name="row"/>, moving it to <paramref name="destination"/> where it is in the other.</summary>
        /// <param name="existing">The row, as <see cref="Of"/> gives it.</param>
        /// <param name="destination">The registry it belongs in now.</param>
        /// <param name="row">The row's line.</param>
        public void Change(AnchorEntry existing, AnchorRegistry destination, string row)
        {
            var source = DocumentOf(existing.Registry);
            _ = _byId.Remove(existing.Row.Id);
            _ = _rows.Remove(existing.Row.Id);

            if (destination.Kind == existing.Registry.Kind)
            {
                Put(source.ReplaceRow(existing.Row, row), destination, source);
                return;
            }

            source.RemoveRow(existing.Row);
            Add(destination, row);
        }

        /// <summary>The document of <paramref name="registry"/>.</summary>
        /// <param name="registry">One of the two.</param>
        public AnchorRegistryDocument DocumentOf(AnchorRegistry registry) => registry.Kind == AnchorRegistryKind.Pending ? Pending : Done;

        private void Put(AnchorRow row, AnchorRegistry registry, AnchorRegistryDocument document)
        {
            if (!_byId.TryGetValue(row.Id, out var ofId))
            {
                _byId[row.Id] = ofId = [];
                _rows[row.Id] = row;
                Begins(row.Id);
            }

            ofId.Add((new AnchorEntry(row, registry), document));
        }

        /// <summary>Keeps <paramref name="id"/> among those that begin as it does, once any was asked for.</summary>
        private void Begins(string id)
        {
            if (_beginning is not null && NamespaceOf(id) is { } named)
            {
                if (!_beginning.TryGetValue(named, out var ids))
                {
                    _beginning[named] = ids = new(StringComparer.Ordinal);
                }

                _ = ids.Add(id);
            }
        }

        /// <summary>The first two segments of <paramref name="id"/>; null where it has fewer.</summary>
        private static string? NamespaceOf(string id)
            => id.IndexOf('-', StringComparison.Ordinal) is var first && first < 0 ? null
                : id.IndexOf('-', first + 1) is var second && second < 0 ? id : id[..second];
    }
}
