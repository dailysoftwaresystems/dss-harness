using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The run of a tool that is asked while it runs (<see cref="DssHarness.Core.Codebase.ToolServers.ToolServer"/>), run for real to its end and then said to have ended unwell, which no machine can be made to do on
/// demand. A tool let go has its input closed and is stopped, both at once: it ends by its input or by the stop, whichever it meets first, and its end is unwell either way. One that ended before it was let go
/// ended as it did, and is handed on.
/// </summary>
internal static class EndsUnwell
{
    /// <summary>What a tool let go ends by.</summary>
    internal enum By
    {
        /// <summary>Its input's end or the stop, whichever it meets first, as on any machine.</summary>
        Either,

        /// <summary>Its input's end: the stop does not reach it.</summary>
        ItsInput,

        /// <summary>The stop: its input stays open until it has gone.</summary>
        TheStop,
    }

    /// <summary>Runs <paramref name="request"/> by <paramref name="inner"/>, and raises what <paramref name="fails"/> gives once the tool, let go, has ended.</summary>
    /// <param name="inner">Runs it.</param>
    /// <param name="request">The tool, its input written by its client until it is let go.</param>
    /// <param name="fails">What its end raises, once it has ended.</param>
    /// <param name="by">What it ends by.</param>
    /// <param name="cancellationToken">The stop.</param>
    public static async Task<ProcessResult> RunAsync(IProcessRunner inner, ProcessRequest request, Func<Task<Exception>> fails, By by, CancellationToken cancellationToken)
    {
        var input = request.StandardInput!;
        var letGo = false;

        // Its client writes until it lets the tool go, and only then is the input closed: so a tool that read its input's end was let go before.
        var run = request with
        {
            StandardInput = ChildInput.WrittenBy((stream, exited) =>
            {
                input.WriteTo(stream, exited);
                Volatile.Write(ref letGo, !exited.IsCancellationRequested);

                if (by is By.TheStop)
                {
                    exited.WaitHandle.WaitOne();
                }
            }),
        };

        try
        {
            var ended = await inner.RunAsync(run, by is By.ItsInput ? TestContext.Current.CancellationToken : cancellationToken);

            if (!Volatile.Read(ref letGo))
            {
                return ended;
            }
        }
        catch (OperationCanceledException)
        {
            // Ended by the stop.
        }

        throw await fails();
    }
}
