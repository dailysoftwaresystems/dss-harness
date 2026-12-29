using System.Collections.Concurrent;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What a resolver says a tree's files of the languages it reads are read with (<see cref="ICodeGraphResolver.ReadingAsync"/>):
/// the implementations that read them there - those the tree's own toolchain makes, as C#'s are of the compiler of the SDK the
/// tree's build runs - and the reader of a using directive's names every implementation that reads such names by its language
/// reads them with (<see cref="ICodeGraphExtractor.NamesReadBy"/>), named by <see cref="Key"/>, which each extract they make
/// holds (<see cref="CodeGraphReadings.Digest"/>), so a tree whose reading changes is read again; or why the tree's files of
/// those languages cannot be read (<see cref="Untold"/>), never read by the implementations the tool holds instead.
/// </summary>
public sealed record CodeGraphReading
{
    private CodeGraphReading(string key, IReadOnlyList<ICodeGraphExtractor> extractors, IUsingNameReader names, string? untold)
    {
        Key = key;
        Extractors = extractors;
        Names = names;
        Untold = untold;
    }

    /// <summary>What names the reading: each extract made by it holds it, so one made by another reading is never taken for it.</summary>
    public string Key { get; }

    /// <summary>The implementations that read the tree's files of their languages, each in place of the tool's own of its language; none where untold.</summary>
    public IReadOnlyList<ICodeGraphExtractor> Extractors { get; }

    /// <summary>The reader a name another language's file writes as a using directive's is read with (<see cref="CodeFileInput.Names"/>).</summary>
    public IUsingNameReader Names { get; }

    /// <summary>Why the tree's files of the languages it reads cannot be read, where they cannot; null where they are read by <see cref="Extractors"/>.</summary>
    public string? Untold { get; }

    /// <summary>The reading by <paramref name="extractors"/> and <paramref name="names"/>, named <paramref name="key"/>.</summary>
    /// <param name="key">What names it.</param>
    /// <param name="extractors">The implementations that read the tree's files of their languages.</param>
    /// <param name="names">The reader of a using directive's names.</param>
    public static CodeGraphReading By(string key, IReadOnlyList<ICodeGraphExtractor> extractors, IUsingNameReader names)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(extractors);
        ArgumentNullException.ThrowIfNull(names);
        return new(key, [.. extractors], names, null);
    }

    /// <summary>
    /// A reading that cannot be had, for <paramref name="why"/>: a file of the languages it reads is read by nothing, with why,
    /// and a using directive's name it would read is not told (<see cref="UntoldNames"/>).
    /// </summary>
    /// <param name="why">Why.</param>
    /// <param name="language">The language whose names it reads (<see cref="IUsingNameReader.Language"/>).</param>
    public static CodeGraphReading UntoldFor(string why, string language)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);
        return new($"untold: {why}", [], new UntoldNames(language, why), why);
    }

    /// <summary>The reader of a reading that cannot be had: it reads no name, so each is a name not told, with why.</summary>
    /// <param name="language">The language whose names it would read.</param>
    /// <param name="why">Why the reading cannot be had.</param>
    private sealed class UntoldNames(string language, string why) : IUsingNameReader
    {
        /// <inheritdoc/>
        public string Language => language;

        /// <inheritdoc/>
        public string? NameOf(string written) => null;

        /// <inheritdoc/>
        public string? Untold => why;
    }
}

/// <summary>
/// The readings of one tree a sync or a comparison reads its files by (<see cref="CodeGraphReading"/>): each resolver that reads
/// any language (<see cref="ICodeGraphResolver.Reads"/>) asked once, the first time a file it governs is to be read
/// (<see cref="ReadyAsync"/>) - one of a language it reads, or one that file's implementation reads names of by its language
/// (<see cref="ICodeGraphExtractor.NamesReadBy"/>), judged of each file - so a tree that holds no such file never asks its
/// toolchain. A resolver whose
/// asking fails is a reading untold with what it said; a place it could not see past ends the sync naming it.
/// </summary>
/// <param name="resolvers">The resolvers of the graph.</param>
/// <param name="root">The tree's root, where its toolchain is asked.</param>
/// <param name="place">Where each resolver keeps what it asks of the tree (<see cref="CodeGraphTree.Place"/>); null where nothing is kept of it, and no resolver is asked of its files' character set.</param>
/// <param name="main">The main checkout's root (<see cref="CodeGraphTree.Main"/>); null where the tree is it.</param>
/// <param name="isKept">Whether a resolver keeps there what the builds say of the character set (<see cref="ICodeGraphResolver.CharsetOf"/>).</param>
public sealed class CodeGraphReadings(IReadOnlyList<ICodeGraphResolver> resolvers, string root, Func<ICodeGraphResolver, string>? place = null, string? main = null, bool isKept = true)
{
    /// <summary>What each resolver says of the character set of the tree's files (<see cref="ICodeGraphResolver.CharsetOf"/>), by its language, once asked.</summary>
    private readonly ConcurrentDictionary<string, Lazy<CharacterSet?>> _charsets = new(StringComparer.Ordinal);

