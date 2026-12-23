namespace DssHarness.Core.Execution;

/// <summary>
/// The way out of a holder this process cannot ask after - another machine's, or the other system's of this one - that a
/// refusal or a wait names (<see cref="ProcessHolders.ElsewhereNote(IProcessIdentity, string, string?, WayOut)"/>): the
/// one owner of which it names. <c>--force-lock</c> only where the asking command has that option - build, test, run,
/// check-mutations and prove-affected-tests - since naming it to any other sends the reader to an option it lacks;
/// otherwise every file the holder is kept in - a hold on a host's copy in this machine's record of the holds and the
/// tree's own lock file - each to be removed once that holder has ended, as removing fewer leaves it held - or the claim on
/// a record both systems change, removed once its holder has ended or, where it can be read, is known to hold nothing
/// (<see cref="When"/>), with what removing it does, in the words of that file's own owner.
/// </summary>
public sealed class WayOut
{
    /// <summary>Each file whose removal frees the holder, with what removing it does; none for <see cref="ForceLock"/>.</summary>
    private readonly IReadOnlyList<(string File, string Removing)> _files;

    /// <summary>When a file may be removed, a clause.</summary>
    private readonly string _when;

    private WayOut(IReadOnlyList<(string File, string Removing)> files, string when = "once it has ended") => (_files, _when) = (files, when);

    /// <summary>The way out of a command that has <c>--force-lock</c>: that option, which takes the holder.</summary>
    public static WayOut ForceLock { get; } = new([]);

    /// <summary>
    /// The way out a command asking with <paramref name="force"/> has of a holder kept in every one of
    /// <paramref name="files"/>: <c>--force-lock</c> where that command has the option, given or not, else each file removed
    /// (<see cref="Removing(IReadOnlyList{string}, string)"/>). The one choice between the two, for a lock's holder and a
    /// directory's owner alike.
    /// </summary>
    /// <param name="force">What the asking command's <c>--force-lock</c> comes to.</param>
    /// <param name="files">Every file the holder is kept in.</param>
    /// <param name="removing">What removing one does, a sentence beginning "Removing it", as those files' owner says it.</param>
    public static WayOut Of(LockForce force, IReadOnlyList<string> files, string removing)
        => force == LockForce.Unoffered ? Removing(files, removing) : ForceLock;

    /// <summary>
    /// The way out of a command that has no <c>--force-lock</c>: <paramref name="file"/> removed once the holder has
    /// ended, <paramref name="removing"/> saying what removing it does, as its owner says it.
    /// </summary>
    /// <param name="file">The file whose removal frees what the holder holds.</param>
    /// <param name="removing">What removing it does, a sentence beginning "Removing it", as that file's owner says it.</param>
    public static WayOut Removing(string file, string removing) => Removing([file], removing);

    /// <summary>
    /// The way out of a command that has no <c>--force-lock</c>, of a holder kept in every one of <paramref name="files"/>:
    /// each removed once the holder has ended - removing fewer leaves it held by the rest - <paramref name="removing"/>
    /// saying what removing each does, as their owner says it.
    /// </summary>
    /// <param name="files">Every file the holder is kept in, each of which its removal frees it from.</param>
    /// <param name="removing">What removing one does, a sentence beginning "Removing it", as those files' owner says it.</param>
    public static WayOut Removing(IReadOnlyList<string> files, string removing)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentException.ThrowIfNullOrWhiteSpace(removing);

        if (files.Count == 0)
        {
            throw new ArgumentException("A way out by removal names at least one file.", nameof(files));
        }

        foreach (var file in files)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(file);
        }

        return new WayOut([.. files.Select(file => (file, removing))]);
    }

    /// <summary>The way out as the end of a note says it, after "whether it still runs;".</summary>
    internal string Said
        => _files.Count == 0
            ? "--force-lock takes it"
            : $"{_when}, " + string.Join(", and ", _files.Select(one => $"'{one.File}' may be removed: {char.ToLowerInvariant(one.Removing[0])}{one.Removing[1..].TrimEnd('.')}"));

    /// <summary>
    /// This way out with each file removed <paramref name="when"/>, rather than once the holder has ended: for a holder that may
    /// run on and hold nothing, whose end alone would never come where it waits on what the reader holds.
    /// </summary>
    /// <param name="when">When a file may be removed, a clause.</param>
    internal WayOut When(string when) => new(_files, when);
}
