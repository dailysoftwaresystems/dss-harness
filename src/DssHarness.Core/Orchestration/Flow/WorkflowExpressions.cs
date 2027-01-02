using DssHarness.Core.Schemas;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The names an expression or a template reads: extracted here, checked by
/// <see cref="WorkflowValidator"/> against the flow's own names.
/// </summary>
/// <remarks>
/// <para>
/// An expression is boolean work over <em>reads</em> - dotted names whose first segment says where
/// the rest of the name lives - joined by <c>&amp;&amp;</c>, <c>||</c>, <c>!</c>, <c>==</c>,
/// <c>!=</c> and <c>??</c>, with <c>(</c> and <c>)</c> to group and single- or double-quoted strings
/// as literals. Three functions take reads of their own: <c>empty(x)</c>, whether a read holds
/// nothing, <c>any(list, test)</c>, whether any member of a list meets a test written with
/// <c>it</c> for the member, and <c>union(list, ...)</c>, the members of every list it is given,
/// each once.
/// </para>
/// <para>
/// What this grammar decides is where a read starts, so that a definition can be refused for naming a step, an
/// input or a param that does not exist. What the segments after the first mean - that a member named after a step
/// is one the step's schema holds - is typed where the definition is loaded, by
/// <see cref="FlowExpression.TypeOf"/> over what this class says each of the run's own names and each of the
/// engine's facts is.
/// </para>
/// </remarks>
public static class WorkflowExpressions
{
    /// <summary>
    /// The run facts a template reads, each one text with nothing under it; none is a value for an expression, of whose
    /// run's own names <c>run</c> is the one root.
    /// </summary>
    public static readonly IReadOnlyList<string> RunFacts = ["worktree", "work", "plans", "rows", "orchestrator", "agent", "step", "os"];

    /// <summary>
    /// The words a read can start with that name no step: the run's own names - what it was given, where in its loops
    /// and handlers it is, what it knows of itself - the functions an expression calls, and the run facts a template
    /// reads. A step may be named none of them (<see cref="ReservedNames"/>), so that no read is ever between two answers.
    /// </summary>
    public static readonly IReadOnlyList<string> ReservedRoots =
    [
        "input", "param", "run", "carried", "previous", "source", "issue", "item", "it", "index", "iteration", "visit",
        "recover", "skill", "recommendations", "text", "update", "piece", "status", "question", "empty", "any", "union",
        .. RunFacts,
    ];

    /// <summary>
    /// The engine's own facts of a step, read after its name - <c>review.code</c>, <c>plan.latest.items</c> - beside the
    /// members of its output: how it ended, its exit code, its message, the question its failure was answered with, and
    /// of a reasoning step its newest output and what its agent assumed.
    /// </summary>
    public static readonly IReadOnlyList<string> StepFacts = ["outcome", "code", "error", "question", "latest", "assumptions"];

    /// <summary>
    /// What each of the engine's facts of a step is, as a path into one is typed: how the step ended (<c>done</c>,
    /// <c>failed</c>, <c>skipped</c>, <c>stopped</c>, <c>notRun</c>), its exit code, its message, the kind of the
    /// question its failure was answered with, and what its agent assumed, as a list of <c>{about, assumed, why}</c> - the
    /// envelope's own shape of an assumption (<see cref="Agents.AgentEnvelope.Assumption"/>). <c>latest</c> is the step's
    /// own output, and is typed as the step is.
    /// </summary>
    public static IReadOnlyDictionary<string, JsonSchemaSubset.Reading> StepFactReadings { get; } = new Dictionary<string, JsonSchemaSubset.Reading>(StringComparer.Ordinal)
    {
        ["outcome"] = JsonSchemaSubset.Reading.Of("string"),
        ["code"] = JsonSchemaSubset.Reading.Of("integer"),
        ["error"] = JsonSchemaSubset.Reading.Of("string", "null"),
        ["question"] = JsonSchemaSubset.Reading.Of("string", "null"),
        ["assumptions"] = JsonSchemaSubset.Read(new System.Text.Json.Nodes.JsonObject { ["type"] = "array", ["items"] = Agents.AgentEnvelope.Assumption() }),
    };

