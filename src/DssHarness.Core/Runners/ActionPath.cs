using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Runners;

/// <summary>
/// Where a runner's action file lives, and what a runner's <c>action</c> key may name.
/// </summary>
/// <remarks>
/// <para>
/// One directory per action: <c>actions/&lt;name&gt;/&lt;name&gt;.yml</c>. A <c>run</c> line is a
/// program and its arguments with no shell, so anything that is not a one-liner — a program, a
/// fixture, a data table — has to live in a file. A flat directory gives that file nowhere to live
/// that is obviously owned by the action it belongs to, and two actions' supporting files would sit
/// side by side with nothing saying which belonged to which.
/// </para>
/// <para>
/// The rules are split in two on purpose. <see cref="Problem"/> reads a spelling and nothing else,
/// so the configuration reader can apply it with no file system at hand and <c>legs</c> and
/// <c>run</c> refuse the same file for the same reason. <see cref="Resolve"/> adds what only the
/// file system knows: that the path stays inside the actions directory once every link along it is
/// followed, and that the file is there.
/// </para>
/// </remarks>
public static class ActionPath
{
    /// <summary>The extension an action file carries, and the one a refusal suggests.</summary>
    public const string Extension = ".yml";

    /// <summary>The other spelling of <see cref="Extension"/>, equally valid.</summary>
    public const string AlternateExtension = ".yaml";

    /// <summary>Both spellings, in the order a refusal lists them.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [Extension, AlternateExtension];

