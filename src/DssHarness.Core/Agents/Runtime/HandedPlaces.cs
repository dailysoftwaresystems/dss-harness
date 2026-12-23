using DssHarness.Core.Agents.Policy;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Pages;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// How a step is told where a file the engine handed its conversation is - a continuation's copies, the file of a work's
/// earlier visits, the log of the paths it changed, a red leg's log a leg tool's answer names, a file a <c>read_result</c>
/// refusal names - as its calls' places tell
/// it (<see cref="Calls"/>, the one reading of whether it is told paths): its path to a step that reads files, to any
/// other the id its conversation's results keep the file under (<see cref="KeptResults.Hand"/>). Made by <see cref="Of"/>
/// alone, of the conversation's directory, so a handed file is never named where its <c>read_result</c> does not look.
/// </summary>
public sealed class HandedPlaces
{
    private readonly IFileSystem _fileSystem;
    private readonly string _stepDirectory;

    private HandedPlaces(KeptPlaces calls, IFileSystem fileSystem, string stepDirectory)
        => (Calls, _fileSystem, _stepDirectory) = (calls, fileSystem, stepDirectory);

    /// <summary>How the step is told where its own conversation's calls' whole results are.</summary>
    public KeptPlaces Calls { get; }

    /// <summary>Whether the step is told paths (<see cref="KeptPlaces.Paths"/>).</summary>
    public bool Paths => Calls.Paths;

    /// <summary>
    /// How the step whose ground is <paramref name="ground"/> is told where each file handed it is, each kept by its id
    /// among the results of its conversation, whose step directory is <paramref name="stepDirectory"/>.
    /// </summary>
    /// <param name="ground">The step's ground.</param>
    /// <param name="fileSystem">The file system a handed file's id is kept through.</param>
    /// <param name="stepDirectory">The step's directory, the conversation's results kept there.</param>
    public static HandedPlaces Of(AgentPolicyGround ground, IFileSystem fileSystem, string stepDirectory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(stepDirectory);

        return new(KeptPlaces.OfCalls(ground), fileSystem, stepDirectory);
    }

    /// <summary>Where <paramref name="file"/>, a file the engine handed the conversation, is: its path, or the id it is kept under among the conversation's results.</summary>
    /// <param name="file">The file, absolute.</param>
    /// <param name="id">The id the file is kept under already, a red entry's own (<see cref="Entry"/>); null where it is the file's own.</param>
    public string Handed(string file, string? id = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return Paths ? $"'{file}'" : KeptPlaces.ById(id ?? KeptResults.Hand(_fileSystem, _stepDirectory, file));
    }

    /// <summary>
    /// Keeps the red entry <paramref name="id"/> names among the conversation's results, by the one keeper of an entry
    /// (<see cref="KeptResults.HandEntry"/>), so the step's <c>read_result</c> reads each item of its digest and its log by the
    /// entry's own id: what the entry gives now, and nothing an earlier hand of it kept.
    /// </summary>
    /// <param name="id">The entry's id.</param>
    /// <param name="file">The log, absolute; null where none is handed.</param>
    /// <param name="digest">The digest, whole; null where it is not read.</param>
    public void Entry(string id, string? file, Results.ResultDigest? digest) => KeptResults.HandEntry(_fileSystem, _stepDirectory, id, file, digest);

    /// <summary>
    /// Where <paramref name="copy"/>, a copy the engine made for the conversation, is, as <see cref="Handed"/> says it, where
    /// it stands; null where it does not - a copy never made, its source gone before it was - so nothing names a copy that
    /// is not there.
    /// </summary>
    /// <param name="copy">The copy, absolute.</param>
    public string? Standing(string copy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(copy);

        return _fileSystem.IsFileOrUnlooked(copy) ? Handed(copy) : null;
    }

    /// <summary>Where <paramref name="file"/>, a file the engine handed the conversation, is, and what gives it page by page: <c>view_file</c> by its path, or <c>read_result</c> by its id.</summary>
    /// <param name="file">The file, absolute.</param>
    public string Paged(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return Paths ? $"'{file}', which {AgentTools.ViewFile} gives page by page" : Handed(file);
    }

