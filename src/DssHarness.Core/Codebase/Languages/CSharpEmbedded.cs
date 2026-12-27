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
    /// <paramref name="regions"/> - the code its markup holds - a field of its own whose value is a function holding the
    /// region's code. A region's code may stand inside another's - an expression in the markup a statement
    /// switches to - so each piece is written on lines of its own and every line the reader names is given back as the
    /// host's line it stands for (<see cref="FileExtract.Relined"/>): what the code writes, the paths it makes and the texts it
    /// holds, each by the host's node its region stands for, into which the field and the function it holds are folded. What
    /// its names are of is the compiler's to say, never this reading's.
    /// </summary>
    /// <param name="language">The host's implementation, whose name prefixes every id.</param>
    /// <param name="unit">The build unit the class is compiled into, which names what it declares; null where none is known, and the host's implementation's name does.</param>
    /// <param name="path">The host's path.</param>
    /// <param name="lines">Where the host's lines begin.</param>
    /// <param name="lineCount">How many lines the host has (<see cref="CodeFileText.Lines"/>): no line past them is named.</param>
    /// <param name="head">The class's opening.</param>
    /// <param name="members">The class's members as written - its code blocks', a directive's - each where it stands in the host.</param>
    /// <param name="regions">The regions, each one's code a block's statements in a method of the class.</param>
    public static FileExtract Read(string language, string? unit, string path, CodeLineIndex lines, int lineCount, string head, IReadOnlyList<(long Offset, string Code)> members, IReadOnlyList<CodeRegion> regions)
    {
        var written = new StringBuilder(head);
        var host = new List<int> { 1 };
        var hosts = new Dictionary<string, QualifiedName>(StringComparer.Ordinal);

        // Each piece on a line of its own, the host's line it begins on said, and each line it breaks the host's next.
        void Write(long offset, string code)
        {
            var line = lines.LineAt(Math.Max(offset, 0));

            written.Append('\n').Append(code);
            host.Add(line);

            foreach (var character in code)
            {
                if (character == '\n')
                {
                    host.Add(++line);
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
            Write(region.Offset, $"object {name} = async () =>");
            Write(region.Offset, $"{{ {region.Code} }};");
        }

        written.Append(" }");

        var read = CSharpExtractor.Read(language, new CodeFileInput(path, written.ToString()) { Units = unit is null ? [] : [unit] })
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

        return EmbeddedCode.Folded(read, node => frames.TryGetValue(node.Id, out var frame) ? hosts[frame] : null);
    }
}
