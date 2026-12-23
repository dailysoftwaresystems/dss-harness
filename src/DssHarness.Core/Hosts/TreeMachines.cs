using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Hosts;

/// <summary>
/// The one owner of which machine a tree of this system lies on, told by what tells that machine from every other - its
/// system's own identifier (<see cref="IHostPlatform.MachineId"/>: Windows' <c>MachineGuid</c>, a Linux system's
/// <c>machine-id</c>, a Mac's hardware UUID) - never by its name, which a WSL distribution's configuration may give
/// otherwise than Windows does, and Windows itself spells two ways (its NetBIOS name, cut to fifteen characters, and its
/// DNS host name); only where the system gives no identifier does the machine's name stand in for it, said with why
/// (<see cref="MachineIdentity.ByName"/>).
/// </summary>
/// <remarks>
/// A tree a WSL distribution reaches on a place of the Windows machine it runs on, through its mount of that machine's
/// drive (<see cref="WindowsMountTable.PlaceOf"/>), lies on that machine: its identifier is that machine's, as that
/// machine tells it (<see cref="IWindowsHost"/>) - the very one the harness on that machine reads in-process - so one
/// checkout synced from Windows and from its WSL is one tree of one machine, whatever either is named. Any other tree
/// lies on this system's own files, and is told by this system's identity (<see cref="SystemIdentity.Of(IHostPlatform, IFileSystem, WindowsMountTable?)"/>),
/// the one a holder of it records: two distributions, each its own system though they share one <c>machine-id</c>, are two
/// machines to each other's trees, as their files are their own.
/// </remarks>
/// <param name="platform">This system, and its own identifier.</param>
/// <param name="fileSystem">Reads this system's table of mounts.</param>
/// <param name="windows">What the Windows machine a WSL distribution runs on tells of itself.</param>
/// <param name="wsl">What a WSL distribution of this Windows machine tells of itself.</param>
/// <param name="places">What Windows says of where a place is: what each drive letter stands for.</param>
public sealed class TreeMachines(IHostPlatform platform, IFileSystem fileSystem, IWindowsHost windows, IWslHost wsl, IWindowsPlaces places)
{
    private readonly IHostPlatform _platform = platform ?? throw new ArgumentNullException(nameof(platform));
    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly IWindowsHost _windows = windows ?? throw new ArgumentNullException(nameof(windows));
    private readonly IWslHost _wsl = wsl ?? throw new ArgumentNullException(nameof(wsl));
    private readonly IWindowsPlaces _places = places ?? throw new ArgumentNullException(nameof(places));

    /// <summary>
    /// What is mounted here, read once for this process as the record of holds is named once (<see cref="HostCopyHolds"/>):
    /// the table, or why it could not be read, and whether this is a WSL distribution - asked of both
    /// (<see cref="WslKernel.Says(PlatformId, IFileSystem, WindowsMountTable?)"/>). Made on its first ask, and read by every
    /// thread whole: never a part of one read beside a part of another.
    /// </summary>
    private Lazy<(WindowsMountTable? Mounts, string? Unlisted, bool Wsl)>? _mounted;

    /// <summary>
    /// This system's own record of holds (<see cref="RunLock.HostCopiesPathFor"/>), named once for this process - so a machine
    /// told by its name says so once, not on every hold or ask - by every arm that keeps a hold there: <see cref="HostCopyHolds"/>
    /// off WSL, and <see cref="PlaceOf"/>'s own record on WSL. Where it has nowhere to be kept, that is what every later ask meets.
    /// </summary>
    private Lazy<string>? _own;

