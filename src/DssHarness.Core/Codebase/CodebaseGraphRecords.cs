using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The base's manifest: what the graph was made from - the tree, its HEAD and whether it was dirty, each implementation's
/// version - and every file it keeps, each with its blob, the implementation that read it, its state and the name of its
/// extract. Kept as a record, <c>graph.json</c>, written whole by a whole sync, and a journal after it,
/// <c>graph.journal.jsonl</c>, a line for each sync by paths and each check that changed a file, naming the entries it put
/// in and the paths it took out (<see cref="CodeGraphManifestChange"/>): a sync of some files writes them alone, never
/// every entry again. Once the journal would hold more than the record - a line and an entry put in or taken out each -
/// the manifest is written whole again and the journal begins anew, so what the journal costs is paid once for each
/// change it holds and the record's whole writing once for as many changes as it holds entries. Written after the
/// extracts it names, a line appended whole or not at all; the record with each whole line of its journal is what a
/// crash leaves.
/// </summary>
/// <param name="Schema">The shape of the graph's records and of the neutral extract; a graph of a schema this build does not read is built again whole, never read.</param>
/// <param name="Tool">The version of the tool that wrote it.</param>
/// <param name="Extractors">Each implementation of the registry, with its version, by name.</param>
/// <param name="Tree">The tree it lists, absolute.</param>
/// <param name="Head">
/// The commit the tree's HEAD named at its last sync - a sync by paths takes every path changed between the one before and
/// it - which a check does not ask; <see langword="null"/> where it named none yet.
/// </param>
/// <param name="Dirty">
/// Whether the tree held anything its HEAD does not: as git listed it at its last whole sync, and set by any later sync by
/// paths that changed a file, committed since or not, or check that did, which cannot tell the two apart - so set, it stays
/// until the next whole sync.
/// </param>
/// <param name="SyncedAt">When it was synced.</param>
/// <param name="Files">Every file it keeps, by its path relative to the tree with forward separators, in ordinal order.</param>
/// <param name="Digest">The SHA-256 of what it says of its implementations and its files (<see cref="DigestOf(IReadOnlyList{CodeGraphExtractorVersion}, IReadOnlyDictionary{string, CodeGraphFileEntry})"/>), which its link result names.</param>
public sealed record CodeGraphManifest(
    int Schema,
    string Tool,
    IReadOnlyList<CodeGraphExtractorVersion> Extractors,
    string Tree,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Head,
    bool Dirty,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset SyncedAt,
    IReadOnlyDictionary<string, CodeGraphFileEntry> Files,
    string Digest) : IJournaledRecord<CodeGraphManifest, CodeGraphManifestChange>
{
    /// <summary>
    /// The schema this build writes, and the one it reads. Schema 6 keeps each extract deflated, under a name that says so
    /// (<see cref="CodeGraphIds.ExtractName"/>), where schema 5 kept it as plain JSON. Schema 5 keeps the manifest as a record and a journal after it
    /// (<see cref="CodeGraphManifestChange"/>), its digest made of each entry's alone and so of no order
    /// (<see cref="DigestOf(IReadOnlyList{CodeGraphExtractorVersion}, IReadOnlyDictionary{string, CodeGraphFileEntry})"/>):
    /// schema 4 wrote the record whole at every sync and digested its entries in order, so a build of schema 4 would read a
    /// record of 5 without the journal after it. Schema 4 writes what an extract says that schema 3 could not: the nodes whose
    /// code binds a value's members as C# does (<see cref="FileExtract.NodesByValue"/>), a delegate's subscriptions and
    /// removals, a params list's items - a build of schema 3 would skip them unread. Schema 3 writes a reference read from a
    /// file's own address as written
    /// (<see cref="CodeImportForms.RelativeAddress"/>) and a Compose service's Dockerfile under its context by the context's
    /// names (<see cref="ExtractImport.Under"/>) - schema 2 wrote the one resolved against the address and the other as one
    /// path; schema 2 also writes each text and each list of texts of an extract's record once, a text or a list met again as
    /// its place (<see cref="StoredTexts"/>); schema 1 wrote every text whole. A build that reads an older schema refuses a
    /// record of a newer one by this before any record of it is opened, and builds the graph again - for a form it does not
    /// know would be refused import by import, and a field it does not know skipped, read as an import beside the file.
    /// </summary>
    public const int CurrentSchema = 6;

    /// <summary>
    /// The name its journal's lines carry (<see cref="CodeGraphManifestChange.Journal"/>), made anew each time the record is
    /// written whole, so a line written after an earlier record - which a whole writing that stopped before it cleared the
    /// journal left - is never read as one of this record's. Written first in the record, so which whole writing left the record on disk is read from its head alone,
    /// whatever its length (<see cref="OrchestrationStore.GraphManifestStands"/>): no two whole writings are ever taken for
    /// each other, as two of one length within one tick of the file system's clock are by their times and lengths.
    /// </summary>
    [JsonPropertyOrder(-1)]
    public string? Journal { get; init; }

    /// <summary>The writing it holds, for the one owner of a record and its journal: its digest.</summary>
    string IJournaledRecord<CodeGraphManifest, CodeGraphManifestChange>.Writing => Digest;

    /// <summary>
    /// The order-free sum of its entries' digests, once made or carried, with the files it is of: one reference, so a read
    /// beside its making sees the one or the other whole; held aside of what the record says, so two manifests that say
    /// the same are equal whether or not either made it yet.
    /// </summary>
    private Aside<HeldSum> _sum;

    /// <summary>
    /// The order-free sum its digest is made of (<see cref="CodeGraphEntrySum"/>): made from every entry once, the first time
    /// it is asked, and carried from then on - a manifest that follows this one takes it from this one's by the entries its
    /// sync changed (<see cref="SumOf"/>, <see cref="Following"/>, <see cref="Over"/>, <see cref="Applied"/>), never from a
    /// caller. Held with the files it is of: one made with other files makes it again.
    /// </summary>
    internal CodeGraphEntrySum Sum
        => OwnSum is { } held ? held.Value : (_sum = new(new HeldSum(Files, CodeGraphEntrySum.Of(Files)))).Held!.Value;

    /// <summary>
    /// The sum held (<see cref="_sum"/>) where it is of these very files - the one rule of when a held sum is this manifest's,
    /// which <see cref="Sum"/> and <see cref="Following"/> read; null otherwise.
    /// </summary>
    private HeldSum? OwnSum => _sum.Held is { } held && ReferenceEquals(held.Files, Files) ? held : null;

    /// <summary>What is wrong with <paramref name="schema"/>, a record's: one this build does not read; <see langword="null"/> where it reads it.</summary>
    /// <param name="schema">The schema the record says it was written under.</param>
    public static string? SchemaProblem(int schema)
        => new SchemaAlone(schema).Problem(ReadSchemas());

    /// <summary>Each schema this build reads: its own alone, a graph of another built again whole.</summary>
    internal static int[] ReadSchemas() => [CurrentSchema];

    /// <summary>
    /// The implementations the workflow's <c>codebaseGraph.languages</c> named when it was synced; <see langword="null"/>
    /// where it named none, and every one was used. A file whose claimant is left out is read by the fallback, so a
    /// change of them reads such files again.
    /// </summary>
    public IReadOnlyList<string>? Languages { get; init; }

    /// <summary>
    /// The naming policies the workflow's <c>codebaseGraph.keyNaming</c> declared when it was synced, which the keys'
    /// join names a bound document's keys' members by; <see langword="null"/> where it declared none, and the default holds. A
    /// change of them links the graph again, whole - the link before joined its keys under the others - and reads no file again.
    /// </summary>
    public IReadOnlyList<string>? KeyNaming { get; init; }

    /// <summary>
    /// The file name endings the workflow's <c>codebaseGraph.claims</c> mapped to implementations when it was synced;
    /// <see langword="null"/> where it mapped none. An ending's claimant reads the file, so a change of them reads such
    /// files again.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? Claims { get; init; }

    /// <summary>
    /// The key of each reading its files of a resolver's languages were read with (<see cref="CodeGraphReadings.Keys"/>), by the
    /// resolver's language; none where no reading governs a file of it, and <see langword="null"/> where the build that wrote
    /// it recorded none. A change of one reads the files it governs again, though none of them changed: what a process that
    /// takes the base on from here judges it by, knowing nothing else of how it was read.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Readings { get; init; }

    /// <summary>
    /// A name made anew (<see cref="JournalLines.MadeName"/>) each time a person has the main checkout's graph made again whole
    /// (<see cref="CodebaseGraphSync.Rebuild"/>), and kept by every sync after: a view whose own (<see cref="CodeGraphView.MadeAgain"/>)
    /// is another holds what was bound before, of which nothing is to be gone by. Null where it never was.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MadeAgain { get; init; }

    /// <summary>
    /// The digest of a manifest of <paramref name="extractors"/> and <paramref name="files"/>: each implementation and every
    /// file's entry but when the file was written (<see cref="CodeGraphEntrySum"/>) - what was found of its content, its size
    /// and its why among it - and nothing else: not when it was synced, not the tool that synced it. A file touched, or edited
    /// and put back, moves nothing of it, so the lookups of the files as they are stand; the time an entry keeps is the
    /// look that spares reading a file again alone (<see cref="CodeGraphFileEntry.StandsAs(long, DateTime?, FileStanding, DateTime?)"/>). The linker that links them is the link
    /// lookups' to name (<see cref="GraphLookupsMade.Linker"/>), so a raised one links the graph again and reads no file
    /// again. Made of each entry's digest alone, summed (<see cref="CodeGraphEntrySum"/>), so of no order, and the same
    /// whether every entry is digested or a sync's changes are taken from the sum it followed (<see cref="SumOf"/>).
    /// </summary>
    /// <param name="extractors">Each implementation and its version.</param>
    /// <param name="files">Every file kept.</param>
    public static string DigestOf(IReadOnlyList<CodeGraphExtractorVersion> extractors, IReadOnlyDictionary<string, CodeGraphFileEntry> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return DigestOf(extractors, CodeGraphEntrySum.Of(files));
    }

    /// <summary>The digest of a manifest of <paramref name="extractors"/> and of the files whose entries sum to <paramref name="sum"/>.</summary>
    /// <param name="extractors">Each implementation and its version.</param>
    /// <param name="sum">The sum of every file's entry's digest.</param>
    internal static string DigestOf(IReadOnlyList<CodeGraphExtractorVersion> extractors, CodeGraphEntrySum sum)
    {
        ArgumentNullException.ThrowIfNull(extractors);
        return FileContentHash.Of(stream => JsonSerializer.Serialize(stream, new { extractors, files = sum.ToString() }, JsonStateFile.LineOptions));
    }

    /// <summary>
    /// The sum of the entries of <paramref name="files"/> (<see cref="CodeGraphEntrySum"/>), where they are
    /// <paramref name="previous"/>'s with each path of <paramref name="changed"/> put in, taken out or replaced: taken from
    /// the sum that manifest holds, each changed path's entry there taken out of it and its entry here put in - a step for
    /// each - and never every entry digested again. Where no manifest is followed, or what changed is not known, every
    /// entry is digested.
    /// </summary>
    /// <param name="files">Every file kept now.</param>
    /// <param name="previous">The manifest the files follow, where one does.</param>
    /// <param name="changed">Each path whose entry is not <paramref name="previous"/>'s; null where that is not known.</param>
    internal static CodeGraphEntrySum SumOf(IReadOnlyDictionary<string, CodeGraphFileEntry> files, CodeGraphManifest? previous, IReadOnlyCollection<string>? changed)
    {
        ArgumentNullException.ThrowIfNull(files);

        if (previous is null || changed is null)
        {
            return CodeGraphEntrySum.Of(files);
        }

        var sum = previous.Sum;

        foreach (var path in Work.Each(changed))
        {
            sum = previous.Files.TryGetValue(path, out var was) ? sum.Minus(path, was) : sum;
            sum = files.TryGetValue(path, out var now) ? sum.Plus(path, now) : sum;
        }

        return sum;
    }

    /// <summary>
    /// The line of <paramref name="previous"/>'s journal this manifest is, after that one - the run's own as it stands on
    /// disk -, with this manifest as it stands after the line: the entries of <paramref name="changed"/> it holds put in and
    /// the rest taken out, the previous's journal named and its sum taken from the previous's by those paths
    /// (<see cref="SumOf"/>). One follows where the previous is of this schema and named, and the two are of the same
    /// implementations, tree, languages, claims and naming policies (<see cref="ReadsAlike"/>) and record the very same
    /// readings (<see cref="Readings"/>), which no line names; none does otherwise. Whether
    /// the journal takes it or the manifest is written whole, and what the journal holds, are the one owner of a record and
    /// its journal's (<see cref="OrchestrationStore"/>, <see cref="JournalLines.Takes"/>).
    /// </summary>
    /// <param name="previous">The run's own manifest it follows, as on disk.</param>
    /// <param name="changed">Each path whose entry is not <paramref name="previous"/>'s.</param>
    public (CodeGraphManifest Manifest, CodeGraphManifestChange Line)? Following(CodeGraphManifest previous, IReadOnlyCollection<string> changed)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(changed);

        if (previous.Journal is not { } journal || !ReadsAlike(previous) || !SameReadings(previous))
        {
            return null;
        }

        var put = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal);
        var removed = new List<string>();

        foreach (var path in Work.Each(changed.Order(StringComparer.Ordinal)))
        {
            if (Files.TryGetValue(path, out var entry))
            {
                put[path] = entry;
            }
            else
            {
                removed.Add(path);
            }
        }

        var summed = OwnSum is not null ? this : Summed(SumOf(Files, previous, changed));
        return (summed with { Journal = journal }, new CodeGraphManifestChange(journal, Tool, Head, Dirty, SyncedAt, put, removed, Digest, JournalLines.MadeName()));
    }

    /// <summary>
    /// Whether this manifest reads its files as <paramref name="other"/> does: both of this build's schema, its files read as
    /// the other's are (<see cref="ReadsFilesAs"/>), by readings that do not contradict each other (<see cref="Readings"/>) -
    /// no language both name has another key; one a manifest alone names is of files the other holds none of, and where a
    /// manifest records none, how its files were read is not known, so it is alike only to another of which that is so - and
    /// linked as the other's are, of one tree under one naming (<see cref="LinksAs"/>): so an entry either holds is one the
    /// other's reading makes, and the one's changes may be made over the other (<see cref="Over"/>).
    /// </summary>
    /// <param name="other">The other manifest.</param>
    internal bool ReadsAlike(CodeGraphManifest other)
        => Schema == CurrentSchema && other.Schema == CurrentSchema
            && LinksAs(other.Tree, other.KeyNaming)
            && ReadsFilesAs(other.Extractors, other.Languages, other.Claims)
            && (Readings is null ? other.Readings is null : other.Readings is { } readings && Readings.All(reading => !readings.TryGetValue(reading.Key, out var key) || key == reading.Value));

    /// <summary>Whether this manifest records the very readings <paramref name="other"/> does, read alike (<see cref="ReadsAlike"/>): each names every language the other does.</summary>
    private bool SameReadings(CodeGraphManifest other)
        => Readings is null || other.Readings is not { } readings || (Readings.Count == readings.Count && Readings.Keys.All(readings.ContainsKey));

    /// <summary>The readings of this manifest and of <paramref name="other"/>, which reads alike (<see cref="ReadsAlike"/>): each language either names, under its one key; null where neither records any.</summary>
    private IReadOnlyDictionary<string, string>? ReadingsWith(CodeGraphManifest other)
        => Readings is not { } mine || other.Readings is not { } theirs ? Readings
            : theirs.Concat(mine.Where(reading => !theirs.ContainsKey(reading.Key))).ToDictionary(reading => reading.Key, reading => reading.Value, StringComparer.Ordinal);

    /// <summary>
    /// Whether its files were read as <paramref name="extractors"/>, <paramref name="languages"/> and
    /// <paramref name="claims"/> read a tree: by the same implementations at the same versions, under the same languages
    /// and the same mapped claims (<see cref="CodebaseGraphShape.SameClaims"/>). The one rule of whether two readings are
    /// one, which a sync asks of the manifest it starts from and two manifests ask of each other.
    /// </summary>
    /// <param name="extractors">Each implementation and its version.</param>
    /// <param name="languages">The implementations <c>languages</c> names; null where it names none.</param>
    /// <param name="claims">The endings <c>claims</c> maps; null where it maps none.</param>
    internal bool ReadsFilesAs(IReadOnlyList<CodeGraphExtractorVersion> extractors, IReadOnlyList<string>? languages, IReadOnlyDictionary<string, IReadOnlyList<string>>? claims)
        => Extractors.SequenceEqual(extractors)
            && (Languages is null) == (languages is null) && (Languages ?? []).SequenceEqual(languages ?? [], StringComparer.Ordinal)
            && CodebaseGraphShape.SameClaims(Claims, claims);

    /// <summary>
    /// Whether its files are linked as a tree standing at <paramref name="tree"/> is under <paramref name="keyNaming"/>
    /// (<see cref="CodebaseGraphShape.LinkedAlike"/>): what a sync asks of the manifest it starts from and two manifests ask of
    /// each other.
    /// </summary>
    /// <param name="tree">Where the tree stands.</param>
    /// <param name="keyNaming">The policies, or null for the default.</param>
    internal bool LinksAs(string tree, IReadOnlyList<string>? keyNaming) => CodebaseGraphShape.LinkedAlike(Tree, KeyNaming, tree, keyNaming);

    /// <summary>
    /// This manifest - a sync's, made from the run's manifest it followed (<paramref name="followed"/>) by the paths it
    /// changed (<paramref name="changed"/>) - made again over <paramref name="onDisk"/>, the manifest another process's sync
    /// wrote since, which reads alike (<see cref="ReadsAlike"/>), with each path whose entry it holds otherwise than
    /// <paramref name="onDisk"/> does: every path as <paramref name="onDisk"/> holds it but each of those paths that this
    /// sync's entry differs at, which it holds as this one does - present or taken out - a step for each of those paths,
    /// never one for the rest; its digest taken from that one's sum and their entries (<see cref="SumOf"/>), its readings
    /// those of both, for it holds files each read (<see cref="Readings"/>), and the tree dirty where either says so. A path the other process's sync changed too, otherwise, is this sync's only where the
    /// file stands now as this sync's entry says, by the one rule a check holds a file to
    /// (<see cref="CodeGraphFileEntry.StandsAs(CodeGraphFileEntry?, FileStanding?, DateTime?)"/>, a look at the file for each
    /// such path alone, its time older than <paramref name="since"/>) - then what this sync found is the file - and the
    /// other's otherwise, the path left for the next sync or check of it to take, which finds the file not standing as that
    /// entry says, or hashes it. The other's entry is never held so: when its look was is not known here. What both syncs
    /// changed is then the manifest's, one after the other, as two syncs of one process leave it: a line of this one's
    /// journal follows the manifest on disk where that one records every reading of both - else it is written whole
    /// (<see cref="Following"/>) -, never the one this sync began from, and names no path it holds as that one does.
    /// </summary>
    /// <param name="onDisk">The manifest on disk, which another process's sync wrote.</param>
    /// <param name="followed">The manifest this sync followed.</param>
    /// <param name="changed">Each path whose entry this sync changed of <paramref name="followed"/>.</param>
    /// <param name="standingOf">How the file at a path relative to the tree stands now; null where no file is there. One it fails for is taken to stand otherwise than this sync says.</param>
    /// <param name="since">
    /// When this process's last whole sync of the tree wrote its record, as the file system stamped it - written before this
    /// sync looked at any file; null where none did.
    /// </param>
    internal (CodeGraphManifest Manifest, IReadOnlyCollection<string> Changed) Over(CodeGraphManifest onDisk, CodeGraphManifest followed, IReadOnlyCollection<string> changed, Func<string, FileStanding?> standingOf, DateTime? since)
    {
        ArgumentNullException.ThrowIfNull(onDisk);
        ArgumentNullException.ThrowIfNull(followed);
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(standingOf);

        var files = Sorted(onDisk.Files);
        var differ = new List<string>();

        foreach (var path in Work.Each(changed))
        {
            var mine = Files.GetValueOrDefault(path);
            var theirs = onDisk.Files.GetValueOrDefault(path);

            if (mine == theirs)
            {
                continue;
            }

            if (theirs != followed.Files.GetValueOrDefault(path) && !Stands(path, mine))
            {
                continue;
            }

            files = mine is null ? files.Remove(path) : files.SetItem(path, mine);
            differ.Add(path);
        }

        var sum = SumOf(files, onDisk, differ);
        return ((this with { Files = files, Digest = DigestOf(Extractors, sum), Dirty = Dirty || onDisk.Dirty, Readings = ReadingsWith(onDisk) }).Summed(sum), differ);

        // One that cannot be looked at is not known to stand as this sync says, nor to be gone: the other's is kept, for the next look
        // to take.
        bool Stands(string path, CodeGraphFileEntry? mine)
        {
            try
            {
                return CodeGraphFileEntry.StandsAs(mine, standingOf(path), since);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return false;
            }
        }
    }

    /// <summary>
    /// This record as the lines of its own journal are taken on after it (<see cref="JournalLines.Replayed"/>): its files held
    /// in order and summed once, then each line taken in turn (<see cref="Applied"/>) - a step for each entry it puts in and
    /// each path it takes out.
    /// </summary>
    IJournalReplay<CodeGraphManifest, CodeGraphManifestChange> IJournaledRecord<CodeGraphManifest, CodeGraphManifestChange>.Replaying()
        => new Replay((this with { Files = Sorted(Files) }).Summed(Sum));

    /// <summary>A manifest as the lines of its journal are taken on after it, each by the one rule a line is held to (<see cref="Applied"/>).</summary>
    /// <param name="manifest">The manifest the lines taken so far leave.</param>
    private sealed class Replay(CodeGraphManifest manifest) : IJournalReplay<CodeGraphManifest, CodeGraphManifestChange>
    {
        /// <inheritdoc/>
        public string? Take(CodeGraphManifestChange line)
        {
            manifest = manifest.Applied(line, out var problem);
            return problem;
        }

        /// <inheritdoc/>
        public CodeGraphManifest Left(out string? problem)
        {
            problem = null;
            return manifest;
        }
    }

    /// <summary>
    /// This manifest after <paramref name="line"/>, a line of its journal that follows it: its entries put in and its paths
    /// taken out - a step for each, never one for the rest of the files - its time, head and tool taken, and its digest held
    /// to the one this manifest's sum and its changes make. The one rule a line is held to, as it is appended after the
    /// manifest on disk and as it is read after its record; this manifest itself, with why
    /// (<paramref name="problem"/>), where the line does not follow it (<see cref="CodeGraphManifestChange.Problem(CodeGraphManifest)"/>) or
    /// its digest is not the one it makes.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="problem">What is wrong with the line as one that follows this manifest; null where nothing is.</param>
    internal CodeGraphManifest Applied(CodeGraphManifestChange line, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(line);

        if (line.Problem(this) is { } wrong)
        {
            problem = wrong;
            return this;
        }

        var files = Sorted(Files).SetItems(Work.Each(line.Put)).RemoveRange(Work.Each(line.Removed));
        var sum = SumOf(files, this, [.. line.Put.Keys, .. line.Removed]);
        var digest = DigestOf(Extractors, sum);

        if (digest != line.Digest)
        {
            problem = "its digest is not the digest of what the manifest says after it";
            return this;
        }

        problem = null;
        return (this with { Tool = line.Tool, Head = line.Head, Dirty = line.Dirty, SyncedAt = line.SyncedAt, Files = files, Digest = digest }).Summed(sum);
    }

    /// <summary>This manifest holding <paramref name="sum"/> as the sum of its own files (<see cref="Sum"/>), which its making took from the manifest it follows.</summary>
    private CodeGraphManifest Summed(CodeGraphEntrySum sum) => this with { _sum = new(new HeldSum(Files, sum)) };

    /// <summary>
    /// <paramref name="files"/> as one map of the paths in ordinal order, where a sync puts an entry in or takes one out in
    /// steps of the depth of the map and never copies the rest: the very map where it is one, made once otherwise.
    /// </summary>
    /// <param name="files">A manifest's files.</param>
    internal static ImmutableSortedDictionary<string, CodeGraphFileEntry> Sorted(IReadOnlyDictionary<string, CodeGraphFileEntry> files)
        => files is ImmutableSortedDictionary<string, CodeGraphFileEntry> sorted && ReferenceEquals(sorted.KeyComparer, StringComparer.Ordinal)
            ? sorted
            : ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, Work.Each(files));

    /// <summary>What is wrong with this manifest; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => SchemaProblem(Schema) is { } schema ? schema
            : ShapeProblem() is { } shape ? shape
            : JournalProblem() is { } journal ? journal
            : Work.Each(Files).Select(file => EntryProblem(file.Key, file.Value)).FirstOrDefault(found => found is not null) is { } bad ? bad
            : Files.Select(file => ReadBy(file.Key, file.Value)).FirstOrDefault(found => found is not null) is { } unread ? unread
            : Digest != DigestOf(Extractors, Sum) ? "its digest is not the digest of what it says"
            : null;

    /// <summary>
    /// What is wrong with <paramref name="entry"/> as the entry of the file at <paramref name="path"/>: its path, as a path
    /// relative to the tree, then the entry itself (<see cref="CodeGraphFileEntry.Problem"/>), said of its file;
    /// <see langword="null"/> where nothing is. The one check of a file's entry, which a manifest, a line of its journal and
    /// a view each hold theirs to.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <param name="entry">Its entry, which a record read may hold null.</param>
    internal static string? EntryProblem(string path, CodeGraphFileEntry? entry)
        => OrchestrationRules.RelativePathProblem(path, "a file's path")
            ?? (entry is null ? $"its file '{path}': it is null"
                : entry.Problem() is { } wrong ? $"its file '{path}': {wrong}"
                : null);

    /// <summary>What is wrong with the journal it names, the one its lines carry; <see langword="null"/> where nothing is.</summary>
    private string? JournalProblem()
        => Journal is null ? "it names no journal, which every manifest of its schema does"
            : string.IsNullOrWhiteSpace(Journal) ? "it names its journal by nothing"
            : null;

    /// <summary>What is wrong with what it says of the tool, the tree, its implementations, its readings and its naming policies.</summary>
    private string? ShapeProblem()
        => string.IsNullOrWhiteSpace(Tool) ? "it names no tool"
            : string.IsNullOrWhiteSpace(Tree) ? "it names no tree"
            : Extractors.FirstOrDefault(extractor => extractor is null || string.IsNullOrWhiteSpace(extractor.Language) || extractor.Version < 1) is { } wrong ? $"it names an implementation as '{wrong?.Language}' at version {wrong?.Version.ToString(CultureInfo.InvariantCulture)}"
            : Extractors.GroupBy(extractor => extractor.Language, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice ? $"it names the implementation '{twice.Key}' twice"
            : Readings is { } readings && readings.Any(reading => string.IsNullOrWhiteSpace(reading.Key) || string.IsNullOrWhiteSpace(reading.Value)) ? "it names a reading of no language or of no key"
            : KeyNaming is { } naming && CodebaseGraphShape.NamingProblem(naming) is { } policies ? $"its keyNaming {policies}"
            : null;

    /// <summary>
    /// What is wrong with what <paramref name="entry"/> says read the file at <paramref name="path"/>: an implementation this
    /// manifest names no version of, or an extract other than the one that implementation's version makes of its blob.
    /// </summary>
    internal string? ReadBy(string path, CodeGraphFileEntry entry)
    {
        if (entry.Language is not { } language)
        {
            return null;
        }

        if (Extractors.FirstOrDefault(extractor => extractor.Language == language) is not { } version)
        {
            return $"its file '{path}' was read by '{language}', which it names no version of";
        }

        return entry.Extract is { } name
            && name != CodeGraphIds.ExtractName(entry.Blob!, path, language, version.Version, entry.Settings)
            ? $"its file '{path}' names the extract '{name}', which is not the one '{language}' at version {version.Version.ToString(CultureInfo.InvariantCulture)} makes of its blob"
            : null;
    }
}

