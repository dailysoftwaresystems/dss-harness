namespace DssHarness.Core.Processes;

/// <summary>
/// The grammar by which a program reads a word as a place on a machine named by its host (<see cref="ProgramRow.Hosted"/>),
/// by its docs and its sources.
/// </summary>
internal enum HostForm
{
    /// <summary>
    /// scp's: each operand, by OpenSSH's own reading - <c>scp://[user@]host[:port][/path]</c>, the scheme spelt so; else
    /// <c>[user@]host:[path]</c>, a <c>:</c> before any <c>/</c>, a host in brackets read to its <c>]</c>, a leading
    /// <c>:</c> a file name's, and on Windows a second character <c>:</c> a drive's (<c>x:</c>, <c>/x:</c>).
    /// </summary>
    Scp,

    /// <summary>sftp's: its destination, its first operand - as scp reads one, by <c>sftp://</c>, or else a host alone; its second a local path.</summary>
    Sftp,

    /// <summary>
    /// rsync's: each operand, by its own reading - <c>rsync://[user@]host[:port]/module/path</c>, the scheme in any case,
    /// and <c>[user@]host::module/path</c>, an rsync daemon's; <c>[user@]host:path</c>, a remote shell's - a host ending at
    /// its first <c>:</c> or <c>/</c>, a <c>/</c> first a local path's, a host in brackets read to its <c>]</c>; a source
    /// after the first spelt <c>:path</c> on the first one's host; and <c>--files-from</c>'s value so, a <c>:</c> alone
    /// before it the transfer's other end.
    /// </summary>
    Rsync,

    /// <summary>
    /// git's: each operand that is one of git's remote addresses, as its <c>connect.c</c> and <c>transport.c</c> read them -
    /// <c>ssh://</c>, <c>git+ssh://</c> and <c>ssh+git://</c> (<c>[user@]host[:port]/path</c>, decoded, a <c>/~</c> before
    /// the path a home's) and <c>git://</c>, a place git's daemon serves - each a host in brackets, at its start or after
    /// its first <c>@[</c> anywhere, read to its <c>]</c>, as <c>connect.c</c>'s <c>host_end</c> reads one, its port as its
    /// <c>get_host_and_port</c> does and, by ssh, its <c>get_port</c> over the host, a port in the brackets ssh's - and
    /// <c>http(s)://</c> and <c>ftp(s)://</c>, one a web server serves, whose host is its authority's as the web client reads
    /// it, brackets only at its start; else the scp-like <c>[user@]host:path</c>, as git's
    /// <c>url_is_local_not_ssh</c> and <c>host_end</c> read it, its host and port as ssh's URL's
    /// (<see cref="HostedOperands.GitAddressOf"/>) - a path where it
    /// holds no <c>:</c> or a <c>/</c> comes before its first, on Windows where it starts with a drive's name. A
    /// <c>file://</c> address, a remote helper's
    /// <c>&lt;transport&gt;::&lt;address&gt;</c> and any other scheme name no host this reading tells. A revision's or a
    /// refspec's <c>a:b</c> read so names no place here either, for git reads none of them as a file.
    /// </summary>
    Git,
}

/// <summary>
/// How a program reads its words that name a place on a machine by its host (<see cref="ProgramRow.Hosted"/>): its grammar,
/// and its options whose value it reads so. Which of its words are operands its row's reading of its options tells
/// (<see cref="ProgramTable.Operands"/>).
/// </summary>
/// <param name="Form">The grammar of its hosted words.</param>
/// <param name="Values">Its options whose value it reads by the same grammar (rsync's <c>--files-from</c>); none where it has none.</param>
internal sealed record HostedReading(HostForm Form, IReadOnlyList<string>? Values = null)
{
    /// <summary>Its options whose value it reads by the same grammar.</summary>
    public IReadOnlyList<string> Values { get; } = Values ?? [];
}

