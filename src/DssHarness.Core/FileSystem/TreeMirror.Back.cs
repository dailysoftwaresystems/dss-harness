using System.Globalization;
using System.Text;
using DssHarness.Core.Git;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The way back from a mirror to its tree: what a command that writes the tree did to the mirror's work tree, carried to the
/// tree itself through held directories (<see cref="SyncBack"/>), journaled before its first write and finished at the next
/// hold of the mirror where it was stopped part way (<see cref="Finished"/>).
/// </summary>
internal sealed partial class TreeMirror
{
    /// <summary>The journal of a sync back under way, in the mirror's place: its plan, written whole before its first write.</summary>
    private const string Journal = "sync-back";

    /// <summary>The pathspecs a command over the mirror is given to leave out what the mirror leaves out, in the mirror's place.</summary>
    private const string PathspecFile = "pathspecs";

    /// <summary>Why what git did to a file the tool made is not carried to the tree, as a sync back says it.</summary>
    private const string MadeNotCarried = "a file the tool made in the mirror, in place of the work's, which git rewrote or removed: the tree's is left as it is";

    /// <summary>
    /// What the sync back a crash left part way did not carry to the tree, each by its path and why: finished when the
    /// mirror was held (<see cref="Hold"/>), before what the crash left was removed; empty where none was pending.
    /// </summary>
    public IReadOnlyList<LeftOutOf> Finished { get; private init; } = [];

    /// <summary>
    /// Each entry the mirror leaves out (<see cref="LeftOut"/>), by its path from the tree's root as bytes, names that are no
    /// UTF-8 by the bytes the system gave them: what names it to git exactly, in a file of pathspecs (<see cref="Pathspecs"/>).
    /// None inside a git directory the mirror holds (<see cref="Nameable"/>).
    /// </summary>
    internal IEnumerable<byte[]> LeftOutPaths() => Nameable().Select(one => one.Bytes);

    /// <summary>
    /// Each entry the mirror leaves out that git can name (<see cref="Nameable"/>), by its path as said and why: what a command
    /// that stages from the work tree is weighed against (<see cref="GitMirrors.Staged"/>).
    /// </summary>
    internal IReadOnlyList<LeftOutOf> LeftOutNamed => [.. Nameable().Select(one => one.Said)];

    /// <summary>
    /// Each entry the mirror leaves out that git can name, by its path's bytes and as said (<see cref="LeftOut"/>), and why:
    /// every one but those inside a git directory the mirror holds - a <c>.git</c> directory below the root, or the root's
    /// own - which is no path git tracks, stages or names, as git refuses every path through a <c>.git</c>. A <c>.git</c>
    /// left out itself is one: it is what tells git a submodule is there. Walked on a stack of its own, never a recursion.
    /// </summary>
    private IEnumerable<(byte[] Bytes, LeftOutOf Said)> Nameable()
    {
        var pending = new Stack<(byte[] Prefix, string Said, Known Known)>();
        pending.Push(([], string.Empty, _known));

        while (pending.TryPop(out var at))
        {
            foreach (var (name, why) in at.Known.LeftOut)
            {
                yield return (Joined(at.Prefix, at.Known.Untold.TryGetValue(name, out var bytes) ? bytes : Encoding.UTF8.GetBytes(name)), new LeftOutOf(System.IO.Path.Join(at.Said, name), why));
            }

            foreach (var (name, below) in at.Known.Below.Where(pair => !Names.Equals(pair.Key, GitFile.Name)))
            {
                pending.Push((Joined(at.Prefix, Encoding.UTF8.GetBytes(name)), System.IO.Path.Join(at.Said, name), below));
            }
        }
    }

