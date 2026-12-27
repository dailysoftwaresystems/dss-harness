using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A run's definition as it is frozen in <c>definition.json</c>, read by this build whichever build froze it: the one
/// owner of what a definition an earlier release froze reads as. The state files' own rules hold
/// (<see cref="JsonStateFile"/>) - a member no record declares, a member written twice, a null where a value is needed and
/// a member that needs a value left out are each refused - with the three things an earlier release's definition holds
/// that this build's own never does read as what that release meant by them. A member that may be null and is left out
/// reads as null, as it does of every state file (<see cref="JsonStateFile"/>): an earlier release left out every null -
/// before this build wrote each such member null or not - and had none of the members added since, each of which says
/// what null means as the release before it did. A member
/// this build retired (<see cref="Retired"/>) is read in the shape it was written in and ignored: never applied, never
/// written back, so nothing read of the run's definition - its steps, its advisor, the digest a resume compares
/// (<see cref="FlowResume.RefuseAChangedDefinition"/>) - carries it. A new definition naming a retired key is refused by
/// its reader, naming what replaced it (<see cref="WorkflowFileParser.RetiredAdvisorKey"/>,
/// <see cref="WorkflowFileParser.RetiredGraphKey"/>). A value this build retired from a list a member holds
/// (<see cref="RetiredValues"/>) is dropped from it as it is read, as a retired member is, the rest of the list kept; a new
/// definition naming one is refused by its reader too. A member an earlier build made of others the definition holds
/// (<see cref="Derived"/>) is read in its shape and ignored unsaid. And a member this build reshaped (<see cref="Reshaped"/>) is read in
/// the shape that release wrote it in, as what this build's parser makes of the same words - so the definition says what
/// the unchanged entry does, digest for digest, and is written back in this build's shape alone.
/// <para>
/// This build writes the definition step by step (<see cref="FrozenSteps"/>): every step an entry of its own beside where
/// its parent stands, so the file grows with the steps alone however deep they nest, and is read at one depth. A release
/// up to 0.7.2 wrote each step inside its parent; such a file is told by its top members, which never hold this build's
/// <c>definition</c>, and read as it was written, on a stack that holds as many levels as it nests.
/// </para>
/// <para>
/// The one owner of what an earlier release kept: each retired member that says something and each retired value dropped
/// is said where a session reads the definition to go on with (<see cref="Read"/>), in the one sentence
/// (<see cref="Dropped"/>) - where it stands, what it is and why it no longer applies - and never refused, for the
/// refusal's remedy, deleting the line, is not there to take; a file an earlier release kept beside the run - a remote
/// workflow at the commit the run began with and its agents' files - is read the same way (<see cref="DefinitionReading.Kept"/>).
/// </para>
/// </summary>
public static class FrozenDefinition
{
    /// <summary>
    /// Every member of a definition an earlier release froze that this build retired: the record that held it, its name
    /// as the file spells it, the shape that release wrote it in, which it is still held to as it is read, what holds it
    /// as a sentence names it, and why it no longer applies - the reason its key is refused with where a new definition
    /// names it.
    /// </summary>
    public static IReadOnlyList<(Type Record, string Member, Type Shape, string Where, string Why)> Retired { get; } =
    [
        // advisor.kinds: every kind of question the engine raises is recommended now. Each release that read an advisor
        // wrote it, empty where the file named no kinds - which says nothing, and is dropped unsaid.
        (typeof(FlowAdvisor), "kinds", typeof(IReadOnlyList<string>), "an advisor", WorkflowFileParser.RetiredAdvisorKey("kinds")!),

        // codebaseGraph.maxFileBytes: every file the graph claims is read whole now, whatever its size.
        (typeof(FlowCodebaseGraph), "maxFileBytes", typeof(int?), "the codebase graph", WorkflowFileParser.RetiredGraphKey("maxFileBytes")!),
    ];

