using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Configuration;

/// <summary>
/// One named set-up: the commands that bring up what a repository's work needs on this machine - services, a database, a
/// container - and those that bring it down again.
/// </summary>
/// <remarks>
/// Both are required: a set-up that can come up and not down leaves what it started running after every run that
/// used it, which no later run would ever stop. Its commands may name its inputs, <c>{name}</c> in any word, working
/// directory or variable's value, each filled in with the value the command line, or whatever names the set-up, gives
/// it, or with its default.
/// </remarks>
public sealed class SetUpConfig
{
    /// <summary>The commands <c>up</c> runs.</summary>
    [Description("what 'up <name>' runs: a list of words - its program, then its arguments, with no shell - or a list of "
        + "commands run in turn, each a list of words or { command, workingDirectory, env }; or a map of platform "
        + "(windows, linux, macos) or all to either")]
    public required SetUpLine Up { get; init; }

    /// <summary>The commands <c>down</c> runs.</summary>
    [Description("what 'down <name>' runs, in the shape up takes")]
    public required SetUpLine Down { get; init; }

    /// <summary>
    /// The values its commands name, <c>{name}</c> in a word: each given by <c>--input name=value</c> on <c>up</c> and
    /// <c>down</c>, or by the <c>with</c> of what names the set-up, over its default.
    /// </summary>
    [Description("values its commands name as {name}, each with an optional default: given by --input name=value on up and "
        + "down, or by the with of a runner's or test invocation's setUp")]
    public Dictionary<string, SetUpInput> Inputs { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Which legs share it once it is up: <see cref="SharedByTree"/>, those working in one tree of a machine, each tree
    /// bringing up its own; or <see cref="SharedByMachine"/>, every leg of the repository on the machine, whatever tree it
    /// works in. Another repository's set-up of the name is another set-up, never shared.
    /// </summary>
    /// <remarks>
    /// By tree unless it says otherwise: a set-up serving one tree's own build - a server built from it - shared with a
    /// leg in another tree would run that leg's work against the other tree's code, which nothing would say. One whose
    /// commands start what a machine holds once - a container's name, a port - is shared by the machine, or the first tree to
    /// end brings it down under every other.
    /// </remarks>
    [Description("which legs share it once it is up: 'tree' (the default), the legs working in one tree of a machine, each "
        + "tree bringing up its own; or 'machine', every leg of the repository on the machine whatever tree it works in - for what a machine "
        + "holds once, as a container's name or a port")]
    public string Shared { get; init; } = SharedByTree;

    /// <summary>Whether every leg of the repository on the machine shares it, whatever tree it works in (<see cref="Shared"/>).</summary>
    [JsonIgnore]
    public bool MachineWide => string.Equals(Shared, SharedByMachine, StringComparison.Ordinal);

    /// <summary>The <see cref="Shared"/> of a set-up the legs in one tree of a machine share.</summary>
    public const string SharedByTree = "tree";

    /// <summary>The <see cref="Shared"/> of a set-up every leg of the repository on a machine shares, whatever tree it works in.</summary>
    public const string SharedByMachine = "machine";

    /// <summary>The commands <paramref name="direction"/> runs.</summary>
    /// <param name="direction">Up or down.</param>
    public SetUpLine Line(SetUpDirection direction) => direction == SetUpDirection.Up ? Up : Down;

    /// <summary>The key the up commands are written under, and the command that runs them.</summary>
    public const string UpKey = "up";

    /// <summary>The key the down commands are written under, and the command that runs them.</summary>
    public const string DownKey = "down";

    /// <summary>
    /// The key the commands <paramref name="direction"/> runs are written under, and the command that runs them: one word for
    /// both, so the file and the command line never name a direction apart.
    /// </summary>
    /// <param name="direction">Up or down.</param>
    public static string KeyOf(SetUpDirection direction) => direction == SetUpDirection.Up ? UpKey : DownKey;
}

/// <summary>Which of a set-up's two ways runs.</summary>
public enum SetUpDirection
{
    /// <summary>The commands that bring it up.</summary>
    Up,

