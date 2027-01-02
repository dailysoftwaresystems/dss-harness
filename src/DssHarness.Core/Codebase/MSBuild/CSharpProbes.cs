using System.IO.Enumeration;
using System.Net;
using System.Text;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.MSBuild;

/// <summary>
/// What a project's evaluation looks at on the disk beside the files it imports - what decides which files it imports, and
/// so which item types its preprocessed project lists: each path an <c>Exists</c> asks in a condition of an import, an
/// import group, a property group, a property or a <c>When</c>, or in a property's value; each import that resolved to no
/// file, and each whose path holds a wildcard (the names of its folder the wildcard takes); each folder an <c>Above</c>
/// function (<c>GetDirectoryNameOfFileAbove</c>, <c>GetPathOfFileAbove</c>) looks in for its name, up to the first that
/// holds it; each folder a property function lists (<c>GetFiles</c>, <c>GetDirectories</c>); and each file one reads the
/// text of (<c>ReadAllText</c>); each value of the registry one reads (<see cref="CSharpProbeKind.Registry"/>), found by
/// what it holds; and each call of the machine (<see cref="CSharpProbeKind.Machine"/>), found by what the build tool answers
/// of it. Read of the preprocessed project as written, beside the file each is written in and where its property pass
/// makes it (<see cref="Tag"/>, <see cref="Calls"/>, <see cref="CSharpProbe.Site"/>), then made paths of the value each
/// property it reads held there, as the copy of that pass the build tool evaluates tells it - never the value a target
/// leaves after it (the graph's listing of a project's item types, <see cref="CSharpPropertyPass"/>): what comes or goes at any of them, or a text
/// read that moves, may change what it imports, so the project is asked again and its item types listed again
/// (what the graph's listing of a project's item types probes). One made through what the
/// answer does not give - a property function, an item - or that asks what no state of a path tells - a time, the
/// attributes - is no path the tool can watch: where the repository can change it - written in a file the tree holds,
/// reading a property one sets or one made of such before it (what the tree can change) or one of the project's place, or built
/// on a folder of the tree - the project's, the evaluation's current one, or one a rooted value below the tree's root names,
/// whatever set it (a probe's base) - the listing is never kept, with why (why the graph's listing of a project's item types is not kept);
/// written in a file the tree does not hold - the SDK's, the build tool's, a workload's, a package's - reading none of those,
/// built on no folder but the toolset's and reading nothing of the registry, which no toolset's key covers (a probe's base:
/// a read of it, or one held in what it asks, is never passed over), it is the toolset's, whose key covers it
/// (the toolset's key of the graph's listing of a project's item types, and each such file by its content), and is passed over. What any of them is made of that no file sets - an environment
/// variable, a global property - the listing's key holds by its value (what keys the graph's listing of a project's item types), so a change of it lists them
/// again. What a target asks at its run, and what an item's condition asks, decides no import, and is not read. Apart, each
/// path a list's <c>Exists</c> asks of its own items outside a target, made of each answer (<see cref="Looked"/>): what the
/// project's own key holds, never the listing's.
/// </summary>
internal static class CSharpProbes
{
    /// <summary>
    /// The probes <paramref name="text"/> - a condition (<paramref name="condition"/>), or a property's value - asks, written
    /// in the file <paramref name="file"/>, added to <paramref name="probes"/> in the order written: each call of a function
    /// that looks at the disk or the registry (<see cref="CSharpFunctions.Probes"/>) the build tool makes - of a condition,
    /// cut as MSBuild's condition scanner cuts it (<see cref="MSBuildArguments.ConditionCut"/>), each it makes of its own (its
    /// <c>Exists</c>, <see cref="CSharpFunctions.OwnCalls(MSBuildArguments.ConditionCut)"/>) and each text it hands the
    /// expander read on its own as a value is - a string's, a property, a metadata, an item list - so a <c>$(</c> a string
    /// leaves never closed hides no call after it; a property's value making none of its own; and each a property function
    /// makes, the static call at the start of a <c>$(</c> the build tool's expander reads as a property
    /// (<see cref="MSBuildArguments.Properties"/>, <see cref="CSharpFunctions.PropertyCall"/>), its arguments as that one walk
    /// of the text parts them - one inside another's argument too, never one in an argument's or a quoted text alone, which
    /// calls nothing - and each registry property (<c>$(Registry:Key@Value)</c>, <see cref="CSharpFunctions.IsPlace"/>), its
    /// key and its value's name as the expander reads them raw (its <c>TryExpandRegistryValue</c>, dotnet/msbuild main's
    /// Expander.PropertyExpander.cs): no blank trimmed, no
    /// property read, each <c>%XX</c> the character it escapes. A call never closed is a probe of the whole rest of its text,
    /// which makes no path, and the last read. Each made at <paramref name="site"/> where one is given and it reads a property
    /// that is not one value wherever it is read (<see cref="Placed"/>). A probe of a property function held in what one
    /// before it keeps - its path, its start, a registry's key, value's name and views, or the whole call where it names no
    /// path; one in a place a probe passes, a registry's default value, held in what holds that probe's call - that holds
    /// another in what it keeps itself is made of a property function's value as that one is, which asks
    /// all it asks in the same file at the same place - every property it reads, every base it stands on, each call it holds
    /// judged by where that call's own probe starts (<see cref="StartOf"/>) - so the listing that one leaves kept or not it
    /// leaves alike (the graph's listing of a project's item types): it makes none, and what it keeps is never copied.
    /// So what the probes made keep stands apart but where one holds one that holds no other, and calls nested in each
    /// other's arguments, however deep and through any place, are read in work linear in the text: read once, a step a
    /// character, no argument a probe does not keep ever copied.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="file">The file it is written in, by its full path.</param>
    /// <param name="probes">Where its probes go.</param>
    /// <param name="condition">Whether the text is a condition, whose own calls are read beside its property functions'.</param>
    /// <param name="site">Where the property pass reads the text; none where it is read once every property is set, or not said.</param>
    public static void Calls(string text, string file, ICollection<CSharpProbe> probes, bool condition, CSharpSite? site = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (!condition)
        {
            Made(text);
            return;
        }

        // A condition: its own calls, each read in its turn among the texts it hands the expander, each of those read apart.
        var cut = new MSBuildArguments.ConditionCut(text);
        var own = CSharpFunctions.OwnCalls(cut);
        var turn = 0;

        foreach (var (start, end) in cut.Texts.Append((text.Length, text.Length)))
        {
            for (; turn < own.Count && own[turn].Start < start; turn++)
            {
                if (Looks(own[turn].Name) is { } looks && !Probe(text, own[turn].Start, looks, (own[turn].Arguments, own[turn].End)))
                {
                    return;
                }
            }

            if (start < end && !Made(text[start..end]))
            {
                return;
            }
        }

        // Each call a property function of a text the expander reads makes; whether what follows is read - none after one
        // never closed.
        bool Made(string made)
        {
            // The properties the expander reads, the first never closed of the text's own read to its end - what a call in it
            // makes never read as less than it is.
            var properties = new MSBuildArguments.Properties(made, toTheEnd: true);

            // Each probe the text makes, in the order written - a registry's place (no call), or a call of a function that
            // looks, with where its arguments' walk begins - up to the first never closed, the last read.
            var met = new List<(int At, (string Name, CSharpProbeKind Kind)? Function, int Member, int Open)>();

            for (var at = made.IndexOf("$(", StringComparison.Ordinal); at >= 0; at = made.IndexOf("$(", at + 2, StringComparison.Ordinal))
            {
                Work.Step();
                properties.To(at + 2);

                if (properties.Top != at + 2)
                {
                    continue;
                }

                if (CSharpFunctions.IsPlace(made, at + 2))
                {
                    met.Add((at, null, at, at + 2));
                }
                else if (CSharpFunctions.PropertyCall(made, at) is { Open: >= 0 } call && Looks(call.Member) is { } function)
                {
                    met.Add((at, function, call.End - call.Member.Length, call.Open + 1));
                }
                else
                {
                    continue;
                }

                if (properties.Close(met[^1].Open) < 0)
                {
                    break;
                }
            }

            // Of each, the innermost text a call before it keeps that holds it (Keeps); and whether it keeps one holding a
            // later one. A walk back of the spans kept, each pushed once, popped once. One the top span begins after stands in
            // the place between its owner's kept ones that its owner passes (a registry's default value): held in no text
            // that owner keeps, it is held in the innermost that holds that owner - however deep they nest through such
            // places, a step each.
            var within = new int[met.Count];
            var holds = new bool[met.Count];
            var spans = new Stack<(int Start, int End, int Owner)>();

            for (var index = 0; index < met.Count; index++)
            {
                Work.Step();
                var at = met[index].At;

                while (spans.Count > 0 && spans.Peek().End <= at)
                {
                    spans.Pop();
                }

                within[index] = spans.Count == 0 ? -1 : spans.Peek().Start <= at ? spans.Peek().Owner : within[spans.Peek().Owner];

                if (within[index] >= 0)
                {
                    holds[within[index]] = true;
                }

                if (met[index].Function is { } function && properties.Close(met[index].Open) is var close and >= 0)
                {
                    var parts = properties.Parts(met[index].Open);
                    var kept = Keeps(function.Name, function.Kind, parts.Count + 1);

                    if (kept.Whole is not null)
                    {
                        spans.Push((met[index].Open, close, index));
                        continue;
                    }

                    for (var place = parts.Count; place >= 0; place--)
                    {
                        if (kept.Holds(place))
                        {
                            spans.Push((place == 0 ? met[index].Open : parts[place - 1] + 1, place < parts.Count ? parts[place] : close, index));
                        }
                    }
                }
            }

            // Each made in order - but one a probe made before it covers: held in what that one keeps and holding a later one
            // in what it keeps itself, it is made of a property function's value, as the one it is held in is, which asks all
            // it asks - every property it reads, every base it stands on, each call it holds judged by where its own probe
            // starts (StartOf), in the same file at the same place - so the listing
            // that one leaves kept or not this one leaves alike (Expand), and what it keeps is never copied. Where the one it
            // is held in made no probe, the one that holds that one covers it.
            var cover = new int[met.Count];

            for (var index = 0; index < met.Count; index++)
            {
                var (at, function, member, open) = met[index];
                var covering = within[index] >= 0 ? cover[within[index]] : -1;

                if (holds[index] && covering >= 0)
                {
                    cover[index] = covering;
                    continue;
                }

                var before = probes.Count;

                if (function is not { } looks)
                {
                    var closed = properties.Close(open);

                    if (closed < 0)
                    {
                        probes.Add(Placed(new(CSharpProbeKind.Registry, made[at..], null, file) { Broken = "a call it makes is never closed" }, site));
                        return false;
                    }

                    // Its place raw, as the build tool reads a registry's (its TryExpandRegistryValue): its key to the first @
                    // and its value's name after it, no blank trimmed, each %XX the character it escapes and no property read -
                    // each part written so the probe's value gives it back as it is (Raw).
                    var written = made[(at + 2 + CSharpFunctions.Registry.Length)..closed];
                    var named = written.IndexOf('@', StringComparison.Ordinal);
                    probes.Add(Placed(Parted(CSharpProbeKind.Registry, [string.Empty, Raw(named < 0 ? written : written[..named]), named < 0 ? string.Empty : Raw(written[(named + 1)..])], file), site));
                }
                else if (!Probe(made, member, looks, properties.Arguments(open)))
                {
                    return false;
                }

                cover[index] = probes.Count > before ? index : covering;
            }

            return true;
        }

        // A probe of a call at at of of that function, its arguments as read and where it ends, made of what it keeps of them
        // (Keeps); whether what follows is read - none after one never closed.
        bool Probe(string of, int at, (string Name, CSharpProbeKind Kind) looks, (IReadOnlyList<string?>? Arguments, int End) called)
        {
            var ((function, kind), (arguments, end)) = (looks, called);

            if (arguments is null)
            {
                probes.Add(Placed(new(kind, of[at..], null, file) { Broken = "a call it makes is never closed" }, site));
                return false;
            }

            var kept = Keeps(function, kind, arguments.Count);

            // What the call looks at or looks by given as no value (MSBuildArguments.IsNull): it looks at nothing - an Exists
            // answers false, the rest stop the evaluation - so no probe; a registry's value's name none, its key's default
            // value, as the registry reads one named so.
            if (None(kept.Looks) || (kind != CSharpProbeKind.Registry && None(kept.By)))
            {
                return true;
            }

            probes.Add(Placed(
                kept.Whole is { } why
                    ? new(kind, of[at..end], null, file) { Broken = why }
                    : kind switch
                    {
                        CSharpProbeKind.Listing => new(kind, $"{Taken(kept.Looks)}/{Taken(kept.By) ?? "*"}", null, file),
                        CSharpProbeKind.Registry => Parted(kind, [string.Join(',', Enumerable.Range(kept.Views, Math.Max(arguments.Count - kept.Views, 0)).Select(place => Taken(place) ?? string.Empty)), Taken(kept.Looks) ?? string.Empty, Taken(kept.By) ?? string.Empty], file),
                        _ => new(kind, Taken(kept.Looks) ?? string.Empty, Taken(kept.By), file),
                    },
                site));
            return true;

            // The argument at place as read; none where the call is given none there.
            string? Taken(int place) => place >= 0 && place < arguments.Count ? arguments[place] : null;

            // Whether the call is given no value at place.
            bool None(int place) => place >= 0 && place < arguments.Count && arguments[place] is null;
        }

        // A part of a registry's place, as written, made so the probe's value reads it back as the build tool reads it raw:
        // its escapes undone, then each %, $ and @ written %XX, so no property, item or escape is read in it.
        static string Raw(string written)
            => MSBuildArguments.Unescaped(written).Replace("%", "%25", StringComparison.Ordinal).Replace("$", "%24", StringComparison.Ordinal).Replace("@", "%40", StringComparison.Ordinal);

        static CSharpProbe Parted(CSharpProbeKind kind, IReadOnlyList<string> parts, string file)
            => new(kind, string.Join('|', parts), null, file) { Parts = parts };
    }