    /// <summary>
    /// Every member an earlier build wrote of a definition that it made of others the definition holds, which this build
    /// never writes: the record that held it, its name as the file spells it, and the shape that build wrote it in, which it
    /// is still held to as it is read. Each is read and ignored, never said - it said nothing the members it was made of do
    /// not, and they are read - so a definition that held one reads as the same one held without it, and nothing read of
    /// the run's definition, the digest a resume compares among it (<see cref="FlowResume.RefuseAChangedDefinition"/>),
    /// carries it.
    /// </summary>
    public static IReadOnlyList<(Type Record, string Member, Type Shape)> Derived { get; } =
    [
        // The inputs and the params by name: made of the inputs and the params, written by every release up to 0.7.2 and
        // by each build after it until they were written no more (WorkflowDefinition.InputsByName, ParamsByName).
        (typeof(WorkflowDefinition), "inputsByName", typeof(IReadOnlyDictionary<string, FlowInput>)),
        (typeof(WorkflowDefinition), "paramsByName", typeof(IReadOnlyDictionary<string, FlowParam>)),
    ];

    /// <summary>
    /// Every list a member of a definition an earlier release froze holds whose values this build retired some of: the record
    /// that holds it, its name as the file spells it, which of its values are retired, where the record that holds one
    /// stands as a sentence names it, what a value is called, and why it no longer applies. Each such value is read and
    /// dropped - never applied, never written back - and every other value of the list kept as it was written.
    /// </summary>
    public static IReadOnlyList<(Type Record, string Member, Func<string, bool> IsRetired, Func<object, string> Where, string Called, string Why)> RetiredValues { get; } =
    [
        // A step's Run(...) rule: no agent runs a command line, so no rule of one is left to apply. A new definition naming one
        // is refused by its reader (Agents.Policy.AgentRule.Problem).
        (typeof(WorkflowStep), "restrictions", Agents.Policy.AgentRule.IsRetired, step => $"step '{((WorkflowStep)step).Name}'", "the restriction", Agents.Policy.AgentRule.RetiredWhy),
    ];

    /// <summary>
    /// Every member of a definition an earlier release froze in a shape this build no longer writes it in: the record that
    /// holds it, its name as the file spells it, the shape that release wrote it in, and its reader. This build's shape of
    /// each is a record, written as an object, and the earlier one never was: an object is held to this build's shape,
    /// and anything else to the earlier one, made what <see cref="WorkflowFileParser"/> makes of the key the file said -
    /// neither is ever taken for the other.
    /// </summary>
    public static IReadOnlyList<(Type Record, string Member, Type Shape, JsonConverter Reader)> Reshaped { get; } =
    [
        // A sweep's arms: a list of arm ids, written on every step and empty where the file named none - which swept
        // every arm, as arms left out does now. The ids written out are the list the parser reads of the same ids.
        Reshape<IReadOnlyList<string>, FlowList>(typeof(WorkflowStep), "arms", ids => ids.Count == 0 ? null : new FlowList(ids, Expression: null)),

        // A test step's filter: one text, which the parser reads now as the expression a scalar is.
        Reshape<string, FlowList>(typeof(WorkflowStep), "filter", text => new FlowList([], text)),
    ];

    /// <summary>
    /// The options <c>definition.json</c> is read with: the state files' own (<see cref="JsonStateFile.Options"/>), their
    /// reading of every record kept - a list's null item refused (<see cref="Configuration.NonNullLists"/>), a member that
    /// may be null read as null where it is left out - with what an earlier release's definition holds read as that release
    /// meant it. Never written with: this build writes its definitions as every state file is written.
    /// </summary>
    public static JsonSerializerOptions ReadOptions { get; } = new(JsonStateFile.Options)
    {
        TypeInfoResolver = JsonStateFile.Options.TypeInfoResolver!.WithAddedModifier(AsAnEarlierReleaseFroze),
    };

    /// <summary>What the read under way says each retired member and value it drops to; null where it says nothing.</summary>
    private static readonly AsyncLocal<Saying?> Ambient = new();