    /// <summary>The commands that bring it down.</summary>
    Down,
}

/// <summary>
/// What a set-up runs one way: its commands for every platform, or a map of platform, or <c>all</c>, to the commands
/// that run there.
/// </summary>
/// <remarks>
/// A command is a list of words - its program, then its arguments, one string each - handed to its program as written:
/// no shell reads them (<see cref="SetUpCommand"/>). What takes several steps is a list of commands, each run once the one
/// before it exited 0 (<see cref="SetUpSequence"/>). A platform whose commands differ - a <c>.cmd</c> on Windows, a
/// <c>.sh</c> elsewhere - says so in the map. A command written as one string is refused, naming the list of words it
/// was read as (<see cref="Processes.CommandLineText.Retired"/>): no shell ever read it, and its words are now what the
/// file says they are.
/// </remarks>
[JsonConverter(typeof(SetUpLineConverter))]
public sealed class SetUpLine : IEquatable<SetUpLine>
{
    private readonly Dictionary<string, SetUpSequence> _sequences;

    private SetUpLine(IEnumerable<KeyValuePair<string, SetUpSequence>> sequences, SetUpSequence? plain)
    {
        _sequences = new Dictionary<string, SetUpSequence>(sequences, StringComparer.OrdinalIgnoreCase);
        Plain = plain;
    }

    /// <summary>
    /// The commands written for every platform, or <see langword="null"/> where they were written as a map of platform
    /// to commands: held so the file is written back in the shape it was read.
    /// </summary>
    public SetUpSequence? Plain { get; }

    /// <summary>The commands each platform runs, keyed by platform or <see cref="PlatformScope.Every"/>.</summary>
    public IReadOnlyDictionary<string, SetUpSequence> Values => _sequences;

    /// <summary>The commands <paramref name="platformKey"/> runs, or <see langword="null"/> where it runs none.</summary>
    /// <param name="platformKey">The platform asked about.</param>
    public SetUpSequence? For(string? platformKey) => PlatformScope.Select(Values, platformKey);

    /// <summary>Whether <paramref name="platformKey"/> runs any.</summary>
    /// <param name="platformKey">The platform asked about.</param>
    public bool Covers(string? platformKey) => PlatformScope.Covers(Values, platformKey);

    /// <summary>The same commands on every platform.</summary>
    /// <param name="commands">The commands.</param>
    public static SetUpLine Everywhere(SetUpSequence commands)
    {
        ArgumentNullException.ThrowIfNull(commands);

        return new SetUpLine([new(PlatformScope.Every, commands)], commands);
    }

    /// <summary>One command, its words <paramref name="words"/>, on every platform.</summary>
    /// <param name="words">Its program, then its arguments.</param>
    public static SetUpLine Of(params IReadOnlyList<string> words) => Everywhere(SetUpSequence.Of(words));

    /// <summary>Each platform's commands.</summary>
    /// <param name="sequences">The commands, keyed by platform name or <see cref="PlatformScope.Every"/>.</param>
    public static SetUpLine Keyed(IEnumerable<KeyValuePair<string, SetUpSequence>> sequences)
    {
        ArgumentNullException.ThrowIfNull(sequences);

        return new SetUpLine(sequences, plain: null);
    }

    /// <summary>
    /// Whether <paramref name="other"/> runs the same commands on the same platforms: platform names compared ignoring
    /// case, the commands as <see cref="SetUpCommand.Equals(SetUpCommand)"/> compares them; the shape each was written in
    /// is not compared.
    /// </summary>
    /// <param name="other">The value to compare with.</param>
    public bool Equals(SetUpLine? other)
        => other is not null
            && _sequences.Count == other._sequences.Count
            && _sequences.All(entry => other._sequences.TryGetValue(entry.Key, out var sequence) && entry.Value.Equals(sequence));

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as SetUpLine);

    /// <summary>Whether two values run the same commands on the same platforms.</summary>
    /// <param name="left">One value.</param>
    /// <param name="right">The other.</param>
    public static bool operator ==(SetUpLine? left, SetUpLine? right) => left is null ? right is null : left.Equals(right);

    /// <summary>Whether two values run different commands.</summary>
    /// <param name="left">One value.</param>
    /// <param name="right">The other.</param>
    public static bool operator !=(SetUpLine? left, SetUpLine? right) => !(left == right);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        // Order-independent: two maps naming the same platforms in another order are one value.
        var hash = _sequences.Count;

