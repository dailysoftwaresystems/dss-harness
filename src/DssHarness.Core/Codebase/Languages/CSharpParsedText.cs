using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The text of a file a bind parses, held only until its tree is made: the tree's own nodes hold every character of it
/// (<see cref="SyntaxNode.ToFullString"/>), so whoever asks for it after is given it from them, and it goes again with who asked. A tree
/// keeps the text it is parsed from for as long as it stands, and every tree of a bind stands until the bind ends, though each file's text is
/// asked for only as its heads are read and as the file is bound. Where its lines begin, once asked, is kept: the compiler asks it of a tree
/// it places a call in.
/// </summary>
internal sealed class CSharpParsedText : SourceText
{
    private readonly int _length;

    /// <summary>The text, while whoever asked for it last still holds it.</summary>
    private readonly WeakReference<string> _asked;

    /// <summary>The text while it is parsed; null once <see cref="_tree"/> holds it.</summary>
    private string? _parsing;
    private SyntaxTree? _tree;

    private CSharpParsedText(string text) => (_length, _asked, _parsing) = (text.Length, new WeakReference<string>(text), text);

    /// <summary>The tree of <paramref name="text"/>, parsed under <paramref name="options"/>, which holds the text by its nodes alone.</summary>
    /// <param name="text">The file's text.</param>
    /// <param name="options">What its build parses it with.</param>
    /// <param name="path">The file's full path.</param>
    public static SyntaxTree Parse(string text, CSharpParseOptions options, string path)
    {
        var parsed = new CSharpParsedText(text);
        var tree = CSharpSyntaxTree.ParseText(parsed, options, path);
        parsed._tree = tree;
        Volatile.Write(ref parsed._parsing, null);
        return tree;
    }

    /// <inheritdoc/>
    public override Encoding? Encoding => null;

    /// <inheritdoc/>
    public override int Length => _length;

    /// <inheritdoc/>
    public override char this[int position] => Whole()[position];

    /// <inheritdoc/>
    public override void CopyTo(int sourceIndex, char[] destination, int destinationIndex, int count) => Whole().CopyTo(sourceIndex, destination, destinationIndex, count);

    /// <inheritdoc/>
    public override string ToString(TextSpan span)
        => span.Start == 0 && span.Length == _length ? Whole() : Whole().Substring(span.Start, span.Length);

    private string Whole()
    {
        if (Volatile.Read(ref _parsing) is { } parsing)
        {
            return parsing;
        }

        if (!_asked.TryGetTarget(out var whole))
        {
            whole = _tree!.GetRoot().ToFullString();
            _asked.SetTarget(whole);
        }

        return whole;
    }
}
