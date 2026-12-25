using System.Globalization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The advices a run's steps hold, by what each was asked for (<see cref="FlowAdviceAsked"/>), as one engine knows them: each
/// step's are read from the disk once, the first time a question of it is advised, and every one made since is told here - so
/// a step that asks many questions costs a read for each advice it holds, never one for each question and advice.
/// </summary>
internal sealed class FlowAdvicesLeft
{
    private readonly Lock _reading = new();
    private readonly Dictionary<string, OfStep> _steps = new(StringComparer.Ordinal);
    private readonly HashSet<string> _running = new(StringComparer.Ordinal);

    /// <summary>The number an advice's directory is named by, its place among its step's from 1; null where it names none.</summary>
    /// <param name="directory">The advice's directory.</param>
    public static int? NumberOf(string? directory)
        => int.TryParse(Path.GetFileName(directory), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : null;

    /// <summary>
    /// The directories of the advices asked for the same thing, in the order asked. One whose asking of this engine has not
    /// ended is left out: its engine takes it whole as its end comes.
    /// </summary>
    /// <param name="fileSystem">The file system the run is on.</param>
    /// <param name="advices">The directory that holds the step's advices.</param>
    /// <param name="question">The question's id.</param>
    /// <param name="idea">The place of the idea weighed, from 1; null for the recommendation.</param>
    public IReadOnlyList<string> Of(IFileSystem fileSystem, string advices, string question, int? idea)
    {
        lock (_reading)
        {
            return [.. (Read(fileSystem, advices).Asked.GetValueOrDefault((question, idea)) ?? []).Where(directory => !_running.Contains(directory))];
        }
    }

    /// <summary>
    /// Every advice of one step that says what it was asked for, with that, and every one whose saying of it does not read,
    /// with why. One that says nothing - a release up to 0.7.2 wrote it, or it is no advisor's - is none of them.
    /// </summary>
    /// <param name="fileSystem">The file system the run is on.</param>
    /// <param name="advices">The directory that holds the step's advices.</param>
    public (IReadOnlyList<(string Directory, FlowAdviceAsked Asked)> Asked, IReadOnlyList<(string Directory, string Why)> Unread) Every(IFileSystem fileSystem, string advices)
    {
        lock (_reading)
        {
            var step = Read(fileSystem, advices);
            return ([.. step.InOrder], [.. step.Unread]);
        }
    }

    /// <summary>The asking that made <paramref name="directory"/> has ended: what it left is there to take up.</summary>
    /// <param name="directory">The advice's directory; null where the asking made none.</param>
    public void Ended(string? directory)
    {
        if (directory is not null)
        {
            lock (_reading)
            {
                _ = _running.Remove(directory);
            }
        }
    }

    /// <summary>
    /// Makes the directory of a step's next advice, one past the highest number there, and says in it what it is asked for,
    /// before its advisor is.
    /// </summary>
    /// <param name="fileSystem">The file system the run is on.</param>
    /// <param name="advices">The directory that holds the step's advices.</param>
    /// <param name="asked">What it is asked for.</param>
    /// <param name="made">Told the directory once it is made.</param>
    /// <param name="cancellationToken">Ends the asking.</param>
    public string Make(IFileSystem fileSystem, string advices, FlowAdviceAsked asked, Action<string> made, CancellationToken cancellationToken)
    {
        lock (_reading)
        {
            var step = Read(fileSystem, advices);
            var directory = AdvisorRunner.NextAdviceDirectory(fileSystem, advices, step.Highest);
            step.Highest = NumberOf(directory)!.Value;
            _ = _running.Add(directory);
            made(directory);
            JsonStateFile.Write(fileSystem, Path.Combine(directory, AdvisorRunner.AskedFileName), asked, cancellationToken);
            step.Add(asked, directory);
            return directory;
        }
    }

    private OfStep Read(IFileSystem fileSystem, string advices)
    {
        if (_steps.TryGetValue(advices, out var known))
        {
            return known;
        }

        var step = new OfStep();

        // In the order asked: a listing gives the numbers in no order of theirs.
        foreach (var directory in fileSystem.IsDirectoryOrUnlooked(advices) ? fileSystem.EnumerateDirectories(advices).OrderBy(directory => NumberOf(directory) ?? 0) : Enumerable.Empty<string>())
        {
            step.Highest = Math.Max(step.Highest, NumberOf(directory) ?? 0);
            var file = Path.Combine(directory, AdvisorRunner.AskedFileName);

            try
            {
                if (fileSystem.IsFileOrUnlooked(file) && JsonStateFile.Read<FlowAdviceAsked>(fileSystem, file) is { } asked)
                {
                    step.Add(asked, directory);
                }
            }
            catch (Exception unread) when (KnownCauses.Unplaced(unread) || unread is System.Text.Json.JsonException)
            {
                step.Unread.Add((directory, HarnessException.CauseOf(unread)));
            }
        }

        _steps[advices] = step;
        return step;
    }

    /// <summary>One step's advices.</summary>
    private sealed class OfStep
    {
        public Dictionary<(string Question, int? Idea), List<string>> Asked { get; } = [];

        public List<(string Directory, FlowAdviceAsked Asked)> InOrder { get; } = [];

        public List<(string Directory, string Why)> Unread { get; } = [];

        public int Highest { get; set; }

        public void Add(FlowAdviceAsked asked, string directory)
        {
            if (!Asked.TryGetValue((asked.Question, asked.Idea), out var held))
            {
                Asked[(asked.Question, asked.Idea)] = held = [];
            }

            held.Add(directory);
            InOrder.Add((directory, asked));
        }
    }
}
