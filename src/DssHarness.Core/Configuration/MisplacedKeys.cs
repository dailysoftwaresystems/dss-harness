using System.Text.Json;
using DssHarness.Core.Json;
using DssHarness.Core.Runners;
using DssHarness.Core.Hosts;

namespace DssHarness.Core.Configuration;

/// <summary>
/// What <c>config.json</c> refuses where it is written, said with what to write instead: a key only a step of an action
/// file takes, written on a runner's phase, and a set-up's command written as one string.
/// </summary>
/// <remarks>
/// Each is refused like any unknown key, because a key that loads is a key that is read. The refusal
/// says where the key belongs: told only that it is unknown, a reader deletes the line and loses what
/// it was there for - a check of what a step makes.
/// <para>
/// Looked for in the file itself, before the serializer reads it. The serializer does refuse the
/// key, but inside a map of named entries - the runners under <c>predefinedRunners</c>, the set-ups
/// under <c>setUp</c> - it no longer knows which entry it was reading, and could not say
/// whose key it was.
/// </para>
/// </remarks>
internal static class MisplacedKeys
{
    /// <summary>
    /// Each misplaced key <paramref name="json"/> holds, said with where it belongs: empty when it
    /// holds none, or is not JSON at all, which the serializer then reports as it reports any file it
    /// cannot read.
    /// </summary>
    /// <param name="json">The configuration file's text.</param>
    public static IReadOnlyList<string> In(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonText document;

        try
        {
            // Read as the serializer reads it - at any depth, its comments and trailing commas let by - so a file it
            // accepts is one this can look through.
            document = Json.JsonDepth.ParseDocument(json, Json.JsonDepth.Document with { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException)
        {
            return [];
        }

        return [.. StepKeysOnPhases(document.RootElement), .. SetUpStrings(document.RootElement)];
    }

    /// <summary>
    /// Every set-up command written as one string, the form read up to 0.7.2 - for every platform, or a platform's entry
    /// of a map - each refused naming the list of words it was read as (<see cref="Processes.CommandLineText.Retired"/>):
    /// looked for here, before the serializer, so the refusal names the set-up and the way it runs, which the serializer's
    /// reader of the value cannot see.
    /// </summary>
    private static IEnumerable<string> SetUpStrings(JsonPart root)
    {
        if (Property(root, "setUp") is not { ValueKind: JsonValueKind.Object } setUps)
        {
            yield break;
        }

        foreach (var setUp in setUps.EnumerateObject().Where(entry => entry.Value.ValueKind == JsonValueKind.Object))
        {
            foreach (var key in new[] { SetUpConfig.UpKey, SetUpConfig.DownKey })
            {
                var subject = $"setUp '{setUp.Name}' {key}";

                if (Property(setUp.Value, key) is { ValueKind: JsonValueKind.String } written)
                {
                    yield return Processes.CommandLineText.Retired(subject, written.GetString()!, lines: false);
                }
                else if (Property(setUp.Value, key) is { ValueKind: JsonValueKind.Object } map)
                {
                    foreach (var platform in map.EnumerateObject().Where(entry => entry.Value.ValueKind == JsonValueKind.String))
                    {
                        yield return Processes.CommandLineText.Retired($"{subject} for '{platform.Name}'", platform.Value.GetString()!, lines: false);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Every phase that declares a key only a step of an action file takes, said with the keys a phase
    /// does take.
    /// </summary>
    /// <remarks>
    /// Which keys those are is read from the two lists that decide it - what a step takes and what a
    /// phase does - so a key a step gains later is refused on a phase in the same words.
    /// </remarks>
    private static IEnumerable<string> StepKeysOnPhases(JsonPart root)
    {
        if (Property(root, "predefinedRunners") is not { ValueKind: JsonValueKind.Object } runners)
        {
            yield break;
        }

        var phaseKeys = KeyDescription.Names(ConfigKeys.Of<RunnerPhase>());
        var stepOnly = KeyDescription.Names(ActionFileKeys.Step).Except(phaseKeys, StringComparer.OrdinalIgnoreCase).ToList();

        foreach (var runner in runners.EnumerateObject())
        {
            if (Property(runner.Value, "phases") is not { ValueKind: JsonValueKind.Array } phases)
            {
                continue;
            }

            var position = 0;

            foreach (var phase in phases.EnumerateArray())
            {
                position++;

                var declared = stepOnly.Where(key => Property(phase, key) is not null).ToList();

                if (declared.Count == 0)
                {
                    continue;
                }

                var name = NameOrPlace(phase, position);
                var them = declared.Count == 1 ? "it" : "them";

                // Whether a runner of phases is heavy is said on the runner, which takes the key itself.
                var heavy = declared.Contains("heavy", StringComparer.OrdinalIgnoreCase)
                    ? " Whether a runner's legs are heavy is said on the runner itself, as \"heavy\": true beside its phases."
                    : string.Empty;

                yield return $"predefined runner '{runner.Name}' phase {name} declares {Quoted(declared)}, which only a step "
                    + $"of an action file takes; nothing reads {them} on a phase. Declare the work as a step of an action "
                    + $"file to use {them}, or remove {them}. A phase takes {Quoted(phaseKeys)}.{heavy}";
            }
        }
    }

    private static string Quoted(IEnumerable<string> keys) => $"'{string.Join("', '", keys)}'";

    /// <summary>The property <paramref name="name"/> names, found ignoring case as the serializer finds it.</summary>
    private static JsonPart? Property(JsonPart element, string name)
        => element.ValueKind == JsonValueKind.Object
            ? element.EnumerateObject()
                .Where(property => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                .Select(property => (JsonPart?)property.Value)
                .FirstOrDefault()
            : null;

    /// <summary>An entry of a list as a message names it: by its name where it has one, else by its place, from 1.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="position">Its place in the list, from 1.</param>
    private static string NameOrPlace(JsonPart entry, int position)
        => Property(entry, "name") is { ValueKind: JsonValueKind.String } named ? $"'{named.GetString()}'" : $"#{position}";
}
