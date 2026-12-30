using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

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
/// changes no date but its own, so it is asked again after <see cref="Kept"/>.
/// </para>
/// <para>
/// A slot is among the places where it holds anything but the placeholder this tool puts there: the trees the work itself stands in are checkouts too, and git, which holds
/// that placeholder, would find it gone from a slot hidden there. One filled later is hidden from the next launch on - and at once on macOS, by how its path ends.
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

    /// <summary>How long what a folder held is taken again.</summary>
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(1);

    /// <summary>What each folder held, by its path.</summary>
    private readonly ConcurrentDictionary<string, Listing> _held = new(StringComparer.Ordinal);

    private readonly Func<string, string?> _environment = environment ?? Environment.GetEnvironmentVariable;

    /// <summary>Every such place, each once.</summary>
    /// <param name="mainCheckout">The checkout the launch works for, whose own slots its ground names.</param>
    public IReadOnlyList<HiddenPlace> Of(string mainCheckout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckout);

        var comparer = PathCase.Guarded(platform.Current);
        var own = Path.TrimEndingDirectorySeparator(Path.GetFullPath(mainCheckout));
        var states = States().Distinct(comparer).ToList();
        IReadOnlyList<string> others = [.. Checkouts(own, states, comparer).Where(checkout => !comparer.Equals(checkout, own))];

        return
        [
            .. states.Select(SignIns).OfType<string>()
                .Concat(Slots(others))
                .Distinct(comparer)
                .Select(place => new HiddenPlace(place, Directory: true)),
        ];
    }

    /// <summary>
    /// The credential slots that hold anything in the checkouts near <paramref name="folders"/> - each of them, and two folders down - and in those the records in
    /// <paramref name="states"/> name: what a WSL distribution asks of the Windows machine's files, by its own paths to them.
    /// </summary>
    /// <param name="folders">The folders looked through.</param>
    /// <param name="states">The directories this tool keeps its records in.</param>
    /// <param name="here">Every path here of a root a record names, as the system that wrote it spells it.</param>
    public IReadOnlyList<string> SlotsNear(IReadOnlyList<string> folders, IReadOnlyList<string> states, Func<string, IEnumerable<string>> here)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(here);

        var comparer = PathCase.Guarded(platform.Current);

        return [.. Slots(Near(folders, [.. states.SelectMany(Recorded).SelectMany(here)], comparer)).Order(StringComparer.Ordinal)];
    }

    /// <summary>The slots of <paramref name="checkouts"/> that hold anything.</summary>
    private IEnumerable<string> Slots(IEnumerable<string> checkouts) => checkouts.SelectMany(HarnessLayout.SecretSlotDirectoriesUnder).AsParallel().AsOrdered().Where(Holds);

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
    private HashSet<string> Checkouts(string own, IReadOnlyList<string> states, StringComparer comparer)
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
        alone.AddRange(states.SelectMany(Recorded).Where(Path.IsPathFullyQualified));

        return Near(through, alone, comparer);
    }

    /// <summary>Every checkout among <paramref name="through"/>, two folders down from each, and among <paramref name="alone"/>.</summary>
    private HashSet<string> Near(IReadOnlyList<string> through, IReadOnlyList<string> alone, StringComparer comparer)
    {
        var passed = Passed(comparer);
        var temporary = Temporary(comparer);
        var found = new HashSet<string>(through.Concat(alone).Distinct(comparer).AsParallel().Where(IsCheckout), comparer);
        var looked = new HashSet<string>(comparer);

        for (var down = 0; down < Down; down++)
        {
            var listings = through.Where(looked.Add).ToList().AsParallel().Select(folder => Below(folder, passed, temporary)).ToList();
            found.UnionWith(listings.SelectMany(listing => listing.Checkouts));
            through = [.. listings.SelectMany(listing => listing.Folders)];
        }

        return found;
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
                var now = _clock.GetUtcNow();

                if (_held.TryGetValue(folder, out var held) && held.Written == written && now - held.At < Kept)
                {
                    return held;
                }

                IReadOnlyList<string> below =
                [
                    .. fileSystem.EnumerateDirectories(folder).Where(entry =>
                        Path.GetFileName(entry) is not (HarnessLayout.DirectoryName or ".git" or "node_modules")
                        && !passed.Contains(entry)
                        && !temporary.Contains(entry)
                        && (platform.Current != PlatformId.Windows || Looked(() => !fileSystem.IsLink(entry), _ => false))),
                ];
                var listing = new Listing(written, now, below, [.. below.AsParallel().Where(IsCheckout)]);

                if (now.UtcDateTime - written > Told)
                {
                    _held[folder] = listing;
                }

                return listing;
            },
            _ => Listing.None);

    /// <summary>The roots this tool's records of the repositories its commands ran in name, whichever version wrote each; none of one that is not there, or does not read, the others' kept.</summary>
    private IReadOnlyList<string> Recorded(string state)
        => Looked<IReadOnlyList<string>>(
            () =>
            [
                .. fileSystem.EnumerateFiles(state, recursive: false)
                    .Where(file => Path.GetFileName(file) is var name && name.StartsWith("repositories-", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal))
                    .SelectMany(Roots),
            ],
            _ => []);

    /// <summary>The roots one record names, as the system that wrote it spells them; none where it does not read.</summary>
    private IReadOnlyList<string> Roots(string record)
    {
        const string Root = "root";

        try
        {
            return
            [
                .. (JsonDepth.ParseNode(Looked(() => fileSystem.ReadAllText(record), _ => "[]")) as JsonArray ?? [])
                    .Select(repository => repository is JsonObject told && told[Root] is JsonValue value && value.TryGetValue<string>(out var root) ? root : null)
                    .OfType<string>(),
            ];
        }
        catch (JsonException)
        {
            return [];
        }
    }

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
    private static T Looked<T>(Func<T> look, Func<Exception, T> unlooked)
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
    /// <param name="At">When it was listed.</param>
    /// <param name="Folders">The folders in it a look goes on through.</param>
    /// <param name="Checkouts">Those of them that are checkouts.</param>
    private sealed record Listing(DateTime Written, DateTimeOffset At, IReadOnlyList<string> Folders, IReadOnlyList<string> Checkouts)
    {
        public static Listing None { get; } = new(default, default, [], []);
    }
}
