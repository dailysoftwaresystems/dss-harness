using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Git;
using DssHarness.Core.Output;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The one way an agent names a commit, which every member of a tool's that names one is held to - git_history's and
/// harness_read's - and every input of the <c>commit</c> kind an action declares, whoever gives its value
/// (<see cref="Runners.InputKind.Commit"/>): a commit's id, or the start of one, in git's lowercase hex digits as the
/// tools list ids (<see cref="IdProblem"/>), resolved by the repository's objects alone to the one commit whose id begins
/// with it, never through a ref's name, its whole id used after (<see cref="ResolveIdAsync"/>). A tool's member is an
/// object of that id, or of a ref's full name exactly as git_history's <c>refs</c> lists it, HEAD among them, the id the
/// listing gives the ref taken - an <c>id</c> of <c>HEAD</c>, which no id can be, read as that ref (<see cref="IdOf"/>);
/// then, where given, steps the harness walks itself, each read from the commit's own object
/// (<see cref="IGitClient.ParentsOfAsync"/>): <c>ancestor</c> first parents back, then the <c>parent</c>-th parent - each a
/// whole number its schema bounds (<see cref="Schema"/>), held there before anything reads it. No
/// word of git's revision grammar comes from an agent: git is handed a commit's whole id alone, the one resolved.
/// </summary>
public static class AgentCommit
{
    /// <summary>The member that names a commit by its id or the start of it.</summary>
    public const string Id = "id";

    /// <summary>The member that names a commit by a ref's full name, as <c>refs</c> lists it.</summary>
    public const string Ref = "ref";

    /// <summary>The member that steps back along first parents.</summary>
    public const string Ancestor = "ancestor";

    /// <summary>The member that takes a parent of the commit stepped to, the first 1.</summary>
    public const string Parent = "parent";

    /// <summary>The name of the work tree's own commit, which <c>refs</c> lists first.</summary>
    public const string Head = "HEAD";

    /// <summary>How many characters of a commit's id a line that lists commits names it by: enough to name it again in a call.</summary>
    public const int ShortLength = 12;

    /// <summary>The fewest hex digits of a commit's id or its start: the fewest git lists the objects of.</summary>
    public const int Shortest = 4;

    /// <summary>The most hex digits of a commit's id: a SHA-256 repository's whole id, as git's one owner of its lengths says it.</summary>
    public const int Longest = GitObjectId.Sha256Length;

    /// <summary>What names a commit, as the tools' descriptions and every refusal of a commit's member say it.</summary>
    public static string Named { get; } =
        $"an object of id - a commit's id or its start, {Number(Shortest)} to {Number(Longest)} of the hex digits 0-9 and a-f, as log, blame and refs give it - "
        + "or ref - a ref's full name exactly as git_history's refs lists it (refs/heads/main), or HEAD; "
        + "with ancestor N to step N first parents back, then parent N to take that commit's Nth parent, the first 1";

