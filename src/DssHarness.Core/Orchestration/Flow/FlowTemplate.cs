using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The one grammar every template of a run is read and filled by - a pause step's question, a step key that hands text
/// on, a pull request's base, a prompt - the configuration's own (<see cref="Execution.LegPathNames.Fill"/>): a brace
/// doubled stands for one, <c>{{</c> and <c>}}</c> alike; another expander's <c>${...}</c> is left as written; and
/// any other text in braces is a placeholder, closed on its own line before the next one opens, whose name is all its
/// braces hold: an expression read by the roots the caller's reader reads, every operator of it part of the name -
/// <c>||</c> as any other, a single <c>|</c> none, which the expression's grammar refuses - its value written as a template
/// writes it.
/// </summary>
public static class FlowTemplate
{
    /// <summary>What one piece of a template is.</summary>
    public enum PieceKind
    {
        /// <summary>Text, standing for itself: a brace doubled written once, another expander's group as written.</summary>
        Text,

        /// <summary>A placeholder: <see cref="Piece.Text"/> is what its braces hold.</summary>
        Placeholder,

        /// <summary>A placeholder never closed - nothing past it is read - and <see cref="Piece.Text"/> the rest of the template from it.</summary>
        Unclosed,
    }

    /// <summary>One piece of a template, in the order the template holds them.</summary>
    /// <param name="At">Where it starts in the template.</param>
    /// <param name="Text">What it holds, as its <paramref name="Kind"/> says.</param>
    /// <param name="Kind">What it is.</param>
    public readonly record struct Piece(int At, string Text, PieceKind Kind)
    {
        /// <summary>The name a placeholder reads: all its braces hold, trimmed, so nothing written in them is passed over unread; empty where they hold nothing.</summary>
        public string Name => Text.Trim();

        /// <summary>
        /// Whether a prompt is each agent's own from here on: the text begins with the heading that says so
        /// (<see cref="AgentPromptParts.OwnPart"/>), as the template itself holds it - never one a value filled in holds.
        /// </summary>
        public bool Own { get; init; }
    }

    /// <summary>
    /// <paramref name="template"/> in its pieces, by the one grammar: what is text, and what each placeholder holds,
    /// up to one never closed, which ends them.
    /// </summary>
    /// <param name="template">The template, as it is written.</param>
    public static IEnumerable<Piece> Pieces(string template) => Pieces(template, quoted: false);

    /// <summary>
    /// <paramref name="template"/> in its pieces, by the one grammar - where <paramref name="quoted"/>, a placeholder's
    /// quoted text read as its own: a brace between quotes, as a JSONPath query's quoted name may hold, neither closes
    /// the placeholder nor opens another, and a backslash between them escapes the character after it.
    /// </summary>
    /// <param name="template">The template, as it is written.</param>
    /// <param name="quoted">Whether a placeholder's text in quotes is read as its own.</param>
    public static IEnumerable<Piece> Pieces(string template, bool quoted)
    {
        ArgumentNullException.ThrowIfNull(template);

        return Pieces(new Execution.LegPathNames.Literals(template), quoted);
    }

    /// <summary>
    /// The template <paramref name="literals"/> tells the brace groups of, in its pieces, as
    /// <see cref="Pieces(string, bool)"/> reads them: walked once, from its start to its end, every place asked once and
    /// in order, so the groups are sought in time linear in the template's length (<see cref="Execution.LegPathNames.Literals.Spanned"/>).
    /// </summary>
    /// <param name="literals">The brace groups of the template, which hold it.</param>
    /// <param name="quoted">Whether a placeholder's text in quotes is read as its own.</param>
    internal static IEnumerable<Piece> Pieces(Execution.LegPathNames.Literals literals, bool quoted)
    {
        ArgumentNullException.ThrowIfNull(literals);

        return Read(literals, quoted);
    }

    /// <summary>
    /// Where the placeholder whose <c>{</c> is at <paramref name="at"/> ends: the first <c>}</c> on its line, before
    /// the next <c>{</c> opens - neither counted between quotes where <paramref name="quoted"/>; -1 where there is none.
    /// </summary>
    private static int End(string template, int at, bool quoted)
    {
        char? quote = null;
        var escaped = false;

        for (var next = at + 1; next < template.Length; next++)
        {
            var character = template[next];

            if (character == '\n')
            {
                return -1;
            }

            if (escaped)
            {
                escaped = false;
            }
            else if (quote is { } open)
            {
                escaped = character == '\\';
                quote = character == open ? null : quote;
            }
            else if (character == '}')
            {
                return next;
            }
            else if (character == '{')
            {
                return -1;
            }
            else if (quoted && character is '\'' or '"')
            {
                quote = character;
            }
        }

        return -1;
    }