    /// <summary>
    /// <paramref name="tree"/>, a tree of this system, as a host's copy's marker records it and a sync from it is compared
    /// with one (<see cref="HostCopyRecord.Marked"/>): the tree as this system spells it, the identifier of the machine it lies
    /// on, and its place on the Windows machine it lies on where this system reaches that machine's drive through a mount -
    /// a WSL distribution's tree under <c>/mnt/d</c>, or reached through a link into it, told as the record tells it
    /// (<see cref="HostCopyRecord.WindowsPlaceOf"/>). Where that machine's identifier cannot be told, the tree is recorded as this
    /// system's, with why: a copy that machine marked is then told another machine's, never this tree's. Where this system is
    /// that Windows machine and its <c>MachineGuid</c> cannot be read (<see cref="OwnIdentifier"/>), the tree is recorded under
    /// the machine's name its identifier falls back on, with why - a name its WSL never records for it, so a copy either
    /// marked is told the other's, never one tree's.
    /// </summary>
    /// <param name="tree">The tree, whole, as this system spells it.</param>
    /// <param name="cancellationToken">Stops the ask of the Windows machine.</param>
    /// <exception cref="IOException">The tree's way could not be walked for a reason that says nothing of where it leads.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk the tree's way.</exception>
    /// <exception cref="Results.HarnessException">
    /// This system's identity, which the tree is recorded under, could not be read (<see cref="SystemIdentity.Of(Platform.IHostPlatform, IFileSystem, WindowsMountTable?)"/>): a file
    /// failure the harness met (<see cref="Results.HarnessExit.FileFailed"/>), in its own words, the end of every run.
    /// </exception>
    public async Task<TreeOfMachine> OfAsync(string tree, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        // Only a tree spelt from '/' may lie on a mount of the Windows machine's drive: a system spelling its trees from a
        // drive is that machine itself, and keeps no such table. Its place told by the record's own rule, every link on its
        // way followed, so a tree reached through a link into the mount is that place here as it is in the record.
        var mounts = tree.StartsWith('/') ? WindowsDriveMounts.Table(_fileSystem) : null;
        var place = HostCopyRecord.WindowsPlaceOf(_fileSystem, mounts, tree);
        var own = SystemIdentity.Of(_platform, _fileSystem, mounts);

        if (place is null)
        {
            return new TreeOfMachine(new CopiedFrom(tree, own, null), OwnIdentifier().Why);
        }

        var told = await _windows.TellAsync(cancellationToken).ConfigureAwait(false);

        return told.MachineId is { } machine
            ? new TreeOfMachine(new CopiedFrom(tree, machine, place), null)
            : new TreeOfMachine(new CopiedFrom(tree, own, place), told.Why);
    }

    /// <summary>
    /// Where the holds on hosts' copies are recorded for the user running this process: one file for the machine, which
    /// Windows and every WSL distribution of it read and write alike, so a run or a sync of one system holding a copy holds
    /// it off from the other's. On a WSL distribution - as WSL's own marks of one say (<see cref="WslKernel"/>) - that is the
    /// record the Windows machine keeps, in that user's own directory
    /// there and named by that machine's identifier as it tells them (<see cref="IWindowsHost"/>), reached through the mount
    /// of its drive (<see cref="WindowsMountTable.PathOf"/>); anywhere else, this system's own
    /// (<see cref="RunLock.HostCopiesPathFor"/>), which on Windows is that very file.
    /// </summary>
    /// <param name="output">Says the record is named by the machine's name, where this system's own is.</param>
    /// <exception cref="DirectoryNotFoundException">
    /// It has nowhere to be kept: no directory of this user's own can be named; on Windows, its <c>MachineGuid</c> cannot be
    /// read (<see cref="OwnIdentifier"/>); or, from WSL, what is mounted cannot be read, the Windows machine cannot be asked,
    /// tells no identifier or directory, or keeps that directory on no drive the distribution mounts - said with why, which the lock refuses on
    /// (<see cref="RunLock"/>): a record named otherwise than the other system names it would not hold off the other's.
    /// </exception>
    public string HostCopyHolds(IHarnessOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        var (mounts, unlisted, wsl) = Mounted();

        if (!wsl)
        {
            return OwnIdentifier().Why is { } why
                ? throw new DirectoryNotFoundException($"it is named by this Windows machine's identifier, as its WSL names it, and {why}")
                : Own(output);
        }

        return WindowsRecord(mounts, unlisted);
    }

