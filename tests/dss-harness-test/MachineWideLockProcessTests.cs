using System.Diagnostics;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Tests;

/// <summary>
/// A machine-wide lock between processes of one user on Linux and macOS started with different places for what lives as long as
/// a session - <c>XDG_RUNTIME_DIR</c>, <c>TMPDIR</c> -, as a command over ssh and one of the desktop's are: .NET keeps a named mutex of the
/// user's own there, so the mutex alone is one for each. Each is a real process, and each row names a lock of its own.
/// </summary>
public sealed class MachineWideLockProcessTests
{
    /// <summary>The child that takes a lock as it is told and holds it until its input says a line (<see cref="HoldFromInside"/>).</summary>
    internal const string Child = "hold-machine-wide-lock";

    /// <summary>The child's way of taking a lock whose files are kept where its last argument says, telling what a command would.</summary>
    internal const string Within = "within";

    /// <summary>The child's way of taking the mutex with no file, as an account with no home does.</summary>
    private const string Alone = "alone";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Two processes started with different places keep each other out: the second is refused while the first holds the lock, and,
    /// waiting for it, holds it once the first lets it go. Red where the mutex alone is the lock.
    /// </summary>
    [Fact]
    public async Task TwoProcessesStartedWithDifferentPlaces_KeepEachOtherOut()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps a named mutex in the user's own objects, whatever the environment.");

        using var temp = new TempDirectory();
        var name = Name(temp);

        using var first = Holder.Start(temp, "a", name, "try");
        Assert.Equal("held", await first.SaysAsync());

        using (var refused = Holder.Start(temp, "b", name, "try"))
        {
            Assert.Equal("refused", await refused.SaysAsync());
        }

        using var waiting = Holder.Start(temp, "b", name, "wait");
        Assert.Equal("waits", await waiting.SaysAsync());

        first.LetGo();
        Assert.Equal("held", await waiting.SaysAsync());

        using var after = Holder.Start(temp, "a", name, "try");
        Assert.Equal("refused", await after.SaysAsync());
    }

    /// <summary>
    /// What the file is for: the mutex alone, taken by two processes started with different places, is held by both at once - by
    /// two started with one place, by the first alone. Red where .NET keeps one named mutex for both, and the file has nothing to add.
    /// </summary>
    [Fact]
    public async Task TheMutexAlone_IsOneForEachPlace()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps a named mutex in the user's own objects, whatever the environment.");

        using var temp = new TempDirectory();
        var name = Name(temp);

        using var first = Holder.Start(temp, "a", name, Alone);
        Assert.Equal("held", await first.SaysAsync());

        using var beside = Holder.Start(temp, "a", name, Alone);
        Assert.Equal("refused", await beside.SaysAsync());

        using var second = Holder.Start(temp, "b", name, Alone);
        Assert.Equal("held", await second.SaysAsync());
    }

    /// <summary>
    /// A holder that is killed lets the lock go, to one that waits and to one that comes after, though a program it started
    /// lives on: nothing of the lock is handed to a program. Red where the lock outlives its holder.
    /// </summary>
    [Fact]
    public async Task AHolderThatIsKilled_LetsItGo_ThoughAProgramItStartedLivesOn()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps a named mutex in the user's own objects, whatever the environment.");

        using var temp = new TempDirectory();
        var name = Name(temp);

        using var first = Holder.Start(temp, "a", name, "try", "starting");
        Assert.Equal("held", await first.SaysAsync());
        using var started = Process.GetProcessById(int.Parse(await first.SaysAsync(), System.Globalization.CultureInfo.InvariantCulture));

        try
        {
            using var waiting = Holder.Start(temp, "b", name, "wait");
            Assert.Equal("waits", await waiting.SaysAsync());

            first.Kill();
            Assert.Equal("held", await waiting.SaysAsync());

            waiting.Kill();

            using var next = Holder.Start(temp, "c", name, "try");
            Assert.Equal("held", await next.SaysAsync());
            Assert.False(started.HasExited);
        }
        finally
        {
            started.Kill();
        }
    }

    private static string Name(TempDirectory temp) => MachineWideMutex.NameFor("test", [temp.Path], ignoreCase: true);

    /// <summary>
    /// The child: takes the lock its first argument names at once (<c>try</c>) or waiting (<c>wait</c>), says <c>waits</c> as it
    /// begins to wait and <c>held</c> or <c>refused</c>, starts a program that lives on and says its id where it is told to, and holds the lock until its
    /// input says a line or ends.
    /// </summary>
    internal static int HoldFromInside(TextWriter output, string[] arguments)
    {
        MachineWideHold? hold;

        if (arguments[1] == Within)
        {
            // Told as a command's session tells it, its files kept where the third argument says.
            using var telling = Waits.TellingTo(told => output.WriteLine(told.Line()));

            try
            {
                using var inside = MachineWideMutex.TryHold(arguments[0], "a test's subject", new MutexOpener(MutexOpener.OfTheSystem.Create, TimeProvider.System) { Locks = () => arguments[2] });

                output.WriteLine(inside is null ? "refused" : "held");
            }
            catch (HarnessException ex)
            {
                output.WriteLine($"exit {ex.ExitCode}");
            }

            return 0;
        }

        if (arguments[1] == "try")
        {
            hold = MachineWideMutex.TryHold(arguments[0], "a test's subject");
        }
        else if (arguments[1] == Alone)
        {
            hold = MachineWideMutex.TryHold(arguments[0], "a test's subject", new MutexOpener(MutexOpener.OfTheSystem.Create, TimeProvider.System) { Locks = () => null });
        }
        else
        {
            var began = MachineWideHold.WaitBegins(arguments[0]);
            var waiting = MachineWideMutex.HoldAsync(arguments[0], "a test's subject", Timeout.InfiniteTimeSpan, CancellationToken.None);

            Task.WaitAny(began, waiting);

            if (began.IsCompleted)
            {
                output.WriteLine("waits");
            }

            hold = waiting.GetAwaiter().GetResult();
        }

        output.WriteLine(hold is null ? "refused" : "held");

        if (hold is null)
        {
            return 0;
        }

        if (arguments.Length > 2)
        {
            var start = new ProcessStartInfo("sleep", ["600"]) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };

            output.WriteLine(Process.Start(start)!.Id);
        }

        Console.In.ReadLine();
        hold.Dispose();

        return 0;
    }

    /// <summary>One such child, its places a directory of its own below the test's.</summary>
    private sealed class Holder(Process process) : IDisposable
    {
        public static Holder Start(TempDirectory temp, string places, params string[] arguments)
        {
            var start = TestHost.StartOf(TestHost.ChildRequest(Child, arguments));
            var place = Directory.CreateDirectory(temp.Combine(places)).FullName;

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(place, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            start.Environment["XDG_RUNTIME_DIR"] = place;
            start.Environment["TMPDIR"] = place;
            start.RedirectStandardInput = true;
            start.RedirectStandardOutput = true;

            return new Holder(Process.Start(start)!);
        }

        /// <summary>The next line it says; <c>ended</c> where it says no more.</summary>
        public async Task<string> SaysAsync() => await process.StandardOutput.ReadLineAsync(Token) ?? "ended";

        public void LetGo() => process.StandardInput.WriteLine();

        /// <summary>Ends it alone, as the system does, and waits for it to have ended.</summary>
        public void Kill()
        {
            process.Kill();
            process.WaitForExit();
        }

        public void Dispose()
        {
            if (!process.HasExited)
            {
                Kill();
            }

            process.Dispose();
        }
    }
}