    private static IEnumerable<Piece> Read(Execution.LegPathNames.Literals literals, bool quoted)
    {
        var template = literals.Template;
        var text = new StringBuilder();
        var textAt = 0;
        var at = 0;

        while (at < template.Length)
        {
            if (text.Length == 0)
            {
                textAt = at;
            }

            // A doubled brace and another expander's group are text, by the configuration's own rule of them.
            if (literals.At(at) is { } literal)
            {
                text.Append(literal.Text);
                at += literal.Length;
                continue;
            }

            if (template[at] != '{')
            {
                text.Append(template[at]);
                at++;
                continue;
            }

            if (text.Length > 0)
            {
                yield return new(textAt, text.ToString(), PieceKind.Text);
                text.Clear();
            }

            // A placeholder is closed on its own line, before the next one opens: a '}' further on closes another.
            var close = End(template, at, quoted);

            if (close < 0)
            {
                yield return new(at, template[at..], PieceKind.Unclosed);
                yield break;
            }

            yield return new(at, template[(at + 1)..close], PieceKind.Placeholder);
            at = close + 1;
        }

        if (text.Length > 0)
        {
            yield return new(textAt, text.ToString(), PieceKind.Text);
        }
    }

    /// <summary>
    /// Fills <paramref name="template"/>, each name in braces read by <paramref name="read"/>. A name that reads nothing
    /// says why, in <paramref name="problem"/>, and fills nothing.
    /// </summary>
    /// <param name="template">The template, as the definition spells it.</param>
    /// <param name="read">Reads one path of a name, as the run's expressions read it.</param>
    /// <param name="problem">Why it could not be filled; null where it was.</param>
    /// <returns>The text filled; null where it could not be.</returns>
    public static string? Fill(string template, Func<FlowExpression.Path, FlowExpression.PathRead> read, out string? problem)
        => FillAroundSkills(template, read, out problem) is { } filled ? Joined(filled) : null;

    /// <summary>
    /// Fills <paramref name="template"/> as <see cref="Fill(string, Func{FlowExpression.Path, FlowExpression.PathRead}, out string?)"/>
    /// does, each placeholder asked of <paramref name="check"/> before anything of it is read: the fill of a reader of the
    /// run's own and of texts (<see cref="FlowRefusedReads.Checked"/>).
    /// </summary>
    /// <param name="template">The template, as the definition spells it.</param>
    /// <param name="read">Reads one path of a name, as the run's expressions read it.</param>
    /// <param name="check">Gives a placeholder's expression back, or raises why it is refused for what it reads.</param>
    /// <param name="problem">Why it could not be filled; null where it was.</param>
    /// <returns>The text filled; null where it could not be.</returns>
    internal static string? FillChecked(string template, Func<FlowExpression.Path, FlowExpression.PathRead> read, Func<FlowExpression, FlowExpression> check, out string? problem)
        => FillAroundSkills(template, read, spell: null, values: null, check, out problem) is { } filled ? Joined(filled) : null;

    /// <summary>
    /// Fills <paramref name="template"/>, the text of a question, as <see cref="FillChecked"/> does, but each list and each
    /// object said to the person asked in plain words, never as JSON (<see cref="FlowAskedText"/>).
    /// </summary>
    /// <param name="template">The question, as the definition spells it.</param>
    /// <param name="read">Reads one path of a name, as the run's expressions read it.</param>
    /// <param name="check">Gives a placeholder's expression back, or raises why it is refused for what it reads.</param>
    /// <param name="problem">Why it could not be filled; null where it was.</param>
    /// <returns>The question filled; null where it could not be.</returns>
    internal static string? FillAsked(string template, Func<FlowExpression.Path, FlowExpression.PathRead> read, Func<FlowExpression, FlowExpression> check, out string? problem)
        => FillAsked(template, name => Asked(read, check(FlowExpression.Parse(name)).Evaluate), out problem);