    /// <summary>
    /// Reads a run's frozen definition, whichever build froze it: each retired member that says something and each retired
    /// value dropped said to <paramref name="said"/>, where one is given - by the reader that goes on with the run, once a
    /// session.
    /// </summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The run's <c>definition.json</c>.</param>
    /// <param name="said">Takes each sentence of what was dropped (<see cref="Dropped"/>), in the file's order; null says nothing.</param>
    /// <returns>The definition, or null where the file holds null.</returns>
    /// <exception cref="JsonException">It does not read as a definition.</exception>
    public static WorkflowDefinition? Read(IFileSystem fileSystem, string path, Action<string>? said = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var outer = Ambient.Value;
        Ambient.Value = said is null ? null : new Saying(said);

        try
        {
            // Read as every state file is read, from the disk a little at a time, on a stack that holds as many levels as
            // the file nests - counted first, from the disk too, so the file is never held whole - in the form it was
            // written in: this build's step by step, an earlier release's each step inside its parent.
            var shape = ShapeOf(fileSystem, path);

            return DeepCalls.RunSized(
                shape.Levels,
                FrameBytes,
                () => shape.StepByStep
                    ? JsonStateFile.Read<FrozenSteps>(fileSystem, path, ReadOptions)?.Whole()
                    : JsonStateFile.Read<WorkflowDefinition>(fileSystem, path, ReadOptions));
        }
        finally
        {
            Ambient.Value = outer;
        }
    }

    /// <summary>
    /// The most stack one level of a definition's JSON takes as the serializer reads it: the serializer goes one call per
    /// level of a typed shape, unguarded (<see cref="Json.JsonDepth"/>), and a definition an earlier release wrote nests a
    /// level for each of its steps' - steps nest as deep as they are written - so a definition is read on a stack that holds
    /// its levels (<see cref="DeepCalls.RunSized"/>).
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
    /// How many levels the JSON of the file at <paramref name="path"/> nests to, and whether it is written step by step -
    /// its top object holding this build's <c>definition</c>, which a definition an earlier release wrote never holds - read
    /// once from the disk a token at a time, its nesting kept on the heap (<see cref="JsonTokens"/>), by the rules the
    /// serializer reads it by - a byte order mark passed over, nothing more. Where the text is no JSON the count stops there:
    /// the serializer, which reads it next, says what is wrong in its own words, never this count.
    /// </summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The run's <c>definition.json</c>.</param>
    private static (long Levels, bool StepByStep) ShapeOf(IFileSystem fileSystem, string path)
    {
        using var stream = fileSystem.OpenRead(path);
        var tokens = new JsonTokens(stream);
        var deepest = 0L;
        var stepByStep = false;

        try
        {
            while (tokens.Read())
            {
                // One step of the count: each token is read once.
                Work.Step();
                deepest = Math.Max(deepest, tokens.CurrentDepth + 1L);
                stepByStep |= tokens is { CurrentDepth: 1, TokenType: JsonTokenType.PropertyName } && string.Equals(tokens.GetString(), DefinitionMember, StringComparison.Ordinal);
            }
        }
        catch (JsonException)
        {
            // No JSON past here: the serializer says so as it reads it.
        }

        return (deepest, stepByStep);
    }

    /// <summary>The member of this build's <c>definition.json</c> that holds the definition without its steps (<see cref="FrozenSteps.Definition"/>).</summary>
    private const string DefinitionMember = "definition";

    /// <summary>
    /// The one sentence a setting an earlier release kept, which this build retired, is said with as it is dropped - from
    /// a run's frozen definition, or a file an earlier release kept (<see cref="DefinitionReading.Kept"/>): where it
    /// stands, what it is, and why it no longer applies.
    /// </summary>
    /// <param name="where">Where it stands: <c>step 'fix' of the run's definition</c>.</param>
    /// <param name="what">What it is: <c>the restriction 'Run(npm *)'</c>.</param>
    /// <param name="why">Why it no longer applies, the reason a new definition naming it is refused with.</param>
    public static string Dropped(string where, string what, string why)
        => $"{where} holds {what}, which this build no longer reads: {why}; it is dropped, and the run goes on without it";