    /// <summary>
    /// The function that looks at the disk or the registry (<see cref="CSharpFunctions.Probes"/>) by the name called, its
    /// case ignored, as the build tool binds it; none where it looks at neither.
    /// </summary>
    /// <param name="called">The member called, as written.</param>
    internal static (string Name, CSharpProbeKind Kind)? Looks(string called)
    {
        foreach (var probe in CSharpFunctions.Probes)
        {
            if (probe.Name.Equals(called, StringComparison.OrdinalIgnoreCase))
            {
                return probe;
            }
        }

        return null;
    }

    /// <summary>
    /// Where what a probe of a call of <paramref name="function"/> looks at starts - the argument its base is read from -
    /// the one reading of it, which a probe is made by (<see cref="Calls"/>), a call met in the text of a probe it is held
    /// in is judged by (a probe's base), so a probe held in one before it, and covered by it, is judged by its own rule
    /// through that one, and an import of the nearest file above reads its search's start by (the graph's reading of an MSBuild file's items): an <c>Above</c> function's start folder - <c>GetPathOfFileAbove</c>'s second argument, its file's
    /// folder where none is given (dotnet/msbuild main, IntrinsicFunctions.cs, <c>GetPathOfFileAbove</c>: the start is
    /// resolved against the working directory, the project's folder), <c>GetDirectoryNameOfFileAbove</c>'s first - and any
    /// other function's first argument; none for a read of the registry, which no folder holds: one made through what the
    /// build tool's answer does not give is never passed over, as no toolset's key covers what the registry holds.
    /// </summary>
    /// <param name="function">The function, as the table names it (<see cref="CSharpFunctions.Probes"/>).</param>
    /// <param name="kind">What it looks at.</param>
    /// <returns>The argument's place, from 0; -1 for a read of the registry.</returns>
    internal static int StartOf(string function, CSharpProbeKind kind) => kind switch
    {
        CSharpProbeKind.Registry => -1,
        CSharpProbeKind.Above when function.StartsWith("GetPath", StringComparison.Ordinal) => 1,
        _ => 0,
    };