    /// <summary>
    /// The run's own values an expression reads after <c>run</c>: its name, how it stands without its <c>always</c>
    /// steps - its status, whether it is done, failed, paused or stopped, and how many failed steps were passed over -
    /// the test units its record of affected tests holds, every entry's, each once, the issues it owes its next round, none
    /// of its ended work having settled them, the arms of the work item the read is made in, and - read past a loop's first iteration alone - the filterFrom of that
    /// later work (<see cref="LaterFilterFrom"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, JsonSchemaSubset.Reading> RunValues { get; } = new Dictionary<string, JsonSchemaSubset.Reading>(StringComparer.Ordinal)
    {
        ["name"] = JsonSchemaSubset.Reading.Of("string"),
        ["status"] = JsonSchemaSubset.Reading.Of("string"),
        ["done"] = JsonSchemaSubset.Reading.Of("boolean"),
        ["failed"] = JsonSchemaSubset.Reading.Of("boolean"),
        ["paused"] = JsonSchemaSubset.Reading.Of("boolean"),
        ["stopped"] = JsonSchemaSubset.Reading.Of("boolean"),
        ["passedOver"] = JsonSchemaSubset.Reading.Of("integer"),
        // Each unit as the record's one owner gives it (FlowAffectedTestsFile.ValueOf): a name, or a person's filter held in an object.
        [AffectedTests] = JsonSchemaSubset.Reading.ListOf(JsonSchemaSubset.Read(FlowAffectedTestsFile.ValueItemSchema())),
        [LaterFilterFrom] = JsonSchemaSubset.Reading.Of("string"),
        [ItemArms] = JsonSchemaSubset.Reading.ListOf(JsonSchemaSubset.Reading.Of("string")),
        // Each issue as the engine gives it (FlowNextIssue.Value), typed by the schema made from the same members.
        [NextRound] = JsonSchemaSubset.Reading.ListOf(JsonSchemaSubset.Read(FlowNextIssue.ValueSchema())),
    };

    /// <summary>
    /// The run's value that reads its record of affected tests: every unit a test step kept in it - under a key of it
    /// (<c>affected</c>), or chosen leg by leg under a work item - in the order the entries were first written, each once,
    /// with who gave it: a name as its text, a filter as a person wrote it as <c>{"filter": text}</c>
    /// (<see cref="FlowAffectedTestsFile.ValueOf"/>). A leg a work item ran whole is not in it, which <c>filterFrom: items</c>
    /// reads leg by leg.
    /// </summary>
    public const string AffectedTests = "affectedTests";

    /// <summary>
    /// The run's value that holds the filterFrom of a later iteration's work: <c>both</c> where it is read in a scope past
    /// the first iteration of the nearest loop among the scopes the read stands in, whatever workflow declares that loop -
    /// a value of the run's own, read in a used workflow and a recovery's visit too, unlike <c>iteration</c>, which reads a
    /// loop in its world alone - and absent - Missing, which <c>??</c> passes over - in a first iteration and outside every
    /// loop. The run's one reading of it is <see cref="FlowCoordinator"/>'s, of the scope the read is made in. A later round's work items come from a check of the round
    /// before, whose tests are in no baseline, so they run what their changes affect and the units named for them together:
    /// <c>run.laterFilterFrom ?? input.affectedFrom</c>.
    /// </summary>
    public const string LaterFilterFrom = "laterFilterFrom";

    /// <summary>
    /// The run's value that reads the mutation arms of the work item the read is made in: those the record its newest closure
    /// check judged names, each once; none where no check judged it, or outside every work item.
    /// </summary>
    public const string ItemArms = "itemArms";

    /// <summary>
    /// The run's value that reads its issues owed its next round: each a defect a triage took from a round's work with
    /// its size, none of the run's ended work having settled it - what the rounds go on while one is left of.
    /// </summary>
    public const string NextRound = "nextRound";

    /// <summary>
    /// The run's values that say how it stands without its <c>always</c> steps, which only an <c>always</c> step - or a
    /// member of an <c>always</c> group - reads, so that none reads its own effect.
    /// </summary>
    public static IReadOnlyList<string> RunStatuses { get; } = ["status", "done", "failed", "paused", "stopped"];

