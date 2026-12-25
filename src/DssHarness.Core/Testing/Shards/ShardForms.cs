using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Shards;

/// <summary>The shard forms an agent answers and the engine keeps: how one is read from an answer, compared, and written into the configuration.</summary>
public static class ShardForms
{
    /// <summary><paramref name="form"/> as a configuration writes it, by which two are told to be one; <see langword="null"/> for none.</summary>
    /// <param name="form">The form; <see langword="null"/> for none.</param>
    public static string? Written(ShardForm? form) => form is null ? null : JsonSerializer.Serialize(form, JsonConfigOptions.OnOneLine);

    /// <summary>
    /// The form <paramref name="answered"/> is: its keys as a configuration spells them, and its <c>env</c> a list of names
    /// and values, for an answer's schema names every member and cannot say which variables a form sets.
    /// </summary>
    /// <param name="answered">What was answered.</param>
    /// <exception cref="HarnessException">
    /// It is no form (<see cref="HarnessExit.ConfigInvalid"/>), saying why as one problem of a list: what a step finds wrong
    /// with an answer is told as its problems joined into one sentence, so this, like each other, ends with no stop of its
    /// own, the inner words' taken off.
    /// </exception>
    public static ShardForm Read(JsonNode? answered)
    {
        try
        {
            if (answered is JsonObject given)
            {
                var form = (JsonObject)given.DeepClone();

                if (form["env"] is JsonArray variables)
                {
                    form["env"] = new JsonObject(variables.ToDictionary(
                        variable => variable?["name"]?.GetValue<string>() ?? throw new JsonException("a variable of its env has no name"),
                        variable => variable?["value"]?.DeepClone()));
                }

                return form.Deserialize<ShardForm>(JsonConfigOptions.Default)!;
            }
        }
        catch (Exception unread) when (unread is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new HarnessException(HarnessExit.ConfigInvalid, $"what was answered is no {ConfiguredShardStrategy.Key} form: {unread.Message.TrimEnd().TrimEnd('.')}", unread);
        }

        throw new HarnessException(HarnessExit.ConfigInvalid, $"what was answered is no {ConfiguredShardStrategy.Key} form: it is no object");
    }

    /// <summary>
    /// <paramref name="file"/>, a configuration, with <paramref name="form"/> as the form of <paramref name="legs"/>, and
    /// nothing else of it changed: in the settings they take, in the section of each system they are on, so no leg of
    /// another system takes it.
    /// </summary>
    /// <param name="file">The configuration's bytes.</param>
    /// <param name="config">The same configuration, read.</param>
    /// <param name="legs">The legs, of that configuration.</param>
    /// <param name="form">The form.</param>
    public static byte[] Kept(byte[] file, HarnessConfig config, LegsAlike legs, ShardForm form)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(legs);

        var (name, leg) = legs.Legs[0];
        IReadOnlyList<ConfigStep> settings = leg.Test is not null
            ? [new("legs"), new(name), new("test")]
            : [new("projects"), new(null, config.Projects.IndexOf(VariantKey.ProjectFor(config, leg)!)), new("test")];
        var value = JsonSerializer.SerializeToNode(form, JsonConfigOptions.Default)!;

        // Each system's section is written under its key as the configuration spells it and its reader reads it -
        // PlatformNames' own spelling of the system, whatever case a leg's os is written in - the systems told apart by the
        // one rule every name of a system is compared by.
        return legs.Legs
            .Select(each => PlatformNames.OperatingSystems.First(system => PlatformNames.Same(system, each.Leg.Os)))
            .Distinct(PlatformNames.Comparer)
            .Aggregate(file, (text, system) => ConfigText.With(text, [.. settings, new(system), new(ConfiguredShardStrategy.Key)], value));
    }
}
