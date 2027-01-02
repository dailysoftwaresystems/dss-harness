using System.Globalization;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The hits of a search written into its answer as they are found, the one form a search's hits are given in, a directory's
/// and a commit's alike: each file's path once, heading a block, and beneath it the lines of its hits by their numbers - a
/// hit as <c>line: text</c>, a line given as context as <c>line- text</c> - each line once and in the file's order, whatever
/// hits it stands between. Where the search has a graph, the lines of hits inside a declaration stand beneath its name and
/// lines, a block inside the file's; a hit outside every declaration beneath the file alone.
/// </summary>
/// <param name="lines">The answer the hits are written into.</param>
internal sealed class SearchHitLines(ResultLines lines)
{
    /// <summary>What leads a line beneath a file's path: a hit in no declaration, or a declaration's own line.</summary>
    internal const string InFile = " ";

    /// <summary>What leads a line beneath a declaration's.</summary>
    internal const string InDeclaration = "  ";

    private string? _file;
    private string? _under;

    /// <summary>The last line of the file given.</summary>
    private long _given;

    /// <summary>The lines given as context after the last hit, held until the next hit says which of them it is, or stands past.</summary>
    private IReadOnlyList<AgentSearchLine> _after = [];

    /// <summary>
    /// Writes <paramref name="hit"/>, the next in its file's order, its file said as <paramref name="said"/>, beneath
    /// <paramref name="declaration"/>, the line that names the declaration it is in; null where it is in none that is known.
    /// </summary>
    /// <param name="said">Its file, as the answer says it.</param>
    /// <param name="hit">The hit.</param>
    /// <param name="declaration">The declaration that holds it, as the answer names it.</param>
    /// <param name="cancellationToken">Stops a wait for the answer's file.</param>
    public async ValueTask HitAsync(string said, AgentSearchHit hit, string? declaration, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(said);
        ArgumentNullException.ThrowIfNull(hit);

        if (string.Equals(said, _file, StringComparison.Ordinal))
        {
            await ContextAsync(_after.TakeWhile(line => line.Line < hit.Line), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await EndAsync(cancellationToken).ConfigureAwait(false);
            await lines.HeadAsync(said, cancellationToken).ConfigureAwait(false);
            (_file, _under, _given) = (said, null, 0);
        }

        if (declaration is not null && !string.Equals(declaration, _under, StringComparison.Ordinal))
        {
            await lines.InnerHeadAsync(InFile + declaration, cancellationToken).ConfigureAwait(false);
        }

        _under = declaration;
        await ContextAsync(hit.Before, cancellationToken).ConfigureAwait(false);
        await BeneathAsync($"{Number(hit.Line)}: {hit.Text}", cancellationToken).ConfigureAwait(false);
        _given = hit.Line;
        _after = hit.After;
    }

    /// <summary>Writes what the last hit still owes: the lines given as context after it. Asked once no hit is left.</summary>
    /// <param name="cancellationToken">Stops a wait for the answer's file.</param>
    public async ValueTask EndAsync(CancellationToken cancellationToken)
    {
        await ContextAsync(_after, cancellationToken).ConfigureAwait(false);
        _after = [];
    }

    /// <summary>Writes those of <paramref name="context"/> the file's lines given so far do not hold.</summary>
    private async ValueTask ContextAsync(IEnumerable<AgentSearchLine> context, CancellationToken cancellationToken)
    {
        foreach (var line in context)
        {
            if (line.Line > _given)
            {
                await BeneathAsync($"{Number(line.Line)}- {line.Text}", cancellationToken).ConfigureAwait(false);
                _given = line.Line;
            }
        }
    }

    /// <summary>Writes a line of the file's beneath the declaration the last hit is in, else beneath the file.</summary>
    private ValueTask BeneathAsync(string line, CancellationToken cancellationToken)
        => _under is null ? lines.OuterLineAsync(InFile + line, cancellationToken) : lines.BlockLineAsync(InDeclaration + line, cancellationToken);

    private static string Number(long line) => line.ToString(CultureInfo.InvariantCulture);
}