    /// <summary>
    /// Writes the file of pathspecs that gives a command over the mirror every path of the tree, from any directory of it
    /// (<c>:(top)</c>), but those the mirror leaves out (<see cref="LeftOutPaths"/>), each by its bytes as a name and never a
    /// pattern (<c>:(top,literal,exclude)</c>), each ended by a NUL - as git reads <c>--pathspec-from-file</c> with
    /// <c>--pathspec-file-nul</c>, where no name needs quoting and none is too long for a command line. Measured with git
    /// 2.56.0.windows.4: <c>git add -A -- ':(top)' ':(top,literal,exclude)a?b'</c> stages <c>axb</c> and leaves <c>a?b</c>,
    /// as git matches a pathspec literally first and then as a glob.
    /// </summary>
    /// <returns>The file, whole.</returns>
    /// <exception cref="IOException">It could not be written.</exception>
    internal string Pathspecs()
    {
        using var own = HeldDirectory.Hold(_native, _place, _place, make: false);

        own.Write(PathspecFile, stream =>
        {
            stream.Write(":(top)\0"u8);

            foreach (var path in LeftOutPaths())
            {
                stream.Write(":(top,literal,exclude)"u8);
                stream.Write(path);
                stream.WriteByte(0);
            }
        });

        return System.IO.Path.Join(_place, PathspecFile);
    }

    /// <summary>Forgets what the syncs knew of each directory, so the next sync lists every one: the mirror's work tree was written by another than the sync.</summary>
    internal void Forget() => _known = new Known();

    /// <summary>
    /// What the mirror's work tree holds now, a listing by handles, O(entries): each entry by its path from the work tree's
    /// root, what it is, what tells it from every other file (its device and inode), and for a regular file what told the
    /// tree's own from every other as the mirror took it - the same where it is linked, the tree's file's where it is a copy -
    /// the root's own <c>.git</c> link left out, and every file the tool made (<see cref="Known.Made"/>) kept apart, by its
    /// identity alone (<see cref="MirrorListing.Made"/>). A name that is no UTF-8 is listed by its bytes, as the system gave
    /// them, and a directory so named entered by them (<see cref="HeldName.Bytes"/>): git can make one, and the sync back
    /// carries it to the tree by them. The baseline a command that writes the tree over the mirror is weighed against
    /// (<see cref="SyncBack"/>).
    /// </summary>
    /// <param name="cancellationToken">Stops the listing between entries.</param>
    /// <exception cref="IOException">A directory of the mirror could not be held or listed.</exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    internal MirrorListing Listed(CancellationToken cancellationToken)
    {
        var entries = new Dictionary<string, MirrorEntry>(Names);
        var made = new Dictionary<string, byte[]?>(Names);
        var top = HeldDirectory.Hold(_native, Path, Path, make: false);

        // Each directory entered, by the bytes of its path, and whether every name on the way to it is told.
        var at = new Stack<(byte[] Bytes, bool Told)>();
        at.Push(([], true));

        foreach (var step in HeldDirectory.WalkWhere(top, (_, entry, _) => entry.Kind == PathKind.Directory, cancellationToken))
        {
            var (prefix, toldOnTheWay) = at.Peek();
            var said = System.IO.Path.Join(step.Relative, step.Entry.Said);
            var bytes = Joined(prefix, step.Entry.Bytes ?? Encoding.UTF8.GetBytes(step.Entry.Name));
            var told = toldOnTheWay && step.Entry.Told;
            var key = Keyed(said, told);

            switch (step.Kind)
            {
                case HeldWalkKind.Fell or HeldWalkKind.Unread:
                    throw new IOException($"the mirror's '{said}' could not be listed: {step.Why?.Message}", step.Why);

                case HeldWalkKind.Left:
                    at.Pop();
                    break;

                case HeldWalkKind.Entering:
                    entries[key] = new MirrorEntry(PathKind.Directory, step.Child!.Identity(), null, bytes);
                    at.Push((bytes, told));
                    break;

                default:
                    // The harness's own link to a sealed git directory: none of git's.
                    if (!_gitMirrored && step.Relative.Length == 0 && Names.Equals(step.Entry.Name, GitFile.Name))
                    {
                        break;
                    }

                    var identity = step.Directory.IdentityOf(step.Entry);

                    // A file the tool made: never carried to the tree, and what git did to it said.
                    if (told && IsMade(said))
                    {
                        made[said] = identity;
                        break;
                    }
                    entries[key] = new MirrorEntry(step.Entry.Kind, identity, step.Entry.Kind == PathKind.File ? (told ? CopiedFrom(said) : null) ?? identity : null, bytes);
                    break;
            }
        }

        return new MirrorListing(entries) { Made = made };
    }