    /// <summary>
    /// The run's texts after <c>run</c>, written by the engine from its step records for a template - what it checked,
    /// what it has not yet, what it knows to be red, what its loops left, what its agents assumed, the pre-existing
    /// issues it took, where its commits stand, each item's class record as its closure check judged it, each class's closing claim alone, the
    /// hotspots of those checks, the classes its reviews reopened with how many rounds, each item's counts, and what its
    /// record of affected tests holds, of every entry and of the work item the read is made in - never values for an
    /// expression. What each says of the classes is gathered by one owner (<see cref="FlowClosureRecords"/>), and what an
    /// entry of affected tests says by another (<see cref="FlowAffectedTests.Told"/>).
    /// </summary>
    public static IReadOnlyList<string> RunTexts { get; } = ["ran", "notRun", "red", RunRedLogs, RunTried, RunLeftover, "assumptions", "preExisting", RunCommits, RunClosure, RunClaims, RunHotspots, RunReopened, RunCounts, RunEarlierItems, RunAffected, RunItemAffected, RunItemUntold, RunToReview, RunToAudit];

    /// <summary>The run's text of the log of each red result <c>run.red</c> says, each by its path as the step's records name it - for a person, who opens it.</summary>
    public const string RunRedLogs = "redLogs";

    /// <summary>The run's text of each work item every round so far was given, the one the read is made in among them: its round, its name and its title.</summary>
    public const string RunTried = "tried";

    /// <summary>The run's text of what each of its loops that ended with its until still false left.</summary>
    public const string RunLeftover = "leftover";

    /// <summary>
    /// The run's text of where its commits stand: the branch it commits to, its newest commit there and what of it a step of
    /// the run pushed, as the run's own records say it - for a template whose reader would otherwise read it of an agent's
    /// tree, which is on no branch.
    /// </summary>
    public const string RunCommits = "commits";

    /// <summary>The run's text of every entry of its record of affected tests, each as it reads (<see cref="FlowAffectedTests.Told"/>), one to a line - for the self-audit.</summary>
    public const string RunAffected = "affected";

    /// <summary>
    /// The run's text of the entries of its record of affected tests that are the work item's the read is made in - what
    /// its test steps chose and kept, under the item or under the key a step that names its units filled - each as it reads,
    /// one to a line: for a review of the item, whatever its test steps ran or skipped. Read outside every work item, a
    /// sentence that says so.
    /// </summary>
    public const string RunItemAffected = "itemAffected";

    /// <summary>
    /// The run's text of each class of the work item the read is made in whose searches could not be told to have looked for
    /// it, as the item's newest closure check said it - for a review of the item. Read outside every work item, a sentence
    /// that says so.
    /// </summary>
    public const string RunItemUntold = "itemUntold";

    /// <summary>
    /// The run's text of what the step the read is made for is to read of the change it reviews, as the newest review-delta step
    /// beside its review told its aspect: the commit it reads from, why it is asked, and the findings of its own it is to check.
    /// Read by a step no such step tells, a sentence that says to read the whole.
    /// </summary>
    public const string RunToReview = "toReview";

    /// <summary>
    /// The run's text of the work items the step the read is made for audits, as the plan check of its iteration passed them:
    /// whole where the step did not end in an earlier iteration of its loop, and else what it found the last time and what the
    /// items changed since (<see cref="PlanToAudit"/>).
    /// </summary>
    public const string RunToAudit = "toAudit";

    /// <summary>The run's text of each item's class record, whole, as the newest closure check of the item judged it - for the self-audit's instance-closure lens.</summary>
    public const string RunClosure = "closure";

    /// <summary>The run's text of each class's closing claim alone, as each item's newest closure check judged its record - the universe, never a case.</summary>
    public const string RunClaims = "claims";

    /// <summary>The run's text of every hotspot its items' closure checks named, with the touches that named each.</summary>
    public const string RunHotspots = "hotspots";

