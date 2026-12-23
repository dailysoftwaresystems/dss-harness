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
/// address, the file whose own it is. An <c>extends</c> of a file a tool this reading knows reads - ESLint's, stylelint's,
/// TypeScript's, Babel's - is one only where that tool reads one, and names what it finds (<see cref="Tooled"/>,
/// <see cref="ConfigExtends"/>): a package by its name among it, which the tree's package roots resolve where it holds the
/// package. A value that is no file's name and no such package's - a schema a <c>mapping</c> names by its name alone - names
/// nothing the tree holds.
/// </summary>
/// <remarks>
/// A file is found by its whole address. Where the document says a web address of its own, a relative reference in it is kept
/// as written, its fragment left out - one text for equal references (<see cref="CodeImportForms.RelativeAddress"/>) - and the
/// linker reads it from that address, which the extract holds once (<see cref="Roots"/>): the address's characters are paid
/// once a document, and each reference costs its own, in memory and in a stored extract alike. A reference written whole is
/// an import of that whole address (<see cref="CodeImportForms.Address"/>); in a document that says no web address of its
/// own, a relative reference is a path beside the file alone.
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

    /// <summary>Whether the file says a web address of its own, which a relative reference is read from.</summary>
    private readonly bool _fromId;

    /// <summary>Each relative reference's text, with no fragment, by that text: the references equal in it share one instance.</summary>
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);

    /// <summary>Reads the references of one file.</summary>
    /// <param name="file">The file's path, relative to the tree's root with forward separators.</param>
    /// <param name="links">What keeps what each names.</param>
    /// <param name="id">What the top of its document gives as its own address; <see langword="null"/> where it gives none.</param>
    public DataReferences(string file, FileLinks links, string? id)
    {
        _links = links;
        Reader = ConfigExtends.ReaderOf(file);
        _id = id is null ? null : Address(id);
        _fromId = _id is not null && IsWeb(_id, out _);
        Roots = _id is null ? [] : [new ExtractAddressRoot(_id, CodeGraphIds.FileName(file)) { Whole = true }];
    }

    /// <summary>
    /// The tool that reads the file's configuration (<see cref="ConfigExtends.ReaderOf"/>), whose places its <c>extends</c> is
    /// read at (<see cref="Tooled"/>); <see cref="ExtendsReader.None"/> where its format alone reads it, wherever it stands
    /// (<see cref="Extended"/>).
    /// </summary>
    public ExtendsReader Reader { get; }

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

    /// <summary>
    /// Adds what the <c>extends</c> <paramref name="written"/>, wherever the file writes it, names, where no tool this reading
    /// knows reads the file (<see cref="Reader"/>): what a reference names (<see cref="Add"/>), the file named with
    /// <paramref name="ending"/> standing in where it leaves that out. None where a tool does, which reads one only at the
    /// places it reads its configuration (<see cref="Tooled"/>).
    /// </summary>
    /// <param name="written">The value of the <c>extends</c>, or an item of its list.</param>
    /// <param name="line">The line it is written on.</param>
    /// <param name="ending">The extension such a file leaves out of what it extends, which its format adds; <see langword="null"/> where it adds none.</param>
    public void Extended(string written, int line, string? ending)
    {
        if (Reader == ExtendsReader.None)
        {
            Add(written, line, ending);
        }
    }

    /// <summary>
    /// Adds what the file's tool finds that its configuration names, <paramref name="named"/> (<see cref="ConfigExtends.Named"/>,
    /// <see cref="ConfigExtends.Extended"/>): each target the tool tries an import standing in for the one before, a path's
    /// from this file's directory, a package's an address the tree's package roots resolve, and an absolute path's the
    /// machine's, read by the link where the tree stands (<see cref="CodeImportForms.Machine"/>) - each making none of the
    /// configuration's names visible, as every import of what a tool's configuration names (<see cref="ExtendsRun.Import"/>).
    /// </summary>
    /// <param name="named">What each names, with the line it is written on.</param>
    public void Tooled(IEnumerable<(ExtendsRun Run, int Line)> named)
    {
        ArgumentNullException.ThrowIfNull(named);

        foreach (var (run, line) in named)
        {
            Import(run, line);
        }
    }

    /// <summary>Imports each target <paramref name="run"/> tries, each standing in for the one before, from the line <paramref name="line"/>.</summary>
    private void Import(ExtendsRun run, int line)
    {
        var first = true;

        foreach (var (target, through) in run.Tried)
        {
            // A path the tool reads is the machine's, no URI: no escape or query of it read.
            var named = run.Form != CodeImportForms.Relative ? target : FileAddress.OfPath(target) is { Rooted: false, Folder: false } path ? path.Names : null;

            if (named is not null && _links.Import(ExtendsRun.Import(run.Form, named, line, through, fallback: !first)))
            {
                first = false;
            }
        }
    }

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

        // Read from the file's own address by the linker, which holds that address once: the reference as written, its fragment
        // left out - as Uri reads a relative one, which alone says whether it is one.
        if (_fromId && written.Trim().Split('#', 2)[0] is var reference && Uri.TryCreate(reference, UriKind.Relative, out _))
        {
            _links.Import(new ExtractImport(CodeImportForms.RelativeAddress, Text(reference), line) { Fallback = beside });
        }
    }

    /// <summary><paramref name="reference"/>'s text, the one instance of it: kept for every reference equal in it.</summary>
    /// <param name="reference">The reference's text, with no fragment.</param>
    private string Text(string reference) => _texts.TryGetValue(reference, out var text) ? text : _texts[reference] = reference;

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