    /// <summary>
    /// The key of an entry of a listing: its path as said, where every name on the way is told; else the same after a NUL,
    /// which no told path holds, so a name that is no UTF-8, said by its bytes escaped (<see cref="HeldName.Said"/>), is
    /// never taken for a told one that reads alike.
    /// </summary>
    private static string Keyed(string said, bool told) => told ? said : "\0" + said;

    /// <summary>The path a listing's key says (<see cref="Keyed"/>).</summary>
    private static string Unkeyed(string key) => key.StartsWith('\0') ? key[1..] : key;

    /// <summary>A path's bytes, a name's bytes after it, parted by <c>/</c>.</summary>
    private static byte[] Joined(byte[] prefix, byte[] name) => prefix.Length == 0 ? name : [.. prefix, (byte)'/', .. name];

    /// <summary>
    /// Carries to the tree what a command did to the mirror's work tree since <paramref name="baseline"/> was listed: the
    /// mirror listed again, the two weighed (<see cref="Planned"/>), the plan journaled whole in the mirror's place before
    /// the first write, each step applied through held directories (<see cref="Applied"/>), the journal removed, and what the
    /// syncs knew forgotten, as the mirror's work tree was written by another. A step whose entry the work changed in the
    /// tree since the baseline - or whose name the mirror left out, which the tree holds as something git never saw - is not
    /// applied, nothing else changed for it, and said. Linear in the entries; never stopped part way once begun but by a
    /// crash, which the next hold of the mirror finishes (<see cref="Finished"/>). What the syncs knew is forgotten however
    /// it ends - a failure among it - as git wrote the mirror's directories whatever was carried, and a directory stood by the
    /// tree's times would else keep git's writes as the tree's.
    /// </summary>
    /// <param name="baseline">The mirror's work tree as it was listed before the command.</param>
    /// <returns>Each entry not applied, by its path and why.</returns>
    /// <exception cref="IOException">The mirror could not be listed again, or the journal not written: nothing was applied.</exception>
    internal IReadOnlyList<LeftOutOf> SyncBack(MirrorListing baseline)
    {
        ArgumentNullException.ThrowIfNull(baseline);

        try
        {
            var now = Listed(CancellationToken.None);
            var steps = Planned(baseline, now);

            // A file the tool made that git rewrote or removed is the tool's, never carried, and said.
            var left = baseline.Made
                .Where(pair => !now.Made.TryGetValue(pair.Key, out var after) || after is null || pair.Value is null || !after.AsSpan().SequenceEqual(pair.Value))
                .Select(pair => new LeftOutOf(pair.Key, MadeNotCarried))
                .ToList();

            if (steps.Count > 0)
            {
                using (var own = HeldDirectory.Hold(_native, _place, _place, make: false))
                {
                    own.Write(Journal, stream => Journaled(stream, steps));
                }

                left.AddRange(AppliedAll(_native, _tree, Path, steps));

                using (var own = HeldDirectory.Hold(_native, _place, _place, make: false))
                {
                    own.DeleteFile(Journal);
                }
            }

            return left;
        }
        finally
        {
            Forget();
        }
    }

