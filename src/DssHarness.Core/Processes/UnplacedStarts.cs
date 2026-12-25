using DssHarness.Core.Hosts;

namespace DssHarness.Core.Processes;

/// <summary>
/// The one reading of a start that found no program: the start's <see cref="ExecutableNotFoundException"/> for that
/// program, which shows it missing where it started, turned into the caller's own words for a program it knows missing -
/// never let through in words that drop what the caller's contract says it left undone, nor as a failure the caller never
/// promised. Whether it was there could be established before it started is asked here, of a look made as the start
/// failed (<see cref="IProcessRunner.Locate(string)"/>), and said not established only where that look answers so
/// (<see cref="ProgramFound.Unreadable"/>: a PATH entry that is no whole path, which the start reads where it starts), the
/// start's words kept as why; anywhere else it is missing as one a look found nowhere is - so a caller says it alike
/// whether or not it looked before the start. Every start of such a program reads it here: gh's runs (<c>GhProcess</c>),
/// every git this tool starts - the client's own and the question of git's local variables asked before them, raised in
/// git's words for it missing (<c>GitClient.StartedAsync</c>, <see cref="ProgramMissingException"/>) - the transports that
/// reach a WSL or ssh host (<c>HostCommandRunner</c>) and ssh's host names (<c>SshHostNames</c>). A caller over the owner
/// of such a start reads what that owner said (<see cref="OrSaidMissingAsync"/>): verify-git's (<c>VerifyGitService</c>),
/// the git every command's context is loaded with (<c>HarnessContextLoader</c>) and the git question gh's runs ask first
/// (<c>GhProcess</c>). Each that says it missing as it says one a look found nowhere says it so here (<see cref="Said"/>).
/// </summary>
public static class UnplacedStarts
{
    /// <summary>
    /// What <paramref name="start"/> answers; where it finds no <paramref name="program"/> to start, what
    /// <paramref name="missing"/> makes of it, which may raise the caller's own refusal: given the start's words where a look
    /// asked then answers its place not established (<see cref="ProgramLocation.Unstarted{T}"/>), null where it answers it
    /// nowhere or there - so "could not be established" is said only where no look could establish it. A program another start within
    /// found missing is let through as it came: it is not the one asked about.
    /// </summary>
    /// <typeparam name="T">What the start answers.</typeparam>
    /// <param name="processRunner">Starts it, and looks for it once its start found none.</param>
    /// <param name="program">The program the start starts, as its request names it.</param>
    /// <param name="start">Starts it, and answers what it gave.</param>
    /// <param name="missing">
    /// The caller's own answer for the program missing, given the start's words where its place could not be established;
    /// null where the look answers anything else - it finds it nowhere, or finds it there as the start failed, which found
    /// none all the same.
    /// </param>
    public static async Task<T> OrMissingAsync<T>(IProcessRunner processRunner, string program, Func<Task<T>> start, Func<string?, T> missing)
    {
        ArgumentNullException.ThrowIfNull(processRunner);
        ArgumentException.ThrowIfNullOrWhiteSpace(program);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(missing);

        try
        {
            return await start().ConfigureAwait(false);
        }
        catch (ExecutableNotFoundException exception) when (string.Equals(exception.FileName, program, StringComparison.Ordinal))
        {
            // Asked of the look as every reader of one that started nothing asks it (ProgramLocation.Unstarted): the start's
            // words where whether it is there could not be established, none where the look found it nowhere - or there,
            // where the start found none all the same.
            var located = processRunner.Locate(program);

            return missing(located.There ? null : located.Unstarted<string?>(null, _ => exception.Message.TrimEnd('.')));
        }
    }

    /// <summary>
    /// What <paramref name="start"/> answers - a call over the owner of <paramref name="program"/>'s starts, which reads each
    /// one that found none through <see cref="OrMissingAsync"/> - and where that owner said it missing
    /// (<see cref="ProgramMissingException"/>), what <paramref name="missing"/> makes of what it said, which may raise the
    /// caller's own refusal: so a caller over that owner says it as over the start itself. A program another owner said
    /// missing is let through as it came.
    /// </summary>
    /// <typeparam name="T">What the call answers.</typeparam>
    /// <param name="program">The program its owner starts, as its starts name it.</param>
    /// <param name="start">Calls the owner, and answers what it gave.</param>
    /// <param name="missing">The caller's own answer for the program missing, given what the owner kept (<see cref="ProgramMissingException.Why"/>).</param>
    public static async Task<T> OrSaidMissingAsync<T>(string program, Func<Task<T>> start, Func<string?, T> missing)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(program);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(missing);

        try
        {
            return await start().ConfigureAwait(false);
        }
        catch (ProgramMissingException exception) when (string.Equals(exception.FileName, program, StringComparison.Ordinal))
        {
            return missing(exception.Why);
        }
    }

    /// <summary>
    /// <paramref name="missing"/> - a caller's own words for a program it knows missing - as said where a look found it
    /// nowhere, or found it as the start failed, <paramref name="why"/> null; or where only its start found none and no
    /// look could establish its place, given the start's words, with whether it was there could not be established
    /// before it started said beside: the one saying of a program missing either way, so the same program missing reads
    /// the same wherever it was found so.
    /// </summary>
    /// <param name="missing">The caller's own words for the program missing, with no closing stop.</param>
    /// <param name="why">
    /// What its start said, as <see cref="OrMissingAsync"/> gives it; null where a look found it nowhere, or found it
    /// as the start failed.
    /// </param>
    public static string Said(string missing, string? why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(missing);

        return why is null ? missing : $"{missing}: whether it is there could not be established before it started, and its start found none ({why})";
    }
}
