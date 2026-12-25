using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Secrets;

/// <summary>One name the configuration appoints a value of the slot for, with what it holds and who appoints it.</summary>
/// <param name="Name">The variable's name, as the slot holds it.</param>
/// <param name="By">Who appoints it, as a refusal names them - for instance <c>provider 'zai'</c>.</param>
/// <param name="What">What its value is, as a refusal asks for it - for instance <c>the Z.AI API key</c>.</param>
/// <param name="Under">The key of <paramref name="By"/>'s entry that appoints it, as a refusal names it - for instance <c>apiKeyNames</c>; <see langword="null"/> where none does.</param>
/// <param name="Secret">Whether what it holds is a credential, which only its owner may read; the default, for every key.</param>
public sealed record AppointedKey(string Name, string By, string What, string? Under, bool Secret = true);

/// <summary>What reading the slot found: the names it holds, each with the file that declares it - and never a value.</summary>
/// <param name="Files">Every file of the slot, in the order they are read.</param>
/// <param name="Names">The names the slot declares holding something, in the order their files were read.</param>
/// <param name="Origins">The file each name was declared in.</param>
/// <param name="Problems">Every problem the files have, in the order they were found; empty where they read.</param>
public sealed record AgentSlotPresent(
    IReadOnlyList<string> Files,
    IReadOnlyList<string> Names,
    IReadOnlyDictionary<string, string> Origins,
    IReadOnlyList<string> Problems)
{
    /// <summary>
    /// Why each appointed name the slot holds cannot be used, by the name as the configuration appoints it: the refusal a run
    /// that needs its value is given (<see cref="AgentKeyStore.Value"/>), naming the file, who may reach it and the command
    /// that mends it, and never a value. None for a name the slot does not hold, and none asked of where no name was given.
    /// </summary>
    public IReadOnlyDictionary<string, string> Unusable { get; init; } = new Dictionary<string, string>();

    /// <summary>Whether a name is declared there, holding something.</summary>
    public bool Holds(string name) => Names.Contains(name, EnvironmentVariables.ConfiguredNames);

    /// <summary>Whether a name is declared there, holding something a run is given.</summary>
    public bool Gives(string name) => Holds(name) && !Unusable.ContainsKey(name);
}

/// <summary>One key asked of the slot: its value, or the one thing to fix.</summary>
/// <param name="Value">The key's value, where the slot declares one that holds something; null otherwise.</param>
/// <param name="Problem">The refusal where the slot does not answer the key: its own sentence, never a value; null where it answers.</param>
public sealed record AgentKeyAnswer(string? Value, string? Problem);

/// <summary>
/// The agent clients' key slot, beside the host items' own store: the names the configuration appoints are read from
/// the git-ignored directory of dotenv files <c>.harness-config/workflows/.env/</c> - every file merged by the one
/// rule for such a directory - and from nowhere else. No key or setting is ever read from the process environment.
/// </summary>
/// <remarks>
/// <para>
/// What a name holds never leaves through <see cref="Present"/>: a listing asks which names are there, and which of them
/// a run could use (<see cref="AgentSlotPresent.Unusable"/>), and the answer holds names, files and reasons alone - a line whose name is no variable's name said by its number, never by its text - so
/// nothing the tool writes for a person to read could carry a value. A value is answered only to the one that runs
/// with it, through <see cref="Value"/>, which also asks who may reach the file it was declared in: the one rule of
/// <see cref="ItemEnvironment.Unprotected"/>, the host items' own, asked of the file each name came from with the kind
/// of each name the configuration appoints.
/// </para>
/// <para>
/// A name the slot holds that nothing appoints is not refused: the slot is the main checkout's and serves every tree,
/// and a branch whose configuration appoints one name more must not stop the others. A missing key is refused by the
/// one that needs the value, with the sentence <see cref="Missing"/> builds - the one builder of it, asked by name or
/// by a provider's whole list.
/// </para>
/// </remarks>
public sealed partial class AgentKeyStore(IFileSystem fileSystem, IFilePermissions filePermissions, IHostPlatform platform)
{
    /// <summary>
    /// The shape of a variable's name, as a problem says it: what the configuration appoints and what the slot holds, a
    /// name and never a key.
    /// </summary>
    public const string VariableNameShape = "[A-Z][A-Z0-9_]*";

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly ItemEnvironment _environment = new(fileSystem, filePermissions);
    private readonly IHostPlatform _platform = platform;

