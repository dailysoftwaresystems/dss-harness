namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A text read with its comments blanked as strip-json-comments 3.1.1 blanks them (<c>index.js</c>, its <c>whitespace</c> left
/// on, as @eslint/eslintrc 3.3.1's <c>loadLegacyConfigFile</c> calls it before js-yaml reads ESLint's <c>.eslintrc</c>): a
/// <c>//</c> to the end of its line and a <c>/*</c> to the <c>*/</c> that closes it - or to the text's end - each character of
/// them that is no white space, as JavaScript's <c>\s</c> says it, a space, so every character keeps its place and every line
/// its number; none inside a string, which only a <c>"</c> no odd run of backslashes stands before opens and closes - a
/// <c>'</c> is no string's to it. Read a character at a time as it is asked for, one ahead, so the whole text is never held.
/// </summary>
/// <param name="text">The text.</param>
internal sealed class JsonCommentsBlanked(TextReader text) : TextReader
{
    /// <summary>No character decided yet.</summary>
    private const int Undecided = -2;

    /// <summary>The next character given, decided already; <see cref="Undecided"/> where none is.</summary>
    private int _next = Undecided;

    /// <summary>The one after it, decided with it - a pair of a comment's marks; <see cref="Undecided"/> where none is.</summary>
    private int _after = Undecided;

    /// <summary>Whether a string is open.</summary>
    private bool _string;

    /// <summary>The comment open.</summary>
    private Comment _comment;

    /// <summary>How many backslashes stand right before the next character of the text.</summary>
    private long _backslashes;

    /// <summary>A comment, of a line or a block.</summary>
    private enum Comment
    {
        None,
        Line,
        Block,
    }

    /// <inheritdoc/>
    public override int Peek()
    {
        if (_next == Undecided)
        {
            Decide();
        }

        return _next;
    }

    /// <inheritdoc/>
    public override int Read()
    {
        var read = Peek();

        if (read >= 0)
        {
            (_next, _after) = (_after, Undecided);
        }

        return read;
    }

    /// <summary>
    /// Whether <paramref name="character"/> is white space to JavaScript's <c>\s</c>, which strip-json-comments keeps: a tab, a
    /// line's end, a vertical tab, a form feed, a space, a no-break space, U+1680, U+2000 to U+200A, the line and paragraph
    /// separators, U+202F, U+205F, U+3000 and the byte order mark.
    /// </summary>
    /// <param name="character">The character.</param>
    internal static bool IsWhiteSpace(char character)
        => character is '\t' or '\n' or '\v' or '\f' or '\r' or ' ' or '\u00a0' or '\u1680' or (>= '\u2000' and <= '\u200a')
            or '\u2028' or '\u2029' or '\u202f' or '\u205f' or '\u3000' or '\ufeff';

    /// <summary>Decides the next character, and the one after it where the two are a comment's marks.</summary>
    private void Decide()
    {
        var read = text.Read();

        if (read < 0)
        {
            _next = -1;
            return;
        }

        var character = (char)read;
        var ahead = text.Peek();

        // A quote outside a comment opens or closes a string unless an odd run of backslashes escapes it (isEscaped).
        if (_comment == Comment.None && character == '"' && _backslashes % 2 == 0)
        {
            _string = !_string;
        }

        _backslashes = character == '\\' ? _backslashes + 1 : 0;

        if (_string)
        {
            _next = character;
        }
        else if (_comment == Comment.None && character == '/' && ahead is '/' or '*')
        {
            text.Read();
            _comment = ahead == '/' ? Comment.Line : Comment.Block;
            (_next, _after) = (' ', ' ');
        }
        else if (_comment == Comment.Line && character == '\n')
        {
            // A line's \r before it is white space, kept as the comment's; its \n ends the comment and is the text's.
            _comment = Comment.None;
            _next = '\n';
        }
        else if (_comment == Comment.Block && character == '*' && ahead == '/')
        {
            text.Read();
            _comment = Comment.None;
            (_next, _after) = (' ', ' ');
        }
        else
        {
            _next = _comment == Comment.None || IsWhiteSpace(character) ? character : ' ';
        }
    }
}
