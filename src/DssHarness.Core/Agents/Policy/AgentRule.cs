using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// The kind of action a rule refuses. A <c>Run</c> rule, of commands, is none: no agent runs a command line, so one declared
/// is refused where its file is read (<see cref="AgentRule.IsRetired"/>).
/// </summary>
public enum AgentRuleVerb
{
    /// <summary>A write, refused by the path it writes: <c>Write(.github/**)</c>.</summary>
    Write,

    /// <summary>A read, refused by the path it reads: <c>Read(secrets/**)</c>.</summary>
    Read,

    /// <summary>A web request, refused by the host it names: <c>Web(pastebin.com)</c>, or <c>Web(*)</c> for the
    /// web whole.</summary>
    Web,
}

/// <summary>
/// One restriction rule, read once and matched against many actions: a rule is one string, its verb
/// and its pattern in parentheses - <c>Write(.github/**)</c>, <c>Read(secrets/**)</c>,
/// <c>Web(pastebin.com)</c>.
/// </summary>
/// <remarks>
/// <para>
/// A <c>Run</c> rule, of commands, is read no more: no agent runs a command line, so one a configuration, a
/// definition or a workflow declares is refused where its file is read, saying to delete it
/// (<see cref="IsRetired"/>), and one an earlier release kept is dropped, said.
/// </para>
/// <para>
/// A <c>Write</c> and <c>Read</c> pattern is a path pattern as <see cref="GlobPattern"/> reads it -
/// the grammar of a rule the engine hands to a client as one of its own deny rules, which is
/// gitignore's - matched against the path as it stands relative to each of the agent's roots, over
/// the key a refusal compares names by (<see cref="GlobPattern.Refuses"/>), so every spelling a file
/// system takes for a name it refuses is refused. A pattern the key cannot match soundly is refused
/// where the rule is read, saying which and why (<see cref="GlobPattern.RefusingProblem"/>).
/// </para>
/// <para>
/// A <c>Web</c> pattern is one domain - <c>Web(pastebin.com)</c> - which refuses the domain and
/// every name under it, or <c>*</c> alone, which refuses the web whole. No scheme, no path and no
/// port are read: a rule refuses a host, wherever an agent met it - a page, a redirect or a search's
/// source.
/// </para>
/// </remarks>
public sealed class AgentRule
{
    private readonly GlobPattern? _pattern;

    private AgentRule(AgentRuleVerb verb, string pattern, GlobPattern? pathPattern)
    {
        Verb = verb;
        Pattern = pattern;
        _pattern = pathPattern;
    }

    /// <summary>The kind of action the rule refuses.</summary>
    public AgentRuleVerb Verb { get; }

    /// <summary>The pattern inside the parentheses, as it was written, trimmed.</summary>
    public string Pattern { get; }

    /// <summary>The rule as it is written, the one spelling a denial says.</summary>
    public string Text => $"{Verb}({Pattern})";

    /// <summary>
    /// Why a <c>Run</c> rule no longer applies (<see cref="IsRetired"/>): the reason a declared one is refused with, and
    /// the reason one an earlier release kept is said with as it is dropped (<see cref="Orchestration.Flow.FrozenDefinition.Dropped"/>).
    /// </summary>
    public const string RetiredWhy = "no agent runs a command line, and no rule narrows which program its run capability runs";

