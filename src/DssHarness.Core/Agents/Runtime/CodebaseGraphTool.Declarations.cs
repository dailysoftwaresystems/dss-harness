using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The declarations of one file the graph parsed, as the file stood when they were read
/// (<see cref="CodebaseGraphTool.DeclarationsAsync"/>): each with its span and its hash as the file's lines gave them then -
/// what a search's hits are shown under, what a range of the file is named by and what a whole read of it is answered with,
/// so the graph is in the answers of the tools an agent reads with, and costs it no turn of its own.
/// </summary>
public sealed class GraphFileDeclarations
{
    private readonly Dictionary<string, GraphCard> _held;

    /// <summary>The declarations of the file at <paramref name="path"/> that <paramref name="view"/> holds, those its lines confirmed.</summary>
    internal GraphFileDeclarations(CodebaseGraphQueries view, string path, IReadOnlyList<GraphCard> cards, int moved)
    {
        View = view;
        Path = path;
        Cards = cards;
        Moved = moved;
        _held = cards.ToDictionary(card => card.Id, StringComparer.Ordinal);
    }

    /// <summary>The view the declarations were read from: the tool's as it stood, or the one an extraction of the file left.</summary>
    internal CodebaseGraphQueries View { get; }

    /// <summary>The file, by the path the view holds it at.</summary>
    public string Path { get; }

    /// <summary>
    /// The file's declarations as an outline of it gives them (<see cref="CodebaseGraphQueries.OutlineFile"/>), in the file's
    /// order, each whose lines the file held as the graph read them - its hash the one those lines give.
    /// </summary>
    public IReadOnlyList<GraphCard> Cards { get; }

    /// <summary>
    /// How many of the file's declarations were left out: their lines changed since the graph read the file, and the view
    /// they were read from does not hold them as they are - one the graph has not checked again yet, or could not.
    /// </summary>
    public int Moved { get; }

    /// <summary>
    /// The innermost declaration - a type, a member, a section (<see cref="CodeNodeKinds.Declarations"/>) - that holds
    /// <paramref name="line"/>, as a text hit is turned to a card (<see cref="CodebaseGraphQueries.AtLine(string, int)"/>); null where the
    /// line is in none - outside every declaration, in a namespace or a project alone, or in one whose lines changed since
    /// the graph read the file.
    /// </summary>
    /// <param name="line">A line of the file, from 1.</param>
    public GraphCard? Holding(long line)
        => line is < 1 or > int.MaxValue ? null
            : ReadAlone ? Cards.Where(card => CodeNodeKinds.Declarations.Contains(card.Kind, StringComparer.Ordinal) && card.Start <= line && line <= card.End)
                .OrderByDescending(card => card.Start).ThenBy(card => card.End).FirstOrDefault()
            : View.AtLine(Path, (int)line) is { } card
                && CodeNodeKinds.Declarations.Contains(card.Kind, StringComparer.Ordinal)
                && _held.TryGetValue(card.Id, out var held)
                    ? held
                    : null;

    /// <summary>Whether the declarations are the file's read alone (<see cref="CodebaseGraphCheckAgain.Alone"/>), which the view does not hold as they are.</summary>
    internal bool ReadAlone { get; init; }

    /// <summary>
    /// The declaration that holds <paramref name="line"/> (<see cref="Holding"/>), as an answer names it beside its file: by its
    /// name after its type's and its lines (<see cref="GraphLines.NameAndLines"/>) - or, of a lambda or a function inside a
    /// member, that member, which is what a reader looks for by its name; null where none holds the line.
    /// </summary>
    /// <param name="line">A line of the file, from 1.</param>
    public string? NameHolding(long line)
        => Holding(line) is { } card && Standing.TryGetValue(card.Id, out var stands) ? GraphLines.NameAndLines(stands.Name, stands.Card) : null;

    /// <summary>
    /// The declarations that begin by line <paramref name="last"/> and end from line <paramref name="first"/> on, in the file's
    /// order, each with the words an answer names it by; none inside a member, which that member's name tells.
    /// </summary>
    /// <param name="first">The first line, from 1.</param>
    /// <param name="last">The last line, inclusive.</param>
    public IReadOnlyList<(GraphCard Card, string Name)> Named(long first, long last)
        => [.. Meeting(first, last).Select(card => Standing[card.Id]).Where(stands => stands.Own).Select(stands => (stands.Card, GraphLines.NameAndLines(stands.Name, stands.Card)))];

    /// <summary>What each of the file's declarations is named by, made once, as it is first asked: by the lines alone, so that of a file read alone is named as any is.</summary>
    private Dictionary<string, (GraphCard Card, string Name, bool Own)> Standing => _standing ??= Stands();

