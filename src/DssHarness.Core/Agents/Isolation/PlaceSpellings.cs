using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// The spellings a place the isolation hides is held by, read by the one owner of what a place really opens
/// (<see cref="WindowsMountReach.Opened"/>), so a hidden place and what a mount mounts are compared as the same reading: the
/// place the system opens, by its long names, from each place its volume is mounted at - a drive's root or an NTFS folder
/// mount point, as the system lists them (<see cref="IWindowsPlaces.VolumeOf"/>) - and, from each, for every name of it
/// with a short 8.3 form of its own (<see cref="IWindowsPlaces.NamesOf"/>), the long names before it then that short one,
/// hidden whole. So k names with short forms give k + 1 spellings from each mount point, each name asked once from each:
/// any spelling by short names passes through its first short name, which one of them hides whole. It hides more only
/// through short spellings - all a short name holds - never through the long one. A place in a WSL distribution's files is
/// spelt by both names Windows serves them under (<see cref="WslShares.ByTheOtherName"/>), and has no short names.
/// </summary>
/// <param name="fileSystem">This machine's files, which open a place as the system opens it.</param>
/// <param name="windows">What Windows says of where a place really is.</param>
public sealed class PlaceSpellings(IFileSystem fileSystem, IWindowsPlaces windows)
{
    /// <summary>What lets the spellings of a hidden place be told, as a refusal over one whose cannot says it.</summary>
    public const string Remedy = "keep it where this account may open and list every folder on its way, through drive letters and shares this machine can tell";

    /// <summary>
    /// The spellings of each of <paramref name="places"/>, in order, each once; the first of them whose spellings cannot all
    /// be told, with every spelling told of each such place and the place as it was given.
    /// </summary>
    /// <param name="places">The places the isolation hides.</param>
    public HiddenSpelt All(IEnumerable<IsolatedPath> places)
    {
        ArgumentNullException.ThrowIfNull(places);

        var spelt = new List<IsolatedPath>();
        UnplacedPlace? untold = null;

        foreach (var place in places)
        {
            var one = Of(place);

            spelt.AddRange(one.Places);
            untold ??= one.Untold;
        }

        return untold is null ? HiddenSpelt.Of([.. spelt.Distinct()]) : HiddenSpelt.Not([.. spelt.Distinct()], untold);
    }