    /// <summary>
    /// The steps that carry <paramref name="now"/> to the tree, weighed against <paramref name="baseline"/>: removals first,
    /// the deepest first - an entry git removed, or one whose kind it changed - then what git made, the shallowest first - a
    /// directory, a regular file of another inode or none before, a link - so a directory is emptied before it is removed
    /// and made before anything goes into it. A regular file of the same inode is none: git wrote it through its link, or did
    /// not touch it. Each says what the tree held at the baseline, so a step is applied only where the tree still does.
    /// </summary>
    private static List<BackStep> Planned(MirrorListing baseline, MirrorListing now)
    {
        var removed = new List<BackStep>();
        var made = new List<BackStep>();

        foreach (var (key, was) in baseline.Entries)
        {
            if (!now.Entries.TryGetValue(key, out var stands) || stands.Kind != was.Kind)
            {
                removed.Add(new BackStep(BackAct.Remove, Unkeyed(key), was.Bytes, was.Kind, was.Kind == PathKind.File ? was.TreeIdentity : null, null));
            }
        }

        foreach (var (key, stands) in now.Entries)
        {
            var had = baseline.Entries.TryGetValue(key, out var was) && was.Kind == stands.Kind;
            var path = Unkeyed(key);

            switch (stands.Kind)
            {
                case PathKind.Directory when !had:
                    made.Add(new BackStep(BackAct.Make, path, stands.Bytes, PathKind.None, null, null));
                    break;

                case PathKind.File when !had || !Same(was.Identity, stands.Identity):
                    made.Add(new BackStep(BackAct.Put, path, stands.Bytes, had ? PathKind.File : PathKind.None, had ? was.TreeIdentity : null, stands.Identity));
                    break;

                case PathKind.Link when !had || !Same(was.Identity, stands.Identity):
                    made.Add(new BackStep(BackAct.Relink, path, stands.Bytes, had ? PathKind.Link : PathKind.None, null, stands.Identity));
                    break;
            }
        }

        return
        [
            .. removed.OrderByDescending(step => Depth(step.Path)).ThenBy(step => step.Path, StringComparer.Ordinal),
            .. made.OrderBy(step => Depth(step.Path)).ThenBy(step => step.Path, StringComparer.Ordinal),
        ];

        static int Depth(string path) => path.Count(character => character == '/');
    }

    /// <summary>Each of <paramref name="steps"/> applied in order (<see cref="Applied"/>); those not applied, said.</summary>
    private static List<LeftOutOf> AppliedAll(IHeldNative native, string tree, string work, IReadOnlyList<BackStep> steps)
    {
        var left = new List<LeftOutOf>();

        foreach (var step in steps)
        {
            if (Applied(native, tree, work, step) is { } notApplied)
            {
                left.Add(notApplied);
            }
        }

        return left;
    }