    /// <summary>
    /// Whether <paramref name="name"/> is a variable's name (<see cref="VariableNameShape"/>): the one rule a provider's
    /// <c>apiKeyNames</c> are held to where the configuration is read, and the slot's names where it is.
    /// </summary>
    /// <param name="name">The name.</param>
    public static bool IsVariableName(string name) => VariableName.IsMatch(name);

    private static readonly System.Text.RegularExpressions.Regex VariableName = Text.LinearRegex.Compile("^[A-Z][A-Z0-9_]*$");

    /// <summary>What a provider's key holds, as a refusal asks for it: the company's own name, whose API it is.</summary>
    public static string WhatHolds(AgentProviderConfig provider)
        => provider.Type switch
        {
            "anthropic" => "the Anthropic API key",
            "zai" => "the Z.AI API key",
            _ => $"a key of '{provider.Name}'",
        };

    /// <summary>
    /// Which names the slot declares and which file declares each, with every problem its files have: never a value.
    /// The problems are the reader's own to report, together, in the order they were found.
    /// </summary>
    /// <param name="layout">The repository's layout: the slot is the main checkout's, so worktrees share it.</param>
    /// <param name="appointed">
    /// Every name the configuration appoints, where the reader says whether each can be used
    /// (<see cref="AgentSlotPresent.Unusable"/>), by the very rule its value is answered by (<see cref="Value"/>); null where
    /// it asks only which are there.
    /// </param>
    public AgentSlotPresent Present(HarnessLayout layout, IReadOnlyList<AppointedKey>? appointed = null)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var (present, declared) = Read(layout);

        if (appointed is null || present.Problems.Count > 0)
        {
            return present;
        }

        var held = new Held(present, declared, appointed);
        var unusable = new Dictionary<string, string>(EnvironmentVariables.ConfiguredNames);

        foreach (var key in appointed)
        {
            if (held.Declared(key.Name) is { } where && Refused(held, where) is { } why)
            {
                unusable[key.Name] = why;
            }
        }

