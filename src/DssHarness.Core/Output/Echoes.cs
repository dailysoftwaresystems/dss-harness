namespace DssHarness.Core.Output;

/// <summary>
/// The echo of a child's output - each line it prints said again where this tool says its own - ended stream by stream at
/// the first line of it that cannot be told: the output that line went to has failed, so each line after it on that stream
/// is passed by, never tried, its failure kept once; the other stream is echoed on while its own output stands. The one
/// rule of it, for a phase's echo (<see cref="Execution.PhaseRunner"/>) and a typed set-up's command's
/// (<see cref="SetUps.SetUpService"/>) alike, so a child that prints without end, once its output has gone, costs the
/// lines it prints and no failure more. Called from both streams' threads, each stream's lines from one.
/// </summary>
internal sealed class Echoes
{
    private bool _outputEnded;
    private bool _errorEnded;

    /// <summary>
    /// Echoes a line of the child's error output where <paramref name="error"/>, else of its output, by
    /// <paramref name="echo"/>, while that stream's echo stands: what it raises ends that stream's echo and is handed to
    /// <paramref name="ended"/>, never raised.
    /// </summary>
    /// <param name="error">Whether the line is of the child's error output.</param>
    /// <param name="echo">Says the line again.</param>
    /// <param name="ended">Given what ended the stream's echo, once.</param>
    public void Echo(bool error, Action echo, Action<Exception> ended)
    {
        ArgumentNullException.ThrowIfNull(echo);
        ArgumentNullException.ThrowIfNull(ended);

        ref var over = ref error ? ref _errorEnded : ref _outputEnded;

        if (Volatile.Read(ref over))
        {
            return;
        }

        try
        {
            echo();
        }
        catch (Exception ex)
        {
            Volatile.Write(ref over, true);
            ended(ex);
        }
    }
}
