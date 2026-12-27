using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using DssHarness.Core.Platform;

namespace DssHarness.BuildTool;

/// <summary>
/// Runs one compiler's command line after command line in this process, each as a start of it would: the compiler loaded once, and by it, for each run, the analyzers its command line names, from their files as they stand
/// then and in load contexts of that run's own (Roslyn's <c>AnalyzerAssemblyLoader</c>, one for each folder), so two runs may load two versions of one generator, or of what it loads, and none meets what another's kept in a
/// static member. The runtime never lets go of those, so once they have taken <see cref="Full"/> the answer says so, and whoever asked begins the program anew. What a run left of the process itself - its folder and its variables (<see cref="Conversation"/>), its console, its cultures - is as it was for the next. One that ends the process ends this program, and
/// one that waits for ever has it end itself (<see cref="Watched"/>): whoever asked runs that command line by a start of the compiler's own.
/// </summary>
internal sealed class CompilerCalls(string compiler)
{
    /// <summary>How long a run may take next to no processor time before it is held to wait for ever. No limit of a run that works, and of none its own start is given: that one waits as long as it does.</summary>
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(30);

    /// <summary>The processor time over <see cref="Idle"/> below which a run does nothing: more than this program's own looking takes.</summary>
    private static readonly TimeSpan Nothing = TimeSpan.FromSeconds(0.1);

    /// <summary>How much more memory than after its first run the program takes before its next is better another's: a new one takes about two seconds to load what each run needs, once for some sixty runs of the SDK's own generators.</summary>
    private const long Full = 512L << 20;

    /// <summary>Says what memory this process holds: that and not what is resident, which a system short of memory makes less while each run's is held (<see cref="ProcessKernel.OwnMemory()"/>).</summary>
    private readonly ProcessKernel _kernel = new(new HostPlatform());

    /// <summary>The memory it took after its first run; null before that.</summary>
    private long? _first;

    /// <summary>The error stream this program was started with, which says why it ended.</summary>
    private readonly TextWriter _error = Console.Error;

    private readonly (CultureInfo? Culture, CultureInfo? Words) _cultures = (CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture);

    private MethodInfo? _main;

    /// <summary>Writes what <paramref name="question"/> asks, as members of the object begun; or why it is not answered.</summary>
    public string? Answer(Question question, Utf8JsonWriter to)
    {
        _main ??= Loaded();

        switch (question.Method)
        {
            case "ready":
                return null;
            case "compile":
                Compile(question.Arguments, to);
                return null;
            case var other:
                return $"'{other}' is not answered here";
        }
    }

    /// <summary>The compiler's own beginning, loaded with what stands beside it, and the process said to be of it, as under its own start.</summary>
    private MethodInfo Loaded()
    {
        var folder = Path.GetDirectoryName(compiler)!;
        AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", folder + Path.DirectorySeparatorChar);
        var loaded = new Beside(compiler).LoadFromAssemblyPath(compiler);
        Assembly.SetEntryAssembly(loaded);
        return loaded.EntryPoint ?? throw new InvalidOperationException($"'{compiler}' is no program");
    }

    private void Compile(List<string> arguments, Utf8JsonWriter to)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);

        Console.SetIn(TextReader.Null);
        Console.SetOut(output);
        Console.SetError(error);
        (CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture) = _cultures;

        // A thread of its own: what a generator sets of the one it runs on ends with it. What the run raises is the task's, raised again once it is asked.
        var run = new Task<int>(() => Ended(_main!.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [arguments.ToArray()], null)));
        Watched(() => run.RunSynchronously(TaskScheduler.Default));

        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);

        // Each file the compiler still holds open is let go of before whoever asked goes on: a reference of the next build's may be written again. Watched
        // too, on a thread of its own, the run's gone: a finalizer of a generator's may wait for ever, which under a start none is run to do.
        Watched(static () =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        });

        to.WriteNumber("exit", run.GetAwaiter().GetResult());
        to.WriteString("output", output.ToString());
        to.WriteString("error", error.ToString());

        var taken = _kernel.OwnMemory();

        if (taken - (_first ??= taken) > Full)
        {
            to.WriteBoolean("full", true);
        }

        static int Ended(object? with) => with switch
        {
            int exit => exit,
            Task<int> ending => ending.GetAwaiter().GetResult(),
            _ => throw new InvalidOperationException($"it ended with '{with}', which is no exit code"),
        };
    }

    /// <summary>
    /// Does <paramref name="work"/> on a thread of its own, and waits for it as long as the process works. One that takes next to no processor time for <see cref="Idle"/> waits for something that may never come - what an earlier run in this process
    /// left among it -, and a thread cannot be ended: the program says so and ends, at once, whatever a generator would do at its end.
    /// </summary>
    /// <param name="work">What is done, which raises nothing.</param>
    private void Watched(ThreadStart work)
    {
        var working = new Thread(work) { IsBackground = true };
        working.UnsafeStart();
        var (worked, since) = (Environment.CpuUsage.TotalTime, Stopwatch.GetTimestamp());

        while (!working.Join(TimeSpan.FromSeconds(1)))
        {
            if (Environment.CpuUsage.TotalTime is var now && now - worked > Nothing)
            {
                (worked, since) = (now, Stopwatch.GetTimestamp());
            }
            else if (Stopwatch.GetElapsedTime(since) > Idle)
            {
                _error.WriteLine($"error: a run of the compiler did nothing for {Idle.TotalSeconds.ToString(CultureInfo.InvariantCulture)} seconds");
                _error.Flush();
                Process.GetCurrentProcess().Kill();
            }
        }
    }

    /// <summary>The compiler, with each assembly beside it that it names; what is not there is the runtime's.</summary>
    private sealed class Beside(string file) : AssemblyLoadContext("compiler")
    {
        private readonly AssemblyDependencyResolver _beside = new(file);

        protected override Assembly? Load(AssemblyName assemblyName) => _beside.ResolveAssemblyToPath(assemblyName) is { } at ? LoadFromAssemblyPath(at) : null;
    }
}
