using System.Collections.Immutable;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The tags a file, a type or a group puts on each test in it: those of what it is in and then what it adds, each once.
/// What adds none holds those it is in as they are, and each test in it holds the same ones
/// (<see cref="CodeTestNames{T}"/>), so neither costs them again.
/// </summary>
internal sealed class CarriedTags
{
    private readonly ImmutableHashSet<string> _each;

    private CarriedTags(CodeTestNames<string>? tags, ImmutableHashSet<string> each)
    {
        Tags = tags;
        _each = each;
    }

    /// <summary>No tags.</summary>
    public static CarriedTags None { get; } = new(null, ImmutableHashSet.Create<string>(StringComparer.Ordinal));

    /// <summary>Them, in order, as a test is listed by them (<see cref="ExtractTest.Tags"/>); <see langword="null"/> where there are none.</summary>
    public CodeTestNames<string>? Tags { get; }

    /// <summary>These and then each of <paramref name="tags"/> that is none of them; one that is empty is none.</summary>
    /// <param name="tags">The tags added, as they are written.</param>
    public CarriedTags With(IEnumerable<string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);

        var (names, each) = (Tags, _each);

        foreach (var tag in tags)
        {
            if (tag.Length > 0 && !each.Contains(tag))
            {
                names = CodeTestNames<string>.After(names, tag);
                each = each.Add(tag);
            }
        }

        return ReferenceEquals(names, Tags) ? this : new CarriedTags(names, each);
    }
}
