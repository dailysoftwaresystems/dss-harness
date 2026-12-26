using System.Collections.ObjectModel;
using DssHarness.Core.Platform;
using DssHarness.Core.Secrets;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Runners;

/// <summary>
/// The values an action reads: the plain ones, and the secret ones behind a door that has to be
/// opened deliberately.
/// </summary>
/// <remarks>
/// <para>
/// A secret's value is never a property. It is reachable only through <see cref="RevealSecrets"/>,
/// whose one legitimate caller is the code handing a child process its environment. Everything else
/// that formats a value — a log line, a rendered argument list, the message of a failure — goes
/// through <see cref="Redact(string?)"/>. A secret leaks by being convenient, not by being
/// attacked: the leak that costs a credential is a failed command echoing what it was asked to run.
/// </para>
/// <para>
/// <see cref="ToString"/> is overridden for the same reason. A record's generated one prints every
/// member, so this is a class, and its text says how many values there are and never what they are.
/// </para>
/// <para>
/// It is the mask a step's lines are kept through, too: its <see cref="Cut(string)"/> says where a line
/// too long to keep whole can be cut without parting a secret, by the same values it masks.
/// </para>
/// </remarks>
public sealed class ActionValues : ILineMask
{
    /// <summary>What a redacted secret is replaced with.</summary>
    public const string Mask = "***";

    /// <summary>
    /// The plain values, by name, for a step's run line to name. Secrets are deliberately absent:
    /// a value spliced into a command line reaches the process table, where anything on the machine
    /// can read it, and the environment is how a secret is handed over instead.
    /// </summary>
    /// <remarks>
    /// Ordinal, unlike the environment these same values are handed over in. A name in a run line is
    /// matched exactly because the text around it belongs to a program: an action declaring an input
    /// called <c>home</c> must not have a step's <c>${HOME}</c> replaced with its value. Read-only whatever it is cast to,
    /// as <see cref="Values"/> is.
    /// </remarks>
    public IReadOnlyDictionary<string, string> Supplied =>
        _supplied ??= new Dictionary<string, string>(_values, StringComparer.Ordinal).AsReadOnly();

    private ReadOnlyDictionary<string, string>? _supplied;

    private readonly EnvironmentVariables _values;
    private readonly EnvironmentVariables _secrets;
    private readonly IReadOnlyList<string> _secretTexts;

    /// <summary>
    /// What a secret's text is replaced with where it is not <see cref="Mask"/>: a secret's bytes in UTF-16, read byte for
    /// byte, are replaced with the mask's own bytes in that encoding (<see cref="ReadByteForByte"/>), so the text around
    /// them still reads in it.
    /// </summary>
    private readonly IReadOnlyDictionary<string, string> _maskedAs;

    /// <summary>
    /// Builds the values an action reads: each an environment, as the step is handed them in one, whose names compare by
    /// the rule a configured environment's do (<see cref="EnvironmentVariables.ConfiguredNames"/>).
    /// </summary>
    /// <param name="values">Plain values, by name.</param>
    /// <param name="secrets">Secret values, by name. Never exposed as a property.</param>
    public ActionValues(
        EnvironmentVariables values,
        EnvironmentVariables secrets)
        : this(values, secrets, new Dictionary<string, string>(StringComparer.Ordinal))
    {
    }

    private ActionValues(
        EnvironmentVariables values,
        EnvironmentVariables secrets,
        IReadOnlyDictionary<string, string> maskedAs)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(secrets);

        _values = new EnvironmentVariables(values);
        Values = new ReadOnlyDictionary<string, string>(_values);
        _secrets = new EnvironmentVariables(secrets);
        _maskedAs = maskedAs;

