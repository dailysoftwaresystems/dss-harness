using System.Text;
using System.Xml;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The keys the metadata of an MSBuild project's assembly gives by a name the file writes, which code reads by that name, told
/// as the project's reader goes through it - each element it opens (<see cref="Open"/>), the text it holds
/// (<see cref="Add"/>), its end (<see cref="Close"/>): an <c>AssemblyMetadata</c> item's, an <c>AssemblyAttribute</c>'s of
/// <c>AssemblyMetadataAttribute</c>.
/// </summary>
/// <remarks>A key written through a property, an item list or an item's metadata is not seen: it is none.</remarks>
internal sealed class MsbuildMetadata
{
    /// <summary>The attribute whose key and value an assembly carries as its metadata, as an <c>AssemblyAttribute</c> names it.</summary>
    private static readonly string[] MetadataAttributes = ["System.Reflection.AssemblyMetadataAttribute", "AssemblyMetadataAttribute"];

    private readonly HashSet<string> _named = new(StringComparer.Ordinal);
    private readonly List<(string Key, int Line)> _keys = [];

    /// <summary>The element being read that gives a key; <see langword="null"/> where none is open.</summary>
    private Element? _open;

    /// <summary>The keys, each once with the line it is first given on, in the order written.</summary>
    public IReadOnlyList<(string Key, int Line)> Keys => _keys;

    /// <summary>Opens the element <paramref name="reader"/> stands on, named <paramref name="element"/>, and leaves it there.</summary>
    /// <param name="reader">The file's reader.</param>
    /// <param name="element">The element's name.</param>
    /// <param name="depth">How many elements hold it.</param>
    /// <param name="line">The line it is written on.</param>
    public void Open(XmlReader reader, string element, int depth, int line)
    {
        ArgumentNullException.ThrowIfNull(reader);

        if (_open is { } holder)
        {
            if (depth == holder.Depth + 1)
            {
                holder.Child = element;
                holder.Text.Clear();
            }

            return;
        }

        var said = element switch
        {
            "AssemblyMetadata" => "Include",
            "AssemblyAttribute" when reader.GetAttribute("Include")?.Trim() is { } attribute && MetadataAttributes.Contains(attribute, StringComparer.Ordinal) => "_Parameter1",
            _ => null,
        };

        if (said is null)
        {
            return;
        }

        _open = new Element(said, depth, line);

        for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
        {
            if (string.Equals(reader.LocalName, said, StringComparison.OrdinalIgnoreCase))
            {
                _open.Key = reader.Value;
            }
        }

        reader.MoveToElement();
    }

    /// <summary>Adds <paramref name="text"/> to the metadata being read, where one is.</summary>
    /// <param name="text">Text the file writes there, a comment none of it.</param>
    public void Add(string text)
    {
        if (_open is { Child: not null } open)
        {
            open.Text.Append(text);
        }
    }

    /// <summary>Closes the element that is <paramref name="depth"/> elements deep: the key it gives is kept once it ends.</summary>
    /// <param name="depth">How many elements hold it.</param>
    public void Close(int depth)
    {
        if (_open is not { } open)
        {
            return;
        }

        if (depth == open.Depth + 1 && open.Child is { } child)
        {
            open.Key = string.Equals(child, open.Said, StringComparison.OrdinalIgnoreCase) ? open.Text.ToString() : open.Key;
            open.Child = null;
            return;
        }

        if (depth != open.Depth)
        {
            return;
        }

        _open = null;

        if (ProjectFiles.Name(open.Key) is { } key && !CSharpItemNames.Computed(key) && _named.Add(key))
        {
            _keys.Add((key, open.Line));
        }
    }

    /// <summary>An element being read that gives a key, by the attribute or the element it holds named <paramref name="said"/>.</summary>
    private sealed class Element(string said, int depth, int line)
    {
        public string Said => said;

        public int Depth => depth;

        public int Line => line;

        /// <summary>The key, as written; <see langword="null"/> until it is read.</summary>
        public string? Key { get; set; }

        /// <summary>The element it holds whose text is being read; <see langword="null"/> where none is.</summary>
        public string? Child { get; set; }

        public StringBuilder Text { get; } = new();
    }
}