    /// <summary>
    /// What a probe of a call of <paramref name="function"/> keeps of its <paramref name="count"/> arguments - the one
    /// reading of it, which a probe is made of (<see cref="Calls"/>' <c>Probe</c>) and a call held in it is judged by (its
    /// <c>Made</c>): the call's whole text, where its probe names no path (it lists every folder below one; it reads a
    /// time); else the argument it looks at - a path, a listing's folder, a registry's key - the one it looks by - an
    /// <c>Above</c> function's start folder (<see cref="StartOf"/>), a listing's pattern, a registry's value's name - and, a
    /// read of the registry's, its views; never one between them that the call passes (a registry's default value).
    /// </summary>
    /// <param name="function">The function, as the table names it (<see cref="CSharpFunctions.Probes"/>).</param>
    /// <param name="kind">What it looks at.</param>
    /// <param name="count">How many arguments the call is given.</param>
    private static Kept Keeps(string function, CSharpProbeKind kind, int count) => kind switch
    {
        CSharpProbeKind.Listing when count > 2 => new("it lists every folder below one, whose listings no one folder's listing tells", 0, 1, -1),
        CSharpProbeKind.Unwatched => new("it reads a time or the attributes of what is there, which no state of a path the tool keeps tells", 0, -1, -1),
        CSharpProbeKind.Above when StartOf(function, kind) == 1 => new(null, 0, 1, -1),
        CSharpProbeKind.Above => new(null, 1, 0, -1),
        CSharpProbeKind.Listing => new(null, 0, 1, -1),
        CSharpProbeKind.Registry => new(null, 0, 1, 3),
        _ => new(null, 0, -1, -1),
    };