/// <summary>A manifest's sum (<see cref="CodeGraphManifest.Sum"/>) with the files it is of.</summary>
/// <param name="Files">The files it is of.</param>
/// <param name="Value">The sum.</param>
internal sealed record HeldSum(IReadOnlyDictionary<string, CodeGraphFileEntry> Files, CodeGraphEntrySum Value);

/// <summary>
/// A value a record holds aside of what it says (<see cref="Held"/>): any two are equal, so it takes no part in the
/// record's equality or its hash - a value made lazily, or carried, of what the record says, which two records that say
/// the same are equal whether or not either made.
/// </summary>
/// <typeparam name="T">What is held.</typeparam>
/// <param name="held">What is held; null where nothing is yet.</param>
internal readonly struct Aside<T>(T? held) : IEquatable<Aside<T>>
    where T : class
{
    /// <summary>What is held; null where nothing is yet.</summary>
    public T? Held { get; } = held;

    /// <inheritdoc/>
    public bool Equals(Aside<T> other) => true;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Aside<T>;

    /// <inheritdoc/>
    public override int GetHashCode() => 0;

    /// <summary>Any two are equal.</summary>
    public static bool operator ==(Aside<T> left, Aside<T> right) => left.Equals(right);

    /// <summary>Any two are equal.</summary>
    public static bool operator !=(Aside<T> left, Aside<T> right) => !left.Equals(right);
}

