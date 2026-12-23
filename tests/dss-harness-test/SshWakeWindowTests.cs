using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// A host that sleeps between commands is given its window to wake: its name is looked up again, and a
/// connection nothing took is tried again, until either answers or the window ends - and nothing a host that
/// is awake says is ever tried again.
/// </summary>
public sealed class SshWakeWindowTests
{
    private static readonly DateTimeOffset Start = new(2026, 9, 24, 18, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A name that answers on the window's third lookup resolves, counted with the lookups before it, to its IPv4
    /// address, with every address it answered with kept beside it.
    /// </summary>
    [Fact]
    public async Task AName_ThatAnswersPartWayThroughTheWindow_Resolves_CountingEveryLookup()
    {
        var clock = new ManualClock(Start);
        var lookup = new ScriptedLookup(clock, answersOnCall: 3, step: TimeSpan.FromSeconds(1));
        var window = new SshWakeWindow(lookup, clock, TimeSpan.Zero);

        var resolution = await window.KeepResolvingAsync(Missed("mac.local"), window.Now, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.True(resolution.Resolved);
        Assert.Equal(5, resolution.Attempts);
        Assert.Equal("192.0.2.7", resolution.ResolvedTo);
        Assert.Equal(["fe80::7", "192.0.2.7"], resolution.Addresses);
    }

    /// <summary>
    /// No answer is looked up again for as long as the window lasts, however many lookups that takes, and no longer: a
    /// waking host passes by nature. Counted to a number of the code's own, it stopped where the window had time left.
    /// </summary>
    [Fact]
    public async Task NoAnswer_IsRetriedInTheWakeWindow()
    {
        var clock = new ManualClock(Start);
        var lookup = new ScriptedLookup(clock, answersOnCall: int.MaxValue, step: TimeSpan.FromSeconds(10));
        var window = new SshWakeWindow(lookup, clock, TimeSpan.Zero);

        var resolution = await window.KeepResolvingAsync(Missed("mac.local"), window.Now, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.False(resolution.Resolved);
        Assert.Equal(3, lookup.Calls);
        Assert.Equal(5, resolution.Attempts);
        Assert.Null(resolution.NoSuchName);
    }

    /// <summary>
    /// A name its DNS server says does not exist ends the window's lookups at once - no waking changes that answer - and one
    /// the resolver already heard that of is not looked up again at all.
    /// </summary>
    [Fact]
    public async Task ANameThatDoesNotExist_EndsTheWindowsLookupsAtOnce()
    {
        var clock = new ManualClock(Start);
        var lookup = new ScriptedLookup(clock, int.MaxValue, TimeSpan.FromSeconds(1)) { Refuses = true };
        var window = new SshWakeWindow(lookup, clock, TimeSpan.Zero);

        var resolution = await window.KeepResolvingAsync(Missed("mac.example.com"), window.Now, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        var again = await window.KeepResolvingAsync(resolution, window.Now, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal("does not exist", resolution.NoSuchName);
        Assert.Equal(1, lookup.Calls);
        Assert.Equal(3, resolution.Attempts);
        Assert.Same(resolution, again);
    }

    /// <summary>
    /// A connection nothing took, or that timed out, is tried again until one is taken; each try that itself
    /// took time is charged to the window.
    /// </summary>
    [Fact]
    public async Task AConnection_NothingTookYet_IsTriedAgainUntilOneIsTaken()
    {
        var clock = new ManualClock(Start);
        var tries = new Queue<ProcessResult>([Refused(), TimedOut(), Answered()]);
        var window = new SshWakeWindow(new ScriptedLookup(clock, int.MaxValue, TimeSpan.Zero), clock, TimeSpan.Zero);

        var (result, attempts) = await window.KeepProbingAsync(
            Refused(),
            window.Now,
            TimeSpan.FromSeconds(60),
            Waking,
            _ =>
            {
                clock.Advance(TimeSpan.FromSeconds(5));
                return Task.FromResult(tries.Dequeue());
            },
            TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(4, attempts);
    }

    /// <summary>
    /// A window lasts as long as it says however the time of day is set meanwhile: measured by the time of day, a
    /// clock set ahead ended it after one try - a flaky test on a machine whose clock steps showed it - and one set
    /// back would draw it out by as much.
    /// </summary>
    [Fact]
    public async Task AWindow_LastsItsLength_HoweverTheTimeOfDayIsSetMeanwhile()
    {
        var clock = new SetAheadClock(Start);
        var tries = new Queue<ProcessResult>([Refused(), TimedOut(), Answered()]);
        var window = new SshWakeWindow(new ScriptedLookup(clock, int.MaxValue, TimeSpan.Zero), clock, TimeSpan.Zero);

        var (result, attempts) = await window.KeepProbingAsync(
            Refused(),
            window.Now,
            TimeSpan.FromSeconds(60),
            Waking,
            _ =>
            {
                clock.Advance(TimeSpan.FromSeconds(5));
                return Task.FromResult(tries.Dequeue());
            },
            TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(4, attempts);
    }

    /// <summary>
    /// A host that answered - a key it showed that the name is not known by, a login refused - would answer the
    /// same however long it was waited for, so it is never waited on.
    /// </summary>
    [Theory]
    [InlineData("Host key verification failed.")]
    [InlineData("harness@mac.local: Permission denied (publickey).")]
    public async Task AHostThatAnswered_IsNeverTriedAgain(string said)
    {
        var clock = new ManualClock(Start);
        var window = new SshWakeWindow(new ScriptedLookup(clock, int.MaxValue, TimeSpan.Zero), clock, TimeSpan.Zero);
        var failed = HostResults.Failed(HostProbes.SshFailed, said + "\n");

        var (result, attempts) = await window.KeepProbingAsync(
            failed,
            window.Now,
            TimeSpan.FromSeconds(60),
            Waking,
            _ => throw new InvalidOperationException("A host that answered was tried again."),
            TestContext.Current.CancellationToken);

        Assert.Same(failed, result);
        Assert.Equal(1, attempts);
    }

    /// <summary>
    /// Why a host's window ran out is kept for as long as that window, so the other legs a command places there in that
    /// time are refused at once rather than each waiting the window again; and then forgotten, so a leg placed later waits
    /// a window of its own. Kept for the half minute a name's answer once was, a ninety-second window was waited again
    /// by a leg placed a minute later.
    /// </summary>
    [Fact]
    public void WhyAWindowRanOut_IsKeptForTheWindowsOwnLength_AndThenForgotten()
    {
        var clock = new ManualClock(Start);
        var window = new SshWakeWindow(new ScriptedLookup(clock, int.MaxValue, TimeSpan.Zero), clock, TimeSpan.Zero);
        var mac = HostId.Ssh("mac");

        Assert.Null(window.RanOut(mac));

        window.Remember(mac, "it did not wake", TimeSpan.FromSeconds(90));
        clock.Advance(TimeSpan.FromSeconds(89));

        Assert.Equal("it did not wake", window.RanOut(mac));
        Assert.Null(window.RanOut(HostId.Ssh("vps")));

        clock.Advance(TimeSpan.FromSeconds(2));

        Assert.Null(window.RanOut(mac));
    }

    /// <summary>Whether what a connection to mac.local came to is what one still waking explains.</summary>
    private static bool Waking(ProcessResult result)
        => HostProbes.MayBeWaking(result, new HostConnection { Host = HostId.Ssh("mac"), Address = "mac.local", User = "harness" });

    /// <summary>A name the resolver got no answer for, in the two lookups it makes before a window is given.</summary>
    private static AddressResolution Missed(string name) => AddressResolution.Missed(name, 2);

    private static ProcessResult Refused() => HostResults.Failed(HostProbes.SshFailed, "ssh: connect to host mac.local port 22: Connection refused\n");

    private static ProcessResult TimedOut() => new(-1, string.Empty, string.Empty, TimeSpan.FromSeconds(30), TimedOut: true);

    private static ProcessResult Answered() => HostResults.Ok("%COMSPEC% %COMSPEC%\n");

    /// <summary>
    /// A clock whose time of day is set an hour ahead each time it moves, as a machine syncing its time sets it,
    /// while time itself passes as told.
    /// </summary>
    private sealed class SetAheadClock(DateTimeOffset start) : ManualClock(start)
    {
        private TimeSpan _setAhead;

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _setAhead;

        public override void Advance(TimeSpan by)
        {
            base.Advance(by);
            _setAhead += TimeSpan.FromHours(1);
        }
    }

    /// <summary>A name that answers from a given call on, each lookup taking the time it is told to.</summary>
    private sealed class ScriptedLookup(ManualClock clock, int answersOnCall, TimeSpan step) : INameLookup
    {
        public int Calls { get; private set; }

        /// <summary>Whether its DNS server answers that the name does not exist.</summary>
        public bool Refuses { get; init; }

        public Task<IReadOnlyList<string>> LookupAsync(string name, CancellationToken cancellationToken = default)
        {
            Calls++;
            clock.Advance(step);

            if (Refuses)
            {
                throw new NoSuchNameException(name, "does not exist");
            }

            return Task.FromResult<IReadOnlyList<string>>(Calls >= answersOnCall ? ["fe80::7", "192.0.2.7"] : []);
        }
    }
}
