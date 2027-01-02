using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// The places this tool's own sign-ins are kept in on this machine beside the credential slots of the checkout a launch works for: the
/// credential slots of the person's other checkouts and the folder for sign-ins in this tool's directory for its user
/// (<see cref="UserState.SignInsDirectoryName"/>), where the variable that moves that directory puts it and where it is by itself. Each is hidden as the
/// places the user keeps credentials in are (<see cref="HiddenGroundReader"/>), from whatever repository a launch is for.
/// </summary>
/// <remarks>
/// <para>
/// A checkout is told by its folder alone, <see cref="HarnessLayout.DirectoryName"/>, wherever it came from: one a person cloned, copied or moved without a
/// command of this tool in it is one like any other. Looked for at each launch, near the checkout and the home: in each folder above the
/// checkout, in the home, on Windows in the root of each drive, and two folders down from each, which is where checkouts are kept beside each other; and wherever this tool's
/// record of its repositories names one. A walk of the whole disk is made for no launch: on a disk of a million folders it takes a minute. One kept
/// elsewhere is the person's to name (<c>agentPolicy.hiddenPlaces</c>).
/// </para>
/// <para>
/// What a folder was found to hold, and which of those are checkouts, is kept for the process while the folder's own date stands, for a folder that comes in it, leaves it or is
/// renamed there changes that date: an agent's step starts many programs, and none lists what stayed as it was. A folder that stood there and becomes a checkout
/// changes no date but its own, so each is asked again after <see cref="Kept"/>, the names alone standing - and those no longer than
/// <see cref="Named"/>, for on a volume that dates no folder by what comes in it, as FAT, the date tells nothing.
/// </para>
/// <para>
/// A slot is among the places where it holds anything but the placeholder this tool puts there: the trees the work itself stands in are checkouts too, and git, which holds
/// that placeholder, would find it gone from a slot hidden there. One filled later is hidden from the next launch on - in a distribution, one of the Windows machine's from
/// <see cref="KeptWhole"/> later on - and at once on macOS, by how its path ends.
/// </para>
/// <para>
/// The system's folder for temporary files is not looked through, for it may hold a hundred thousand: where the checkout itself is
/// below it, the folder the checkout is in is, and of each folder above that one whether it is a checkout. Nor are Linux's <c>/proc</c>, <c>/sys</c> and
/// <c>/dev</c>, which are no files of anyone, a link on Windows, which may lead to another machine, and on macOS the folders the system asks the person's leave for.
/// </para>
/// </remarks>
/// <param name="fileSystem">Looks for the checkouts, and makes the folder for sign-ins.</param>
/// <param name="platform">This machine: its home and how it compares paths.</param>
/// <param name="environment">Reads this process's environment; its own where left out.</param>
/// <param name="clock">Tells a date too new to be told from the next change's; the system's where left out.</param>
public sealed class KeptSignIns(IFileSystem fileSystem, IHostPlatform platform, Func<string, string?>? environment = null, TimeProvider? clock = null)
{
    /// <summary>How many folders down from each folder a checkout is looked for in.</summary>
    private const int Down = 2;

    /// <summary>How old a folder's date is before it tells the next change apart, on every file system there is: FAT keeps two seconds.</summary>
    private static readonly TimeSpan Told = TimeSpan.FromSeconds(3);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>How long which of a folder's folders are checkouts is taken again.</summary>
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(1);

    /// <summary>How long a folder's names are taken again while its date stands.</summary>
    private static readonly TimeSpan Named = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long the slots found in another system's files are taken again whole: a distribution asks the date of each folder of the Windows machine's through its mount, half a
    /// second for some hundred.
    /// </summary>
    private static readonly TimeSpan KeptWhole = TimeSpan.FromSeconds(5);

    /// <summary>What each folder held, by its path.</summary>
    private readonly ConcurrentDictionary<string, Listing> _held = new(StringComparer.Ordinal);

    /// <summary>The searches made, by what each looks for.</summary>
    private readonly ConcurrentDictionary<string, Search> _searches = new(StringComparer.Ordinal);

    /// <summary>Held by the one search the process makes at a time: every other start awaits it, and takes its answer, or what it left known.</summary>
    private readonly SemaphoreSlim _one = new(1, 1);