/// <summary>
/// A word a program reads as a place on a machine named by its host (<see cref="HostedOperands.Of"/>).
/// </summary>
/// <param name="Index">The word's index among the program's name and its words.</param>
/// <param name="User">The user it logs in as, where it names one.</param>
/// <param name="Host">The host, as the program connects to it: brackets taken off.</param>
/// <param name="Path">
/// Its path on that machine, as the program hands it over: one that is no whole path read under the home of the account it
/// logs in as, empty that home; a place a server there serves and the path in it where <paramref name="Served"/> says one.
/// </param>
/// <param name="Served">
/// What it names where it names a place a server there serves, whose directory the server's configuration gives - an rsync
/// daemon's module (<see cref="HostedOperands.RsyncModule"/>), a repository git's daemon or a web server serves
/// (<see cref="HostedOperands.GitDaemonRepository"/>, <see cref="HostedOperands.WebRepository"/>) - said: the place, its
/// server and whose configuration gives its directory. None where it names a path on that machine.
/// </param>
/// <remarks>Whether its host is this machine is told by this machine's own names and addresses (<see cref="Platform.MachineNames.Tell(string)"/>).</remarks>
internal readonly record struct HostedWord(int Index, string? User, string Host, string Path, string? Served);

/// <summary>
/// An address as git reads one (<see cref="HostedOperands.GitAddressOf"/>): the one reading of a git address, which a
/// program's words (<see cref="HostForm.Git"/>), the transport a configuration's address is reached by, whether a push goes
/// over ssh, and the repository on a forge a remote names are each read by.
/// </summary>
/// <param name="Transport">
/// The transport git reaches it by, as its <c>transport.c</c> picks one: a remote helper's name before a <c>::</c>, which
/// git runs as <c>git-remote-&lt;name&gt;</c> (<c>ext</c> and <c>fd</c> among them); else the scheme before a <c>://</c>,
/// <c>ssh</c> for each of ssh's spellings; else <c>ssh</c> for the scp-like form; else <c>file</c>, a path on the machine
/// git runs on.
/// </param>
/// <param name="Url">Whether it is written as a URL, a scheme and <c>://</c> before the rest: not the scp-like form.</param>
/// <param name="Hosted">
/// The place it names on a machine by its host, its index 0: its user, its host, its path, and what a server there serves
/// where it names that (<see cref="HostedWord"/>); null where it names none - a path, a <c>file://</c> address, a
/// remote helper's, any other scheme.
/// </param>
/// <param name="Port">
/// The port it names, as written: where git reaches it itself, the one git's <c>connect.c</c> reads after its host or, by
/// ssh, in it (<c>HostedOperands.GitHostAndPort</c>); a web address's after its host; null where it names none.
/// </param>
internal sealed record GitAddress(string Transport, bool Url, HostedWord? Hosted, string? Port)
{
    /// <summary>
    /// Whether <see cref="Port"/> is one its transport reads as a port - the one reading of that, following from its
    /// transport and its port alone, so no address holds another answer: where git reaches it itself
    /// (<see cref="ReachedByGit"/>), always, for a port git's <c>connect.c</c> does not read as a number is none, left in
    /// its host (<c>HostedOperands.GitHostAndPort</c>); any other's where digits alone follow its <c>:</c>, as a web
    /// client reads one; and where it names none.
    /// </summary>
    public bool PortRead => ReachedByGit(Transport) || (Port ?? string.Empty).All(char.IsAsciiDigit);

    /// <summary>
    /// Whether git reaches an address of <paramref name="transport"/> itself, by its <c>connect.c</c> - ssh and its own
    /// daemon's - reading its host and port as that does: the one test of it, its URL's reading's
    /// (<c>HostedOperands.GitUri</c>) and its port's (<see cref="PortRead"/>).
    /// </summary>
    /// <param name="transport">The transport (<see cref="Transport"/>).</param>
    public static bool ReachedByGit(string transport) => transport is "ssh" or "git";
}

/// <summary>
/// The words of a program that its own grammar reads as a place on a machine named by its host, by its row
/// (<see cref="ProgramRow.Hosted"/>): a place on another machine, read there, which runs nothing here and names no place
/// here; one whose host is this machine (<see cref="Platform.MachineNames.Tell(string)"/>), which names the place its path
/// does here.
/// </summary>
internal static class HostedOperands
{
    /// <summary>What an rsync daemon's module there names (<see cref="HostedWord.Served"/>).</summary>
    internal const string RsyncModule = "a module of an rsync daemon there, whose directory the daemon's configuration gives";

    /// <summary>What a <c>git://</c> address names (<see cref="HostedWord.Served"/>).</summary>
    internal const string GitDaemonRepository = "a repository git's daemon serves there, whose directory the daemon's configuration gives";