    /// <summary>
    /// The value of a question's placeholder: where it is the one text of what the run's loops left, whose lists are JSON, each
    /// loop with what it left in its place, said as every other object is. Every operator reads the text, as in a prompt and as
    /// the check types it.
    /// </summary>
    /// <param name="read">Reads one path of a name.</param>
    /// <param name="valueBy">The placeholder's value by a reader of its paths.</param>
    internal static FlowValue Asked(Func<FlowExpression.Path, FlowExpression.PathRead> read, Func<Func<FlowExpression.Path, FlowExpression.PathRead>, FlowValue> valueBy)
    {
        FlowExpression.PathRead? loops = null;
        var value = valueBy(path =>
        {
            var one = read(path);
            loops = one.Left is null ? loops : one;

            return one;
        });

        return loops is { Left: { } left } text && value.AsTemplateText() == text.Value.AsTemplateText() ? FlowValue.Of(left) : value;
    }

    /// <summary>Fills <paramref name="template"/> as the overload beside it does, each placeholder's value the one <paramref name="valueOf"/> gives its name.</summary>
    /// <param name="template">The question, as the definition spells it.</param>
    /// <param name="valueOf">The value of one placeholder's name, as its braces hold it.</param>
    /// <param name="problem">Why it could not be filled; null where it was.</param>
    /// <returns>The question filled; null where it could not be.</returns>
    internal static string? FillAsked(string template, Func<string, FlowValue> valueOf, out string? problem)
        => FillAroundSkills(template, valueOf, spell: null, values: null, out problem, asked: true) is { } filled ? Joined(filled) : null;

    /// <summary>
    /// Fills <paramref name="template"/> as <see cref="Fill"/> does, but each placeholder that names a skill
    /// (<see cref="AgentSkills.Names"/>) kept in its place as a piece of its own: a reason step's prompt, whose skills
    /// its runner hands over. What was filled is never read as a template again - a brace a value holds stays a brace,
    /// and a skill a value names, a person's words among them, stays text. A name that reads nothing says why, in
    /// <paramref name="problem"/>, and fills nothing.
    /// </summary>
    /// <param name="template">The template, as the definition spells it.</param>
    /// <param name="read">Reads one path of a name, as the run's expressions read it.</param>
    /// <param name="problem">Why it could not be filled; null where it was.</param>
    /// <returns>
    /// The text filled, in order: <see cref="PieceKind.Text"/> pieces holding what was filled, and a
    /// <see cref="PieceKind.Placeholder"/> piece for each skill, holding what its braces hold; null where it could not be.
    /// </returns>
    public static IReadOnlyList<Piece>? FillAroundSkills(string template, Func<FlowExpression.Path, FlowExpression.PathRead> read, out string? problem)
        => FillAroundSkills(template, read, spell: null, out problem);

    /// <summary>
    /// Fills <paramref name="template"/> as the overload beside it does, with one case spelled rather than refused or
    /// filled as null: a placeholder that reads nothing, or null, where <paramref name="spell"/> says what it names - a
    /// step that left no output in this run, as a prompt's placeholder is filled for its agent, so the agent is told what
    /// it does not have - fills with the sentence <paramref name="spell"/> gives it. A name that reads nothing and is
    /// spelled nothing says why, in <paramref name="problem"/>, and fills nothing.
    /// </summary>
    /// <param name="template">The template, as the definition spells it.</param>
    /// <param name="read">Reads one path of a name, as the run's expressions read it.</param>
    /// <param name="spell">What a placeholder that reads nothing is filled with, where what it names left no output; null where nothing is.</param>
    /// <param name="problem">Why it could not be filled; null where it was.</param>
    /// <returns>
    /// The text filled, in order: each <see cref="PieceKind.Text"/> piece holding what was filled, and a
    /// <see cref="PieceKind.Placeholder"/> piece for each skill, holding what its braces hold; null where it could not be.
    /// </returns>
    public static IReadOnlyList<Piece>? FillAroundSkills(string template, Func<FlowExpression.Path, FlowExpression.PathRead> read, Func<string, string?>? spell, out string? problem)
        => FillAroundSkills(template, read, spell, values: null, out problem);

    /// <summary>
    /// Fills <paramref name="template"/> as the overload beside it does, and adds to <paramref name="values"/> each value a
    /// placeholder was filled with, in order - what the run handed the template, never its own words, nor a sentence
    /// <paramref name="spell"/> gave for what left no output: a reason step's request, its work item and the upstream
    /// outputs it reads, which its context pack is seeded from (<see cref="Codebase.ContextPackRequest.Prompt"/>).
    /// </summary>
    /// <param name="template">The template, as the definition spells it.</param>
    /// <param name="read">Reads one path of a name, as the run's expressions read it.</param>
    /// <param name="spell">What a placeholder that reads nothing is filled with, where what it names left no output; null where nothing is.</param>
    /// <param name="values">Where each value filled in is added, in order; null where none is kept.</param>
    /// <param name="problem">Why it could not be filled; null where it was.</param>
    /// <returns>The pieces <see cref="FillAroundSkills(string, Func{FlowExpression.Path, FlowExpression.PathRead}, Func{string, string?}, out string?)"/> returns; null where it could not be filled.</returns>
    public static IReadOnlyList<Piece>? FillAroundSkills(string template, Func<FlowExpression.Path, FlowExpression.PathRead> read, Func<string, string?>? spell, ICollection<string>? values, out string? problem)
        => FillAroundSkills(template, read, spell, values, check: null, out problem);

