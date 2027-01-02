using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// The machines that hold what the last commands left of one leg's work in one tree, each as its host is spelt here: one
/// record of <see cref="LegMachines"/>.
/// </summary>
/// <param name="Tree">The tree the leg acts on, as this machine spells it.</param>
/// <param name="Variant">The leg's variant, by its directory's name.</param>
/// <param name="Built">Each machine a build of it was begun on and not cleaned since, the newest last.</param>
/// <param name="Synced">The machine its tree was last put on, or last worked in; null where no command did either.</param>
public sealed record LegHome(string Tree, string Variant, IReadOnlyList<string> Built, string? Synced)
{
    /// <summary>The machine that holds the newest build; null where none does.</summary>
    [JsonIgnore]
    public string? NewestBuilt => Built.Count > 0 ? Built[^1] : null;
}

/// <summary>How long a leg's work took on one machine: one record of <see cref="LegMachines"/>.</summary>
/// <param name="Repository">The repository, as its main checkout is spelt here.</param>
/// <param name="Command">The command, and what work of it each leg runs where the command alone does not tell it.</param>
/// <param name="Leg">The leg.</param>
/// <param name="Host">The machine, as its host is spelt here.</param>
/// <param name="Ran">Its newest <see cref="LegMachines.Kept"/> runs of each kind that passed, in the order they ended.</param>
public sealed record LegTimes(string Repository, string Command, string Leg, string Host, IReadOnlyList<LegRan> Ran);

/// <summary>One run of a leg that passed.</summary>
/// <param name="EndedUtc">When it ended.</param>
/// <param name="Seconds">How long it took, without what it waited to be let start.</param>
/// <param name="Cold">Whether it built where no build of its variant was.</param>
public sealed record LegRan(DateTimeOffset EndedUtc, double Seconds, bool Cold);

/// <summary>
/// What this machine remembers of the machines its legs ran on, for the legs that name none: which one holds what the last
/// commands left of a leg's work in a tree (<see cref="LegHome"/>), so that a command that uses it goes there, and how long
/// each leg's work took on each (<see cref="LegTimes"/>), so that a leg goes where it ends first. Kept by the machine that
/// places the legs, whichever ran them, one small file a name beside the dispatch queue's records, read whole at one look.
/// </summary>
/// <remarks>
/// A record of the times that cannot be read or written is said, and nothing is known by it: a time orders the machines and
/// refuses no leg. One of the homes that cannot be read is raised, for a leg placed past it could test an old build.
/// </remarks>
/// <param name="fileSystem">Reads and writes the records.</param>
/// <param name="output">Says a record of the times that could not be read or written.</param>
/// <param name="directory">The directory the records are kept in, asked as the first is.</param>
public sealed class LegMachines(IFileSystem fileSystem, IHarnessOutput output, Func<string> directory)
{
    /// <summary>How many of the newest runs of each kind - cold, and not - a leg's time on a machine is the median of.</summary>
    public const int Kept = 10;

    /// <summary>The name its lines are written under.</summary>
    private const string Speaker = "legs";

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;
    private readonly Lazy<string> _directory = new(directory);

    /// <summary>Where the records are kept: beside the slots' record <paramref name="slots"/>.</summary>
    /// <param name="slots">The slots' record.</param>
    public static string PathFor(string slots) => Path.ChangeExtension(slots, ".legs");

    /// <summary>Which machines hold what was left of <paramref name="variant"/> in <paramref name="tree"/>; null where nothing was kept of it.</summary>
    /// <param name="tree">The tree.</param>
    /// <param name="variant">The variant, by its directory's name.</param>
    /// <exception cref="HarnessException">The record could not be read.</exception>
    public LegHome? HomeOf(string tree, string variant)
        => MachineWideFile.Read<LegHome>(
            _fileSystem,
            HomePath(tree, variant),
            why => HomeUnread(tree, variant, why),
            "Remove that file: the next build of the leg writes it again.") is { } home && Names(home, tree, variant)
            ? home
            : null;

    /// <summary>
    /// Keeps that a command put <paramref name="tree"/> on <paramref name="host"/>, or works in it there - and, where
    /// <paramref name="builds"/>, that it begins a build there. Kept before that work, never after it: a build that then fails
    /// leaves the one before it older than the tree, and no command may take it for the newest.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="variant">The variant, by its directory's name.</param>
    /// <param name="host">The machine.</param>
    /// <param name="builds">Whether a build begins there.</param>
    /// <exception cref="HarnessException">The record could not be read or written.</exception>
    public void Left(string tree, string variant, string host, bool builds)
        => ChangeHome(tree, variant, home => home with
        {
            Synced = host,
            Built = builds ? [.. home.Built.Where(built => built != host), host] : home.Built,
        });

