using System.Globalization;
using DssHarness.Core.Execution;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The mutex a change of a record is made under, held by the thread that makes the change
/// (<see cref="RecordMutex.Within{T}"/>), and by a thread of its own only where another held it as it was asked for.
/// </summary>
public sealed class RecordMutexTests
{
    /// <summary>The variable that names the counter a child of this suite changes (<see cref="CountsUp"/>).</summary>
    private const string CounterVariable = "DSSHARNESS_TEST_COUNTER";

    /// <summary>How many times each of those that count up at once does.</summary>
    private const int Times = 200;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A change of a record nobody else changes holds its mutex on the very thread that makes it, which the system lets in
    /// again, and keeps every other thread out until the change ends - whether its work answers, raises or is stopped. Red where
    /// a thread is started to hold it, or where a way out leaves it held.
    /// </summary>
    /// <param name="ends">How the work ends.</param>
    [Theory]
    [InlineData("answers")]
    [InlineData("raises")]
    [InlineData("is stopped")]
    public void AChange_HoldsItsMutexOnItsOwnThread_AndLetsItGoHoweverItEnds(string ends)
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("record.json");
        var name = MachineWideFile.NameFor(TestFiles.Here, record);
        var seen = (Here: false, Elsewhere: true);

        var met = Record.Exception(() => MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, () =>
        {
            seen = (TakenHere(name), FreeElsewhere(name));

            return ends switch
            {
                "answers" => 0,
                "raises" => throw new InvalidOperationException("the work's own"),
                _ => throw new OperationCanceledException("the work's stop"),
            };
        }));

        Assert.Equal((true, false), seen);
        Assert.Equal(ends switch { "answers" => null, "raises" => "the work's own", _ => "the work's stop" }, met?.Message);
        Assert.True(FreeElsewhere(name), "the mutex is still held");
    }

    /// <summary>
    /// A change of a record made inside a change of it, on one thread, goes on inside the outer's hold: it reads
    /// what the outer wrote, what it wrote stands for the outer to read, and its end lets nothing go that the outer still holds. Red where the inner's end lets the mutex go.
    /// </summary>
    [Fact]
    public void AChangeInsideAChangeOfTheSameRecord_GoesOnInsideItsHold_AndLetsNothingOfItGo()
    {
        using var temp = new TempDirectory();
        var record = temp.WriteFile("record.txt", "0");
        var name = MachineWideFile.NameFor(TestFiles.Here, record);

        var (outer, inner, after, free) = MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, () => (
            CountUp(record),
            MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, () => CountUp(record)),
            CountUp(record),
            FreeElsewhere(name)));

        // Each read what the one before it wrote, and none of the three writes was lost.
        Assert.Equal((1, 2, 3, false, "3"), (outer, inner, after, free, File.ReadAllText(record)));
        Assert.True(FreeElsewhere(name), "the mutex is still held");
    }

    /// <summary>
    /// A mutex asked for twice by the thread that holds it is refused as the fault it is: the system would let the thread in
    /// beside itself, and the first to end would let go what the other still counts on. Nothing is let go by the refusal,
    /// and once the first is let go the thread may take it again.
    /// </summary>
    [Fact]
    public void AMutexItsOwnThreadHolds_AskedForAgain_IsAFaultToldAsOne()
    {
        var name = Name();

        using (var held = MachineWideMutex.TryHoldHere(name, "a test's subject", MutexOpener.OfTheSystem))
        {
            Assert.True(held.Held);

            var fault = Assert.Throws<InvalidOperationException>(() =>
            {
                using var again = MachineWideMutex.TryHoldHere(name, "a test's subject", MutexOpener.OfTheSystem);
            });

            Assert.Equal($"The lock '{name}' on a test's subject is asked for again by the thread that holds it, which the system would let in beside itself.", fault.Message);
            Assert.False(FreeElsewhere(name), "the refusal let the mutex go");
        }

        Assert.True(FreeElsewhere(name), "the mutex is still held");

        using var next = MachineWideMutex.TryHoldHere(name, "a test's subject", MutexOpener.OfTheSystem);
        Assert.True(next.Held);
    }

    /// <summary>
    /// Work that answers a task goes on once its lock is let go, so it is refused before anything is taken or begun, whichever
    /// kind of task it is.
    /// </summary>
    [Fact]
    public void WorkThatAnswersATask_IsRefused_BeforeAnythingIsTakenOrBegun()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("record.json");
        var begun = 0;

        string Refused<T>(Func<T> work)
            => Assert.Throws<ArgumentException>(() => MachineWideFile.Update(
                TestFiles.Here,
                record,
                MachineWideFile.Window,
                _ => { },
                TimeProvider.System,
                () =>
                {
                    begun++;
                    return work();
                },
                Token)).Message;

        static string Said(string record, string type)
            => $"A change of '{record}' answers a {type}, which goes on once its lock is let go: work under a record's lock is synchronous. (Parameter 'work')";

        Assert.Equal(
            [Said(record, "Task"), Said(record, "Task`1"), Said(record, "ValueTask"), Said(record, "ValueTask`1")],
            [Refused(() => Task.CompletedTask), Refused(() => Task.FromResult(1)), Refused(() => ValueTask.CompletedTask), Refused(() => ValueTask.FromResult(1))]);
        Assert.Equal(0, begun);
        Assert.True(FreeElsewhere(MachineWideFile.NameFor(TestFiles.Here, record)), "the mutex is held");
    }

    /// <summary>
    /// A mutex whose holder ended holding it - a thread here, as a process killed is elsewhere - is taken by the next change of
    /// its record on its own thread, once: its end leaves it free.
    /// </summary>
    [Fact]
    public void AMutexItsHolderEndedHolding_IsTakenByTheNextChange_OnItsOwnThread()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("record.json");
        var name = MachineWideFile.NameFor(TestFiles.Here, record);
        using var left = new Mutex(initiallyOwned: false, name);

        TestThread.Start(() => left.WaitOne()).Join();

        Assert.True(MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, () => TakenHere(name)));
        Assert.True(FreeElsewhere(name), "the mutex is still held");
    }

    /// <summary>
    /// A change that finds another's going on waits for it and goes in only once it is let go, its mutex held then by a thread
    /// of its own; and the change after it, which finds nobody, holds it on its own thread again.
    /// </summary>
    [Fact]
    public void AChangeThatWaited_IsHeldByAThreadOfItsOwn_AndTheNextOnItsOwnThreadAgain()
    {
        using var temp = new TempDirectory();
        var record = temp.WriteFile("record.txt", "0");
        var name = MachineWideFile.NameFor(TestFiles.Here, record);
        var waits = MachineWideHold.WaitBegins(name);
        using var entered = new ManualResetEventSlim();
        var others = -1;

        var other = TestThread.Start(() => MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, () =>
        {
            entered.Set();
            waits.Wait(Token);
            return CountUp(record);
        }));

        entered.Wait(Token);
        var here = MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, () =>
        {
            others = int.Parse(File.ReadAllText(record), CultureInfo.InvariantCulture);
            CountUp(record);
            return TakenHere(name);
        });
        other.Join();

        Assert.Equal((false, 1, "2"), (here, others, File.ReadAllText(record)));
        Assert.True(MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, () => TakenHere(name)));
    }

    /// <summary>
    /// Threads that change one record at once lose no change of one another's, each reading what the last one wrote, whether
    /// it found the mutex free or waited. Red where two are ever inside.
    /// </summary>
    [Fact]
    public void ChangesOfOneRecordByThreadsAtOnce_LoseNone()
    {
        using var temp = new TempDirectory();
        var record = temp.WriteFile("record.txt", "0");

        foreach (var thread in Enumerable.Range(0, 4).Select(_ => TestThread.Start(() => CountUpOften(record))).ToList())
        {
            thread.Join();
        }

        Assert.Equal((4 * Times).ToString(CultureInfo.InvariantCulture), File.ReadAllText(record));
    }

    /// <summary>The same of two processes, each a child of this suite.</summary>
    [Fact]
    public async Task ChangesOfOneRecordByProcessesAtOnce_LoseNone()
    {
        using var temp = new TempDirectory();
        var record = temp.WriteFile("record.txt", "0");
        var request = TestHost.ChildRequest(ChildRun.Mode, typeof(RecordMutexTests).FullName!, nameof(CountsUp));
        var runner = new HarnessFactory().ProcessRunner;

        var ended = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => runner.RunAsync(
            request with { Environment = new Dictionary<string, string?>(request.Environment, StringComparer.Ordinal) { [CounterVariable] = record } },
            Token)));

        Assert.All(ended, child => Assert.Equal((0, string.Empty), (child.ExitCode, child.StandardError)));
        Assert.Equal((2 * Times).ToString(CultureInfo.InvariantCulture), await File.ReadAllTextAsync(record, Token));
    }

    /// <summary>The child's side of <see cref="ChangesOfOneRecordByProcessesAtOnce_LoseNone"/>.</summary>
    internal static void CountsUp() => CountUpOften(Environment.GetEnvironmentVariable(CounterVariable)!);

    private static void CountUpOften(string record)
    {
        for (var time = 0; time < Times; time++)
        {
            MachineWideFile.Update(TestFiles.Here, record, MachineWideFile.Window, () => CountUp(record));
        }
    }

    /// <summary>One more than the counter <paramref name="record"/> holds, written in its place: a read and a write with nothing between them but what guards them.</summary>
    private static int CountUp(string record)
    {
        var next = int.Parse(File.ReadAllText(record), CultureInfo.InvariantCulture) + 1;
        File.WriteAllText(record, next.ToString(CultureInfo.InvariantCulture));
        return next;
    }

    /// <summary>Whether this thread may take the mutex <paramref name="name"/> now: where it is held, only the thread that holds it may.</summary>
    private static bool TakenHere(string name)
    {
        using var mutex = new Mutex(initiallyOwned: false, name);

        if (!mutex.WaitOne(0))
        {
            return false;
        }

        mutex.ReleaseMutex();
        return true;
    }

    /// <summary>Whether nobody holds the mutex <paramref name="name"/>, asked by another thread.</summary>
    private static bool FreeElsewhere(string name)
    {
        var free = false;
        TestThread.Start(() => free = TakenHere(name)).Join();
        return free;
    }

    private static string Name() => MachineWideMutex.NameFor("test", [Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))], ignoreCase: true);
}