    /// <summary>
    /// Fills <paramref name="template"/> as the overload beside it does, each placeholder asked of <paramref name="check"/>,
    /// where one is given, before anything of it is read: the fill of a reader of the run's own and of texts - the engine's
    /// and the advisor's - refuses a placeholder where a path it reads on any side is refused for what it is
    /// (<see cref="FlowRefusedReads.Checked"/>), whichever side the run would take. A reader of neither - the reporter's,
    /// the analyst's - gives none, and a placeholder of those roots reads nothing there.
    /// </summary>
    /// <param name="template">The template, as the definition spells it.</param>
    /// <param name="read">Reads one path of a name, as the run's expressions read it.</param>
    /// <param name="spell">What a placeholder that reads nothing is filled with, where what it names left no output; null where nothing is.</param>
    /// <param name="values">Where each value filled in is added, in order; null where none is kept.</param>
    /// <param name="check">Gives a placeholder's expression back, or raises why it is refused for what it reads; null where nothing is asked.</param>
    /// <param name="problem">Why it could not be filled; null where it was.</param>
    /// <returns>The pieces <see cref="FillAroundSkills(string, Func{FlowExpression.Path, FlowExpression.PathRead}, Func{string, string?}, out string?)"/> returns; null where it could not be filled.</returns>
    internal static IReadOnlyList<Piece>? FillAroundSkills(string template, Func<FlowExpression.Path, FlowExpression.PathRead> read, Func<string, string?>? spell, ICollection<string>? values, Func<FlowExpression, FlowExpression>? check, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(read);

        return FillAroundSkills(template, name => (check is null ? FlowExpression.Parse(name) : check(FlowExpression.Parse(name))).Evaluate(read), spell, values, out problem);
    }

    /// <summary>Fills <paramref name="template"/> as the overload beside it does, each placeholder's value the one <paramref name="valueOf"/> gives its name.</summary>
    /// <param name="template">The template, as the definition spells it.</param>
    /// <param name="valueOf">The value of one placeholder's name, as its braces hold it.</param>
    /// <param name="spell">What a placeholder that reads nothing is filled with; null where nothing is.</param>
    /// <param name="values">Where each value filled in is added, in order; null where none is kept.</param>
    /// <param name="problem">Why it could not be filled; null where it was.</param>
    /// <param name="asked">Whether the template is a question's, whose lists and objects are said in plain words (<see cref="FlowAskedText"/>).</param>
    internal static IReadOnlyList<Piece>? FillAroundSkills(string template, Func<string, FlowValue> valueOf, Func<string, string?>? spell, ICollection<string>? values, out string? problem, bool asked = false)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(valueOf);

        var pieces = new List<Piece>();
        var filled = new StringBuilder(template.Length);
        var filledAt = 0;
        var own = false;

        void Close(int at)
        {
            if (filled.Length > 0)
            {
                pieces.Add(new(filledAt, filled.ToString(), PieceKind.Text) { Own = own });
                filled.Clear();
                own = false;
            }

            filledAt = at;
        }