    /// <summary>
    /// Why <paramref name="rule"/> is no rule a configuration, a definition or a workflow may declare, or
    /// <see langword="null"/> where it is one: the sentence the file is refused with, whole - a <c>Run</c> rule among them,
    /// which no agent's command is left to meet (<see cref="IsRetired"/>).
    /// </summary>
    public static string? Problem(string? rule)
    {
        if (string.IsNullOrWhiteSpace(rule))
        {
            return "a rule is one string, its verb and its pattern in parentheses: Write(.github/**), Read(secrets/**), Web(pastebin.com)";
        }

        var text = rule.Trim();
        var open = text.IndexOf('(');

        if (open <= 0 || !text.EndsWith(')'))
        {
            return $"'{text}' is no rule this tool reads: a rule is one string, its verb and its pattern in parentheses - Write(.github/**), Read(secrets/**), Web(pastebin.com)";
        }

        var verb = text[..open].Trim();
        var pattern = text[(open + 1)..^1].Trim();

        // Said before its pattern is read: a retired rule is deleted, whatever its pattern says.
        if (IsRetired(text))
        {
            return $"'{text}' is no longer read: {RetiredWhy}; delete the rule";
        }

        if (pattern.Length == 0)
        {
            return $"'{text}' names no pattern: Write(.github/**), Read(secrets/**) and Web(pastebin.com) each name one";
        }

        if (!Enum.TryParse<AgentRuleVerb>(verb, ignoreCase: false, out var parsed))
        {
            return $"'{text}' is no rule this tool reads: the verbs are Write, Read and Web";
        }

        if (parsed is AgentRuleVerb.Web)
        {
            return pattern == "*"
                ? null
                : DomainProblem(pattern) is { } domain
                    ? $"'{text}' does not read: {domain}"
                    : null;
        }

        if (GlobPattern.Problem(pattern) is { } shape)
        {
            return $"'{text}' does not read: the pattern '{pattern}' {shape}";
        }

        // A rule refuses: a pattern it cannot refuse every spelling of by the key is no rule it holds.
        if (GlobPattern.RefusingProblem(pattern) is { } unsound)
        {
            return $"'{text}' does not read: the pattern '{pattern}' {unsound}";
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="rule"/> is a <c>Run</c> rule: one an earlier release read, which this one refuses where it is
    /// declared - no agent runs a command line - and drops, saying so, from what an earlier release kept: a run's frozen definition
    /// (<see cref="Orchestration.Flow.FrozenDefinition"/>) and a file it kept (<see cref="Orchestration.Flow.DefinitionReading.Kept"/>),
    /// never applied.
    /// </summary>
    public static bool IsRetired(string? rule)
    {
        var text = rule?.Trim() ?? string.Empty;
        var open = text.IndexOf('(');

        return open > 0 && string.Equals(text[..open].Trim(), RetiredVerb, StringComparison.Ordinal);
    }

    /// <summary>The verb of a retired rule (<see cref="IsRetired"/>).</summary>
    private const string RetiredVerb = "Run";

    /// <summary>
    /// Reads <paramref name="rule"/> into a matcher: every rule a step's ground holds, each declared one held to
    /// <see cref="Problem(string?)"/> where its file was read.
    /// </summary>
    /// <exception cref="HarnessException"><paramref name="rule"/> is no rule this tool reads.</exception>
    public static AgentRule Parse(string rule)
    {
        if (Problem(rule) is { } problem)
        {
            throw new HarnessException(HarnessExit.ConfigInvalid, problem);
        }

        var text = rule.Trim();
        var open = text.IndexOf('(');
        var verb = Enum.Parse<AgentRuleVerb>(text[..open].Trim());
        var pattern = text[(open + 1)..^1].Trim();

        return new AgentRule(verb, pattern, verb is AgentRuleVerb.Web ? null : GlobPattern.Parse(pattern));
    }

    /// <summary>
    /// Why <paramref name="domain"/> is no domain a <c>Web</c> rule or <c>webDomains</c> holds, or
    /// <see langword="null"/> where it is: labels joined by dots, each beginning and ending in a
    /// letter or a digit, with nothing else beside a hyphen inside one. A host is refused by the
    /// domain it is under, never by a piece of its name, so a pattern that would match a piece
    /// matches nothing and is refused as one that does not read.
    /// </summary>
    public static string? DomainProblem(string? domain)
    {
        if (string.IsNullOrWhiteSpace(domain))
        {
            return "a domain is named: Web(pastebin.com)";
        }

        var text = domain.Trim();

        if (text.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        foreach (var label in text.Split('.'))
        {
            if (label.Length == 0
                || !char.IsAsciiLetterOrDigit(label[0])
                || !char.IsAsciiLetterOrDigit(label[^1])
                || !label.All(character => char.IsAsciiLetterOrDigit(character) || character == '-'))
            {
                return $"'{text}' is no domain: labels joined by dots, each beginning and ending in a letter or a digit, as pastebin.com is";
            }
        }

        return text.Contains('.') ? null : $"'{text}' is no domain: one label alone is not a host an agent reaches, as pastebin.com is";
    }

    /// <summary>
    /// Whether the host <paramref name="host"/> is refused by this <see cref="AgentRuleVerb.Web"/>
    /// rule: the domain itself, or any name under it - <c>Web(pastebin.com)</c> refuses
    /// <c>www.pastebin.com</c> too. Hosts fold case, so the comparison always does.
    /// </summary>
    /// <exception cref="InvalidOperationException">The rule is not a <see cref="AgentRuleVerb.Web"/> rule.</exception>
    public bool MatchesHost(string host)
    {
        if (Verb is not AgentRuleVerb.Web)
        {
            throw new InvalidOperationException($"'{Text}' refuses a path, not a host");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        if (Pattern == "*")
        {
            return true;
        }

        return host.Equals(Pattern, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + Pattern, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The pattern of a <see cref="AgentRuleVerb.Write"/> or <see cref="AgentRuleVerb.Read"/> rule as <see cref="Refuses"/> reads it; null for a rule of another verb.</summary>
    internal GlobPattern? PathPattern => _pattern;

    /// <summary>
    /// Whether the path <paramref name="relativePath"/> is refused by this <see cref="AgentRuleVerb.Write"/>
    /// or <see cref="AgentRuleVerb.Read"/> rule: the path as it stands relative to one of the agent's
    /// roots, matched as <see cref="GlobPattern"/> reads the rule's pattern, over the key a refusal
    /// compares names by (<see cref="GlobPattern.Refuses"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The rule is not a path rule.</exception>
    public bool Refuses(string relativePath)
    {
        if (_pattern is null)
        {
            throw new InvalidOperationException($"'{Text}' refuses a host, not a path");
        }

        return _pattern.Refuses(relativePath);
    }
}
