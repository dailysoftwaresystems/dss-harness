using System.Globalization;
using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase;

/// <summary>
/// A declaration's own code as a change of it is told by (<see cref="FileExtract.Codes"/>): a digest of each piece of it, each
/// under what of the declaration it is, in one order whatever order they are written in - so a type's bases sorted, or its
/// parts put in other files, are the same type.
/// </summary>
internal static class CodeOwnCode
{
    /// <summary>What a declaration says and does, a type's head among it: its attributes, its bases, its type parameters.</summary>
    public const char Says = 's';

    /// <summary>What a type's own head does as a value of it is made: its primary constructor, and what that gives its base's.</summary>
    public const char Makes = 'm';

    /// <summary>How a value of a type lies in memory: its fields as they are written, in their order, and what stands between them (<see cref="Laid"/>).</summary>
    public const char Lies = 'l';

    /// <summary>One piece of <paramref name="tokens"/>, of <paramref name="part"/> of its declaration.</summary>
    /// <param name="part"><see cref="Says"/>, <see cref="Makes"/> or <see cref="Lies"/>.</param>
    /// <param name="tokens">The piece's tokens, in order.</param>
    public static string Piece(char part, IEnumerable<string> tokens)
    {
        using var hash = new RunningHash();

        foreach (var token in tokens)
        {
            Work.Step();
            hash.Append(Encoding.UTF8.GetBytes(token));
            hash.Append([0]);
        }

        return $"{part}{hash.Content()}";
    }

