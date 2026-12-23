namespace DssHarness.Core.Text;

/// <summary>
/// A word quoted for a POSIX shell as it stands: in single quotes, each single quote of its own written <c>'\''</c> - the
/// quote closed, an escaped quote, the quote opened again - so the shell reads it back as the one word it is, whatever it
/// holds. The one owner of that rule, which the command git hands a shell for a filter spells the file it writes down
/// each file the filter ended well on with (<c>GitClient.NotRequired</c>).
/// </summary>
internal static class PosixQuoting
{
    /// <summary><paramref name="word"/> quoted for a POSIX shell as it stands.</summary>
    /// <param name="word">The word.</param>
    public static string Quoted(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        return "'" + word.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
    }
}
