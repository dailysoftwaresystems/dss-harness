using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace DssHarness.Core.Configuration;

/// <summary>
/// Refuses a <c>null</c> item in every list of reference-type items the configuration, the state files, the host agent's
/// requests and a saved ledger are read with: a member declared a <see cref="List{T}"/> or any list interface the
/// serializer reads into one - <see cref="IReadOnlyList{T}"/>, <see cref="IReadOnlyCollection{T}"/>,
/// <see cref="IList{T}"/>, <see cref="ICollection{T}"/> and <see cref="IEnumerable{T}"/>. A modifier of the options'
/// contract (<see cref="Refuse"/>), which each of those options adds to its resolver.
/// </summary>
/// <remarks>
/// <para>
/// The models declare their items non-nullable and the rest of the harness relies on it. System.Text.Json enforces
/// nullable annotations on properties but not on the items of a collection, so <c>"legSets": { "gate": [null] }</c> would
/// load and then fail far from the file, as a crash in whatever first read the list, instead of as an error that names
/// where the file holds it. Every shape of list is held, not the concrete one alone: a record declares its lists
/// read-only, and a list the refusal did not reach would read a <c>null</c> item back from a file the tool wrote.
/// </para>
/// <para>
/// The serializer reads each list itself, and the refusal is made as the list ends (<see cref="JsonTypeInfo.OnDeserialized"/>),
/// before the record that holds it is made. A converter of the harness's own that read the items would hand each one to
/// the serializer afresh, which then names whatever it refuses inside an item at the list's place - <c>$.legs</c> - not
/// at the item's own, <c>$.legs[3].record</c>, and can pause inside no such list, so a file read a little at a time holds
/// each one whole.
/// </para>
/// <para>
/// A null item is refused at the end of its list, the line and byte the refusal carries the list's end. Its path is the
/// item's own, <c>$.legs[3]</c>, where the document is read whole, as a text is; where it is read a little at a time, as
/// a state file is from the disk, the serializer names the list as it ends - <c>$.legs</c> - and the message names the item.
/// </para>
/// </remarks>
public static class NonNullLists
{
    /// <summary>The lists held: <see cref="List{T}"/>, and each list interface the serializer reads into one.</summary>
    private static readonly IReadOnlyList<Type> Lists =
        [typeof(List<>), typeof(IReadOnlyList<>), typeof(IReadOnlyCollection<>), typeof(IList<>), typeof(ICollection<>), typeof(IEnumerable<>)];

    /// <summary>
    /// The modifier: a list the serializer reads that <see cref="Holds"/> is refused, as it ends, where it holds a null
    /// item - before whatever the contract did there before, which then never meets one.
    /// </summary>
    /// <param name="typeInfo">What the serializer knows of one type.</param>
    public static void Refuse(JsonTypeInfo typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);

        if (typeInfo.Kind != JsonTypeInfoKind.Enumerable || !Holds(typeInfo.Type))
        {
            return;
        }

        var before = typeInfo.OnDeserialized;

        typeInfo.OnDeserialized = read =>
        {
            RefuseNullItem(read as IList ?? throw new InvalidOperationException(
                $"The serializer read a list declared {typeInfo.Type} into {read.GetType()}, which is no list of items."));
            before?.Invoke(read);
        };
    }

    /// <summary>Whether <paramref name="type"/> is a list whose null items are refused: one of the shapes held, of reference-type items.</summary>
    /// <param name="type">The type a member is declared, or a document is read, as.</param>
    private static bool Holds(Type type)
        => type.IsGenericType
            && Lists.Contains(type.GetGenericTypeDefinition())
            && !type.GetGenericArguments()[0].IsValueType;

    /// <summary>Refuses <paramref name="read"/>, the list just read, where it holds a null item; it is left as read where it holds none.</summary>
    /// <exception cref="JsonException">An item is null: the message names the first one.</exception>
    private static void RefuseNullItem(IList read)
    {
        for (var item = 0; item < read.Count; item++)
        {
            if (read[item] is not null)
            {
                continue;
            }

            // The serializer names an item of a list by how many items the list holds as it is read - item 3 as the list
            // holds three - so the list, refused whole, is cut back to the items before this one: the refusal is named
            // where the item stands, as one met while reading it would be.
            while (read.Count > item)
            {
                read.RemoveAt(read.Count - 1);
            }

            throw new JsonException($"Item {item} of a list is null; a list in this file cannot contain null.");
        }
    }
}
