using System.Text.Json.Nodes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Output;

/// <summary>
/// One member of a listing that could not be read: named with why and the way on, beside every one that reads - a run of an
/// older shape, a record that does not read, a place this process cannot look into - so one bad record never hides the
/// others. The one owner of what a listing of an orchestrator's runs, and of side-tasks, says of such a one: its line, its
/// entry of the document's <c>unreadable</c>, the end of the summary, and the code the listing ends in.
/// </summary>
/// <param name="Name">Its name.</param>
/// <param name="Directory">Where it is kept.</param>
/// <param name="Why">Why it cannot be read, as a command on it by its name is refused with it.</param>
/// <param name="Code">The code its read ended in.</param>
/// <param name="Next">What can be done with it.</param>
public sealed record ListedUnread(string Name, string Directory, string Why, int Code, string Next)
{
    /// <summary>The member <paramref name="name"/>, whose read met <paramref name="met"/>, one a listing answers rather than raises (<see cref="KnownCauses.UnplacedOrPlace"/>).</summary>
    /// <param name="name">Its name.</param>
    /// <param name="directory">Where it is kept.</param>
    /// <param name="met">What its read met.</param>
    /// <param name="again">The command that looks at it again, as a line says it.</param>
    /// <param name="deletes">What takes it away, as a line says it; null where nothing may: something still works in it, its record is what its deletion reads, or that could not be told.</param>
    public static ListedUnread Of(string name, string directory, Exception met, string again, string? deletes)
    {
        var meaning = KnownCauses.MeaningAmong(met);
        return new(name, directory, meaning.Message, meaning.ExitCode, WayOn(met, again, deletes));
    }

    /// <summary>
    /// The way on past <paramref name="met"/>, by the one rule of it: what this process could not read just now - a file
    /// another program holds, one it is denied (<see cref="HarnessExit.FileFailed"/>) - is looked at again, never deleted, for
    /// nothing says it is broken; one refused for what it holds is put right, or deleted where that may be - never for a
    /// place the look could not see past, which says nothing of what is there.
    /// </summary>
    /// <param name="met">What the read met.</param>
    /// <param name="again">The command that looks at it again, as a line says it.</param>
    /// <param name="deletes">What takes it away, as a line says it; null where nothing may.</param>
    public static string WayOn(Exception met, string again, string? deletes)
    {
        var parts = KnownCauses.EachKept(met).Select(KnownCauses.Meaning).ToList();

        return parts.Any(part => part.ExitCode == HarnessExit.FileFailed)
            ? $"it could not be read just now, as while another program holds it: {again} looks at it again"
            : deletes is null || parts.Any(part => part.Untold is not null) ? $"put right what it names, then {again} looks at it again"
            : $"put right what it names, or {deletes}";
    }

    /// <summary>The code a listing ends in over <paramref name="unread"/>: the highest one was left with, as a listing of the copies hosts keep ends (<see cref="Worktrees.HostCopyListing.ExitCode"/>); done where every member read.</summary>
    /// <param name="unread">Those that did not read.</param>
    public static int CodeOf(IReadOnlyList<ListedUnread> unread) => unread.Select(one => one.Code).DefaultIfEmpty(HarnessExit.Success).Max();

    /// <summary><paramref name="summary"/>, the line a listing ends on, with those that did not read named.</summary>
    /// <param name="summary">The line of those that read.</param>
    /// <param name="unread">Those that did not read.</param>
    /// <param name="noun">What each is, in one word.</param>
    public static string Said(string summary, IReadOnlyList<ListedUnread> unread, string noun)
        => unread is { Count: > 0 }
            ? $"{summary}; {ReportText.Counted(unread.Count, noun)} could not be read: {string.Join(", ", unread.Select(one => $"'{one.Name}'"))}"
            : summary;

    /// <summary>Its line in a listing.</summary>
    public string Line => $"{Name}  unreadable: {ReportText.Sentence(Why)} Next: {Next}";

    /// <summary>Puts those that did not read into a listing's document, as its <c>unreadable</c>: left out where every one read, so that document is what it always was.</summary>
    /// <param name="document">The listing's document.</param>
    /// <param name="unread">Those that did not read.</param>
    public static JsonObject Into(JsonObject document, IReadOnlyList<ListedUnread> unread)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(unread);

        if (unread.Count > 0)
        {
            document["unreadable"] = new JsonArray([.. unread.Select(one => (JsonNode?)new JsonObject
            {
                ["name"] = one.Name,
                ["directory"] = one.Directory,
                ["why"] = one.Why,
                ["next"] = one.Next,
                ["exitCode"] = one.Code,
            })]);
        }

        return document;
    }
}