/// <summary>
/// The sum, modulo 2^256, of the SHA-256 of each entry of a manifest with its path (<see cref="OrderFreeSum"/>): what its digest is made of
/// (<see cref="CodeGraphManifest.DigestOf(IReadOnlyList{CodeGraphExtractorVersion}, IReadOnlyDictionary{string, CodeGraphFileEntry})"/>),
/// the same in whatever order the entries are added, and moved by an entry put in or taken out alone - so a sync that
/// changed some files digests them alone, never every entry again. A path is in a manifest once, so its entries are a set
/// and the sum is of each once.
/// </summary>
/// <param name="Low">Its low 128 bits.</param>
/// <param name="High">Its high 128 bits.</param>
internal readonly record struct CodeGraphEntrySum(UInt128 Low, UInt128 High)
{
    /// <summary>The sum of every entry of <paramref name="files"/>, a step for each.</summary>
    /// <param name="files">The entries, by path.</param>
    public static CodeGraphEntrySum Of(IEnumerable<KeyValuePair<string, CodeGraphFileEntry>> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var sum = default(CodeGraphEntrySum);

        foreach (var (path, entry) in Work.Each(files))
        {
            sum = sum.Plus(path, entry);
        }

        return sum;
    }

    /// <summary>This sum with the entry <paramref name="entry"/> of <paramref name="path"/> put in.</summary>
    public CodeGraphEntrySum Plus(string path, CodeGraphFileEntry entry) => Of(Sum.Plus(DigestOf(path, entry)));

    /// <summary>This sum with the entry <paramref name="entry"/> of <paramref name="path"/> taken out: one it holds.</summary>
    public CodeGraphEntrySum Minus(string path, CodeGraphFileEntry entry) => Of(Sum.Minus(DigestOf(path, entry)));

    /// <summary>The sum as 64 lower-case hexadecimal digits, its highest first.</summary>
    public override string ToString() => Sum.ToString();

    /// <summary>This sum as the one owner of an order-free sum holds it (<see cref="OrderFreeSum"/>).</summary>
    private OrderFreeSum Sum => new(Low, High);

    /// <summary>The entries' sum <paramref name="sum"/> is.</summary>
    private static CodeGraphEntrySum Of(OrderFreeSum sum) => new(sum.Low, sum.High);

    /// <summary>
    /// The SHA-256 of the entry with its path, but when its file was written (<see cref="CodeGraphFileEntry.Mtime"/>): of what
    /// was found of the file's content alone, so a file touched, or edited and put back, digests as it did.
    /// </summary>
    private static byte[] DigestOf(string path, CodeGraphFileEntry entry)
        => FileContentHash.BytesOf(JsonSerializer.SerializeToUtf8Bytes(new { path, entry = entry with { Mtime = null } }, JsonStateFile.LineOptions));
}

