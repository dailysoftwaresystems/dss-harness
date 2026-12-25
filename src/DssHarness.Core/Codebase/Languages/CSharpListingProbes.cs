using DssHarness.Core.Build;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Of the probes a project's evaluation makes (<see cref="CSharpProbes"/>), what the graph's listing of its item types is
/// kept by and whether it is kept at all (<see cref="CSharpItemTypes.Probed"/>, <see cref="CSharpItemTypes.Unkept"/>,
/// <see cref="CSharpItemTypes.Unset"/>): read of what the preprocessed project sets and reads (<see cref="CSharpPreprocessed"/>).
/// </summary>
internal static class CSharpListingProbes
{
    /// <summary>
    /// The paths <paramref name="probes"/> look at, made of the value each property it reads held where the evaluation makes
    /// it (<see cref="CSharpProbes.Of(CSharpProbe, string, IReadOnlyDictionary{string, string})"/>) - a file's own, the project's, as its capture told it, else as the property pass left it
    /// (<paramref name="values"/>), never what a target sets after - each once, in order: an <c>Exists</c>'s path, from the folder of the file it is written in
    /// and from the project's where it is relative; an import's, from the file it is written in, a wildcard in its name its
    /// whole pattern; a listing's pattern, from the project's folder; and for an <c>Above</c> function, its name in its start
    /// folder and in each above it, up to the first holding it as a file, as the build tool walks them - and apart, each file
    /// whose text is read, from the project's folder - and each value of the registry read, by its views, its key and its
    /// value's name; and each call of the machine by the whole value it stands in and the value each property it reads held
    /// where the call is made (<see cref="CSharpFunctions.Machine"/>) - wherever it is written, as no toolset's key tells what
    /// the machine answers.
    /// An empty path, or one no file can stand at, is none. Or, where one reads a value of the registry that
    /// cannot be read, why - and none; where a call of the machine is made of items or their metadata, why, of a call no state
    /// tells (<see cref="CSharpUnkeptKind.Call"/>) - and none; and where one is made through what the answer does not give or
    /// asks what no state of a path tells, why - and none - each but the call's of a path the tool cannot watch
    /// (<see cref="CSharpUnkeptKind.Path"/>); but one the toolset's
    /// key covers is passed over: written in a file the tree does not hold, reading no property the tree can change
    /// (<see cref="Tainted"/>) nor one of the project's place, built on no folder of the tree and reading nothing of the
    /// registry, a read of which - the probe's own or one held in its text - stands on no folder and is never passed over
    /// (<see cref="Based"/>).
    /// Work is a step a character of each, a step each folder an <c>Above</c> walks, and where one is passed over, a step each
    /// property set and each condition it stands under: linear in them.
    /// </summary>
    /// <param name="probes">The probes, as written, each captured one with what it read there (<see cref="CSharpProbe.AtCall"/>).</param>
    /// <param name="values">What the property pass left of each property a probe captured nowhere reads, by its name, its case ignored (<see cref="CSharpPreprocessed.Values"/>).</param>
    /// <param name="project">The project file, by its full path.</param>
    /// <param name="fileSystem">Where an <c>Above</c> walk asks whether a folder holds its name.</param>
    /// <param name="listed">What the preprocessed project sets, in the evaluation's order (<see cref="CSharpPreprocessed.Sets"/>); none where it is not given.</param>
    /// <param name="holds">Whether the tree holds a file, by its full path; every file where it is not given, so every probe must be made a path.</param>
    /// <param name="root">The tree's root, by its full path: a rooted value below it - as the tree's file system compares paths (<see cref="PathCase.In"/>) - is the tree's, whatever set it (<see cref="Based"/>); none is judged by where it points where it is not given.</param>
    /// <param name="registry">What the registry holds of its views, its key and its value's name: one that cannot be read leaves the listing never kept, with why; the machine's where none is given (<see cref="PlatformRegistry.Value"/>).</param>
    public static (IReadOnlyList<string> Probed, IReadOnlyList<string> Read, CSharpUnkept? Unkept) Expand(
        IReadOnlyList<CSharpProbe> probes,
        IReadOnlyDictionary<string, string> values,
        string project,
        IFileSystem fileSystem,
        CSharpPreprocessed? listed = null,
        Func<string, bool>? holds = null,
        string? root = null,
        Func<string, string, string, RegistryRead>? registry = null)
    {
        var probed = new List<string>();
        var read = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var projectFolder = Path.GetDirectoryName(project)!;
        var held = new Dictionary<string, bool>(StringComparer.Ordinal);
        HashSet<string>? tainted = null;
        StringComparer? paths = null;

        foreach (var probe in probes)
        {
            var valued = CSharpProbes.Of(probe, project, values);

            // A call of the machine is found by what the build tool answers of the whole value it stands in, wherever it is
            // written - no toolset's key tells what a machine answers - made of the value each property it reads held where
            // the call is made; never kept where it is made of items or their metadata, which no value of the answer fills.
            if (probe.Kind == CSharpProbeKind.Machine)
            {
                if (MsbuildItems.ItemMade(probe.Path))
                {
                    return ([], [], new(CSharpUnkeptKind.Call, $"its evaluation asks the machine in '{probe.Path}': it is made of items or their metadata, which no value of the build tool's answer fills"));
                }

                var machine = CSharpFunctions.Machine + CSharpProbes.Join([probe.Path, .. CSharpFunctions.Inputs(probe.Path).Select(valued)]);

                if (seen.Add(machine))
                {
                    probed.Add(machine);
                }

                continue;
            }

            var folder = Path.GetDirectoryName(probe.In) is { Length: > 0 } of ? of : projectFolder;
            var (path, why) = probe.Broken is { } broken ? (null, broken) : probe.Parts is { } parts ? CSharpProbes.Joined(parts, valued) : CSharpProbes.Value(probe.Path, valued);
            var said = probe.Path;

            if (why is null && probe.Kind == CSharpProbeKind.Above && probe.Start is { } start)
            {
                (var from, why) = CSharpProbes.Value(start, valued);
                folder = from is { Length: > 0 } ? from : folder;
                said = start;
            }

            if (why is not null)
            {
                // What the repository cannot change - written in a file the tree does not hold, reading no property the tree
                // can change nor one of the project's place, built on no folder of the tree and reading nothing of the
                // registry, which Based never passes over - the toolset's key covers: a change of the toolset, or of that
                // file, lists the types again; of a value no file sets, the listing's key (Unset).
                if (holds is not null && !Holds(probe.In) && !CSharpProbes.Reads(probe, tainted ??= Tainted(listed, Holds)) && !Based(probe, valued, root, InTree))
                {
                    continue;
                }

                return ([], [], new(CSharpUnkeptKind.Path, $"its evaluation looks at '{said}': {why}"));
            }

            if (path!.Length == 0)
            {
                continue;
            }

            switch (probe.Kind)
            {
                case CSharpProbeKind.Exists:
                    Add(path, folder);
                    Add(path, projectFolder);
                    break;

                case CSharpProbeKind.Read:
                    if (CSharpProbes.Full(path, projectFolder) is { } text && !read.Contains(text, StringComparer.Ordinal))
                    {
                        read.Add(text);
                    }

                    break;

                case CSharpProbeKind.Import or CSharpProbeKind.Listing when CSharpProbes.Full(path, probe.Kind == CSharpProbeKind.Import ? folder : projectFolder) is { } full
                    && ((Path.GetDirectoryName(full) is { } part && (part.Contains('*') || part.Contains('?'))) || full.Contains("**", StringComparison.Ordinal)):
                    return ([], [], new(CSharpUnkeptKind.Path, $"its evaluation looks at '{probe.Path}': a wildcard in a folder of it takes files no one folder's listing tells"));

                case CSharpProbeKind.Import:
                    Add(path, folder);
                    break;

                case CSharpProbeKind.Listing:
                    Add(path, projectFolder);
                    break;

                // A value of the registry that cannot be read is no value, nor none: what the build tool's evaluation made of it
                // no state tells, so the listing is never kept.
                case CSharpProbeKind.Registry when seen.Add(CSharpFunctions.Registry + path):
                    if (CSharpProbes.Registry(CSharpFunctions.Registry + path, registry) is { Found: RegistryFound.Unreadable } unreadable)
                    {
                        return ([], [], new(CSharpUnkeptKind.Path, $"its evaluation {CSharpProbes.Said(CSharpFunctions.Registry + path)}: {unreadable.Text}"));
                    }

                    probed.Add(CSharpFunctions.Registry + path);
                    break;

                case CSharpProbeKind.Registry:
                    break;

                default:
                    Above(path, folder);
                    break;
            }
        }

        return (probed, read, null);

        // Whether a full path is below the tree's root, as the tree's file system compares paths (CSharpProjects.Under),
        // asked of it once.
        bool InTree(string full) => root is not null && CSharpProjects.Under(full, root, paths ??= PathCase.In(fileSystem, root));

        // Whether the tree holds the file, asked once a file; a probe written in no file named is the tree's.
        bool Holds(string file)
        {
            if (!held.TryGetValue(file, out var holding))
            {
                held[file] = holding = file.Length == 0 || holds!(file);
            }

            return holding;
        }

        // The path written, made whole from the folder it is relative to; none where no file can stand at it.
        void Add(string written, string from)
        {
            if (CSharpProbes.Full(written, from) is { } full && seen.Add(full))
            {
                probed.Add(full);
            }
        }

        // The name in the folder at start and in each above it, up to the first holding it as a file.
        void Above(string name, string start)
        {
            foreach (var at in CSharpProbes.Full(start, projectFolder) is { } from ? UpwardLookups.FoldersFrom(from) : [])
            {
                if (CSharpProbes.Full(name, at) is not { } candidate)
                {
                    return;
                }

                if (seen.Add(candidate))
                {
                    probed.Add(candidate);
                }

                if (fileSystem.FileExists(candidate))
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// The properties the tree can change, its case ignored, read once in the evaluation's order (<paramref name="listed"/>'s
    /// sets): each set in a file the tree holds (<paramref name="holds"/>), and each whose definition - its value, or its
    /// own condition - or a condition it stands under reads one tainted before it, or one of the project's place
    /// (<see cref="CSharpProbes.Reads(string, IReadOnlySet{string}, bool)"/>; a condition - its own, or one it stands under - in each text
    /// MSBuild's condition scanner hands the expander, the one cut of one). A condition is judged as the first definition under it is met -
    /// what is tainted only grows, so never less than as it was opened - and once. A step each definition and each
    /// condition: linear in them.
    /// </summary>
    /// <param name="listed">What the preprocessed project sets; none where it is not given.</param>
    /// <param name="holds">Whether the tree holds a file, by its full path.</param>
    private static HashSet<string> Tainted(CSharpPreprocessed? listed, Func<string, bool> holds)
    {
        var tainted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var conditions = listed?.Conditions ?? [];
        var judged = new bool?[conditions.Count];
        var walked = new List<int>();

        foreach (var set in listed?.Sets ?? [])
        {
            Work.Step();

            if (holds(set.In) || CSharpProbes.Reads(set.Condition, tainted, condition: true) || CSharpProbes.Reads(set.Value, tainted) || Under(set.Under))
            {
                tainted.Add(set.Name);
            }
        }

        return tainted;

        // Whether the condition at index, or one it stands under, reads what is tainted: each not judged yet, from the
        // outermost in, judged now and kept.
        bool Under(int index)
        {
            walked.Clear();

            for (var at = index; at >= 0 && at < judged.Length && judged[at] is null; at = conditions[at].Under)
            {
                Work.Step();
                walked.Add(at);
            }

            var outer = walked.Count > 0 ? conditions[walked[^1]].Under : index;
            var standing = outer >= 0 && outer < judged.Length && judged[outer] == true;

            for (var at = walked.Count - 1; at >= 0; at--)
            {
                standing = standing || CSharpProbes.Reads(conditions[walked[at]].Text, tainted, condition: true);
                judged[walked[at]] = standing;
            }

            return standing;
        }
    }

    /// <summary>
    /// Whether what <paramref name="probe"/> asks is built on a folder of the tree: a value it reads is a rooted path below the
    /// tree's root <paramref name="root"/>, whatever set it - a property's anywhere in it, as <paramref name="values"/> gives
    /// it where the probe is made (<see cref="CSharpProbes.Of(CSharpProbe, string, IReadOnlyDictionary{string, string})"/>), or written text where a base of it is - or a
    /// base of it is no rooted path, so the project's folder - the evaluation's current one. A base is where its path starts
    /// (but an import's, which starts from the file it is written in, and an <c>Above</c> function's name), and where each
    /// static property function it calls starts - its first argument, but where what a function that looks starts as its own
    /// probe does (<see cref="CSharpProbes.StartOf"/>): <c>GetPathOfFileAbove</c>'s second, none given its file's folder; a read of the
    /// registry - a call of it, or a registry's place (<c>$(Registry:K@V)</c>) wherever it stands, which the expander reads
    /// as it reads the call - stands on none, and is never passed over - so a probe held in this one is judged by its own
    /// rule through it. A base, past spaces and a quote, is the tree's where
    /// it is written text that is no rooted path - a relative path, or none at all - or one below the root, or a property
    /// whose value is such (empty where none is given), or items; or a function called of a property's value, or an index
    /// of it (<c>$(Name.Substring(3))</c>, <c>$(Name[0])</c>): MSBuild calls it on the value as it runs and its result is the
    /// base (dotnet/msbuild main, Expander.Function.cs, <c>Function.Execute</c>), which a value of the answer does not give -
    /// a rooted value may make a relative path, which MSBuild reads from the project's folder - so it is never judged by
    /// the value it is called of. A static property function there is judged by its own base. A call of no arguments gives a folder of the toolset's, but those that give
    /// the current one (<c>GetCurrentDirectory()</c>, <c>CurrentDirectory</c>). Below the root as <paramref name="inTree"/> tells a full
    /// path, by the tree's file system. Read once, a step a character.
    /// </summary>
    private static bool Based(CSharpProbe probe, Func<string, string> values, string? root, Func<string, bool> inTree)
    {
        if (Points(probe.Path) || (probe.Start is { } from && Points(from)))
        {
            return true;
        }

        // A read of the registry stands on no folder: what it gives, no toolset's key covers (StartOf).
        if (probe.Kind == CSharpProbeKind.Registry)
        {
            return true;
        }

        if (probe.Broken is not null)
        {
            return OnFolder(probe.Path, probe.Path.IndexOf('(', StringComparison.Ordinal) is var open and >= 0 ? open + 1 : probe.Path.Length);
        }

        return probe.Kind == CSharpProbeKind.Above
            ? (probe.Start is { } start && OnFolder(start, 0)) || OnFolder(probe.Path, -1)
            : OnFolder(probe.Path, probe.Kind == CSharpProbeKind.Import ? -1 : 0);

        // Whether text, its base at lead first where there is one, stands on the project's folder.
        bool OnFolder(string text, int lead)
        {
            if (lead >= 0 && Unrooted(text, lead))
            {
                return true;
            }

            // The text's argument lists as the expander parts them, walked once where a call's base is past its first.
            MSBuildArguments.Walks? walked = null;

            // Each static call a $( makes, as the one reader of one reads it (CSharpFunctions.PropertyCall): at its text's
            // start past blanks, its member past blanks, its arguments' parenthesis past blanks too, its letter case ignored
            // as the expander binds it - each judged by where what it looks at starts, as its own probe is (StartOf): so a
            // probe held in this text, covered by its probe, is judged by its own rule through it.
            for (var at = text.IndexOf("$(", StringComparison.Ordinal); at >= 0; at = text.IndexOf("$(", at + 2, StringComparison.Ordinal))
            {
                Work.Step();

                // A registry's place reads the registry as a call of it does (the expander's TryExpandRegistryValue), wherever
                // it stands: judged as a read of the registry is (StartOf), never passed over.
                if (CSharpFunctions.IsPlace(text, at + 2) && CSharpProbes.StartOf(CSharpFunctions.Registry, CSharpProbeKind.Registry) < 0)
                {
                    return true;
                }

                if (CSharpFunctions.PropertyCall(text, at) is not { } call)
                {
                    continue;
                }

                var member = call.Member;

                if (call.Open < 0)
                {
                    if (member.Equals("CurrentDirectory", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    continue;
                }

                var starts = CSharpProbes.Looks(member) is { } looks ? CSharpProbes.StartOf(looks.Name, looks.Kind) : 0;

                if (starts < 0)
                {
                    return true;
                }

                if (starts > 0)
                {
                    // Past the first argument: the argument's own text, past its comma; none given, the call's file's
                    // folder, which is the tree's only where the tree holds that file (Expand's Holds).
                    if ((walked ??= MSBuildArguments.Walks.Whole(text)).Parts(call.Open + 1) is { } parts && parts.Count >= starts && Unrooted(text, parts[starts - 1] + 1))
                    {
                        return true;
                    }

                    continue;
                }

                var first = call.Open + 1;

                while (first < text.Length && char.IsWhiteSpace(text[first]))
                {
                    Work.Step();
                    first++;
                }

                if (first < text.Length && text[first] == ')' ? member.Equals("GetCurrentDirectory", StringComparison.OrdinalIgnoreCase) : Unrooted(text, first))
                {
                    return true;
                }
            }

            return false;
        }

        // Whether the base of text at at is no rooted path.
        bool Unrooted(string text, int at)
        {
            while (at < text.Length && (char.IsWhiteSpace(text[at]) || MSBuildArguments.IsMark(text[at])))
            {
                Work.Step();
                at++;
            }

            var rest = text.AsSpan(at);

            // A static call a $( makes, as the one reader of one finds it - past the blanks after the $( too - is judged by
            // its own base (OnFolder's loop); else what it reads, as the one reading of a $( reads it: a property's whole
            // value by that value, empty where it reads none; a function called of one, or an index of it, the tree's - its
            // result, which MSBuild makes as it runs, is no value of the answer's.
            if (rest.StartsWith("$(", StringComparison.Ordinal))
            {
                return CSharpFunctions.PropertyCall(text, at) is null
                    && CSharpFunctions.PropertyReadAt(text, at) switch
                    {
                        { Kind: CSharpPropertyRead.Function } => true,
                        { Kind: CSharpPropertyRead.Value, Name: { } name } => Trees(values(text[name.Start..name.End])),
                        _ => Trees(string.Empty),
                    };
            }

            if (rest.StartsWith("@(", StringComparison.Ordinal) || rest.StartsWith("%(", StringComparison.Ordinal))
            {
                return true;
            }

            var end = at;

            while (end < text.Length && !MSBuildArguments.IsMark(text[end]) && text[end] is not ('$' or '@' or '%' or ',' or ')'))
            {
                Work.Step();
                end++;
            }

            return Trees(text[at..end]);
        }

        // Whether a property text reads has a value below the tree's root: each $( of it followed by a name.
        bool Points(string text)
            => root is not null && CSharpFunctions.Named(text).Any(name => Below(values(text[name.Start..name.End])));

        // Whether a base's value is the tree's: no rooted path, or one below its root.
        bool Trees(string value) => !Rooted(value) || Below(value);

        // Whether a value is a rooted path below the tree's root.
        bool Below(string value) => root is not null && Rooted(value) && CSharpProbes.Full(value, root) is { } full && inTree(full);

        // Whether a path is rooted, its backslashes read as the build tool reads them.
        static bool Rooted(string path) => path.Length > 0 && Path.IsPathRooted(MSBuildPaths.Fixed(path));
    }

    /// <summary>
    /// The properties the evaluation <paramref name="listed"/> lists reads where no file has settled them - what the build
    /// tool's environment gives, or a global property - each once, its case ignored, in the order read: each property read
    /// outside a target (<see cref="CSharpPreprocessed.Reads"/>) - an import's or an import group's tag, taken or not, a
    /// condition, a value, an item's - and each a target reads as it runs, which the compiler command line, a type a task's
    /// output names, are made of - but one that is one value wherever it is read, the file's own (<c>MSBuildThisFile...</c>)
    /// and the project's place's (<see cref="CSharpPropertyPass.Constant"/>), before any definition of it that stands under no condition and has none of its own
    /// (<see cref="CSharpPreprocessed.Sets"/>), which the environment never outlives; an item's and a target's read after every one. Told
    /// apart: what the toolset's own files read (<paramref name="toolsets"/>), settled by their own definitions alone - so
    /// what every project under the same toolset files reads is the same, kept once for all (<see cref="CSharpItemTypes.Shared"/>)
    /// - and what the project's own files read (<see cref="CSharpItemTypes.Unset"/>). What each is keys the listing, so a
    /// change of it lists the item types again. A step each definition and each read, each file asked once: linear in them.
    /// </summary>
    /// <param name="listed">What the preprocessed project sets and reads, in the evaluation's order.</param>
    /// <param name="toolsets">Whether a file, by its full path, is the toolset's own - outside the tree's root.</param>
    public static (IReadOnlyList<string> Shared, IReadOnlyList<string> Own) Unset(CSharpPreprocessed listed, Func<string, bool> toolsets)
    {
        ArgumentNullException.ThrowIfNull(listed);
        ArgumentNullException.ThrowIfNull(toolsets);

        var of = new Dictionary<string, bool>(StringComparer.Ordinal);
        var settled = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var settledInToolsets = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (var at = 0; at < listed.Sets.Count; at++)
        {
            Work.Step();

            if (listed.Sets[at] is { Under: < 0, Condition.Length: 0 } set)
            {
                settled.TryAdd(set.Name, at);

                if (Toolsets(set.In))
                {
                    settledInToolsets.TryAdd(set.Name, at);
                }
            }
        }

        var shared = new List<string>();
        var own = new List<string>();
        var seenShared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenOwn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var read in listed.Reads)
        {
            Work.Step();

            if (CSharpPropertyPass.Constant(read.Name))
            {
                continue;
            }

            var toolset = Toolsets(read.In);

            if (!((toolset ? settledInToolsets : settled).TryGetValue(read.Name, out var at) && at < read.At) && (toolset ? seenShared : seenOwn).Add(read.Name))
            {
                (toolset ? shared : own).Add(read.Name);
            }
        }

        return (shared, own);

        // Whether a file is the toolset's, asked once a file.
        bool Toolsets(string file)
        {
            if (!of.TryGetValue(file, out var toolset))
            {
                of[file] = toolset = toolsets(file);
            }

            return toolset;
        }
    }
}
