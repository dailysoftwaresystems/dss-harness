using System.Runtime.CompilerServices;

namespace DssHarness.Core.Results;

/// <summary>
/// The stopped form of a command's document that a failure it raises carries, for a command whose work had run part way
/// when something it lets through as it came ended it - a set-up's <c>up</c> ended by a line it could not tell: the
/// document then says what the work did by then, which the empty form its front end supplies
/// (<see cref="Application.SessionFrontEnd.Stopped"/>) would lose. Kept beside the failure, never in it, so the failure is read exactly
/// as it came (<see cref="KnownCauses.Meaning"/>) and nothing of it changes; read only by the session of the command
/// it was carried for (<see cref="Application.CommandSession"/>), so a failure that reaches another command answers in that command's
/// own shape.
/// </summary>
public static class RaisedDocuments
{
    /// <summary>The form each failure carries, held as long as the failure is.</summary>
    private static readonly ConditionalWeakTable<Exception, Carried> Kept = new();

    /// <summary>
    /// Has <paramref name="raised"/> carry the stopped form of <paramref name="command"/>'s document, as
    /// <paramref name="document"/> writes it given the code the command exits with and the line it ends on - in place of
    /// any it carried before.
    /// </summary>
    /// <param name="raised">What the command lets through as it came.</param>
    /// <param name="command">The command whose document it is, as its session names it (<see cref="Application.SessionOptions.Command"/>).</param>
    /// <param name="document">Writes the document, given the code and the line.</param>
    public static void Carry(Exception raised, string command, Func<int, string, string> document)
    {
        ArgumentNullException.ThrowIfNull(raised);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentNullException.ThrowIfNull(document);

        Kept.AddOrUpdate(raised, new Carried(command, document));
    }

    /// <summary>
    /// The stopped form of <paramref name="command"/>'s document that <paramref name="raised"/> carries, written with
    /// <paramref name="exitCode"/> and <paramref name="summary"/>; <see langword="null"/> where it carries none for that
    /// command.
    /// </summary>
    /// <param name="raised">What ended the command.</param>
    /// <param name="command">The command it ended.</param>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    internal static string? Of(Exception raised, string command, int exitCode, string summary)
        => Kept.TryGetValue(raised, out var carried) && string.Equals(carried.Command, command, StringComparison.Ordinal)
            ? carried.Document(exitCode, summary)
            : null;

    /// <summary>A form carried: the command's, and how it is written.</summary>
    private sealed record Carried(string Command, Func<int, string, string> Document);
}