/// <summary>
/// One line of the base's manifest's journal, <c>graph.journal.jsonl</c>: what one sync by paths, or one check, that wrote
/// the manifest changed of it - each entry it put in or replaced and each path it took out, its time, head and tool and
/// whether the tree was dirty - with the digest of the manifest after it, and the name of the record whose journal it is
/// (<see cref="CodeGraphManifest.Journal"/>). Appended whole and on the disk before the sync goes on, a line at a time:
/// the record with each whole line of its journal taken on after it is the manifest (<see cref="JournalLines.Replayed"/>).
/// </summary>
/// <param name="Journal">The name of the record whose journal it is.</param>
/// <param name="Tool">The version of the tool that wrote it.</param>
/// <param name="Head">The commit the tree's HEAD named, as the manifest says after it.</param>
/// <param name="Dirty">Whether the tree held anything its HEAD does not, as the manifest says after it.</param>
/// <param name="SyncedAt">When it was synced.</param>
/// <param name="Put">Each entry put in or replaced, by its path, in ordinal order.</param>
/// <param name="Removed">Each path taken out, in ordinal order.</param>
/// <param name="Digest">The digest of the manifest after it.</param>
/// <param name="Mark">
/// A name made anew for this line (<see cref="JournalLines.MadeName"/>), written last on it: while it is the last line of its
/// journal the journal ends with it (<see cref="JournalLines.EndOf"/>), so whether a line followed it since is read from the
/// journal's end alone, whatever its length - never told by when or how long the journal was written, which a line written again in its
/// place within one tick of the file system's clock, a torn one taken back first, leaves as they were.
/// </param>
public sealed record CodeGraphManifestChange(
    string Journal,
    string Tool,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Head,
    bool Dirty,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset SyncedAt,
    IReadOnlyDictionary<string, CodeGraphFileEntry> Put,
    IReadOnlyList<string> Removed,
    string Digest,
    [property: JsonPropertyOrder(1)] string Mark) : IJournalLine
{
    /// <summary>What it adds to its journal (<see cref="JournalLines.Takes"/>): itself and each entry it puts in or takes out.</summary>
    [JsonIgnore]
    public int Units => 1 + (Put?.Count ?? 0) + (Removed?.Count ?? 0);

    /// <summary>What names the writing of the manifest after it: its digest.</summary>
    string IJournalLine.Writing => Digest;

    /// <summary>
    /// What is wrong with this line of itself, whatever manifest it follows - naming no tool or digest, a mark no line is made
    /// with, an entry put in that is no entry, a path taken out that is no path, or that the line puts in too or takes out
    /// twice - a step for each entry and each path; <see langword="null"/> where nothing is. What it is held to as one that
    /// follows a manifest is <see cref="Problem(CodeGraphManifest)"/>.
    /// </summary>
    public string? Problem() => ProblemOf(null);

    /// <summary>
    /// What is wrong with this line as one that follows <paramref name="before"/>: of another journal, naming no tool or
    /// digest, a mark no line is made with (<see cref="JournalLines.MadeName"/>), an entry put in that is no entry or names an extract the manifest's implementation does not make, a path
    /// taken out that the manifest does not hold, or that the line puts in too or takes out twice - a step for each entry
    /// and each path, never one for the rest of the manifest. <see langword="null"/> where nothing is. Its digest is held
    /// to the manifest after it by <see cref="CodeGraphManifest.Applied"/>, the one rule a line is held to as it is appended
    /// and as it is read.
    /// </summary>
    /// <param name="before">The manifest it follows.</param>
    public string? Problem(CodeGraphManifest before)
    {
        ArgumentNullException.ThrowIfNull(before);
        return ProblemOf(before);
    }

    /// <summary>What is wrong with this line, as one that follows <paramref name="before"/> where it is given, else of itself.</summary>
    /// <param name="before">The manifest it follows; null where it is held to no manifest.</param>
    private string? ProblemOf(CodeGraphManifest? before)
    {
        if (before is not null && Journal != before.Journal)
        {
            return $"it is of the journal '{Journal}', and the manifest's is {(before.Journal is { } journal ? $"'{journal}'" : "none")}";
        }

        if (string.IsNullOrWhiteSpace(Tool))
        {
            return "it names no tool";
        }

        if (string.IsNullOrWhiteSpace(Digest))
        {
            return "it names no digest";
        }

        if (JournalLines.MarkProblem(Mark) is { } mark)
        {
            return mark;
        }

        if (Put is null || Removed is null)
        {
            return Put is null ? "it names no entries put in" : "it names no paths taken out";
        }

        foreach (var (path, entry) in Work.Each(Put))
        {
            if (CodeGraphManifest.EntryProblem(path, entry) is { } wrong)
            {
                return wrong;
            }

            if (before?.ReadBy(path, entry) is { } unread)
            {
                return unread;
            }
        }

        var taken = new HashSet<string>(StringComparer.Ordinal);

        foreach (var path in Work.Each(Removed))
        {
            if (OrchestrationRules.RelativePathProblem(path, "a path taken out") is { } wrong)
            {
                return wrong;
            }

            if (Put.ContainsKey(path) || !taken.Add(path))
            {
                return $"it takes out '{path}' {(Put.ContainsKey(path) ? "and puts it in" : "twice")}";
            }

            if (before is not null && !before.Files.ContainsKey(path))
            {
                return $"it takes out '{path}', which the manifest does not hold";
            }
        }

        return null;
    }
}