    /// <summary>What an <c>http(s)://</c> or <c>ftp(s)://</c> address git reads names (<see cref="HostedWord.Served"/>).</summary>
    internal const string WebRepository = "a repository a web server serves there, whose directory the server's configuration gives";

    /// <summary>
    /// Every word of <paramref name="words"/> - a program's name and its words - that the program <paramref name="row"/>
    /// holds reads as a place on a machine named by its host, by its row's grammar (<see cref="HostForm"/>), each once:
    /// among its operands - the words that are none of its options, nor an option's value - and its options' values that
    /// it reads so (<see cref="HostedReading.Values"/>) - by the row's own reading of its options, the table's
    /// (<see cref="ProgramTable.Operands"/>): which take the next word as their value, and where its options end
    /// (<see cref="ProgramRow.EndsOptions"/>). None where its row reads none. Each word looked at a fixed number of times:
    /// linear in the words.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="words">The program's name and its words.</param>
    /// <param name="windows">Whether the program runs on Windows, where a word's second character <c>:</c> is a drive's.</param>
    internal static IReadOnlyList<HostedWord> Of(ProgramRow row, IReadOnlyList<string> words, bool windows)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(words);

        if (row.Hosted is not { } reading)
        {
            return [];
        }

        var (operands, values) = ProgramTable.Operands(row, reading.Values, words);