    /// <summary>The run's text of each class its reviews reopened, with how many rounds reopened it.</summary>
    public const string RunReopened = "reopened";

    /// <summary>
    /// The run's text of each item's counts (<see cref="FlowClosureItem.Said"/>): its rounds of review and home audits, and
    /// of each class the sites consolidated and deleted, the cells pinned, the neighbours measured and not, and how often
    /// a review sent it back.
    /// </summary>
    public const string RunCounts = "counts";

    /// <summary>
    /// The run's text of the work items the rounds before the one the read is made in were given, each by its name with its
    /// definition of done alone, as their plan checks passed them - for the self-audit, which holds every round's.
    /// </summary>
    public const string RunEarlierItems = "earlierItems";

    /// <summary>The texts after <c>carried</c>: the same three of what one commit carries, for its message and its variables alone.</summary>
    public static IReadOnlyList<string> CarriedTexts { get; } = ["ran", "notRun", "red"];

    /// <summary>
    /// The texts after <c>question</c>, in the advisor's prompt: the question it recommends on - the step that asks, its
    /// kind, the problem as the engine states it, each answer with what it does, and what the run stored of the steps it
    /// is about.
    /// </summary>
    public static IReadOnlyList<string> QuestionTexts { get; } = ["step", "kind", "problem", "answers", "record"];

    /// <summary>
    /// The texts after <c>status</c>, in the reporter's prompts: the engine's facts about the run, the person's question,
    /// and where the run's records are.
    /// </summary>
    public static IReadOnlyList<string> StatusTexts { get; } = ["facts", "question", "records"];

    /// <summary>
    /// The texts after <c>update</c>, in the prompts of the step that plans a plan update and of the steps of its scope:
    /// what raised it, what has run since, and the work of the run with what to call each piece by.
    /// </summary>
    public static IReadOnlyList<string> UpdateTexts { get; } = ["cause", "since", "work"];

    /// <summary>
    /// The texts after <c>piece</c>, in a step of the work-item group: the piece of a plan update its work item is carried
    /// out for - its kind, what it changes, keeps, takes back and does instead - what raised the update, and the state
    /// the work starts from.
    /// </summary>
    public static IReadOnlyList<string> PieceTexts { get; } = ["kind", "changed", "keep", "undo", "instead", "cause", "before"];

    /// <summary>The literals an identifier can be without naming anything.</summary>
    private static readonly IReadOnlyList<string> Literals = ["true", "false", "null"];

    /// <summary>
    /// The names no step may have: every word a read starts with that names no step, every fact of the engine's that
    /// follows a step's name, and the literals. A step named for a root would never be read, its reads taken for the
    /// run's own; one named for a fact would make one path say two things - inside a block <c>review</c>, a member named
    /// <c>code</c> would make <c>review.code</c> the block's exit code and that member's output at once.
    /// </summary>
    public static IReadOnlyList<string> ReservedNames { get; } = [.. ReservedRoots.Concat(StepFacts).Concat(Literals).Distinct(StringComparer.Ordinal)];

    /// <summary>One name an expression reads: its first segment, whole, and how it was read.</summary>
    /// <param name="Root">The read's first name, without an index: where the rest of the name lives.</param>
    /// <param name="Whole">The whole read, as written, its indexes included: <c>plan.items[0].ok</c>.</param>
    /// <param name="Template">Whether the read came out of a <c>{...}</c> template.</param>
    /// <param name="InsideAny">
    /// Whether the read sits in the test of an <c>any(...)</c>, where <c>it</c> names the member: never for one in the call's
    /// list, read before any member is, unless the call sits in the test of another.
    /// </param>
    public sealed record Read(string Root, string Whole, bool Template, bool InsideAny)
    {
        /// <summary>
        /// The names the read leads with, in order, up to its first index - <c>plan</c>, <c>items</c> of
        /// <c>plan.items[0].ok</c> - as a step, an input or a member of a group is looked up (<see cref="FlowExpression.Path.Names"/>):
        /// an index is a place in the value they read, and what follows one is inside it.
        /// </summary>
        public IReadOnlyList<string> Names => (Whole.IndexOf('[') is var open and >= 0 ? Whole[..open] : Whole).Split('.');