    private Dictionary<string, (GraphCard Card, string Name, bool Own)>? _standing;

    /// <summary>
    /// One pass over the declarations in the file's order, those around the one passed held: the member a declaration stands
    /// inside names it, else the type nearest around it leads its own name. A type holds what begins and ends on its own lines, and a
    /// member only what is less than all of them, for several members of one line are none inside another.
    /// </summary>
    private Dictionary<string, (GraphCard Card, string Name, bool Own)> Stands()
    {
        var stands = new Dictionary<string, (GraphCard Card, string Name, bool Own)>(StringComparer.Ordinal);
        var around = new Stack<(GraphCard Card, string Name)>();

        foreach (var card in Cards.Where(card => CodeNodeKinds.Declarations.Contains(card.Kind, StringComparer.Ordinal)).OrderBy(card => card.Start).ThenByDescending(card => card.End).ThenByDescending(IsType))
        {
            while (around.TryPeek(out var top) && !(card.End <= top.Card.End && (IsType(top.Card) || card.Start > top.Card.Start || card.End < top.Card.End)))
            {
                around.Pop();
            }

            var inside = around.TryPeek(out var holder);

            if (inside && card.Kind == CodeNodeKinds.Member && holder.Card.Kind == CodeNodeKinds.Member)
            {
                stands[card.Id] = (holder.Card, holder.Name, false);
                continue;
            }

            var name = inside && IsType(holder.Card) ? $"{holder.Card.Name}.{card.Name}" : card.Name;
            stands[card.Id] = (card, name, true);
            around.Push((card, name));
        }

        return stands;

        static bool IsType(GraphCard card) => card.Kind == CodeNodeKinds.Type;
    }

    /// <summary>
    /// The declarations - types, members, sections - whose lines meet the lines <paramref name="first"/> to
    /// <paramref name="last"/>, those that hold them among them, in the file's order.
    /// </summary>
    /// <param name="first">The first line, from 1.</param>
    /// <param name="last">The last line, inclusive.</param>
    public IReadOnlyList<GraphCard> Meeting(long first, long last)
        => [.. Cards.Where(card => CodeNodeKinds.Declarations.Contains(card.Kind, StringComparer.Ordinal) && card.Start <= last && card.End >= first)];
}

/// <summary>The graph's part in the answers of the runtime's reads: a file's declarations as it stands now, and a whole read answered with its outline.</summary>
public sealed partial class CodebaseGraphTool
{
    /// <summary>
    /// The declarations of the file at <paramref name="path"/> as the file stands now, where the view holds it as one it
    /// parsed and the step's reads reach it: those the file's lines confirm (<see cref="ConfirmedDeclarationsAsync"/>), and,
    /// where any moved and the tool may check the file again, the file checked again - the one file the call names, in one
    /// check (<see cref="ReadAgainAsync"/>) - and answered from the view that leaves, as a moved body is; a declaration whose
    /// lines the file still does not hold as the graph read them left out and counted, so no span or hash given stands for
    /// lines the file does not hold. A check that cannot be made says nothing: the declarations are those the lines confirm.
    /// Null where the view holds no parsed file there, the step's reads do not reach it, or it does not read now.
    /// </summary>
    /// <param name="path">The file, relative to the tree, as the reader spells it.</param>
    /// <param name="cancellationToken">Stops the reading and the extraction.</param>
    public async Task<GraphFileDeclarations?> DeclarationsAsync(string path, CancellationToken cancellationToken)
    {
        var declarations = await ConfirmedDeclarationsAsync(path, cancellationToken).ConfigureAwait(false);

        return declarations is { Moved: > 0 } && await ReadAgainAsync([declarations.Path], cancellationToken).ConfigureAwait(false)
            ? await ConfirmedDeclarationsAsync(path, cancellationToken).ConfigureAwait(false)
            : declarations;
    }