    /// <summary>What says the character set of the files <paramref name="languages"/> may read (<see cref="ICodeGraphResolver.SaysCharsetsOf"/>), its resolver asked as this is, once however often; null where none says one.</summary>
    /// <param name="languages">The languages that may read the file.</param>
    public Func<CharacterSet?>? CharsetOf(IEnumerable<string> languages)
    {
        ArgumentNullException.ThrowIfNull(languages);
        return place is not null && languages.Select(language => resolvers.FirstOrDefault(resolver => resolver.SaysCharsetsOf.Contains(language, StringComparer.Ordinal))).OfType<ICodeGraphResolver>().FirstOrDefault() is { } says
            ? () => Charset(says) : null;
    }

    private CharacterSet? Charset(ICodeGraphResolver resolver)
        => _charsets.GetOrAdd(resolver.Language, _ => new(() => place is { } at ? resolver.CharsetOf(root, main, at(resolver), isKept) : null)).Value;

    /// <summary>The key a file read in <paramref name="charset"/> is read by, beside <paramref name="key"/>, its reading's: that alone of a file no set was asked of.</summary>
    internal static string? KeyIn(string? key, string? charset) => charset is null ? key : $"{key}\ncharset {charset}";

    /// <summary>Each resolver's reading, by its language, once asked: null where it reads by the tool's own implementations.</summary>
    private readonly ConcurrentDictionary<string, Lazy<Task<CodeGraphReading?>>> _asked = new(StringComparer.Ordinal);

    /// <summary>The readings of no resolver: every file read by the tool's own implementations.</summary>
    public static CodeGraphReadings None { get; } = new([], string.Empty);

    /// <summary>
    /// Asks each resolver that governs one of <paramref name="files"/> - reads its implementation's language, or its
    /// implementation reads names of it by the resolver's language - for its reading of the tree, once however often asked;
    /// what is then read by <see cref="Of"/>.
    /// </summary>
    /// <param name="files">Each file that may be read, by its path, with an implementation that may read it.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    public async Task ReadyAsync(IEnumerable<(ICodeGraphExtractor Extractor, string Path)> files, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);

