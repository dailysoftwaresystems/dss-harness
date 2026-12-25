using System.Buffers;

namespace DssHarness.Core.Hosts;

/// <summary>
/// Which kind of shell an ssh server hands a command line to. It decides how the path to a
/// program has to be spelt, so it is measured once per connection rather than assumed.
/// </summary>
public enum RemoteShell
{
    /// <summary>
    /// A shell that leaves <c>%VAR%</c> alone and accepts forward slashes in a program's path: sh,
    /// bash, zsh, fish and tcsh on any system.
    /// </summary>
    Standard,

    /// <summary>cmd.exe, the default shell of OpenSSH on Windows, which needs backslashes.</summary>
    Cmd,

    /// <summary>
    /// PowerShell, which an OpenSSH server on Windows can be set to hand commands to. It reads a backslash
    /// in a word literally, as <see cref="Cmd"/> does, and writes to standard error in a way of its own.
    /// </summary>
    PowerShell,
}

/// <summary>
/// Builds the one line an ssh server passes to its shell. Nothing is quoted. A token is refused
/// unless every character in it is one that sh, bash, zsh, fish, cmd and PowerShell all read
/// literally, so the shell receives exactly what was built, whichever shell it is. Anything that
/// cannot meet that, a path with a space or a user's arguments, travels on standard input instead.
/// The one line ahead of the command is the harness's own, written in the syntax of the shell
/// measured: the mark it has the shell write first (see <see cref="Marked"/>).
/// </summary>
public static class RemoteCommandLine
{
    /// <summary>
    /// The command line that tells the shells apart: cmd expands <c>%COMSPEC%</c> to its own path, and
    /// every other shell prints it as written - a POSIX shell both words on one line, and PowerShell,
    /// whose echo writes each argument as an object of its own, each on a line of its own.
    /// </summary>
    public const string ShellProbe = "echo %COMSPEC% %COMSPEC%";

    /// <summary>
    /// Letters, digits, and punctuation no supported shell gives a meaning inside a word - save an <c>=</c> that starts one
    /// (<see cref="WhyNotLiteral"/>) or is in the program's (<see cref="WhyNoProgram"/>). The one list of them: what is let
    /// by and what a refusal names (<see cref="Characters"/>) are both read from it.
    /// </summary>
    private const string LiteralCharacters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._-/=:+";

    /// <summary>The backslash a Windows path needs, which cmd and PowerShell read literally and a POSIX shell would consume.</summary>
    private const string WindowsLiteral = "\\";

    private static readonly SearchValues<char> Literal = SearchValues.Create(LiteralCharacters);

    /// <summary>The same, and what a Windows shell alone reads literally (<see cref="WindowsLiteral"/>).</summary>
    private static readonly SearchValues<char> CmdLiteral = SearchValues.Create(LiteralCharacters + WindowsLiteral);

    /// <summary>The punctuation of <see cref="LiteralCharacters"/>, in its order: what a refusal names after letters and digits.</summary>
    private static readonly string LiteralPunctuation = new([.. LiteralCharacters.Where(character => !char.IsAsciiLetterOrDigit(character))]);

    /// <summary>The characters of a shell variable's name.</summary>
    private static readonly SearchValues<char> VariableName = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_");

    /// <summary>Joins <paramref name="tokens"/> into a command line for <paramref name="shell"/>.</summary>
    /// <exception cref="ArgumentException">
    /// A token is empty, or holds a character a shell could reinterpret, or the first is one the shell would not read as
    /// the program to run (<see cref="IsProgram"/>).
    /// </exception>
    public static string Join(IReadOnlyList<string> tokens, RemoteShell shell)
    {
        ArgumentNullException.ThrowIfNull(tokens);

        foreach (var token in tokens)
        {
            if (!IsLiteral(token, shell))
            {
                throw new ArgumentException(
                    $"'{token}' cannot be passed to a remote shell without quoting; it has to travel on standard input.",
                    nameof(tokens));
            }
        }

        if (tokens.Count > 0 && WhyNoProgram(tokens[0], shell) is { } why)
        {
            throw new ArgumentException($"'{tokens[0]}' cannot be the program of a line sent to a remote shell: {why}.", nameof(tokens));
        }

        return string.Join(' ', tokens);
    }