        /// <summary>
        /// What tells two reads apart where each is given once: the whole name, and whether it sits in an <c>any(...)</c>
        /// test - where <c>it</c> names the member, and outside every one names nothing - and whether it is all its
        /// placeholder holds (<see cref="Alone"/>): so a name written both inside one
        /// and outside every one is two reads, each checked as it is written, never one passed over for the other.
        /// </summary>
        internal (string Whole, bool InsideAny, bool Alone) Given => (Whole, InsideAny, Alone);

        /// <summary>
        /// Whether the read is all its placeholder's braces hold, handed over unparsed: a skill's name
        /// (<see cref="AgentSkills.Names"/>), whose text the fill gives only there. False for every other read, a skill's
        /// name on a side of an operator among them, which the run reads as a value and finds nothing by.
        /// </summary>
        public bool Alone { get; init; }
    }

    /// <summary>
    /// <paramref name="written"/> as a read, the one way the scanner here and <see cref="FlowExpression"/> alike spell
    /// one: its dotted segments trimmed of space and joined again, its root the first name without an index.
    /// </summary>
    /// <param name="written">The read, as the expression or the placeholder wrote it.</param>
    /// <param name="template">Whether it came out of a <c>{...}</c> placeholder.</param>
    /// <param name="insideAny">Whether it sits in the test of an <c>any(...)</c>.</param>
    internal static Read ReadOf(string written, bool template, bool insideAny)
    {
        // The read's own grammar - a dotted name - is walked here, so that 'a.b.c' is one read and not three.
        // Anything after the first segment is the engine's to mean.
        var segments = written.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var whole = segments.Length > 0 ? string.Join('.', segments) : written;
        var first = segments.Length > 0 ? segments[0] : written;

        return new Read(first.IndexOf('[') is var open and >= 0 ? first[..open] : first, whole, template, insideAny);
    }

    /// <summary>
    /// The whole number <paramref name="written"/> says, as a path's index and an instance id's marks are written:
    /// digits alone - no sign, no space - with no leading zero but in <c>0</c> itself; <see langword="null"/> where it
    /// is not written so, or is past what an index can be. One spelling, so that one place in a list is never written
    /// two ways.
    /// </summary>
    /// <param name="written">The digits, as written.</param>
    public static int? WholeNumber(string written)
    {
        ArgumentNullException.ThrowIfNull(written);

        return written.Length > 0
            && written.All(character => character is >= '0' and <= '9')
            && (written.Length == 1 || written[0] != '0')
            && int.TryParse(written, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value)
                ? value
                : null;
    }

    /// <summary>
    /// Every name <paramref name="expression"/> reads, in the order it reads them, each read once (<see cref="Read.Given"/>): a
    /// name written in an <c>any(...)</c> test and outside every one is read twice, once as each.
    /// </summary>
    /// <param name="expression">An expression, or a template's text.</param>
    /// <remarks>An empty expression reads nothing; that it is empty is the validator's to refuse.</remarks>
    public static IReadOnlyList<Read> ReadsOf(string expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        var reads = new List<Read>();
        var read = new HashSet<(string, bool, bool)>();
        var index = 0;

        // One entry per open '(': whether it opened an any(...) call, and whether its list or its test is being read, which
        // alone may read 'it' - and how many tests are open, so a read is told inside one in a step however deep the calls
        // nest.
        var calls = new Stack<Call>();
        var tests = 0;

        while (index < expression.Length)
        {
            var character = expression[index];

            if (char.IsWhiteSpace(character))
            {
                index++;
                continue;
            }

            // A quoted string is a literal, whatever it holds: 'approve' names nothing.
            if (character is '\'' or '"')
            {
                index = SkipQuoted(expression, index);
                continue;
            }

            // A template inside an expression: its content is a read of its own.
            if (character == '{')
            {
                var end = expression.IndexOf('}', index + 1);

                if (end < 0)
                {
                    break;
                }

                Add(reads, read, expression[(index + 1)..end], Template: true, tests > 0);
                index = end + 1;
                continue;
            }

            if (character == '(')
            {
                calls.Push(Call.Other);
                index++;
                continue;
            }

            // The comma of an any(...) call ends its list; what follows is its test.
            if (character == ',' && calls.TryPeek(out var reading) && reading == Call.List)
            {
                _ = calls.Pop();
                calls.Push(Call.Test);
                tests++;
                index++;
                continue;
            }

            if (character == ')' && calls.Count > 0)
            {
                tests -= calls.Pop() == Call.Test ? 1 : 0;
                index++;
                continue;
            }

            if (StartsName(character))
            {
                var (name, next) = ReadName(expression, index);
                index = next;

                // any( opens a call whose test, past its comma, reads the member as 'it'; its '(' is consumed here, so
                // that the call's own parenthesis is the one marked.
                if (string.Equals(name, "any", StringComparison.Ordinal) && NextIsOpenParenthesis(expression, index))
                {
                    calls.Push(Call.List);
                    index = AfterOpenParenthesis(expression, index);
                    continue;
                }

                if (name.Length == 0 || char.IsDigit(name[0]) || Literals.Contains(name, StringComparer.Ordinal))
                {
                    continue;
                }

                Add(reads, read, name, Template: false, tests > 0);
                continue;
            }

            index++;
        }

        return reads;
    }

