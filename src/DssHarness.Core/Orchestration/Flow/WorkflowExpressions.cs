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
/// as literals. Two functions take a read of their own: <c>empty(x)</c>, whether a read holds
/// nothing, and <c>any(list, test)</c>, whether any member of a list meets a test written with
/// <c>it</c> for the member.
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
    /// of its ended work having settled them, and - read past a loop's first iteration alone - the filterFrom of that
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
        [AffectedTests] = JsonSchemaSubset.Reading.ListOf(JsonSchemaSubset.Reading.Of("string")),
        [LaterFilterFrom] = JsonSchemaSubset.Reading.Of("string"),
        // Each issue as the engine gives it (FlowNextIssue.Value), typed by the schema made from the same members.
        [NextRound] = JsonSchemaSubset.Reading.ListOf(JsonSchemaSubset.Read(FlowNextIssue.ValueSchema())),
    };

    /// <summary>
    /// The run's value that reads its record of affected tests: every unit a test step kept in it - under a key of it
    /// (<c>affected</c>), or chosen leg by leg under a work item - in the order the entries were first written, each once.
    /// Names alone: a leg a work item ran whole is not in it, which <c>filterFrom: items</c> reads leg by leg.
    /// </summary>
    public const string AffectedTests = "affectedTests";

    /// <summary>
    /// The run's value that holds the filterFrom of a later iteration's work: <c>both</c> where it is read in a scope past
    /// the first iteration of the nearest loop it is in, as <c>iteration</c> reads it, and absent - Missing, which <c>??</c>
    /// passes over - in a first iteration and outside every loop. A later round's work items come from a check of the round
    /// before, whose tests are in no baseline, so they run what their changes affect and the units named for them together:
    /// <c>run.laterFilterFrom ?? input.affectedFrom</c>.
    /// </summary>
    public const string LaterFilterFrom = "laterFilterFrom";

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
    /// issues it took, each item's class record as its closure check judged it, each class's closing claim alone, the
    /// hotspots of those checks, the classes its reviews reopened with how many rounds, each item's counts, and what its
    /// record of affected tests holds, of every entry and of the work item the read is made in - never values for an
    /// expression. What each says of the classes is gathered by one owner (<see cref="FlowClosureRecords"/>), and what an
    /// entry of affected tests says by another (<see cref="FlowAffectedTests.Told"/>).
    /// </summary>
    public static IReadOnlyList<string> RunTexts { get; } = ["ran", "notRun", "red", "leftover", "assumptions", "preExisting", RunClosure, RunClaims, RunHotspots, RunReopened, RunCounts, RunAffected, RunItemAffected];

    /// <summary>The run's text of every entry of its record of affected tests, each as it reads (<see cref="FlowAffectedTests.Told"/>), one to a line - for the self-audit.</summary>
    public const string RunAffected = "affected";

    /// <summary>
    /// The run's text of the entries of its record of affected tests that are the work item's the read is made in - what
    /// its test steps chose and kept, under the item or under the key a step that names its units filled - each as it reads,
    /// one to a line: for a review of the item, whatever its test steps ran or skipped. Read outside every work item, a
    /// sentence that says so.
    /// </summary>
    public const string RunItemAffected = "itemAffected";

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
    /// <param name="InsideAny">Whether the read sits in the test of an <c>any(...)</c>, where <c>it</c> names the member.</param>
    public sealed record Read(string Root, string Whole, bool Template, bool InsideAny)
    {
        /// <summary>
        /// The read's names in order, its indexes left out - <c>plan</c>, <c>items</c>, <c>ok</c> of
        /// <c>plan.items[0].ok</c> - as a name is looked up: an index is a place in a list, and names nothing.
        /// </summary>
        public IReadOnlyList<string> Names => [.. Whole.Split('.').Select(segment => segment.IndexOf('[') is var open and >= 0 ? segment[..open] : segment)];
    }

    /// <summary>
    /// <paramref name="written"/> as a read, the one way the scanner here and <see cref="FlowExpression"/> alike spell
    /// one: its dotted segments trimmed of space and joined again, its root the first name without an index.
    /// </summary>
    /// <param name="written">The read, as the expression or the placeholder wrote it.</param>
    /// <param name="template">Whether it came out of a <c>{...}</c> placeholder.</param>
    /// <param name="insideAny">Whether it sits in an <c>any(...)</c>.</param>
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
    /// Every name <paramref name="expression"/> reads, in the order it reads them, once each.
    /// </summary>
    /// <param name="expression">An expression, or a template's text.</param>
    /// <remarks>An empty expression reads nothing; that it is empty is the validator's to refuse.</remarks>
    public static IReadOnlyList<Read> ReadsOf(string expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        var reads = new List<Read>();
        var read = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;

        // One entry per open '(': whether it opened an any(...) call, whose test may read 'it' - and how many of them
        // are open, so a read is told inside one in a step however deep the calls nest.
        var calls = new Stack<bool>();
        var anys = 0;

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

                Add(reads, read, expression[(index + 1)..end], Template: true, anys > 0);
                index = end + 1;
                continue;
            }

            if (character == '(')
            {
                calls.Push(false);
                index++;
                continue;
            }

            if (character == ')' && calls.Count > 0)
            {
                anys -= calls.Pop() ? 1 : 0;
                index++;
                continue;
            }

            if (StartsName(character))
            {
                var (name, next) = ReadName(expression, index);
                index = next;

                // any( opens a context in which 'it' names the member; its '(' is consumed here, so
                // that the call's own parenthesis is the one marked.
                if (string.Equals(name, "any", StringComparison.Ordinal) && NextIsOpenParenthesis(expression, index))
                {
                    calls.Push(true);
                    anys++;
                    index = AfterOpenParenthesis(expression, index);
                    continue;
                }

                if (name.Length == 0 || char.IsDigit(name[0]) || Literals.Contains(name, StringComparer.Ordinal))
                {
                    continue;
                }

                Add(reads, read, name, Template: false, anys > 0);
                continue;
            }

            index++;
        }

        return reads;
    }

    /// <summary>
    /// Every name <paramref name="text"/> reads through a <c>{...}</c> placeholder, as the one template grammar reads
    /// them (<see cref="FlowTemplate.Pieces(string)"/>), in the order they sit in the text, once each.
    /// </summary>
    /// <param name="text">A template's text: any run of it may hold one or more <c>{...}</c> placeholders.</param>
    /// <remarks>An empty text reads nothing; that it is empty is the validator's to refuse.</remarks>
    public static IReadOnlyList<Read> TemplateReads(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var reads = new List<Read>();
        var read = new HashSet<string>(StringComparer.Ordinal);

        foreach (var piece in FlowTemplate.Pieces(text).TakeWhile(piece => piece.Kind != FlowTemplate.PieceKind.Unclosed))
        {
            if (piece.Kind == FlowTemplate.PieceKind.Placeholder && piece.Name is { Length: > 0 } name)
            {
                Add(reads, read, name, Template: true, insideAny: false);
            }
        }

        return reads;
    }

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

    /// <summary>Adds the read <paramref name="name"/> is where its whole name is not among <paramref name="read"/>, the names read already.</summary>
    private static void Add(List<Read> reads, HashSet<string> read, string name, bool Template, bool insideAny)
    {
        var named = ReadOf(name, Template, insideAny);

        if (read.Add(named.Whole))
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
