namespace DssHarness.Core.Output;

/// <summary>
/// The one keeper of what one command of a typed set-up says beside what it does that could not be told - a line its
/// program printed, echoed; a warning of what its end could not reach; what giving its process slot back said - one per
/// command, whichever way the set-up goes: an <c>up</c> command's kept until that command has ended, then raised, each by
/// what it was (<see cref="UntoldLines"/>); a <c>down</c> command's kept with what bringing the set-up down met, and
/// answered once the last down command has run (<see cref="SetUps.BringingDown.Command"/>). Called from any thread: a
/// command's two streams are read by one each.
/// </summary>
internal interface ICommandLines
{
    /// <summary>
    /// Whether what giving the command's slot back meets is kept whatever ended the command: a down command's, whose every
    /// failure is kept for the down's answer; an up command's only once it exited, or an end but a stop ended it - else it
    /// is raised beside the stop.
    /// </summary>
    bool KeepsEveryGivingBack { get; }

    /// <summary>
    /// Echoes a line of the command's error output where <paramref name="error"/>, else of its output, by
    /// <paramref name="echo"/>: one that cannot be ends that stream's echo (<see cref="Echoes"/>), its failure kept by the
    /// keeper's rule - an <c>up</c> command's as what <paramref name="said"/> names (<see cref="UntoldLines"/>); a
    /// <c>down</c> command's into what bringing the set-up down met, in the failure's own words, <paramref name="said"/>
    /// unread (<see cref="SetUps.BringingDown.Keep"/>).
    /// </summary>
    /// <param name="error">Whether the line is of the error output.</param>
    /// <param name="said">What the line was, in the words it is said by once it could not be told.</param>
    /// <param name="echo">Says the line again.</param>
    void Echo(bool error, Func<string> said, Action echo);

    /// <summary>
    /// Says what <paramref name="said"/> names by <paramref name="say"/>, keeping what that raises by the keeper's rule - an
    /// <c>up</c> command's as what <paramref name="said"/> names, or, where <paramref name="slot"/>, as what giving a process
    /// slot back met (<see cref="UntoldLines"/>); a <c>down</c> command's into what bringing the set-up down met, in the
    /// failure's own words, <paramref name="said"/> and <paramref name="slot"/> unread (<see cref="SetUps.BringingDown.Tell"/>);
    /// whether it was said.
    /// </summary>
    /// <param name="said">What it was, in the words it is said by once it could not be told.</param>
    /// <param name="say">Says it.</param>
    /// <param name="slot">Whether it is giving a process slot back.</param>
    bool Say(Func<string> said, Action say, bool slot = false);

    /// <summary>
    /// What the command could not tell, raised together beside <paramref name="ending"/> once the command has ended;
    /// <see langword="null"/> where nothing was kept for the command itself - a down command's, kept for the down's answer.
    /// </summary>
    /// <param name="ending">What ended the command, where something did.</param>
    Exception? Met(Exception? ending);
}