    /// <summary>
    /// The spellings of <paramref name="place"/>, the long one from where it was asked first; where what it opens, a name's
    /// short form, or where a link on its way leads cannot be told, every spelling told so far and the place as it was
    /// given, with why.
    /// </summary>
    /// <param name="place">The place, whole.</param>
    public HiddenSpelt Of(IsolatedPath place)
    {
        ArgumentNullException.ThrowIfNull(place);

        var (opened, missing) = WindowsMountReach.Opening(place.Path, fileSystem, windows);

        if (opened.Place is not { } at)
        {
            // Links that lead round open nothing, for this process as for any other: the place is where its name is, and where
            // the link that leads back is, until one of them is put right.
            if (Linked(place.Path) is { Round: true, Told.Place: { } link })
            {
                return HiddenSpelt.Of([.. new[] { place, place with { Path = link } }.Distinct()]);
            }

            return Untold([place], place, $"where the hidden place '{place.Path}' is cannot be told: {opened.Why}");
        }

        var spelt = new List<IsolatedPath>();

        foreach (var point in MountPoints(at).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            spelt.Add(place with { Path = point });

            if (WslShares.ByTheOtherName(point) is { } other)
            {
                spelt.Add(place with { Path = other });
                continue;
            }

            if (Rooted(point) is not { } root)
            {
                continue;
            }

            var head = root.TrimEnd('\\');

            foreach (var name in point[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
            {
                var there = $@"{head}\{name}";
                var names = windows.NamesOf(there);

                if (names.Why is { } why)
                {
                    return Untold(spelt, place, $"the short name of '{there}', on the way to the hidden place '{place.Path}', cannot be told: {why}");
                }

                if (names.Short is { } shortName)
                {
                    spelt.Add(new IsolatedPath($@"{head}\{shortName}", Directory: true));
                }

                head = there;
            }
        }

        // A place of this machine's that the system says is not there is opened as the nearest directory above it that is: a
        // link at it, or on its way, that leads where nothing is yet opens nothing, so where its text leads is held too, for
        // the place made there is it. Where a link's text cannot be read, where the place is cannot be told: it is untold,
        // and refused by whoever would hide it. A share's place - another machine's, or a distribution's files - is asked
        // nothing more. What is opened is whole by its own text (WindowsMountReach.Opening), and asked of the files given,
        // never by this process's own reading of a path.
        if (missing && !at.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var linked = Linked(at);

            if (linked.Told.Place is not { } leads)
            {
                return Untold(spelt, place, $"where the hidden place '{place.Path}' is cannot be told: {linked.Told.Why}");
            }

            spelt.Add(place with { Path = leads });
        }

        return HiddenSpelt.Of([.. spelt.Distinct()]);
    }

    /// <summary>
    /// <paramref name="place"/>, whose spellings cannot all be told for <paramref name="why"/>: held by every one
    /// <paramref name="told"/> so far and as it was given, and untold, in words that name it (<see cref="HiddenSpelt.Untold"/>).
    /// </summary>
    private static HiddenSpelt Untold(IReadOnlyList<IsolatedPath> told, IsolatedPath place, string why)
        => HiddenSpelt.Not([.. told.Append(place).Distinct()], new UnplacedPlace(place.Path, why, Remedy));

    /// <summary>
    /// Where the links on <paramref name="path"/>'s way lead, by what each says (<see cref="IFileSystem.ResolveLinks(string)"/>);
    /// why, where that cannot be read, or leads past a place the walk cannot see past (<see cref="UntoldPathException"/>),
    /// naming it: either way where the place is is untold, which whoever would hide it refuses. Where they lead round, the link
    /// they lead back to (<see cref="LinkCycleException.Step"/>).
    /// </summary>
    private (WindowsTold Told, bool Round) Linked(string path)
    {
        try
        {
            return (WindowsTold.Of(fileSystem.ResolveLinks(path)), false);
        }
        catch (LinkCycleException ex)
        {
            return (WindowsTold.Of(ex.Step), true);
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return (WindowsTold.Not($"where the links on the way to '{path}' lead could not be read: {ex.Message.TrimEnd().TrimEnd('.')}"), false);
        }
    }

    /// <summary>
    /// <paramref name="spelling"/> from each place its volume is mounted at, itself first: the system lists them, and a path is
    /// read through the one it names (<see cref="IWindowsPlaces.VolumeOf"/>). Itself alone where it is no drive's, or the
    /// system cannot say.
    /// </summary>
    private IEnumerable<string> MountPoints(string spelling)
    {
        yield return spelling;

        if (!PlatformPaths.NamesADrive(spelling) || windows.VolumeOf(spelling) is not { } volume)
        {
            yield break;
        }

        var through = volume.MountPoint.TrimEnd('\\');

        if (!string.Equals(spelling.TrimEnd('\\'), through, StringComparison.OrdinalIgnoreCase)
            && !(spelling.Length > through.Length && spelling[through.Length] == '\\' && spelling.StartsWith(through, StringComparison.OrdinalIgnoreCase)))
        {
            yield break;
        }

        foreach (var point in volume.MountPoints)
        {
            yield return spelling.Length > through.Length + 1 ? point.TrimEnd('\\') + spelling[through.Length..] : point;
        }
    }

    /// <summary>The root of <paramref name="spelling"/> where it is a drive's or a share's, as Windows reads one; null else.</summary>
    private static string? Rooted(string spelling)
        => PlatformPaths.WindowsRoot(spelling) is { } root
            && ((PlatformPaths.NamesADrive(spelling) && root.Length == 3) || (PlatformPaths.NamesAShare(spelling) && root.Length > 2))
            ? root
            : null;
}

/// <summary>
/// The spellings of places the isolation hides (<see cref="PlaceSpellings"/>), and the first of them whose spellings cannot
/// all be told: each such place is held by every spelling told of it and as it was given, and is untold
/// (<see cref="Untold"/>), which the isolation refuses wherever it would hide it - at its start, so every launch and
/// execution, and for every pull (<see cref="AgentIsolation"/>).
/// </summary>
public sealed record HiddenSpelt
{
    private HiddenSpelt(IReadOnlyList<IsolatedPath> places, UnplacedPlace? untold)
    {
        Places = places;
        Untold = untold;
    }

    /// <summary>The spellings told, and each place whose spellings cannot all be, as it was given.</summary>
    public IReadOnlyList<IsolatedPath> Places { get; }

    /// <summary>
    /// The first place whose spellings cannot all be told, as it was given, with why and what to do
    /// (<see cref="PlaceSpellings.Remedy"/>); null where every one's are.
    /// </summary>
    public UnplacedPlace? Untold { get; }

    /// <summary>The spellings <paramref name="places"/>, every one told.</summary>
    /// <param name="places">The spellings.</param>
    public static HiddenSpelt Of(IReadOnlyList<IsolatedPath> places)
    {
        ArgumentNullException.ThrowIfNull(places);

        return new HiddenSpelt(places, null);
    }

    /// <summary><paramref name="places"/>, the spellings of <paramref name="untold"/> not all among them.</summary>
    /// <param name="places">The spellings told, and each place whose are not all, as given.</param>
    /// <param name="untold">The first place whose spellings cannot all be told.</param>
    public static HiddenSpelt Not(IReadOnlyList<IsolatedPath> places, UnplacedPlace untold)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(untold);

        return new HiddenSpelt(places, untold);
    }
}