    /// <summary>
    /// Applies <paramref name="step"/> to <paramref name="tree"/> from the mirror's work tree <paramref name="work"/>, each
    /// directory held from its root by its handle, name by name as the step's bytes give them - a name that is no UTF-8 by
    /// its bytes (<see cref="HeldName.Bytes"/>) - never through a link; done already where the tree holds what the step
    /// makes, so a journal applied again finishes what was begun and repeats nothing. A regular file is hard-linked from the
    /// mirror into the tree under a name of its own and renamed over the entry - the very inode git wrote, as the mirror
    /// holds the tree's files - and copied by its bytes there where the system refuses the link; a link made again saying
    /// what the mirror's says; a directory made, or removed where it is empty.
    /// </summary>
    /// <returns>Why it was not applied; null where it was, or was already.</returns>
    private static LeftOutOf? Applied(IHeldNative native, string tree, string work, BackStep step)
    {
        var names = Named(step.Bytes);
        var entry = names[^1];
        HeldDirectory? into = null;

        try
        {
            into = Along(native, tree, names);
            var kind = into.KindOf(entry);

            switch (step.Act)
            {
                case BackAct.Remove:
                    if (kind == PathKind.None)
                    {
                        return null;
                    }

                    if (!AsAtBaseline(into, entry, kind, step))
                    {
                        return NotApplied(step, ChangedMeanwhile);
                    }

                    if (kind == PathKind.Directory)
                    {
                        return into.RemoveIfEmpty(entry) ? null : NotApplied(step, "git removed it, and the tree's holds what git never had in the mirror: what the work made since, or what the mirror leaves out");
                    }

                    into.DeleteFile(entry);
                    return null;

                case BackAct.Make:
                    if (kind == PathKind.Directory)
                    {
                        return null;
                    }

                    if (kind != PathKind.None)
                    {
                        return NotApplied(step, ChangedMeanwhile);
                    }

                    into.MakeBelow(entry);
                    return null;

                default:
                    using (var from = Along(native, work, names))
                    {
                        return Placed(from, into, entry, kind, step);
                    }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return NotApplied(step, $"it could not be written: {ex.Message.TrimEnd('.')}");
        }
        finally
        {
            into?.Dispose();
        }
    }

    /// <summary>The names of a path's bytes, parted by <c>/</c>, each told where its bytes are UTF-8 and kept as bytes where not.</summary>
    private static List<HeldName> Named(byte[] path)
    {
        var names = new List<HeldName>();
        var start = 0;

        for (var at = 0; at <= path.Length; at++)
        {
            if (at == path.Length || path[at] == (byte)'/')
            {
                names.Add(HeldName.Of(path[start..at], PathKind.None));
                start = at + 1;
            }
        }

        return names;
    }

    /// <summary>A path as said, from its bytes (<see cref="HeldName.Said"/>, name by name).</summary>
    private static string Said(byte[] path) => string.Join('/', Named(path).Select(name => name.Said));

    /// <summary>The directory of <paramref name="root"/> the last of <paramref name="names"/> is in, held from the root by handles, name by name, never through a link.</summary>
    private static HeldDirectory Along(IHeldNative native, string root, List<HeldName> names)
    {
        var held = HeldDirectory.Hold(native, root, root, make: false);

        try
        {
            foreach (var name in names.Take(names.Count - 1))
            {
                var next = held.Below(name, make: false);
                held.Dispose();
                held = next;
            }

            return held;
        }
        catch
        {
            held.Dispose();
            throw;
        }
    }

    /// <summary>What is said of a step whose entry the tree no longer holds as it did at the baseline.</summary>
    private const string ChangedMeanwhile = "the tree's entry is not what the mirror held before git was asked: the work changed it since, or the mirror leaves it out";

    /// <summary>A file or a link of the mirror's put in the tree (<see cref="Applied"/>), under a told name of its own first, then renamed over the entry by its own name.</summary>
    private static LeftOutOf? Placed(HeldDirectory from, HeldDirectory into, HeldName entry, PathKind kind, BackStep step)
    {
        var link = step.Act == BackAct.Relink;

        if (from.KindOf(entry) != (link ? PathKind.Link : PathKind.File) || !Same(from.IdentityOf(entry), step.MirrorIdentity))
        {
            return NotApplied(step, "what git wrote in the mirror is no longer there as it was");
        }

        // Done already: the very inode, or a link that says the same.
        if (link ? kind == PathKind.Link && SameLink(from, into, entry) : kind == PathKind.File && Same(into.IdentityOf(entry), step.MirrorIdentity))
        {
            return null;
        }

        if (!AsAtBaseline(into, entry, kind, step))
        {
            return NotApplied(step, ChangedMeanwhile);
        }

        var temporary = $"{(entry.Told ? entry.Name : "untold")}.dssharness-{Guid.NewGuid().ToString("N")[..8]}";

        try
        {
            if (link)
            {
                from.CopyLink(entry, into, temporary);
            }
            else
            {
                from.Link(entry, into, temporary);
            }
        }
        catch (Exception ex) when (!link && ex is IOException or UnauthorizedAccessException)
        {
            // The system refused the link: the bytes, written beside and renamed over it below.
            from.CopyInto(entry, into, temporary);
        }

        try
        {
            into.Move(temporary, into, entry);
        }
        catch
        {
            Gone(into, temporary);
            throw;
        }

        return null;
    }

    /// <summary>Whether the links named <paramref name="entry"/> of <paramref name="from"/> and <paramref name="into"/> say the same: as they lead, for a told name; byte for byte, for one that is no UTF-8.</summary>
    private static bool SameLink(HeldDirectory from, HeldDirectory into, HeldName entry)
        => entry.Told ? Equals(into.LinkOf(entry.Name), from.LinkOf(entry.Name)) : Same(into.LinkSays(entry), from.LinkSays(entry));

    /// <summary>Whether the entry <paramref name="entry"/> of <paramref name="into"/>, of <paramref name="kind"/>, is what <paramref name="step"/> says the tree held at the baseline.</summary>
    private static bool AsAtBaseline(HeldDirectory into, HeldName entry, PathKind kind, BackStep step)
        => kind == step.Expected && (step.Expected != PathKind.File || Same(into.IdentityOf(entry), step.ExpectedIdentity));

    /// <summary>A step not applied, said by its path and why.</summary>
    private static LeftOutOf NotApplied(BackStep step, string why) => new(step.Path, why);

    /// <summary>Whether two identities are both told and the same.</summary>
    private static bool Same(byte[]? one, byte[]? other) => one is not null && other is not null && one.AsSpan().SequenceEqual(other);

    /// <summary>
    /// What told the tree's regular file at <paramref name="path"/> from every other where the mirror holds a copy of it
    /// (<see cref="Known.Copies"/>); null where it holds the very inode.
    /// </summary>
    private byte[]? CopiedFrom(string path)
    {
        var names = path.Split('/');
        var known = _known;

        foreach (var name in names[..^1])
        {
            if (!known.Below.TryGetValue(name, out var below))
            {
                return null;
            }

            known = below;
        }

        return known.Copies.TryGetValue(names[^1], out var copy) ? copy.Identity : null;
    }

    /// <summary>Whether the file at <paramref name="path"/>, a told path from the work tree's root, is one the tool made (<see cref="Known.Made"/>).</summary>
    private bool IsMade(string path)
    {
        var names = path.Split('/');
        var known = _known;

        foreach (var name in names[..^1])
        {
            if (!known.Below.TryGetValue(name, out var below))
            {
                return false;
            }

            known = below;
        }

        return known.Made.Contains(names[^1]);
    }

    /// <summary>The journal's lines, one a step: what it does, the bytes of its path in base 64, what the tree held, and the identities in hex.</summary>
    private static void Journaled(Stream stream, IReadOnlyList<BackStep> steps)
    {
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true) { NewLine = "\n" };

        foreach (var step in steps)
        {
            writer.WriteLine(string.Join(
                ' ',
                step.Act.ToString(),
                Convert.ToBase64String(step.Bytes),
                step.Expected.ToString(),
                step.ExpectedIdentity is { } expected ? Convert.ToHexString(expected) : "-",
                step.MirrorIdentity is { } mirrored ? Convert.ToHexString(mirrored) : "-"));
        }
    }