    /// <summary>
    /// The first page of a call's result another conversation made - the asking step's, an earlier visit's - as the
    /// conversation these places are of is given it from <paramref name="copy"/>, the copy handed it for its record - with
    /// the blocks copied beside it: laid from the file by the one place a result's pages are laid, a page of it held at once
    /// (<see cref="KeptResults.FirstPageInPlace"/>), under the id this conversation's <c>read_result</c> reads the copy by
    /// (<see cref="KeptResults.Hand"/>) and its pages kept there, its header naming that id and, to a step told
    /// paths, the copy - never the asking conversation's file or call id, which the stored text's header names. Null where
    /// the copy is one page, given whole as the stored text holds it and naming no place, or is not there.
    /// </summary>
    /// <param name="copy">The copy of the call's whole result, absolute.</param>
    public string? Replayed(string copy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(copy);

        if (!_fileSystem.IsFileOrUnlooked(copy))
        {
            return null;
        }

        // The id is kept - its pointer written once - only where the page names it.
        var first = KeptResults.Of(_fileSystem, _stepDirectory).FirstPageInPlace(KeptResults.HandedId(_stepDirectory, copy), copy, Calls);

        if (first is not null)
        {
            _ = KeptResults.Hand(_fileSystem, _stepDirectory, copy);
        }

        return first;
    }

    /// <summary>What a refusal names a file by where the step's policy keeps it from the file (<see cref="Unread"/>): no place.</summary>
    public const string UnreadUnnamed = "a file its policy keeps it from";

    /// <summary>What a refusal names the conversation's stored stream by to a step not told its path (<see cref="Unread"/>).</summary>
    public const string UnreadStream = "this conversation's stored stream";

    /// <summary>
    /// What a red entry's <c>log</c> - a leg tool's answer's, a prompt's - names
    /// <paramref name="file"/> by, a file the engine made for the conversation or reads for it: its path, to a step told paths
    /// whose roots and policy let it read the file; the id <c>read_result</c> reads it by to any other
    /// (<see cref="KeptResults.Hand"/>) - never a path a step cannot open; and nothing where the step's policy keeps it from
    /// the file (<see cref="FileReach.Denied"/>), a leg tool's answer giving its last lines beside it then.
    /// </summary>
    /// <param name="file">The file, absolute.</param>
    /// <param name="reach">How the step may reach the file.</param>
    /// <param name="id">The id the file is kept under already, a red entry's own (<see cref="KeptResults.EntryId"/>); null where it is the file's own.</param>
    public string? Named(string file, FileReach reach, string? id = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return reach switch
        {
            FileReach.Denied => null,
            FileReach.Opened when Paths => file,
            _ => id ?? KeptResults.Hand(_fileSystem, _stepDirectory, file),
        };
    }

    /// <summary>
    /// <paramref name="unread"/>, a file of the conversation's results - a result's, the continuation record's, a handed
    /// file, the stored stream read for a message - that does not read, said with the file named as the step is told where a
    /// file is: its path, the id it was asked by, or no place where the policy keeps it from it (<see cref="UnreadUnnamed"/>),
    /// and the stored stream, which no id gives, as that (<see cref="UnreadStream"/>) - then the line it stopped at, where it
    /// reads a line at a time, and why. No id is made for a refusal: one nobody was given would be refused alike.
    /// </summary>
    /// <param name="unread">What the file's reader refused.</param>
    /// <param name="reach">How the step may reach the file.</param>
    /// <param name="id">The id the file, or a message of it, was asked by.</param>
    public string Unread(TextUnread unread, FileReach reach, string id)
    {
        ArgumentNullException.ThrowIfNull(unread);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        return unread.SaidAs(reach switch
        {
            FileReach.Denied => UnreadUnnamed,
            FileReach.Opened when Paths => $"'{ReportText.Printable(unread.File)}'",
            _ when string.Equals(unread.File, Path.Combine(_stepDirectory, StoredStream.FileName), StringComparison.Ordinal) => UnreadStream,
            _ => $"'{ReportText.Printable(id)}'",
        });
    }

    /// <summary><paramref name="said"/>, which says what is copied beside a file, to a step told paths alone: no other opens a copy by where it is.</summary>
    /// <param name="said">What is said of the copies.</param>
    public string Beside(string said)
    {
        ArgumentNullException.ThrowIfNull(said);

        return Paths ? said : string.Empty;
    }
}
