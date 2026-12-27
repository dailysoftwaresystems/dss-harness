using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A run's definition as it is frozen in <c>definition.json</c>: written step by step (<see cref="FrozenSteps"/>), every
/// step an entry of its own beside where its parent stands, so the file grows with the steps alone however deep they nest,
/// and read back under the state files' own rules (<see cref="JsonStateFile"/>) - a member no record declares, a member
/// written twice, a null where a value is needed and a member that needs a value left out are each refused. A release up to
/// 0.7.2 wrote each step inside its parent: such a file tells a run that release began, whatever has read the run since, and
/// is refused as one (<see cref="OlderRelease"/>), so none of that run is taken up.
/// </summary>
public static class FrozenDefinition
{
    /// <summary>Reads a run's frozen definition.</summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The run's <c>definition.json</c>.</param>
    /// <returns>The definition, or null where the file holds null.</returns>
    /// <exception cref="JsonException">It does not read as a definition, or is one a release up to 0.7.2 froze.</exception>
    public static WorkflowDefinition? Read(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        // Read as every state file is read, from the disk a little at a time, on a stack that holds as many levels as the
        // file nests - counted first, from the disk too, so the file is never held whole.
        var (levels, older) = ShapeOf(fileSystem, path);

        return older
            ? throw new JsonException(OlderRelease.BeganTheRun("it holds each step inside its parent"))
            : DeepCalls.RunSized(levels, FrameBytes, () => JsonStateFile.Read<FrozenSteps>(fileSystem, path)?.Whole());
    }

    /// <summary>
    /// The most stack one level of a definition's JSON takes as the serializer reads it: the serializer goes one call per
    /// level of a typed shape, unguarded (<see cref="Json.JsonDepth"/>), and nothing bounds how deep a file that is no
    /// definition nests, so one is read on a stack that holds its levels (<see cref="DeepCalls.RunSized"/>).
    /// </summary>
    /// <remarks>
    /// Measured on .NET 10, x64, of a chain of groups 4,000 deep - two levels of its JSON a group, its object and its steps'
    /// list - by the stack each writing and reading had taken where it stood deepest: writing to a stream, to a text or to
    /// bytes 472 bytes a level at most; reading with the options a frozen definition is read with, from a stream as it is
    /// read 745 and from bytes 960; with the serializer compiled by the runtime rather than run as it ships precompiled, no
    /// more. 2048 bytes is more than twice the most measured: the margin for a level of another record - a use, a recovery
    /// - other processors, other compilations of the runtime's and later versions of the serializer.
    /// </remarks>
    internal const int FrameBytes = 2048;

    /// <summary>
    /// Writes <paramref name="definition"/> to <paramref name="path"/> step by step (<see cref="FrozenSteps"/>), as every
    /// state file is written (<see cref="JsonStateFile.Write"/>): the one writing of a run's <c>definition.json</c>. Each
    /// step is written at one depth, so the serializer goes as deep for a step nested however deep as for one at the top.
    /// </summary>
    /// <param name="fileSystem">The file system it is written through.</param>
    /// <param name="path">The run's <c>definition.json</c>.</param>
    /// <param name="definition">The definition, as the run began with it.</param>
    /// <param name="cancellationToken">The stop of the work it is written for.</param>
    public static void Write(IFileSystem fileSystem, string path, WorkflowDefinition definition, CancellationToken cancellationToken)
        => JsonStateFile.Write(fileSystem, path, FrozenSteps.Of(definition), cancellationToken);

    /// <summary>
    /// How many levels the JSON of the file at <paramref name="path"/> nests to, and whether a release up to 0.7.2 wrote it -
    /// its top object holding the workflow's own <c>name</c> and its <c>steps</c> with no <c>definition</c> beside them - read
    /// once from the disk a token at a time, its nesting kept on the heap (<see cref="JsonTokens"/>), by the rules the
    /// serializer reads it by - a byte order mark passed over, nothing more. Where the text is no JSON the count stops there:
    /// the serializer, which reads it next, says what is wrong in its own words, never this count.
    /// </summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The run's <c>definition.json</c>.</param>
    private static (long Levels, bool Older) ShapeOf(IFileSystem fileSystem, string path)
    {
        using var stream = fileSystem.OpenRead(path);
        var tokens = new JsonTokens(stream);
        var deepest = 0L;
        var (named, steps, definition) = (false, false, false);

        try
        {
            while (tokens.Read())
            {
                // One step of the count: each token is read once.
                Work.Step();
                deepest = Math.Max(deepest, tokens.CurrentDepth + 1L);

                if (tokens is { CurrentDepth: 1, TokenType: JsonTokenType.PropertyName })
                {
                    var member = tokens.GetString();
                    named |= member == "name";
                    steps |= member == "steps";
                    definition |= member == "definition";
                }
            }
        }
        catch (JsonException)
        {
            // No JSON past here: the serializer says so as it reads it.
        }

        return (deepest, named && steps && !definition);
    }
}