    /// <summary>
    /// Where the hold on the place of a copy a host keeps on this machine at <paramref name="tree"/> is recorded, and how that
    /// record's system spells the places it holds: in the record of the system whose files the copy lies on, so a process of
    /// either system of the machine holding it meets the other's. A copy on this system's own files is held in this system's
    /// own record - on a WSL distribution its own (<see cref="RunLock.HostCopiesPathFor"/>), never the Windows machine's,
    /// which it is never asked for; anywhere else the record of holds (<see cref="HostCopyHolds"/>). Only a copy reached
    /// through the other system's files is held in that system's record, spelt as that system spells it: from WSL, one on a
    /// mount of the Windows machine's drive (<c>/mnt/d/work/repo</c>, or a link into it) in the record that machine keeps,
    /// as its place there (<see cref="OnWindowsFrom"/>: <c>D:\work\repo</c>, whichever drive letter the mount names it by); from Windows, one in a WSL
    /// distribution's own files (<c>\\wsl$\Ubuntu\home\u\repo</c>, <see cref="WslShares"/>) in the record that distribution
    /// keeps, which it is asked for through <c>wsl.exe</c> (<see cref="IWslHost"/>), as the distribution names the place
    /// (<c>/home/u/repo</c>). A place is told and spelt by where it leads, every link on its way followed, never as asked: the
    /// record's other reader cannot follow this system's links, so <c>D:\link\repo</c> through a junction to <c>D:\work</c>, or
    /// <c>S:\repo</c> by a letter put over it (<see cref="Led"/>), is <c>D:\work\repo</c>, as WSL names it, and a link in a distribution is followed by the distribution
    /// (<see cref="IWslHost.PlaceAsync"/>) - one leading into the other system's files is held in that system's record. One
    /// whose way cannot be walked is never spelt as asked, which the other system's hold would not meet: what stopped the walk
    /// is raised, for the lock to refuse naming the copy (<see cref="RunLock.TryHoldPlaceAsync"/>); letter case is the lock's to compare, which tells no two places apart by it. The one owner of the rule, for every
    /// hold, reading and question of a copy's place.
    /// </summary>
    /// <param name="tree">The copy, or a place in it, whole, as this system spells it.</param>
    /// <param name="output">Says the record is named by the machine's name, where this system's own is.</param>
    /// <exception cref="DirectoryNotFoundException">
    /// The record has nowhere to be kept, said with why: as <see cref="HostCopyHolds"/> says for the Windows machine's record
    /// and this system's own; from WSL, what is mounted does not say whether the tree lies on the Windows machine's files
    /// (<see cref="WindowsMountTable.OnWindows"/>); for a WSL distribution's, the distribution could not be asked, tells
    /// nothing of where the place leads there, keeps no <c>machine-id</c> or names no directory of its user's own.
    /// </exception>
    /// <exception cref="UntoldPathException">A place on the tree's way could not be seen past.</exception>
    /// <exception cref="IOException">The tree's way leads nowhere, or could not be walked.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk the tree's way.</exception>
    public PlaceRecord PlaceOf(string tree, IHarnessOutput output)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentNullException.ThrowIfNull(output);

        var (mounts, unlisted, wsl) = Mounted();

        if (wsl)
        {
            // Whether it lies on the Windows machine's files is told by what is mounted here alone: unread, or not saying what the
            // mount that holds it mounts, it cannot be told - never taken for this distribution's own.
            if (mounts is null)
            {
                throw new DirectoryNotFoundException($"{UntoldSystem}{unlisted}");
            }

            string? OnWindows(string led) => OnWindowsFrom(mounts, led);

            return OnWindows(Led(tree)) is null
                ? new PlaceRecord(Own(output), Led, static place => place)
                : new PlaceRecord(
                    WindowsRecord(mounts, unlisted),
                    place => Led(place) is var led && OnWindows(led) is { } there ? there : led,
                    place => mounts.PathOf(place) ?? place);
        }

        if (_platform.Current != PlatformId.Windows)
        {
            return new PlaceRecord(HostCopyHolds(output), Led, static place => place);
        }