    /// <summary>
    /// A record of the definition as an earlier release's frozen definition is read, over the state files' own reading of it
    /// (a member that may be null read as null where it is left out): each member retired from it read and ignored, each
    /// list's retired values dropped, and each member reshaped read in either shape - what is dropped said where the read
    /// says it (<see cref="Ambient"/>): a retired member where it holds something, and a retired value as the record that
    /// holds it ends, named by it.
    /// </summary>
    /// <param name="record">What the serializer knows of one record.</param>
    private static void AsAnEarlierReleaseFroze(JsonTypeInfo record)
    {
        if (record.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        foreach (var (_, name, shape, where, why) in Retired.Where(retired => retired.Record == record.Type))
        {
            var read = record.CreateJsonPropertyInfo(shape, name);

            // Read whole, in its shape, and dropped: nothing gets it, so nothing writes it again. Said where it holds
            // something - an empty list, written where the file named none, or a null says nothing.
            read.Get = null;
            read.Set = (_, value) =>
            {
                if (value is not null && value is not System.Collections.ICollection { Count: 0 })
                {
                    Ambient.Value?.Said(Dropped($"{where} of the run's definition", $"the key '{name}'", why));
                }
            };
            record.Properties.Add(read);
        }

        foreach (var (_, name, shape) in Derived.Where(derived => derived.Record == record.Type))
        {
            // This build's member, never written, is out of the contract (Configuration.IgnoredMembers): its reading stands alone.
            var read = record.CreateJsonPropertyInfo(shape, name);

            // Read whole, in its shape, and dropped unsaid: nothing gets it, so nothing writes it again.
            read.Get = null;
            read.Set = static (_, _) => { };
            record.Properties.Add(read);
        }

        foreach (var (_, name, isRetired, where, called, why) in RetiredValues.Where(retired => retired.Record == record.Type))
        {
            record.Properties.Single(member => string.Equals(member.Name, name, StringComparison.Ordinal)).CustomConverter
                = new Without(isRetired, value => owner => Dropped($"{where(owner)} of the run's definition", $"{called} '{value}'", why));
        }

        // A retired value is said as the record that holds it ends, named by it: the record's own frame opened as it
        // begins, so a record nested in it - a group's step in the group - says its own values under its own name.
        if (RetiredValues.Any(retired => retired.Record == record.Type))
        {
            var opening = record.OnDeserializing;
            var closing = record.OnDeserialized;

            record.OnDeserializing = owner =>
            {
                opening?.Invoke(owner);
                Ambient.Value?.Opened();
            };
            record.OnDeserialized = owner =>
            {
                Ambient.Value?.Closed(owner);
                closing?.Invoke(owner);
            };
        }

        foreach (var (_, name, _, reader) in Reshaped.Where(reshaped => reshaped.Record == record.Type))
        {
            record.Properties.Single(member => string.Equals(member.Name, name, StringComparison.Ordinal)).CustomConverter = reader;
        }
    }

    /// <summary>
    /// A list of strings read as the options read one, with each value <paramref name="isRetired"/> says this build retired
    /// dropped - and handed, as the sentence that says it once its record is known, to the read's saying where it has one;
    /// written as this build writes the list, though <see cref="ReadOptions"/> never write.
    /// </summary>
    /// <param name="isRetired">Whether a value of the list is one this build retired.</param>
    /// <param name="sentence">The sentence a value dropped is said with, given the record that holds it.</param>
    private sealed class Without(Func<string, bool> isRetired, Func<string, Func<object, string>> sentence) : JsonConverter<IReadOnlyList<string>>
    {
        /// <inheritdoc/>
        public override IReadOnlyList<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (((JsonConverter<IReadOnlyList<string>>)options.GetConverter(typeof(IReadOnlyList<string>))).Read(ref reader, typeToConvert, options) is not { } values)
            {
                return null;
            }

            foreach (var value in values.Where(isRetired))
            {
                Ambient.Value?.Dropped(sentence(value));
            }

            return [.. values.Where(value => !isRetired(value))];
        }

        /// <inheritdoc/>
        public override void Write(Utf8JsonWriter writer, IReadOnlyList<string> value, JsonSerializerOptions options)
            => JsonSerializer.Serialize(writer, value, options);
    }