    /// <summary>The code <paramref name="pieces"/> make: each piece once, in order.</summary>
    /// <param name="pieces">Pieces (<see cref="Piece"/>).</param>
    public static string Of(IEnumerable<string> pieces) => string.Join(' ', pieces.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

    /// <summary>The own codes several readings of one text tell, as one: each declaration's pieces those of every reading that holds it.</summary>
    /// <param name="readings">Each reading's.</param>
    public static IReadOnlyDictionary<QualifiedName, string> Joined(IEnumerable<IReadOnlyDictionary<QualifiedName, string>> readings)
        => readings.SelectMany(codes => codes).GroupBy(code => code.Key, code => code.Value).ToDictionary(code => code.Key, code => Of(code.SelectMany(Pieces)));

    /// <summary>
    /// <paramref name="read"/> with its own codes as each of <paramref name="builds"/> compiles the file: a declaration every one
    /// compiles alike by its code alone, any other each piece under the build it is of - so a condition that comes to the same
    /// code in each build is no change, and one that gives a build other code, or takes a declaration out of it, is a change of
    /// that declaration.
    /// </summary>
    /// <param name="read">The file's extract.</param>
    /// <param name="builds">Each build by its name, with the file read as it compiles it; one or more.</param>
    public static FileExtract OfBuilds(FileExtract read, IReadOnlyList<(string Name, FileExtract Read)> builds)
    {
        var (codes, orders) = (new Dictionary<QualifiedName, string>(), new List<CodeOrder>());

        foreach (var id in builds.SelectMany(build => build.Read.Codes!.Keys).Distinct().ToList())
        {
            var each = Work.Each(builds).Select(build => (build.Name, Code: build.Read.Codes!.GetValueOrDefault(id))).ToList();
            codes[id] = each.All(build => build.Code == each[0].Code) ? each[0].Code! : Of(each.SelectMany(build => Pieces(build.Code ?? string.Empty).Select(piece => $"{piece}@{Piece(Says, [build.Name])}")));
        }

        foreach (var (name, one) in builds)
        {
            foreach (var order in one.CodeOrders ?? [])
            {
                Work.Step();
                orders.Add(order with { Build = name });
            }
        }

        var outside = builds.Select(build => build.Read.CodeOutside).Distinct(StringComparer.Ordinal).ToList();

        return read with
        {
            Codes = codes,
            CodeOrders = orders,
            CodeOutside = outside.Count == 1 ? outside[0] : Of(builds.Select(build => $"{build.Read.CodeOutside}@{Piece(Says, [build.Name])}")),
        };
    }

    /// <summary>The pieces of <paramref name="code"/>.</summary>
    /// <param name="code">What <see cref="Of"/> made.</param>
    public static IEnumerable<string> Pieces(string code) => code.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// <paramref name="extract"/> with each declaration's own code (<see cref="FileExtract.Codes"/>), and that of the file no
    /// declaration holds (<see cref="FileExtract.CodeOutside"/>), read of <paramref name="tokens"/>: each declaration's are
    /// those that begin on a line of its own (<see cref="CodeHeldLines"/>), or, where its reader says where it is written (<see cref="ExtractNode.Written"/>), those that stand there and in
    /// nothing inside it - but the comma or the semicolon that ends it, which says nothing of it. Linear in the tokens and the declarations.
    /// </summary>
    /// <param name="extract">A file's extract.</param>
    /// <param name="tokens">The file's tokens (<see cref="ICodeGraphExtractor.TokensOf"/>), in order.</param>
    public static FileExtract Told(FileExtract extract, IEnumerable<CodeToken> tokens)
    {
        var beside = new List<CodeToken>();
        var said = new List<CodeToken>();
        var written = new List<string>();

        foreach (var token in tokens)
        {
            if (token.Beside)
            {
                beside.Add(token);
                continue;
            }

            written.Add(token.Text);

            if (!token.Binds)
            {
                said.Add(token);
            }
        }

        var declared = CodebaseGraphChanges.Declared(extract);

        // Each run of a declaration's code by the first and the last of the tokens it holds, in place of its lines.
        var runs = Work.Each(declared).SelectMany(node => node.Written is { } written ? written.Select(run => Run(node, token => token.Place >= run.Start, token => token.Place >= run.End))
            : [Run(node, token => token.Line >= node.Start, token => token.Line > node.End)]).ToList();
        var holding = new CodeHeldLines([.. runs.Where(node => node.Start <= node.End)]);
        var held = new bool[said.Count];
        var codes = new Dictionary<QualifiedName, List<string>>();

        // Each type whose layout is its code, and each of its fields: its own tokens with where each stands.
        var layouts = (extract.CodeOrders ?? []).Where(order => order.Part == CodeOrder.Layout).ToList();
        var lying = layouts.SelectMany(order => Work.Each(order.Members).Select(member => member.Id).Append(order.Type.Whole())).Distinct(StringComparer.Ordinal)
            .ToDictionary(id => id, _ => new List<(int At, string Text)>(), StringComparer.Ordinal);
        var names = declared.Where(node => lying.ContainsKey(node.Id.Whole())).DistinctBy(node => node.Id).ToDictionary(node => node.Id.Whole(), node => node.Name, StringComparer.Ordinal);

        // Each constant of an enumeration, by where its list begins, with where it stands and the value it says.
        var constants = new List<(CodeCounted In, int At, QualifiedName Id, string? Value)>();

        foreach (var node in runs)
        {
            var own = new List<string>();
            var lies = lying.GetValueOrDefault(node.Id.Whole());

            foreach (var (first, last) in node.Start <= node.End ? holding.Of(node).Runs(node.Start, node.End) : [])
            {
                for (var at = first; at <= last; at++)
                {
                    held[at] = true;
                    own.Add(said[at].Text);
                    lies?.Add((at, said[at].Text));
                }
            }

            if (node.Written is not null && own is [.., "," or ";"])
            {
                own.RemoveAt(own.Count - 1);
                lies?.RemoveAt(lies.Count - 1);
            }

            if (!codes.TryGetValue(node.Id, out var pieces))
            {
                codes[node.Id] = pieces = [];
            }

            pieces.Add(Piece(Says, own));

            if (node.Counted is { } counted)
            {
                constants.Add((counted, node.Start, node.Id, own.IndexOf("=") is var says and >= 0 ? Piece(Says, own.Skip(says + 1)) : null));
            }

            // What a member holds is told from what else it says by no reader of tokens: a value it is made with is among it.
            if (node.Kind == CodeNodeKinds.Member)
            {
                pieces.Add(Piece(Makes, own));
            }
        }

        // One that says no value is as many past the last before it that says one, or past none, so one put before it is a change of it.
        foreach (var list in constants.GroupBy(constant => constant.In.List))
        {
            var (from, past) = (string.Empty, 0);

            foreach (var constant in list.OrderBy(constant => constant.At))
            {
                Work.Step();
                (from, past) = constant is { Value: { } value, In.Always: false } ? (value, 0) : (from, past + 1);

                if (constant.Value is null || constant.In.Always)
                {
                    codes[constant.Id].Add(Piece(Says, [from, string.Create(CultureInfo.InvariantCulture, $"+{past}")]));
                }
            }
        }

        // A field put in, taken out, moved or given another type is another layout, which each value of the type has and no name of the field says.
        foreach (var order in layouts)
        {
            (codes.TryGetValue(order.Type, out var pieces) ? pieces : codes[order.Type] = []).Add(Piece(Lies,
                [.. order.Points ? ["virtual"] : (string[])[], .. Laid(lying[order.Type.Whole()], [.. order.Members.Select(field => (names[field.Id], lying[field.Id]))])]));
        }

        var outside = said.Where((_, at) => !held[at]).Select(token => token.Text).ToList();

        return extract with
        {
            CodeOrders = extract.CodeOrders?.Where(order => order.Part != CodeOrder.Layout).ToList(),
            Codes = codes.ToDictionary(code => code.Key, code => Of(code.Value)),
            CodeWhole = Piece(Says, said.Select(token => token.Text)),
            CodeOutside = outside.Count == 0 ? string.Empty : Piece(Says, outside),
            CodeWritten = Piece(Says, written),
            BesideCode = Piece(Says, beside.OrderBy(token => token.Line).Select(token => token.Text)),
        };

        ExtractNode Run(ExtractNode node, Func<CodeToken, bool> begun, Func<CodeToken, bool> past)
            => node with { Start = Walks.Bisect.First(said.Count, at => begun(said[at])), End = Walks.Bisect.First(said.Count, at => past(said[at])) - 1 };
    }

    /// <summary>
    /// What says how a value of a type lies: its fields in their order, each by all of its code but the value it is given, which
    /// is told as what makes a value of its type - and the type's own code where it stands among them, so a field put into a
    /// union or out of one, or behind a width that names no field, lies otherwise. Work linear in both.
    /// </summary>
    /// <param name="type">The type's own tokens, each with where it stands.</param>
    /// <param name="fields">Each field's name, after which its value stands, and its tokens, in the fields' order.</param>
    private static IEnumerable<string> Laid(List<(int At, string Text)> type, IReadOnlyList<(string Name, List<(int At, string Text)> Tokens)> fields)
    {
        var next = 0;

        foreach (var (name, field) in fields)
        {
            for (; field.Count > 0 && next < type.Count && type[next].At < field[^1].At; next++)
            {
                yield return type[next].Text;
            }

            var (named, depth) = (false, 0);

            foreach (var (_, text) in Work.Each(field).TakeWhile(token => !named || depth > 0 || token.Text is not ("=" or "{")))
            {
                named |= text == name;
                depth += text switch { "(" or "[" => 1, ")" or "]" => -1, _ => 0 };
                yield return text;
            }

            yield return ";";
        }

        for (; next < type.Count; next++)
        {
            yield return type[next].Text;
        }
    }
}

/// <summary>What a constant of an enumeration is counted in (<see cref="ExtractNode.Counted"/>).</summary>
/// <param name="List">Where the list that holds it begins in the file's text, which each constant of the list says alike.</param>
/// <param name="Always">Whether its place says what it is even where it says a value; else it counts from the last before it that says one, by <c>=</c>.</param>
internal readonly record struct CodeCounted(long List, bool Always = false);

/// <summary>
/// The members of one part of a type whose order is code, in the order they are written in (<see cref="FileExtract.CodeOrders"/>).
/// </summary>
/// <param name="Type">The type; of <see cref="Listed"/>, the member that lists them where its language gives the type one.</param>
/// <param name="Build">The build that compiles them so, where the file's conditions are told build by build; empty where all do.</param>
/// <param name="Part">What their order is of: <see cref="Static"/>, <see cref="Making"/>, <see cref="Layout"/>, <see cref="Listed"/> or <see cref="Printed"/>.</param>
/// <param name="Members">Each member by its id, with whether where it stands may say what it is: what it is given names or makes something.</param>
internal sealed record CodeOrder(QualifiedName Type, string Build, char Part, IReadOnlyList<(string Id, bool Reads)> Members)
{
    /// <summary>Of a layout, whether a value begins with where its type's virtual functions are, which its first one puts there.</summary>
    public bool Points { get; init; }