    private readonly Func<string, string?> _environment = environment ?? Environment.GetEnvironmentVariable;

    /// <summary>Every such place, each once.</summary>
    /// <param name="mainCheckout">The checkout the launch works for, whose own slots its ground names.</param>
    /// <param name="cancellationToken">Stops the search, and the wait for another's.</param>
    public Task<IReadOnlyList<HiddenPlace>> OfAsync(string mainCheckout, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckout);

        var own = Path.TrimEndingDirectorySeparator(Path.GetFullPath(mainCheckout));

        return SearchedAsync(own, TimeSpan.Zero, () =>
        {
            var comparer = PathCase.Guarded(platform.Current);
            var states = States().Distinct(comparer).ToList();
            IReadOnlyList<string> others = [.. Checkouts(own, states, comparer, cancellationToken).Where(checkout => !comparer.Equals(checkout, own))];

            return
            [
                .. states.Select(SignIns).OfType<string>()
                    .Concat(Slots(others, cancellationToken))
                    .Distinct(comparer)
                    .Select(place => new HiddenPlace(place, Directory: true)),
                .. Logins(Records(states), static path => Path.IsPathFullyQualified(path) ? [path] : []).DistinctBy(place => place.Path, comparer),
            ];
        }, cancellationToken);
    }

    /// <summary>
    /// The Claude Code directories the records in <paramref name="states"/> name, and the credential slots that hold anything in the checkouts near <paramref name="folders"/> - each of them, and two folders down - and in those the records in
    /// <paramref name="states"/> name: what a WSL distribution asks of the Windows machine's files, by its own paths to them.
    /// </summary>
    /// <param name="folders">The folders looked through.</param>
    /// <param name="states">The directories this tool keeps its records in.</param>
    /// <param name="here">Every path here of a root a record names, as the system that wrote it spells it.</param>
    /// <param name="cancellationToken">Stops the search, and the wait for another's.</param>
    public Task<IReadOnlyList<HiddenPlace>> SlotsNearAsync(IReadOnlyList<string> folders, IReadOnlyList<string> states, Func<string, IEnumerable<string>> here, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(here);

        return SearchedAsync(
            string.Join('\n', [.. folders, string.Empty, .. states]),
            KeptWhole,
            () =>
            [
                .. Slots([.. Near(folders, [.. states.SelectMany(Repositories).SelectMany(here)], PathCase.Guarded(platform.Current), cancellationToken)], cancellationToken)
                    .Order(StringComparer.Ordinal)
                    .Select(place => new HiddenPlace(place, Directory: true)),
                .. Logins(states, here),
            ],
            cancellationToken);
    }

    /// <summary>
    /// What <paramref name="search"/> finds, made on threads of its own (<see cref="OwnThreads"/>), one search at a time in the process: a start that comes while one for the same
    /// runs awaits the next, which every start that came by then takes, so none is given what was looked at before it came - but for <paramref name="old"/>.
    /// </summary>
    /// <param name="asked">What it looks for: starts that name the same share it.</param>
    /// <param name="old">How old an answer may be when a start comes.</param>
    /// <param name="search">Makes the search.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    private async Task<IReadOnlyList<HiddenPlace>> SearchedAsync(string asked, TimeSpan old, Func<IReadOnlyList<HiddenPlace>> search, CancellationToken cancellationToken)
    {
        var mine = _searches.GetOrAdd(asked, static _ => new Search());
        var begun = Volatile.Read(ref mine.Begun);

        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (mine.Found is { } found && (found.Number > begun || _clock.GetElapsedTime(found.At) < old))
            {
                return found.Places;
            }

            var number = Interlocked.Increment(ref mine.Begun);
            var at = _clock.GetTimestamp();
            var places = await OwnThreads.RunAsync(search).ConfigureAwait(false);
            mine.Found = (number, at, places);

            return places;
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>
    /// Every Claude Code directory the records in <paramref name="states"/> name (<see cref="KeptLogins"/>), each hidden as what it is; one that is not there now is left out, and so is one no
    /// checkout that stands signs in from any more, once no login is left in it: an ordinary folder a slot named by mistake is hidden from nobody for good.
    /// </summary>
    /// <param name="states">The directories this tool keeps its records in.</param>
    /// <param name="here">Every path here of a directory a record names, as the system that wrote it spells it.</param>
    private IEnumerable<HiddenPlace> Logins(IReadOnlyList<string> states, Func<string, IEnumerable<string>> here)
        => states.SelectMany(state => Recorded(state, KeptLogins.Prefix, entries =>
            {
                var logins = entries.Select(entry => (Path: Text(entry, "path"), Checkout: Text(entry, "checkout"))).ToList();
                var newest = logins.Select((login, at) => (login.Checkout, at)).Where(login => login.Checkout is not null).GroupBy(login => login.Checkout!, login => login.at, StringComparer.Ordinal)
                    .ToDictionary(checkout => checkout.Key, checkout => checkout.Last(), StringComparer.Ordinal);

                return logins.SelectMany((login, at) => login is { Path: { } path, Checkout: { } checkout }
                    ? here(path).Select(there => (Path: there, Checkout: checkout, Current: newest[checkout] == at && here(checkout).Any(IsCheckout)))
                    : []);
            }))
            .Where(login => Looked(() => fileSystem.IsDirectory(login.Path, out _), _ => false)
                && (login.Current || KeptLogins.Files.Any(file => fileSystem.StandsAtNameOrUnlooked(Path.Combine(login.Path, file)))))
            .Select(login => new HiddenPlace(Path.TrimEndingDirectorySeparator(login.Path), Directory: true)
            {
                As = login.Current ? $"the Claude Code directory '{login.Checkout}' signs in from" : $"a Claude Code directory '{login.Checkout}' signed in from, whose login is still there",
            });

    /// <summary>Where records are: this tool's directories for its user, and the one a build handed to this machine keeps its own in.</summary>
    private static IReadOnlyList<string> Records(IReadOnlyList<string> states) => UserState.Own is { } own ? [.. states, own] : states;

    /// <summary>The slots of <paramref name="checkouts"/> that hold anything.</summary>
    private IEnumerable<string> Slots(IReadOnlyList<string> checkouts, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> slots = [.. checkouts.SelectMany(HarnessLayout.SecretSlotDirectoriesUnder)];

        return slots.Zip(OwnThreads.Each(slots, Holds, cancellationToken)).Where(slot => slot.Second).Select(slot => slot.First);
    }

    /// <summary>This tool's directory for its user, as the environment gives it and as it is with no variable set.</summary>
    private IEnumerable<string> States()
    {
        foreach (var read in new[] { _environment, name => name == UserState.Variable ? null : _environment(name) })
        {
            string directory;

            try
            {
                directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(UserState.DirectoryOf(read)));
            }
            catch (DirectoryNotFoundException)
            {
                // A process with no home has none; a variable that names no directory is refused by every reader of it.
                continue;
            }

            yield return directory;
        }
    }

    /// <summary>The folder for sign-ins in <paramref name="state"/>, made where it is not there, for no mechanism on Linux hides a folder that comes while the work runs; null where neither stands.</summary>
    private string? SignIns(string state)
    {
        var place = Path.Combine(state, UserState.SignInsDirectoryName);

        // Where this user may make nothing - the tool itself inside an isolation - they keep none.
        return Looked<string?>(
            () =>
            {
                if (!fileSystem.StandsAtNameOrUnlooked(place))
                {
                    fileSystem.CreateDirectory(place);
                }

                return place;
            },
            _ => null);
    }

    /// <summary>Every checkout found, by its root.</summary>
    private HashSet<string> Checkouts(string own, IReadOnlyList<string> states, StringComparer comparer, CancellationToken cancellationToken)
    {
        var temporary = Temporary(comparer);
        var beside = Path.GetDirectoryName(own);
        var (through, alone) = (new List<string>(), new List<string>());

        for (var above = own; above is not null; above = Path.GetDirectoryName(above))
        {
            var inTemporary = !temporary.Contains(above) && temporary.Any(folder => PathContainment.IsBelow(above, folder, PathCase.Compared));
            (temporary.Contains(above) || (inTemporary && above != own && above != beside) ? alone : through).Add(above);
        }

        through.Add(platform.HomeDirectory);
        through.AddRange(fileSystem.LocalDrives());
        alone.AddRange(Records(states).SelectMany(Repositories).Where(Path.IsPathFullyQualified));

        return Near(through, alone, comparer, cancellationToken);
    }

    /// <summary>
    /// Every checkout among <paramref name="through"/>, two folders down from each, and among <paramref name="alone"/>: a level at a time, each folder listed once, and which of
    /// all they hold are checkouts asked together.
    /// </summary>
    private HashSet<string> Near(IReadOnlyList<string> through, IReadOnlyList<string> alone, StringComparer comparer, CancellationToken cancellationToken)
    {
        var passed = Passed(comparer);
        var temporary = Temporary(comparer);
        var found = new HashSet<string>(Among([.. through.Concat(alone).Distinct(comparer)]), comparer);
        var looked = new HashSet<string>(comparer);

        for (var down = 0; down < Down; down++)
        {
            IReadOnlyList<string> folders = [.. through.Where(looked.Add)];
            var listings = folders.Zip(OwnThreads.Each(folders, folder => Below(folder, passed, temporary), cancellationToken)).ToList();
            var checkouts = Among([.. listings.Where(listing => listing.Second.Checkouts is null).SelectMany(listing => listing.Second.Folders)]).ToHashSet(StringComparer.Ordinal);

            foreach (var (folder, listing) in listings)
            {
                var whole = listing.Checkouts is null ? listing with { Checkouts = [.. listing.Folders.Where(checkouts.Contains)] } : listing;
                found.UnionWith(whole.Checkouts!);

                if (listing.Checkouts is null && listing.Tells)
                {
                    _held[folder] = whole;
                }
            }

            through = [.. listings.SelectMany(listing => listing.Second.Folders)];
        }

        return found;

        IEnumerable<string> Among(IReadOnlyList<string> asked) => asked.Zip(OwnThreads.Each(asked, IsCheckout, cancellationToken)).Where(folder => folder.Second).Select(folder => folder.First);
    }

    /// <summary>Whether <paramref name="folder"/> is a checkout; one this user may not look into is none, for the work, run as the same user, looks into it no more.</summary>
    private bool IsCheckout(string folder) => Looked(() => fileSystem.IsDirectory(Path.Combine(folder, HarnessLayout.DirectoryName), out _), _ => false);

    /// <summary>The folders no look goes into.</summary>
    private HashSet<string> Passed(StringComparer comparer)
        => new(
            platform.Current switch
            {
                PlatformId.Linux => ["/proc", "/sys", "/dev"],
                PlatformId.MacOs => [.. new[] { "Desktop", "Documents", "Downloads", "Library", "Movies", "Music", "Pictures" }.Select(name => Path.Combine(platform.HomeDirectory, name)), "/Volumes", "/System", "/dev"],
                _ => [],
            },
            comparer);

    /// <summary>The system's folder for temporary files, as it is named and where it leads.</summary>
    private HashSet<string> Temporary(StringComparer comparer)
    {
        var named = Path.TrimEndingDirectorySeparator(Path.GetFullPath(fileSystem.TemporaryDirectory));

        return new([named, Looked(() => Path.TrimEndingDirectorySeparator(fileSystem.ResolveLinks(named)), _ => named)], comparer);
    }

    /// <summary>
    /// What <paramref name="folder"/> holds, as it was found while its date stands; nothing where this user may not list it, for the work, run as the same user, lists it no
    /// more.
    /// </summary>
    private Listing Below(string folder, HashSet<string> passed, HashSet<string> temporary)
        => Looked(
            () =>
            {
                // The date before the names: a change between the two makes the date found next another.
                var written = fileSystem.DirectoryLastWriteTimeUtc(folder);
                var now = _clock.GetTimestamp();

                if (_held.TryGetValue(folder, out var held) && held.Written == written && _clock.GetElapsedTime(held.Listed, now) < Named)
                {
                    // The names stand while the date does; a folder that became a checkout changed its own date alone.
                    return _clock.GetElapsedTime(held.At, now) < Kept ? held : held with { At = now, Checkouts = null };
                }

                IReadOnlyList<string> below =
                [
                    .. fileSystem.EnumerateDirectories(folder).Where(entry =>
                        Path.GetFileName(entry) is not (HarnessLayout.DirectoryName or ".git" or "node_modules")
                        && !passed.Contains(entry)
                        && !temporary.Contains(entry)
                        && (platform.Current != PlatformId.Windows || Looked(() => !fileSystem.IsLink(entry), _ => false))),
                ];

                return new Listing(written, _clock.GetUtcNow().UtcDateTime - written > Told, now, now, below, Checkouts: null);
            },
            _ => Listing.None);

    /// <summary>The roots this tool's records of the repositories its commands ran in name (<see cref="Space.MachineRepositories"/>), as the system that wrote each spells them.</summary>
    private IReadOnlyList<string> Repositories(string state) => Recorded(state, Space.MachineRepositories.Prefix, entries => entries.Select(entry => Text(entry, "root")).OfType<string>());

    /// <summary>
    /// What <paramref name="told"/> reads of the entries of each of the records in <paramref name="state"/> whose names begin with <paramref name="prefix"/>, whichever machine and whichever
    /// version wrote each; nothing of one that does not read, the others' kept.
    /// </summary>
    private IReadOnlyList<T> Recorded<T>(string state, string prefix, Func<IReadOnlyList<JsonObject>, IEnumerable<T>> told)
        => Looked<IReadOnlyList<T>>(
            () =>
            [
                .. fileSystem.EnumerateFiles(state, recursive: false)
                    .Where(file => Path.GetFileName(file) is var name && name.StartsWith(prefix + "-", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal))
                    .Select(Entries)
                    .SelectMany(told),
            ],
            _ => []);

    /// <summary>The entries of one record; none where it does not read.</summary>
    private IReadOnlyList<JsonObject> Entries(string record)
    {
        try
        {
            return [.. (JsonDepth.ParseNode(Looked(() => fileSystem.ReadAllText(record), _ => "[]")) as JsonArray ?? []).OfType<JsonObject>()];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The text <paramref name="record"/> holds under <paramref name="name"/>; null where it holds none.</summary>
    private static string? Text(JsonObject record, string name) => record[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>
    /// Whether the slot holds anything but this tool's placeholder. One that is there and cannot be listed may; one this user may not even look at holds nothing the work, run as
    /// the same user, could reach.
    /// </summary>
    private bool Holds(string slot)
        => Looked(() => fileSystem.IsDirectory(slot, out _), _ => false)
            && Looked(() => fileSystem.EnumerateNames(slot).Any(name => name != HarnessLayout.GitKeepFileName), unlooked => unlooked is not DirectoryNotFoundException);

    /// <summary>
    /// What <paramref name="look"/> answers; where this user may not look, or nobody can tell where a path leads, what <paramref name="unlooked"/> makes of it: nothing met near
    /// another checkout ends a launch.
    /// </summary>
    internal static T Looked<T>(Func<T> look, Func<Exception, T> unlooked)
    {
        try
        {
            return look();
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return unlooked(ex);
        }
    }

    /// <summary>What a folder held.</summary>
    /// <param name="Written">Its date then.</param>
    /// <param name="Tells">Whether that date was old enough to tell the next change apart.</param>
    /// <param name="Listed">When it was listed.</param>
    /// <param name="At">When which of its folders are checkouts was asked.</param>
    /// <param name="Folders">The folders in it a look goes on through.</param>
    /// <param name="Checkouts">Those of them that are checkouts; null where that is to be asked.</param>
    private sealed record Listing(DateTime Written, bool Tells, long Listed, long At, IReadOnlyList<string> Folders, IReadOnlyList<string>? Checkouts)
    {
        public static Listing None { get; } = new(default, Tells: false, default, default, [], []);
    }

    /// <summary>The searches for one thing.</summary>
    private sealed class Search
    {
        /// <summary>How many were begun.</summary>
        public int Begun;

        /// <summary>What the last one that ended found: which it was, when it began, and the places. Read and set by the one search made at a time.</summary>
        public (int Number, long At, IReadOnlyList<HiddenPlace> Places)? Found { get; set; }
    }
}
