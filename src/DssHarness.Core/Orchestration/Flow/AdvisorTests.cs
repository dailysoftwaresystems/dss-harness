using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One run of tests an advisor asked for, as the harness's own record of the call says it.</summary>
/// <param name="Leg">The leg.</param>
/// <param name="Tests">The tests named; none for every test of the leg.</param>
/// <param name="Result">What the call came to: <c>passed</c>, <c>failed</c> or <c>unmeasured</c>.</param>
/// <param name="Code">The code tested, by name.</param>
/// <param name="Why">Why it measured nothing, where it did not; null where it did.</param>
/// <param name="Records">Where the call's records are.</param>
public sealed record FlowAdviceTest(string Leg, IReadOnlyList<string> Tests, string Result, string? Code, string? Why, string Records);

/// <summary>Where an advisor's tests run: what <see cref="AdvisorTests"/> is made over.</summary>
/// <param name="Legs">The ground its leg tools are built over: the tree they test, which is this asking's own worktree where <paramref name="Commit"/> names one.</param>
/// <param name="Commit">The commit that worktree is made of, once it is asked for; null where the legs test a local copy of the tree the advisor reads.</param>
/// <param name="Code">The code tested, by name.</param>
/// <param name="Run">The run.</param>
/// <param name="Main">The main checkout's root.</param>
/// <param name="Held">Told while it waits for room, which none of the advisor's time limits counts.</param>
/// <param name="Waits">Told what it waits for as a wait begins, and null as it ends, for its question to say; null where nothing says it.</param>
internal sealed record AdvisorTestGround(FlowLegToolsGround Legs, string? Commit, string Code, string Run, string Main, HeldTime Held, Action<string?>? Waits);

/// <summary>
/// The tests an advisor may run: <c>list_tests</c> and <c>measure</c>, which answer once it asked for a tree to test in
/// (<c>request_test_tree</c>). For a commit it reads, that tree is a worktree of the commit of this asking's own
/// (<see cref="KeptCopy"/>), taken away as the asking ends; for a tree that may hold changes in no commit, the legs' own local copy
/// of that tree. The room on the disk either takes is claimed first (<see cref="AgentTreeRooms"/>): where there is none, the call
/// waits - its asking holds no seat of the run's, its model is asked nothing meanwhile, no time limit of it counts the wait, and its question says
/// why - until there is or the asking ends. What it ran is read from the calls' own records (<see cref="Ran"/>), never from what the advisor says.
/// </summary>
internal sealed class AdvisorTests : IAsyncDisposable
{
    /// <summary>The places of the worktrees askings test in now, of this process, which alone runs a run's engine.</summary>
    private static readonly HashSet<string> Taken = new(StringComparer.Ordinal);

    private readonly FlowLegTools _legTools;
    private readonly AdvisorTestGround _at;
    private readonly AgentTreeRooms? _rooms;
    private readonly IFileSystem _fileSystem;
    private readonly IHostPlatform _platform;
    private readonly TimeProvider _clock;
    private readonly KeptCopy _copies;
    private readonly Action<string> _warn;
    private readonly HashSet<string> _warned = new(StringComparer.Ordinal);
    private AgentLegs? _legs;
    private bool _made;
    private bool _ready;

    /// <summary>The tests of one asking.</summary>
    public AdvisorTests(FlowLegTools legTools, IWorktreeService worktrees, AgentTreeRooms? rooms, IFileSystem fileSystem, IHostPlatform platform, IHarnessOutput output, TimeProvider clock, AdvisorTestGround at)
    {
        (_legTools, _at, _rooms, _fileSystem, _platform, _clock) = (legTools, at, rooms, fileSystem, platform, clock);
        _copies = new KeptCopy(worktrees, fileSystem, output, "advisor", "the advisor tests in", ", its builds cold");
        _warn = why =>
        {
            if (_warned.Add(why))
            {
                output.Warn("advisor", why);
            }
        };
    }

    /// <summary>A place for the worktree an asking tests in, which no other asking of now has; given back as <see cref="DisposeAsync"/> ends.</summary>
    /// <param name="layout">The run.</param>
    public static string Place(OrchestratorLayout layout)
    {
        lock (Taken)
        {
            for (var number = 1; ; number++)
            {
                if (Taken.Add(layout.AdvisorTests(number)))
                {
                    return layout.AdvisorTests(number);
                }
            }
        }
    }