/// <summary>One implementation and the version of it a manifest's extracts were made by.</summary>
/// <param name="Language">Its name.</param>
/// <param name="Version">Its version.</param>
public sealed record CodeGraphExtractorVersion(string Language, int Version);

/// <summary>One file a manifest keeps.</summary>
/// <param name="Blob">The id git gives its content, as it would store it; <see langword="null"/> for a link it does not hold.</param>
/// <param name="State">What became of it: one of <see cref="CodeFileStates.All"/>.</param>
/// <param name="Bytes">Its size.</param>
public sealed record CodeGraphFileEntry([property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Blob, string State, long Bytes)
{
    /// <summary>The implementation that read it; <see langword="null"/> where none did.</summary>
    public string? Language { get; init; }

    /// <summary>
    /// Why it is in its state, where it was not read: the content tests that disagreed, the encoding that was not read. For a
    /// file read, why it is generated code, where its implementation said so - the mark a later sync keeps it generated by,
    /// unread; <see langword="null"/> for a file read that is not.
    /// </summary>
    public string? Why { get; init; }

    /// <summary>How many lines it has, where it was read.</summary>
    public int? Lines { get; init; }

    /// <summary>
    /// When it was last written, as the sync saw it, where it was looked at: the look that spares reading the file again
    /// (<see cref="StandsAs(long, DateTime?, FileStanding, DateTime?)"/>) alone, never digested (<see cref="CodeGraphEntrySum"/>).
    /// </summary>
    public DateTime? Mtime { get; init; }

    /// <summary>Its extract's name under the graph's <c>extracts</c> directory (<see cref="CodeGraphIds.ExtractName"/>), where it was read.</summary>
    public string? Extract { get; init; }

    /// <summary>
    /// What its extract was made with, which its extract's name holds: the digest of the settings it was read with
    /// (<see cref="GivenSettings.Digest"/>), or, of a file its language's resolver binds, the resolver's tag; and of a
    /// project's file, beside the first, the resolver's tag of what its own code reaches, told apart by its one owner
    /// (<see cref="CodeGraphReadings"/>). Null where it was made with none of these.
    /// </summary>
    public string? Settings { get; init; }

    /// <summary>The character set it was read in, by its name, which its tree's builds name (<see cref="CharacterSet"/>); null of one that is UTF-8 or UTF-16, or was not read.</summary>
    public string? Charset { get; init; }

    /// <summary>The digest of what of the file says how it is built, where it is a project of its own though it is code (<see cref="ICodeGraphExtractor.AppOf"/>); <see langword="null"/> of every other.</summary>
    public string? App { get; init; }

    /// <summary>
    /// Whether <paramref name="other"/> says what this entry says of a file - its blob and all that was found of it - when
    /// either was looked at aside.
    /// </summary>
    /// <param name="other">The other entry.</param>
    internal bool Alike(CodeGraphFileEntry other) => this == other with { Mtime = Mtime };

    /// <summary>
    /// Whether the file stands now (<paramref name="now"/>) as a look recorded it - <paramref name="bytes"/> and
    /// <paramref name="written"/> - so that look vouches for what it found: the one rule of it. Its size and its time as
    /// recorded, and that time older than <paramref name="since"/>, a record's time written after the look, as git trusts
    /// an entry older than its index: a file written in the tick it was looked at, or after, may have been written again
    /// since with neither its size nor its time moving. A time not known - recorded or now - or no such record vouches for
    /// nothing.
    /// </summary>
    /// <param name="bytes">The size recorded.</param>
    /// <param name="written">The time recorded; null where none was.</param>
    /// <param name="now">How the file stands now.</param>
    /// <param name="since">The time of a record written after the look, as the file system stamped it; null where none is known.</param>
    internal static bool StandsAs(long bytes, DateTime? written, FileStanding now, DateTime? since)
        => written is { } at && since is { } stamped && at < stamped && bytes == now.Length && at == now.Written;

    /// <summary>
    /// Whether the file stands now (<paramref name="now"/>) as <paramref name="entry"/> says it stood when it was looked at,
    /// as the one rule holds a look to (<see cref="StandsAs(long, DateTime?, FileStanding, DateTime?)"/>) - and no file there
    /// where there is no entry. What decides, where two syncs changed one path otherwise, whether the file is this one's.
    /// </summary>
    /// <param name="entry">The entry; null where none is kept.</param>
    /// <param name="now">How the file stands now; null where no file is there.</param>
    /// <param name="since">The time of a record written after the entry's look, as the file system stamped it; null where none is known.</param>
    internal static bool StandsAs(CodeGraphFileEntry? entry, FileStanding? now, DateTime? since)
        => entry is null ? now is null : now is not null && StandsAs(entry.Bytes, entry.Mtime, now, since);

    /// <summary>What is wrong with this entry; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => !CodeFileStates.All.Contains(State, StringComparer.Ordinal) ? $"its state is '{State}', which is none of {string.Join(", ", CodeFileStates.All)}"
            : Blob is null && State != CodeFileStates.Link ? "it names no blob"
            : Blob is { } blob && !OrchestrationRules.IsObjectId(blob) ? $"its blob '{blob}' is no object id"
            : Bytes < 0 ? "its size is below zero"
            : CodeFileStates.Extracted.Contains(State, StringComparer.Ordinal) != (Extract is not null) ? $"it is {State} and {(Extract is null ? "names no extract" : "names an extract")}"
            : CodeFileStates.Extracted.Contains(State, StringComparer.Ordinal) && Language is null ? $"it is {State} and names no implementation"
            : Extract is { } name && OrchestrationRules.RelativePathProblem(name, "its extract's name") is { } path ? path
            : Settings is not null && Extract is null ? "it names the settings it was read with and no extract"
            : null;
}

/// <summary>
/// One file's extract as it is kept, once, under <c>extracts/</c>: the implementation and version that made it, and the
/// blob and the path it was made for, and the settings it was read with, which are its name.
/// </summary>
/// <param name="Schema">The graph's schema it was written under.</param>
/// <param name="Language">The implementation that made it.</param>
/// <param name="Version">Its version.</param>
/// <param name="Blob">The blob of the file it was made from.</param>
/// <param name="Path">The path it was made for: an implementation's answer may read it.</param>
/// <param name="Lines">How many lines the file has.</param>
/// <param name="Extract">The extract, every node's digest set.</param>
public sealed record CodeGraphStoredExtract(int Schema, string Language, int Version, string Blob, string Path, int Lines, FileExtract Extract)
{
    /// <summary>What it was made with, as its file's entry says it (<see cref="CodeGraphFileEntry.Settings"/>); null where it was made with none.</summary>
    public string? Settings { get; init; }

    /// <summary>What is wrong with this extract; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => CodeGraphManifest.SchemaProblem(Schema) is { } schema ? schema
            : string.IsNullOrWhiteSpace(Language) || Version < 1 ? "it names no implementation"
            : !OrchestrationRules.IsObjectId(Blob) ? "it names no blob"
            : OrchestrationRules.RelativePathProblem(Path, "its path") is { } path ? path
            : Lines < 1 ? "its file has no line"
            : Extract is null ? "it holds no extract"

            // A node whose lines are not the file's is given no digest: what is wrong with it is said before what follows from it.
            : Extract.Problem(Language, Lines) is { } wrong ? wrong
            : Extract.Nodes.FirstOrDefault(node => node?.Digest is null) is { } undigested ? $"its node '{undigested?.Id}' has no digest"
            : null;
}

/// <summary>
/// The base's link result: every node with its handle and the files that declare it, every edge, what each node's
/// references named that the graph does not hold and the signs they gave of what it does not see - with what it was made
/// from: the digest of the manifest and the revision of the linker that made it. Each held in one order, its keys': the nodes by their ids, the edges in the one order of edges
/// (<see cref="KeptOutput.EdgeOrder"/>), the counts and the signs by their nodes' ids - so one made of a whole link and one of a link made again
/// hold them alike, whatever came before. A node's handle is made of the ids of every
/// node it holds (<see cref="CodeGraphIds.Handles"/>). Held in memory alone: what a graph keeps of its link on disk is its
/// lookups (<see cref="GraphLookupsRecord"/>).
/// </summary>
/// <param name="Schema">The graph's schema.</param>
/// <param name="Graph">The digest of the manifest it was linked from.</param>
/// <param name="Linker">The revision of the linker that made it (<see cref="CodeGraphLinker.Revision"/>).</param>
/// <param name="Nodes">Every node, in ordinal order of their ids.</param>
/// <param name="Edges">Every edge, in the one order of edges.</param>
/// <param name="External">For each node, in ordinal order of their ids, how many of its references named nothing the repository declares.</param>
public sealed record CodeGraphSymbolsFile(
    int Schema,
    string Graph,
    int Linker,
    IReadOnlyList<CodeGraphSymbolEntry> Nodes,
    IReadOnlyList<CodeEdge> Edges,
    IReadOnlyDictionary<string, int> External)
{
    /// <summary>
    /// For each node, in ordinal order of their ids, the signs its references - a file's node's, its imports - gave of what the
    /// graph does not see (<see cref="CodeGraphLinked.Signs"/>); a node that gave none is not here.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Signs { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>
    /// The link result of what is given, each in any order, held in its one order - the nodes, the counts and the signs by
    /// their nodes' ids, the edges in the one order of edges, what is held in that order already kept as it is - each node
    /// with its handle made of every node's id (<see cref="CodeGraphIds.Handles"/>): the one maker of a link result, so what it holds never says in what
    /// order it came.
    /// </summary>
    /// <param name="schema">The graph's schema.</param>
    /// <param name="graph">The digest of the manifest it was linked from.</param>
    /// <param name="linker">The revision of the linker that made it.</param>
    /// <param name="nodes">Every node.</param>
    /// <param name="edges">Every edge.</param>
    /// <param name="external">Each node's count of what its references named outside the repository.</param>
    /// <param name="signs">Each node's signs of what the graph does not see.</param>
    public static CodeGraphSymbolsFile Of(int schema, string graph, int linker, IEnumerable<CodeGraphSymbol> nodes, IReadOnlyList<CodeEdge> edges, IReadOnlyDictionary<string, int> external, IReadOnlyDictionary<string, IReadOnlyList<string>> signs)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentNullException.ThrowIfNull(external);
        ArgumentNullException.ThrowIfNull(signs);

        List<CodeGraphSymbol> ordered = [.. Work.Each(nodes).OrderBy(node => node.Id, StringComparer.Ordinal)];
        var handles = CodeGraphIds.Handles(ordered.Select(node => node.Id));

        return new CodeGraphSymbolsFile(
            schema,
            graph,
            linker,
            [.. ordered.Select(node => new CodeGraphSymbolEntry(node.Id, handles[node.Id], node.Kind, node.Paths) { Names = node.Names, Set = node.Set })],
            KeptOutput.Ordered(edges),
            ById(external))
        {
            Signs = ById(signs),
        };

        // Each node's value by its id in ordinal order: a map held so already kept as it is.
        static IReadOnlyDictionary<string, T> ById<T>(IReadOnlyDictionary<string, T> values)
            => values is ImmutableSortedDictionary<string, T> sorted && sorted.KeyComparer == StringComparer.Ordinal ? sorted : Work.Each(values).ToImmutableSortedDictionary(StringComparer.Ordinal);
    }

    /// <summary>The link result of <paramref name="linked"/>, made from the manifest or the view of <paramref name="graph"/> by this build's linker.</summary>
    /// <param name="linked">The link.</param>
    /// <param name="graph">The digest of the manifest or view it was linked from.</param>
    public static CodeGraphSymbolsFile Of(CodeGraphLinked linked, string graph)
    {
        ArgumentNullException.ThrowIfNull(linked);
        return Of(CodeGraphManifest.CurrentSchema, graph, CodeGraphLinker.Revision, linked.Symbols, linked.Edges, linked.External, linked.Signs);
    }
}