        foreach (var (platform, sequence) in _sequences)
        {
            hash ^= HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(platform), sequence.GetHashCode());
        }

        return hash;
    }

    /// <summary>The value as a refusal shows it: the commands, or every platform's.</summary>
    public override string ToString()
        => Plain?.ToString() ?? string.Join(", ", _sequences.Select(entry => $"{entry.Key}: {entry.Value}"));
}

/// <summary>
/// The commands a set-up runs one way on one platform, in order: each runs once the one before it exited 0, and a
/// command that did not stops the rest. Written as one command's words alone, or as a list of commands.
/// </summary>
public sealed class SetUpSequence : IEquatable<SetUpSequence>
{
    private readonly SetUpCommand[] _commands;

    private SetUpSequence(SetUpCommand[] commands, bool words)
    {
        _commands = commands;
        Words = words;
    }

    /// <summary>
    /// Whether it was written as one command's words alone - <c>["docker", "compose", "up"]</c> - rather than as a list
    /// of commands: held so the file is written back in the shape it was read.
    /// </summary>
    public bool Words { get; }

    /// <summary>The commands, in the order they run.</summary>
    public IReadOnlyList<SetUpCommand> Commands => _commands;

    /// <summary>One command, written as its words alone.</summary>
    /// <param name="words">Its program, then its arguments.</param>
    public static SetUpSequence Of(params IReadOnlyList<string> words) => new([SetUpCommand.Of(words)], words: true);

    /// <summary>Commands run in turn, written as a list of commands.</summary>
    /// <param name="commands">The commands, at least one.</param>
    /// <exception cref="ArgumentException">There are none: a set-up that runs nothing brings nothing up and nothing down.</exception>
    public static SetUpSequence InOrder(IEnumerable<SetUpCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);

        SetUpCommand[] listed = [.. commands];

        return listed.Length > 0 && listed.All(command => command is not null)
            ? new SetUpSequence(listed, words: false)
            : throw new ArgumentException("A set-up runs at least one command, and each is one.", nameof(commands));
    }

    /// <summary>Whether <paramref name="other"/> runs the same commands in the same order, however each was written.</summary>
    /// <param name="other">The commands to compare with.</param>
    public bool Equals(SetUpSequence? other) => other is not null && _commands.SequenceEqual(other._commands);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as SetUpSequence);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();

        foreach (var command in _commands)
        {
            hash.Add(command);
        }

        return hash.ToHashCode();
    }

    /// <summary>The commands as a refusal shows them: one command's words, or the list of commands.</summary>
    public override string ToString()
        => Words ? _commands[0].ToString() : $"[{string.Join(", ", _commands.Select(command => command.ToString()))}]";
}

/// <summary>
/// One command a set-up runs: its words - its program, then its arguments - and, written in the shape a runner's phase
/// takes (<see cref="RunnerPhase"/>), where it runs and the variables it is given.
/// </summary>
/// <remarks>
/// Its words reach its program as written, each one argument: no shell reads them, so a word holding a space, a quote or a
/// <c>$</c> is that word. Each may name the set-up's inputs, <c>{name}</c>, as its working directory and its variables'
/// values may.
/// </remarks>
public sealed class SetUpCommand : IEquatable<SetUpCommand>
{
    /// <summary>Its program, then its arguments, one string each.</summary>
    [Description(RunnerPhase.CommandWords)]
    public required List<string> Command { get; init; }

    /// <summary>
    /// Where it runs: a whole path, or one relative to the root of the tree it runs in. Absent, the tree's root - but for
    /// a leg's set-up under <c>agentPolicy.isolation</c> <c>required</c>, the empty directory outside every tree its
    /// commands run from (<see cref="SetUps.SetUpConfinement.Directory"/>).
    /// </summary>
    [Description("where it runs, relative to the tree's root; absent, the tree's root - under agentPolicy.isolation required, for a leg, the empty directory outside every tree")]
    public string? WorkingDirectory { get; init; }

    /// <summary>Its own variables, over those it is given.</summary>
    [Description("its own variables, over those it is given - a leg's environment, where a leg brings the set-up up")]
    public EnvironmentVariables Env { get; init; } = new();