        foreach (var (extractor, path) in files)
        {
            foreach (var resolver in resolvers)
            {
                Work.Step();

                if (Governs(resolver, extractor, path))
                {
                    _ = await Asked(resolver, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    /// What the file at <paramref name="path"/> <paramref name="claimant"/> claims is read with: the implementation that reads
    /// it - the reading's own of its language, else <paramref name="claimant"/> -, the key its extract holds (null where no
    /// reading governs it), why it cannot be read (null where it can), and the reader of a using directive's names it reads
    /// names with (null for the tool's own). Asked of a resolver only after <see cref="ReadyAsync"/> asked it: one not asked is
    /// a defect, refused.
    /// </summary>
    /// <param name="claimant">The implementation that claims the file.</param>
    /// <param name="path">The file's path, relative to the tree with forward separators.</param>
    public (ICodeGraphExtractor Extractor, string? Key, string? Untold, IUsingNameReader? Names) Of(ICodeGraphExtractor claimant, string path)
    {
        ArgumentNullException.ThrowIfNull(claimant);
        ArgumentNullException.ThrowIfNull(path);

        foreach (var resolver in resolvers)
        {
            Work.Step();

            if (!Governs(resolver, claimant, path))
            {
                continue;
            }

            if (!_asked.TryGetValue(resolver.Language, out var asked) || !asked.Value.IsCompleted)
            {
                throw new InvalidOperationException($"the reading of '{resolver.Language}' is asked of before it was made ready");
            }

            if (asked.Value.Result is not { } reading)
            {
                continue;
            }

            // A told reading holds an implementation of each language its resolver reads (Refused); an untold one holds none, and its file is read by nothing.
            return resolver.Reads.Contains(claimant.Language, StringComparer.Ordinal)
                ? (reading.Untold is null ? reading.Extractors.Single(extractor => extractor.Language == claimant.Language) : claimant, reading.Key, reading.Untold, reading.Names)
                : (claimant, reading.Key, null, reading.Names);
        }

        return (claimant, null, null, null);
    }

    /// <summary>
    /// The key of the reading the resolver of <paramref name="language"/> reads the tree by, asked of it once however often
    /// asked; null where it reads by the tool's own implementations, or no resolver of that language reads any.
    /// </summary>
    /// <param name="language">The resolver's language.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    public async Task<string?> KeyAsync(string language, CancellationToken cancellationToken)
    {
        foreach (var resolver in resolvers)
        {
            Work.Step();

            if (resolver.Language == language && resolver.Reads.Count > 0)
            {
                return (await Asked(resolver, cancellationToken).ConfigureAwait(false))?.Key;
            }

            if (resolver.Language == language && resolver.SaysCharsetsOf.Count > 0)
            {
                return Charset(resolver)?.Key;
            }
        }

        return null;
    }

    /// <summary>The key of each reading asked, by its resolver's language: what a tree linked by them was read with.</summary>
    public IReadOnlyDictionary<string, string> Keys()
        => _asked.Where(asked => asked.Value.Value.IsCompletedSuccessfully && asked.Value.Value.Result is not null)
            .Select(asked => (asked.Key, Said: asked.Value.Value.Result!.Key))
            .Concat(_charsets.Where(asked => asked.Value is { IsValueCreated: true, Value: not null }).Select(asked => (asked.Key, Said: asked.Value.Value!.Key)))
            .ToDictionary(asked => asked.Key, asked => asked.Said, StringComparer.Ordinal);

    /// <summary>
    /// The settings digest of an extract (<see cref="CodeGraphIds.ExtractName"/>): that of the settings it is read with
    /// (<paramref name="given"/>), with a line of each build unit it is read under and the key of the reading that read it, where
    /// there are any - the one making of it, a sync's read and its check of a file read before alike.
    /// </summary>
    /// <param name="given">The digest of the settings given the file; null where none are.</param>
    /// <param name="units">The build units it is read under.</param>
    /// <param name="key">The key of the reading that reads it; null where none governs it.</param>
    public static string? Digest(string? given, IReadOnlyList<string> units, string? key)
    {
        ArgumentNullException.ThrowIfNull(units);

        var digest = units.Count == 0 ? given : FileContentHash.OfText(string.Join('\n', units.Prepend(given ?? string.Empty)));
        return key is null ? digest : FileContentHash.OfText($"{key}\n{digest}");
    }

    /// <summary>
    /// The settings of a project's extract that holds what its own code reaches (<see cref="FileExtract.Built"/>): those it was
    /// read with (<paramref name="settings"/>, <see cref="Read"/>), then <paramref name="tag"/>, its resolver's tag of what it
    /// was bound from - so the extract is named by both, and each is told again of it. Those it was read with alone where
    /// <paramref name="tag"/> is empty: it holds none.
    /// </summary>
    /// <param name="settings">The settings the extract holds now.</param>
    /// <param name="tag">The resolver's tag; empty where it answers none.</param>
    internal static string? WithBuilt(string? settings, string tag) => tag.Length == 0 ? Read(settings) : $"{Read(settings)}{Apart}{tag}";

    /// <summary>
    /// The settings of an extract a file's resolver bound, tagged <paramref name="tag"/>: that tag - after what the file was read with, of one whose implementation takes settings
    /// (<paramref name="takes"/>), so whether those are still the ones the tree gives it is told of its entry, in any process, and the file is not read again to know.
    /// </summary>
    /// <param name="settings">The settings the extract holds now.</param>
    /// <param name="tag">The resolver's tag.</param>
    /// <param name="takes">Whether its implementation takes settings (<see cref="ICodeGraphExtractor.Takes"/>).</param>
    internal static string WithBound(string? settings, string tag, bool takes) => takes ? $"{Read(settings)}{Tied}{tag}" : tag;

    /// <summary>The resolver's tag of a file it bound, of the settings its extract holds (<see cref="WithBound"/>); of one none bound, what it was read with.</summary>
    /// <param name="settings">The settings the extract holds.</param>
    internal static string? BoundBy(string? settings) => settings?.IndexOf(Tied) is >= 0 and var at ? settings[(at + 1)..] : settings;

    /// <summary>What a file was read with, of the settings its extract holds: all of them but a resolver's tag of what a project's own code reaches (<see cref="WithBuilt"/>), or of its binding (<see cref="WithBound"/>); null where it was read with none.</summary>
    /// <param name="settings">The settings the extract holds.</param>
    internal static string? Read(string? settings) => settings?.IndexOfAny([Apart, Tied]) switch
    {
        null => null,
        < 0 => settings,
        0 => null,
        { } at => settings[..at],
    };

    /// <summary>The resolver's tag of what a project's own code reaches, of the settings its extract holds (<see cref="WithBuilt"/>); null where it holds none.</summary>
    /// <param name="settings">The settings the extract holds.</param>
    internal static string? BuiltBy(string? settings) => settings?.IndexOf(Apart) is >= 0 and var at ? settings[(at + 1)..] : null;

    /// <summary>What stands between the settings a project's file was read with and its resolver's tag: in no digest and no tag.</summary>
    private const char Apart = '+';

    /// <summary>What stands between the settings a file was read with and its resolver's tag of its binding: in no digest and no tag.</summary>
    private const char Tied = '&';

    /// <summary>Whether <paramref name="resolver"/>'s reading governs the file at <paramref name="path"/> <paramref name="extractor"/> reads.</summary>
    private static bool Governs(ICodeGraphResolver resolver, ICodeGraphExtractor extractor, string path)
        => resolver.Reads.Count > 0
            && (resolver.Reads.Contains(extractor.Language, StringComparer.Ordinal) || extractor.NamesReadBy(path).Contains(resolver.Language, StringComparer.Ordinal));

    /// <summary>What <paramref name="resolver"/> reads the tree by, asked of it the first time alone.</summary>
    private Task<CodeGraphReading?> Asked(ICodeGraphResolver resolver, CancellationToken cancellationToken)
        => _asked.GetOrAdd(resolver.Language, _ => new Lazy<Task<CodeGraphReading?>>(() => AskAsync(resolver, cancellationToken))).Value;

    /// <summary>
    /// What <paramref name="resolver"/> reads the tree by; a reading untold with what it said where the asking failed - but a
    /// stop, or a place it could not see past, which goes on as it came and ends the sync naming it, as a resolver's does
    /// (<see cref="UntoldPathException"/>). The languages a reading reads are its resolver's (<see cref="ICodeGraphResolver.Reads"/>),
    /// the one list of them: a reading whose implementations are of others - one too few, one more, one twice - is a defect of
    /// the resolver, refused (<see cref="Refused"/>).
    /// </summary>
    private async Task<CodeGraphReading?> AskAsync(ICodeGraphResolver resolver, CancellationToken cancellationToken)
    {
        CodeGraphReading? reading;

        try
        {
            reading = await resolver.ReadingAsync(root, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex) && ex is not UntoldPathException)
        {
            return CodeGraphReading.UntoldFor($"its reading could not be told: {ex.Message.TrimEnd('.')}", resolver.Language);
        }

        return reading is { Untold: null } && Refused(resolver, reading) is { } refused ? throw new InvalidOperationException(refused) : reading;
    }

    /// <summary>
    /// Why <paramref name="reading"/> is refused as <paramref name="resolver"/>'s: its implementations' languages are not
    /// exactly the languages the resolver reads, each once; null where they are.
    /// </summary>
    internal static string? Refused(ICodeGraphResolver resolver, CodeGraphReading reading)
    {
        var reads = resolver.Reads.ToHashSet(StringComparer.Ordinal);
        var languages = reading.Extractors.Select(extractor => extractor.Language).ToList();

        return languages.Count == reads.Count && languages.ToHashSet(StringComparer.Ordinal).SetEquals(reads)
            ? null
            : $"the reading of '{resolver.Language}' is of {string.Join(", ", languages.Select(language => $"'{language}'"))}, where its resolver reads {string.Join(", ", resolver.Reads.Select(language => $"'{language}'"))}: a defect of the resolver";
    }
}