    /// <summary>What a probe of a call keeps of its arguments (<see cref="Keeps"/>), each place from 0; none where -1.</summary>
    /// <param name="Whole">Why its probe is the call's whole text, naming no path; none where it keeps its arguments.</param>
    /// <param name="Looks">The place of what it looks at.</param>
    /// <param name="By">The place of what it looks by.</param>
    /// <param name="Views">The place of a registry's first view, each after it one too.</param>
    private readonly record struct Kept(string? Whole, int Looks, int By, int Views)
    {
        /// <summary>Whether the argument at <paramref name="place"/> is one the probe is made of.</summary>
        public bool Holds(int place) => place == Looks || place == By || (Views >= 0 && place >= Views);
    }

    /// <summary>
    /// <paramref name="probe"/>, made at <paramref name="site"/> where one is given and it reads a property that is not one
    /// value wherever it is read (<see cref="Inputs(CSharpProbe)"/>): captured there by the copy of the property pass, which tells what
    /// each held there (<see cref="CSharpPropertyPass.Captures"/>); else as it is - what it reads is one value wherever read.
    /// </summary>
    internal static CSharpProbe Placed(CSharpProbe probe, CSharpSite? site)
        => site is not null && Inputs(probe).Count > 0 ? probe with { Site = site } : probe;

    /// <summary>
    /// The properties <paramref name="probe"/> reads by <c>$(Name)</c> (<see cref="CSharpFunctions.Named"/>) - of its parts
    /// where it has them, else of its path and its start; of a call of the machine, of the whole value it stands in, a
    /// member called on one or not - but one that is one value wherever it is read (<see cref="CSharpPropertyPass.Constant"/>):
    /// each once, its case ignored, in order. The one reading of what a probe is made of beside what it writes - what a copy
    /// of the property pass is asked of it (<see cref="CSharpPropertyPass.Captures"/>, <see cref="CSharpPropertyPass.Finals"/>).
    /// A step a character of each name.
    /// </summary>
    /// <param name="probe">The probe, as written.</param>
    internal static IReadOnlyList<string> Inputs(CSharpProbe probe)
        => Inputs(probe.Parts ?? (probe.Start is { } start ? [probe.Path, start] : [probe.Path]));

    /// <summary>
    /// The properties <paramref name="texts"/> read by <c>$(Name)</c> (<see cref="CSharpFunctions.Named"/>) but one that is one
    /// value wherever it is read (<see cref="CSharpPropertyPass.Constant"/>): each once, its case ignored, in order - the one
    /// reading of what a text a copy of the property pass is asked of is made of (<see cref="Inputs(CSharpProbe)"/>, the
    /// texts of a <c>Remove</c> a look asks after in <see cref="CSharpPropertyPass.Finals"/>). A step a character of each name.
    /// </summary>
    /// <param name="texts">The texts, as written.</param>
    internal static IReadOnlyList<string> Inputs(IEnumerable<string> texts)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var inputs = new List<string>();

        foreach (var text in texts)
        {
            foreach (var (from, to) in CSharpFunctions.Named(text))
            {
                if (text[from..to] is var name && !CSharpPropertyPass.Constant(name) && seen.Add(name))
                {
                    inputs.Add(name);
                }
            }
        }