    /// <summary>
    /// Whether it was written as an object, in a runner's phase's shape, rather than as its words alone: held so the file
    /// is written back in the shape it was read.
    /// </summary>
    [JsonIgnore]
    public bool AsPhase { get; init; }

    /// <summary>A command written as its words alone.</summary>
    /// <param name="words">Its program, then its arguments.</param>
    public static SetUpCommand Of(params IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);

        return new SetUpCommand { Command = [.. words] };
    }

    /// <summary>
    /// Whether <paramref name="other"/> runs the same words, in the same directory, with the same variables - each name
    /// found as its environment finds one (<see cref="EnvironmentVariables"/>), the rest exactly; the shape it was written
    /// in is not compared.
    /// </summary>
    /// <param name="other">The command to compare with.</param>
    public bool Equals(SetUpCommand? other)
        => other is not null
            && Command.SequenceEqual(other.Command, StringComparer.Ordinal)
            && string.Equals(WorkingDirectory, other.WorkingDirectory, StringComparison.Ordinal)
            && Env.Count == other.Env.Count
            && Env.All(variable => other.Env.TryGetValue(variable.Key, out var value) && string.Equals(value, variable.Value, StringComparison.Ordinal));

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as SetUpCommand);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();

        foreach (var word in Command)
        {
            hash.Add(word, StringComparer.Ordinal);
        }

        hash.Add(WorkingDirectory, StringComparer.Ordinal);
        hash.Add(Env.Count);

        return hash.ToHashCode();
    }

    /// <summary>
    /// The command as every refusal, record and line shows it: the JSON list that writes its words,
    /// <c>["docker", "compose", "up"]</c>, so what is shown is what the file takes (<see cref="Processes.CommandList.Said"/>).
    /// </summary>
    public override string ToString() => Processes.CommandList.Said(Command);
}

/// <summary>
/// Reads a <see cref="SetUpLine"/> - a list of words, a list of commands, or a map of platform to either - and writes
/// it back in the shape it was read.
/// </summary>
/// <remarks>
/// A list holds words, each a string, or commands, each a list of words or an object in a runner's phase's shape, read
/// with the file's own rules (<see cref="SetUpCommand"/>) - never both: a string beside a list could be a word or a
/// command someone left unwrapped, and nothing could say which. A string where a list belongs is refused naming the list
/// it was read as (<see cref="Processes.CommandLineText.Retired"/>), as the scan of the file before it is read says it
/// (<see cref="MisplacedKeys"/>), so nothing that skips the scan loads one.
/// </remarks>
public sealed class SetUpLineConverter : JsonConverter<SetUpLine>
{
    private const string Entry = "A setUp command";