    /// <summary>
    /// Whether <paramref name="shell"/> is one of Windows's own, cmd or PowerShell: one with neither <c>command -v</c>
    /// nor a POSIX <c>ls</c>, on a host whose programs are on its machine PATH.
    /// </summary>
    public static bool IsWindows(RemoteShell shell) => shell is RemoteShell.Cmd or RemoteShell.PowerShell;

    /// <summary>
    /// Whether <paramref name="token"/> can travel in a command line for <paramref name="shell"/> unchanged: no reason
    /// against it (<see cref="WhyNotLiteral"/>). Asked before a path is used rather than after <see cref="Join"/> has thrown,
    /// so that a directory a search would look in, holding a space, is said not looked in instead of stopping the host.
    /// </summary>
    public static bool IsLiteral(string token, RemoteShell shell) => WhyNotLiteral(token, shell) is null;

    /// <summary>
    /// Why <paramref name="token"/> cannot travel in a command line for <paramref name="shell"/> unchanged: it is empty, it
    /// holds a character one of the shells does not read literally - every character must be one each reads so - or it
    /// starts with an <c>=</c>, which zsh reads at a word's start as the path of the program named after it.
    /// <see langword="null"/> where there is no such reason. The one check of a word: <see cref="IsLiteral"/> asks it, and
    /// <see cref="WhyNoProgram"/> starts with it.
    /// </summary>
    public static string? WhyNotLiteral(string token, RemoteShell shell)
    {
        ArgumentNullException.ThrowIfNull(token);

        return token.Length == 0 ? "it is empty"
            : token.AsSpan().ContainsAnyExcept(IsWindows(shell) ? CmdLiteral : Literal)
                ? $"it holds a character other than {Characters(shell)}, which alone a command line sent there carries as they are"
            : token[0] == '=' ? "zsh reads a word that starts with '=' as the path of the program named after it"
            : null;
    }

    /// <summary>
    /// Whether <paramref name="token"/> can travel as the first word of a command line for <paramref name="shell"/>, the
    /// program it runs: no reason against it (<see cref="WhyNoProgram"/>).
    /// </summary>
    public static bool IsProgram(string token, RemoteShell shell) => WhyNoProgram(token, shell) is null;

    /// <summary>
    /// Why <paramref name="token"/> cannot be the first word of a command line for <paramref name="shell"/>, the program it
    /// runs, exactly as it is: a word no such line carries as it is (<see cref="WhyNotLiteral"/>) - one holding a space, a quote
    /// or any other character every shell does not read literally, or starting with an <c>=</c>; for cmd, which ends a
    /// program's name at an <c>=</c>, one holding an <c>=</c>; and for every other shell one a POSIX shell reads as
    /// <c>NAME=value</c>, setting a variable for the command after it - every shell but cmd held to that, as no program is so
    /// named. <see langword="null"/> where there is no such reason. A program at such a path is refused as it is started,
    /// never started by another word, which would start whatever the host finds by it.
    /// </summary>
    public static string? WhyNoProgram(string token, RemoteShell shell)
    {
        if (WhyNotLiteral(token, shell) is { } notLiteral)
        {
            return notLiteral;
        }

        if (shell == RemoteShell.Cmd)
        {
            return token.Contains('=', StringComparison.Ordinal) ? "cmd ends a program's name at an '=' in it" : null;
        }

        return SetsAVariable(token) ? "a POSIX shell reads it as NAME=value, setting a variable for the command after it" : null;
    }

