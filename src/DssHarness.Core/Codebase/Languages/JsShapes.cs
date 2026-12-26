namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What the grammar of a file's code tells beside its names (<see cref="JsSites"/>), each by where its name stands: what follows a name by the
/// compiler's links goes on by it.
/// </summary>
internal sealed class JsShapes
{
    /// <summary>
    /// Where the name a member is given whole the value of stands, by where the member's own does - <c>{ of: size }</c>, <c>{ size }</c>,
    /// <c>exports.of = size</c> -: the member is what that name is.
    /// </summary>
    public Dictionary<long, long> Given { get; } = [];

    /// <summary>What each name a declaration gives a value is given, by where the name stands.</summary>
    public Dictionary<long, JsValue> Values { get; } = [];

    /// <summary>What each class and interface is built on, in the order the file closes none before it opens.</summary>
    public List<JsBuilt> Built { get; } = [];

    /// <summary>Where the name of each type alias stands that is more than the members it writes: a type the compiler works out.</summary>
    public HashSet<long> Worked { get; } = [];

    /// <summary>Where the call stands that declares a component's model by no name of its own (<c>defineModel()</c>), whose prop Vue's compiler names <c>modelValue</c>; null where none does.</summary>
    public long? Model { get; set; }
}

/// <summary>What a name is given: a function, whose code runs where the name is called, or a value.</summary>
/// <param name="Start">Where it begins.</param>
/// <param name="End">Where it ends.</param>
/// <param name="Function">Whether it is a function.</param>
/// <param name="Names">Where each name stands the value is made of, outside every function and object it is given; none of a function's.</param>
internal sealed record JsValue(long Start, long End, bool Function, IReadOnlyList<long> Names);

/// <summary>What a class or an interface says it is built on.</summary>
/// <param name="Close">Where the brace that closes it stands.</param>
/// <param name="Class">Whether it is a class.</param>
/// <param name="Extends">Whether it is a class that extends something.</param>
/// <param name="Named">Where the last name stands of what a class extends by its name; null where what it extends is made by code, or is nothing.</param>
/// <param name="Listed">Each type a class implements or an interface extends.</param>
internal sealed record JsBuilt(long Close, bool Class, bool Extends, long? Named, IReadOnlyList<JsListed> Listed);

/// <summary>One type a clause lists.</summary>
/// <param name="Written">It, its type's arguments with it, on one line and with no comment.</param>
/// <param name="Name">Where its last name stands.</param>
/// <param name="Arguments">Whether it is given types.</param>
internal sealed record JsListed(string Written, long Name, bool Arguments);

/// <summary>What makes tests where it is called, as one framework names it.</summary>
/// <param name="Made">The framework's word for it: <c>test</c>, <c>describe</c>.</param>
/// <param name="Framework">The framework; null where nothing says which.</param>
internal sealed record JsMade(string Made, string? Framework)
{
    /// <summary>Whether a test it makes is listed by the title it is given; not where a function between may say another.</summary>
    public bool Titled { get; init; } = true;

    /// <summary>Whether it is a library's that nothing leads from to a framework: read as a test for want of a word that says it is none.</summary>
    public bool Library { get; init; }

    /// <summary>Whether the file itself says it is a framework's; where not, it is a word a framework gives with no import, if nothing else declares it.</summary>
    public bool Sure { get; init; } = true;
}

/// <summary>A call in a runner's file of what no framework names, given a title and a function, as a test is: a test, where what it calls makes one.</summary>
/// <param name="At">Where the name called stands.</param>
/// <param name="Own">Whether it is a name the file binds or declares, called in no test: one nothing tells more of, or a library's, may make a test.</param>
/// <param name="OfWord">Whether it is a member of a framework's word, called in no test - <c>it.effect('adds', () => {})</c> -: one a library adds may make a test.</param>
internal readonly record struct JsCandidate(long At, bool Own, bool OfWord);