    /// <summary>The tools, for the asking's conversation; null where the repository declares no leg.</summary>
    /// <param name="cancellationToken">Stops the reading of what they offer.</param>
    public async Task<AgentLegs?> LegsAsync(CancellationToken cancellationToken)
    {
        if (await _legTools.OfAsync(_at.Legs, cancellationToken).ConfigureAwait(false) is not { Measure: not null, ListTests: not null } legs)
        {
            return null;
        }

        _legs = legs;

        return new AgentLegs { Legs = legs.Legs, TestTree = ReadyAsync, Measure = MeasuredAsync, ListTests = ListedAsync };
    }

    /// <summary>The runs of tests recorded in <paramref name="directory"/>, an advice's own, by the calls' records there: none of a call that ran no leg.</summary>
    /// <param name="fileSystem">Reads them.</param>
    /// <param name="directory">The advice's directory.</param>
    public static IReadOnlyList<FlowAdviceTest> Ran(IFileSystem fileSystem, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        var kept = Path.Combine(directory, AgentMeasureSupport.RecordsDirectoryName);
        List<FlowAdviceTest> ran = [];

        if (!fileSystem.IsDirectoryOrRaise(kept))
        {
            return ran;
        }

        foreach (var call in fileSystem.EnumerateDirectories(kept).Order(StringComparer.Ordinal))
        {
            var file = Path.Combine(call, AgentMeasureSupport.RecordFileName);

            if (fileSystem.KindOf(file) != PathKind.File)
            {
                continue;
            }

            try
            {
                if (JsonDepth.ParseNode(fileSystem.ReadAllText(file)) is JsonObject said && said["runDirectory"] is not null)
                {
                    ran.Add(new(
                        Text(said, "leg") ?? "?",
                        [.. (said["tests"] as JsonArray ?? []).Select(Words).OfType<string>()],
                        Text(said, "result") ?? "unmeasured",
                        Text(said, "code"),
                        Text(said, "reason"),
                        call));
                }
            }
            catch (JsonException unread)
            {
                ran.Add(new("?", [], "unmeasured", null, $"its record does not read: {unread.Message}", call));
            }
        }

        return ran;

        static string? Text(JsonObject said, string name) => Words(said[name]);

        static string? Words(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    }

    /// <summary>Takes the asking's own worktree away, where it made one: each leg of it ended before.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_at.Commit is null)
        {
            return;
        }

        try
        {
            if (_made)
            {
                // The advice stands, or was ended: neither waits for a leg that works in the main tree.
                _ = await _copies.TakeAwayIfFreeAsync(_at.Main, _at.Legs.Tree).ConfigureAwait(false);
            }
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.Untold is null)
        {
            _warn($"the copy '{_at.Legs.Tree}' the advisor tests in is left: {ReportText.Sentence(ex.Message)}");
        }
        finally
        {
            lock (Taken)
            {
                _ = Taken.Remove(_at.Legs.Tree);
            }
        }
    }

