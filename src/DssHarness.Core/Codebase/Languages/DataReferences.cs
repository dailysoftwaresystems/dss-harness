using System.Buffers;
using System.Diagnostics.CodeAnalysis;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>Where a value of a data file stands, as far as that says whether a string there is a reference.</summary>
internal enum DataReferencePlace
{
    /// <summary>Anywhere a string is a value alone.</summary>
    Elsewhere,

    /// <summary>In an OpenAPI <c>discriminator</c>, whose <c>mapping</c> refers to others.</summary>
    Discriminator,

    /// <summary>In a discriminator's <c>mapping</c>, each member of which is a reference.</summary>
    Mapping,

    /// <summary>A member that is a reference, or a list of them.</summary>
    Reference,
}

/// <summary>
/// The references to other files a data file's members make whatever it is for, in JSON and in YAML alike, each told by
/// its member's name: a JSON Schema's and an OpenAPI document's (<c>$ref</c>, <c>$dynamicRef</c>, <c>externalValue</c>,
/// <c>operationRef</c>, a discriminator's <c>mapping</c>), the schema a file says it is written by (<c>$schema</c>), and
/// the files one is made from (<c>extends</c>, <c>$include</c>). One names the file beside this one; where its document
/// says its own address (<c>$id</c>), also the one whose address it is from there, as JSON Schema reads it; and an
/// address, the file whose own it is. A value that is no file's name - a package an <c>extends</c> names, a schema a
/// <c>mapping</c> names by its name alone - names nothing the tree holds.
/// </summary>
/// <remarks>
/// A file is found by its whole address, so an import of one holds it whole. Where the document says a web address of its
/// own, that costs each relative reference in it as many characters as that address has up to its last separator, besides
/// the reference's own: in memory once for each different reference, its fragment left out, since equal ones are read once
/// and share one text, and in a stored extract once for each reference, however many are equal. Addresses that differ
/// share nothing, however alike they begin. A reference in any other document costs its own characters alone.
/// </remarks>
internal sealed class DataReferences
{
    /// <summary>The members whose strings are references.</summary>
    private static readonly HashSet<string> Names = new(StringComparer.Ordinal)
    {
        "$ref", "$dynamicRef", "$schema", "$include", "externalValue", "operationRef", Extends,
    };

    /// <summary>The characters a URI's scheme is written with.</summary>
    private static readonly SearchValues<char> Scheme = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+-.");

    /// <summary>The member that names the files a configuration is made from.</summary>
    public const string Extends = "extends";

    /// <summary>The member a schema says its own address by.</summary>
    public const string Id = "$id";

    private readonly FileLinks _links;

    /// <summary>The address the file says is its own; <see langword="null"/> where it says none.</summary>
    private readonly string? _id;

    /// <summary>That address, where a relative one is read from it.</summary>
    private readonly Uri? _from;

    /// <summary>The address each relative reference read so far is there, by its text with no fragment; <see langword="null"/> where it is none, or the file's own.</summary>
    private readonly Dictionary<string, string?> _resolved = new(StringComparer.Ordinal);

    /// <summary>Reads the references of one file.</summary>
    /// <param name="file">The file's path, relative to the tree's root with forward separators.</param>
    /// <param name="links">What keeps what each names.</param>
    /// <param name="id">What the top of its document gives as its own address; <see langword="null"/> where it gives none.</param>
    public DataReferences(string file, FileLinks links, string? id)
    {
        _links = links;
        _id = id is null ? null : Address(id);
        _from = _id is not null && IsWeb(_id, out var from) ? from : null;
        Roots = _id is null ? [] : [new ExtractAddressRoot(_id, CodeGraphIds.FileName(file)) { Whole = true }];
    }

    /// <summary>The address the file says is its own, as the one file of it; none where it says none.</summary>
    public IReadOnlyList<ExtractAddressRoot> Roots { get; }

    /// <summary>Where the value of the member <paramref name="name"/> stands - an item of a list, where that is null - in what stands at <paramref name="around"/>.</summary>
    /// <param name="name">The member's name; <see langword="null"/> for an item.</param>
    /// <param name="around">Where the object or the list that holds it stands.</param>
    public static DataReferencePlace At(string? name, DataReferencePlace around)
        => name is null ? (around == DataReferencePlace.Reference ? around : DataReferencePlace.Elsewhere)
            : around == DataReferencePlace.Mapping || Names.Contains(name) ? DataReferencePlace.Reference
            : around == DataReferencePlace.Discriminator && name == "mapping" ? DataReferencePlace.Mapping
            : name == "discriminator" ? DataReferencePlace.Discriminator
            : DataReferencePlace.Elsewhere;

    /// <summary>Adds what the reference <paramref name="written"/> names.</summary>
    /// <param name="written">The reference.</param>
    /// <param name="line">The line it is written on.</param>
    /// <param name="ending">The extension it may leave out, which the file named with it stands in for; <see langword="null"/> where it leaves none.</param>
    public void Add(string written, int line, string? ending = null)
    {
        if (FileAddress.Of(written) is not { } address)
        {
            if (Address(written) is { } there && there != _id)
            {
                _links.Import(new ExtractImport(CodeImportForms.Address, there, line));
            }

            return;
        }

        var beside = _links.Add(address, line);

        if (beside && ending is not null && !address.Names.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
        {
            _links.Import(new ExtractImport(CodeImportForms.Relative, address.Names + ending, line) { Fallback = true });
        }

        if (Resolved(written) is { } resolved)
        {
            _links.Import(new ExtractImport(CodeImportForms.Address, resolved, line) { Fallback = beside });
        }
    }

    /// <summary>
    /// The address the relative reference <paramref name="written"/> is from the file's own, each different one read once;
    /// <see langword="null"/> where no reference is read from that, or it is the file's own.
    /// </summary>
    private string? Resolved(string written)
    {
        if (_from is null)
        {
            return null;
        }

        var reference = written.Trim().Split('#', 2)[0];

        if (!_resolved.TryGetValue(reference, out var resolved))
        {
            // Read as relative alone: where a path of the machine begins with a separator, one that does could otherwise
            // be read as that path, an address of its own, and not from the file's.
            resolved = Uri.TryCreate(reference, UriKind.Relative, out var relative) && Uri.TryCreate(_from, relative, out var to) ? Address(to.AbsoluteUri) : null;
            _resolved[reference] = resolved = resolved == _id ? null : resolved;
        }

        return resolved;
    }

    /// <summary>
    /// <paramref name="written"/> as the address of a file, one way however it is written, with no fragment;
    /// <see langword="null"/> where it begins with no scheme - a letter alone before its colon is a drive.
    /// </summary>
    private static string? Address(string written)
    {
        var address = written.Trim().Split('#', 2)[0];
        var colon = address.IndexOf(':', StringComparison.Ordinal);

        return colon < 2 || !char.IsAsciiLetter(address[0]) || address.AsSpan(0, colon).ContainsAnyExcept(Scheme) ? null
            : ExtractText.Whole(IsWeb(address, out var uri) ? uri.AbsoluteUri : address);
    }

    /// <summary>Whether <paramref name="address"/> is a web address, which a relative one is read from.</summary>
    private static bool IsWeb(string address, [NotNullWhen(true)] out Uri? uri)
        => Uri.TryCreate(address, UriKind.Absolute, out uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
