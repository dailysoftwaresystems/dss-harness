using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace DssHarness.Core.Platform;

/// <summary>
/// An environment: the value of each of its variables by the variable's name, in a map that compares the names by the
/// rule they are named by, which the map carries with it - a configuration's environment by <see cref="ConfiguredNames"/>,
/// a system's own by how that system names its variables (<see cref="NamesOn"/>, <see cref="Of"/>). The one owner of how
/// an environment's names compare: every reader of a configured environment takes one - the configuration's maps of one
/// and a host's requests' are read as one (<see cref="Configuration.CaseInsensitiveDictionaries"/>) - or asks the rules
/// here, and no comparer over an environment's names is spelt anywhere else, nor is a name folded to one case by hand,
/// which a row of the tests holds by reading every source of the tool.
/// </summary>
/// <remarks>
/// <para>
/// The type holds its variables itself, and every write of one is <see cref="Set"/>'s: the indexer's, <see cref="Add"/>'s
/// - so a collection initializer's too - and the writes of the dictionary it is read and written as
/// (<see cref="IDictionary{TKey,TValue}"/>, by the serializer among others). A value set over a variable held under
/// another spelling stands in its place with the spelling it was set by, whichever way it is set: the harness's own
/// variable set over a configured one of another case is given to a program as the harness spells it, which a system that
/// tells spellings apart reads. What a process is started with is merged by the same rule (<see cref="Started"/>), read-only,
/// the harness's own variables its last layer, so no caller writes one past it.
/// </para>
/// <para>
/// Derived by the reading that holds a configuration's maps alone (<see cref="Configuration.CaseInsensitiveDictionaries"/>),
/// whose map refuses a name written twice in any case and a null value as it is read, its names compared by
/// <see cref="ConfiguredNames"/> as every configured one's are.
/// </para>
/// </remarks>
public class EnvironmentVariables : IDictionary<string, string>, IReadOnlyDictionary<string, string>
{
    /// <summary>The variables, each value by its name, the names compared by this environment's rule.</summary>
    private readonly Dictionary<string, string> _variables;

    /// <summary>An empty configured environment, its names compared by <see cref="ConfiguredNames"/>.</summary>
    public EnvironmentVariables()
        : this(ConfiguredNames)
    {
    }

    /// <summary>
    /// A configured environment of <paramref name="variables"/>, in order, its names compared by
    /// <see cref="ConfiguredNames"/>: a later one stands over an earlier one of the same name in any case, its spelling
    /// with it (<see cref="Set"/>).
    /// </summary>
    /// <param name="variables">The variables, each name with its value.</param>
    public EnvironmentVariables(IEnumerable<KeyValuePair<string, string>> variables)
        : this(ConfiguredNames, variables)
    {
    }

    /// <summary>
    /// An empty one whose names <paramref name="names"/> compares: the reading's own comparer, which compares as
    /// <see cref="ConfiguredNames"/> does and refuses a name written twice while the map is read.
    /// </summary>
    /// <param name="names">How its names compare.</param>
    private protected EnvironmentVariables(IEqualityComparer<string> names)
        => _variables = new Dictionary<string, string>(names);

    /// <summary>One of <paramref name="variables"/>, in order, whose names <paramref name="names"/> compares.</summary>
    /// <param name="names">One of the rules here.</param>
    /// <param name="variables">The variables, each name with its value.</param>
    private EnvironmentVariables(StringComparer names, IEnumerable<KeyValuePair<string, string>> variables)
        : this((IEqualityComparer<string>)names)
    {
        ArgumentNullException.ThrowIfNull(variables);

        foreach (var (name, value) in variables)
        {
            Set(name, value);
        }
    }

    /// <summary>
    /// How a configuration's environment names a variable: one variable in any letter case, on every system - as on
    /// Windows, where the rule comes from - so a value a layer sets stands over one another layer set in another case
    /// (<see cref="Execution.PhaseEnvironment"/>), reaches every spelling of it a start has
    /// (<see cref="Processes.ProcessRunner.Sees"/>), and a variable a program reads is found in an environment the tool
    /// hands it in whatever case it was given - a configuration's own maps, a set-up's reading of a home's variable from
    /// one (<see cref="SetUps.SetUpConfinement"/>), a test command's and its shards', a host's, the names an agent's child
    /// is given back or never given (<see cref="Agents.AgentChildEnvironment"/>), the variables MSBuild reads as its
    /// properties (<see cref="Build.MSBuildWitness"/>), a <c>.env</c> file's and the names an agent's keys and a runner's
    /// secrets are kept under there (<see cref="Secrets.DotEnvDirectories"/>), which a step reads from its environment.
    /// Never the system's own names, which <see cref="NamesOn"/> compares.
    /// </summary>
    public static StringComparer ConfiguredNames { get; } = StringComparer.FromComparison(ConfiguredComparison);

