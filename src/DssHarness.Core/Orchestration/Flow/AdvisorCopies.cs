using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The copy of the main tree's HEAD that the run's advisor reads where the step that asks works in no agent's tree
/// (<see cref="Runners"/>' <c>AdvisorRunner</c>): a fold may write the main checkout while a model thinks, so it is not read. One copy is
/// kept for the run and moved to the commit each asking names (<see cref="KeptCopy"/>), so the first costs a checkout whole and each after it
/// what changed. Askings at one commit read one copy together; one at another commit, while the kept copy is read, is given
/// a copy of its own, taken away as the last that reads it ends.
/// </summary>
/// <param name="worktrees">Makes, moves and takes away a copy.</param>
/// <param name="fileSystem">Looks at what stands at a copy's place.</param>
/// <param name="output">Says why one is made again, and what could not be taken away.</param>
internal sealed class AdvisorCopies(IWorktreeService worktrees, IFileSystem fileSystem, IHarnessOutput output)
{
    /// <summary>The runs whose copies are read, chosen or waited for now, by their temp: of the process, which alone runs a run's engine, whatever session asked. One nobody asks of is held no more.</summary>
    private static readonly Dictionary<string, OfRun> Runs = new(StringComparer.Ordinal);

    /// <summary>The copies of one run, chosen apart from another's: a git that hangs making one holds up no run of another repository. One of the same repository that needs a copy made waits for the main tree's lock, which is held meanwhile (<see cref="KeptCopy"/>), and that wait is told.</summary>
    private sealed class OfRun
    {
        /// <summary>The copies read now, by their place, each with the commit it stands on and how many read it.</summary>
        public Dictionary<string, (string Commit, int Readers)> Read { get; } = new(StringComparer.Ordinal);

        /// <summary>Held while a copy is chosen and brought to its commit, and while one is given back: two askings never move one.</summary>
        public SemaphoreSlim Choosing { get; } = new(1, 1);

        /// <summary>How many askings wait here, choose or read: with none, the run is held no more (<see cref="Runs"/>, whose lock holds it).</summary>
        public int Askings { get; set; }
    }

    private static OfRun Asked(string run)
    {
        lock (Runs)
        {
            if (!Runs.TryGetValue(run, out var its))
            {
                Runs[run] = its = new OfRun();
            }

            its.Askings++;
            return its;
        }
    }

    private static void Ended(string run)
    {
        lock (Runs)
        {
            if (--Runs[run].Askings == 0)
            {
                _ = Runs.Remove(run);
            }
        }
    }

    private readonly KeptCopy _copies = new(worktrees, fileSystem, output, "advisor", "the advisor reads", string.Empty);

    /// <summary>A copy that stands on <paramref name="commit"/>, held until it is disposed of.</summary>
    /// <param name="layout">The run, whose temp keeps the copies.</param>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="commit">The commit, whole.</param>
    /// <param name="cancellationToken">Stops the wait, and git.</param>
    /// <param name="room">Claims the room on the disk a copy made at the place it is given takes (<see cref="KeptCopy.StandAsync"/>): never waited for, since the advisor has the run's records without a copy.</param>
    /// <exception cref="HarnessException">None could be made, or the disk has no room for one.</exception>
    public async Task<Held> TakeAsync(OrchestratorLayout layout, string main, string commit, Func<string, CancellationToken, Task<(TreeRoomShort? Short, IDisposable Claim)>>? room, CancellationToken cancellationToken)
    {
        var its = Asked(layout.TempDirectory);

        try
        {
            // An asking until it is given back.
            var (place, kept) = await ChosenAsync(its, layout, main, commit, room, cancellationToken).ConfigureAwait(false);
            return new Held(this, layout.TempDirectory, main, place, kept);
        }
        catch
        {
            Ended(layout.TempDirectory);
            throw;
        }
    }

    private async Task<(string Place, bool Kept)> ChosenAsync(OfRun its, OrchestratorLayout layout, string main, string commit, Func<string, CancellationToken, Task<(TreeRoomShort? Short, IDisposable Claim)>>? room, CancellationToken cancellationToken)
    {
        await its.Choosing.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var number = 1;

            while (its.Read.TryGetValue(layout.AdvisorCopy(number), out var read) && read.Commit != commit)
            {
                number++;
            }

            var place = layout.AdvisorCopy(number);
            var readers = its.Read.TryGetValue(place, out var standing) ? standing.Readers : 0;

            if (readers == 0)
            {
                await _copies.StandAsync(main, place, commit, cancellationToken, room is null ? null : token => room(place, token)).ConfigureAwait(false);
            }

            its.Read[place] = (commit, readers + 1);

            return (place, number == 1);
        }
        finally
        {
            _ = its.Choosing.Release();
        }
    }

    /// <summary>
    /// Counts one reader of the copy at <paramref name="place"/> gone, and takes it away after its last where it is not the one kept, waiting for no holder of the main tree: the advice stands by then.
    /// </summary>
    /// <param name="run">The run whose copy it is (<see cref="Runs"/>).</param>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="place">The copy.</param>
    /// <param name="kept">Whether it is the one the run keeps.</param>
    private async Task GiveBackAsync(string run, string main, string place, bool kept)
    {
        OfRun its;

        lock (Runs)
        {
            its = Runs[run];
        }

        await its.Choosing.WaitAsync(CancellationToken.None).ConfigureAwait(false);

        try
        {
            var (commit, readers) = its.Read[place];

            if (readers > 1)
            {
                its.Read[place] = (commit, readers - 1);
                return;
            }

            _ = its.Read.Remove(place);

            if (!kept)
            {
                _ = await _copies.TakeAwayIfFreeAsync(main, place).ConfigureAwait(false);
            }
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.Untold is null)
        {
            // The advice is obtained by now, and a copy left is the run's deletion's to take away.
            output.Warn("advisor", $"the copy '{place}' the advisor reads is left: {ReportText.Sentence(ex.Message)}");
        }
        finally
        {
            _ = its.Choosing.Release();
            Ended(run);
        }
    }

    /// <summary>A copy an asking reads, given back as it is disposed of.</summary>
    internal sealed class Held : IAsyncDisposable
    {
        private readonly AdvisorCopies _from;
        private readonly string _run;
        private readonly string _main;
        private readonly bool _kept;

        /// <summary>A copy at <paramref name="path"/>.</summary>
        /// <param name="from">What it is given back to.</param>
        /// <param name="run">The run whose copy it is.</param>
        /// <param name="main">The main checkout's root.</param>
        /// <param name="path">Its root.</param>
        /// <param name="kept">Whether it is the one the run keeps.</param>
        public Held(AdvisorCopies from, string run, string main, string path, bool kept) => (_from, _run, _main, Path, _kept) = (from, run, main, path, kept);

        /// <summary>Its root.</summary>
        public string Path { get; }

        /// <inheritdoc/>
        public ValueTask DisposeAsync() => new(_from.GiveBackAsync(_run, _main, Path, _kept));
    }
}