        // Told once for the copy itself, which its record is asked to spell next: each telling may ask the distribution.
        var lies = LiesFromWindows(tree);
        string There(string place) => string.Equals(place, tree, StringComparison.Ordinal) ? lies.Place : LiesFromWindows(place).Place;

        if (lies.Distribution is not { } distribution)
        {
            return new PlaceRecord(HostCopyHolds(output), There, static place => place);
        }

        // Asked once for the process, before any hold is taken there: a record is named when it is first needed.
        var told = _wsl.TellAsync(distribution, CancellationToken.None).GetAwaiter().GetResult();

        if (told is not { MachineId: { } machine, StateDirectory: { } directory })
        {
            throw new DirectoryNotFoundException(told.Why ?? $"the WSL distribution '{distribution}' told nothing of where");
        }

        var record = $"{directory.TrimEnd('/')}/{UserState.MachineFileName(RunLock.HostCopiesPrefix, machine)}";

        return new PlaceRecord(
            WslShares.Beside(lies.Reached, record)
                ?? throw new DirectoryNotFoundException($"the WSL distribution '{distribution}' keeps it at '{record}', which is no whole path there"),
            There,
            place => WslShares.Beside(lies.Reached, place) ?? place);
    }

    /// <summary>What a copy's place whose system this WSL distribution's mounts do not tell is refused by, before why.</summary>
    private const string UntoldSystem = "which system's files it lies on cannot be told: ";

    /// <summary>What a copy's place on the Windows machine is refused by where that machine does not tell which it is, before why.</summary>
    internal const string UntoldPlace = "which place of the Windows machine it is cannot be told: ";

    /// <summary>
    /// The place of the Windows machine <paramref name="led"/> - a path of this WSL distribution, every link on its way
    /// followed - lies on, as that machine tells it (<see cref="Led"/>): the place its mount names
    /// (<see cref="WindowsMountTable.OnWindows"/>), and, where that is spelt by a drive letter that stands for another place
    /// there, as that machine tells its letters (<see cref="WindowsHostTold.Letters"/>), that place, by the one rule
    /// (<see cref="ByWhatLettersStandFor"/>) - its own way walked through this distribution's mount of it. So a copy under a
    /// mount of <c>S:</c>, which <c>subst</c> put over <c>D:\work</c>, is <c>D:\work\...</c>, as Windows holds it.
    /// <see langword="null"/> where the path lies on this distribution's own files.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">
    /// The mounts do not say which place is mounted there; that machine tells nothing of its letters, or of that one; or the
    /// place a letter stands for is on a drive this distribution does not mount, so no link on its way could be followed.
    /// </exception>
    /// <exception cref="UntoldPathException">What the letter stands for, or a place on its way, could not be told.</exception>
    private string? OnWindowsFrom(WindowsMountTable mounts, string led) => PlaceOnWindows(_fileSystem, mounts, led, WindowsTold);

    /// <summary>The rule of <see cref="OnWindowsFrom"/>, for whoever has asked that machine already: the isolation, which tells what each mount opens by it.</summary>
    /// <param name="fileSystem">Follows the links.</param>
    /// <param name="mounts">What is mounted here.</param>
    /// <param name="led">The path, whole, every link on its way followed.</param>
    /// <param name="windows">What that machine told of itself, asked only where a drive letter is read.</param>
    /// <exception cref="DirectoryNotFoundException">As <see cref="OnWindowsFrom"/> says.</exception>
    /// <exception cref="UntoldPathException">As <see cref="OnWindowsFrom"/> says.</exception>
    internal static string? PlaceOnWindows(IFileSystem fileSystem, WindowsMountTable mounts, string led, Func<WindowsHostTold> windows)
        => Lies(fileSystem, mounts, led) is { } there ? ByToldLetters(fileSystem, mounts, there, windows) : null;

    /// <summary>
    /// What the Windows machine tells of itself, for a question no token reaches: the lock's of a record it names, asked once
    /// for the process (<see cref="IWindowsHost"/>) - before it by <see cref="AskedAsync"/>, with a token, wherever one is taken.
    /// </summary>
    private WindowsHostTold WindowsTold() => _windows.TellAsync(CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>
    /// Asks the other system of the machine, once for the process, what naming a record of holds will ask of it
    /// (<see cref="HostCopyHolds"/>, <see cref="PlaceOf"/>), so a stop ends the wait: from WSL the Windows machine, for the
    /// record it keeps; from Windows the distribution whose files <paramref name="place"/> names. Nothing where neither is asked.
    /// </summary>
    /// <param name="place">The place of a copy kept here whose hold is asked; null for the record of holds on hosts' copies.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    public async Task AskedAsync(string? place, CancellationToken cancellationToken)
    {
        var (mounts, _, wsl) = Mounted();

        if (wsl)
        {
            // A copy on this distribution's own files is held in its own record: that machine is not asked of it.
            if (mounts is not null && (place is null || LiesOnWindows(mounts, place)))
            {
                _ = await _windows.TellAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        else if (_platform.Current == PlatformId.Windows && place is not null && WslShares.DistributionOf(place) is { } distribution)
        {
            _ = await _wsl.TellAsync(distribution, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Whether <paramref name="place"/> may lie on the Windows machine's files; not where its way cannot be walked, which whoever holds it raises.</summary>
    private bool LiesOnWindows(WindowsMountTable mounts, string place)
    {
        try
        {
            return mounts.OnWindows(PathContainment.PlaceOrSpelling(_fileSystem, place).Text) is not null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// The place of the Windows machine a path of this WSL distribution, every link on its way followed, lies on as its mount
    /// names it, by its long names (<see cref="ByLongNames"/>); null for the distribution's own.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">The mounts do not say which place is mounted there, or its long names.</exception>
    /// <exception cref="UntoldPathException">A name on the way to what is mounted could not be told.</exception>
    private static string? Lies(IFileSystem fileSystem, WindowsMountTable mounts, string path)
        => mounts.OnWindows(path) is not { } lies ? null
            : lies.Place is not { } place ? throw new DirectoryNotFoundException($"{UntoldSystem}{lies.Why}")
            : mounts.IsMountedByAShortName(path) ? ByLongNames(fileSystem, mounts, place)
            : place;

    /// <summary>
    /// <paramref name="place"/>, a place of the Windows machine under a mount that names it by a name that may be a short one -
    /// <c>C:\Users\LONGUS~1\work</c> - by its long names, as that machine holds it: walked through a mount that holds the
    /// place by none, where the walk reads each such name as its directory lists it (<see cref="HeldDirectory.KeptNameOf"/>).
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">No such mount reaches it, so whether it is another place's short spelling cannot be told.</exception>
    /// <exception cref="UntoldPathException">A name on its way could not be told.</exception>
    private static string ByLongNames(IFileSystem fileSystem, WindowsMountTable mounts, string place)
        => mounts.PathOf(place, byLongNames: true) is { } reached
            && PathContainment.PlaceOf(fileSystem, reached) is var at
            && !mounts.IsMountedByAShortName(at)
            && mounts.PlaceOf(at) is { } told
                ? told
                : throw new DirectoryNotFoundException($"{UntoldPlace}it is '{place}' there, a name of which may be a short one, and no mount of its drive here tells its long name");

    /// <summary>
    /// <paramref name="there"/>, a place of the Windows machine this WSL distribution runs on, every link on its way followed,
    /// with each drive letter read as that machine tells its letters (<see cref="OnWindowsFrom"/>).
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">As <see cref="OnWindowsFrom"/> says of a letter.</exception>
    /// <exception cref="UntoldPathException">What the letter stands for, or a place on its way, could not be told.</exception>
    private static string ByToldLetters(IFileSystem fileSystem, WindowsMountTable mounts, string there, Func<WindowsHostTold> windows)
    {
        return PlatformPaths.NamesADrive(there) ? ByWhatLettersStandFor(there, Letters(there), Walked) : there;

        string Walked(string place)
        {
            if (mounts.PathOf(place) is not { } reached)
            {
                // A share is its server's to walk; the way of a place on a drive is walked here or not at all.
                return PlatformPaths.NamesAShare(place)
                    ? place
                    : throw new DirectoryNotFoundException($"{UntoldPlace}a drive letter stands for '{place}' there, on no drive this distribution mounts, so no link on its way can be followed");
            }

            var at = PathContainment.PlaceOf(fileSystem, reached);
            var led = Lies(fileSystem, mounts, at) ?? throw new DirectoryNotFoundException($"{UntoldPlace}a drive letter stands for '{place}' there, which leads to '{at}' here, on this distribution's own files");

            _ = PlatformPaths.NamesADrive(led) ? Letters(led) : null;
            return led;
        }

        // Asked once for the process (IWindowsHost): every letter of that machine at once.
        IDriveLetters Letters(string place)
        {
            var told = windows();
            var letters = told.Letters
                ?? throw new DirectoryNotFoundException($"{UntoldPlace}{told.LettersWhy ?? told.Why ?? "that machine told nothing of what its drive letters stand for"}");

            return letters.DosDevice(place[..2]) is null
                ? throw new DirectoryNotFoundException($"{UntoldPlace}it is '{place}' there, and that machine names nothing the drive letter {place[..2]} stands for")
                : letters;
        }
    }

    /// <summary>
    /// <paramref name="place"/>, a place of a Windows machine as Windows spells it, every link on its way followed, spelt by
    /// what its drive letter stands for - of this machine's letters on Windows, and on a WSL distribution of those its Windows
    /// machine tells - by the rule a hold of it is spelt by (<see cref="ByWhatLettersStandFor"/>), so the record of hosts'
    /// copies tells one checkout spelt by two letters one tree (<see cref="HostCopyRecord.KeyOf"/>). As it is given where that
    /// cannot be told: two spellings then stay two trees there, which refuses a copy and never takes another's.
    /// </summary>
    /// <param name="place">The place, whole.</param>
    /// <exception cref="IOException">Its way could not be walked for a reason that says nothing of where it leads.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk its way.</exception>
    public string ByItsLetter(string place)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(place);

        if (!PlatformPaths.NamesADrive(place))
        {
            return place;
        }

        try
        {
            return _platform.Current == PlatformId.Windows ? ByWhatLettersStandFor(place, _places, followed => PathContainment.PlaceOf(_fileSystem, followed))
                : Mounted() is { Wsl: true, Mounts: { } mounts }
                    ? ByToldLetters(
                        _fileSystem,
                        mounts,
                        WindowsNames.HoldsAShortName(place) && mounts.PathOf(place) is { } reached && mounts.IsMountedByAShortName(reached) ? ByLongNames(_fileSystem, mounts, place) : place,
                        WindowsTold)
                : place;
        }
        catch (UntoldPathException)
        {
            return place;
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException || KnownCauses.LeadsNowhere(ex))
        {
            return place;
        }
    }

    /// <summary>
    /// Where <paramref name="place"/>, whole, leads on this system's files, every link on its way followed
    /// (<see cref="PathContainment.PlaceOf"/>), and on Windows every drive letter that stands for another place read as that
    /// place (<see cref="SpeltPath.FromWhatItsLetterStandsFor"/>) - so <c>S:\repo</c>, where <c>subst</c> put <c>S:</c> over
    /// <c>D:\work</c>, is <c>D:\work\repo</c>, and one by a letter mapped to a share is that share's (<see cref="ByWhatLettersStandFor"/>); one that is no whole path
    /// of this system, whose way is not here to walk, as spelt. The one owner of a place's spelling for the hold of a copy's
    /// place (<see cref="PlaceOf"/>) and for the run lock's key of a tree (<see cref="RunLock.Key"/>), so either meets what
    /// holds the other's spelling.
    /// </summary>
    /// <param name="place">The place, as this system spells it.</param>
    /// <exception cref="UntoldPathException">A place on its way could not be seen past, or what its drive letter stands for could not be told.</exception>
    /// <exception cref="IOException">Its way leads nowhere, or could not be walked.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk its way.</exception>
    public string Led(string place)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(place);

        if (!System.IO.Path.IsPathFullyQualified(place))
        {
            return place;
        }

        return ByWhatLettersStandFor(PathContainment.PlaceOf(_fileSystem, place), _places, followed => PathContainment.PlaceOf(_fileSystem, followed));
    }

    /// <summary>
    /// <paramref name="led"/>, a place of a Windows machine, every link on its way followed, with each drive letter that stands
    /// for another place read as that place (<see cref="SpeltPath.FromWhatItsLetterStandsFor"/>) and the way to it walked in
    /// turn, for a letter may stand for a place reached through a link, and a link lead to a place by such a letter. Where the
    /// way to the place a letter stands for cannot be walked - this user may not open a directory above it, which Windows let
    /// the letter pass - the place is the one the letter was told to stand for, and the names below it, their links followed
    /// already, as they are: the letter opens it, so where it is is told. The one reading of a letter for both systems of a
    /// machine: Windows of its own, and its WSL of the letters it mounts.
    /// </summary>
    /// <param name="led">The place, as Windows spells it.</param>
    /// <param name="letters">What each letter of that machine is linked to.</param>
    /// <param name="walked">Where a place of that machine leads, every link on its way followed, as Windows spells it.</param>
    /// <exception cref="UntoldPathException">
    /// What a letter stands for could not be told, or leads back to the letter; or a place below the one it stands for could not be seen past.
    /// </exception>
    private static string ByWhatLettersStandFor(string led, IDriveLetters letters, Func<string, string> walked)
    {
        var followed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (SpeltPath.FromWhatItsLetterStandsFor(led, letters) is { } place)
        {
            var letter = led[..2];

            // Every link below the letter is followed before it is read, so one met again is on the way to what it stands for.
            if (!followed.Add(letter))
            {
                throw new UntoldPathException(led, letter, "stands for a place whose way leads back to it");
            }

            try
            {
                led = walked(place);
            }
            catch (UntoldPathException)
            {
                if (SpeltPath.StandsFor(letter, letters) is { } root && IsUnwalked(root))
                {
                    return place;
                }

                throw;
            }
        }

        return led;

        bool IsUnwalked(string root)
        {
            try
            {
                _ = walked(root);
                return false;
            }
            catch (UntoldPathException)
            {
                return true;
            }
        }
    }

    /// <summary>
    /// Whose files <paramref name="place"/>, as this Windows machine spells it, lies on once every link on its way is followed,
    /// and how that system spells it there: a WSL distribution's, named in its share, or by a drive letter mapped to it, or led into it by a link here, as the
    /// distribution tells where the place leads; else this machine's, whether it is named here or a link in a distribution
    /// leads back to a drive of this machine.
    /// </summary>
    /// <returns>The distribution, or null for this machine; the place as its system spells it; and as Windows reaches it.</returns>
    /// <exception cref="DirectoryNotFoundException">The distribution did not tell where the place leads there.</exception>
    private (string? Distribution, string Place, string Reached) LiesFromWindows(string place)
    {
        // A place named in a distribution's files, by its share or by a letter mapped to it, is the distribution's to walk, never
        // this system's through the share.
        var named = SpeltPath.FromWhatItsLetterStandsFor(place, _places) is { } mapped && WslShares.DistributionOf(mapped) is not null ? mapped : place;
        var reached = WslShares.DistributionOf(named) is null ? Led(place) : named;

        if (WslShares.DistributionOf(reached) is not { } distribution)
        {
            return (null, reached, reached);
        }

        var told = _wsl.PlaceAsync(distribution, WslShares.InDistribution(reached, distribution)!, CancellationToken.None).GetAwaiter().GetResult();

        if (told.Place is not { } there)
        {
            throw new DirectoryNotFoundException(told.Why ?? $"the WSL distribution '{distribution}' told nothing of where '{reached}' leads");
        }

        return told.OnWindows is { } windows
            ? (null, Led(windows), windows)
            : (distribution, there, reached);
    }

    /// <summary>What is mounted here, read once for this process (<see cref="_mounted"/>).</summary>
    private (WindowsMountTable? Mounts, string? Unlisted, bool Wsl) Mounted()
        => LazyInitializer.EnsureInitialized(ref _mounted, () => new(() =>
        {
            var (listed, unlisted) = WindowsDriveMounts.Listed(_fileSystem);
            var mounts = listed is null ? null : WindowsMountTable.Read(listed);

            return (mounts, unlisted, WslKernel.Says(_platform.Current, _fileSystem, mounts));
        })).Value;

    /// <summary>This system's own record of holds, named once for this process (<see cref="_own"/>).</summary>
    /// <param name="output">Says the record is named by the machine's name, where it is - the once it is named.</param>
    /// <exception cref="DirectoryNotFoundException">No directory of this user's own could be named.</exception>
    private string Own(IHarnessOutput output)
        => LazyInitializer.EnsureInitialized(ref _own, () => new(() => RunLock.HostCopiesPathFor(_platform, output))).Value;

    /// <summary>
    /// The record of holds the Windows machine a WSL distribution runs on keeps, reached through the distribution's mount of
    /// its drive (<see cref="HostCopyHolds"/>).
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">As <see cref="HostCopyHolds"/> says.</exception>
    private string WindowsRecord(WindowsMountTable? mounts, string? unlisted)
    {
        // A WSL distribution whose mounts cannot be read cannot reach the Windows machine's record, and keeps none of its own.
        if (mounts is null)
        {
            throw new DirectoryNotFoundException($"the Windows machine this WSL distribution runs on keeps it, and {unlisted}");
        }

        // Asked once for the process, before any lock is taken: a lock's record is named when it is first needed.
        var told = WindowsTold();

        if (told is not { MachineId: { } machine, StateDirectory: { } directory })
        {
            throw new DirectoryNotFoundException(
                $"the Windows machine this WSL distribution runs on keeps it, and {told.Why ?? "it told nothing of where"}");
        }

        var place = PlatformPaths.WindowsPlaceBelow(directory, [UserState.MachineFileName(RunLock.HostCopiesPrefix, machine)]);

        return mounts.PathOf(place)
            ?? throw new DirectoryNotFoundException(
                $"the Windows machine this WSL distribution runs on keeps it at '{place}', on no drive the distribution mounts");
    }

    /// <summary>
    /// This system's own identifier as another system of the machine reads it: on Windows - whose WSL names the record of
    /// holds and a tree's machine by Windows' <c>MachineGuid</c>, asked through its interop (<see cref="IWindowsHost"/>) - that
    /// identifier, and why where it cannot be read: the machine's name it then falls back on (<see cref="MachineIdentity.ByName"/>)
    /// is refused as the record of holds' name, which would name one record two ways, and recorded in a tree's marker with
    /// why (<see cref="OfAsync"/>); anywhere else this system's own, whatever
    /// told it, since no other system reads its records. The one name rule of the record and the marker on this side, as
    /// the interop's answer is on WSL's.
    /// </summary>
    private (string Id, string? Why) OwnIdentifier()
    {
        var own = _platform.MachineId;

        return own.ByName is { } byName && _platform.Current == PlatformId.Windows
            ? (own.Id, $"its MachineGuid cannot be read: {byName}")
            : (own.Id, null);
    }
}

/// <summary>A tree of this system as a host's copy's marker records it, and what told it (<see cref="TreeMachines.OfAsync"/>).</summary>
/// <param name="Tree">The tree, the identifier of the machine it lies on, and its place on the Windows machine where it has one.</param>
/// <param name="MachineUntold">
/// Why the identifier of the Windows machine the tree lies on could not be told, so that the tree is recorded as this
/// system's; <see langword="null"/> where it was told, or the tree lies on this system's own files.
/// </param>
public sealed record TreeOfMachine(CopiedFrom Tree, string? MachineUntold);