    /// <summary>
    /// What is wrong with <paramref name="action"/> as a runner's <c>action</c> value, or
    /// <see langword="null"/> when nothing is.
    /// </summary>
    /// <remarks>
    /// Spelling only: this decides nothing that needs a file system, so the configuration reader
    /// applies it when the file is read rather than when a runner is finally invoked. Every refusal
    /// names the path the runner should have had, because a rule stated without its remedy leaves
    /// the reader guessing at a layout the message already knows.
    /// </remarks>
    /// <param name="action">The value of a runner's <c>action</c> key.</param>
    public static string? Problem(string? action)
    {
        if (string.IsNullOrWhiteSpace(action))
        {
            return $"is empty; it names an action file, as '{Expected("<name>")}'";
        }

        // Rooted first, by every platform's rules: a Windows drive letter written on Linux would
        // otherwise read as an ordinary directory name, and a configuration would mean two
        // different things on two machines.
        if (PlatformPaths.IsRootedOnAnyPlatform(action))
        {
            return $"'{action}' is an absolute path; it names a file inside the actions "
                + $"directory, as '{Expected("<name>")}'";
        }

        var segments = PathPatterns.Slashed(action).Split('/');

        if (segments.Any(segment => segment is ".." or "." or ""))
        {
            return $"'{action}' does not name a file inside the actions directory; it is "
                + $"'{Expected("<name>")}', without '.' or '..'";
        }

        // Every segment but the last names a directory outright; the last names the file, whose
        // stem is the directory an action of that name owns - so 'build.yml' is caught here too,
        // rather than falling through to a refusal whose suggested remedy this rule also refuses.
        var owned = segments[..^1].Append(Path.GetFileNameWithoutExtension(segments[^1]));

        if (owned.FirstOrDefault(Reserved) is { } reserved)
        {
            // Every action already owns two directories of these names, at whatever depth it is
            // grouped: its working space and what it keeps. A directory called one of them under
            // 'actions' would be that and an action at once - and the ignore rules that keep a
            // run's output out of git are written for the names, so an action called one of them
            // would have its own file ignored and never be committed at all.
            return $"'{action}' has a directory called '{reserved}'; every action already owns a "
                + $"'{HarnessLayout.ActionBuildDirectoryName}' for its working space and an "
                + $"'{HarnessLayout.ActionArtifactsDirectoryName}' for what it keeps, so neither "
                + $"name can also be an action or group one. Call it something else, as "
                + $"'{Expected("<name>")}'";
        }

        if (segments.Length < 2)
        {
            // One segment is the flat spelling this layout replaced: a file with no directory of
            // its own. The remedy is built from whatever the author was trying to name.
            var name = NameFrom(segments);

            return $"'{action}' is not an action file; each action owns one directory, so its file "
                + $"is '{Expected(name)}'";
        }

        // Everything above the last two segments groups actions and is the author's to arrange.
        // What identifies an action is the file carrying its own directory's name, so the two
        // segments that decide that are the last two, whatever is above them.
        var directory = segments[^2];
        var file = segments[^1];
        var grouping = string.Join('/', segments[..^2]);

        if (!Extensions.Any(extension => file.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
        {
            return $"'{action}' does not end in '{string.Join("' or '", Extensions)}'; it is "
                + $"'{Under(grouping, Expected(directory))}'";
        }

        var stem = Path.GetFileNameWithoutExtension(file);

        return string.Equals(stem, directory, StringComparison.Ordinal)
            ? null
            : $"'{action}' names directory '{directory}' but file '{file}'; an action's file carries "
                + $"its directory's name, so it is '{Under(grouping, Expected(directory))}' or "
                + $"'{Under(grouping, Expected(stem))}'";
    }

    /// <summary>
    /// How an action named <paramref name="name"/> is spelled, as a refusal shows it.
    /// </summary>
    /// <param name="name">The action's directory name.</param>
    public static string Expected(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return $"{name}/{name}{Extension}";
    }

    /// <summary>
    /// Whether <paramref name="segment"/> is one of the two names every action's own directory
    /// already holds.
    /// </summary>
    /// <param name="segment">One segment of a runner's <c>action</c> value.</param>
    /// <remarks>
    /// Compared without case, because the refusal has to hold on a file system that does not
    /// distinguish them: on Windows an action called <c>Build</c> would occupy the same directory
    /// as the working space and the two would silently be one.
    /// </remarks>
    public static bool Reserved(string segment)
        => string.Equals(segment, HarnessLayout.ActionBuildDirectoryName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(segment, HarnessLayout.ActionArtifactsDirectoryName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A suggested spelling kept where the author put it, so a remedy for a nested action does not
    /// silently propose moving it to the top of the actions directory.
    /// </summary>
    /// <param name="grouping">The directories above the action's own, or empty.</param>
    /// <param name="expected">The action's own two segments.</param>
    private static string Under(string grouping, string expected)
        => grouping.Length == 0 ? expected : $"{grouping}/{expected}";

    /// <summary>
    /// The action's own directory, relative to the actions directory, for a configured
    /// <paramref name="action"/> whose spelling has been accepted.
    /// </summary>
    /// <param name="action">The value of a runner's <c>action</c> key.</param>
    /// <remarks>
    /// Everything but the file name. A step that runs in its action's own directory has to reach
    /// the directory that is actually there, which for a grouped action is several segments deep;
    /// taking only the last one would send it to a directory at the top of the actions tree that
    /// nothing created.
    /// </remarks>
    public static string DirectoryOf(string action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        // Read as the configuration reads the action's path, as its check reads it: either slash parts its names.
        var segments = PathPatterns.Slashed(action).Split('/');

        return string.Join('/', segments[..^1]);
    }

    /// <summary>
    /// The full path of the action file <paramref name="action"/> names, once every link along it is followed and it is
    /// confirmed to be inside the actions directory <paramref name="actions"/> names, the file is there, and no directory above it is an action.
    /// The action arrives spelled: its spelling is checked once, where the configuration that declares it is read
    /// (<see cref="Problem"/>, by <c>HarnessConfigValidator</c> through <c>JsonConfigStore.Parse</c>), the door every action
    /// read passes - the tree's file, and a commit's written out - and never again here.
    /// </summary>
    /// <remarks>
    /// Containment is checked after the links are followed, not before. Resolving a name against the
    /// actions directory and running whatever is there would let a runner read, and then run, a file
    /// from anywhere on the machine; only files a reviewer sees in this directory may declare what a
    /// runner does, and a link is exactly how a file elsewhere comes to appear here. A subdirectory
    /// of the actions directory is as reviewable as the directory itself, which is why the shape
    /// this layout requires is allowed through while everything leaving the directory is not.
    /// </remarks>
    /// <param name="actions">
    /// Where the actions are read from: the tree's actions directory, or a commit's written out, where a leg tool's call
    /// reads it - the path to the action followed there by the commit's links, none of which are on the disk
    /// (<see cref="CommittedHarness.ActionAt"/>) - by the one rule of a link, as the file system follows the tree's - and
    /// each place a refusal names said as the commit's file (<see cref="CommittedHarness.Named"/>).
    /// </param>
    /// <param name="action">The value of a runner's <c>action</c> key, as the configuration's reader accepted it.</param>
    /// <param name="fileSystem">Follows the links along the path.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    /// <exception cref="HarnessException">
    /// The path leaves the actions directory, the file is absent, a directory above it is an action, or a name of the
    /// commit on its way, or one its directory holds - a link, or a name not in UTF-8 - is refused.
    /// </exception>
    /// <exception cref="UntoldPathException">
    /// Where the action or the actions directory leads met a place the walk could not see past: raised, naming the place,
    /// never a configuration that is invalid.
    /// </exception>
    public static string Resolve(
        ActionsAt actions,
        string action,
        IFileSystem fileSystem,
        StringComparison comparison)
        => Read(actions, action, fileSystem, comparison).Path;

    /// <summary>
    /// The action file <paramref name="action"/> names, as <see cref="Resolve"/> finds it, with how a refusal names it: as the
    /// commit's file where it is read from a commit's (<see cref="ActionsAt.Committed"/>), else as it is.
    /// </summary>
    /// <param name="actions">Where the actions are read from.</param>
    /// <param name="action">The value of a runner's <c>action</c> key.</param>
    /// <param name="fileSystem">Follows the links along the path.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    internal static (string Path, string Said) Read(
        ActionsAt actions,
        string action,
        IFileSystem fileSystem,
        StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentNullException.ThrowIfNull(fileSystem);

        var (actionsDirectory, committed) = (actions.Directory, actions.Committed);
        string root;
        string path;

        try
        {
            // The actions directory is resolved the same way as the file, so a repository reached
            // through a link of its own — a checkout under a symlinked home directory, a macOS
            // /tmp — compares against the same real path rather than failing every action it has.
            root = Path.TrimEndingDirectorySeparator(fileSystem.ResolveLinks(Path.GetFullPath(actionsDirectory)));
            // A commit's links are followed before the disk's: the directory written out holds none of its own.
            path = Path.GetFullPath(Path.Combine(actionsDirectory, action));
            path = fileSystem.ResolveLinks(Path.GetFullPath(committed?.ActionAt(path) ?? path));
        }
        catch (Exception exception)
            when (KnownCauses.FileFailure(exception) || exception is ArgumentException)
        {
            // A path this platform cannot express, or links that lead round to themselves: nothing can say what file the
            // runner meant, the configuration's own fault (12), listed beside every other runner's problem. Any other
            // failure of the walk is a file failure the harness met (16), no fault of the configuration's, and ends the
            // check as it came. An untold place - a link that could not be read or followed among them - never comes here:
            // FileFailure lets it through, raised naming the place, so this refusal of the configuration is never said of one.
            string Words(string why) => $"A runner's action '{action}' could not be resolved inside '{committed?.Named(actionsDirectory) ?? actionsDirectory}': {why}";

            throw KnownCauses.Unwalked(exception, HarnessExit.ConfigInvalid, Words);
        }

        if (!PathContainment.IsStrictlyInside(root, path, comparison))
        {
            throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"A runner's action '{action}' leads to '{path}', which is outside "
                + $"'{committed?.Named(actionsDirectory) ?? root}'. Only a file inside the actions directory may declare what a runner "
                + "does, so that what a reviewer reads there is what runs.");
        }

        // A place inside the actions directory, as a refusal names it: the commit's file where it is read from the commit.
        string Said(string inside) => committed is null
            ? inside
            : committed.Named(System.IO.Path.Combine(committed.ActionsDirectory, System.IO.Path.GetRelativePath(root, inside)));

        if (!fileSystem.IsFile(path, out var unlooked))
        {
            // A file the disk would not let be looked at may be there: no fault of the configuration's, never said missing.
            throw !LookedFiles.MayBeThere(unlooked)
                ? new HarnessException(HarnessExit.ConfigInvalid, $"'{Said(path)}' does not exist.") { Mend = EndMend.OfFile(path) }
                : KnownCauses.UnplacedInOtherWords(unlooked, why => $"'{Said(path)}' could not be looked at: {why.TrimEnd('.')}");
        }

        RefuseNesting(root, path, action, fileSystem, Said);

        return (path, Said(path));
    }

    /// <summary>
    /// The way a link of the actions directory leads, from the actions directory: the names of the link's own directory,
    /// then those its text is walked by from there as the tree's reader follows a link on the disk
    /// (<see cref="LinkPaths.Way"/>) - a <c>..</c> among them taken where the walk then stands, each link before it followed,
    /// by the one walk of a commit's links (<see cref="CommittedHarness.MaterializeAsync"/>), which refuses a way that
    /// leaves the actions directory or ends at it - <see langword="null"/> where its text is empty or a whole path of its
    /// own, which no action is read through. The one rule of a link's text, so a link the tree follows a commit follows too.
    /// </summary>
    /// <param name="link">The link, relative to the actions directory, with forward separators.</param>
    /// <param name="target">What the link holds: the path it points at.</param>
    public static IReadOnlyList<string>? Leads(string link, string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(link);
        ArgumentNullException.ThrowIfNull(target);

        return target.Length == 0 || target[0] is '/' or '\\' || Path.IsPathRooted(target) || (target.Length > 1 && target[1] == ':')
            ? null
            : [.. link.Split('/')[..^1], .. LinkPaths.Way(target)];
    }

    /// <summary>
    /// The refusal of the link <paramref name="link"/> a commit holds, by the one rule of a link (<see cref="Leads"/>): the
    /// one wording of it, whatever about the link refuses it.
    /// </summary>
    /// <param name="link">The link, as the commit names it from the tree's top.</param>
    /// <param name="target">What the link holds.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="why">What about the link refuses it.</param>
    internal static HarnessException LinkRefused(string link, string target, string commit, string why) => new(
        HarnessExit.ConfigInvalid,
        $"'{link}' is a link to '{target}' in the commit {commit}, and it {why}. A link is followed only inside the actions "
        + "directory, to a file or a directory the commit holds there, so that what a reviewer reads there is what runs: "
        + "commit the file itself.");

    /// <summary>
    /// The refusal of <paramref name="action"/>, inside <paramref name="name"/>, a directory that is itself an action by
    /// <paramref name="file"/>: the one wording of it, whichever reader found the file.
    /// </summary>
    /// <param name="action">The value of a runner's <c>action</c> key.</param>
    /// <param name="name">The directory above the action's own that is an action.</param>
    /// <param name="file">That directory's own file, as the reader names it.</param>
    internal static HarnessException Nested(string action, string name, string file) => new(
        HarnessExit.ConfigInvalid,
        $"A runner's action '{action}' is inside '{name}', which is itself an action: "
        + $"'{file}' is there. An action owns its "
        + "directory and everything beside its file belongs to it, so one cannot "
        + "contain another. Directories that only group actions carry no file of "
        + "their own name.");

    /// <summary>
    /// Refuses unless every action a runner names resolves to a file inside the actions directory.
    /// </summary>
    /// <remarks>
    /// Run before a leg is placed, so that <c>legs</c> and <c>run</c> answer the same way about the
    /// same repository. The spelling rules are already applied when <c>config.json</c> is read; what
    /// is added here is what only the file system knows — that the file is there, and that no link
    /// along the way leads out of the directory a reviewer reads. Every runner is checked and every
    /// problem reported together, as the configuration reader does, because a repository whose
    /// actions were moved has usually moved all of them.
    /// </remarks>
    /// <param name="runners">The runners to check, by name.</param>
    /// <param name="actions">Where the actions are read from (<see cref="Resolve"/>).</param>
    /// <param name="fileSystem">Follows the links along each path.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    /// <exception cref="HarnessException">
    /// An action does not resolve (<see cref="HarnessExit.ConfigInvalid"/>), every runner's problem listed; or one could not
    /// be walked or looked at, a file failure the harness met (<see cref="HarnessExit.FileFailed"/>), raised as it came - no
    /// fault of the configuration's, never re-coded as one. Nothing has run.
    /// </exception>
    public static void RequireResolvable(
        IEnumerable<KeyValuePair<string, string>> runners,
        ActionsAt actions,
        IFileSystem fileSystem,
        StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(runners);

        var problems = new List<string>();

        foreach (var (name, action) in runners)
        {
            try
            {
                Resolve(actions, action, fileSystem, comparison);
            }
            catch (HarnessException exception) when (exception.ExitCode == HarnessExit.ConfigInvalid)
            {
                // Only the configuration's own problems are listed and said as its own; any other code goes on as it came.
                problems.Add($"predefined runner '{name}': {exception.Message}");
            }
        }

        if (problems.Count == 0)
        {
            return;
        }

        var detail = string.Join(Environment.NewLine, problems.Select(problem => "  - " + problem));

        throw new HarnessException(
            HarnessExit.ConfigInvalid,
            $"{ReportText.Counted(problems.Count, "runner action")} could not be read:{Environment.NewLine}{detail}");
    }

    /// <summary>
    /// Refuses an action whose own directory is inside another action's directory, by the one rule of which files above an
    /// action make a directory an action: each directory above the action's own, from its parent upward to the one below
    /// the actions directory, is one where it holds a file of its own name, by any extension - looked for, of the path the
    /// action's links lead to below the actions directory, in the directory it is read from: the tree's, or a commit's
    /// written out. The first found, from the parent upward, is named (<see cref="Nested"/>).
    /// </summary>
    /// <param name="root">The resolved actions directory.</param>
    /// <param name="path">The resolved action file, strictly inside <paramref name="root"/>.</param>
    /// <param name="action">The value of a runner's <c>action</c> key, for the refusal.</param>
    /// <param name="fileSystem">Looks for the ancestor's own file.</param>
    /// <param name="said">How the refusal names the file it found.</param>
    /// <exception cref="HarnessException">An ancestor directory is itself an action.</exception>
    /// <remarks>
    /// Directories above an action group actions and are the author's to arrange. What they may not
    /// be is actions themselves: an action owns its directory, and everything beside its file is
    /// what that action ships. A directory that is both would have two owners, and a step running
    /// in "its action's directory" would have two answers.
    /// </remarks>
    private static void RefuseNesting(
        string root,
        string path,
        string action,
        IFileSystem fileSystem,
        Func<string, string> said)
    {
        var segments = Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // segments[..^1] is the action's own directory; each shorter prefix but the empty one is a directory above it.
        for (var depth = segments.Length - 2; depth >= 1; depth--)
        {
            var name = segments[depth - 1];

            foreach (var extension in Extensions)
            {
                var found = Path.Combine([root, .. segments[..depth], name + extension]);

                if (fileSystem.IsFileOrRaise(found))
                {
                    throw Nested(action, name, said(found));
                }
            }
        }
    }

    /// <summary>
    /// The action name to suggest for a value that is not two segments, taken from what the author
    /// wrote so the remedy names their action rather than a placeholder.
    /// </summary>
    /// <param name="segments">The value's path segments.</param>
    private static string NameFrom(IReadOnlyList<string> segments)
    {
        // The last segment is the file they meant, whether they wrote one segment or five. Its stem
        // is the directory an action of that name owns.
        var stem = Path.GetFileNameWithoutExtension(segments[^1]);

        return string.IsNullOrWhiteSpace(stem) ? "<name>" : stem;
    }
}