    /// <summary>
    /// The schema of a member that names a commit, with <paramref name="description"/>: the object, nothing else taken, its
    /// steps whole numbers within what a walk takes - <c>ancestor</c> 0 or more, <c>parent</c> 1 or more, each no more than
    /// an int holds - which the runtime holds a call to before <see cref="Problem"/> reads it.
    /// </summary>
    /// <param name="description">What the member is, for the model; none where its caller writes it.</param>
    public static JsonObject Schema(string? description = null)
    {
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                [Id] = new JsonObject { ["type"] = "string", ["description"] = $"A commit's id or its start, {Number(Shortest)} to {Number(Longest)} of the hex digits 0-9 and a-f." },
                [Ref] = new JsonObject { ["type"] = "string", ["description"] = "A ref's full name exactly as git_history's refs lists it, or HEAD." },
                [Ancestor] = AgentTools.WholeNumber("How many first parents back, 0 or more; 0 where it is left out.", 0, int.MaxValue),
                [Parent] = AgentTools.WholeNumber("Which parent of the commit stepped to, 1 or more, after ancestor.", 1, int.MaxValue),
            },
            ["additionalProperties"] = false,
        };

        if (description is not null)
        {
            schema["description"] = description;
        }

        return schema;
    }

    /// <summary>
    /// Why <paramref name="commit"/> names no commit by its form, said after the member's name: neither or both of
    /// <c>id</c> and <c>ref</c>, an id that is neither <c>HEAD</c> (<see cref="IdOf"/>) nor a run of <see cref="Shortest"/> to <see cref="Longest"/> hex digits in lower
    /// case (<see cref="IdProblem"/>), or a ref
    /// that is empty or holds a control character; null where its form is one - its steps' bounds are its schema's, which
    /// holds the call first. Whether it names a commit of the repository is <see cref="ResolveAsync"/>'s.
    /// </summary>
    /// <param name="commit">The member's value, held to <see cref="Schema"/>.</param>
    public static string? Problem(JsonObject commit)
    {
        ArgumentNullException.ThrowIfNull(commit);

        var id = Text(commit, Id);
        var named = Text(commit, Ref);

        if ((id is null) == (named is null))
        {
            return $"{(id is null ? "gives neither id nor ref" : "gives both id and ref")}: name a commit by one, {Named}";
        }

        if (IdOf(commit) is { } digits && IdProblem(digits) is { } wrong)
        {
            return $"id '{ReportText.Printable(digits)}' is no commit's id: {wrong}; {Named}";
        }

        if (named is not null && (named.Length == 0 || named.Any(char.IsControl)))
        {
            return named.Length == 0 ? "ref is empty: name a ref exactly as refs lists it, or HEAD" : "ref holds a control character, which no ref's name holds";
        }

        return null;
    }

    /// <summary>
    /// The commit <paramref name="commit"/> names in the repository at <paramref name="root"/>, as its full id; or why it
    /// names none, said after the member's name. An id is resolved by object alone (<see cref="ResolveIdAsync"/>), no ref's
    /// name read, so a branch spelled in hex never answers for one - exactly one taken, none or several refused, naming how
    /// many; a ref is matched exactly among those the
    /// repository lists (<see cref="IGitClient.ListRefsAsync"/>), HEAD by git's own word, and the id the listing gives it
    /// peeled to a commit; then the harness walks <c>ancestor</c> first parents back and takes the <c>parent</c>-th
    /// parent, each step read from the commit's own object (<see cref="IGitClient.ParentsOfAsync"/>) - a step a process,
    /// linear in the steps - and the commit stepped to is one the repository holds, or the call is refused: a shallow
    /// clone's history stops before the parents its first commit names. The whole id resolved is what every use after
    /// takes.
    /// </summary>
    /// <param name="git">The harness's own git.</param>
    /// <param name="root">The root of the work tree, which git is asked in.</param>
    /// <param name="commit">The member's value, with no <see cref="Problem"/>.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="Results.HarnessException">git could not answer at all.</exception>
    public static async Task<(string? Id, string? Refusal)> ResolveAsync(IGitClient git, string root, JsonObject commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(commit);

        var (start, refusal) = IdOf(commit) is { } id
            ? OfTheId(id, await ResolveIdAsync(git, root, id, cancellationToken).ConfigureAwait(false))
            : await RefAsync(git, root, Text(commit, Ref) ?? Head, cancellationToken).ConfigureAwait(false);

        if (start is null)
        {
            return (null, refusal);
        }

        var at = start;
        var back = Step(commit, Ancestor) ?? 0;

        for (long walked = 0; walked < back; walked++)
        {
            if (await ParentsAsync(git, root, at, cancellationToken).ConfigureAwait(false) is not { } parents)
            {
                return (null, Unheld(Reached(commit, walked), at));
            }

            if (parents.Count == 0)
            {
                return (null, $"{BaseOf(commit)} has no commit {ReportText.Counted(back, "first parent")} back: its history ends {ReportText.Counted(walked, "first parent")} back");
            }

            at = parents[0];
        }

        if (Step(commit, Parent) is { } which)
        {
            if (await ParentsAsync(git, root, at, cancellationToken).ConfigureAwait(false) is not { } parents)
            {
                return (null, Unheld(Reached(commit, back), at));
            }

            if (which > parents.Count)
            {
                return (null, $"{Reached(commit, back)} has {ReportText.Counted(parents.Count, "parent")}: parent {Number(which)} is past them");
            }

            at = parents[(int)which - 1];
        }

        // A parent a commit's own object names may be one the repository does not hold - a shallow clone's first commit's.
        return ReferenceEquals(at, start) || await git.ResolveCommitAsync(root, at, cancellationToken).ConfigureAwait(false) is not null
            ? (at, null)
            : (null, Unheld(Said(commit), at));
    }

    /// <summary>
    /// The parents <paramref name="commit"/>'s own object names (<see cref="IGitClient.ParentsOfAsync"/>), or null where the
    /// repository does not hold it; git's failure to read one it holds is thrown on.
    /// </summary>
    private static async Task<IReadOnlyList<string>?> ParentsAsync(IGitClient git, string root, string commit, CancellationToken cancellationToken)
    {
        try
        {
            return await git.ParentsOfAsync(root, commit, cancellationToken).ConfigureAwait(false);
        }
        catch (Results.HarnessException caught) when (Results.KnownCauses.Answerable(caught))
        {
            if (await git.ResolveCommitAsync(root, commit, cancellationToken).ConfigureAwait(false) is null)
            {
                return null;
            }

            throw;
        }
    }

    /// <summary>Why the commit a walk stepped to, <paramref name="said"/>, names none of the repository's.</summary>
    private static string Unheld(string said, string at)
        => $"{said} is {Short(at)}, which the repository does not hold: its history stops before it, as a shallow clone's does";

    /// <summary>The commit <paramref name="steps"/> first parents back from the one named, as an answer says it.</summary>
    private static string Reached(JsonObject commit, long steps)
        => steps > 0 ? $"{BaseOf(commit)} {ReportText.Counted(steps, "first parent")} back" : BaseOf(commit);

    /// <summary>
    /// How <paramref name="commit"/> is said in an answer: its id or ref as given, and the steps after it where any are
    /// (<c>HEAD (2 first parent(s) back, then parent 2)</c>).
    /// </summary>
    /// <param name="commit">The member's value, with no <see cref="Problem"/>.</param>
    public static string Said(JsonObject commit)
    {
        ArgumentNullException.ThrowIfNull(commit);

        var steps = new List<string>();

        if (Step(commit, Ancestor) is { } back and > 0)
        {
            steps.Add($"{ReportText.Counted(back, "first parent")} back");
        }

        if (Step(commit, Parent) is { } which)
        {
            steps.Add($"parent {Number(which)}");
        }

        return steps.Count == 0 ? BaseOf(commit) : $"{BaseOf(commit)} ({string.Join(", then ", steps)})";
    }

    /// <summary>A commit's id as a line that lists commits names it (<see cref="ShortLength"/>).</summary>
    /// <param name="id">A commit's full id.</param>
    public static string Short(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id.Length > ShortLength ? id[..ShortLength] : id;
    }

    /// <summary>
    /// Why <paramref name="id"/> is no commit's id or the start of one: a character that is no hex digit 0-9 or a-f - an
    /// upper-case one among them, for git writes an id in lower case - or fewer than <see cref="Shortest"/> or more than
    /// <see cref="Longest"/> of them, said as what follows the id's mention; null where it is one. The one rule of an id's
    /// form: a tool's <c>id</c> member (<see cref="Problem"/>) and an input of the <c>commit</c> kind are held to it alike.
    /// </summary>
    /// <param name="id">The id, or the start of one, as given.</param>
    public static string? IdProblem(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        foreach (var character in id)
        {
            if (!char.IsAsciiDigit(character) && character is not (>= 'a' and <= 'f'))
            {
                return $"it holds '{ReportText.Printable(character.ToString(CultureInfo.InvariantCulture))}', which is no hex digit 0-9 or a-f";
            }
        }

        return id.Length is < Shortest or > Longest
            ? $"it is {ReportText.Counted(id.Length, "digit")} long, where an id or its start is {Number(Shortest)} to {Number(Longest)}"
            : null;
    }

    /// <summary>
    /// The one commit of the repository at <paramref name="root"/> whose whole id begins with <paramref name="id"/>, as its
    /// whole id; or why there is none, said as what follows the id's mention. Read from the repository's objects alone
    /// (<see cref="IGitClient.ListCommitsStartingAsync"/>: the objects whose id begins with it, never a ref's name, so a
    /// branch or a tag spelled in hex never answers for it, each kept where it is itself a commit) - exactly one taken,
    /// none or several refused, naming how many. The one resolution of an id: a tool's <c>id</c> member
    /// (<see cref="ResolveAsync"/>) and an input of the <c>commit</c> kind, on the machine its steps run on, alike; each
    /// uses the whole id after.
    /// </summary>
    /// <param name="git">The harness's own git.</param>
    /// <param name="root">The root of the work tree, which git is asked in.</param>
    /// <param name="id">An id or its start with no <see cref="IdProblem"/>.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="Results.HarnessException">git could not answer at all.</exception>
    public static async Task<(string? Id, string? Refusal)> ResolveIdAsync(IGitClient git, string root, string id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(id);

        var commits = await git.ListCommitsStartingAsync(root, id, cancellationToken).ConfigureAwait(false);

        return commits switch
        {
            [var one] => (one, null),
            [] => (null, "begins the id of no commit the repository holds"),
            _ => (null, $"begins the ids of {ReportText.Counted(commits.Count, "commit")} the repository holds: give more of its id"),
        };
    }

    /// <summary>What an <c>id</c> member resolved to (<see cref="ResolveIdAsync"/>), its refusal said after the member's name.</summary>
    private static (string? Id, string? Refusal) OfTheId(string id, (string? Id, string? Refusal) resolved)
        => resolved.Id is null ? (null, $"id '{id}' {resolved.Refusal}") : resolved;

    /// <summary>The commit a ref names: HEAD by git's own word, any other only as the repository lists it, its object peeled to a commit.</summary>
    private static async Task<(string? Id, string? Refusal)> RefAsync(IGitClient git, string root, string named, CancellationToken cancellationToken)
    {
        if (named == Head)
        {
            return await git.ResolveCommitAsync(root, Head, cancellationToken).ConfigureAwait(false) is { } head
                ? (head, null)
                : (null, "ref 'HEAD' names no commit: the repository has none yet");
        }

        GitRef? listed = null;

        foreach (var each in await git.ListRefsAsync(root, cancellationToken).ConfigureAwait(false))
        {
            if (string.Equals(each.Name, named, StringComparison.Ordinal))
            {
                listed = each;
                break;
            }
        }

        if (listed is null)
        {
            return (null, $"ref '{ReportText.Printable(named)}' is no ref the repository lists: name one exactly as git_history's refs lists it (refs/heads/main), or HEAD");
        }

        return await git.ResolveCommitAsync(root, listed.Object, cancellationToken).ConfigureAwait(false) is { } commit
            ? (commit, null)
            : (null, $"ref '{named}' names {Short(listed.Object)}, which is no commit");
    }

    /// <summary>A step's member, where it is given.</summary>
    private static long? Step(JsonObject commit, string member) => commit[member] is { } node ? AgentTools.WholeOf(node) : null;

    /// <summary>
    /// The id <paramref name="commit"/> gives; null where it names a ref: by <c>ref</c>, or by an <c>id</c> of <c>HEAD</c> -
    /// a word no id can be, for no hex digit begins it, and the one ref every repository has, so it means that ref alone.
    /// </summary>
    private static string? IdOf(JsonObject commit) => Text(commit, Id) is { } id && id != Head ? id : null;

    /// <summary>The id or the ref, as given.</summary>
    private static string BaseOf(JsonObject commit) => Text(commit, Id) ?? Text(commit, Ref)!;

    /// <summary>A member's text, or null where it is left out.</summary>
    private static string? Text(JsonObject commit, string member) => commit[member]?.GetValue<string>();

    /// <summary>A number said as a person reads it.</summary>
    private static string Number(long number) => number.ToString(CultureInfo.InvariantCulture);
}