    /// <summary>What an open parenthesis of an expression opened, as the scanner keeps it (<see cref="ReadsOf"/>).</summary>
    private enum Call
    {
        /// <summary>A group, or a call of a function that names no member.</summary>
        Other,

        /// <summary>An <c>any(...)</c> whose list is being read.</summary>
        List,

        /// <summary>An <c>any(...)</c> whose test is being read, where <c>it</c> names the member.</summary>
        Test,
    }

    /// <summary>
    /// Every name <paramref name="text"/> reads through a <c>{...}</c> placeholder, as the one template grammar reads
    /// them (<see cref="FlowTemplate.Pieces(string)"/>), in the order they sit in the text, once each.
    /// </summary>
    /// <param name="text">A template's text: any run of it may hold one or more <c>{...}</c> placeholders.</param>
    /// <remarks>An empty text reads nothing; that it is empty is the validator's to refuse.</remarks>
    public static IReadOnlyList<Read> TemplateReads(string text)
    {
        var reads = new List<Read>();
        var read = new HashSet<(string, bool, bool)>();

        foreach (var name in PlaceholderNames(text))
        {
            Add(reads, read, name, Template: true, insideAny: false);
        }

        return reads;
    }

    /// <summary>
    /// The name each <c>{...}</c> placeholder of <paramref name="text"/> holds, as the one template grammar reads it and the
    /// fill parses it (<see cref="FlowTemplate.Piece.Name"/>: all its braces hold, trimmed), in the order
    /// they sit in the text, once each - up to one never closed, past which nothing is read, and none that names nothing.
    /// </summary>
    /// <param name="text">A template's text.</param>
    public static IReadOnlyList<string> PlaceholderNames(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var names = new List<string>();
        var named = new HashSet<string>(StringComparer.Ordinal);

        foreach (var piece in FlowTemplate.Pieces(text).TakeWhile(piece => piece.Kind != FlowTemplate.PieceKind.Unclosed))
        {
            if (piece.Kind == FlowTemplate.PieceKind.Placeholder && piece.Name is { Length: > 0 } name && named.Add(name))
            {
                names.Add(name);
            }
        }

        return names;
    }

    /// <summary>
    /// The reads one placeholder holding <paramref name="name"/> makes, as the fill parses it (<see cref="FlowExpression.Parse"/>):
    /// every path its expression reads, whichever side of an operator it stands on, each a read of its own
    /// (<see cref="FlowExpression.Reads"/>) - so what decides by a read's root asks each path's own, never one root for the
    /// whole - and a skill's name, which the fill hands over unparsed, as it is written. Null where the grammar refuses it,
    /// with why in the grammar's own words (<paramref name="grammar"/>): the fill refuses it so, and it reads nothing.
    /// </summary>
    /// <param name="name">What the placeholder's braces hold, as the fill reads it (<see cref="FlowTemplate.Piece.Name"/>).</param>
    /// <param name="grammar">Why the grammar refuses it; null where it does not.</param>
    public static IReadOnlyList<Read>? PlaceholderReads(string name, out string? grammar)
    {
        ArgumentNullException.ThrowIfNull(name);

        grammar = null;

        if (AgentSkills.Names(name))
        {
            return [ReadOf(name, template: true, insideAny: false) with { Alone = true }];
        }

        if (FlowExpression.GrammarProblem(name) is { } problem)
        {
            grammar = problem;
            return null;
        }

        return [.. FlowExpression.Parse(name).Reads().Select(read => read with { Template = true })];
    }