/// <summary>One node of a link result.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Handle">Its handle in the base (<see cref="CodeGraphIds.Handles"/>).</param>
/// <param name="Kind">Its kind.</param>
/// <param name="Paths">The files that declare it; none of a set of files, which are asked of it.</param>
public sealed record CodeGraphSymbolEntry(string Id, string Handle, string Kind, IReadOnlyList<string> Paths)
{
    /// <summary>The names a file is known by besides its path, where a project gives it some; <see langword="null"/> for every other node.</summary>
    public CodeFileNames? Names { get; init; }

    /// <summary>What a set of files holds (<see cref="CodeNodeKinds.Files"/>); <see langword="null"/> for every other node.</summary>
    public CodeFileSet? Set { get; init; }
}

/// <summary>
/// One agent's view, <c>views/&lt;agent&gt;.json</c>: what its worktree holds that the base does not - each path whose blob
/// there is not the base's, with its entry, and each of the base's paths the worktree does not hold - against the base
/// whose manifest's digest it names. Written after the extracts it names; held against a base that moved without a file
/// being read again.
/// </summary>
/// <param name="Schema">The graph's schema.</param>
/// <param name="Agent">The agent whose worktree it is.</param>
/// <param name="Tree">The worktree it lists, absolute.</param>
/// <param name="Base">The digest of the base's manifest it holds its overlay against.</param>
/// <param name="Head">
/// The commit the worktree's HEAD named at its last sync - a sync by paths takes every path changed between the one before
/// and it - which a check does not ask; <see langword="null"/> where it named none yet.
/// </param>
/// <param name="Dirty">
/// Whether the worktree held anything its HEAD does not: as git listed it at its last whole sync, and set by any later sync
/// by paths that changed a file, committed since or not, or check that did, which cannot tell the two apart - so set, it
/// stays until the next whole sync.
/// </param>
/// <param name="SyncedAt">When it was synced.</param>
/// <param name="Files">Each path the worktree holds otherwise than the base, with its entry, in ordinal order.</param>
/// <param name="Deleted">Each of the base's paths the worktree does not hold, in ordinal order.</param>
public sealed record CodeGraphView(
    int Schema,
    string Agent,
    string Tree,
    string Base,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Head,
    bool Dirty,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset SyncedAt,
    IReadOnlyDictionary<string, CodeGraphFileEntry> Files,
    IReadOnlyList<string> Deleted)
{
    /// <summary>
    /// A name made anew by each writing of the record (<see cref="JournalLines.MadeName"/>), written first, by the store alone
    /// (<see cref="OrchestrationStore.WriteGraphView"/>): what the index of the views takes on of it
    /// (<see cref="CodeGraphIndexedView.Writing"/>), so the sweep of a sync by paths tells a record the index does not name by
    /// the record's head alone. Null in a record an earlier release wrote, which names none - written again under one as the
    /// index takes it in, so it is read and said once.
    /// </summary>
    [JsonPropertyOrder(-1)]
    public string? Writing { get; init; }

    /// <summary>
    /// The base's mark (<see cref="CodeGraphManifest.MadeAgain"/>) as the view was last synced whole. Where the base's is another by now, the view's next sync
    /// goes by nothing it holds: each file the base holds alike is the base's as it was bound again, and each other is read and bound anew.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MadeAgain { get; init; }

    /// <summary>
    /// Every file the view holds over <paramref name="baseFiles"/>: the base's, less what it deleted, its overlay over them -
    /// the base's map with the view's paths alone taken out and put in, never a copy of the rest.
    /// </summary>
    /// <param name="baseFiles">The files of the base it stands on.</param>
    internal ImmutableSortedDictionary<string, CodeGraphFileEntry> Whole(IReadOnlyDictionary<string, CodeGraphFileEntry> baseFiles)
        => CodeGraphManifest.Sorted(baseFiles).RemoveRange(Work.Each(Deleted)).SetItems(Work.Each(Files));

    /// <summary>
    /// This view, whose every file is <paramref name="files"/>, as it stands over <paramref name="onto"/>, the base's manifest
    /// on disk - one another process's sync wrote since it was made (<see cref="OverlayOf"/>) - the base held among
    /// <paramref name="bases"/>, so a view standing on it finds it.
    /// </summary>
    /// <param name="files">Every file of the view.</param>
    /// <param name="onto">The base it is written over.</param>
    /// <param name="bases">Each base a view may stand on, by its digest.</param>
    internal CodeGraphView Over(IReadOnlyDictionary<string, CodeGraphFileEntry> files, CodeGraphManifest onto, System.Collections.Concurrent.ConcurrentDictionary<string, CodeGraphManifest> bases)
    {
        bases[onto.Digest] = onto;
        return Onto(onto.Digest, OverlayOf(files, onto.Files));
    }

    /// <summary>
    /// This view standing on the base of <paramref name="digest"/>, holding <paramref name="overlay"/> otherwise than it -
    /// the one way a view is made to stand on a base: of this build's schema, its overlay the one made over that very base
    /// (<see cref="OverlayOf"/>, <see cref="OverlayAt"/>).
    /// </summary>
    /// <param name="digest">The digest of the base's manifest it stands on.</param>
    /// <param name="overlay">What it holds otherwise than that base, and each of the base's paths it does not hold.</param>
    internal CodeGraphView Onto(string digest, (ImmutableSortedDictionary<string, CodeGraphFileEntry> Files, ImmutableSortedSet<string> Deleted) overlay)
        => this with { Schema = CodeGraphManifest.CurrentSchema, Base = digest, Files = overlay.Files, Deleted = overlay.Deleted };

    /// <summary>
    /// A view's overlay: what of <paramref name="files"/>, its every file, <paramref name="baseFiles"/> does not hold alike
    /// (<see cref="CodeGraphFileEntry.Alike"/>), and each of the base's paths it does not hold - each in ordinal order, made
    /// by a look at every file of both.
    /// </summary>
    /// <param name="files">The view's every file.</param>
    /// <param name="baseFiles">The base's every file.</param>
    internal static (ImmutableSortedDictionary<string, CodeGraphFileEntry> Files, ImmutableSortedSet<string> Deleted) OverlayOf(IReadOnlyDictionary<string, CodeGraphFileEntry> files, IReadOnlyDictionary<string, CodeGraphFileEntry> baseFiles)
        => (ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, Work.Each(files).Where(file => !baseFiles.TryGetValue(file.Key, out var held) || !held.Alike(file.Value))),
            ImmutableSortedSet.CreateRange(StringComparer.Ordinal, Work.Each(baseFiles.Keys).Where(path => !files.ContainsKey(path))));

    /// <summary>
    /// The overlay <see cref="OverlayOf"/> makes of <paramref name="files"/> over <paramref name="baseFiles"/>, made from
    /// this view's own - which said it of a view and a base that differ from these at the paths of <paramref name="moved"/>
    /// alone - by those paths alone, a step each: never a look at every file of either. Its lists are taken as they are
    /// where this process made them, else put in order once.
    /// </summary>
    /// <param name="files">The view's every file now.</param>
    /// <param name="baseFiles">The base's every file now.</param>
    /// <param name="moved">Each path where the view's files or the base's are not what this view's overlay was made of.</param>
    internal (ImmutableSortedDictionary<string, CodeGraphFileEntry> Files, ImmutableSortedSet<string> Deleted) OverlayAt(IReadOnlyDictionary<string, CodeGraphFileEntry> files, IReadOnlyDictionary<string, CodeGraphFileEntry> baseFiles, IEnumerable<string> moved)
    {
        var overlay = CodeGraphManifest.Sorted(Files).ToBuilder();
        var deleted = (Deleted is ImmutableSortedSet<string> sorted && ReferenceEquals(sorted.KeyComparer, StringComparer.Ordinal)
            ? sorted
            : ImmutableSortedSet.CreateRange(StringComparer.Ordinal, Work.Each(Deleted))).ToBuilder();

        foreach (var path in Work.Each(moved))
        {
            var now = files.GetValueOrDefault(path);
            var held = baseFiles.GetValueOrDefault(path);
            overlay.Remove(path);
            deleted.Remove(path);

            if (now is null)
            {
                if (held is not null)
                {
                    deleted.Add(path);
                }
            }
            else if (held is null || !held.Alike(now))
            {
                overlay[path] = now;
            }
        }

        return (overlay.ToImmutable(), deleted.ToImmutable());
    }

    /// <summary>What is wrong with this view; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => CodeGraphManifest.SchemaProblem(Schema) is { } schema ? schema
            : OrchestrationRules.NameProblem(Agent) is { } name ? $"its agent's name: {name}"
            : string.IsNullOrWhiteSpace(Tree) ? "it names no tree"
            : string.IsNullOrWhiteSpace(Base) ? "it names no base"
            : Files.Select(file => CodeGraphManifest.EntryProblem(file.Key, file.Value)).FirstOrDefault(found => found is not null) is { } bad ? bad
            : Deleted.FirstOrDefault(path => OrchestrationRules.RelativePathProblem(path, "a deleted path") is not null) is { } wrong ? OrchestrationRules.RelativePathProblem(wrong, "a deleted path")
            : Deleted.Distinct(StringComparer.Ordinal).Count() != Deleted.Count ? "it names a deleted path twice"
            : Deleted.FirstOrDefault(Files.ContainsKey) is { } both ? $"it holds '{both}' and says it is deleted"
            : null;
}