    /// <summary>The static members given a value, which are given it in order as the type is first used.</summary>
    public const char Static = 's';

    /// <summary>The members of a value given one, in order as it is made.</summary>
    public const char Making = 'm';

    /// <summary>The fields of a value, where they stand in memory in the order they are written in: a file's tokens are told with them (<see cref="CodeOwnCode.Lies"/>), and no change is.</summary>
    public const char Layout = 'l';

    /// <summary>The constants of an enumeration its language lists in the order they are written in - PHP's <c>cases()</c>, Dart's <c>values</c>, a Python enum gone through: one put in, taken out or moved is another list.</summary>
    public const char Listed = 'e';

    /// <summary>The members of a record its compiler prints, in the order they are written in.</summary>
    public const char Printed = 'p';

    /// <summary>
    /// Each of <paramref name="now"/> whose place may say what it is and that stands otherwise than before to another both hold:
    /// before one it stood after, or after one it stood before. Work linear in both.
    /// </summary>
    /// <param name="then">The members before, by their ids now, in order.</param>
    /// <param name="now">The members now, in order.</param>
    public static IEnumerable<string> Otherwise(IEnumerable<string> then, IReadOnlyList<(string Id, bool Reads)> now)
    {
        var places = Work.Each(then).Select((id, at) => (id, at)).ToDictionary(one => one.id, one => one.at, StringComparer.Ordinal);
        var both = Work.Each(now).Where(one => places.ContainsKey(one.Id)).Select(one => (one.Id, one.Reads, At: places[one.Id])).ToList();
        var least = new int[both.Count + 1];
        least[both.Count] = int.MaxValue;

        for (var at = both.Count - 1; at >= 0; at--)
        {
            least[at] = Math.Min(least[at + 1], both[at].At);
        }

        var most = -1;

        for (var at = 0; at < both.Count; at++)
        {
            if (both[at].Reads && (most > both[at].At || least[at + 1] < both[at].At))
            {
                yield return both[at].Id;
            }

            most = Math.Max(most, both[at].At);
        }
    }
}
