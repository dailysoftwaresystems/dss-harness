namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The reads refused for what they are, whatever the run holds: <c>run</c> with no name of the run's own after it - the run's
/// own are read by name alone - and <c>text</c> with anything but one name after it; and, of a reader that reads texts, a
/// text the workflow around the reading place declares by no name it gives (<see cref="Undeclared"/>, its words built here
/// alone, each reader telling only, where the name is none it sees, which workflow is around the reading place). The one owner of each such rule and its words: every
/// reader of those roots raises it where a path is read (<see cref="FlowRunValues.ReadBy"/>, the engine's and the advisor's
/// text), the check asks it of each path a placeholder or an expression reads as the engine parses it, indexes kept - the
/// undeclared text among them, by the texts the check finds for the reading step - and says it after its own "'x' reads 'y'",
/// and the fills of the readers of those roots - the engine's and the advisor's - ask it of each placeholder before the
/// placeholder is read (<see cref="Checked"/>), so a prompt file changed after the check that holds one is refused from what
/// it reads, whichever side of a <c>??</c> or a join the run would take - never passed over to be told as null later. What is
/// refused only for what the run holds - a bar or a text's file that does not read - is the reader's alone, raised where it
/// is read.
/// </summary>
internal static class FlowRefusedReads
{
    /// <summary>The root a text is read under.</summary>
    internal const string TextRoot = "text";

    /// <summary>Why a read of <c>text</c> with anything but one name after it is refused.</summary>
    internal const string TextByName = "a text is read by its name alone: {text.<name>} with nothing under it";

    /// <summary>
    /// Why a text of <paramref name="name"/> is refused where the workflow <paramref name="workflow"/> - the one around the
    /// reading place - declares none of it: the one sentence every reader of texts says it in, the check, the engine and the
    /// advisor alike, with what the reader saw beyond it (<paramref name="beyond"/>) after. Made here alone, from what each
    /// reader tells (<see cref="Of(FlowExpression.Path, Func{string, string?}, string?)"/>).
    /// </summary>
    /// <param name="workflow">The workflow whose texts the reading place sees first.</param>
    /// <param name="name">The text's name.</param>
    /// <param name="beyond">What the reader looked at beside that workflow and found none in either, said after it; null where it looked at nothing more.</param>
    private static string Undeclared(string workflow, string name, string? beyond)
        => $"the workflow '{workflow}' declares no text '{name}'{beyond}";

    /// <summary>Why <paramref name="path"/> is refused for what it is; null where it is not.</summary>
    /// <param name="path">The path, as it is written.</param>
    internal static string? Of(FlowExpression.Path path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.Root switch
        {
            FlowRunValues.Root when path.Steps is not [{ Key: not null }, ..] => $"the run's own are read by name alone, and this names none: {FlowRunValues.Own}",
            TextRoot when path.Steps is not [{ Key: not null }] => TextByName,
            _ => null,
        };
    }

    /// <summary>
    /// Why <paramref name="path"/> is refused for what it is where a reader of texts reads it: as <see cref="Of(FlowExpression.Path)"/>
    /// says, and a text of a name the workflow around the reading place declares none of, said in this class's words
    /// (<see cref="Undeclared"/>) with the workflow <paramref name="undeclared"/> names; null where it is not.
    /// </summary>
    /// <param name="path">The path, as it is written.</param>
    /// <param name="undeclared">The workflow around the reading place, which declares no text of the name; null where the name is one the reader sees.</param>
    /// <param name="beyond">What the reader looked at beside that workflow and found none in either, said after it; null where it looked at nothing more.</param>
    internal static string? Of(FlowExpression.Path path, Func<string, string?> undeclared, string? beyond = null)
    {
        ArgumentNullException.ThrowIfNull(undeclared);

        if (Of(path) is { } refused)
        {
            return refused;
        }

        return path.Root == TextRoot && path.Steps[0].Key! is var name && undeclared(name) is { } workflow ? Undeclared(workflow, name, beyond) : null;
    }

    /// <summary>Raises why <paramref name="path"/> is refused for what it is, where it is.</summary>
    /// <param name="path">The path, as it is written.</param>
    /// <exception cref="UnresolvedReadException">The path is refused for what it is.</exception>
    internal static void Refuse(FlowExpression.Path path)
    {
        if (Of(path) is { } why)
        {
            throw new UnresolvedReadException(why);
        }
    }

    /// <summary>Raises why <paramref name="path"/> is refused for what it is where a reader of texts reads it, where it is.</summary>
    /// <param name="path">The path, as it is written.</param>
    /// <param name="undeclared">The workflow around the reading place, which declares no text of the name; null where the name is one the reader sees.</param>
    /// <param name="beyond">What the reader looked at beside that workflow and found none in either; null where nothing more.</param>
    /// <exception cref="UnresolvedReadException">The path is refused for what it is.</exception>
    internal static void Refuse(FlowExpression.Path path, Func<string, string?> undeclared, string? beyond = null)
    {
        if (Of(path, undeclared, beyond) is { } why)
        {
            throw new UnresolvedReadException(why);
        }
    }

    /// <summary>
    /// <paramref name="expression"/>, each path it reads - on every side of every operator, each time it is written - looked
    /// at before any is read, so one refused for what it is refuses the whole whatever the run would take: asked by the fill
    /// of a reader of the run's own and of texts.
    /// </summary>
    /// <param name="expression">The expression, as parsed.</param>
    /// <param name="undeclared">The workflow around the reading place, which declares no text of the name; null where the name is one the reader sees.</param>
    /// <param name="beyond">What the reader looked at beside that workflow and found none in either; null where nothing more.</param>
    /// <exception cref="UnresolvedReadException">A path it reads is refused for what it is.</exception>
    internal static FlowExpression Checked(FlowExpression expression, Func<string, string?> undeclared, string? beyond = null)
    {
        ArgumentNullException.ThrowIfNull(expression);

        foreach (var path in expression.Paths())
        {
            Work.Step();
            Refuse(path, undeclared, beyond);
        }

        return expression;
    }
}