    /// <summary>
    /// What one read says of what it drops: each retired member as it is read, and each retired value as the record that
    /// holds it ends - a frame for each such record open while it is read, innermost last, so a value is said under the
    /// record it stands in.
    /// </summary>
    /// <param name="said">Takes each sentence.</param>
    private sealed class Saying(Action<string> said)
    {
        private readonly Stack<List<Func<object, string>>> _open = new();

        /// <summary>Says <paramref name="sentence"/> now.</summary>
        public void Said(string sentence) => said(sentence);

        /// <summary>A record that may hold retired values begins.</summary>
        public void Opened() => _open.Push([]);

        /// <summary>A retired value of the innermost record open is dropped, said by <paramref name="sentence"/> as the record ends.</summary>
        public void Dropped(Func<object, string> sentence) => _open.Peek().Add(sentence);

        /// <summary>The innermost record open ends as <paramref name="owner"/>: each value it dropped said, named by it.</summary>
        public void Closed(object owner)
        {
            foreach (var sentence in _open.Pop())
            {
                said(sentence(owner));
            }
        }
    }

    /// <summary>One entry of <see cref="Reshaped"/>: the member, the shape an earlier release wrote it in, and its reader.</summary>
    /// <typeparam name="TShape">The shape an earlier release wrote the member in.</typeparam>
    /// <typeparam name="TNow">The member's shape in this build.</typeparam>
    /// <param name="record">The record that holds the member.</param>
    /// <param name="member">Its name, as the file spells it.</param>
    /// <param name="asParsed">What the parser makes of the same words, the member read in its earlier shape.</param>
    private static (Type Record, string Member, Type Shape, JsonConverter Reader) Reshape<TShape, TNow>(Type record, string member, Func<TShape, TNow?> asParsed)
        where TShape : class
        where TNow : class
        => (record, member, typeof(TShape), new EarlierOrNow<TShape, TNow>(asParsed));

    /// <summary>
    /// A reshaped member read in the shape its JSON is written in: an object is this build's own, a record; anything else
    /// is held to the shape an earlier release wrote it in - never an object - and made what the parser makes of the same
    /// words. Null is null in either, and never reaches it. Written as this build writes the member, though
    /// <see cref="ReadOptions"/> never write.
    /// </summary>
    /// <typeparam name="TShape">The shape an earlier release wrote the member in.</typeparam>
    /// <typeparam name="TNow">The member's shape in this build.</typeparam>
    /// <param name="asParsed">What the parser makes of the same words, the member read in its earlier shape.</param>
    private sealed class EarlierOrNow<TShape, TNow>(Func<TShape, TNow?> asParsed) : JsonConverter<TNow>
        where TShape : class
        where TNow : class
    {
        /// <inheritdoc/>
        public override TNow? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.TokenType == JsonTokenType.StartObject
                ? ConverterOf<TNow>(options).Read(ref reader, typeof(TNow), options)
                : asParsed(ConverterOf<TShape>(options).Read(ref reader, typeof(TShape), options)!);

        /// <inheritdoc/>
        public override void Write(Utf8JsonWriter writer, TNow value, JsonSerializerOptions options)
            => JsonSerializer.Serialize(writer, value, options);

        /// <summary>
        /// The converter the options read <typeparamref name="T"/> with, its own reader handed on - so a refusal of the
        /// member names where in the file it stands, as one of a record of its own would.
        /// </summary>
        private static JsonConverter<T> ConverterOf<T>(JsonSerializerOptions options) => (JsonConverter<T>)options.GetConverter(typeof(T));
    }
}