        foreach (var piece in Pieces(template))
        {
            if (piece.Kind == PieceKind.Text)
            {
                if (AgentPromptParts.OwnPartIn(piece.Text, atTheTop: piece.At == 0) is { } from)
                {
                    filled.Append(piece.Text, 0, from);
                    Close(piece.At + from);
                    filled.Append(piece.Text, from, piece.Text.Length - from);
                    own = true;
                    continue;
                }

                filled.Append(piece.Text);
                continue;
            }

            if (piece.Kind == PieceKind.Unclosed || piece.Name is not { Length: > 0 } name)
            {
                problem = $"'{(piece.Kind == PieceKind.Unclosed ? piece.Text : $"{{{piece.Text}}}")}' is no name in braces";
                return null;
            }

            // A skill's name is a reason step's prompt's alone, and is not read here: the folder is handed over where
            // the step starts, by its runner, which puts the skill's block where the placeholder stands. The
            // definition's check refuses the name in every other key a template fills.
            if (AgentSkills.Names(name))
            {
                Close(piece.At);
                pieces.Add(piece);
                filledAt = piece.At + piece.Text.Length + 2;
                continue;
            }

            try
            {
                var value = valueOf(name);

                // A step that left no output reads nothing through a member of it, and null whole - a skipped step's
                // output is none: either way it is spelled where spell says what it names, and only a read of nothing it
                // does not spell is refused; a null it does not spell - a member an output holds as null - is filled as one.
                if ((value.IsMissing || value.IsNull) && spell?.Invoke(name) is { } sentence)
                {
                    filled.Append(sentence);
                    continue;
                }

                if (value.IsMissing)
                {
                    problem = $"'{{{name}}}' reads nothing";
                    return null;
                }

                // On lines of its own, a list begins one: the blanks that led to it on a line end nothing.
                if (asked && EndsItsLine(template, piece) && FlowAskedText.Lines(value) is { } lines)
                {
                    while (filled.Length > 0 && filled[^1] is ' ' or '\t')
                    {
                        filled.Length--;
                    }

                    if (filled.Length > 0 && filled[^1] != '\n')
                    {
                        filled.Append('\n');
                    }

                    filled.Append(lines);
                    values?.Add(lines);
                    continue;
                }

                var text = asked ? FlowAskedText.Within(value) : value.AsTemplateText();
                filled.Append(text);
                values?.Add(text);
            }
            catch (UnresolvedReadException unreadable)
            {
                problem = $"'{{{name}}}': {unreadable.Message}";
                return null;
            }
            catch (ArgumentException notWhole)
            {
                problem = $"'{{{name}}}': {notWhole.Message}";
                return null;
            }
        }

        Close(template.Length);
        problem = null;
        return pieces;
    }

    /// <summary>Whether nothing but blanks stands after <paramref name="placeholder"/> on its line of <paramref name="template"/>.</summary>
    private static bool EndsItsLine(string template, Piece placeholder)
    {
        var after = template.AsSpan(placeholder.At + placeholder.Text.Length + 2);

        foreach (var character in after)
        {
            if (character is '\n' or '\r')
            {
                return true;
            }

            if (character is not (' ' or '\t'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The names <paramref name="template"/>'s placeholders read, each time one is written, a skill's none of them.</summary>
    /// <param name="template">The template, as the definition spells it.</param>
    internal static IEnumerable<string> Named(string template)
        => Pieces(template).Where(piece => piece.Kind == PieceKind.Placeholder && !AgentSkills.Names(piece.Name)).Select(piece => piece.Name).OfType<string>();

    /// <summary>
    /// Filled pieces (<see cref="FillAroundSkills(string, Func{FlowExpression.Path, FlowExpression.PathRead}, Func{string, string?}, out string?)"/>) as one text: each filled text as it is, and each skill's
    /// placeholder written back in its braces, where nothing hands its skill over.
    /// </summary>
    /// <param name="pieces">The pieces, in order.</param>
    public static string Joined(IReadOnlyList<Piece> pieces)
    {
        ArgumentNullException.ThrowIfNull(pieces);

        return string.Concat(pieces.Select(piece => piece.Kind == PieceKind.Placeholder ? $"{{{piece.Text}}}" : piece.Text));
    }

    /// <summary>
    /// The branch the flow's pull request is opened against, where its <c>pull-request</c> step names one with
    /// <c>base</c>: filled from the run's inputs and its name, which is all a base may read (V16-V19), so the run's start
    /// and its <c>orient</c> step fill it alike. Null where no pull-request step names a base; the definition's check
    /// holds every one that does to the same text.
    /// </summary>
    /// <param name="definition">The workflow.</param>
    /// <param name="inputs">The run's inputs, resolved.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="problem">Why the base could not be filled; null where it was, or where none is named.</param>
    public static string? PullRequestBase(WorkflowDefinition definition, IReadOnlyDictionary<string, string> inputs, string run, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(run);

        problem = null;

        if (FlowScope.Of(definition).OfType("pull-request").Select(placed => placed.Step).FirstOrDefault(step => step.Base is not null) is not { Base: { } template })
        {
            return null;
        }

        return Fill(
            template,
            path => path.Root switch
            {
                "input" => new(FlowValue.Of(FlowInputs.AsObject(inputs)), 0),
                "run" => new(FlowValue.Of(new JsonObject { ["name"] = run }), 0),
                _ => new(FlowValue.Missing, 0),
            },
            out problem);
    }
}