    /// <summary>
    /// The declarations of the file at <paramref name="path"/> as the view holds them, where it holds the file as one it
    /// parsed and the step's reads reach it, each checked against the file as it stands now - the file read fresh, as a
    /// body's is, and each declaration's hash checked against the lines it spans now - and never checked again by the graph:
    /// a declaration whose lines the file no longer holds as the graph read them is left out and counted
    /// (<see cref="GraphFileDeclarations.Moved"/>), for a caller that checks every moved file of its call together
    /// (<see cref="ReadAgainAsync"/>) - a search, which meets them file by file. Null where the view holds no parsed file
    /// there, the step's reads do not reach it, or it does not read now.
    /// </summary>
    /// <param name="path">The file, relative to the tree, as the reader spells it.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <param name="charsets">What says the character set of each file by its path, asked once for a call that reads several (<see cref="CharsetsNow"/>); null of a call that reads this one alone.</param>
    internal async Task<GraphFileDeclarations?> ConfirmedDeclarationsAsync(string path, CancellationToken cancellationToken, Func<string, Func<CharacterSet?>?>? charsets = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var view = Queries;

        if (Held(view, path) is not { } held || !view.Parsed(held) || !MayRead(held))
        {
            return null;
        }

        var (lines, _, _) = await ReadLinesAsync(held, cancellationToken, charsets).ConfigureAwait(false);

        if (lines is null)
        {
            return null;
        }

        var cards = LaidOf(held) ?? view.OutlineFile(held) ?? [];
        var confirmed = cards.Where(card => Confirmed(lines, card)).ToList();

        // One written since the view was made, and not read since, may declare what no line of the view's tells: it is read again as one that moved.
        var moved = Math.Max(cards.Count - confirmed.Count, ChecksAgain && Unlaid(held) ? 1 : 0);
        return new GraphFileDeclarations(view, held, confirmed, moved) { ReadAlone = LaidOf(held) is { } laid && ReferenceEquals(laid, cards) };
    }

    /// <summary>Whether the tool may have the graph check a file again (<see cref="ReadAgainAsync"/>): false where nothing may be synced (the verb).</summary>
    public bool ChecksAgain => checkAgain is not null;

    /// <summary>
    /// The files at <paramref name="paths"/> - relative to the tree as the view holds them - read alone as they stand now
    /// (<see cref="CodebaseGraphCheckAgain.Alone"/>), waiting for no sync, where the tool may read them so; else checked again by the graph,
    /// every one in one check (<see cref="ExtractedAgainAsync"/>), and the tool answering from the view that leaves from
    /// then on: what a call that met files whose declarations moved makes once, whatever it met, so a call pays for those
    /// files and one view. False where the tool may not check a file again, none is given, or the check could not be made -
    /// the view stands as it was, and the declarations a caller gives are those the lines confirm.
    /// </summary>
    /// <param name="paths">The files, as the view holds them.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    public async Task<bool> ReadAgainAsync(IReadOnlyCollection<string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);

        if (checkAgain is null || paths.Count == 0)
        {
            return false;
        }

        try
        {
            IReadOnlyList<string> asked = [.. paths.Distinct(StringComparer.Ordinal)];

            if (checkAgain.Alone is { } alone)
            {
                await LayAsync(alone, asked, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                _ = await ExtractedAgainAsync(asked, cancellationToken).ConfigureAwait(false);
            }

            return true;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            // The view stands as it was: its declarations are those the lines confirm.
            return false;
        }
    }

    /// <summary>
    /// A whole read of the file at <paramref name="path"/> of <paramref name="lines"/> lines, as <see cref="WholeRead"/>
    /// decides it - and where the narrowing takes it, answered: its line, then the file's outline as <c>outline</c> with its
    /// path gives it - what the graph does not hold of the file, then every declaration with its span and its hash, as the
    /// file stands now (<see cref="DeclarationsAsync"/>) - every line of it, paged as every answer of the runtime is, so the
    /// step learns the file's structure in the call it read it by.
    /// </summary>
    /// <param name="path">The file, relative to the tree, as the reader spells it.</param>
    /// <param name="lines">How many lines the file holds, as the reader read it.</param>
    /// <param name="cancellationToken">Stops the reading of the file.</param>
    public async Task<GraphWholeRead> WholeReadAsync(string path, int lines, CancellationToken cancellationToken)
    {
        var whole = WholeRead(path, lines);

        if (!whole.Narrowed)
        {
            return whole;
        }

        var held = whole.Path!;
        var declarations = await DeclarationsAsync(held, cancellationToken).ConfigureAwait(false);
        var view = declarations?.View ?? Queries;
        var outline = OutlineOf(view, held, declarations?.Cards ?? view.OutlineFile(held) ?? []);
        var moved = declarations is { Moved: > 0 and var count }
            ? [$"{ReportText.Counted(count, "declaration")} left out: their lines changed since the graph read the file, and it could not read it again"]
            : Array.Empty<string>();

        return whole with
        {
            Text = string.Join('\n', [
                whole.Text,
                .. outline.Leading,
                .. outline.Sections.SelectMany(section => (section.Caption is { } caption ? [caption] : Array.Empty<string>()).Concat(section.Entries.Select(entry => entry.Text))),
                .. moved,
                .. UnheldLines(view)]),
        };
    }

    /// <summary>Whether <paramref name="lines"/> hold <paramref name="card"/>'s lines as the graph read them: its hash the one they give, a node with none - a file's - held as it is.</summary>
    private static bool Confirmed(IReadOnlyList<string> lines, GraphCard card) => card.Hash is null || Same(Hash(lines, card), card.Hash);
}