    /// <summary>The steps a journal holds (<see cref="Journaled"/>).</summary>
    /// <exception cref="FormatException">A line is none a journal holds.</exception>
    private static List<BackStep> Read(HeldDirectory own)
    {
        var steps = new List<BackStep>();
        using var reader = new StreamReader(own.OpenRead(Journal), Encoding.UTF8);

        while (reader.ReadLine() is { } line)
        {
            if (line.Split(' ') is not [var act, var path, var expected, var expectedIdentity, var mirrorIdentity]
                || !Enum.TryParse<BackAct>(act, out var backAct)
                || !Enum.TryParse<PathKind>(expected, out var expectedKind))
            {
                throw new FormatException($"'{line}' is no step of a sync back");
            }

            var bytes = Convert.FromBase64String(path);

            steps.Add(new BackStep(
                backAct,
                Said(bytes),
                bytes,
                expectedKind,
                expectedIdentity == "-" ? null : Convert.FromHexString(expectedIdentity),
                mirrorIdentity == "-" ? null : Convert.FromHexString(mirrorIdentity)));
        }

        return steps;
    }

    /// <summary>
    /// Finishes the sync back a crash left part way in the mirror at <paramref name="place"/>, where its journal is there:
    /// each step applied again (<see cref="Applied"/>), which repeats nothing done, from the mirror the crash left - kept
    /// until now - and the journal removed. Where the mirror's files are gone, each step that needed one is said not
    /// applied; where the journal cannot be read, that is said. Never dropped silently.
    /// </summary>
    /// <returns>What was not applied; empty where nothing was pending.</returns>
    private static IReadOnlyList<LeftOutOf> FinishPending(IHeldNative native, string tree, string place)
    {
        var parent = System.IO.Path.GetDirectoryName(place)!;
        HeldDirectory own;

        try
        {
            using var above = HeldDirectory.Hold(native, parent, parent, make: false);

            if (above.KindOf(System.IO.Path.GetFileName(place)) != PathKind.Directory)
            {
                return [];
            }

            own = above.Below(System.IO.Path.GetFileName(place), make: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        using (own)
        {
            if (own.KindOf(Journal) != PathKind.File)
            {
                return [];
            }

            List<LeftOutOf> left;

            try
            {
                left = AppliedAll(native, tree, System.IO.Path.Join(place, Work), Read(own));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
            {
                left = [new LeftOutOf(string.Empty, $"a sync back of the mirror stopped part way and its journal could not be read ({ex.Message.TrimEnd('.')}): what git wrote over the mirror may not all be in the tree")];
            }

            own.DeleteFile(Journal);

            return left;
        }
    }
}

/// <summary>The mirror's work tree as listed (<see cref="TreeMirror.Listed"/>).</summary>
/// <param name="Entries">Each entry by its path from the work tree's root as said; one with a name that is no UTF-8 on the way after a NUL, which no told path holds.</param>
internal sealed record MirrorListing(IReadOnlyDictionary<string, MirrorEntry> Entries)
{
    /// <summary>Each file the tool made in the mirror, by its path as said, with what tells it from every other: never carried to the tree.</summary>
    public IReadOnlyDictionary<string, byte[]?> Made { get; init; } = new Dictionary<string, byte[]?>();
}

/// <summary>One entry of the mirror's work tree as listed.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Identity">What tells it from every other file: its device and inode; null where the system cannot say.</param>
/// <param name="TreeIdentity">For a regular file, what told the tree's own from every other as the mirror took it; null for any other.</param>
/// <param name="Bytes">Its path from the work tree's root, as the bytes of its names parted by <c>/</c>.</param>
internal readonly record struct MirrorEntry(PathKind Kind, byte[]? Identity, byte[]? TreeIdentity, byte[] Bytes);

/// <summary>What a step of a sync back does (<see cref="BackStep"/>).</summary>
internal enum BackAct
{
    /// <summary>Removes the tree's entry.</summary>
    Remove,

    /// <summary>Makes a directory in the tree.</summary>
    Make,

    /// <summary>Puts the mirror's regular file in the tree.</summary>
    Put,

    /// <summary>Makes in the tree the link the mirror holds.</summary>
    Relink,
}

/// <summary>One step of a sync back (<see cref="TreeMirror.SyncBack"/>).</summary>
/// <param name="Act">What it does.</param>
/// <param name="Path">The entry's path from the tree's root, as said (<see cref="HeldName.Said"/>).</param>
/// <param name="Bytes">The same path as the bytes of its names parted by <c>/</c>: what the step is applied by.</param>
/// <param name="Expected">What the tree held there at the baseline; the step is applied only where it still does.</param>
/// <param name="ExpectedIdentity">For a regular file the tree held, what told it from every other.</param>
/// <param name="MirrorIdentity">For what git wrote in the mirror, what tells it from every other.</param>
internal readonly record struct BackStep(BackAct Act, string Path, byte[] Bytes, PathKind Expected, byte[]? ExpectedIdentity, byte[]? MirrorIdentity);
