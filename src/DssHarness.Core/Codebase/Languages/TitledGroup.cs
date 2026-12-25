namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A group of tests a call makes with a title - Pest's <c>describe</c>, Dart's <c>group</c> - as what a runner reads of it
/// for each test in it. It holds its own name after those of the groups around it (<see cref="CodeTestNames{T}"/>), and
/// what they all say of a test: what it says itself with what the one around it holds, which it holds too where it adds
/// nothing, so groups nested any depth cost what each adds.
/// </summary>
internal sealed class TitledGroup
{
    private readonly CodeTestNames<string?>? _names;
    private readonly bool _cases;
    private readonly CarriedTags _tags;

    /// <summary>The group a call makes.</summary>
    /// <param name="around">The group it is in; none where it is in none.</param>
    /// <param name="title">Its title; <see langword="null"/> where code makes it, and one that is empty says none.</param>
    /// <param name="cases">Whether what it is given makes several cases of each test in it.</param>
    /// <param name="tags">The tags it gives each test in it.</param>
    public TitledGroup(TitledGroup? around, string? title, bool cases, IReadOnlyList<string> tags)
        : this(CodeTestNames<string?>.After(around?._names, string.IsNullOrEmpty(title) ? null : title), cases || around?._cases == true, Carried(around).With(tags))
    {
    }

    private TitledGroup(CodeTestNames<string?>? names, bool cases, CarriedTags tags)
    {
        _names = names;
        _cases = cases;
        _tags = tags;
    }

    /// <summary>
    /// What a test or a group made in a function its caller calls stands in: the groups written around it there, then those
    /// the caller runs it in, which the caller's code makes - a title no text says, so a runner's names it is listed by
    /// are known only so far (<see cref="ExtractTest.Groups"/>), whatever groups are around the call.
    /// </summary>
    /// <param name="written">The group written around it; none where none is.</param>
    public static TitledGroup InCaller(TitledGroup? written) => new(written, title: null, cases: false, []);

    /// <summary>What a whole file's tests are in where the file itself gives each of them <paramref name="tags"/>: a group with no name.</summary>
    /// <param name="tags">The tags.</param>
    public static TitledGroup OfFile(IReadOnlyList<string> tags) => new(null, cases: false, CarriedTags.None.With(tags));

    /// <summary>
    /// What a runner lists a test by that stands in <paramref name="group"/>: the titles of the groups around it, outermost
    /// first, its own name, whether it or a group of it has several cases, and each tag once, the groups' before its own.
    /// </summary>
    /// <param name="frameworks">The frameworks it may be written for (<see cref="CodeTestFrameworks"/>).</param>
    /// <param name="group">The group it stands in; none where it stands in none.</param>
    /// <param name="name">Its name; <see langword="null"/> where code makes it, and one that is empty says none.</param>
    /// <param name="cases">Whether what it is given itself makes several cases of it.</param>
    /// <param name="tags">The tags it carries itself.</param>
    public static ExtractTest Test(IReadOnlyList<string> frameworks, TitledGroup? group, string? name, bool cases, IReadOnlyList<string> tags)
        => new(frameworks)
        {
            Groups = group?._names,
            Name = string.IsNullOrEmpty(name) ? null : name,
            Cases = cases || group?._cases == true,
            Tags = Carried(group).With(tags).Tags,
        };

    private static CarriedTags Carried(TitledGroup? group) => group?._tags ?? CarriedTags.None;
}
