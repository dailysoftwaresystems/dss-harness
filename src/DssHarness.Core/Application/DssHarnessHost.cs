using DssHarness.Core.Output;
using Microsoft.Extensions.DependencyInjection;

namespace DssHarness.Core.Application;

/// <summary>
/// Begins the operations of this tool, one session each: one provider, one output, one id, one run - which is what
/// the command line has always given every invocation, and what a graphical front end gives every command it runs and
/// every step an orchestrator run starts.
/// </summary>
/// <remarks>
/// One per process, holding nothing of any operation: machine-wide state - the run lock, admission - is shared on
/// purpose and already excludes by host, tree and variant. The ends that operations begun as steps of a run leave to
/// their run are routed here, by the run's id, so a session need know nothing of the one it is a step of beyond its
/// id; an operation takes them once, as its own end, and none is handed to it after that.
/// </remarks>
public sealed class DssHarnessHost
{
    /// <summary>What the program does last, whatever its command came to: what this process told every other of its launches is taken back (<see cref="Git.GitWorkRecords.LeaveAll"/>).</summary>
    public static void ProcessEnds() => Git.GitWorkRecords.LeaveAll();

    private readonly Func<SessionOptions, OperationId, IServiceProvider> _services;
    private readonly Lock _gate = new();

    /// <summary>
    /// The operations begun and not yet ended, each with the ends handed to it so far: an operation not here takes no
    /// end, since nothing would ever run it.
    /// </summary>
    private readonly Dictionary<OperationId, List<Func<Task>>> _open = [];

    /// <summary>Begins the host.</summary>
    /// <param name="services">
    /// Builds the services of an operation, given what it is asked and its id - which everything its output publishes is
    /// stamped with, so the id is the operation's before anything of it is built. The tool's own registrations build them
    /// for a front end that supplies only its prompt (<see cref="Composition.ServiceRegistration.Host"/>).
    /// </param>
    public DssHarnessHost(Func<SessionOptions, OperationId, IServiceProvider>? services = null)
    {
        _services = services ?? ((_, _) => throw new InvalidOperationException("this host was built with no services."));
    }

    /// <summary>Begins one operation.</summary>
    /// <param name="options">What the operation is asked and how it runs.</param>
    /// <param name="frontEnd">What the front end supplies: where the operation writes, who it may ask, and its document's stopped form.</param>
    /// <returns>The operation's session.</returns>
    /// <exception cref="InvalidOperationException">The options contradict themselves or the front end, refused before any service is built.</exception>
    /// <exception cref="NotSupportedException">An option or a part of the front end this build does not honour yet, refused before any service is built.</exception>
    public CommandSession Begin(SessionOptions options, SessionFrontEnd? frontEnd = null)
    {
        CommandSession.RequireHonoured(options, frontEnd);

        var id = OperationId.New();
        var services = _services(options, id);

        try
        {
            return new(this, options, frontEnd, services, id);
        }
        catch
        {
            // A session that could not begin owns nothing it was built: what was built for it goes now.
            (services as IDisposable)?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Writes through the output an operation asked as <paramref name="options"/> say would write through, without
    /// beginning it: for a front end that answers before any operation could begin - a command line its parser refused -
    /// told as every line that operation would write is told, a host answering another machine writing its home as
    /// <c>~</c>. Nothing else of it is run, and what was built for it is disposed once <paramref name="write"/> is done.
    /// </summary>
    /// <param name="options">What the operation would have been asked and how it would have run.</param>
    /// <param name="write">What to write.</param>
    /// <exception cref="InvalidOperationException">The options contradict themselves, refused before any service is built.</exception>
    /// <exception cref="NotSupportedException">An option this build does not honour yet, refused before any service is built.</exception>
    public async Task WriteUnbegunAsync(SessionOptions options, Action<IHarnessOutput> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        CommandSession.RequireHonoured(options, frontEnd: null);

        var services = _services(options, OperationId.New());

        try
        {
            write(services.GetRequiredService<IHarnessOutput>());
        }
        finally
        {
            switch (services)
            {
                case IAsyncDisposable asynchronous:
                    await asynchronous.DisposeAsync().ConfigureAwait(false);
                    break;
                case IDisposable disposable:
                    disposable.Dispose();
                    break;
            }
        }
    }

    /// <summary>Opens an operation to the ends its own steps hand it, from its beginning until its own end takes them.</summary>
    /// <param name="operation">The operation beginning.</param>
    internal void Open(OperationId operation)
    {
        lock (_gate)
        {
            _open.Add(operation, []);
        }
    }

    /// <summary>
    /// Hands an operation's end to the operation it is a step of, to be awaited however that operation ended - never
    /// cut short by this one finishing - where that operation is still open to it.
    /// </summary>
    /// <param name="outer">The operation the end belongs to.</param>
    /// <param name="end">The end.</param>
    /// <returns>
    /// Whether <paramref name="outer"/> took the end; false where it has already taken its ends, or is no operation of
    /// this host's, and the end is its own operation's to run at once.
    /// </returns>
    internal bool Defer(OperationId outer, Func<Task> end)
    {
        ArgumentNullException.ThrowIfNull(end);

        lock (_gate)
        {
            if (!_open.TryGetValue(outer, out var ends))
            {
                return false;
            }

            ends.Add(end);
            return true;
        }
    }

    /// <summary>Takes every end handed to an operation, for its own end to await, and closes it to any more.</summary>
    /// <param name="outer">The operation the ends were handed to.</param>
    /// <returns>The ends, in the order they were handed.</returns>
    internal IReadOnlyList<Func<Task>> TakeDeferred(OperationId outer)
    {
        lock (_gate)
        {
            return _open.Remove(outer, out var ends) ? ends : [];
        }
    }
}