    /// <inheritdoc />
    public override SetUpLine Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            throw new JsonException(Processes.CommandLineText.Retired(Entry, reader.GetString() ?? string.Empty, lines: false));
        }

        if (reader.TokenType == JsonTokenType.StartArray)
        {
            return SetUpLine.Everywhere(Sequence(ref reader, options, Entry));
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"{Entry} is a list of words, a list of commands, or a mapping of platform to either, found {reader.TokenType}.");
        }

        var sequences = new Dictionary<string, SetUpSequence>(StringComparer.OrdinalIgnoreCase);

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return sequences.Count > 0
                    ? SetUpLine.Keyed(sequences)
                    : throw new JsonException($"{Entry} names no platform's commands at all; a set-up that runs nothing brings nothing up and nothing down.");
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException($"Expected a platform name, found {reader.TokenType}.");
            }

            var platform = reader.GetString() ?? string.Empty;
            var entry = $"{Entry} for '{platform}'";

            if (!reader.Read())
            {
                break;
            }

            if (reader.TokenType == JsonTokenType.String)
            {
                throw new JsonException(Processes.CommandLineText.Retired(entry, reader.GetString() ?? string.Empty, lines: false));
            }

            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new JsonException($"{entry} is a list of words or a list of commands, found {reader.TokenType}.");
            }

            var sequence = Sequence(ref reader, options, entry);

            // Refused rather than resolved one way: two spellings of one platform are one key here, so the second would
            // silently replace the first.
            if (!sequences.TryAdd(platform, sequence))
            {
                throw new JsonException($"{Entry} names platform '{platform}' twice; nothing could say which commands it meant.");
            }
        }

        throw new JsonException("Unexpected end of JSON while reading a setUp command.");
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SetUpLine value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);

        if (value.Plain is { } plain)
        {
            WriteSequence(writer, plain);
            return;
        }

        writer.WriteStartObject();

        foreach (var (platform, sequence) in value.Values)
        {
            writer.WritePropertyName(platform);
            WriteSequence(writer, sequence);
        }

        writer.WriteEndObject();
    }

    /// <summary>
    /// The commands of the list the reader stands at the start of: one command's words, where it holds strings; each
    /// command in turn, where it holds lists and objects. A list mixing the two, or holding nothing, is refused.
    /// </summary>
    private static SetUpSequence Sequence(ref Utf8JsonReader reader, JsonSerializerOptions options, string entry)
    {
        var words = new List<string>();
        var commands = new List<SetUpCommand>();

        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.String when commands.Count == 0:
                    words.Add(reader.GetString()!);
                    break;
                case JsonTokenType.StartArray when words.Count == 0:
                    commands.Add(SetUpCommand.Of(Words(ref reader, entry)));
                    break;
                case JsonTokenType.StartObject when words.Count == 0:
                    commands.Add(Phase(ref reader, options, entry));
                    break;
                case JsonTokenType.String or JsonTokenType.StartArray or JsonTokenType.StartObject:
                    throw new JsonException(
                        $"{entry} mixes words and commands in one list: a list of strings is one command, its program and then its arguments, "
                        + "and a list of lists or objects runs each command in turn.");
                default:
                    throw new JsonException($"{entry} holds a {reader.TokenType} in its list; a word is a string, and a command a list of words or an object.");
            }
        }

        if (reader.TokenType != JsonTokenType.EndArray)
        {
            throw new JsonException("Unexpected end of JSON while reading a setUp command.");
        }

        return words.Count > 0 ? SetUpSequence.Of(words)
            : commands.Count > 0 ? SetUpSequence.InOrder(commands)
            : throw new JsonException($"{entry} is an empty list, which names no program; a set-up that runs nothing brings nothing up and nothing down.");
    }

    /// <summary>The words of the list the reader stands at the start of, each a string.</summary>
    private static List<string> Words(ref Utf8JsonReader reader, string entry)
    {
        var words = new List<string>();

        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            words.Add(reader.TokenType == JsonTokenType.String
                ? reader.GetString()!
                : throw new JsonException($"{entry} holds a command with a {reader.TokenType} among its words; each word is a string."));
        }

        return reader.TokenType == JsonTokenType.EndArray ? words : throw new JsonException("Unexpected end of JSON while reading a setUp command.");
    }

    /// <summary>
    /// The command written as an object the reader stands at the start of, read with the file's own rules: a key a
    /// runner's phase's command does not take, or one written twice, is refused; a variable named twice in any case too,
    /// by the environment's own reading of the file's maps (<see cref="CaseInsensitiveDictionaries"/>), the one owner of
    /// that rule, as the map is read.
    /// </summary>
    private static SetUpCommand Phase(ref Utf8JsonReader reader, JsonSerializerOptions options, string entry)
    {
        var written = JsonSerializer.Deserialize<WrittenCommand>(ref reader, options)
            ?? throw new JsonException($"{entry} holds a command that is null.");

        if (written.Command.Any(word => word is null))
        {
            throw new JsonException($"{entry} holds a command with a null among its words; each word is a string.");
        }

        // Copied out of the map the reading holds, whose names it compares as it refuses one written twice.
        var env = new EnvironmentVariables(written.Env ?? new EnvironmentVariables());

        return new SetUpCommand { Command = written.Command, WorkingDirectory = written.WorkingDirectory, Env = env, AsPhase = true };
    }

    /// <summary>Writes <paramref name="sequence"/> in the shape it was read.</summary>
    private static void WriteSequence(Utf8JsonWriter writer, SetUpSequence sequence)
    {
        if (sequence.Words)
        {
            WriteWords(writer, sequence.Commands[0].Command);
            return;
        }

        writer.WriteStartArray();

        foreach (var command in sequence.Commands)
        {
            if (!command.AsPhase && command.WorkingDirectory is null && command.Env.Count == 0)
            {
                WriteWords(writer, command.Command);
                continue;
            }

            writer.WriteStartObject();
            writer.WritePropertyName("command");
            WriteWords(writer, command.Command);

            if (command.WorkingDirectory is { } directory)
            {
                writer.WriteString("workingDirectory", directory);
            }

            if (command.Env.Count > 0)
            {
                writer.WriteStartObject("env");

                foreach (var (name, value) in command.Env)
                {
                    writer.WriteString(name, value);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteWords(Utf8JsonWriter writer, IEnumerable<string> words)
    {
        writer.WriteStartArray();

        foreach (var word in words)
        {
            writer.WriteStringValue(word);
        }

        writer.WriteEndArray();
    }

    /// <summary>A command's object form, read with the file's own rules: an unknown key, or one written twice, is refused.</summary>
    private sealed class WrittenCommand
    {
        public required List<string> Command { get; init; }

        public string? WorkingDirectory { get; init; }

        public EnvironmentVariables? Env { get; init; }
    }
}

/// <summary>One value a set-up's commands name, as <c>{name}</c>.</summary>
public sealed class SetUpInput
{
    /// <summary>What the commands are given where nothing gives a value; left out, whatever runs the set-up must give one.</summary>
    [Description("what the commands are given where nothing gives a value; left out, whatever runs the set-up must give one")]
    public string? Default { get; init; }

    /// <summary>What the value is for, said where one is missing.</summary>
    [Description("what the value is for, said where one is missing")]
    public string? Description { get; init; }
}

/// <summary>
/// One set-up a runner or a test invocation names: the set-up, and the values it gives the set-up's inputs. Written
/// as the set-up's name alone where it gives none, or as <c>{ "name": ..., "with": { ... } }</c>.
/// </summary>
[JsonConverter(typeof(SetUpUseConverter))]
public sealed class SetUpUse : IEquatable<SetUpUse>
{
    /// <summary>The set-up, as <c>setUp</c> names it.</summary>
    public required string Name { get; init; }

    /// <summary>Values for its inputs, by name, over each input's default.</summary>
    public Dictionary<string, string> With { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A set-up named alone, giving its inputs nothing.</summary>
    /// <param name="name">The set-up.</param>
    public static implicit operator SetUpUse(string name) => new() { Name = name };

    /// <summary>
    /// Whether <paramref name="other"/> names the same set-up, ignoring case, with the same values: inputs by name
    /// ignoring case, values exactly.
    /// </summary>
    /// <param name="other">The use to compare with.</param>
    public bool Equals(SetUpUse? other)
        => other is not null
            && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase)
            && SetUpValues.Same(With, other.With);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as SetUpUse);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Name);

    /// <summary>The use as a refusal names it: the set-up, then the values it gives, if any.</summary>
    public override string ToString() => Name + SetUpValues.Said(With);
}

/// <summary>What one set-up's inputs are given: compared and said one way wherever a set-up's values are.</summary>
public static class SetUpValues
{
    /// <summary>Whether two sets of values give the same inputs the same values: names ignoring case, values exactly.</summary>
    /// <param name="one">One set.</param>
    /// <param name="other">The other.</param>
    public static bool Same(IReadOnlyDictionary<string, string> one, IReadOnlyDictionary<string, string> other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);

        return one.Count == other.Count
            && one.All(pair => other.FirstOrDefault(given => string.Equals(given.Key, pair.Key, StringComparison.OrdinalIgnoreCase)) is { Key: not null } match
                && string.Equals(match.Value, pair.Value, StringComparison.Ordinal));
    }

    /// <summary>
    /// The value each of <paramref name="setUp"/>'s inputs takes: what <paramref name="given"/> gives it, else its
    /// default - keyed by the input as declared - and every reason that cannot be, each a clause after
    /// <paramref name="subject"/>: a name the set-up declares no input by, an input given two values under names that
    /// differ only in case, a value given empty, an input given nothing that has no default.
    /// </summary>
    /// <param name="name">The set-up, as declared.</param>
    /// <param name="setUp">The set-up.</param>
    /// <param name="given">The values given, by input, matched ignoring case.</param>
    /// <param name="subject">What gives them, as a refusal names it: <c>--input</c>, or what names the set-up.</param>
    /// <param name="problems">Every reason the values cannot be had; empty where they can.</param>
    /// <remarks>
    /// The one reading of a set-up's values, for the file as it is checked, for <c>up</c> and <c>down</c>, and for a leg
    /// that sets up: an input left out where it has no default would reach the command as its own text in braces, and a
    /// value for no input changes nothing while saying it did.
    /// </remarks>
    public static IReadOnlyDictionary<string, string> Resolve(
        string name,
        SetUpConfig setUp,
        IReadOnlyDictionary<string, string> given,
        string subject,
        out IReadOnlyList<string> problems)
    {
        ArgumentNullException.ThrowIfNull(setUp);
        ArgumentNullException.ThrowIfNull(given);

        var found = new List<string>();
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var declared = setUp.Inputs.Count == 0 ? "it declares none" : $"it declares {string.Join(", ", setUp.Inputs.Keys)}";

        foreach (var twice in given.Keys.GroupBy(input => input, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
        {
            found.Add($"{subject} gives input '{twice.Key}' of set-up '{name}' {twice.Count()} values, as {ReportText.Listed(twice.Select(input => $"'{input}'"), "and")}: an input is named ignoring case");
        }

        foreach (var (input, value) in given)
        {
            if (!setUp.Inputs.ContainsKey(input))
            {
                found.Add($"{subject} gives '{input}' a value, and set-up '{name}' declares no such input: {declared}");
            }
            else if (value.Length == 0)
            {
                found.Add($"{subject} gives input '{input}' of set-up '{name}' no value");
            }
        }

        foreach (var (input, declaration) in setUp.Inputs)
        {
            if (given.FirstOrDefault(pair => string.Equals(pair.Key, input, StringComparison.OrdinalIgnoreCase)) is { Key: not null, Value.Length: > 0 } pair)
            {
                values[input] = pair.Value;
            }
            else if (declaration.Default is { } fallback)
            {
                values[input] = fallback;
            }
            else
            {
                found.Add($"{subject} gives input '{input}' of set-up '{name}' no value, and it has no default"
                    + (declaration.Description is { Length: > 0 } what ? $" ({what})" : string.Empty));
            }
        }

        problems = found;

        return values;
    }

    /// <summary>The values as a line says them after the set-up's name: <c> (profile=ci, port=5432)</c>, or nothing.</summary>
    /// <param name="values">The values, by input.</param>
    public static string Said(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        return values.Count == 0 ? string.Empty : $" ({string.Join(", ", values.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase).Select(pair => $"{pair.Key}={pair.Value}"))})";
    }
}

/// <summary>
/// Reads a <see cref="SetUpUse"/> written as a set-up's name or as an object naming it with values, and writes it back
/// in the shape that says it: the name alone where it gives no value.
/// </summary>
public sealed class SetUpUseConverter : JsonConverter<SetUpUse>
{
    /// <inheritdoc />
    public override SetUpUse Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new SetUpUse { Name = reader.GetString() ?? string.Empty };
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"A setUp entry is a set-up's name, or {{ \"name\": ..., \"with\": {{ ... }} }}, found {reader.TokenType}.");
        }

        var written = JsonSerializer.Deserialize<Written>(ref reader, options)
            ?? throw new JsonException("A setUp entry is a set-up's name, or { \"name\": ..., \"with\": { ... } }, found null.");

        return new SetUpUse { Name = written.Name, With = new(written.With ?? [], StringComparer.OrdinalIgnoreCase) };
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SetUpUse value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);

        if (value.With.Count == 0)
        {
            writer.WriteStringValue(value.Name);
            return;
        }

        JsonSerializer.Serialize(writer, new Written { Name = value.Name, With = value.With }, options);
    }

    /// <summary>The object form, read with the file's own rules: an unknown key, or one written twice, is refused.</summary>
    private sealed class Written
    {
        public required string Name { get; init; }

        public Dictionary<string, string>? With { get; init; }
    }
}