    /// <summary>
    /// Every read <paramref name="text"/>'s placeholders make as the fill parses each (<see cref="PlaceholderReads"/>), in the
    /// order they are written, each read once (<see cref="Read.Given"/>); a placeholder the grammar refuses reads nothing - the fill refuses it, and the
    /// definition's check where it is loaded.
    /// </summary>
    /// <param name="text">A template's text.</param>
    public static IReadOnlyList<Read> FilledReads(string text)
        => [.. PlaceholderNames(text).SelectMany(name => PlaceholderReads(name, out _) ?? []).DistinctBy(read => read.Given)];

    /// <summary>
    /// What is wrong with how <paramref name="expression"/> is written, where something is: a quoted string or a
    /// placeholder left open, or parentheses that do not pair. A read past such a place is never reached, so a name
    /// misspelt there would pass unseen; the expression is refused instead, with where it went wrong.
    /// </summary>
    /// <param name="expression">An expression.</param>
    /// <returns>The problem, in words, or <see langword="null"/> where the expression is written whole.</returns>
    public static string? SyntaxProblem(string expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        var depth = 0;

        for (var index = 0; index < expression.Length; index++)
        {
            switch (expression[index])
            {
                case '\'' or '"':
                    var end = expression.IndexOf(expression[index], index + 1);

                    if (end < 0)
                    {
                        return $"the quote at column {index + 1} is never closed";
                    }

                    index = end;
                    break;

                case '{':
                    var close = expression.IndexOfAny(['}', '{'], index + 1);

                    if (close < 0 || expression[close] != '}')
                    {
                        return $"the placeholder at column {index + 1} is never closed";
                    }

                    index = close;
                    break;

                case '(':
                    depth++;
                    break;

                case ')':
                    if (--depth < 0)
                    {
                        return $"the parenthesis at column {index + 1} closes nothing that was opened";
                    }

                    break;
            }
        }

        return depth > 0 ? $"{depth} parenthes{(depth == 1 ? "is is" : "es are")} opened and never closed" : null;
    }

    /// <summary>
    /// What is wrong with how a template's <paramref name="text"/> is written (<see cref="FlowTemplate.Pieces(string)"/>), where
    /// something is: a placeholder left open, after which nothing the text reads would be seen, or one that names
    /// nothing, which no run could fill.
    /// </summary>
    /// <param name="text">A template's text.</param>
    /// <returns>The problem, in words, or <see langword="null"/> where every placeholder is closed and names something.</returns>
    public static string? TemplateSyntaxProblem(string text) => TemplateSyntaxProblem(text, quoted: false);