        return reading.Form switch
        {
            HostForm.Scp => [.. operands.Select(at => UriOf(at, words[at], "scp") ?? Colon(at, words[at], windows)).OfType<HostedWord>()],
            HostForm.Sftp => operands.Count == 0 ? [] : [UriOf(operands[0], words[operands[0]], "sftp") ?? Colon(operands[0], words[operands[0]], windows) ?? Alone(operands[0], words[operands[0]])],
            HostForm.Git => [.. operands.Select(at => Git(at, words[at], windows)).OfType<HostedWord>()],
            _ => Rsync(operands.Select(at => (at, words[at])).ToList(), values, windows),
        };
    }

    /// <summary>
    /// <paramref name="word"/> as OpenSSH reads a URI of <paramref name="scheme"/> (<c>scp://[user@]host[:port][/path]</c>):
    /// the scheme spelt so; its user up to its first <c>@</c>, anything after a <c>;</c> in it set aside; its host in
    /// brackets to its <c>]</c>, or else to its first <c>:</c> or <c>/</c>; its port; its path after the <c>/</c> that
    /// follows them, that <c>/</c> dropped, so <c>//abs</c> is <c>/abs</c>; user and path decoded, a <c>+</c> a blank. Null
    /// where it is no such URI.
    /// </summary>
    private static HostedWord? UriOf(int index, string word, string scheme)
    {
        var prefix = scheme + "://";

        if (!word.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var rest = word[prefix.Length..];
        string? user = null;

        if (rest.IndexOf('@', StringComparison.Ordinal) is var at and >= 0)
        {
            user = Decoded(rest[..at].Split(';')[0]);
            rest = rest[(at + 1)..];
        }

        var hostEnd = rest.StartsWith('[') && rest.IndexOf(']', StringComparison.Ordinal) is var close and >= 0 ? close + 1 : rest.AsSpan().IndexOfAny(':', '/') is var end and >= 0 ? end : rest.Length;
        var host = Bare(rest[..hostEnd]);
        var after = rest[hostEnd..];

        if (after.StartsWith(':'))
        {
            var slash = after.IndexOf('/', StringComparison.Ordinal);
            after = slash < 0 ? string.Empty : after[slash..];
        }

        return new HostedWord(index, string.IsNullOrEmpty(user) ? null : user, host, after.Length > 1 ? Decoded(after[1..]) : string.Empty, Served: null);
    }

    /// <summary>
    /// <paramref name="word"/> as OpenSSH's <c>colon()</c> reads a <c>[user@]host:[path]</c>: a leading <c>:</c> a file
    /// name's; on Windows a second character <c>:</c> a drive's; else its first <c>:</c> - after a host in brackets, the
    /// <c>:</c> after its <c>]</c> - before any <c>/</c>, its user up to the last <c>@</c> before it. Null where it is a local path.
    /// </summary>
    private static HostedWord? Colon(int index, string word, bool windows)
    {
        if (word.Length == 0 || word[0] == ':' || (windows && word.Length > 1 && word[1] == ':'))
        {
            return null;
        }

        var bracketed = word[0] == '[';

        for (var at = 0; at < word.Length; at++)
        {
            Work.Step();

            var character = word[at];

            if (character == '@' && at + 1 < word.Length && word[at + 1] == '[')
            {
                bracketed = true;
            }

            if (character == ']' && bracketed && at + 1 < word.Length && word[at + 1] == ':')
            {
                return Split(index, word, at + 1, word[(at + 2)..]);
            }

            if (character == ':' && !bracketed)
            {
                return Split(index, word, at, word[(at + 1)..]);
            }

            if (character == '/')
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// <paramref name="word"/> as git reads a remote address (<see cref="HostForm.Git"/>, <see cref="GitAddressOf"/>):
    /// the place it names on a machine by its host; null where it names none.
    /// </summary>
    private static HostedWord? Git(int index, string word, bool windows)
        => GitAddressOf(word, windows).Hosted is { } hosted ? hosted with { Index = index } : null;

    /// <summary>
    /// <paramref name="word"/> as git reads a remote address, as its <c>connect.c</c> and <c>transport.c</c> read one: the
    /// scheme its first letters, digits, <c>+</c>, <c>-</c> and <c>.</c> spell before a <c>::</c> a remote helper's, no host
    /// here; before a <c>://</c>, ssh's, git's daemon's or a web server's as the scheme says (<see cref="GitUri"/>), any
    /// other naming no host; else, as git's <c>url_is_local_not_ssh</c> reads one, a path where it holds no <c>:</c>,
    /// where a <c>/</c> comes before its first, or on Windows where it starts with a drive's name (<see cref="Drive"/>) -
    /// whatever follows it: git there reads one whose rest Windows cannot hold as ssh's only while <c>core.protectNTFS</c>
    /// is on, and a path is the side that never takes a place on this machine for another's - and else the scp-like form,
    /// ssh's, its host and path as git reads them (<see cref="ScpLike"/>). The one reading of a git address: a program's
    /// words, a configuration's address and a remote's are each read by it.
    /// </summary>
    /// <param name="word">The address, as git is handed it.</param>
    /// <param name="windows">Whether git runs on Windows, where an address that starts with a drive's name is a path.</param>
    internal static GitAddress GitAddressOf(string word, bool windows)
    {
        ArgumentNullException.ThrowIfNull(word);

        var scheme = 0;

        while (scheme < word.Length && (char.IsAsciiLetterOrDigit(word[scheme]) || (scheme > 0 && word[scheme] is '+' or '-' or '.')))
        {
            scheme++;
        }

        if (scheme > 0 && word.AsSpan(scheme).StartsWith("::", StringComparison.Ordinal))
        {
            return new GitAddress(word[..scheme], Url: false, Hosted: null, Port: null);
        }

        if (scheme > 0 && word.AsSpan(scheme).StartsWith("://", StringComparison.Ordinal))
        {
            var named = word[..scheme];
            var rest = word[(scheme + 3)..];

            return named switch
            {
                "ssh" or "git+ssh" or "ssh+git" => GitUri("ssh", rest, null),
                "git" => GitUri(named, rest, GitDaemonRepository),
                "http" or "https" or "ftp" or "ftps" => GitUri(named, rest, WebRepository),
                _ => new GitAddress(named, Url: true, Hosted: null, Port: null),
            };
        }

        var colon = word.IndexOf(':', StringComparison.Ordinal);
        var slash = word.IndexOf('/', StringComparison.Ordinal);

        if (colon < 0 || (slash >= 0 && slash < colon) || (windows && Drive(word)))
        {
            return new GitAddress("file", Url: false, Hosted: null, Port: null);
        }

        var hosted = ScpLike(word, out var port);

        return new GitAddress("ssh", Url: false, hosted, port);
    }

    /// <summary>
    /// <paramref name="word"/>, an scp-like address, as git reads its host and path (<c>connect.c</c>'s
    /// <c>parse_connect_url</c> and <c>host_end</c>): its host and what follows it to a <c>:</c> - past a host in brackets,
    /// at its start or after its first <c>@[</c>, to its <c>]</c>, else its first - read as git's ssh reads a host and its
    /// port (<see cref="GitHostAndPort"/>), its user up to the host's last <c>@</c>, as ssh reads one; its path after that
    /// <c>:</c>, its first character dropped where a <c>~</c> is its second, as git drops it. Null where no <c>:</c> follows
    /// a host in brackets, which git refuses as naming no path.
    /// </summary>
    /// <param name="word">The address, as git is handed it.</param>
    /// <param name="port">The port git's ssh reads in its host; none where it reads none.</param>
    private static HostedWord? ScpLike(string word, out string? port)
    {
        var (_, closing) = Bracketed(word);
        var separator = word.IndexOf(':', closing < 0 ? 0 : closing + 1);

        if (separator < 0)
        {
            port = null;
            return null;
        }

        (var named, port) = GitHostAndPort(word[..separator], ssh: true);
        var at = named.LastIndexOf('@');
        var path = word[(separator + 1)..];

        return new HostedWord(0, at > 0 ? named[..at] : null, named[(at + 1)..], path.Length > 1 && path[1] == '~' ? path[1..] : path, Served: null);
    }

    /// <summary>
    /// <paramref name="authority"/> - a git address's user, host and port, before its path, where git reaches it itself, by
    /// ssh or its daemon - as git's <c>connect.c</c> reads it: <c>get_host_and_port</c>'s host - one in brackets as
    /// <c>host_end</c> finds it (<see cref="Bracketed"/>), the brackets and what follows them taken off, else the whole -
    /// and its port, what follows the first <c>:</c> past the <c>]</c>, or of the whole where none opens it, where
    /// <c>strtol</c> reads all of it as a number from 0 to 65535 (<see cref="GitPort"/>), the host cut at that <c>:</c>, or
    /// at one nothing follows; then, for ssh alone (<paramref name="ssh"/>), where it reads none there, <c>get_port</c>'s over
    /// that host - its first <c>:</c> and a whole such number after it, the host cut there - so a port written in the
    /// brackets (<c>[localhost:22]</c>) is ssh's port, never a part of its host, while git's daemon keeps it in its host and
    /// an IPv6 address (<c>::1:22</c>) reads none at its first <c>:</c> and stays whole. The one reading of git's host and
    /// port, its URLs' (<see cref="GitUri"/>) and its scp-like form's (<see cref="ScpLike"/>) alike. Each character looked
    /// at a fixed number of times.
    /// </summary>
    /// <param name="authority">What precedes the address's path, its user and host and any port, as git is handed it.</param>
    /// <param name="ssh">Whether git reaches it by ssh, whose <c>get_port</c> reads a port its host holds.</param>
    private static (string Named, string? Port) GitHostAndPort(string authority, bool ssh)
    {
        var (opening, closing) = Bracketed(authority);
        var named = closing < 0 ? authority : string.Concat(authority.AsSpan(0, opening), authority.AsSpan(opening + 1, closing - opening - 1));
        var from = closing < 0 ? 0 : closing + 1;
        var colon = authority.IndexOf(':', from);
        var port = colon < 0 ? null : GitPort(authority[(colon + 1)..]);

        if (closing < 0 && colon >= 0 && (port is not null || colon == authority.Length - 1))
        {
            named = authority[..colon];
        }

        if (port is null && ssh && named.IndexOf(':', StringComparison.Ordinal) is var first and >= 0 && GitPort(named[(first + 1)..]) is { } held)
        {
            (named, port) = (named[..first], held);
        }

        return (named, port);
    }

    /// <summary>
    /// The host in brackets of <paramref name="text"/> - a git address's host and what follows it - as git's
    /// <c>connect.c</c> <c>host_end</c> finds one: after the first <c>@[</c> anywhere in it, else at its start, to the
    /// <c>]</c> after it; the indexes of that <c>[</c> and that <c>]</c>, or none where it holds no such host, a <c>[</c> no
    /// <c>]</c> closes read as git reads it, whole. The one reading of a bracketed host, for git's URLs, its scp-like form
    /// and a path it opens here (<c>GitLocalPlace</c>) alike.
    /// </summary>
    internal static (int Opening, int Closing) Bracketed(string text)
    {
        var opening = text.IndexOf("@[", StringComparison.Ordinal) is var after and >= 0 ? after + 1 : text.StartsWith('[') ? 0 : -1;
        var closing = opening < 0 ? -1 : text.IndexOf(']', opening + 1);

        return closing < 0 ? (-1, -1) : (opening, closing);
    }

    /// <summary>
    /// <paramref name="text"/> as git's <c>url_decode</c> reads it: each <c>%</c> and two hexadecimal digits the byte they
    /// spell - an escape of no byte, or of the NUL, left as it stands - read as UTF-8, and an escaped byte that spells no
    /// UTF-8 with those beside it left as written, <paramref name="spelt"/> false where one is, for git hands its bytes on as
    /// they are. The one reading of git's escapes, for its URLs (<see cref="GitUri"/>) and its <c>file://</c> addresses
    /// (<c>GitLocalPlace</c>) alike. Each character looked at once.
    /// </summary>
    /// <param name="text">The text, as git is handed it.</param>
    /// <param name="spelt">Whether every escaped byte spells UTF-8 with those beside it.</param>
    internal static string GitDecoded(string text, out bool spelt)
    {
        ArgumentNullException.ThrowIfNull(text);

        var read = new System.Text.StringBuilder(text.Length);
        var run = new List<byte>();
        var start = 0;
        var whole = true;

        for (var at = 0; at < text.Length; at++)
        {
            if (text[at] == '%' && at + 2 < text.Length && Hex(text[at + 1]) is { } high && Hex(text[at + 2]) is { } low && ((high << 4) | low) > 0)
            {
                start = run.Count == 0 ? at : start;
                run.Add((byte)((high << 4) | low));
                at += 2;
                continue;
            }

            Spelt();
            read.Append(text[at]);
        }

        Spelt();
        spelt = whole;
        return read.ToString();

        // A run of escaped bytes as the UTF-8 they spell, each byte that spells none with those beside it as it was written.
        void Spelt()
        {
            var bytes = run.ToArray();

            for (var done = 0; done < bytes.Length;)
            {
                if (System.Text.Rune.DecodeFromUtf8(bytes.AsSpan(done), out var rune, out var consumed) == System.Buffers.OperationStatus.Done)
                {
                    read.Append(rune.ToString());
                }
                else
                {
                    read.Append(text, start + (done * 3), consumed * 3);
                    whole = false;
                }

                done += consumed;
            }

            run.Clear();
        }

        static int? Hex(char digit) => digit switch
        {
            >= '0' and <= '9' => digit - '0',
            >= 'a' and <= 'f' => digit - 'a' + 10,
            >= 'A' and <= 'F' => digit - 'A' + 10,
            _ => null,
        };
    }

    /// <summary>
    /// <paramref name="given"/>, what follows the <c>:</c> before a git address's port, as git's <c>get_host_and_port</c>
    /// and <c>get_port</c> read it: a port where <c>strtol</c> reads all of it as a number from 0 to 65535 - white space
    /// before it, a sign, its digits; none where it reads as no such number.
    /// </summary>
    private static string? GitPort(string given)
    {
        var number = given.TrimStart(' ', '\t', '\n', '\v', '\f', '\r');
        var negative = number.StartsWith('-');
        var digits = number is ['+' or '-', .. var unsigned] ? unsigned : number;
        var value = digits.TrimStart('0');

        return digits.Length > 0 && digits.All(char.IsAsciiDigit)
            && (value.Length == 0 || (!negative && (value.Length < 5 || (value.Length == 5 && string.CompareOrdinal(value, "65536") < 0))))
            ? given
            : null;
    }

    /// <summary>
    /// Whether <paramref name="word"/> starts with a drive's name as git on Windows reads one
    /// (<c>win32_has_dos_drive_prefix</c>): an ASCII character and a <c>:</c>; or, of its UTF-8 bytes, those that are not
    /// ASCII from its first - three at most past it - and a <c>:</c>, for <c>subst</c> names a drive by any character.
    /// </summary>
    private static bool Drive(string word)
    {
        Span<byte> start = stackalloc byte[16];
        var length = System.Text.Encoding.UTF8.GetBytes(word.AsSpan(0, Math.Min(word.Length, 5)), start);

        if (length == 0 || start[0] < 0x80)
        {
            return length > 1 && start[1] == (byte)':';
        }

        var at = 1;

        while (at < 4 && at < length && start[at] >= 0x80)
        {
            at++;
        }

        return at < length && start[at] == (byte)':';
    }

    /// <summary>
    /// <paramref name="rest"/>, what follows a git address's <c>://</c>, as git reads it: decoded as git decodes a URL
    /// (<c>%XX</c> its byte, a <c>+</c> itself) - whole first, before its host is found, where git reaches it itself, by
    /// ssh or its daemon (<c>connect.c</c>'s <c>url_decode</c>, <see cref="GitDecoded"/>), else its user and path each. Where git reaches it itself,
    /// its path from the <c>/</c> after a host in brackets as <c>host_end</c> finds one (<see cref="Bracketed"/>) - after
    /// an <c>@[</c> anywhere, past a <c>/</c> too - or else its first, and what precedes it read as git reads a host and its
    /// port (<see cref="GitHostAndPort"/>: <c>get_host_and_port</c>, and ssh's <c>get_port</c> over its host), its user up
    /// to the last <c>@</c> before the host, as ssh reads the destination git hands it; else, as a web client reads it, its
    /// path from its first <c>/</c>, its user up to the last <c>@</c> before it, its host in brackets to its <c>]</c>, or
    /// else to its <c>:</c>, its port what follows that <c>:</c>; by ssh or the daemon a <c>/~</c> before its path a
    /// home's, <c>~/x</c> or <c>~user/x</c>; <paramref name="served"/> what a server there serves; reached by
    /// <paramref name="transport"/>.
    /// </summary>
    private static GitAddress GitUri(string transport, string rest, string? served)
    {
        var native = GitAddress.ReachedByGit(transport);
        var read = native ? GitDecoded(rest, out _) : rest;
        var (_, closing) = native ? Bracketed(read) : (-1, -1);
        var slash = read.IndexOf('/', closing < 0 ? 0 : closing + 1);
        var authority = slash < 0 ? read : read[..slash];
        string? user;
        string host;
        string? port;

        if (native)
        {
            (var named, port) = GitHostAndPort(authority, transport == "ssh");
            var at = named.LastIndexOf('@');

            user = at > 0 ? named[..at] : null;
            host = named[(at + 1)..];
        }
        else
        {
            var at = authority.LastIndexOf('@');
            var named = authority[(at + 1)..];
            var end = named.StartsWith('[') && named.IndexOf(']', StringComparison.Ordinal) is var close and >= 0 ? close + 1
                : named.IndexOf(':', StringComparison.Ordinal) is var colon and >= 0 ? colon
                : named.Length;

            user = at > 0 ? Uri.UnescapeDataString(authority[..at]) : null;
            host = Bare(named[..end]);
            port = named[end..] is [':', .. var after] ? after : null;
        }

        var path = slash < 0 ? string.Empty : native ? read[slash..] : Uri.UnescapeDataString(read[slash..]);
        var hosted = new HostedWord(0, user, host, native && path.StartsWith("/~", StringComparison.Ordinal) ? path[1..] : path, served);

        return new GitAddress(transport, Url: true, hosted, port);
    }

    /// <summary>An sftp destination that is neither a URI nor <c>host:path</c>: a host alone, its user up to the last <c>@</c>, its session starting in the home.</summary>
    private static HostedWord Alone(int index, string word)
    {
        var at = word.LastIndexOf('@');

        return new HostedWord(index, at > 0 ? word[..at] : null, Bare(word[(at + 1)..]), string.Empty, Served: null);
    }

    /// <summary>
    /// The words rsync reads as a place on a machine by its host (<see cref="HostForm.Rsync"/>): each operand, and each value
    /// of an option it reads so, by <see cref="Spec"/> - one with no host, <c>:path</c>, on the transfer's host: an operand on
    /// the first operand's, a value on the first's or else the last's; read as a local path where neither names one.
    /// </summary>
    private static IReadOnlyList<HostedWord> Rsync(IReadOnlyList<(int Index, string Word)> operands, IReadOnlyList<(int Index, string Value)> values, bool windows)
    {
        var read = operands.Select(operand => Spec(operand.Index, operand.Word, windows)).ToList();
        var first = read.Count > 0 && read[0] is { Host.Length: > 0 } hosted ? hosted.Host : null;
        var other = first ?? (read.Count > 1 && read[^1] is { Host.Length: > 0 } last ? last.Host : null);

        return
        [
            .. read.Select(word => On(word, first)).OfType<HostedWord>(),
            .. values.Select(value => On(Spec(value.Index, value.Value, windows), other)).OfType<HostedWord>(),
        ];

        // A word with no host on the transfer's host, where it has one; else a local path.
        static HostedWord? On(HostedWord? word, string? host) => word is { Host.Length: 0 } bare ? host is null ? null : bare with { Host = host } : word;
    }

    /// <summary>
    /// <paramref name="word"/> as rsync reads a host's place: <c>rsync://[user@]host[:port][/module/path]</c>, the scheme in
    /// any case, an rsync daemon's; else <c>[user@]host:path</c>, a remote shell's, and <c>[user@]host::module/path</c>, an
    /// rsync daemon's - a host ending at its first <c>:</c> or <c>/</c>, a <c>/</c> first a local path's, a host in brackets
    /// read to its <c>]</c>, which a <c>:</c>, a <c>/</c> or the end follows, its user up to the last <c>@</c> before it; on
    /// Windows a second character <c>:</c> a drive's, the cautious side of a reading that a build for Windows may make a
    /// host of. Null where it is a local path.
    /// </summary>
    private static HostedWord? Spec(int index, string word, bool windows)
    {
        const string Url = "rsync://";
        var url = word.StartsWith(Url, StringComparison.OrdinalIgnoreCase);

        if (!url && windows && word.Length > 1 && word[1] == ':')
        {
            return null;
        }

        var from = url ? Url.Length : 0;
        var hostStart = from;
        var hostEnd = -1;
        string? user = null;

        for (var at = from; ; at++)
        {
            Work.Step();

            if (at == word.Length)
            {
                return url ? new HostedWord(index, user, Bare(word[hostStart..(hostEnd < 0 ? at : hostEnd)]), string.Empty, RsyncModule) : null;
            }

            var character = word[at];

            if (character is ':' or '/')
            {
                var host = Bare(word[hostStart..(hostEnd < 0 ? at : hostEnd)]);

                if (character == '/')
                {
                    return url ? new HostedWord(index, user, host, word[(at + 1)..], RsyncModule) : null;
                }

                if (url)
                {
                    // Its port, then the module's path after a '/'.
                    var digits = at + 1;

                    while (digits < word.Length && char.IsAsciiDigit(word[digits]))
                    {
                        digits++;
                    }

                    return digits == word.Length ? new HostedWord(index, user, host, string.Empty, RsyncModule)
                        : word[digits] == '/' ? new HostedWord(index, user, host, word[(digits + 1)..], RsyncModule)
                        : null;
                }

                return at + 1 < word.Length && word[at + 1] == ':'
                    ? new HostedWord(index, user, host, word[(at + 2)..], RsyncModule)
                    : new HostedWord(index, user, host, word[(at + 1)..], Served: null);
            }

            if (character == '@')
            {
                user = word[from..at];
                hostStart = at + 1;
            }
            else if (character == '[')
            {
                var close = word.IndexOf(']', at);

                if (at != hostStart || close < 0 || (close + 1 < word.Length && word[close + 1] is not (':' or '/')))
                {
                    return null;
                }

                hostStart = at + 1;
                hostEnd = close;
                at = close;
            }
        }
    }

    /// <summary>The word at <paramref name="index"/> split at its <c>:</c> at <paramref name="colon"/>: its user up to the last <c>@</c> before it, its host with its brackets taken off, and <paramref name="path"/> - a path on that machine, no place a server there serves.</summary>
    private static HostedWord Split(int index, string word, int colon, string path)
    {
        var at = word.LastIndexOf('@', colon - 1);

        return new HostedWord(index, at > 0 ? word[..at] : null, Bare(word[(at + 1)..colon]), path, Served: null);
    }

    /// <summary>A host with the one pair of brackets around it taken off, as OpenSSH's <c>cleanhostname()</c> takes them.</summary>
    private static string Bare(string host) => host.Length > 1 && host[0] == '[' && host[^1] == ']' ? host[1..^1] : host;

    /// <summary>A URI's part decoded as OpenSSH's <c>urldecode()</c> decodes one: <c>%XX</c> its byte, a <c>+</c> a blank.</summary>
    private static string Decoded(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));
}
