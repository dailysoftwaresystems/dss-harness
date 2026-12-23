using System.Globalization;
using System.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The C# a Razor file holds, read by the C# reader and made part of the host's extract as every markup reader embeds code
/// (<see cref="EmbeddedCode"/>): the C# part's own, for it reads through the C# reader.
/// </summary>
internal static class CSharpEmbedded
{
    /// <summary>
    /// The C# a Razor file holds read as Razor compiles it into one class, by the C# reader: after
    /// <paramref name="head"/> - the class's opening - <paramref name="members"/> as written, and each of
    /// <paramref name="regions"/> - the code its markup holds - a field of its own whose value is a function, its
    /// parameters the names the markup's code declares where the region stands that it names, typed as each is declared,
    /// holding the region's code - its parameters on lines of their own, whose types are no reference of the region's, for
    /// the declaration names each where it stands. A region's code may stand inside another's - an expression in the markup a statement
    /// switches to - so each piece is written on lines of its own and every line the reader names is given back as the
    /// host's line it stands for (<see cref="FileExtract.Relined"/>); the reader's own rules say what the code calls, makes
    /// and uses, each region sees the class's members, and no name one region's code declares is another's. What the
    /// reader makes of it, each field and the function it holds folded into the host's node its region stands for.
    /// </summary>
    /// <param name="language">The host's implementation, whose name prefixes every id.</param>
    /// <param name="path">The host's path.</param>
    /// <param name="lines">Where the host's lines begin.</param>
    /// <param name="lineCount">How many lines the host has (<see cref="CodeFileText.Lines"/>): no line past them is named.</param>
    /// <param name="head">The class's opening.</param>
    /// <param name="members">The class's members as written - its code blocks', a directive's - each where it stands in the host.</param>
    /// <param name="regions">
    /// The regions, each one's code a block's statements in a method of the class: a name one reads or calls by itself -
    /// none of its own, no local's - is the instance's.
    /// </param>
    public static FileExtract Read(string language, string path, CodeLineIndex lines, int lineCount, string head, IReadOnlyList<(long Offset, string Code)> members, IReadOnlyList<CodeRegion> regions)
    {
        var written = new StringBuilder(head);
        var host = new List<int> { 1 };
        var hosts = new Dictionary<string, QualifiedName>(StringComparer.Ordinal);
        var called = new HashSet<string>(StringComparer.Ordinal);
        var given = new HashSet<int>();

        // Each piece on a line of its own, the host's line it begins on said, and each line it breaks the host's next;
        // the lines of a piece that is given (a region's parameters) kept apart.
        void Write(long offset, string code, bool isGiven = false)
        {
            var line = lines.LineAt(Math.Max(offset, 0));

            written.Append('\n').Append(code);
            host.Add(line);

            if (isGiven)
            {
                given.Add(host.Count);
            }

            foreach (var character in code)
            {
                if (character == '\n')
                {
                    host.Add(++line);

                    if (isGiven)
                    {
                        given.Add(host.Count);
                    }
                }
            }
        }

        var member = 0;

        for (var at = 0; at <= regions.Count; at++)
        {
            for (; member < members.Count && (at == regions.Count || members[member].Offset < regions[at].Offset); member++)
            {
                Write(members[member].Offset, members[member].Code);
            }

            if (at == regions.Count)
            {
                break;
            }

            var region = regions[at];
            var name = string.Create(CultureInfo.InvariantCulture, $"__region{at + 1}");

            hosts[name] = region.Node;

            if (region.Called)
            {
                called.Add(name);
            }

            Write(region.Offset, $"object {name} = async ({region.Parameters}) =>", isGiven: true);
            Write(region.Offset, $"{{ {region.Code} }};");
        }

        written.Append(" }");

        // The types a region's parameters are written with are the ones the markup's code declares each name with, which
        // names them where it declares it: the region names none, as the method Razor compiles both into does not - and
        // what names a reference by its place names it where it stands once those are left out.
        var read = CSharpExtractor.Read(language, new CodeFileInput(path, written.ToString()));
        read = read.Kept(reference => reference.Kind != CodeEdgeKinds.References || !given.Contains(reference.Line))
            .Relined(line => FileExtract.LineWithin(host[Math.Clamp(line, 1, host.Count) - 1], lineCount));
        var frames = read.Nodes.Where(node => node.Parent is not null && hosts.ContainsKey(node.Name)).ToDictionary(node => node.Id, node => node.Name);

        // What the reader makes a node of its own inside a region's field - the function the field holds, which is the
        // region's code, and each function that code makes - is the region's code as its field is: the code of the
        // host's node, as Razor compiles it into one of the class's methods. Each node's frame is read once, up the nodes it
        // is made inside, whatever order the reader gives them in.
        var parents = new Dictionary<QualifiedName, QualifiedName>();

        foreach (var node in read.Nodes)
        {
            if (node.Parent is { } parent)
            {
                parents.TryAdd(node.Id, parent);
            }
        }

        var outside = new HashSet<QualifiedName>();

        void Frame(QualifiedName id)
        {
            var path = new List<QualifiedName>();
            string? found = null;

            for (var at = id; ; at = parents[at])
            {
                if (frames.TryGetValue(at, out var known))
                {
                    found = known;
                    break;
                }

                if (outside.Contains(at) || !parents.ContainsKey(at))
                {
                    break;
                }

                path.Add(at);
            }

            foreach (var passed in path)
            {
                if (found is null)
                {
                    outside.Add(passed);
                }
                else
                {
                    frames[passed] = found;
                }
            }
        }

        foreach (var node in read.Nodes)
        {
            Frame(node.Id);
        }

        // A region's own names are what the class's code reads by itself; a handler's call is given what the event gives.
        read = read with
        {
            References = [.. read.References.Select(reference => !frames.TryGetValue(reference.From, out var frame) ? reference
                : reference with
                {
                    Arity = called.Contains(frame) && reference.Kind == CodeEdgeKinds.Calls ? null : reference.Arity,
                    Qualifier = reference is { Qualifier: null, Kind: CodeEdgeKinds.Uses or CodeEdgeKinds.Calls } ? new ExtractQualifier(CodeQualifierKinds.This) : reference.Qualifier,
                })],
        };

        return EmbeddedCode.Folded(read, node => frames.TryGetValue(node.Id, out var frame) ? hosts[frame] : null);
    }
}