    /// <summary>
    /// Why <paramref name="text"/> is not written whole by the one grammar - a placeholder never closed, or one that names
    /// nothing - read with its placeholders' quoted text as their own where <paramref name="quoted"/>
    /// (<see cref="FlowTemplate.Pieces(string, bool)"/>); <see langword="null"/> where it is.
    /// </summary>
    /// <param name="text">The template.</param>
    /// <param name="quoted">Whether a placeholder's text in quotes is read as its own.</param>
    public static string? TemplateSyntaxProblem(string text, bool quoted)
    {
        ArgumentNullException.ThrowIfNull(text);

        foreach (var piece in FlowTemplate.Pieces(text, quoted))
        {
            if (piece.Kind == FlowTemplate.PieceKind.Unclosed)
            {
                return $"the placeholder at column {ColumnOf(text, piece.At)} of line {LineOf(text, piece.At)} is never closed";
            }

            if (piece.Kind == FlowTemplate.PieceKind.Placeholder && piece.Name.Length == 0)
            {
                return $"the placeholder at column {ColumnOf(text, piece.At)} of line {LineOf(text, piece.At)} names nothing (a brace meant literally is written twice)";
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="name"/> is one a step may not have (<see cref="ReservedNames"/>).</summary>
    /// <param name="name">A step's name, or a declared input's, param's or output's.</param>
    public static bool IsReserved(string name)
        => ReservedNames.Contains(name, StringComparer.Ordinal);

    /// <summary>Whether a read starting with <paramref name="root"/> reads the run's own names, and no step (<see cref="ReservedRoots"/>).</summary>
    /// <param name="root">A read's first segment.</param>
    public static bool IsRoot(string root)
        => ReservedRoots.Contains(root, StringComparer.Ordinal);

    /// <summary>The line, counted from 1, that <paramref name="index"/> sits on in <paramref name="text"/>.</summary>
    private static int LineOf(string text, int index) => text[..index].Count(character => character == '\n') + 1;

    /// <summary>The column, counted from 1, that <paramref name="index"/> sits at on its own line.</summary>
    private static int ColumnOf(string text, int index) => index - text[..index].LastIndexOf('\n');

    /// <summary>Adds the read <paramref name="name"/> is where it is not among <paramref name="read"/>, the reads given already (<see cref="Read.Given"/>).</summary>
    private static void Add(List<Read> reads, HashSet<(string, bool, bool)> read, string name, bool Template, bool insideAny)
    {
        var named = ReadOf(name, Template, insideAny);

        if (read.Add(named.Given))
        {
            reads.Add(named);
        }
    }

    /// <summary>Whether the first non-space character at <paramref name="index"/> opens a call.</summary>
    private static bool NextIsOpenParenthesis(string expression, int index)
        => SkipSpaces(expression, index) < expression.Length && expression[SkipSpaces(expression, index)] == '(';

    /// <summary>The position after the first non-space character at <paramref name="index"/>.</summary>
    private static int AfterOpenParenthesis(string expression, int index)
        => SkipSpaces(expression, index) + 1;

    private static int SkipSpaces(string expression, int index)
    {
        while (index < expression.Length && char.IsWhiteSpace(expression[index]))
        {
            index++;
        }

        return index;
    }

    /// <summary>A name starts with a letter or an underscore; digits may follow, and dashes within.</summary>
    private static bool StartsName(char character) => char.IsLetter(character) || character == '_';

    /// <summary>
    /// Reads one path as it is written whole, with no space inside it: segments of name characters
    /// joined by dots, each followed by any indexes into a list (<c>items[0]</c>). A dash is a name
    /// character, because a step's name may hold one; a dot is not, because it separates the
    /// segments of a read. Read in one pass, however many segments the path has.
    /// </summary>
    private static (string Name, int Next) ReadName(string expression, int index)
    {
        var end = index;

        while (true)
        {
            while (end < expression.Length && (char.IsLetterOrDigit(expression[end]) || expression[end] is '_' or '-'))
            {
                end++;
            }

            // An index is part of the path where it is written as one: '[', a whole number, ']'.
            while (end < expression.Length && expression[end] == '['
                && expression.IndexOf(']', end + 1) is var close and > 0
                && WholeNumber(expression[(end + 1)..close]) is not null)
            {
                end = close + 1;
            }

            // A dotted read: a.b, a.b.c. A trailing dot (a member the engine fills) ends the name here.
            if (end < expression.Length && expression[end] == '.' && end + 1 < expression.Length && StartsName(expression[end + 1]))
            {
                end++;
                continue;
            }

            return (expression[index..end], end);
        }
    }

    /// <summary>The position after the quoted string that starts at <paramref name="index"/>.</summary>
    private static int SkipQuoted(string expression, int index)
    {
        var quote = expression[index];
        var end = index + 1;

        while (end < expression.Length && expression[end] != quote)
        {
            end++;
        }

        return end < expression.Length ? end + 1 : end;
    }
}