        return present with { Unusable = unusable };
    }

    /// <summary>
    /// Every secret the slot holds that <paramref name="appointed"/> names, by its name: what everything kept is masked of. One
    /// whose file other users may read or change is among them - no run is given it (<see cref="Value"/>), and it is a secret all
    /// the same, which what is kept must not hold - and so is what a slot with a file that does not read holds in its others.
    /// </summary>
    /// <param name="layout">The repository, whose slot holds the secrets.</param>
    /// <param name="appointed">Every key the configuration appoints.</param>
    /// <exception cref="UntoldPathException">The way to a file of the slot passes a place this process cannot see past.</exception>
    public EnvironmentVariables Secrets(HarnessLayout layout, IReadOnlyList<AppointedKey> appointed)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(appointed);

        var held = new EnvironmentVariables(Read(layout).Declared.Where(pair => pair.Value.Length > 0).GroupBy(pair => pair.Key, EnvironmentVariables.ConfiguredNames).ToDictionary(named => named.Key, named => named.First().Value));
        var secrets = new EnvironmentVariables();

        foreach (var name in appointed.Where(key => key.Secret).Select(key => key.Name))
        {
            if (held.TryGetValue(name, out var value))
            {
                secrets[name] = value;
            }
        }

        return secrets;
    }

    /// <summary>
    /// One key's value, with the one rule of who may reach a file of values asked of the file that declares it
    /// (<see cref="ItemEnvironment.Unprotected"/>): whoever can change it can point a run at another key, and where it
    /// holds a secret - a name the configuration appoints as one, the asked name among them unless it is appointed as a
    /// setting - a key every account on the machine can read has already been shared. Blank is none, so a name written
    /// blank is as absent as one not written at all.
    /// </summary>
    /// <param name="layout">The repository's layout: the slot is the main checkout's, so worktrees share it.</param>
    /// <param name="appointed">Every name the configuration appoints, of providers, clients and web-search sources, each with its kind: the refusal of a missing name ends with the names the slot holds that none of them appoints, which is where a misspelt one shows.</param>
    /// <param name="name">The name asked, among <paramref name="appointed"/>; a name none of them appoints is taken for a secret.</param>
    public AgentKeyAnswer Value(HarnessLayout layout, IReadOnlyList<AppointedKey> appointed, string name)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(appointed);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var (present, declared) = Read(layout);

        if (present.Problems is [var problem, ..])
        {
            return new AgentKeyAnswer(null, problem);
        }

        var held = new Held(present, declared, appointed);

        if (held.Declared(name) is not { } where)
        {
            return new AgentKeyAnswer(null, Missing(present, appointed, [name], held.Of(name) ?? new(name, "the configuration", "its key's value", Under: null)));
        }

        return Refused(held, where) is { } why ? new AgentKeyAnswer(null, why) : new AgentKeyAnswer(declared[where], null);
    }

    /// <summary>
    /// The one owner of whether a name the slot holds can be used, whoever asks - the run that needs its value and the listing
    /// that says its state alike: why the file it was declared in refuses it, naming who may reach the file and the command
    /// that mends it; null where it can be used.
    /// </summary>
    /// <param name="held">What the slot holds, and who appoints it.</param>
    /// <param name="where">The name asked, as the slot declares it.</param>
    private string? Refused(Held held, string where)
    {
        var file = held.Present.Origins[where];

        return _environment.Unprotected(
            file,
            file,
            ItemEnvironment.HowToProtect(_platform, file),
            "and whoever can change it can point a run at another key",
            () => held.SecretBeside(where, file));
    }

    /// <summary>What the slot holds beside what the configuration appoints, each looked for by its name.</summary>
    /// <param name="present">Which names it holds, and the file of each.</param>
    /// <param name="declared">What each holds.</param>
    /// <param name="appointed">Every name the configuration appoints.</param>
    private sealed class Held(AgentSlotPresent present, IReadOnlyDictionary<string, string> declared, IReadOnlyList<AppointedKey> appointed)
    {
        private readonly Dictionary<string, AppointedKey> _appointed = appointed
            .GroupBy(key => key.Name, EnvironmentVariables.ConfiguredNames)
            .ToDictionary(named => named.Key, named => named.First(), EnvironmentVariables.ConfiguredNames);

        private readonly Dictionary<string, string> _names = declared
            .Where(pair => pair.Value.Length > 0)
            .GroupBy(pair => pair.Key, EnvironmentVariables.ConfiguredNames)
            .ToDictionary(named => named.Key, named => named.First().Key, EnvironmentVariables.ConfiguredNames);

        /// <summary>The first secret each file declares, made the first time one is asked for.</summary>
        private Dictionary<string, string>? _secrets;

        /// <summary>Which names the slot holds, and the file of each.</summary>
        public AgentSlotPresent Present => present;

        /// <summary>Who appoints <paramref name="name"/>; null where nothing does.</summary>
        public AppointedKey? Of(string name) => _appointed.GetValueOrDefault(name);

        /// <summary><paramref name="name"/> as the slot declares it, holding something; null where it declares none.</summary>
        public string? Declared(string name) => _names.GetValueOrDefault(name);

        /// <summary>
        /// The secret <paramref name="file"/> holds, <paramref name="asked"/> first: a name of the secret kind as the
        /// configuration appoints it - the asked one a secret too where nothing appoints it; null where it holds none.
        /// </summary>
        public string? SecretBeside(string asked, string file)
        {
            if (Of(asked) is null or { Secret: true })
            {
                return asked;
            }

            _secrets ??= _names.Values
                .Where(name => Of(name) is { Secret: true })
                .GroupBy(name => present.Origins[name], StringComparer.Ordinal)
                .ToDictionary(named => named.Key, named => named.First(), StringComparer.Ordinal);

            return _secrets.GetValueOrDefault(file);
        }
    }

    /// <summary>
    /// The slot, read once by the runner's one rule for a directory of dotenv files: every file merged, a name declared
    /// twice refused in the slot's own words, its placeholder no file of it, and each name held to a variable's name - a
    /// line that holds none said by its number alone, never by its text. A name written blank holds none, as it does
    /// where the value is read: a listing that called it present would say a machine had a key it has not.
    /// </summary>
    private (AgentSlotPresent Present, IReadOnlyDictionary<string, string> Declared) Read(HarnessLayout layout)
    {
        var directories = new DotEnvDirectories(
            _fileSystem,
            (name, first, again) => $"'{name}' is declared in '{first}' and in '{again}': a name is declared once",
            skipFile: HarnessLayout.GitKeepFileName,
            name: (IsVariableName, VariableNameShape));
        var declared = directories.Read(layout.WorkflowsEnvSlot);

        return (
            new AgentSlotPresent(
                directories.Files,
                [.. declared.Where(pair => pair.Value.Length > 0).Select(pair => pair.Key)],
                directories.Origins,
                directories.Problems),
            declared);
    }

    /// <summary>
    /// The one builder of the sentence that says a key no file of the slot declares: the names, who appoints them, what
    /// to add and what it holds, the steps that would read it where the asker names them, and the names the slot holds
    /// that nothing appoints - where a misspelt one shows. <c>validate-workflow</c> says it of every name a step's model
    /// would read and the slot lacks; a run that refuses a missing key will be refused with it.
    /// </summary>
    /// <param name="present">What the slot was read to hold.</param>
    /// <param name="appointed">Every name the configuration appoints, of providers, clients and web-search sources.</param>
    /// <param name="missing">The names to say, in the order their provider lists them.</param>
    /// <param name="of">Who appoints them and what they hold, as the sentence names both.</param>
    /// <param name="readBy">The steps that would read them, as the sentence names each; none where the asker names none.</param>
    public static string Missing(
        AgentSlotPresent present,
        IReadOnlyList<AppointedKey> appointed,
        IReadOnlyList<string> missing,
        AppointedKey of,
        IReadOnlyList<string>? readBy = null)
    {
        ArgumentNullException.ThrowIfNull(present);
        ArgumentNullException.ThrowIfNull(appointed);
        ArgumentNullException.ThrowIfNull(missing);
        ArgumentNullException.ThrowIfNull(of);

        var slot = HarnessLayout.WorkflowsEnvSlotRelative + "/";
        var unappointed = string.Join(", ", present.Names
            .Where(held => !appointed.Any(key => EnvironmentVariables.ConfiguredNames.Equals(key.Name, held))));
        var one = missing.Count == 1;
        var declared = ReportText.Listed(missing.Select(name => $"'{name}'"), "or");
        var add = ReportText.Listed(missing.Select(name => $"{name}="), "or");

        return $"no file under '{slot}' declares {declared}, the name{(one ? string.Empty : "s")} {of.By} appoints "
            + $"for its {(of.Secret ? "key" : "setting")}{(one ? string.Empty : "s")}{(of.Under is { } under ? $" (its {under})" : string.Empty)}; add {add} to a file there, holding {of.What} "
            + $"(it is read from this slot and nowhere else)"
            + (readBy is not [_, ..] ? string.Empty : $". The steps that would read {(one ? "it" : "one of them")}: {string.Join(", ", readBy)}")
            + (unappointed.Length == 0 ? string.Empty : $". Declared there and appointed by nothing: {unappointed}");
    }
}