    /// <summary>Keeps that no build of <paramref name="variant"/> is left in <paramref name="tree"/> on <paramref name="host"/>.</summary>
    /// <param name="tree">The tree.</param>
    /// <param name="variant">The variant, by its directory's name.</param>
    /// <param name="host">The machine.</param>
    /// <exception cref="HarnessException">The record could not be read or written.</exception>
    public void Cleaned(string tree, string variant, string host)
        => ChangeHome(tree, variant, home => home with { Built = [.. home.Built.Where(built => built != host)] });

    /// <summary>
    /// What <paramref name="leg"/>'s work took on <paramref name="host"/>, in minutes, <paramref name="cold"/> or not: the
    /// median of its newest runs of that kind there, or null where none is kept.
    /// </summary>
    /// <param name="repository">The repository, as its main checkout is spelt here.</param>
    /// <param name="command">The command, with what work of it the leg runs.</param>
    /// <param name="leg">The leg.</param>
    /// <param name="host">The machine.</param>
    /// <param name="cold">Whether it builds where no build of its variant is.</param>
    public double? MinutesOf(string repository, string command, string leg, string host, bool cold)
    {
        var key = new LegTimes(repository, command, leg, host, []);
        var path = TimesPath(key);

        if (!MachineWideFile.TryRead<LegTimes>(_fileSystem, path, out var times, out var unread))
        {
            _output.Warn(Speaker, $"The record of how long leg '{leg}' took on {host}, '{path}', could not be read: {ReportText.Sentence(unread.Message)} It is placed as though it never ran there.");
            return null;
        }

        var ran = times is not null && Names(times, key) ? times.Ran.Where(run => run.Cold == cold).ToList() : [];

        return ran.Count > 0 ? LedgerReport.Median(ran.Select(run => TimeSpan.FromSeconds(run.Seconds))).TotalMinutes : null;
    }

    /// <summary>Keeps that <paramref name="leg"/>'s work passed on <paramref name="host"/> after <paramref name="took"/>.</summary>
    /// <param name="repository">The repository, as its main checkout is spelt here.</param>
    /// <param name="command">The command, with what work of it the leg ran.</param>
    /// <param name="leg">The leg.</param>
    /// <param name="host">The machine.</param>
    /// <param name="cold">Whether it built where no build of its variant was.</param>
    /// <param name="took">How long it took, without what it waited to be let start.</param>
    /// <param name="endedUtc">When it ended.</param>
    public void Ran(string repository, string command, string leg, string host, bool cold, TimeSpan took, DateTimeOffset endedUtc)
    {
        var key = new LegTimes(repository, command, leg, host, []);
        var path = TimesPath(key);

        try
        {
            MachineWideFile.Keep<LegTimes>(
                _fileSystem,
                path,
                $"The record of how long leg '{leg}' took on {host} '{path}'",
                "It is next placed by the runs kept before.",
                kept =>
                {
                    var ran = (kept is not null && Names(kept, key) ? kept.Ran : []).Append(new LegRan(endedUtc, took.TotalSeconds, cold)).OrderBy(run => run.EndedUtc).ToList();

                    return key with { Ran = [.. ran.Where(run => !run.Cold).TakeLast(Kept).Concat(ran.Where(run => run.Cold).TakeLast(Kept)).OrderBy(run => run.EndedUtc)] };
                });
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            _output.Warn(Speaker, ex.Message);
        }
    }

    private void ChangeHome(string tree, string variant, Func<LegHome, LegHome> change)
    {
        var path = HomePath(tree, variant);

        // Read as it is changed, and raised where it does not read: written over, it would forget a build another machine holds.
        MachineWideFile.Keep<LegHome>(
            _fileSystem,
            path,
            $"The record of which machine holds what was built of '{variant}' in '{tree}' '{path}'",
            "Nothing of the leg was run.",
            kept =>
            {
                var was = kept is not null && Names(kept, tree, variant) ? kept : new LegHome(tree, variant, [], null);
                var now = change(was);

                // Most runs leave a leg where it was: nothing is then written.
                return now.Synced == was.Synced && now.Built.SequenceEqual(was.Built) ? null : now;
            },
            why => HomeUnread(tree, variant, why));
    }

    private string HomeUnread(string tree, string variant, Exception why)
        => $"The record of which machine holds what was built of '{variant}' in '{tree}', '{HomePath(tree, variant)}', could not be read: {ReportText.Sentence(why.Message)}";

    private string HomePath(string tree, string variant) => PathOf("home", tree, variant);

    private string TimesPath(LegTimes key) => PathOf("times", key.Repository, key.Command, key.Leg, key.Host);

    private string PathOf(params string[] key) => Path.Combine(_directory.Value, FileContentHash.OfText(string.Join('\n', key)) + ".json");

    private static bool Names(LegHome home, string tree, string variant) => home.Tree == tree && home.Variant == variant;

    private static bool Names(LegTimes times, LegTimes key)
        => times.Repository == key.Repository && times.Command == key.Command && times.Leg == key.Leg && times.Host == key.Host;
}