        return inputs;
    }

    /// <summary>
    /// What the parts <paramref name="parts"/> of a probe make (<see cref="CSharpProbe.Parts"/>): each made of the value
    /// <paramref name="values"/> gives each property it reads apart (<see cref="Value"/>), a <c>|</c> before
    /// each but the first, a <c>%</c> and a <c>|</c> it holds written <c>%25</c> and <c>%7C</c>, so the parts are read back each
    /// as made (<see cref="Parts"/>); or why one makes none. Work is a step a character of each.
    /// </summary>
    internal static (string? Made, string? Why) Joined(IReadOnlyList<string> parts, Func<string, string> values)
    {
        var made = new List<string>(parts.Count);

        foreach (var part in parts)
        {
            var (value, why) = Value(part, values);

            if (why is not null)
            {
                return (null, why);
            }

            made.Add(value!);
        }

        return (Join(made), null);
    }

    /// <summary>
    /// <paramref name="parts"/> joined: a <c>|</c> before each but the first, a <c>%</c> and a <c>|</c> each holds written
    /// <c>%25</c> and <c>%7C</c>, so each is read back as it is (<see cref="Parts"/>). Linear in them.
    /// </summary>
    internal static string Join(IEnumerable<string> parts)
        => string.Join('|', parts.Select(part => part.Replace("%", "%25", StringComparison.Ordinal).Replace("|", "%7C", StringComparison.Ordinal)));

    /// <summary>The parts a made probe <paramref name="made"/> was joined of (<see cref="Joined"/>), each as made.</summary>
    internal static IReadOnlyList<string> Parts(string made)
        => [.. made.Split('|').Select(part => part.Replace("%7C", "|", StringComparison.Ordinal).Replace("%25", "%", StringComparison.Ordinal))];

    /// <summary>
    /// What an evaluation does in making the probe <paramref name="probed"/> (what the graph's listing of a project's item types probes), as a why
    /// says it - the one maker of a probe's name there: of the registry, the key and the value's name it reads; of the
    /// machine (<see cref="CSharpFunctions.Machine"/>), the function it calls; else the path it looks at.
    /// </summary>
    internal static string Said(string probed)
        => probed.StartsWith(CSharpFunctions.Registry, StringComparison.Ordinal) ? $"reads the registry at '{string.Join('@', Parts(probed[CSharpFunctions.Registry.Length..]).Skip(1))}'"
            : probed.StartsWith(CSharpFunctions.Machine, StringComparison.Ordinal) ? $"asks the machine in '{Parts(probed[CSharpFunctions.Machine.Length..])[0]}'"
            : $"looks at '{probed}'";

    /// <summary>The start of what a probe of a wildcard finds where its folder is there (<see cref="State"/>), before the names it takes.</summary>
    internal const string Listed = "listing\0";

    /// <summary>What a probe of a path finds where a file is there (<see cref="State"/>).</summary>
    internal const string FileState = "file";

    /// <summary>What a probe of a path finds where a folder is there (<see cref="State"/>).</summary>
    internal const string FolderState = "folder";

    /// <summary>
    /// The probes a tag the preprocessor writes in a comment of the file <paramref name="file"/> asks, added to
    /// <paramref name="probes"/>: of an import's or an import group's tag, the calls its condition makes
    /// (<see cref="Calls"/>); of an import's, the calls its <c>Project</c> makes, resolved or not - a file looked for above
    /// one that names where it imports from moves what it imports as it moves; of one that resolved to no file - its tag
    /// closes itself - or whose path holds a wildcard, its path, but of one an SDK resolver finds, which is no path.
    /// Anything else asks none. Where the comment stands is given (<paramref name="at"/>), each is made where the property
    /// pass makes it (<see cref="Placed"/>): its condition's where the tag stands (<see cref="CSharpPlace.Before"/>), its
    /// <c>Project</c>'s and its path's there under its condition (<see cref="CSharpPlace.Imported"/>).
    /// </summary>
    /// <param name="tag">The tag, as the preprocessor writes it: each attribute between double quotes, as XML holds it (<see cref="Attribute"/>).</param>
    /// <param name="file">The file the import stands in, by its full path.</param>
    /// <param name="probes">Where its probes go.</param>
    /// <param name="at">The line and the position its comment's reader gives it; none where not said.</param>
    public static void Tag(string tag, string file, ICollection<CSharpProbe> probes, (int Line, int Position)? at = null)
    {
        var import = tag.StartsWith("<Import ", StringComparison.Ordinal);

        if ((!import && !tag.StartsWith("<ImportGroup ", StringComparison.Ordinal)) || tag.Contains('\n'))
        {
            return;
        }

        if (Attribute(tag, "Condition") is { Length: > 0 } condition)
        {
            Calls(condition, file, probes, condition: true, at is { } before ? new CSharpSite(before.Line, before.Position, CSharpPlace.Before) : null);
        }

        if (!import || Attribute(tag, "Project") is not { Length: > 0 } project)
        {
            return;
        }

        CSharpSite? imported = at is { } where ? new CSharpSite(where.Line, where.Position, CSharpPlace.Imported) : null;
        Calls(project, file, probes, condition: false, imported);

        if (Attribute(tag, "Sdk") is null && (tag.EndsWith("/>", StringComparison.Ordinal) || project.Contains('*') || project.Contains('?')))
        {
            probes.Add(Placed(new(CSharpProbeKind.Import, project, null, file), imported));
        }
    }

    /// <summary>
    /// The value of the attribute <paramref name="name"/> of a tag the preprocessor writes in a comment (<see cref="Tag"/>) -
    /// between double quotes, as XML holds it - as the build tool reads it, each entity the character it stands for; or null.
    /// The one reading of such a tag's attributes: its probes, the conditions it stands under and the property pass's copy
    /// (<see cref="CSharpPropertyPass.Guarded"/>) read the same text.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <param name="name">The attribute's name.</param>
    public static string? Attribute(string tag, string name) => AttributeAt(tag, name).Value;

    /// <summary>
    /// The value of the attribute <paramref name="name"/> of <paramref name="tag"/> (<see cref="Attribute"/>) and where the
    /// attribute stands in it - from the space before its name through its closing quote, or the tag's end where none closes
    /// it; null and an empty range where it has none.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <param name="name">The attribute's name.</param>
    internal static (string? Value, Range At) AttributeAt(string tag, string name)
    {
        var at = tag.IndexOf($" {name}=\"", StringComparison.Ordinal);

        if (at < 0)
        {
            return (null, default);
        }

        var start = at + name.Length + 3;
        var end = tag.IndexOf('"', start);
        return end < 0 ? (WebUtility.HtmlDecode(tag[start..]), at..) : (WebUtility.HtmlDecode(tag[start..end]), at..(end + 1));
    }

    /// <summary>
    /// Why a <c>Remove</c> of a list a look asks of (the looks the graph's listing of a project's item types keeps), <paramref name="text"/> as written,
    /// names no paths the answer tells: it removes by metadata; it is made of items, their
    /// metadata or a property function (<see cref="Value"/>); a wildcard of it takes paths no one path tells; or it stands in
    /// a target, which sets properties as it runs, and reads one. Null where it names paths. A step a character.
    /// </summary>
    internal static string? Unremoved(string text, bool byMetadata, bool inTarget)
        => byMetadata ? "it removes the items whose metadata match, which no path tells"
            : Value(text, _ => string.Empty).Why is { } why ? why
            : text.Contains('*') || text.Contains('?') ? "a wildcard of it takes paths no one path tells"
            : inTarget && text.Contains("$(", StringComparison.Ordinal) ? "it stands in a target, which sets properties as it runs, so what it reads there no value of the build tool's answer tells"
            : null;

    /// <summary>
    /// Each of <paramref name="looks"/> as a preprocessed project lists it (a preprocessed project's looks: a list's
    /// name, then the file and the text of each <c>Remove</c> of it after) made what a listing keeps
    /// (the looks the graph's listing of a project's item types keeps): the list's name, then each path a <c>Remove</c> names - made of the value each
    /// property it reads holds once every property is set, as the property pass left it (<paramref name="values"/>; a file's
    /// own of the file it is written in, the project's of the project: <see cref="CSharpPropertyPass.OwnOf(string, string, string)"/>),
    /// as the build tool reads an item's attribute, never what a target sets after - at each <c>;</c>, trimmed, its escapes
    /// read, by its full path from the project's folder, as the build tool matches an item's spec; joined
    /// (<see cref="Join"/>). Work is a step a character of each <c>Remove</c>.
    /// </summary>
    /// <param name="looks">What a list's <c>Exists</c> asks, as written.</param>
    /// <param name="values">What the property pass left of each property a <c>Remove</c> reads, by its name, its case ignored.</param>
    /// <param name="project">The project file, by its full path.</param>
    internal static IReadOnlyList<string> Made(IReadOnlyList<string> looks, IReadOnlyDictionary<string, string> values, string project)
    {
        var folder = Path.GetDirectoryName(project)!;
        var made = new List<string>(looks.Count);

        foreach (var look in looks)
        {
            var parts = Parts(look);
            var paths = new List<string> { parts[0] };

            for (var at = 1; at + 1 < parts.Count; at += 2)
            {
                var file = parts[at];

                // Its written escapes kept until it is parted at each ';', so an escaped one stands in a path, as the build tool
                // parts an item's attribute before it reads the escapes of each part.
                foreach (var path in (Value(parts[at + 1], Of(file, project, values, atCall: null), escaped: true).Made ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    Work.Step();

                    if (Full(MSBuildArguments.Unescaped(path), folder) is { } full)
                    {
                        paths.Add(full);
                    }
                }
            }

            made.Add(Join(paths));
        }

        return made;
    }

    /// <summary>
    /// The paths each of <paramref name="looks"/> (the looks the graph's listing of a project's item types keeps, <see cref="Made"/>) asks, as the
    /// design-time build's answer gives its list: each item of it (<paramref name="items"/>: by its full path, else its spec)
    /// from the project's folder, and each path a <c>Remove</c> of it after names, as made; each once, in order. A step an item
    /// and a path.
    /// </summary>
    /// <param name="looks">What a list's <c>Exists</c> asks: its name, then each path a <c>Remove</c> of it after names.</param>
    /// <param name="items">Each item of a list the answer gives, by its full path, else its spec, by the list's name.</param>
    /// <param name="project">The project file, by its full path.</param>
    internal static IReadOnlyList<string> Looked(IReadOnlyList<string> looks, Func<string, IEnumerable<string>> items, string project)
    {
        var folder = Path.GetDirectoryName(project)!;
        var looked = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var look in looks)
        {
            var parts = Parts(look);

            foreach (var path in items(parts[0]).Select(item => Full(item, folder)).Concat(parts.Skip(1)))
            {
                Work.Step();

                if (path is not null && seen.Add(path))
                {
                    looked.Add(path);
                }
            }
        }

        return looked;
    }

    /// <summary>
    /// What a probe at <paramref name="path"/> finds on the disk as it stands: a file, a folder or nothing - or, where its name
    /// holds a wildcard, the names of the files and the folders of its folder the wildcard takes, in order (<see cref="Listed"/>).
    /// Work is a step a name its folder holds. Of the registry (<see cref="CSharpFunctions.Registry"/>): the value it holds
    /// there as the build tool reads it, an empty one apart from none (<see cref="Registry"/>). None where it cannot be told -
    /// a folder that cannot be listed, a value of the registry that cannot be read - which no listing is kept by, and why:
    /// the one rule of a read that cannot be told.
    /// </summary>
    /// <param name="fileSystem">The file system.</param>
    /// <param name="path">A path a probe looks at (what the graph's listing of a project's item types probes).</param>
    /// <param name="registry">What the registry holds of its views, its key and its value's name; the machine's where none is given (<see cref="PlatformRegistry.Value"/>).</param>
    public static (string? State, string? Unread) State(IFileSystem fileSystem, string path, Func<string, string, string, RegistryRead>? registry = null)
    {
        if (Registry(path, registry) is { } found)
        {
            return found.Found switch
            {
                RegistryFound.Absent => ("registry\0absent", null),
                RegistryFound.Value => ("registry\0value\0" + found.Text, null),
                _ => (null, found.Text),
            };
        }

        try
        {
            var name = Path.GetFileName(path);

            if (!name.Contains('*') && !name.Contains('?'))
            {
                return (fileSystem.IsFileOrRaise(path) ? FileState : fileSystem.IsDirectoryOrRaise(path) ? FolderState : "absent", null);
            }

            var folder = Path.GetDirectoryName(path)!;

            if (!fileSystem.IsDirectoryOrUnlooked(folder))
            {
                return ("absent", null);
            }

            var taken = new List<string>();

            foreach (var (entry, suffix) in fileSystem.EnumerateFiles(folder, recursive: false).Select(file => (file, string.Empty)).Concat(fileSystem.EnumerateDirectories(folder).Select(sub => (sub, "/"))))
            {
                Work.Step();

                if (Path.GetFileName(entry) is { Length: > 0 } taking && FileSystemName.MatchesSimpleExpression(name, taking, ignoreCase: true))
                {
                    taken.Add(taking + suffix);
                }
            }

            return (Listed + string.Join('\0', taken.Order(StringComparer.Ordinal)), null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return (null, ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>
    /// What the registry holds where a probe of it at <paramref name="path"/> (<see cref="CSharpFunctions.Registry"/>: its views,
    /// its key and its value's name) reads, as <paramref name="registry"/> finds it - the machine's where none is given
    /// (<see cref="PlatformRegistry.Value"/>); null where it is no probe of the registry.
    /// </summary>
    internal static RegistryRead? Registry(string path, Func<string, string, string, RegistryRead>? registry)
        => path.StartsWith(CSharpFunctions.Registry, StringComparison.Ordinal) && Parts(path[CSharpFunctions.Registry.Length..]) is [var views, var key, var name]
            ? (registry ?? PlatformRegistry.Value)(views, key, name)
            : null;

    /// <summary>The full path <paramref name="written"/> makes from the folder <paramref name="from"/>, its backslashes read as the build tool reads them; null where no file can stand at it.</summary>
    internal static string? Full(string written, string from)
    {
        try
        {
            return Path.GetFullPath(MSBuildPaths.Fixed(written), from);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>What <paramref name="probe"/> reads of a property, by its name, its case ignored, read where it is written (<see cref="Of(string, string, IReadOnlyDictionary{string, string}, IReadOnlyDictionary{string, string})"/>).</summary>
    internal static Func<string, string> Of(CSharpProbe probe, string project, IReadOnlyDictionary<string, string> values)
        => Of(probe.In, project, values, probe.AtCall);

    /// <summary>
    /// What a text written in <paramref name="file"/> reads of a property, by its name, its case ignored - the one reader of
    /// it: a file's own of the file, the project's own of <paramref name="project"/>
    /// (<see cref="CSharpPropertyPass.OwnOf(string, string, string)"/>); else what it held where the evaluation reads the text,
    /// as a capture told it (<paramref name="atCall"/>, <see cref="CSharpProbe.AtCall"/>); else what the property pass left of
    /// it (<paramref name="values"/>) - empty where none is, as the build tool reads a property nothing sets. Never what a
    /// target sets after the pass.
    /// </summary>
    internal static Func<string, string> Of(string file, string project, IReadOnlyDictionary<string, string> values, IReadOnlyDictionary<string, string>? atCall)
        => name => CSharpPropertyPass.OwnOf(name, file, project)
            ?? (atCall is { } held && held.TryGetValue(name, out var value) ? value : values.GetValueOrDefault(name, string.Empty));

    /// <summary>
    /// What <paramref name="text"/> makes: each <c>$(Name)</c> the value <paramref name="values"/> gives it where the text is
    /// read (<see cref="Of(CSharpProbe, string, IReadOnlyDictionary{string, string})"/>), and each <c>$(</c> the expander
    /// reads as no property (<c>$( Name )</c>) blank (<see cref="CSharpFunctions.PropertyRead"/>); or why it makes none the
    /// answer gives: a property function, the registry, an item list or an item's metadata, a value never closed. Its
    /// written text with each <c>%XX</c> the character it escapes, as the build tool reads a path - or, where
    /// <paramref name="escaped"/>, as written, for a list its caller parts at each <c>;</c> before it reads the escapes of
    /// each part, as the build tool parts an item's attribute (<see cref="Made"/>). Read once, a step a character.
    /// </summary>
    internal static (string? Made, string? Why) Value(string text, Func<string, string> values, bool escaped = false)
    {
        var made = new StringBuilder();

        // Its parts as the one scan of a value's reads them (CSharpFunctions.ValueParts): written text, each %XX of it the
        // character it escapes where it is read as a path; a property by its value.
        foreach (var (mark, name) in CSharpFunctions.ValueParts(text))
        {
            if (mark == '\0')
            {
                made.Append(escaped ? name! : MSBuildArguments.Unescaped(name!));
                continue;
            }

            if (mark != '$')
            {
                return (null, "it is made of items, which no value of the build tool's answer gives");
            }

            if (name is null)
            {
                return (null, "a value it opens is never closed");
            }

            // A $( as the expander reads its text whole (CSharpFunctions.PropertyRead): a property's value, or blank.
            switch (CSharpFunctions.PropertyRead(name))
            {
                case CSharpPropertyRead.Value:
                    made.Append(values(name));
                    break;

                case CSharpPropertyRead.Registry:
                    return (null, "it is made of the registry, whose value the build tool's answer does not give");

                case CSharpPropertyRead.Function:
                    return (null, "it is made by a property function, whose value the build tool's answer does not give");
            }
        }

        return (made.ToString(), null);
    }

    /// <summary>Whether what <paramref name="probe"/> asks - its path, and its start - reads a property of <paramref name="names"/> or one of the project's place (<see cref="Reads(string, IReadOnlySet{string}, bool)"/>).</summary>
    internal static bool Reads(CSharpProbe probe, IReadOnlySet<string> names)
        => Reads(probe.Path, names) || (probe.Start is { } start && Reads(start, names));

    /// <summary>
    /// Whether <paramref name="text"/> reads a property of <paramref name="names"/> or one of the project's place
    /// (<see cref="CSharpPropertyPass.ProjectsOwn"/>): each <c>$(</c> of it followed by a name - inside a property function's arguments too,
    /// <c>$([MSBuild]::NormalizePath($(Root)))</c> reading <c>Root</c> - one of them (<see cref="CSharpFunctions.Named"/>); of a
    /// condition (<paramref name="condition"/>), in each text MSBuild's condition scanner hands the expander. Read once, a
    /// step a character.
    /// </summary>
    internal static bool Reads(string text, IReadOnlySet<string> names, bool condition = false)
        => CSharpFunctions.Named(text, condition).Any(read => text[read.Start..read.End] is var name && (names.Contains(name) || CSharpPropertyPass.ProjectsOwn(name)));
}

/// <summary>How a project's evaluation looks at a path (<see cref="CSharpProbe"/>).</summary>
public enum CSharpProbeKind
{
    /// <summary>An <c>Exists</c> of a condition or a property's value: the path it asks.</summary>
    Exists,

    /// <summary>An import that resolved to no file, or whose path holds a wildcard: its path, or the files a wildcard of its name takes.</summary>
    Import,

    /// <summary>An <c>Above</c> function: its name in its start folder and in each above it, up to the first holding it.</summary>
    Above,

    /// <summary>A property function that reads a file's text (<c>ReadAllText</c>): the file, by its content.</summary>
    Read,

    /// <summary>A property function that lists a folder (<c>GetFiles</c>, <c>GetDirectories</c>): the names its pattern takes there.</summary>
    Listing,

    /// <summary>A property function that reads a time or the attributes of what is at a path, which no state of a path the tool keeps tells.</summary>
    Unwatched,

    /// <summary>
    /// A read of the registry (<c>$(Registry:Key@Value)</c>, <c>GetRegistryValue</c>, <c>GetRegistryValueFromView</c>): the value
    /// it holds; its parts its views, its key and its value's name (<see cref="CSharpProbe.Parts"/>).
    /// </summary>
    Registry,

    /// <summary>
    /// A call of the machine (<see cref="CSharpCall.Machine"/>): its path the whole value it stands in, as written
    /// (<see cref="CSharpFunctions.Read"/>), found by what the build tool answers of it, each property it reads filled with
    /// the project's answer (<see cref="CSharpFunctions.Machine"/>).
    /// </summary>
    Machine,

    /// <summary>
    /// An item function <c>Exists</c> called of a list's own items (<c>@(Name-&gt;Exists())</c>): whether a file or a folder is
    /// at each path the list holds where it is called, from the project's folder - its items as the design-time build's answer
    /// gives them, and each path a <c>Remove</c> of it after names (the looks the graph's listing of a project's item types keeps).
    /// </summary>
    Items,
}

/// <summary>A path a project's evaluation looks at, as its preprocessed project writes it (<see cref="CSharpProbes"/>).</summary>
/// <param name="Kind">How it looks.</param>
/// <param name="Path">The path it asks, or the name an <c>Above</c> function looks for, as written; of one made of parts, the parts as written, a <c>|</c> before each but the first.</param>
/// <param name="Start">The folder an <c>Above</c> function starts at, as written; null for the others, and where it names none (the folder of the file it is written in).</param>
/// <param name="In">The file it is written in, by its full path: of whose folder a relative path, and <c>MSBuildThisFile...</c>, are.</param>
public sealed record CSharpProbe(CSharpProbeKind Kind, string Path, string? Start, string In)
{
    /// <summary>Why it names no path the tool can watch as it is written - a call it makes is never closed, it asks a time; null where it is whole.</summary>
    public string? Broken { get; init; }

    /// <summary>
    /// The parts of what it reads where it reads by more than one - a read of the registry: its views, its key and its value's
    /// name - each as written, each made of the answer's values apart, so a <c>|</c> a value holds is never taken for one
    /// between two (<see cref="CSharpProbes.Joined"/>); null where it reads by its path alone.
    /// </summary>
    public IReadOnlyList<string>? Parts { get; init; }

    /// <summary>
    /// Where the evaluation's property pass makes it - a look at the disk or the registry, a call of the machine - where it
    /// reads a property that is not one value wherever it is read (<see cref="CSharpProbes.Inputs(CSharpProbe)"/>,
    /// <see cref="CSharpPropertyPass.Constant"/>): captured there (<see cref="CSharpPropertyPass.Copy"/>); null for any other,
    /// and for one read once every property is set - an item's - whose properties are what the pass left
    /// (what the property pass left).
    /// </summary>
    internal CSharpSite? Site { get; init; }

    /// <summary>
    /// What each property it reads held where it is made (<see cref="Site"/>), by its name, its case ignored - as its capture
    /// told it, but one that is one value wherever it is read; null where it is not captured.
    /// </summary>
    internal IReadOnlyDictionary<string, string>? AtCall { get; init; }
}