    /// <summary>Answers <c>request_test_tree</c>: the tree made, its room waited for, or why it was not.</summary>
    private async Task<AgentTestTreeAnswer> ReadyAsync(CancellationToken cancellationToken)
    {
        if (_ready)
        {
            return new(Ready: true, _at.Code, Why: null, WaitedSeconds: 0);
        }

        var waited = TimeSpan.Zero;

        if (_at.Commit is { } commit)
        {
            var tree = _at.Legs.Tree;

            try
            {
                var (claim, held) = await RoomAsync(tree, commit, "the worktree the advisor tests in", cancellationToken).ConfigureAwait(false);
                waited = held;

                using (claim)
                {
                    _made = true;
                    await _copies.StandAsync(_at.Main, tree, commit, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.Untold is null)
            {
                _warn($"no worktree was made for the advisor of '{_at.Run}' to test in: {ReportText.Sentence(ex.Message)}");
                return new(Ready: false, _at.Code, ex.Message, waited.TotalSeconds);
            }
        }

        _ready = true;

        return new(Ready: true, _at.Code, Why: null, waited.TotalSeconds);
    }

    private async Task<AgentMeasureAnswer> MeasuredAsync(AgentMeasureCall call, CancellationToken cancellationToken)
        => await RefusedAsync(call.Leg, cancellationToken).ConfigureAwait(false) is { } why
            ? new AgentMeasureAnswer(Measured: false, Passed: false, Verdict: string.Empty, Detail: null, why)
            : await _legs!.Measure!(call, cancellationToken).ConfigureAwait(false) with { Code = _at.Code };

    private async Task<AgentTestListing> ListedAsync(AgentListTestsCall call, CancellationToken cancellationToken)
        => await RefusedAsync(call.Leg, cancellationToken).ConfigureAwait(false) is { } why
            ? AgentTestListing.Refused(why)
            : await _legs!.ListTests!(call, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Why a call on <paramref name="leg"/> runs nothing: no tree was asked for. Else null, once the leg's own local copy of the
    /// tree, where it works in one that is not there yet, has its room: read free, and claimed by none, since the leg weighs the room its build needs itself as it
    /// is let start and would wait for a claim of its own caller's.
    /// </summary>
    private async Task<string?> RefusedAsync(string leg, CancellationToken cancellationToken)
    {
        if (!_ready)
        {
            return $"there is no tree to test in yet: ask for it with {Agents.Runtime.AgentTools.RequestTestTree} first";
        }

        var context = _at.Legs.Context;

        if (_at.Legs.LocalCopy
            && DeclaredName.In(context.Config.Legs.Keys, leg) is { } declared
            && context.Config.Legs[declared] is var named
            && LegTrees.BuildsHere(named, _platform.PlatformKey)
            && LegCopies.PathOf(_at.Legs.Tree, VariantKey.For(context.Config, named, _platform.PlatformKey)) is var copy
            && !_fileSystem.IsDirectoryOrRaise(copy))
        {
            var (claim, _) = await RoomAsync(copy, "HEAD", $"the copy of its tree the leg '{declared}' of the advisor works in", cancellationToken).ConfigureAwait(false);
            claim.Dispose();
        }

        return null;
    }

    /// <summary>
    /// Claims the room a copy of <paramref name="commit"/> at <paramref name="place"/> takes, waiting for as long as it is short: looked at again every
    /// <see cref="RoomFloorWatch.Every"/>, for what frees a disk tells no one, and said again only where others hold it. The asking's end ends the wait.
    /// </summary>
    private async Task<(IDisposable Claim, TimeSpan Waited)> RoomAsync(string place, string commit, string what, CancellationToken cancellationToken)
    {
        if (_rooms is null)
        {
            return (NoClaim.Instance, TimeSpan.Zero);
        }

        var room = await _rooms.OfACopyAsync(_at.Legs.Context, _at.Run, "advisor", place, commit, what, _warn, cancellationToken).ConfigureAwait(false);
        var (lacks, claim) = room.Take();

        if (lacks is null)
        {
            return (claim, TimeSpan.Zero);
        }

        var began = _clock.GetTimestamp();
        IReadOnlyList<string>? holders = null;

        using (_at.Held.Begin())
        {
            try
            {
                while (lacks is not null)
                {
                    claim.Dispose();

                    if (holders is null || !holders.SequenceEqual(lacks.Holders, StringComparer.Ordinal))
                    {
                        holders = lacks.Holders;
                        // Who holds it is told to the person alone: a question's words are read by models too.
                        var wait = FlowWaits.Disk(lacks);
                        _at.Waits?.Invoke($"the advisor waits to run tests, for {FlowWaits.ForAModel(wait)}");
                        _warn($"the advisor of '{_at.Run}' waits to run tests, for {wait}");
                    }

                    await Task.Delay(RoomFloorWatch.Every, _clock, cancellationToken).ConfigureAwait(false);
                    (lacks, claim) = room.Take();
                }
            }
            finally
            {
                _at.Waits?.Invoke(null);
            }
        }

        return (claim, _clock.GetElapsedTime(began));
    }

    /// <summary>The claim where no room is asked for.</summary>
    private sealed class NoClaim : IDisposable
    {
        public static readonly NoClaim Instance = new();

        /// <inheritdoc/>
        public void Dispose()
        {
        }
    }
}