/// <summary>One line of <c>sync.jsonl</c>: one sync of one view, or one check of it that changed nothing.</summary>
/// <param name="At">When it ended.</param>
/// <param name="View">Which view: <c>base</c>, or an agent's name.</param>
/// <param name="Why">Why it synced: the step that asked, by its instance.</param>
/// <param name="Listed">How many files the tree listed that the graph keeps.</param>
/// <param name="Hashed">How many files git was asked the blob of to know what changed.</param>
/// <param name="Extracted">How many files an implementation read.</param>
/// <param name="Reused">How many files kept an extract already made.</param>
/// <param name="Removed">How many paths left the graph.</param>
/// <param name="Seconds">How long it took.</param>
public sealed record CodeGraphSyncLine(
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    string View,
    string Why,
    int Listed,
    int Hashed,
    int Extracted,
    int Reused,
    int Removed,
    double Seconds)
{
    /// <summary>Why the graph was built again whole, where it was: no graph read, another schema, <c>rebuild</c>.</summary>
    public string? Rebuilt { get; init; }

    /// <summary>The run whose graph it was seeded from, where it was.</summary>
    public string? SeededFrom { get; init; }

    /// <summary>
    /// Why the base's manifest on disk was written again whole by this sync, where it was: it did not read - as its read
    /// said it - so what lines another process's syncs wrote in its journal since are gone from it, each change taken again
    /// by the next sync of its file, or check that looks at it, which finds the file not standing as the manifest says.
    /// </summary>
    public string? Rewritten { get; init; }

    /// <summary>How many references linking found, where it linked: every one where it linked whole, those a change could have changed otherwise.</summary>
    public int? Resolved { get; init; }

    /// <summary>
    /// Why a sync the engine made of its own - after a fold, at a step's start, after an agent's write - failed, or why a
    /// view was not held against the base a sync moved, where either was: the graph is a map, and the step goes on.
    /// </summary>
    public string? Failed { get; init; }

    /// <summary>
    /// What a sync of a view that failed was given (<see cref="Failed"/>) - after an agent's write, or one the engine made of
    /// its own: at a step's start, after a fold or a move, a check - which the view owes until a sync of it takes it
    /// (<see cref="OwedOf"/>): each path, relative to the tree with forward separators, until a sync by paths that took it
    /// (<see cref="Took"/>) or a whole one goes through, or a check that looked at the file there does
    /// (<see cref="Checked"/>) - or none, where it was to sync the tree whole, a writing runner's tree among them, until a
    /// whole sync goes through. Null on every other line: a drop's, and one whose sync owes nothing.
    /// </summary>
    public IReadOnlyList<string>? Owed { get; init; }

    /// <summary>True on the line of a sync that listed its tree whole and went through; null on every other.</summary>
    public bool? Whole { get; init; }

    /// <summary>
    /// Each path a sync by paths that went through took, relative to the tree with forward separators: the path given it,
    /// or one the commits its tree's HEAD moved over changed, each taken whole - itself and every file beneath it that git
    /// lists or the view held, made what git says of it - so the view owes none of them, nor anything beneath one, any
    /// more (<see cref="OwedOf"/>). Null on every other line: a whole sync's, which takes every place; a check's, which
    /// names the files it looked at (<see cref="Checked"/>); a failed one's; and one by paths that took none.
    /// </summary>
    public IReadOnlyList<string>? Took { get; init; }

    /// <summary>
    /// Each file a check of the view that went through looked at - one the view keeps that an answer of the graph named,
    /// relative to the tree with forward separators - each made what it stands as, so the view owes none of them any more
    /// (<see cref="OwedOf"/>): the file alone, never a place beneath its path, which a check does not look at. A check
    /// writes its line whether or not a file it looked at moved, and none where it looked at no file the view keeps. Null on
    /// every other line: a sync's and a failed check's.
    /// </summary>
    public IReadOnlyList<string>? Checked { get; init; }

    /// <summary>
    /// What takes a place a view owes (<see cref="OwedOf"/>), as every text that names the place says it - an
    /// agent's write's notice, a failed sync's warning, the help: a sync of the view that takes it, by its path or whole,
    /// or a check of the view that looks at the file there.
    /// </summary>
    public const string TakesAPlace = "a sync of it takes that place - by its path, or whole - or a check of it looks at the file there";

    /// <summary>
    /// How many files the view the sync left could not read - those its listing could not name, or found gone before it
    /// hashed them, with those whose read failed - each listed unreadable with why: what makes it incomplete, said for
    /// every sync - the engine's own, which no step answers for, among them - and by a check's line as the sync that left
    /// the view said it, the one count the view holds: a check lists only files the view keeps.
    /// </summary>
    public int Unreadable { get; init; }

    /// <summary>
    /// How many of the edges of the view the sync left are of each kind (<see cref="CodebaseGraphEdgeKind.Of"/>); none of a
    /// sync that failed, nor in the line of a check that changed nothing, which links nothing.
    /// </summary>
    public IReadOnlyList<CodebaseGraphEdgeKind> EdgeKinds { get; init; } = [];

    /// <summary>
    /// Each language whose files of the view, an agent's, hold the main checkout's binding, its build tools asked nothing
    /// (<see cref="CodeGraphJudgement.LentWhole"/>), in order. Null where none does.
    /// </summary>
    public IReadOnlyList<string>? Lent { get; init; }

    /// <summary>
    /// Each language whose files of the view, an agent's, are all the main checkout's and were bound themselves all the same, and what kept
    /// them from that one's binding (<see cref="CodeGraphJudgement.NotLent"/>), in order. Null where none is.
    /// </summary>
    public IReadOnlyList<string>? NotLent { get; init; }

    /// <summary>What is wrong with this line; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(View) ? "it names no view"
            : string.IsNullOrWhiteSpace(Why) ? "it says nothing of why it synced"
            : Listed < 0 || Hashed < 0 || Extracted < 0 || Reused < 0 || Removed < 0 || Resolved < 0 || Unreadable < 0 ? "it counts files below zero"
            : Failed is { } failed && string.IsNullOrWhiteSpace(failed) ? "it says it failed and not why"
            : !double.IsFinite(Seconds) || Seconds < 0 ? "its time is no time a clock gives"
            : Rebuilt is { } rebuilt && string.IsNullOrWhiteSpace(rebuilt) ? "it says the graph was built again and not why"
            : SeededFrom is { } seeded && string.IsNullOrWhiteSpace(seeded) ? "it says it was seeded and not from which run"
            : Rewritten is { } rewritten && string.IsNullOrWhiteSpace(rewritten) ? "it says the manifest was written again whole and not why"
            : Owed is not null && Failed is null ? "it says what a sync owes and not that it failed"
            : Owed?.Select(path => OrchestrationRules.RelativePathProblem(path, "a path a sync owes")).FirstOrDefault(problem => problem is not null) is { } owed ? owed
            : Took is { Count: 0 } ? "it says its sync took no path, which it says by leaving it out"
            : Took is not null && Failed is not null ? "it says what its sync took and that it failed"
            : Took is not null && Whole == true ? "it says what its sync took and that it went through whole, which takes every place"
            : Took?.Select(path => OrchestrationRules.RelativePathProblem(path, "a path a sync took")).FirstOrDefault(problem => problem is not null) is { } took ? took
            : Checked is { Count: 0 } ? "it says its check looked at no file, which it says by leaving it out"
            : Checked is not null && Failed is not null ? "it says what its check looked at and that it failed"
            : Checked is not null && Whole == true ? "it says what its check looked at and that it went through whole, which no check does"
            : Checked is not null && Took is not null ? "it says what a check looked at and what a sync by paths took, which no one sync does"
            : Checked?.Select(path => OrchestrationRules.RelativePathProblem(path, "a file a check looked at")).FirstOrDefault(problem => problem is not null) is { } looked ? looked
            : Lent is { Count: 0 } || NotLent is { Count: 0 } ? "it says no language is lent, or kept from it, which it says by leaving it out"
            : (Lent ?? []).Concat(NotLent ?? []).Any(string.IsNullOrWhiteSpace) ? "it names no language that is lent, or kept from it"
            : Whole == false ? "it says its sync was not whole, which it says by leaving it out"
            : Whole == true && Failed is not null ? "it says its sync went through whole and failed"
            : CodebaseGraphEdgeKind.Problem(EdgeKinds ?? []);

    /// <summary>
    /// What the view <paramref name="view"/> owes by <paramref name="lines"/>, the graph's sync log in the order it was
    /// written: each place a sync of it that failed was given (<see cref="Owed"/>) that no later sync of it that went
    /// through took - a whole one (<see cref="Whole"/>), which took every place there is, or one by paths that took it, or a
    /// path it lies beneath (<see cref="Took"/>), or a check that looked at the file there (<see cref="Checked"/>), which
    /// takes that file alone; a whole tree's only a whole sync takes - once, with the newest failure's why, a whole tree's
    /// as no path and first, the rest by path. One pass over the lines, a step for each line, each place owed, each place a
    /// path took, which is found among those owed as one range of them (<see cref="SortedPaths.Beneath"/>), never by a look
    /// at the rest, and each file a check looked at.
    /// </summary>
    /// <param name="lines">The graph's sync log, in the order it was written.</param>
    /// <param name="view">The view: <c>base</c>, or an agent's name.</param>
    public static IReadOnlyList<CodeGraphOwed> OwedOf(IEnumerable<CodeGraphSyncLine> lines, string view)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentException.ThrowIfNullOrWhiteSpace(view);

        // By place, a whole tree's under the empty path, which no relative path is nor lies beneath; the places in order
        // too, so those beneath a path a sync took are one range of them.
        var owed = new Dictionary<string, CodeGraphOwed>(StringComparer.Ordinal);
        var places = SortedPaths.None;

        foreach (var line in Work.Each(lines).Where(line => string.Equals(line.View, view, StringComparison.Ordinal)))
        {
            if (line is { Whole: true, Failed: null })
            {
                owed.Clear();
                places = SortedPaths.None;
            }
            else if (line is { Owed: { } paths, Failed: { } why })
            {
                IReadOnlyList<string> given = paths.Count == 0 ? [string.Empty] : paths;

                foreach (var path in Work.Each(given))
                {
                    owed[path] = new CodeGraphOwed(path.Length == 0 ? null : path, why);
                    places = places.Add(path);
                }
            }
            else if (line is { Took: { } took, Failed: null })
            {
                foreach (var path in Work.Each(took))
                {
                    List<string> taken = [path, .. SortedPaths.Beneath(places, path)];

                    foreach (var place in taken)
                    {
                        owed.Remove(place);
                        places = places.Remove(place);
                    }
                }
            }
            else if (line is { Checked: { } looked, Failed: null })
            {
                foreach (var file in Work.Each(looked))
                {
                    owed.Remove(file);
                    places = places.Remove(file);
                }
            }
        }

        return [.. places.Select(place => owed[place])];
    }
}

/// <summary>A place a view owes after a sync of it that failed (<see cref="CodeGraphSyncLine.OwedOf"/>).</summary>
/// <param name="Path">The path, relative to the tree with forward separators; null for the whole tree, a whole sync's or a writing runner's.</param>
/// <param name="Why">Why its sync failed, as the sync log says it.</param>
public sealed record CodeGraphOwed(string? Path, string Why);
