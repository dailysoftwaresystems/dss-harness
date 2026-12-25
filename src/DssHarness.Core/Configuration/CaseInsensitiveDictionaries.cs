using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Configuration;

/// <summary>
/// Reads every string-keyed <see cref="Dictionary{TKey,TValue}"/> of the configuration, and of the host agent's requests,
/// comparing its keys ignoring case - an environment (<see cref="EnvironmentVariables"/>) made one, its names compared by
/// its own rule (<see cref="EnvironmentVariables.ConfiguredNames"/>) - and refusing a key written twice in the harness's
/// own words and a <c>null</c> value where each stands: a modifier of the options' contract (<see cref="Hold"/>) and the
/// converter each map is read through (<see cref="Converter"/>), which each of those options holds together, added by the one member that adds them
/// (<see cref="Apply"/>) - either alone reads a map with keys compared as written, or a null value let through.
/// </summary>
/// <remarks>
/// <para>
/// Configuration keys are names a person typed: toolchains, hosts, emulators, legs, named commands. Looking up
/// <c>Local-Debug</c> in a file that declares <c>local-debug</c> must not report the leg as unknown. A comparer supplied by
/// a property initialiser does not survive reading: the serializer makes its own dictionary, comparing keys as written, and
/// assigns it, so a configuration built in memory and the same configuration read back from disk would disagree about
/// whether a key exists. Populating the existing instance instead would keep the comparer, but it also turns lists from
/// replaced to appended, so a toolchain declaring <c>["windows"]</c> would declare <c>["all", "windows"]</c>. So the
/// dictionary the serializer makes is one comparing keys ignoring case (<see cref="JsonTypeInfo.CreateObject"/>), and
/// lists are left alone.
/// </para>
/// <para>
/// The serializer reads each dictionary itself, for the reason <see cref="NonNullLists"/> gives for a list: a converter of
/// the harness's own that read the values would hand each one to the serializer afresh, which then names whatever it
/// refuses inside a value at the dictionary's place - <c>$.legs</c> - not at the value's own,
/// <c>$.legs.local.record[3]</c>. A key written twice, in any case, is refused by the dictionary as the serializer adds
/// the second: it is made with a comparer of its own (<see cref="KeysWrittenOnce"/>), which the dictionary asks whether
/// the key it adds is one it holds, and which, until the dictionary is read whole (<see cref="JsonTypeInfo.OnDeserialized"/>),
/// refuses one it finds the same, naming both spellings - at the second key's own place, <c>$.legs.LOCAL</c>, and the
/// byte after its value. The serializer's own refusal there, which a key written twice in a record still meets
/// (<see cref="JsonSerializerOptions.AllowDuplicateProperties"/>), names no key.
/// </para>
/// <para>
/// A <c>null</c> value is refused as the serializer adds it to the dictionary, at the value's own place and line -
/// <c>$.legs.local</c>, the byte after the <c>null</c> - naming its key: every value in these dictionaries is declared
/// non-nullable, and the serializer does not hold a value to that. Reading a <see cref="Dictionary{TKey,TValue}"/> as
/// itself, the serializer sets a value of a reference type to null without its converter and adds it through members no
/// type can override, and a converter of the value's type that handled the null would read every other value of it
/// itself, outside the serializer's place - what naming a refusal inside a value at its own place undid. So the
/// dictionary is made one of the harness's own (<see cref="HeldMap{TValue}"/>), still a
/// <see cref="Dictionary{TKey,TValue}"/>, and read as an <see cref="IDictionary{TKey,TValue}"/> (<see cref="Converter"/>):
/// the serializer adds each value through that interface, which the map takes up again to refuse a null one. Refused as
/// the dictionary ends, as a list's null item is, the refusal would be named at the last key the serializer read,
/// another value's place wherever the null one is not the last; refused as the record that holds it takes it, at the
/// dictionary's place and end.
/// </para>
/// </remarks>
public static class CaseInsensitiveDictionaries
{
    /// <summary>
    /// <see cref="HoldMap{TValue}"/>, made for the value type of each dictionary the serializer reads, once, as it learns
    /// the dictionary's contract.
    /// </summary>
    private static readonly MethodInfo MapHeld =
        typeof(CaseInsensitiveDictionaries).GetMethod(nameof(HoldMap), BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException($"{nameof(CaseInsensitiveDictionaries)} has no {nameof(HoldMap)}.");

    /// <summary>
    /// The converter added beside <see cref="Hold"/>: a string-keyed dictionary is read by the serializer's own reading
    /// of an <see cref="IDictionary{TKey,TValue}"/> of its keys and values, which adds each value through that interface,
    /// and written by it.
    /// </summary>
    private static readonly JsonConverterFactory Converter = new ThroughTheInterface();

    /// <summary>How the keys of a configuration's map compare: the same in any case, as names a person typed.</summary>
    private static readonly StringComparer MapKeys = StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// Holds every string-keyed dictionary <paramref name="options"/> reads as this class says: the modifier of their
    /// contract (<see cref="Hold"/>) and the converter each is read through (<see cref="Converter"/>), added together -
    /// the one way either is added, so no options holds one without the other.
    /// </summary>
    /// <param name="options">Options not used yet: their resolver, the serializer's default one where none is set, has the
    /// modifier added after its own.</param>
    /// <returns><paramref name="options"/>.</returns>
    public static JsonSerializerOptions Apply(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.TypeInfoResolver = (options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(Hold);
        options.Converters.Add(Converter);
        return options;
    }

    /// <summary>
    /// The modifier: a string-keyed dictionary the serializer reads is made one of the harness's own
    /// (<see cref="HeldMap{TValue}"/>), comparing its keys ignoring case, refusing a key written twice and a null value;
    /// an environment, one of its own alike (<see cref="HeldEnvironment"/>), its names compared by its own rule.
    /// </summary>
    /// <param name="typeInfo">What the serializer knows of one type.</param>
    private static void Hold(JsonTypeInfo typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);

        if (typeInfo.Kind != JsonTypeInfoKind.Dictionary || !Holds(typeInfo.Type))
        {
            return;
        }

        if (typeInfo.Type == typeof(EnvironmentVariables))
        {
            HoldWith(typeInfo, () => new HeldEnvironment());
        }
        else
        {
            _ = MapHeld.MakeGenericMethod(typeInfo.Type.GetGenericArguments()[1]).Invoke(null, [typeInfo]);
        }
    }

    /// <summary>
    /// Holds a dictionary of <typeparamref name="TValue"/> values the serializer reads: each is made a
    /// <see cref="HeldMap{TValue}"/>, refusing a key written twice until it is read whole - before whatever the contract
    /// did there before.
    /// </summary>
    /// <typeparam name="TValue">The dictionary's value type.</typeparam>
    /// <param name="typeInfo">What the serializer knows of the dictionary.</param>
    private static void HoldMap<TValue>(JsonTypeInfo typeInfo) => HoldWith(typeInfo, () => new HeldMap<TValue>());

    /// <summary>
    /// Holds a dictionary the serializer reads: each is made by <paramref name="make"/>, refusing a key written twice
    /// until it is read whole - before whatever the contract did there before.
    /// </summary>
    /// <param name="typeInfo">What the serializer knows of the dictionary.</param>
    /// <param name="make">Makes one of the harness's own, empty.</param>
    private static void HoldWith(JsonTypeInfo typeInfo, Func<IHeld> make)
    {
        var before = typeInfo.OnDeserialized;

        typeInfo.CreateObject = make;
        typeInfo.OnDeserialized = read =>
        {
            ((IHeld)read).Read();
            before?.Invoke(read);
        };
    }

    /// <summary>
    /// Whether <paramref name="type"/> is a dictionary held here: a <see cref="Dictionary{TKey,TValue}"/> keyed by strings,
    /// or an environment (<see cref="EnvironmentVariables"/>).
    /// </summary>
    /// <param name="type">The type a member is declared, or a value is read, as.</param>
    private static bool Holds(Type type)
        => type == typeof(EnvironmentVariables)
            || (type.IsGenericType
                && type.GetGenericTypeDefinition() == typeof(Dictionary<,>)
                && type.GetGenericArguments()[0] == typeof(string));

    /// <summary>The types of a held dictionary's keys and values (<see cref="Holds"/>).</summary>
    /// <param name="type">A type held here.</param>
    private static Type[] KeysAndValues(Type type)
        => type == typeof(EnvironmentVariables) ? [typeof(string), typeof(string)] : type.GetGenericArguments();

    /// <summary>The value added under <paramref name="key"/>, refused where it is null.</summary>
    /// <typeparam name="TValue">The dictionary's value type.</typeparam>
    /// <param name="key">Its key.</param>
    /// <param name="value">The value.</param>
    /// <exception cref="JsonException">The value is null: the message names its key.</exception>
    private static TValue Valued<TValue>(string key, TValue value)
        => value ?? throw new JsonException($"'{key}' is null; give it a value or remove it.");

    /// <summary>A dictionary of the harness's own as the serializer fills it, marked read whole once it is.</summary>
    private interface IHeld
    {
        /// <summary>Marks it read whole: from here two keys found the same are a look-up's, not a key written twice.</summary>
        void Read();
    }

    /// <summary>
    /// A dictionary the serializer reads, one of the harness's own: its keys compared by a comparer of its own
    /// (<see cref="KeysWrittenOnce"/>), and the members the serializer adds a value through, those of its
    /// <see cref="IDictionary{TKey,TValue}"/>, taken up again to refuse a null value as it is added - while the serializer
    /// is at the value's place, after it. Everything else is the <see cref="Dictionary{TKey,TValue}"/>'s.
    /// </summary>
    /// <typeparam name="TValue">The dictionary's value type.</typeparam>
    private sealed class HeldMap<TValue> : Dictionary<string, TValue>, IDictionary<string, TValue>, IHeld
    {
        /// <summary>The comparer of its keys.</summary>
        private readonly KeysWrittenOnce _keys;

        /// <summary>An empty one, comparing its keys by a comparer of its own.</summary>
        public HeldMap()
            : this(new KeysWrittenOnce(MapKeys))
        {
        }

        /// <summary>An empty one, comparing its keys by <paramref name="keys"/>.</summary>
        /// <param name="keys">Its own comparer.</param>
        private HeldMap(KeysWrittenOnce keys)
            : base(keys) => _keys = keys;

        /// <inheritdoc />
        /// <exception cref="JsonException">The value set is null.</exception>
        TValue IDictionary<string, TValue>.this[string key]
        {
            get => this[key];
            set => this[key] = Valued(key, value);
        }

        /// <summary>Marks it read whole: from here two keys found the same are a look-up's, not a key written twice.</summary>
        public void Read() => _keys.Read();

        /// <inheritdoc />
        /// <exception cref="JsonException">The value is null.</exception>
        void IDictionary<string, TValue>.Add(string key, TValue value) => Add(key, Valued(key, value));

        /// <inheritdoc />
        /// <exception cref="JsonException">The value is null.</exception>
        void ICollection<KeyValuePair<string, TValue>>.Add(KeyValuePair<string, TValue> item) => Add(item.Key, Valued(item.Key, item.Value));
    }

    /// <summary>
    /// An environment the serializer reads, one of the harness's own as <see cref="HeldMap{TValue}"/> is: its names
    /// compared by the environment's own rule (<see cref="EnvironmentVariables.ConfiguredNames"/>), a name written twice
    /// in any case refused until it is read whole, and a null value refused as it is added - then set as the environment
    /// sets every variable (<see cref="EnvironmentVariables.Set"/>), which asks its comparer of the name as it removes one
    /// of the same name before it adds it.
    /// </summary>
    private sealed class HeldEnvironment : EnvironmentVariables, IDictionary<string, string>, IHeld
    {
        /// <summary>The comparer of its names.</summary>
        private readonly KeysWrittenOnce _names;

        /// <summary>An empty one, comparing its names by a comparer of its own.</summary>
        public HeldEnvironment()
            : this(new KeysWrittenOnce(ConfiguredNames))
        {
        }

        /// <summary>An empty one, comparing its names by <paramref name="names"/>.</summary>
        /// <param name="names">Its own comparer.</param>
        private HeldEnvironment(KeysWrittenOnce names)
            : base(names) => _names = names;

        /// <inheritdoc />
        /// <exception cref="JsonException">The value set is null.</exception>
        string IDictionary<string, string>.this[string key]
        {
            get => this[key];
            set => this[key] = Valued(key, value);
        }

        /// <summary>Marks it read whole: from here two names found the same are a look-up's, not a name written twice.</summary>
        public void Read() => _names.Read();

        /// <inheritdoc />
        /// <exception cref="JsonException">The value is null.</exception>
        void IDictionary<string, string>.Add(string key, string value) => Add(key, Valued(key, value));

        /// <inheritdoc />
        /// <exception cref="JsonException">The value is null.</exception>
        void ICollection<KeyValuePair<string, string>>.Add(KeyValuePair<string, string> item) => Add(item.Key, Valued(item.Key, item.Value));
    }

    /// <summary>
    /// Hands the serializer, for a string-keyed dictionary, its own converter of an <see cref="IDictionary{TKey,TValue}"/>
    /// of the same keys and values (<see cref="Converter"/>), made for these options.
    /// </summary>
    private sealed class ThroughTheInterface : JsonConverterFactory
    {
        /// <inheritdoc />
        public override bool CanConvert(Type typeToConvert) => Holds(typeToConvert);

        /// <inheritdoc />
        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            ArgumentNullException.ThrowIfNull(typeToConvert);
            ArgumentNullException.ThrowIfNull(options);

            return options.GetConverter(typeof(IDictionary<,>).MakeGenericType(KeysAndValues(typeToConvert)));
        }
    }