    /// <summary>
    /// The characters a command line for <paramref name="shell"/> carries as they are, as a refusal names them - read from
    /// the one list the check lets by (<see cref="LiteralCharacters"/>, <see cref="WindowsLiteral"/>); in a program's path
    /// (<paramref name="program"/>), without the <c>=</c> no program's word holds on cmd.
    /// </summary>
    /// <param name="shell">The shell the line is handed to.</param>
    /// <param name="program">Whether the characters are a program's path's, which a refusal tells it to move to.</param>
    public static string Characters(RemoteShell shell, bool program = false)
        => $"letters, digits and any of '{(program ? LiteralPunctuation.Replace("=", string.Empty, StringComparison.Ordinal) : LiteralPunctuation)}"
            + $"{(IsWindows(shell) ? WindowsLiteral : string.Empty)}'";

    /// <summary>Whether <paramref name="word"/> is <c>NAME=value</c>: a name - a letter or <c>_</c>, then letters, digits and <c>_</c> - and an <c>=</c>.</summary>
    private static bool SetsAVariable(string word)
    {
        var equals = word.IndexOf('=', StringComparison.Ordinal);

        return equals > 0 && !char.IsAsciiDigit(word[0]) && !word.AsSpan(0, equals).ContainsAnyExcept(VariableName);
    }

    /// <summary>Reads which kind of shell answered <see cref="ShellProbe"/>.</summary>
    public static RemoteShell ReadShellProbe(string output)
    {
        ArgumentNullException.ThrowIfNull(output);

        return output.Contains("%COMSPEC% %COMSPEC%", StringComparison.OrdinalIgnoreCase) ? RemoteShell.Standard
            : output.Contains("%COMSPEC%", StringComparison.OrdinalIgnoreCase) ? RemoteShell.PowerShell
            : RemoteShell.Cmd;
    }

    /// <summary>
    /// <paramref name="commandLine"/> as the line handed to <paramref name="shell"/>, which first writes
    /// <paramref name="mark"/> as a line of its own on standard output and then on standard error.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A shell an ssh server starts can run the account's startup files before the command - bash run by
    /// sshd reads <c>~/.bashrc</c> - and whatever they print arrives first, on the same streams the command
    /// writes. Measured on one consumer's Mac, every command's error carried the lines emsdk's environment
    /// script prints, and an install's failure quoted them in place of the shell's own words. Everything a
    /// stream carries up to the mark is the shell's, and is dropped (see <see cref="MarkedText"/>).
    /// </para>
    /// <para>
    /// The only line built here that is not a list of literal words: each shell's syntax for running one
    /// command after another and writing to standard error differs, and the mark is a word of the harness's
    /// own, written by the harness. The command itself is joined by <see cref="Join"/> as ever. PowerShell has
    /// no redirection of its output to standard error, so it writes there through .NET.
    /// </para>
    /// <para>
    /// The other shells write both marks through <c>sh</c>, whatever the account's own shell is. tcsh and csh have no
    /// redirection of standard output alone to standard error: measured with tcsh 6.24, <c>1&gt;&amp;2</c> wrote the mark
    /// into a file named <c>2</c> in the home directory and left standard error unmarked. And a shell tracing its
    /// commands - <c>set -x</c> in a startup file - writes each one to standard error before it runs it: the trace of an
    /// <c>echo</c> of the mark ends with the mark, as a mark line does, where the trace of <c>sh</c> ends with its quote.
    /// </para>
    /// </remarks>
    public static string Marked(string commandLine, string mark, RemoteShell shell)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandLine);

        if (!IsLiteral(mark, RemoteShell.Standard))
        {
            throw new ArgumentException($"'{mark}' is no word every shell reads literally.", nameof(mark));
        }

        return shell switch
        {
            RemoteShell.Cmd => $"echo {mark}& echo {mark} 1>&2& {commandLine}",
            RemoteShell.PowerShell => $"echo {mark}; [Console]::Error.WriteLine('{mark}'); {commandLine}",
            _ => $"sh -c 'echo {mark}; echo {mark} 1>&2'; {commandLine}",
        };
    }
}