    /// <summary>
    /// <see cref="ConfiguredNames"/> as a comparison, for a name matched in part - its start, its end, a pattern's pieces
    /// (<see cref="Processes.ProgramVariables"/>): one variable in any letter case, on every system.
    /// </summary>
    public static StringComparison ConfiguredComparison => StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// The variables of an environment <paramref name="variables"/> by the property MSBuild reads each as: by the name in any
    /// letter case, on every system (dotnet/msbuild main's src/Build/Utilities/Utilities.cs, <c>GetEnvironmentProperties</c>,
    /// and its <c>PropertyDictionary</c>) - so a <c>PREFIX</c> gives <c>$(Prefix)</c> where the system tells the two apart too -
    /// each spelling the environment holds with its value, in the order of its letters: which of two a build takes, the order
    /// it is handed them in decides. The one reading of an environment as MSBuild's properties: what the variables a build reads
    /// by a name made of properties are (<see cref="Build.MadeVariables"/>) and what the codebase graph keys a project's listing
    /// by (the codebase graph's run of the build tool) both ask it.
    /// </summary>
    /// <param name="variables">The variables, each name as the environment spells it; one with no value is none.</param>
    internal static ILookup<string, KeyValuePair<string, string>> AsProperties(IEnumerable<KeyValuePair<string, string?>> variables)
    {
        ArgumentNullException.ThrowIfNull(variables);

        return variables
            .Where(variable => variable.Value is not null)
            .Select(variable => KeyValuePair.Create(variable.Key, variable.Value!))
            .OrderBy(variable => variable.Key, StringComparer.Ordinal)
            .ToLookup(variable => variable.Key, ConfiguredNames);
    }

    /// <summary>
    /// How the system <paramref name="platform"/> compares the names of its environment variables: in any letter case on
    /// Windows, where a name in another case is the same variable to every program reading it, letter by letter on Linux
    /// and macOS. The rule for every reader that finds one of a system's own variables by its name: this process's, read
    /// for the agents' children (<see cref="Agents.AgentChildEnvironment"/>) and for the places the user keeps credentials
    /// in; a variable a word of a set-up's command gives or removes, which the system starts its program with
    /// (<see cref="SetUps.SetUpConfinement"/>); a home's variable a path names at its start
    /// (<see cref="SetUps.SetUpConfinement.HomeNamed"/>); and a process's whole environment handed to a container
    /// (<see cref="Of"/>). A name a configuration's environment sets is one variable in any case on every system instead
    /// (<see cref="ConfiguredNames"/>), which a start gives every spelling of (<see cref="Processes.ProcessRunner.Sees"/>),
    /// so the PATH a configured environment sets is found in what the start gives (<see cref="Hosts.PathSearch"/>). The one
    /// name a variable is kept under for another process to compare with its own is of this rule too (<see cref="NameOn"/>).
    /// </summary>
    /// <param name="platform">The system whose variables are named.</param>
    public static StringComparison NamesOn(PlatformId platform)
        => platform == PlatformId.Windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// How the system the configuration names <paramref name="platform"/> (<see cref="PlatformNames"/>) tells its variables
    /// apart, as <see cref="NamesOn(PlatformId)"/> says: what a wrapper hands the command a configured line runs, read for the
    /// leg's system by its name (<see cref="Execution.CommandPlace.Past"/>).
    /// </summary>
    /// <param name="platform">The configuration's name of the system whose variables are named.</param>
    public static StringComparison NamesOnNamed(string platform)
        => NamesOn(PlatformNames.Same(platform, PlatformNames.Windows) ? PlatformId.Windows : PlatformId.Linux);

    /// <summary>
    /// The one name of <paramref name="variable"/> however it is spelt, as the system <paramref name="platform"/> tells its
    /// variables apart (<see cref="NamesOn"/>): where a name in any case is the same variable, a process holds it spelt as
    /// whatever started it spells it - PowerShell has <c>ProgramFiles</c> where Git Bash has <c>PROGRAMFILES</c> - so a
    /// name kept for another process to compare with its own, as what a build is given is kept, is kept in capitals
    /// there; where the system tells spellings apart, each is its own name.
    /// </summary>
    /// <param name="platform">The system whose variable it is.</param>
    /// <param name="variable">The variable's name, as spelt.</param>
    public static string NameOn(PlatformId platform, string variable) => Named(NamesOn(platform), variable);