        // Longest first, so a secret that contains a shorter one does not leave its tail behind
        // after the shorter one has been masked. An empty value is not redactable: replacing it
        // would mask the whole text and say nothing about what was hidden.
        _secretTexts =
        [
            .. _secrets.Values
                .Where(value => !string.IsNullOrEmpty(value))

                // As each encoding writes it too; a form read byte for byte was made of those already.
                .SelectMany(value => maskedAs.ContainsKey(value) ? [value] : SecretForms.Of(value))
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(value => value.Length)
                .ThenBy(value => value, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// These values and <paramref name="other"/>'s as one mask, without a secret leaving either: every secret of the two
    /// masked - one name both hold for different values kept as two - and a plain value the first holds kept over the
    /// other's.
    /// </summary>
    /// <param name="other">The values to add.</param>
    public ActionValues With(ActionValues other)
    {
        ArgumentNullException.ThrowIfNull(other);

        var values = new EnvironmentVariables(_values);
        var secrets = new EnvironmentVariables(_secrets);

        foreach (var (name, value) in other._values)
        {
            values.TryAdd(name, value);
        }

        foreach (var (name, value) in other._secrets)
        {
            var key = name;

            for (var another = 2; secrets.TryGetValue(key, out var held) && !string.Equals(held, value, StringComparison.Ordinal); another++)
            {
                key = $"{name}#{another.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            }

            secrets[key] = value;
        }

        var maskedAs = new Dictionary<string, string>(_maskedAs, StringComparer.Ordinal);

        foreach (var (text, mask) in other._maskedAs)
        {
            maskedAs.TryAdd(text, mask);
        }

        return new ActionValues(values, secrets, maskedAs);
    }

    /// <summary>
    /// These values as the mask of a text read byte for byte - one character a byte, as Latin-1 reads it, which keeps every
    /// byte of a file of any encoding, or of none, as it was: each secret masked as itself, and as its bytes in each
    /// encoding a file holds text in read so - UTF-8, and UTF-16 in either byte order, a byte order mark ahead of it or not -
    /// where they differ, each form of it (<see cref="SecretForms"/>) as the secret itself, so a secret written in a file in any of them is masked there whatever its characters: one
    /// Windows PowerShell's redirection wrote, in UTF-16 little-endian, as well as one in UTF-8, whose text is ASCII reads
    /// the same as itself. Each form is replaced with <see cref="Mask"/> in its own encoding, so a UTF-16 file still reads
    /// as UTF-16 past it - and a form of one byte order found a byte off inside text of the other is replaced with the very
    /// bytes the other's would have been. No secret leaves this type to be made so.
    /// </summary>
    public ActionValues ReadByteForByte()
    {
        var secrets = new EnvironmentVariables(_secrets);
        var maskedAs = new Dictionary<string, string>(_maskedAs, StringComparer.Ordinal);
        System.Text.Encoding[] encodings = [System.Text.Encoding.UTF8, System.Text.Encoding.Unicode, System.Text.Encoding.BigEndianUnicode];

        foreach (var (name, value) in _secrets)
        {
            var forms = _maskedAs.ContainsKey(value) ? [value] : SecretForms.Of(value);
            var held = new HashSet<string>(forms, StringComparer.Ordinal);

            foreach (var (encoding, form) in encodings.SelectMany(encoding => forms.Select(form => (encoding, form))))
            {
                var read = System.Text.Encoding.Latin1.GetString(encoding.GetBytes(form));

                if (!held.Add(read))
                {
                    continue;
                }

                var key = $"{name}#bytes";

                for (var another = 2; secrets.ContainsKey(key); another++)
                {
                    key = $"{name}#bytes{another.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                }

                secrets[key] = read;
                maskedAs.TryAdd(read, System.Text.Encoding.Latin1.GetString(encoding.GetBytes(Mask)));
            }
        }

        return new ActionValues(_values, secrets, maskedAs);
    }

    /// <summary>No values at all, for a repository that declares none.</summary>
    public static ActionValues Empty { get; } = new(new EnvironmentVariables(), new EnvironmentVariables());

    /// <summary>
    /// The plain values, by name, compared as a configured environment's are (<see cref="EnvironmentVariables.ConfiguredNames"/>).
    /// Safe to print. A view no caller can write through, whatever it is cast to, so the values this mask holds never move
    /// apart from <see cref="Supplied"/>, the copy a run line names them by.
    /// </summary>
    public IReadOnlyDictionary<string, string> Values { get; }

    /// <summary>
    /// The names of the secret values, compared as a configured environment's are. The names are safe to print; the values are
    /// not.
    /// </summary>
    public IReadOnlyCollection<string> SecretNames => _secrets.Keys;

    /// <summary>Whether <paramref name="name"/> came from the secrets directory.</summary>
    /// <param name="name">The value's name.</param>
    public bool IsSecret(string name) => _secrets.ContainsKey(name);

    /// <summary>
    /// <paramref name="text"/> with every secret value replaced by <see cref="Mask"/>, as itself and as each encoding writes it (<see cref="SecretForms"/>).
    /// </summary>
    /// <remarks>
    /// By value rather than by name, because what reaches a log is the value: a command line
    /// already has its placeholders substituted by the time anyone wants to print it.
    /// </remarks>
    /// <param name="text">Any text about to be shown, logged or thrown.</param>
    public string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        var redacted = text;

        foreach (var secret in _secretTexts)
        {
            redacted = redacted.Replace(secret, _maskedAs.GetValueOrDefault(secret, Mask), StringComparison.Ordinal);
        }

        return redacted;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A step that prints a line longer than a line is kept whole in - megabytes of a document on one line - has it kept in
    /// pieces, each masked alone, and a secret cut in two would reach the log, and the terminal of whoever watches with
    /// --verbose, as two halves neither of which is the secret. So the cut is made before the longest end of
    /// <paramref name="text"/> that is the start of a secret - what is still to come could finish it - and then moved back
    /// to the start of every secret <paramref name="text"/> holds that would still span it, until none does: no more is
    /// held back than could be a secret's, so a long secret never costs a text that holds none of it. Zero only where the
    /// whole text could be the start of a secret, or secrets overlap all the way back to its start: a line is then cut
    /// where it must be, and only a secret that long can be parted.
    /// </remarks>
    public int Cut(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var cut = text.Length;

        foreach (var secret in _secretTexts)
        {
            // Its longest start the text ends with: where a secret could begin that the rest of the line finishes.
            for (var start = Math.Min(secret.Length - 1, text.Length); start > 0; start--)
            {
                if (text.AsSpan().EndsWith(secret.AsSpan(0, start), StringComparison.Ordinal))
                {
                    cut = Math.Min(cut, text.Length - start);
                    break;
                }
            }
        }

        for (var moved = true; moved && cut > 0;)
        {
            moved = false;

            foreach (var secret in _secretTexts)
            {
                // Only a secret beginning less than its own length before the cut can span it.
                var spanning = text.IndexOf(secret, Math.Max(0, cut - secret.Length + 1), StringComparison.Ordinal);

                if (spanning >= 0 && spanning < cut)
                {
                    cut = spanning;
                    moved = true;
                }
            }
        }

        return Math.Max(cut, 0);
    }

    /// <summary>Every element of <paramref name="arguments"/>, redacted.</summary>
    /// <remarks>
    /// Named apart from <see cref="Redact(string?)"/> rather than overloading it. The two overloads
    /// would be ambiguous for a null literal, and the call this exists for — rendering a command
    /// line for a log — is the one that must never be the call that failed to compile and got
    /// replaced by a plain join.
    /// </remarks>
    /// <param name="arguments">An argument list about to be shown or logged.</param>
    public IReadOnlyList<string> RedactAll(IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        return [.. arguments.Select(Redact)];
    }

    /// <summary>Whether any element of <paramref name="arguments"/> holds a secret value.</summary>
    /// <remarks>
    /// The check every built argument list is held to before the command it carries is started: a
    /// value given with an input, or held in a values directory, reaches the list all the same once
    /// its name is filled in, and the log header, the process table and any error quoting the
    /// command would all carry it. Handing a secret over is the environment's job.
    /// </remarks>
    /// <param name="arguments">The argument list a command is about to be started with.</param>
    public bool HoldsASecret(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        return _secrets.Count > 0 && arguments.Any(argument => this.Holds(argument));
    }

    /// <summary>
    /// The secret values themselves.
    /// </summary>
    /// <remarks>
    /// The only deliberate way to the raw values, named so that it is conspicuous at the call site
    /// and in a review. The one legitimate caller is the code that hands a child process its
    /// environment, where the value has to be the real one. Anything that formats text calls
    /// <see cref="Redact(string?)"/> instead.
    /// </remarks>
    public EnvironmentVariables RevealSecrets() => new(_secrets);

    /// <summary>How many values there are, and never what they are.</summary>
    public override string ToString()
        => $"{ReportText.Counted(_values.Count, "value")}, {ReportText.Counted(_secrets.Count, "secret")}";
}

/// <summary>
/// Reads the values an action reads from the runner's two value directories.
/// </summary>
/// <remarks>
/// <c>.harness-config/runner/.env</c> and <c>.harness-config/runner/.secrets</c> are each a
/// directory of dotenv files, read by the one rule for such a directory (<see cref="DotEnvDirectories"/>):
/// every file merged, a name defined twice refused. The two are read as one set of names, since a
/// name in both would leave <see cref="ActionValues.Redact(string?)"/> masking one value while the
/// run used the other.
/// </remarks>
public sealed class ActionValuesReader(IFileSystem fileSystem, IHarnessOutput output)
{
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;

    /// <summary>
    /// Reads and merges both directories.
    /// </summary>
    /// <param name="envDirectory">The plain value directory. Absent means no plain values.</param>
    /// <param name="secretsDirectory">The secret value directory. Absent means no secrets.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="HarnessException">
    /// A file is malformed, or a name is defined more than once (<see cref="HarnessExit.ConfigInvalid"/>, every problem
    /// reported together); or a file cannot be read, a file failure the harness met (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">The way to a file passes a place this process cannot see past.</exception>
    public Task<ActionValues> ReadAsync(
        string envDirectory,
        string secretsDirectory,
        CancellationToken cancellationToken = default)
        => Task.FromResult(Read(envDirectory, secretsDirectory, cancellationToken));

    /// <summary>
    /// Reads and merges both directories, as <see cref="ReadAsync"/> reads them: what an agent's leg tools read this
    /// machine's values by, as the offer of its tools is made.
    /// </summary>
    /// <param name="envDirectory">The plain value directory. Absent means no plain values.</param>
    /// <param name="secretsDirectory">The secret value directory. Absent means no secrets.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="HarnessException">
    /// A file is malformed, or a name is defined more than once (<see cref="HarnessExit.ConfigInvalid"/>, every problem
    /// reported together); or a file cannot be read, a file failure the harness met (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">The way to a file passes a place this process cannot see past.</exception>
    public ActionValues Read(
        string envDirectory,
        string secretsDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(envDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretsDirectory);

        cancellationToken.ThrowIfCancellationRequested();

        var directories = new DotEnvDirectories(_fileSystem);
        EnvironmentVariables values;
        EnvironmentVariables secrets;

        // The isolation hides both directories from the work, which is handed what they hold as values, a secret masked in
        // all it says: read outside it, by the names this tool gives them, where that work writes nothing.
        using (PhaseIsolation.Leave())
        {
            try
            {
                values = directories.Read(envDirectory, cancellationToken);
                secrets = directories.Read(secretsDirectory, cancellationToken);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // A file this user may not read, one another process holds, a failing disk: the values cannot be read, which
                // stops what reads them - a run of a leg here, the offer of an agent's leg tools - in the code of a file
                // failure the harness met, never the configuration's nor a defect of this tool's. A place the walk to it could
                // not see past is raised naming it.
                throw KnownCauses.UnplacedInOtherWords(ex, why => $"the runner value directories could not be read: {why}");
            }
        }

        var origins = directories.Origins;
        var problems = new List<string>(directories.Problems);

        // A plain value is one a run line can name, so one named like a name this tool fills in is
        // refused, as an input so named is: a run line naming it got this tool's value, or this one
        // on a leg with none there, while the environment held this one.
        foreach (var name in values.Keys.Where(LegPathNames.IsOwned))
        {
            problems.Add($"'{origins[name]}' defines '{name}', a name this tool already fills in, so a run line "
                + $"naming '{{{name}}}' would get this tool's value, or this one on a leg with none, while the "
                + "environment held this one. Give it another name.");
        }

        if (problems.Count > 0)
        {
            var detail = string.Join(Environment.NewLine, problems.Select(problem => "  - " + problem));

            throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"the runner value directories have {ReportText.Counted(problems.Count, "problem")}:"
                + $"{Environment.NewLine}{detail}");
        }

        // Names only. The count of secrets is worth seeing; a secret is not.
        _output.Detail(
            "run",
            $"read {ReportText.Counted(values.Count, "value")} and {ReportText.Counted(secrets.Count, "secret")} for this action");

        return new ActionValues(values, secrets);
    }
}