    /// <summary>
    /// One dictionary's comparer of its keys: the same in any case - a map's by <see cref="MapKeys"/>, an environment's by its
    /// own rule (<see cref="EnvironmentVariables.ConfiguredNames"/>). While the serializer fills the dictionary, a key found
    /// the same as one it holds is a key written twice, refused naming both spellings; once the dictionary is read whole
    /// (<see cref="Read"/>), it is a look-up's, as any comparer's.
    /// </summary>
    /// <remarks>
    /// The dictionary asks it of each key it adds, against each key it holds whose hash is the same, before it adds it - an
    /// environment as it removes a variable of the same name first (<see cref="EnvironmentVariables.Set"/>), also before it
    /// adds it; nothing else compares two keys while the serializer fills it, and the serializer is at the second key's
    /// place, after its value, as it adds it - so a refusal thrown here is named where the second key stands.
    /// </remarks>
    private sealed class KeysWrittenOnce(StringComparer keys) : IEqualityComparer<string>
    {
        /// <summary>Whether the dictionary is read whole: set by the serializer's thread before the dictionary leaves it.</summary>
        private bool _read;

        /// <summary>Marks the dictionary read whole: from here two keys found the same are a look-up's, not a key written twice.</summary>
        public void Read() => _read = true;

        /// <inheritdoc />
        /// <exception cref="JsonException">The dictionary is being read, and the two are the same key: written twice.</exception>
        public bool Equals(string? x, string? y)
        {
            var same = keys.Equals(x, y);

            if (same && !_read)
            {
                throw new JsonException(Twice(x, y));
            }

            return same;
        }

        /// <inheritdoc />
        public int GetHashCode(string obj) => keys.GetHashCode(obj);

        /// <summary>
        /// What a key written twice is refused with: the key, and its other spelling where the two differ. The dictionary
        /// compares a key it holds with the one it adds, in that order, so the first is the spelling written first.
        /// </summary>
        /// <param name="held">The key the dictionary holds.</param>
        /// <param name="added">The key it adds.</param>
        private static string Twice(string? held, string? added)
            => string.Equals(held, added, StringComparison.Ordinal)
                ? $"'{held}' is written twice; write it once."
                : $"'{held}' is written twice, once as '{added}': a key is the same in any case; write it once.";
    }
}