    /// <summary>
    /// The one name of the configured variable <paramref name="variable"/> however it is spelt: in capitals, as every spelling
    /// of it is one variable (<see cref="ConfiguredNames"/>) - the name a configured environment is kept under for another of
    /// the same variables to be found the same by, as a developer environment's capture is shared
    /// (<see cref="Hosts.DeveloperEnvironmentProvider"/>).
    /// </summary>
    /// <param name="variable">The variable's name, as spelt.</param>
    public static string ConfiguredName(string variable) => Named(ConfiguredComparison, variable);

    /// <summary>
    /// <paramref name="variable"/> as the one name of every spelling <paramref name="rule"/> takes for the same variable: in
    /// capitals where a name in any case is one, as spelt where each spelling is its own.
    /// </summary>
    /// <param name="rule">How the variable's names compare.</param>
    /// <param name="variable">The variable's name, as spelt.</param>
    private static string Named(StringComparison rule, string variable)
    {
        ArgumentNullException.ThrowIfNull(variable);

        return rule == StringComparison.OrdinalIgnoreCase ? variable.ToUpperInvariant() : variable;
    }

    /// <summary>The number of variables it holds.</summary>
    public int Count => _variables.Count;

    /// <summary>The names of its variables, each as it was last set.</summary>
    public Dictionary<string, string>.KeyCollection Keys => _variables.Keys;

    /// <summary>The values of its variables.</summary>
    public Dictionary<string, string>.ValueCollection Values => _variables.Values;

    /// <inheritdoc />
    ICollection<string> IDictionary<string, string>.Keys => _variables.Keys;

    /// <inheritdoc />
    ICollection<string> IDictionary<string, string>.Values => _variables.Values;

    /// <inheritdoc />
    IEnumerable<string> IReadOnlyDictionary<string, string>.Keys => _variables.Keys;

    /// <inheritdoc />
    IEnumerable<string> IReadOnlyDictionary<string, string>.Values => _variables.Values;

    /// <inheritdoc />
    bool ICollection<KeyValuePair<string, string>>.IsReadOnly => false;

    /// <summary>
    /// The value of the variable <paramref name="name"/> names, under any spelling its names take for it; set, it is
    /// <see cref="Set"/>.
    /// </summary>
    /// <param name="name">The variable's name, as spelt.</param>
    /// <exception cref="KeyNotFoundException">Read, where it holds no such variable.</exception>
    public string this[string name]
    {
        get => _variables[name];
        set => Set(name, value);
    }

    /// <summary>
    /// The environment a process of the system <paramref name="platform"/> holds: <paramref name="variables"/>, in order,
    /// their names compared as that system compares them (<see cref="NamesOn"/>), a later one standing over an earlier one
    /// that system takes for the same variable, its spelling with it.
    /// </summary>
    /// <param name="platform">The system the process runs on.</param>
    /// <param name="variables">The variables, each name with its value.</param>
    public static EnvironmentVariables Of(PlatformId platform, IEnumerable<KeyValuePair<string, string>> variables)
        => new(StringComparer.FromComparison(NamesOn(platform)), variables);

    /// <summary>
    /// Each of <paramref name="configured"/> this environment holds as configured - its variable here, under any spelling
    /// its names take for it, with exactly that value - by its name and its value as configured, in their order: what of a
    /// configured layer still stands in it, where nothing laid over that layer set the variable otherwise. The one reading
    /// of what a configured layer still holds, for a leg's host env (<see cref="LegEnvironment.HeldAsConfigured"/>) and a
    /// test invocation's own env (<see cref="Testing.TestInvocationResolver.CommandFor"/>) alike: what a run in the tree
    /// hands through the commit, so a value something else set - a developer environment's PATH, a core count - is handed
    /// as it was set.
    /// </summary>
    /// <param name="configured">The configured layer, each variable's name with its value as configured.</param>
    public EnvironmentVariables Holding(IEnumerable<KeyValuePair<string, string>> configured)
    {
        ArgumentNullException.ThrowIfNull(configured);

        return new(configured.Where(variable => TryGetValue(variable.Key, out var held) && string.Equals(held, variable.Value, StringComparison.Ordinal)));
    }

