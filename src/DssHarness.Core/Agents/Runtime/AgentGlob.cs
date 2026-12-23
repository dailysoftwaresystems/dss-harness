using System.Diagnostics.CodeAnalysis;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// A glob an agent gives a tool - <c>find_files</c>' pattern, <c>search_files</c>' and <c>git_history</c>'s glob: the grammar
/// every pattern written for this tool has (<see cref="GlobPattern"/>), and, begun with <c>!</c>, every path but those the
/// rest of it matches.
/// </summary>
/// <remarks>
/// A <c>!</c> is read so first alone, once: anywhere else, and after another, it is a letter. A path whose own name begins
/// with one is among what <c>!name</c> takes, for the rest of the glob does not match it. A glob is given alone, so what it
/// takes is what it says; a list's pattern that begins so is refused (<see cref="GlobPattern.Problem"/>).
/// </remarks>
public sealed class AgentGlob
{
    /// <summary>The grammar as a tool's words tell it to the model, one sentence.</summary>
    public const string Grammar =
        "A glob takes '*' and '?' within a name, '**' for any directories, '{a,b}', '[a-z]' and '[!x]', and '!' first for all but what the rest matches; one with no '/' matches at any depth, and a name that holds brackets or braces matches itself.";

    /// <summary>The glob, or what is left of it past its <c>!</c>.</summary>
    private readonly GlobPattern _pattern;

    /// <summary>Whether the glob takes every path but those the rest of it matches: one begun with <c>!</c>.</summary>
    private readonly bool _but;

    /// <summary>The glob as it was given.</summary>
    private readonly string _text;

    private AgentGlob(string text, bool but, GlobPattern pattern)
    {
        _text = text;
        _but = but;
        _pattern = pattern;
    }

    /// <summary>The glob as it was given.</summary>
    public override string ToString() => _text;

    /// <summary>
    /// What an answer says where the glob takes no file at all - never that no line matched, which a file read could alone
    /// say: the one sentence of it, a directory's and a commit's alike.
    /// </summary>
    /// <param name="where">Where the files were looked for: <c>under 'src'</c>, <c>at HEAD</c>.</param>
    public string TookNone(string where) => $"no file's path {where} matches the glob '{_text}'";

    /// <summary>Reads <paramref name="text"/>, a glob an agent gave, or says why it is none.</summary>
    /// <param name="text">The glob, as the agent wrote it, with either separator.</param>
    /// <param name="glob">The glob; null where it cannot be read.</param>
    /// <param name="problem">Why it cannot be read, to follow the glob's own text; null where it can.</param>
    public static bool Read(string text, [NotNullWhen(true)] out AgentGlob? glob, [NotNullWhen(false)] out string? problem)
    {
        ArgumentNullException.ThrowIfNull(text);

        var but = text.StartsWith('!');

        // The spelling is asked of the whole glob first, so that the one a refusal gives is of it.
        (var pattern, problem) = but && PathPatterns.Misspelling(text) is { } misspelled ? (null, misspelled) : GlobPattern.Read(but ? text[1..] : text);
        glob = pattern is null ? null : new AgentGlob(text, but, pattern);

        return problem is null && glob is not null;
    }

    /// <summary>
    /// Whether the glob matches <paramref name="relativePath"/>, or a directory it is beneath, as
    /// <see cref="GlobPattern.Matches"/> answers of a pattern; of one begun with <c>!</c>, whether the rest matches neither.
    /// </summary>
    /// <param name="relativePath">A path relative to what the glob is matched from: one <see cref="GlobPattern.Reads"/>.</param>
    /// <param name="comparison">How characters are compared, a class's among them.</param>
    /// <exception cref="ArgumentException">It is no path a pattern reads.</exception>
    public bool Matches(string relativePath, StringComparison comparison) => _but != _pattern.Matches(relativePath, comparison);
}
