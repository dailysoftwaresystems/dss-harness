using System.Text.Json.Nodes;
using DssHarness.Core.Codebase;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// How a step's runner reads what the engine read for it where it started: a key that takes a list of names, written out
/// or as its expression yielded, and a text the engine filled.
/// </summary>
internal static class FlowStepKeys
{
    /// <summary>
    /// The names a key that takes a list of them holds the step to - an anchor check's <c>rows</c> or <c>paths</c>, a fold's
    /// <c>within</c>, <c>allow.new</c> and <c>allow.merge</c>, a refresh's <c>paths</c>, <c>except</c>, <c>stale</c> and
    /// <c>merge</c>, a rebase's <c>merge</c>: those written out, those its expression yielded where the step started - none
    /// where it read nothing - or null where the step names none.
    /// </summary>
    /// <param name="list">The key.</param>
    /// <param name="run">The step's run, with what the engine read where it started.</param>
    /// <param name="key">The key's name, as the engine reads it under.</param>
    /// <exception cref="HarnessException">
    /// The engine handed on no list of names for an expression it reads where the step starts: its own fault (70), never
    /// read as naming nothing, which would judge nothing and pass.
    /// </exception>
    public static IReadOnlyList<string>? NamesOf(FlowList? list, FlowStepRun run, string key)
    {
        if (list is null)
        {
            return null;
        }

        return list.Expression is null ? list.Written : ReadAtStart(run, key);
    }

    /// <summary>
    /// The first of <paramref name="paths"/> - files of the tree a key holds a step to, an anchor check's <c>paths</c> - that
    /// is not spelt as a citation names its file, a path from the tree's root: one rooted on any system
    /// (<see cref="PlatformPaths.IsRootedOnAnyPlatform"/>), one holding a <c>..</c> segment
    /// (<see cref="PlatformPaths.ClimbsOut"/>), one naming nothing (<c>./</c>, <c>.</c>), or one spelt in a way the file
    /// system reads past and a comparison of paths never does (<see cref="PathPatterns.Misspelling"/>), with why and the
    /// spelling to write where there is one; null where each is spelt as it is compared. The one rule such a key is held
    /// to: its list written out, where the definition is checked, and what its expression yields, where the step starts -
    /// never read as naming a file no citation names, which would hold the check to nothing and pass.
    /// </summary>
    /// <param name="paths">The paths, as written or yielded.</param>
    public static (string Path, string Why)? Misspelt(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        foreach (var path in paths)
        {
            if (MisspellingOf(path) is { } why)
            {
                return (path, why);
            }
        }

        return null;
    }

    /// <summary>Why <paramref name="path"/> is not spelt as a citation names its file, with the spelling to write where there is one; null where it is.</summary>
    /// <param name="path">The path, as written or yielded.</param>
    private static string? MisspellingOf(string path)
    {
        if (PlatformPaths.IsRootedOnAnyPlatform(path))
        {
            return "is rooted, where a citation names its file by its path from the tree's root; write that path";
        }

        // Its '.' and '..' taken out as the file system reads them; none where a '..' climbs above the tree's root.
        var named = CodeGraphIds.Normalize(path);

        if (named is null)
        {
            return "climbs out of the tree, where no citation names a file; name a file inside it";
        }

        if (named.Length == 0)
        {
            return "names no file of the tree; name the file whose citations the check is held to";
        }

        return PlatformPaths.ClimbsOut(path)
            ? $"holds a '..' segment, which the file system reads past and a comparison of paths never does; write '{named}'"
            : PathPatterns.Misspelling(path);
    }

    /// <summary>The text the engine read for <paramref name="key"/> where the step started - a pull request's body, its file filled.</summary>
    /// <param name="run">The step's run, with what the engine read where it started.</param>
    /// <param name="key">The key the engine read it under.</param>
    /// <exception cref="HarnessException">The engine handed on no text: its own fault (70).</exception>
    public static string TextAtStart(FlowStepRun run, string key)
    {
        ArgumentNullException.ThrowIfNull(run);

        return run.Read is not null
            && run.Read.TryGetValue(key, out var value)
            && value.ToNode() is JsonValue text
            && text.GetValueKind() == System.Text.Json.JsonValueKind.String
                ? text.GetValue<string>()
                : throw new HarnessException(HarnessExit.InternalError, $"'{run.Spelling}' was handed no {key} read where it started");
    }

    /// <summary>The names the engine read for <paramref name="key"/> where the step started - a fold's, an anchor check's, a commit's folds upstream of it.</summary>
    /// <param name="run">The step's run, with what the engine read where it started.</param>
    /// <param name="key">The key the engine read them under.</param>
    /// <exception cref="HarnessException">
    /// The engine handed on no list of names: its own fault (70), never read as naming nothing, which would judge nothing
    /// and pass.
    /// </exception>
    public static IReadOnlyList<string> ReadAtStart(FlowStepRun run, string key)
    {
        ArgumentNullException.ThrowIfNull(run);

        return run.Read is not null
            && run.Read.TryGetValue(key, out var value)
            && value.ToNode() is JsonArray names
            && names.All(name => name is JsonValue text && text.GetValueKind() == System.Text.Json.JsonValueKind.String)
                ? [.. names.Select(name => name!.GetValue<string>())]
                : throw new HarnessException(HarnessExit.InternalError, $"'{run.Spelling}' was handed no names its {key} read where it started");
    }
}