    /// <summary>
    /// The environment a process is started with, of <paramref name="variables"/> in order, read-only: its names compared by
    /// <see cref="ConfiguredNames"/>, a later one standing over an earlier one of the same name in any case with its spelling,
    /// as <see cref="Set"/> puts one, and a variable without a value one the process starts without. The one merge of what a
    /// start is given (<see cref="Execution.PhaseEnvironment"/>): read-only, so no caller writes a variable past the rule, and
    /// the harness's own variables go in as its last layer.
    /// </summary>
    /// <param name="variables">The variables, each name with its value.</param>
    internal static IReadOnlyDictionary<string, string?> Started(IEnumerable<KeyValuePair<string, string?>> variables)
    {
        ArgumentNullException.ThrowIfNull(variables);

        var started = new Dictionary<string, string?>(ConfiguredNames);

        foreach (var (name, value) in variables)
        {
            Put(started, name, value);
        }

        return started.AsReadOnly();
    }

    /// <summary>
    /// Sets <paramref name="name"/> to <paramref name="value"/>, in place of a value of the same variable held under any
    /// spelling its names take for it: the spelling set is the one kept, as the later layer is the one that says what a
    /// program reads. Every write of a variable here is this one.
    /// </summary>
    /// <param name="name">The variable's name, as spelt.</param>
    /// <param name="value">Its value.</param>
    public void Set(string name, string value)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(value);

        Put(_variables, name, value);
    }

    /// <summary>
    /// Puts <paramref name="value"/> under <paramref name="name"/> in <paramref name="variables"/>, in place of a value held
    /// under any spelling its names take for the same variable: the spelling put is the one kept. The one rule of every write
    /// of a variable, <see cref="Set"/>'s and <see cref="Started"/>'s.
    /// </summary>
    /// <param name="variables">The variables, each value by its name.</param>
    /// <param name="name">The variable's name, as spelt.</param>
    /// <param name="value">Its value.</param>
    private static void Put<TValue>(Dictionary<string, TValue> variables, string name, TValue value)
    {
        variables.Remove(name);
        variables[name] = value;
    }

    /// <summary>
    /// <see cref="Set"/>, under the name a collection initializer adds a variable by: a later pair stands over an earlier one
    /// of the same variable, its spelling with it.
    /// </summary>
    /// <param name="name">The variable's name, as spelt.</param>
    /// <param name="value">Its value.</param>
    public void Add(string name, string value) => Set(name, value);

    /// <summary>Removes the variable <paramref name="name"/> names, under any spelling its names take for it.</summary>
    /// <param name="name">The variable's name, as spelt.</param>
    /// <returns>Whether it held one.</returns>
    public bool Remove(string name) => _variables.Remove(name);

    /// <summary>Whether it holds the variable <paramref name="name"/> names, under any spelling its names take for it.</summary>
    /// <param name="name">The variable's name, as spelt.</param>
    public bool ContainsKey(string name) => _variables.ContainsKey(name);

    /// <summary>The value of the variable <paramref name="name"/> names, under any spelling its names take for it.</summary>
    /// <param name="name">The variable's name, as spelt.</param>
    /// <param name="value">Its value, where it holds one.</param>
    /// <returns>Whether it holds one.</returns>
    public bool TryGetValue(string name, [MaybeNullWhen(false)] out string value) => _variables.TryGetValue(name, out value);

    /// <summary>Its variables, each name as it was last set with its value.</summary>
    public Dictionary<string, string>.Enumerator GetEnumerator() => _variables.GetEnumerator();

    /// <inheritdoc />
    IEnumerator<KeyValuePair<string, string>> IEnumerable<KeyValuePair<string, string>>.GetEnumerator() => GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <inheritdoc />
    void ICollection<KeyValuePair<string, string>>.Add(KeyValuePair<string, string> item) => Set(item.Key, item.Value);

    /// <inheritdoc />
    void ICollection<KeyValuePair<string, string>>.Clear() => _variables.Clear();

    /// <inheritdoc />
    bool ICollection<KeyValuePair<string, string>>.Contains(KeyValuePair<string, string> item)
        => ((ICollection<KeyValuePair<string, string>>)_variables).Contains(item);

    /// <inheritdoc />
    void ICollection<KeyValuePair<string, string>>.CopyTo(KeyValuePair<string, string>[] array, int arrayIndex)
        => ((ICollection<KeyValuePair<string, string>>)_variables).CopyTo(array, arrayIndex);

    /// <inheritdoc />
    bool ICollection<KeyValuePair<string, string>>.Remove(KeyValuePair<string, string> item)
        => ((ICollection<KeyValuePair<string, string>>)_variables).Remove(item);
}
