using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How long each unit of each leg's tests took when a shard last reported it, in one record beside the runs of a tree:
/// what the next run's shards are dealt by. Read from what the shards' own reports said of each test - never from a
/// runner's own cost data, which shards that share its build directory write over.
/// </summary>
/// <param name="fileSystem">Reads and writes the record.</param>
/// <param name="output">Says what could not be read or kept, which fails nothing.</param>
/// <param name="path">The record (<see cref="PathFor"/>).</param>
internal sealed class TestCosts(IFileSystem fileSystem, IHarnessOutput output, string path)
{
    /// <summary>The record's file.</summary>
    public const string FileName = "test-costs.json";

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;
    private readonly string _path = path;

    /// <summary>The record beside the run whose directory is <paramref name="runDirectory"/>, which every run of its tree shares.</summary>
    /// <param name="runDirectory">A run's own directory.</param>
    public static string PathFor(string runDirectory) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(runDirectory))!, FileName);

    /// <summary>
    /// The seconds each unit of <paramref name="leg"/>'s tests took, by name; none where none was ever kept. A record that
    /// cannot be read is said, and the units are dealt by their counts.
    /// </summary>
    /// <param name="leg">The leg.</param>
    public IReadOnlyDictionary<string, double> Of(string leg)
    {
        if (MachineWideFile.TryRead<Dictionary<string, Dictionary<string, double>>>(_fileSystem, _path, out var kept, out var unread))
        {
            return kept?.GetValueOrDefault(leg) ?? [];
        }

        _output.Warn(TestService.CommandName, $"{leg}: how long its tests' units took, '{_path}', could not be read: {ReportText.Sentence(unread.Message)} Its shards are dealt by their tests' counts.");

        return new Dictionary<string, double>();
    }

    /// <summary>
    /// Keeps that the units of <paramref name="leg"/>'s tests took <paramref name="seconds"/>, each in the place of what was
    /// kept of it: every other unit's is left as it was, for a run chooses only some of them. One record written whole under
    /// its own machine-wide step, so two legs that end together both keep theirs.
    /// </summary>
    /// <param name="leg">The leg.</param>
    /// <param name="seconds">What each unit reported whole took, by name.</param>
    public void Keep(string leg, IReadOnlyDictionary<string, double> seconds)
    {
        if (seconds.Count == 0)
        {
            return;
        }

        try
        {
            MachineWideFile.Update(_fileSystem, _path, MachineWideFile.Window, () =>
            {
                // A record that cannot be read is written again: what it held was said to be lost as it was read.
                _ = MachineWideFile.TryRead<Dictionary<string, Dictionary<string, double>>>(_fileSystem, _path, out var kept, out _);

                kept ??= [];

                if (!kept.TryGetValue(leg, out var units))
                {
                    kept[leg] = units = [];
                }

                foreach (var (unit, took) in seconds)
                {
                    units[unit] = took;
                }

                MachineWideFile.Written($"How long the units of a leg's tests took, '{_path}',", "The next run's shards are dealt by what was kept before.", () =>
                {
                    _fileSystem.CreateDirectory(Path.GetDirectoryName(_path)!);
                    JsonStateFile.Write(
                        _fileSystem,
                        _path,
                        kept.OrderBy(entry => entry.Key, StringComparer.Ordinal).ToDictionary(
                            entry => entry.Key,
                            entry => entry.Value.OrderBy(unit => unit.Key, StringComparer.Ordinal).ToDictionary(unit => unit.Key, unit => unit.Value)),
                        CancellationToken.None);
                });

                return 0;
            });
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            _output.Warn(TestService.CommandName, $"{leg}: {ReportText.Sentence(ex.Message)}");
        }
    }
}
