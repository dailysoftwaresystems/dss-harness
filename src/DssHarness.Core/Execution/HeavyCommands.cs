using System.Collections.Immutable;
using System.Text.Json;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Execution;

/// <summary>
/// Where a command starts, as what tells a heavy program reads it (<see cref="HeavyCommands"/>): the directory it starts in,
/// the tree it works in, the operating system, the files there and the environment it starts with.
/// </summary>
/// <param name="Start">Where it starts, whole.</param>
/// <param name="Tree">The tree it works in, whole: what a runner's files are read from through no link, where they are below it.</param>
/// <param name="Platform">The operating system it starts on, as a configuration names it.</param>
/// <param name="Files">The file system its files are on.</param>
/// <param name="Variable">What a variable of the environment it starts in holds; <see langword="null"/> where none sets it.</param>
/// <param name="Variables">Every variable of that environment, by its name as it is spelled there and what it holds.</param>
/// <param name="Assigned">
/// The variables the command's own configuration assigns it - a runner's and its step's env, with what its action's
/// predefined steps fill between them, as the step is handed them; a set-up's own - beside the environment this tool was
/// started with; none where it assigns none. One that chooses what runs and hands code (<see cref="ProgramVariables"/>)
/// makes the command heavy (<see cref="HeavyCommands.Read"/>).
/// </param>
public sealed record CommandPlace(
    string Start,
    string Tree,
    string Platform,
    IFileSystem Files,
    Func<string, string?> Variable,
    Func<IEnumerable<KeyValuePair<string, string?>>> Variables,
    IReadOnlyDictionary<string, string?>? Assigned = null)
{
    /// <summary>The operating system it starts on, as a configuration names it: by its rule for names the environment's are told apart.</summary>
    public string Platform
    {
        get;
        init => (field, Spelt) = (value, SpeltIn(Variables, value));
    } = Platform;

    /// <summary>Every variable of that environment, by its name as it is spelled there and what it holds.</summary>
    public Func<IEnumerable<KeyValuePair<string, string?>>> Variables
    {
        get;
        init => (field, Spelt) = (value, SpeltIn(value, Platform));
    } = Variables;

    /// <summary>
    /// How that environment spells each variable it holds, and the set of the casings of one a program reads in any letter
    /// case it holds, by the number the line knows that set by (<see cref="HeldNames"/>). Gone through once for a line, at the
    /// first command that asks: every place of the line carries it, the heavy reading's and a set-up's confinement's alike.
    /// </summary>
    private Lazy<HeldNames> Spelt { get; init; } = SpeltIn(Variables, Platform);

    /// <summary>
    /// The wrapper before its command that hands it an environment no reading tells (<see cref="ProgramRow.HandsOn"/>:
    /// sudo's reset, envdir's files, a wrapper whose source is not read for it), or the package manager that runs the script
    /// it stands in, where the <c>NAME=value</c> words it begins with leave which variable holds what untold (on Windows, a
    /// name in another letter case than the one it is held in, <see cref="Given"/>): each variable read past it unread - pnpm's
    /// check of the project's dependencies read as installing (<see cref="Runner"/>), the workspace a variable may name
    /// untold (<see cref="Sought"/>), and the directory one may move a package manager to (<see cref="Placed"/>), a Windows
    /// short name's PATH untold (<see cref="LongName"/>). No recognition asks it: a
    /// strategy and an adapter tell a command by its words alone (<see cref="HeavyCommands.Of"/>). None where each wrapper
    /// before it hands on one told (<see cref="Past"/>).
    /// </summary>
    public string? Unheard { get; private init; }

    /// <summary>
    /// The line's own environment and what the words of the wrappers before its command set, unset or cleared in it
    /// (<see cref="Past"/>); none where none changed it.
    /// </summary>
    private HandedVariables? Handing { get; init; }

    /// <summary>
    /// The PATH the wrapper right before its command looks that command's program up on by its name, where a word of it names
    /// one (<see cref="EnvironmentHanding.Searching"/>: the BSD env's <c>-P</c>): told whatever environment it hands on, and
    /// for that program alone - what it starts by a name is looked up on the PATH of this place's environment. None where none
    /// does (<see cref="Past"/>). No Windows short name asks it (<see cref="LongName"/>): no env there has such an option.
    /// </summary>
    internal string? Searched { get; private init; }

    /// <summary>
    /// The home the system keeps for the account the command starts as (<see cref="IHostPlatform.AccountHome"/>), where its
    /// program looks for its own settings with no variable naming a home: this tool's own account's, whose processes start
    /// as it does. None where the system keeps none, where nobody told it, and past a wrapper that may start its command as
    /// another account (<see cref="Past"/>) - then a place below it cannot be told, which its reader says
    /// (<see cref="RunnerStart.PnpmChecked"/>).
    /// </summary>
    public string? AccountHome { get; init; }

    /// <summary>
    /// What one reading asks of the environments its commands start with (<see cref="EnvironmentAsks"/>), where the reading
    /// tells one from another by them (<see cref="Heard"/>); none kept where <see langword="null"/>.
    /// </summary>
    internal EnvironmentAsks? Asks { get; init; }

    /// <summary>
    /// What the one check this place is read for keeps of the project and settings files it read, each read once for it
    /// however many commands of its line ask (<see cref="Runner"/>); none where each ask reads them anew.
    /// </summary>
    internal ProjectScripts? Scripts { get; init; }

    /// <summary>What the variable <paramref name="name"/> holds here, the ask kept (<see cref="Asks"/>): the one way a reading asks a variable of this place.</summary>
    /// <param name="name">The variable's name.</param>
    private string? Held(string name)
    {
        Asks?.Named(name);

        return Variable(name);
    }

    /// <summary>
    /// The casing of the variable <paramref name="name"/> that runs its program's command elsewhere here, with what it holds,
    /// for a program that reads it in any letter case (<see cref="OptionVariable.AnyCase"/>: npm) - the first by its name of
    /// those that do; none where no casing held does - the ask kept (<see cref="Asks"/>): one thing asked, whatever the
    /// casings.
    /// </summary>
    /// <param name="name">The variable's name, in any letter case.</param>
    private KeyValuePair<string, string>? HeldInAnyCase(string name)
    {
        Asks?.InAnyCase(name);

        return Carried.Moving(name);
    }

    /// <summary>
    /// Whether some casing of the variable <paramref name="name"/> holds text here, for a program that reads it in any letter
    /// case (<see cref="OptionVariable.AnyCase"/>: npm, whose variable so stands over its settings files,
    /// <see cref="Configured"/>), the ask kept (<see cref="Asks"/>) as <see cref="HeldInAnyCase"/> keeps it: what both read is
    /// the one record of the variable's casings (<see cref="HeldNames.Casings"/>).
    /// </summary>
    /// <param name="name">The variable's name, in any letter case.</param>
    private bool HoldsTextInAnyCase(string name)
    {
        Asks?.InAnyCase(name);

        return Carried.HoldsText(name);
    }

    /// <summary>
    /// How many casings of the variable <paramref name="name"/> hold text here, for a program that reads it in any letter
    /// case (<see cref="OptionVariable.AnyCase"/>), the ask kept (<see cref="Asks"/>) as <see cref="HeldInAnyCase"/> keeps it:
    /// more than one, and which of them the program takes cannot be told.
    /// </summary>
    /// <param name="name">The variable's name, in any letter case.</param>
    private int TextsInAnyCase(string name)
    {
        Asks?.InAnyCase(name);

        return Carried.Texts(name);
    }

    /// <summary>
    /// Whether the casings of the variable <paramref name="name"/> here disagree, for a program that reads it in any letter
    /// case (<see cref="OptionVariable.AnyCase"/>): one runs its command elsewhere and another holds what does not, so which
    /// it takes - the last in an order no reading tells - decides; the ask kept (<see cref="Asks"/>) as
    /// <see cref="HeldInAnyCase"/> keeps it.
    /// </summary>
    /// <param name="name">The variable's name, in any letter case.</param>
    private bool ApartInAnyCase(string name)
    {
        Asks?.InAnyCase(name);

        return Carried.Apart(name);
    }

    /// <summary>
    /// The variable <paramref name="name"/> as this place's environment spells it (<see cref="HandedVariables.Spelling"/>):
    /// the name a reason says, which on a system that takes two letter cases for one may be another than the one a reading
    /// asked by - pnpm's <c>pnpm_config_dir</c>, found on Windows by asking <c>PNPM_CONFIG_DIR</c>; <paramref name="name"/>
    /// itself where none is held, or one is held in two spellings.
    /// </summary>
    /// <param name="name">The variable's name, as a reading asks it.</param>
    private string SpeltHere(string name) => Carried.Spelling(name) ?? name;

    /// <summary>The home of the account the command starts as here (<see cref="AccountHome"/>), the ask kept (<see cref="Asks"/>): the one way a reading asks it of this place.</summary>
    private string? HeldHome()
    {
        Asks?.Home();

        return AccountHome;
    }

    /// <summary>
    /// This place as a reading that asks <paramref name="asks"/> of it and nothing else hears it, against the one its line
    /// starts in: whether the home of the account its command starts as is told, where that is asked - no two that are told
    /// differ in one line, for nothing in it tells another's (<see cref="Past"/>); each variable asked that a word of the
    /// wrappers before its command changed, with the number what it holds now is known by (<see cref="EnvironmentAsks.Known"/>),
    /// so a long value costs nothing at each run of a script it is handed to - one read in any letter case by the number of
    /// the whole set of its casings with what each holds (<see cref="CasingSets"/>), for a later word may unset any one of
    /// them, the number made as each word was applied, so it is written whatever the casings - and whether one cleared them
    /// all; and the one answer of every environment no reading tells (<see cref="Unheard"/>). The same for two places of one
    /// line where each of those holds the same in both. What else a reading asks of a place is where it starts, which its
    /// script tells, or one for the whole line. Each thing asked looked at once: the table's fixed count of names, whatever
    /// the casings a line writes.
    /// </summary>
    /// <param name="asks">What is asked.</param>
    internal string Heard(EnvironmentAsks asks)
    {
        ArgumentNullException.ThrowIfNull(asks);

        var account = asks.HomeAsked && AccountHome is null ? "~" : string.Empty;

        if (Unheard is not null)
        {
            return $"{account}?";
        }

        if (Handing is not { } handing)
        {
            return account;
        }

        var heard = new System.Text.StringBuilder(account).Append(handing.Cleared ? "-" : string.Empty);
        var names = asks.Names;

        for (var at = 0; at < names.Count; at++)
        {
            Work.Step();

            var now = Variable(names[at]);

            if (!string.Equals(now, handing.Line(names[at]), StringComparison.Ordinal))
            {
                heard.Append(at).Append(now is null ? "!" : $"={asks.Known(now)},");
            }
        }

        var folded = asks.NamesInAnyCase;

        for (var at = 0; at < folded.Count; at++)
        {
            Work.Step();

            var now = handing.Casings(folded[at]);

            if (now != handing.LinesCasings(folded[at]))
            {
                heard.Append('i').Append(at).Append('=').Append(now).Append(',');
            }
        }

        return heard.ToString();
    }

    /// <summary>
    /// This place as the command <paramref name="wrapper"/> runs starts in it, by the wrapper's row
    /// (<see cref="ProgramRow.HandsOn"/>): the environment the wrapper hands on - kept where it keeps it; changed as its own
    /// words say where its row reads them so (<see cref="CommandStart.Handed"/>: env's <c>-i</c>, lone <c>-</c>, <c>-u</c>,
    /// <c>NAME=value</c>), applied as coreutils' and FreeBSD's env apply them - cleared, else each variable unset, then each
    /// assigned in its order - over what the wrappers before it handed on (<see cref="Given"/>); and unread past it otherwise
    /// (<see cref="Unheard"/>) - its words unread, a wrapper that may change it some other way, or one whose word names a
    /// variable in another letter case than it is held in on a system that takes the two for one
    /// (<see cref="HandedVariables.Told"/>) - but where one of its
    /// words clears it, which tells it again. The account it runs as stays told only past one that hands on an environment
    /// told and starts its command as its own account (<see cref="AccountHome"/>, <see cref="EnvironmentHanding.AnyAccount"/>):
    /// sudo's command runs as another, whatever an env after it clears. The PATH its program alone is looked up on is the one
    /// this wrapper's words name, or none, never one before it (<see cref="Searched"/>). The one carrying of a place past a wrapper, which the heavy reading
    /// (<see cref="HeavyCommands"/>) and a set-up's confinement both walk. Each of its words applied once, each variable read
    /// after it found in one look: linear in the line.
    /// </summary>
    /// <param name="wrapper">The wrapper's name, as its line names it.</param>
    /// <param name="row">The wrapper's row.</param>
    /// <param name="start">Where its row read its command to begin, with what its words hand it.</param>
    internal CommandPlace Past(string wrapper, ProgramRow row, CommandStart start)
    {
        ArgumentNullException.ThrowIfNull(wrapper);
        ArgumentNullException.ThrowIfNull(row);

        // The PATH a word before it named is for this wrapper's own program, never for its command.
        if (Searched is not null)
        {
            return (this with { Searched = null }).Past(wrapper, row, start);
        }

        if (row.HandsOn is { Keeps: true } kept)
        {
            return kept.AnyAccount ? this with { AccountHome = null } : this;
        }

        if (row.HandsOn is null || start.Handed is not { } handed)
        {
            return this with { Unheard = Unheard ?? wrapper, AccountHome = null };
        }

        return Given(handed, wrapper) with { Searched = handed.Searched };
    }

    /// <summary>
    /// This place as a command starts in it that is handed its environment changed as <paramref name="handed"/> says:
    /// cleared, else each variable unset, then each assigned in its order, over what was handed on before - the one applying
    /// of it, for a wrapper's own words (<see cref="Past"/>: env's) and for those a package script's text begins with, which
    /// the shell its manager hands it to gives the script's program alike (<see cref="PlainWords.Assignments"/>). Unread
    /// (<see cref="Unheard"/>) where a word names a variable in another letter case than it is held in on a system that
    /// takes the two for one, and where it was before, but where it is cleared.
    /// </summary>
    /// <param name="handed">How the environment is changed.</param>
    /// <param name="by">What changes it, as a reading says it: the wrapper, the package manager that runs the script.</param>
    internal CommandPlace Given(HandedEnvironment handed, string by)
    {
        ArgumentNullException.ThrowIfNull(handed);
        ArgumentNullException.ThrowIfNull(by);

        if (Unheard is not null && !handed.Cleared)
        {
            return this;
        }

        var now = Carried;

        if (handed.Cleared)
        {
            now = now.Emptied();
        }

        foreach (var (name, value) in handed.Unset.Select(name => (name, (string?)null)).Concat(handed.Set.Select(pair => (pair.Key, (string?)pair.Value))))
        {
            Asks?.Changed(name);

            if (!now.Told(name))
            {
                return this with { Unheard = by };
            }

            now = now.Given(name, value);
        }

        return this with { Unheard = null, Handing = now, Variable = now.Variable, Variables = now.Variables };
    }

    /// <summary>The environment its command starts with, as the words before it handed it on (<see cref="Given"/>): the line's own where none changed it.</summary>
    private HandedVariables Carried
        => Handing ?? new HandedVariables(
            Variable,
            Variables,
            Cleared: false,
            ImmutableDictionary.Create<string, string?>(StringComparer.FromComparison(EnvironmentVariables.NamesOnNamed(Platform))),
            Spelt,
            HeldNames.NoCasings);

    /// <summary>The variables of <paramref name="lines"/>, an environment on <paramref name="platform"/>, as it spells them (<see cref="Spelt"/>), gone through once, when first asked.</summary>
    /// <param name="lines">Every variable of it.</param>
    /// <param name="platform">The operating system it is of, as a configuration names it.</param>
    private static Lazy<HeldNames> SpeltIn(Func<IEnumerable<KeyValuePair<string, string?>>> lines, string platform)
        => new(() =>
        {
            var spelt = new Dictionary<string, string?>(StringComparer.FromComparison(EnvironmentVariables.NamesOnNamed(platform)));
            var sets = new CasingSets();
            var casings = HeldNames.NoCasings;

            foreach (var (name, value) in lines())
            {
                Work.Step();

                if (value is null)
                {
                    continue;
                }

                if (!spelt.TryAdd(name, name) && !string.Equals(spelt[name], name, StringComparison.Ordinal))
                {
                    spelt[name] = null;
                }

                if (ProgramTable.MovingInAnyCase.ContainsKey(name))
                {
                    casings = casings.SetItem(name, sets.With(casings.GetValueOrDefault(name, CasingSets.None), name, value));
                }
            }

            return new HeldNames(spelt, casings, sets);
        });

    /// <summary>
    /// The program <paramref name="word"/> names, as the machine the command runs on names it: a Windows short name
    /// (<see cref="ProgramTable.ShortNamed"/>) as the long name it stands for - by the one owner of it
    /// (<see cref="ProgramFiles.LongName"/>), over the files, the PATH the wrappers before its command hand it and the system
    /// of this place - and any other word, and each on a system that gives no short names, as it is; null where a short
    /// name's long name is not found, or past a wrapper that hands an environment no reading tells (<see cref="Unheard"/>),
    /// whose PATH it is found on cannot be told. Asked by the heavy reading and a set-up's confinement alike.
    /// </summary>
    /// <param name="word">The word that names the program.</param>
    /// <exception cref="UntoldPathException">
    /// Where the file of a program named by a Windows short name leads cannot be told past a place
    /// (<see cref="ProgramFiles.LongName"/>): raised as it came, never read as a long name not found, so the one owner of
    /// an untold place (<see cref="KnownCauses.RefusalOfTheRun"/>, <see cref="KnownCauses.Meaning"/>) ends the command
    /// refused, naming the place - never a defect.
    /// </exception>
    public string? LongName(string word)
        => !PlatformNames.Same(Platform, PlatformNames.Windows) || !ProgramTable.ShortNamed(word) ? word
            : Unheard is null ? ProgramFiles.LongName(word, Start, Files, Held("PATH"), windows: true)
            : null;

    /// <summary>
    /// <paramref name="moved"/> - the move of a program of <paramref name="row"/> as its words say it
    /// (<see cref="ProgramTable.DirectoryOf"/>) - with what its environment here says of it beside them
    /// (<see cref="DirectoryMoves.Variables"/>): one of its variables that gives it an option that runs its command elsewhere
    /// makes where that is untold, saying the variable (<see cref="DirectoryMoves.MovedBy"/>,
    /// <see cref="DirectoryMoved.BesideWords"/>) - pnpm's <c>PNPM_CONFIG_DIR</c>, which moves the project it reads and not, as its <c>--dir</c> does, where it looks for
    /// its workspace and its settings; one that names the directory passed
    /// over where a word of it names one, which stands over it; one read in any letter case by whichever of its casings here
    /// says so (<see cref="HeldInAnyCase"/>). Past a wrapper that hands an environment no reading tells
    /// (<see cref="Unheard"/>), one may be set: read so by the heavy reading, a wait at most, and not by a set-up's
    /// confinement (<see cref="PlacedFrom"/>), whose refusal
    /// would name a variable nobody set. A move its words make untold already is kept (<see cref="DirectoryMoved.Untold"/>:
    /// a cause other than the options that choose its workspace's packages). One of those a variable gives (npm's
    /// <c>npm_config_workspace</c>, <c>npm_config_workspaces</c>, <c>npm_config_include_workspace_root</c>) is read into what
    /// chooses them (<see cref="DirectoryMoved.Selected"/>) where no word gives its option, which stands over it - a value
    /// taken where one casing alone holds text, untold where two do; the flag that chooses every package untold where its
    /// casings disagree (<see cref="ApartInAnyCase"/>); the flag that adds the workspace's own project set by any casing
    /// that sets it, which adds packages alone - and where it runs
    /// its command by them said by the first that chooses some (<see cref="WorkspacesSelected.Said"/>), never the one that
    /// adds the workspace's own project. Each variable asked once, whatever its casings: the fixed count of names the row
    /// gives.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="moved">The move its words make.</param>
    /// <param name="unheardMoves">Whether an environment no reading tells is read as moving it.</param>
    internal DirectoryMoved Placed(ProgramRow row, DirectoryMoved moved, bool unheardMoves)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(moved);

        if (moved.Untold is not null || row.Moves is not { Variables: [var first, ..] variables } moves)
        {
            return moved;
        }

        if (Unheard is { } unheard)
        {
            return unheardMoves
                ? Untold($"where its {first.Names[0]} may say, in the environment '{unheard}' hands it, which no reading tells")
                : moved;
        }

        var selecting = moves.Selecting;
        var selected = moved.Selected;

        foreach (var variable in variables)
        {
            var names = moves.Options.Contains(variable.Option, StringComparer.Ordinal);
            var choosing = selecting?.Options.Contains(variable.Option, StringComparer.Ordinal) == true;

            // A word stands over a variable of its option.
            if ((names && moved.Values.Count > 0) || (choosing && selected?.Gives(selecting!, variable.Option) == true))
            {
                continue;
            }

            foreach (var name in variable.Names)
            {
                Work.Step();

                if ((variable.AnyCase ? HeldInAnyCase(name) : Moving(variable.Option, name)) is not var (spelt, value))
                {
                    continue;
                }

                if (!choosing)
                {
                    return Untold(names ? $"in the directory its {spelt} names, '{value}'" : $"{moves.Untold?.Said}, given '{spelt}={value}'");
                }

                // One that chooses its workspace's packages, read beside the words' (WorkspacesSelected): a list of one value
                // (npm skips a variable that holds none), a flag set. Held in two letter cases, which npm takes the last of in
                // an order no reading tells: the list's value untold, and the flag that chooses every package where the casings
                // disagree, for set it drops the root's own project and unset it keeps that alone - neither the more packages;
                // but the flag that adds the root's own project, set by any casing that sets it, which adds packages alone.
                var now = selected ?? new WorkspacesSelected();

                selected = variable.Option == selecting!.Named ? now with { Named = [value] }
                    : variable.Option == selecting.All ? now with { All = true }
                    : now with { WithRoot = true };

                if (variable.AnyCase && (variable.Option == selecting.Named ? TextsInAnyCase(name) > 1 : variable.Option == selecting.All && ApartInAnyCase(name)))
                {
                    selected = selected with { Untold = selected.Untold ?? $"its {name} is held in more than one letter case, which npm takes is untold" };
                }

                if (variable.Option != selecting.WithRoot)
                {
                    selected = selected with { Said = selected.Said ?? $"{moves.Untold?.Said}, given '{spelt}={value}'" };
                }

                break;
            }
        }

        return moved with { Selected = selected };

        KeyValuePair<string, string>? Moving(string option, string name)
            => Held(name) is { } value && row.MovedBy(option, value) ? KeyValuePair.Create(SpeltHere(name), value) : null;

        DirectoryMoved Untold(string said) => moved with { Untold = said, BesideWords = true };
    }

    /// <summary>
    /// <paramref name="moved"/> - the move of a program of <paramref name="row"/> as its words and its environment say it
    /// (<see cref="Placed"/>) - with what the settings files it reads of its project from here say of it beside them
    /// (<see cref="DirectoryMoves.Settings"/>, read by <see cref="ManagerSettings"/>): one that gives it an option that runs
    /// its command elsewhere makes where that is untold, as a variable that does, saying the setting and its file - npm's
    /// <c>global=true</c> in the project's <c>.npmrc</c> - and so one no reading tells, saying why: a value filled from a
    /// variable, a file there that cannot be read. One that chooses the packages of its workspace (npm's <c>workspace</c>
    /// and <c>workspaces</c>, <see cref="MovingSetting.Values"/>) is read into what chooses them
    /// (<see cref="DirectoryMoved.Selected"/>) as a variable of its option is, its words said where they run its command
    /// (<see cref="WorkspacesSelected.Said"/>) - what it chooses untold where its file lies outside the tree, whose values no
    /// commit holds. One that names the directory passed over where a word of it names one; one
    /// whose option a variable here gives what leaves the command where it is passed over too - one npm reads in any letter
    /// case in whichever casing holds text (<see cref="HoldsTextInAnyCase"/>) - for npm and pnpm take a
    /// variable over a file. A word that does so (npm's <c>--no-workspaces</c>) is not read as standing over either, the
    /// cautious side. A move untold already is kept; a setting of the options that choose its workspace's packages a word
    /// or a variable of the same option stands over (<see cref="WorkspacesSelected.Gives"/>), and any other makes it so as
    /// above; one that adds the workspace's own project (npm's <c>include-workspace-root</c>) moves
    /// nothing, and is read as set (<see cref="WorkspacesSelected.WithRoot"/>), the more packages. The one reading of it, for the
    /// heavy reading and a set-up's confinement (<see cref="PlacedFrom"/>) alike.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="moved">The move its words and its environment make, from here.</param>
    /// <param name="npm">Where npm takes its root for the command (<see cref="NpmRooted"/>); worked out from <paramref name="moved"/> where none is given.</param>
    /// <exception cref="UntoldPathException">
    /// Where the links on the way to the directory it reads its words in lead cannot be told past a place, as
    /// <see cref="Project"/> raises it.
    /// </exception>
    internal DirectoryMoved Configured(ProgramRow row, DirectoryMoved moved, Lazy<NpmRoot>? npm = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(moved);

        if (moved.Untold is not null || row.Moves is not { Settings: not null } moves)
        {
            return moved;
        }

        foreach (var setting in ManagerSettings.Moving(row, Runner(Moved(moved).Start, moved.Alone, npm ?? NpmRooted(moved))))
        {
            Work.Step();

            var (option, said, file) = setting;

            if (option is not null && ((moved.Values.Count > 0 && moves.Options.Contains(option, StringComparer.Ordinal)) || Given(option)
                || (moves.Selecting is { } given && moved.Selected?.Gives(given, option) == true)))
            {
                continue;
            }

            // One that adds the workspace's own project to the packages chosen moves nothing itself: read as set, the more
            // packages, where nothing stands over it.
            if (option is not null && option == moves.Selecting?.WithRoot)
            {
                moved = moved with { Selected = (moved.Selected ?? new WorkspacesSelected()) with { WithRoot = true } };
                continue;
            }

            // One that chooses the packages themselves (npm's workspace, workspaces), its values told, is read into what chooses
            // them as a variable of its option is, saying it - but where its file lies outside the tree, whose values no
            // commit holds, which leaves them untold, said so.
            if (option is not null && moves.Selecting is { } selecting && setting.Values is { } values && (option == selecting.Named || option == selecting.All))
            {
                var now = moved.Selected ?? new WorkspacesSelected();
                var inside = Path.GetDirectoryName(file) is { } directory
                    && PathContainment.IsInsideOrSame(
                        Leads(Tree),
                        Leads(directory),
                        PathCase.Compared);

                now = option == selecting.Named ? now with { Named = values } : now with { All = true };
                moved = moved with
                {
                    Selected = now with
                    {
                        Said = now.Said ?? said,
                        Untold = now.Untold ?? (inside ? null : $"'{file}' lies outside the tree '{Tree}', so what it gives them no commit holds"),
                    },
                };
                continue;
            }

            return moved with { Untold = said, BesideWords = true };
        }

        return moved;

        // A variable npm reads in any letter case stands over the file in whichever casing holds text.
        bool Given(string option)
            => Unheard is null && moves.Variables.Any(variable => variable.Option == option && variable.Names.Any(name => variable.AnyCase ? HoldsTextInAnyCase(name) : Held(name) is { Length: > 0 }));
    }

    /// <summary>
    /// This place moved to the directory <paramref name="moved"/> names: each of its values after the one before, as the
    /// system the command starts on joins a place's names (<see cref="PlatformPaths.Joined"/>), a whole one in its place -
    /// the first read from the directory the program finds itself in (<see cref="StartedIn"/>), so the one place a program's
    /// words name is the one each of its readers reads in: npm's root and the scripts it runs there alike.
    /// </summary>
    /// <param name="moved">The move.</param>
    /// <exception cref="UntoldPathException">
    /// Where the links on the way to where it starts lead cannot be told past a place, as <see cref="Project"/> raises it.
    /// </exception>
    internal CommandPlace Moved(DirectoryMoved moved)
    {
        ArgumentNullException.ThrowIfNull(moved);

        var windows = PlatformNames.Same(Platform, PlatformNames.Windows);
        string? start = null;

        foreach (var value in moved.Values)
        {
            start = PlatformPaths.IsAbsolute(value, windows) ? value : PlatformPaths.Joined(windows, start ?? Began(), [value]);
        }

        return start is null ? this : this with { Start = start };

        // A place no process starts in - its links lead round, its text names none - is kept as it is spelt.
        string Began()
        {
            try
            {
                return StartedIn(Start);
            }
            catch (Exception exception) when (KnownCauses.FileFailure(exception))
            {
                return Start;
            }
        }
    }

    /// <summary>
    /// Where <paramref name="directory"/> leads, whole, every link on the way followed, each once for the check that keeps it
    /// (<see cref="ProjectScripts.Leads"/>).
    /// </summary>
    /// <param name="directory">The directory, from a root.</param>
    /// <exception cref="UntoldPathException">Where a link on the way leads cannot be told past a place (<see cref="IFileSystem.ResolveLinks(string)"/>).</exception>
    internal string Leads(string directory) => (Scripts ?? new ProjectScripts()).Leads(Files, directory);

    /// <summary>
    /// The directory a process started in <paramref name="directory"/> finds itself in, whole, as the system this command
    /// starts on gives it (<see cref="LinkPaths.StartedIn(IFileSystem, string, bool)"/>, the one rule of it): what a word of
    /// its program is read from, and what its program walks up from to its project.
    /// </summary>
    /// <param name="directory">The directory, from a root.</param>
    private string StartedIn(string directory)
        => Path.TrimEndingDirectorySeparator(LinkPaths.StartedIn(Files, directory, PlatformNames.Same(Platform, PlatformNames.Windows)));

    /// <summary>
    /// <paramref name="moved"/> as a set-up's confinement reads it: with what the environment of <paramref name="place"/> says
    /// of it (<see cref="Placed"/>), and what the settings files it reads from each of <paramref name="starts"/> say
    /// (<see cref="Configured"/>) - which packages of its workspace its options choose read by none of it, so where they run
    /// its command untold, said as they say it (<see cref="WorkspacesSelected.Said"/>), the cautious side - and, where nothing names the directory its program
    /// reads its words in, the one the program finds above where it starts (<see cref="DirectoryMoves.Found"/>: jest's
    /// nearest configuration or <c>package.json</c>), by the one walk of a project's directory (<see cref="Project"/>) from
    /// each of <paramref name="starts"/>: its words read there and where it starts, held by the program's own word as a
    /// directory its docs say is (<see cref="DirectoryMoves.Default"/>). Where it starts in the directory it finds, or finds
    /// none, it is moved nowhere; where the way there cannot be read, or two of <paramref name="starts"/> find two, where it
    /// reads them is untold. A heavy reading asks none of it: such a program is heavy wherever it reads its words. Null
    /// <paramref name="place"/>, where there is no tree, tells nothing. The walk from one start made once for a line, whatever
    /// the count of its words that name such a program (<see cref="Scripts"/>).
    /// </summary>
    /// <param name="place">Where the line starts, in the tree the leg works in.</param>
    /// <param name="row">The program's row.</param>
    /// <param name="moved">The move its words make.</param>
    /// <param name="starts">The directories it starts in.</param>
    /// <exception cref="UntoldPathException">
    /// Where the links on the way to one of <paramref name="starts"/> lead cannot be told past a place, as
    /// <see cref="Project"/> raises it: the command is refused, naming the place.
    /// </exception>
    internal static DirectoryMoved PlacedFrom(CommandPlace? place, ProgramRow row, DirectoryMoved moved, IReadOnlyList<string> starts)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(moved);
        ArgumentNullException.ThrowIfNull(starts);

        if (place is null)
        {
            return Unchosen(moved);
        }

        var told = Unchosen(starts.Aggregate(place.Placed(row, moved, unheardMoves: false), (now, start) => (place with { Start = start }).Configured(row, now)));

        if (told is not { Untold: null, Values.Count: 0 } || row.Moves?.Found is not { } walk)
        {
            return told;
        }

        var found = new List<string>();

        foreach (var start in starts)
        {
            var project = place.Project(walk, start);

            if (project.Untold is { } why)
            {
                return told with { Untold = $"in the directory of the nearest {walk.Files[0]} or its kind above '{start}', and {why}" };
            }

            if (project.Path is { } directory && directory != project.From && !found.Contains(directory, StringComparer.Ordinal))
            {
                found.Add(directory);
            }
        }

        return found switch
        {
            [] => told,
            [var one] => told with { Values = [one], Words = [0] },
            [var one, var other, ..] => told with { Untold = $"in '{one}' or in '{other}', the directories it finds above the places it may start in" },
        };

        // Which packages of its workspace its options choose, read by the heavy reading alone (Chosen): untold to a set-up's
        // confinement, the cautious side, saying where it runs its command by them.
        static DirectoryMoved Unchosen(DirectoryMoved moved)
            => moved is { Untold: null, Selected.Said: { } said } ? moved with { Untold = said } : moved;
    }


    /// <summary>
    /// <paramref name="moved"/> - a program's move as its words say it (<see cref="ProgramTable.DirectoryOf"/>) - with the
    /// workspace it runs its command in each package of told, where it seeks one (<see cref="DirectoryMoved.Workspace"/>:
    /// pnpm's install): the one reading of where that is, a configured command's place read as its tree holds it, through
    /// this place's files, each as the system finds it, every link on the way followed, as pnpm takes the real path of
    /// where it reads them. The directory the first of its variables set to any text names, read from where it starts
    /// (<see cref="WorkspaceRecursion.Variables"/>: pnpm's <c>PNPM_CONFIG_WORKSPACE_DIR</c>) - a command of it that runs so
    /// only in the workspace's own project read as running so there, the cautious side; else the nearest directory holding
    /// its file (<see cref="WorkspaceRecursion.File"/>) from <paramref name="reads"/>, the directory it reads its words in,
    /// up to the tree's root (<see cref="Walked"/>) - and for a command that runs so only there
    /// (<see cref="WorkspaceSought.AtItsRoot"/>: pnpm's list), the nearest project (<see cref="WorkspaceRecursion.Project"/>),
    /// as pnpm reads it: one holding no such file runs it in that project alone, which moves nothing. Found in
    /// the tree, it is told (<see cref="WorkspaceSought.Found"/>) - a project the workspace leaves out, which pnpm runs
    /// alone, read as one of it, the cautious side; one its variable names outside the tree, or none from where it reads
    /// its words up to the tree's root - where it reads them outside the tree among them - untold
    /// (<see cref="DirectoryMoved.Untold"/>): what the program finds there no commit holds, said with the command that seeks
    /// it; and so where a file on the way cannot be read, saying what the system said. A move its words make untold
    /// already, or one sought already, is kept. Each directory from <paramref name="reads"/> up to the tree's root looked at
    /// once, by a fixed count of names: linear in that depth.
    /// </summary>
    /// <param name="moved">The move its words make, read from where it starts.</param>
    /// <param name="reads">The directory it reads its words in: where it starts, moved by the values of <paramref name="moved"/>.</param>
    /// <exception cref="UntoldPathException">
    /// Where the links on the way to <paramref name="reads"/>, to the directory its variable names or to the tree lead cannot be told past a place
    /// (<see cref="IFileSystem.ResolveLinks(string)"/>): raised as it came, so the one owner of an untold place ends the
    /// command refused, naming the place.
    /// </exception>
    internal DirectoryMoved Sought(DirectoryMoved moved, string reads)
    {
        ArgumentNullException.ThrowIfNull(moved);
        ArgumentNullException.ThrowIfNull(reads);

        if (moved is not { Untold: null, Workspace: { Found: null } sought })
        {
            return moved;
        }

        var (found, why) = Located(sought, reads);

        return why is null
            ? moved with { Workspace = found is null ? null : sought with { Found = found } }
            : moved with { Untold = $"{sought.Recursion.Said}, given '{sought.Command}', and {why}" };
    }

    /// <summary>
    /// <paramref name="moved"/> - the move of a program of <paramref name="row"/> as its words, its environment and its
    /// settings files say it (<see cref="Placed"/>, <see cref="Configured"/>) - with the packages of its workspace that what
    /// they give its options that choose them (<see cref="DirectoryMoved.Selected"/>: npm's <c>-w</c>, <c>--workspaces</c>,
    /// <c>--include-workspace-root</c>, their variables) chooses - or, where none gives any, the workspace its root names the
    /// project npm starts in (<see cref="NpmWorkspaces.Unasked"/>) - by the one reading of which those are
    /// (<see cref="NpmWorkspaces.Chosen"/>), from the directory it reads its words in: told, its command run in each of them
    /// alone (<see cref="DirectoryMoved.Chosen"/>), the words that gave them read nowhere (<see cref="DirectoryMoved.Moving"/>),
    /// where nothing else makes where it runs it untold (<see cref="DirectoryMoved.Untold"/>, which then stands); none chosen
    /// - no workspace run in - its command run where it starts, those words read nowhere; and untold, with why after where
    /// they run it (<see cref="WorkspacesSelected.Said"/>), which no reading of its words or of any one package's tells: heavy
    /// by its name, whatever its words. The heavy reading's alone: a set-up's confinement reads the move as untold where
    /// they run it anywhere, the cautious side (<see cref="PlacedFrom"/>).
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="moved">Its move as its words, its environment and its settings files say it.</param>
    /// <param name="npm">Where npm takes its root for the command (<see cref="NpmRooted"/>).</param>
    /// <returns>The move, and why which packages it runs its command in is untold; none where that is told.</returns>
    /// <exception cref="UntoldPathException">
    /// Where the links on the way to a project or a package lead cannot be told past a place, as <see cref="Project"/> raises it.
    /// </exception>
    internal (DirectoryMoved Moved, string? Untold) Chosen(ProgramRow row, DirectoryMoved moved, Lazy<NpmRoot> npm)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(moved);

        if (row.Moves?.Selecting is not { } selecting || moved.Untold is not null)
        {
            return (moved, null);
        }

        // Where nothing chooses any, the workspace its root names it, which npm's globs may read as more than that one: where
        // they do not, its command is read where it starts, as that one's own is.
        if (moved.Selected is not { } selected)
        {
            return NpmWorkspaces.Unasked(Runner(Moved(moved).Start, moved.Alone, npm), selecting) switch
            {
                { Untold: { } unsure } => (moved, $"in each package its root may name beside its project, and {unsure}"),
                { Directories: { } named } => (moved with { Chosen = named }, null),
                _ => (moved, null),
            };
        }

        var chosen = NpmWorkspaces.Chosen(Runner(Moved(moved).Start, moved.Alone, npm), selecting, selected);

        return chosen switch
        {
            { Untold: { } why } => (moved, $"{selected.Said ?? row.Moves.Untold?.Said}, and {why}"),
            { Directories: [_, ..] directories } => (moved with { Moving = [.. moved.Moving.Union(selected.Words)], Chosen = directories }, null),

            // No workspace (--no-workspaces): run where it starts, the words that said so read nowhere.
            _ => (moved with { Moving = [.. moved.Moving.Union(selected.Words)] }, null),
        };
    }

    /// <summary>
    /// The directory of the workspace <paramref name="recursion"/>'s program finds from <paramref name="reads"/> on this
    /// machine, whose settings it reads (<see cref="RunnerStart.PnpmChecked"/>: pnpm's check of the project's dependencies
    /// before it runs a script): the one its variables name, in the tree or outside it, else the nearest at or above
    /// <paramref name="reads"/> holding its file, up to the root of the file system as the program itself walks - past the
    /// tree's root too, for what it reads there is this machine's as its global settings are, where what it would install
    /// there no commit holds (<see cref="Sought"/>); none where no directory holds it; and why, where the way there cannot
    /// be read. With the directory its search of it began from (<see cref="ReadPlace.From"/>), by which its program tells
    /// whether what stands there is of that workspace at all, where it searched for it. The one walk of it
    /// (<see cref="Walked"/>), each directory looked at once.
    /// </summary>
    /// <param name="recursion">How its program seeks it.</param>
    /// <param name="reads">The directory it reads its words in.</param>
    /// <exception cref="UntoldPathException">
    /// Where the links on the way to <paramref name="reads"/> or to the directory its variable names lead cannot be told
    /// past a place (<see cref="IFileSystem.ResolveLinks(string)"/>), as <see cref="Sought"/> raises it.
    /// </exception>
    internal ReadPlace Workspace(WorkspaceRecursion recursion, string reads)
    {
        ArgumentNullException.ThrowIfNull(recursion);
        ArgumentNullException.ThrowIfNull(reads);

        string? from = null;

        var found = Told(
            $"the workspace it finds from '{reads}'",
            () =>
            {
                if (NamedBy(recursion) is { Directory: var named })
                {
                    return named;
                }

                from = Leads(reads);

                return Walked(new WorkspaceSought(recursion, string.Empty, AtItsRoot: false), null, from).Found;
            });

        return found with { From = from };
    }

    /// <summary>
    /// The directory of the project a package manager that finds one as <paramref name="walk"/> says reads from
    /// <paramref name="reads"/> on this machine, whole, as its manager gives it: walked up to from the directory its process
    /// finds itself in (<see cref="StartedIn"/>) where its manager walks from there (<see cref="ProjectWalk.AsStarted"/>: npm,
    /// yarn), else from where that leads, every link on the way followed: the nearest at or above it (<see cref="Nearest"/>), past the tree's root as
    /// <see cref="Workspace"/> walks, and <paramref name="reads"/> itself where there is none; and why, where the way there
    /// cannot be read. Where the scripts it runs are and start (<see cref="RunnerStart.ScriptsRun"/>), and where pnpm looks
    /// for its default pnpmfile beside the workspace's directory (<see cref="RunnerStart.PnpmChecked"/>). A directory the
    /// manager's own words move it to, which some read as the project as it is (npm's <c>--prefix</c>, pnpm's
    /// <c>--dir</c>), is walked up from alike: the cautious side, for one that holds no project runs nothing there. Walked
    /// once for a line from one directory, where it keeps what it reads (<see cref="ProjectScripts.Found"/>).
    /// </summary>
    /// <param name="walk">How the manager finds its project.</param>
    /// <param name="reads">The directory it reads its words in.</param>
    /// <exception cref="UntoldPathException">
    /// Where the links on the way to <paramref name="reads"/> lead cannot be told past a place
    /// (<see cref="IFileSystem.ResolveLinks(string)"/>), as <see cref="Sought"/> raises it.
    /// </exception>
    internal ReadPlace Project(ProjectWalk walk, string reads)
    {
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(reads);

        return Scripts?.Found(walk, reads, Walk) ?? Walk();

        ReadPlace Walk()
        {
            string? from = null;
            var found = Told(ProjectFrom(reads), () => Nearest(walk, null, from = walk.AsStarted ? StartedIn(reads) : Leads(reads)));

            return found with { From = from };
        }
    }

    /// <summary>
    /// Where the project a package manager reads from <paramref name="directory"/>, whole, leads, every link on the way followed
    /// (<see cref="Leads"/>) - what tells one project from another however it is spelt (a script's run met again) - or why the
    /// way there cannot be read, said as <see cref="Project"/> says it - a failure to read the way never raised: on Windows,
    /// where npm's and yarn's walk keeps the links of where they start (<see cref="ProjectWalk.AsStarted"/>), what follows them
    /// first.
    /// </summary>
    /// <param name="directory">The project's directory, whole.</param>
    /// <exception cref="UntoldPathException">
    /// Where the links on the way to <paramref name="directory"/> lead cannot be told past a place
    /// (<see cref="IFileSystem.ResolveLinks(string)"/>), as <see cref="Project"/> raises it.
    /// </exception>
    internal ReadPlace ProjectLeads(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);

        return Told(ProjectFrom(directory), () => Leads(directory));
    }

    /// <summary>The project a package manager reads from <paramref name="reads"/>, as why the way to it cannot be read says it (<see cref="Told"/>).</summary>
    private static string ProjectFrom(string reads) => $"the project it reads from '{reads}'";

    /// <summary>
    /// The directory <paramref name="walk"/> finds, or why the way to <paramref name="what"/> cannot be told where the
    /// system cannot read it - never read as one that is not there.
    /// </summary>
    /// <param name="what">What the walk looks for, as the reason says it.</param>
    /// <param name="walk">The walk.</param>
    private static ReadPlace Told(string what, Func<string?> walk)
    {
        try
        {
            return new(walk(), null);
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            return new(null, $"the way to {what} could not be read: {exception.Message.TrimEnd('.')}");
        }
    }

    /// <summary>
    /// Where a package manager's command started here reads its project's files and its settings, reading its words in
    /// <paramref name="reads"/> (<see cref="RunnerStart.ScriptsRun"/>, <see cref="RunnerStart.PnpmChecked"/>): this place's
    /// files and environment, the workspace it finds from there (<see cref="Workspace"/>) - none where its words run it
    /// outside any (<paramref name="alone"/>) - the project (<see cref="Project"/>), its system and its account's home - the
    /// one making of it, for the heavy reading and a set-up's confinement alike. Its environment unread past a wrapper that
    /// hands one no reading tells (<see cref="Unheard"/>), so pnpm's check reads as installing. Where npm takes its root is the
    /// command's own (<paramref name="npm"/>), the same wherever of it <paramref name="reads"/> is.
    /// </summary>
    /// <param name="reads">The directory it reads its words in: where it starts, or where its words move it.</param>
    /// <param name="alone">Whether its words run it outside any workspace (<see cref="DirectoryMoved.Alone"/>).</param>
    /// <param name="npm">Where npm takes its root for the command (<see cref="NpmRooted"/>); none where it is no command of npm's.</param>
    internal RunnerTree Runner(string reads, bool alone, Lazy<NpmRoot>? npm = null)
        => new(Files, reads, Scripts)
        {
            Npm = npm,
            Variable = Unheard is null ? Held : null,
            Spelling = Unheard is null ? Carried.Spelling : null,
            Unheard = Unheard,
            Workspace = recursion => alone ? default : Workspace(recursion, reads),
            Project = walk => Project(walk, reads),
            Platform = Platform,
            AccountHome = HeldHome,
            Alone = alone,
        };

    /// <summary>
    /// Where npm takes its root for a command started here whose words move it as <paramref name="moved"/> says
    /// (<see cref="NpmWorkspaces.RootOf"/>): one value for the command, worked out once where it is asked for, and carried into
    /// each place the command is read in (<see cref="Runner"/>) - the directory its words name (its <c>--prefix</c>, read from
    /// the directory npm finds itself in, <see cref="StartedIn"/>, as its scripts are, <see cref="Moved"/>), every link followed;
    /// else by the walk above its project, but where its words turn its workspaces off (<c>--no-workspaces</c>). Never read
    /// again at a package its options choose, whose own directory npm's words do not name.
    /// </summary>
    /// <param name="moved">Its move as its words say it.</param>
    internal Lazy<NpmRoot> NpmRooted(DirectoryMoved moved)
    {
        ArgumentNullException.ThrowIfNull(moved);

        return new(
            () =>
            {
                if (moved.Values.Count == 0)
                {
                    return NpmWorkspaces.RootFrom(Runner(Start, moved.Alone), above: moved.Selected?.All != false);
                }

                var named = string.Empty;
                var start = string.Empty;
                var root = Told(
                    $"the project it reads from '{Moved(moved).Start}'",
                    () =>
                    {
                        start = StartedIn(Start);
                        named = Moved(moved).Start;
                        named = Path.TrimEndingDirectorySeparator(LinkPaths.Whole(named));

                        return Leads(named);
                    });

                return NpmRoot.Named(root, named, start);
            },
            LazyThreadSafetyMode.None);
    }

    /// <summary>
    /// The directory, whole, every link followed, that the first of <paramref name="recursion"/>'s variables set to any text
    /// names, read from where the command starts (<see cref="WorkspaceRecursion.Variables"/>: pnpm's
    /// <c>PNPM_CONFIG_WORKSPACE_DIR</c>), with that variable and what it holds; none where none is set.
    /// </summary>
    /// <param name="recursion">How its program seeks its workspace.</param>
    private (string Variable, string Value, string Directory)? NamedBy(WorkspaceRecursion recursion)
    {
        var windows = PlatformNames.Same(Platform, PlatformNames.Windows);

        return recursion.Variables.Select(name => (Name: name, Value: Held(name))).FirstOrDefault(variable => !string.IsNullOrEmpty(variable.Value)) is
            { Value: { } named } variable
            ? (SpeltHere(variable.Name), named, Leads(PlatformPaths.IsAbsolute(named, windows) ? named : PlatformPaths.Joined(windows, Start, [named])))
            : null;
    }

    /// <summary>
    /// Where <paramref name="sought"/> finds its workspace from <paramref name="reads"/> (<see cref="Sought"/>): the directory,
    /// whole, or none, and why it is untold where it is - a variable naming one outside the tree, a walk that would leave
    /// it, a file on the way that cannot be read.
    /// </summary>
    private (string? Found, string? Why) Located(WorkspaceSought sought, string reads)
    {
        var recursion = sought.Recursion;

        // A variable it reads in the place of its search, in an environment past a wrapper that no reading tells, may name
        // any directory.
        if (Unheard is { } unheard && recursion.Variables is [var first, ..])
        {
            return (null, $"'{unheard}' hands it an environment no reading tells, whose {first} may name it anywhere");
        }

        try
        {
            var tree = Leads(Tree);

            // A variable it reads in the place of its search names the workspace, read from where it starts: told where it
            // lies in the tree.
            if (NamedBy(recursion) is var (variable, named, workspace))
            {
                return PathContainment.IsInsideOrSame(tree, workspace, PathCase.Compared)
                    ? (workspace, null)
                    : (null, $"its {variable} names it '{named}', outside the tree '{Tree}', which no commit holds");
            }

            return Walked(sought, tree, reads);
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            return (null, $"the way from '{reads}' to the tree '{Tree}' could not be read: {exception.Message}");
        }
    }

    /// <summary>The names an environment holds its variables by, as one walk of it tells them (<see cref="CommandPlace.Spelt"/>).</summary>
    /// <param name="Spelt">How it spells each variable it holds, found by the system's rule for their names; null where it holds one in two spellings.</param>
    /// <param name="Casings">
    /// For each variable a program reads in any letter case (<see cref="ProgramTable.MovingInAnyCase"/>), found so, the set of
    /// its casings it holds, each with what it holds, by the number <paramref name="Sets"/> knows it by; none kept for one it
    /// holds in no casing: the one record of the variable, from which what runs its program's command elsewhere and whether
    /// it holds text are both read.
    /// </param>
    /// <param name="Sets">The numbers of the sets of casings of the line this environment is the one of, every place of it carrying them.</param>
    private sealed record HeldNames(IReadOnlyDictionary<string, string?> Spelt, ImmutableDictionary<string, int> Casings, CasingSets Sets)
    {
        /// <summary>No casing of any variable.</summary>
        public static ImmutableDictionary<string, int> NoCasings { get; } = ImmutableDictionary.Create<string, int>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The sets of casings of the variables a program reads in any letter case (<see cref="ProgramTable.MovingInAnyCase"/>)
    /// that one line's environments hold, each casing with what it holds, by number: every set of them of one variable met in
    /// the line - as the line's own environment holds it and as each word of a wrapper or a script changes it
    /// (<see cref="HandedVariables.Given"/>) - is one number, the same for the same set however it was made, a casing given
    /// and another unset in any order, and another for any other set; so what tells two runs of a script apart
    /// (<see cref="Heard"/>) writes that number alone and tells two places apart as their whole sets do. Each set is a node of
    /// a binary trie over the numbers of its casings, a set of one casing its leaf wherever it stands, made once and found
    /// again by what it holds - the leaf by its casing and the number of its value, any other by its two halves - so one is
    /// never made twice; each knows the first of its casings by name that runs its program's command elsewhere, and how many
    /// of them hold text, so neither is read by going through it. A word applied looks at a node for each bit of its casing's
    /// number that tells it from another casing of the set, and a value is gone through once for each word that writes it
    /// (<see cref="TextNumbers"/>), however many sets hold it. Each look and change is made under its lock, so places of one
    /// line read from more than one flow never meet a set half made.
    /// </summary>
    private sealed class CasingSets
    {
        /// <summary>The set of no casing.</summary>
        public const int None = 0;

        private readonly Lock _lock = new();
        private readonly List<CasingSet> _sets = [new(-1, None, None, null, 0, 0)];
        private readonly Dictionary<(int Casing, int Value), int> _leaves = [];
        private readonly Dictionary<(int Low, int High), int> _halves = [];
        private readonly Dictionary<string, int> _casings = new(StringComparer.Ordinal);
        private readonly TextNumbers _values = new();

        /// <summary>
        /// The number of the set <paramref name="set"/> is with the casing <paramref name="casing"/> holding
        /// <paramref name="value"/> - in it with that alone, where it held another - or without it where
        /// <paramref name="value"/> is <see langword="null"/>.
        /// </summary>
        /// <param name="set">The set's number.</param>
        /// <param name="casing">The casing, as the word that changes it spells it.</param>
        /// <param name="value">What it holds from here on; null where it is unset.</param>
        public int With(int set, string casing, string? value)
        {
            Work.Step();

            lock (_lock)
            {
                if (!_casings.TryGetValue(casing, out var number))
                {
                    _casings[casing] = number = _casings.Count;
                }

                return Put(set, number, value is null ? None : Leaf(number, casing, value), 0);
            }
        }

        /// <summary>The first casing by name of the set <paramref name="set"/> that runs its program's command elsewhere, with what it holds; none where none does.</summary>
        /// <param name="set">The set's number.</param>
        public KeyValuePair<string, string>? Moving(int set)
        {
            lock (_lock)
            {
                return _sets[set].Moving;
            }
        }

        /// <summary>Whether a casing of the set <paramref name="set"/> holds text.</summary>
        /// <param name="set">The set's number.</param>
        public bool HoldsText(int set)
        {
            lock (_lock)
            {
                return _sets[set].Texts > 0;
            }
        }

        /// <summary>How many casings of the set <paramref name="set"/> hold text.</summary>
        /// <param name="set">The set's number.</param>
        public int Texts(int set)
        {
            lock (_lock)
            {
                return _sets[set].Texts;
            }
        }

        /// <summary>
        /// Whether the casings of the set <paramref name="set"/> disagree: one runs its program's command elsewhere and another
        /// holds text that does not - so which its program takes, the last of them in an order no reading tells, decides.
        /// </summary>
        /// <param name="set">The set's number.</param>
        public bool Apart(int set)
        {
            lock (_lock)
            {
                return _sets[set] is { Moves: > 0 } at && at.Texts > at.Moves;
            }
        }

        /// <summary>
        /// <paramref name="set"/>, read from the bit <paramref name="bit"/> of its casings' numbers on, with the casing
        /// <paramref name="casing"/> as the set <paramref name="leaf"/> holds it - none of it where that is
        /// <see cref="None"/>.
        /// </summary>
        private int Put(int set, int casing, int leaf, int bit)
        {
            if (set == None)
            {
                return leaf;
            }

            var at = _sets[set];

            if (at.Casing >= 0)
            {
                return at.Casing == casing ? leaf : leaf == None ? set : Pair(set, leaf, bit);
            }

            return (casing >> bit & 1) == 0
                ? Halves(Put(at.Low, casing, leaf, bit + 1), at.High)
                : Halves(at.Low, Put(at.High, casing, leaf, bit + 1));
        }

        /// <summary>The set of the two casings the leaves <paramref name="one"/> and <paramref name="other"/> hold, read from the bit <paramref name="bit"/> on.</summary>
        private int Pair(int one, int other, int bit)
        {
            var (first, second) = (_sets[one].Casing >> bit & 1, _sets[other].Casing >> bit & 1);

            return first != second ? (first == 0 ? Halves(one, other) : Halves(other, one))
                : first == 0 ? Halves(Pair(one, other, bit + 1), None)
                : Halves(None, Pair(one, other, bit + 1));
        }

        /// <summary>The set whose casings with the bit read here off are <paramref name="low"/>'s and on are <paramref name="high"/>'s: a set of one casing its leaf.</summary>
        private int Halves(int low, int high)
        {
            if (high == None && (low == None || _sets[low].Casing >= 0))
            {
                return low;
            }

            if (low == None && _sets[high].Casing >= 0)
            {
                return high;
            }

            if (!_halves.TryGetValue((low, high), out var number))
            {
                var (lower, higher) = (_sets[low], _sets[high]);
                var moving = lower.Moving is not { } one ? higher.Moving
                    : higher.Moving is not { } other ? one
                    : string.CompareOrdinal(one.Key, other.Key) <= 0 ? one : other;

                _halves[(low, high)] = number = _sets.Count;
                _sets.Add(new(-1, low, high, moving, lower.Texts + higher.Texts, lower.Moves + higher.Moves));
            }

            return number;
        }

        /// <summary>The set of the one casing <paramref name="casing"/>, numbered <paramref name="number"/>, holding <paramref name="value"/>.</summary>
        private int Leaf(int number, string casing, string value)
        {
            var key = (number, _values.Of(value));

            if (!_leaves.TryGetValue(key, out var leaf))
            {
                _leaves[key] = leaf = _sets.Count;
                var moves = ProgramTable.MovingInAnyCase[casing](value);

                _sets.Add(new(number, None, None, moves ? KeyValuePair.Create(casing, value) : null, value.Length > 0 ? 1 : 0, moves ? 1 : 0));
            }

            return leaf;
        }
    }

    /// <summary>One set of <see cref="CasingSets"/>.</summary>
    /// <param name="Casing">The number of its one casing, where it is a leaf; -1 where it holds none or two halves.</param>
    /// <param name="Low">Its half whose casings have the bit it is read at off.</param>
    /// <param name="High">Its half whose casings have that bit on.</param>
    /// <param name="Moving">The first of its casings by name that runs its program's command elsewhere, with what it holds; none where none does.</param>
    /// <param name="Texts">How many of its casings hold text.</param>
    /// <param name="Moves">How many of its casings run its program's command elsewhere.</param>
    private readonly record struct CasingSet(int Casing, int Low, int High, KeyValuePair<string, string>? Moving, int Texts, int Moves);

    /// <summary>
    /// The line's own environment, <paramref name="Line"/> and <paramref name="Lines"/>, and what the words of the wrappers
    /// before a command set, unset or cleared in it (<see cref="Past"/>): <paramref name="Values"/> - a variable unset held
    /// without a value - over the line's, which none of them reads where <paramref name="Cleared"/>.
    /// </summary>
    /// <param name="Line">What a variable of the line's environment holds.</param>
    /// <param name="Lines">Every variable of the line's environment.</param>
    /// <param name="Cleared">Whether a wrapper's words cleared the environment.</param>
    /// <param name="Values">The variables the wrappers' words set or unset, by the system's rule for their names.</param>
    /// <param name="Spelt">The names the line's environment holds its variables by (<see cref="CommandPlace.Spelt"/>).</param>
    /// <param name="Changed">
    /// What <see cref="HeldNames.Casings"/> is past the wrappers, for each variable one of their words changed a casing of:
    /// numbered as each word is applied (<see cref="Given"/>), so no reading of one goes through the casings a line writes.
    /// </param>
    private sealed record HandedVariables(
        Func<string, string?> Line,
        Func<IEnumerable<KeyValuePair<string, string?>>> Lines,
        bool Cleared,
        ImmutableDictionary<string, string?> Values,
        Lazy<HeldNames> Spelt,
        ImmutableDictionary<string, int> Changed)
    {
        /// <summary>
        /// The variables Cygwin holds in capitals however Windows spells them (Cygwin 3.6.5's winsup/cygwin/environ.cc,
        /// <c>renv_arr</c>): named in capitals, each is the one variable to every <c>env</c> there.
        /// </summary>
        private static readonly HashSet<string> InCapitals = new(StringComparer.Ordinal)
        {
            "COMMONPROGRAMFILES", "COMSPEC", "PATH", "PROGRAMFILES", "SYSTEMDRIVE", "SYSTEMROOT", "TEMP", "TMP", "WINDIR",
        };

        /// <summary>
        /// Whether a wrapper's word that names <paramref name="name"/> tells which variable it changes: none is held in
        /// another letter case that the system takes for the same one (<see cref="EnvironmentVariables.NamesOn"/>). On
        /// Windows Cygwin's <c>env</c> tells the two apart and hands a program both (Cygwin 3.6.5's
        /// winsup/cygwin/environ.cc, <c>build_env</c>: sorted letter by letter, none dropped), where one that changes its
        /// environment through Windows changes the one held, so what its command reads depends on which runs. Always, where
        /// the system tells the two apart too.
        /// </summary>
        /// <param name="name">The variable a word names.</param>
        public bool Told(string name) => InCapitals.Contains(name) || string.Equals(Spelling(name), name, StringComparison.Ordinal);

        /// <summary>
        /// How the variable <paramref name="name"/> finds is spelt past the wrappers: as the word that set it spells it, else as
        /// the line's environment does, and <paramref name="name"/> itself where none is held; null where the line's holds it in
        /// two spellings.
        /// </summary>
        /// <param name="name">The variable's name.</param>
        public string? Spelling(string name)
            => Values.TryGetKey(name, out var changed) ? changed
                : Cleared || !Spelt.Value.Spelt.TryGetValue(name, out var held) ? name
                : held;

        /// <summary>The same, every variable of it cleared.</summary>
        public HandedVariables Emptied() => this with { Cleared = true, Values = Values.Clear(), Changed = Changed.Clear() };

        /// <summary>The same, the variable <paramref name="name"/> given <paramref name="value"/>, with the set of the casings of one read in any letter case it holds from here on.</summary>
        /// <param name="name">The variable's name, as the word that changes it spells it.</param>
        /// <param name="value">What it holds from here on; null where it is unset.</param>
        public HandedVariables Given(string name, string? value)
            => this with
            {
                Values = Values.SetItem(name, value),
                Changed = !ProgramTable.MovingInAnyCase.ContainsKey(name) ? Changed : Changed.SetItem(name, Spelt.Value.Sets.With(Casings(name), name, value)),
            };

        /// <summary>
        /// The first casing, by its name, of the variable <paramref name="name"/> that runs its program's command elsewhere past
        /// the wrappers, with what it holds (<see cref="CommandPlace.HeldInAnyCase"/>); none where none does.
        /// </summary>
        /// <param name="name">The variable's name, in any letter case.</param>
        public KeyValuePair<string, string>? Moving(string name) => Spelt.Value.Sets.Moving(Casings(name));

        /// <summary>Whether a casing of the variable <paramref name="name"/> holds text past the wrappers (<see cref="CommandPlace.HoldsTextInAnyCase"/>).</summary>
        /// <param name="name">The variable's name, in any letter case.</param>
        public bool HoldsText(string name) => Spelt.Value.Sets.HoldsText(Casings(name));

        /// <summary>How many casings of the variable <paramref name="name"/> hold text past the wrappers (<see cref="CommandPlace.TextsInAnyCase"/>).</summary>
        /// <param name="name">The variable's name, in any letter case.</param>
        public int Texts(string name) => Spelt.Value.Sets.Texts(Casings(name));

        /// <summary>Whether the casings of the variable <paramref name="name"/> past the wrappers disagree (<see cref="CommandPlace.ApartInAnyCase"/>).</summary>
        /// <param name="name">The variable's name, in any letter case.</param>
        public bool Apart(string name) => Spelt.Value.Sets.Apart(Casings(name));

        /// <summary>The number of the set of the casings of the variable <paramref name="name"/> past the wrappers (<see cref="CasingSets"/>).</summary>
        /// <param name="name">The variable's name, in any letter case.</param>
        public int Casings(string name)
            => Changed.TryGetValue(name, out var changed) ? changed
                : Cleared ? CasingSets.None
                : LinesCasings(name);

        /// <summary>What <see cref="Casings"/> is in the line's own environment, before the wrappers.</summary>
        /// <param name="name">The variable's name, in any letter case.</param>
        public int LinesCasings(string name) => Spelt.Value.Casings.GetValueOrDefault(name, CasingSets.None);

        /// <summary>What the variable <paramref name="name"/> holds past the wrappers; null where none sets it.</summary>
        /// <param name="name">The variable's name.</param>
        public string? Variable(string name)
            => Values.TryGetValue(name, out var value) ? value : Cleared ? null : Line(name);

        /// <summary>Every variable past the wrappers, with what it holds.</summary>
        public IEnumerable<KeyValuePair<string, string?>> Variables()
            => (Cleared ? Enumerable.Empty<KeyValuePair<string, string?>>() : Lines().Where(pair => !Values.ContainsKey(pair.Key)))
                .Concat(Values.Where(pair => pair.Value is not null));
    }

    /// <summary>
    /// The workspace <paramref name="sought"/> finds from <paramref name="reads"/> up to <paramref name="tree"/>, its root
    /// whole with every link followed (<see cref="Sought"/>): the nearest directory holding its file, whole; or, where it
    /// runs so only in the workspace's own project (<see cref="WorkspaceSought.AtItsRoot"/>), none and no reason where the
    /// nearest project is another's, which runs it there alone; else none and why - <paramref name="reads"/> outside the
    /// tree, or no such file up to its root, where the program would look above it. With no <paramref name="tree"/>, up to
    /// the root of the file system, as the program walks: none and no reason where no directory holds it. Each directory
    /// looked at once.
    /// </summary>
    private (string? Found, string? Why) Walked(WorkspaceSought sought, string? tree, string reads)
    {
        var recursion = sought.Recursion;
        var at = Leads(reads);

        if (tree is not null && !PathContainment.IsInsideOrSame(tree, at, PathCase.Compared))
        {
            return (null, $"it reads them in '{reads}', outside the tree '{Tree}', where no commit tells what it finds");
        }

        var untold = tree is null ? null : $"no {recursion.File} lies at or above '{reads}' in the tree '{Tree}', so it would look for one above the tree, which no commit holds";

        if (sought.AtItsRoot && recursion.Project is { } walk)
        {
            return Nearest(walk, tree, at) is not { } project ? (null, untold)
                : (Files.IsFileOrUnlooked(Path.Combine(project, recursion.File)) ? project : null, null);
        }

        while (true)
        {
            Work.Step();

            if (Files.IsFileOrUnlooked(Path.Combine(at, recursion.File)))
            {
                return (at, null);
            }

            if (at.Length <= tree?.Length || PlatformPaths.DirectoryAbove(at) is not { } above)
            {
                return (null, untold);
            }

            at = above;
        }
    }

    /// <summary>
    /// The nearest project at or above <paramref name="at"/>, the directory its walk begins at, as a package manager
    /// that finds one as <paramref name="walk"/> says finds it: a run of the directory it installs packages into at its end
    /// the project above them, whatever that holds; else the nearest directory holding what makes one a project
    /// (<see cref="ProjectWalk.Marks"/>); and where none does up to the root of the file system, <paramref name="at"/>
    /// itself, as each manager reads it (npm's <c>this.localPrefix = this.cwd</c>, yarn 1's <c>return base</c>, pnpm's
    /// <c>return original</c>). With a <paramref name="tree"/>, its root whole, none where none lies up to it. Each directory
    /// looked at once, by a fixed count of names.
    /// </summary>
    private string? Nearest(ProjectWalk walk, string? tree, string at)
    {
        var began = at;

        while (walk.Installed is not null && !(at.Length <= tree?.Length) && Path.GetFileName(at) == walk.Installed && PlatformPaths.DirectoryAbove(at) is { } project)
        {
            at = project;
        }

        if (at != began)
        {
            return at;
        }

        while (true)
        {
            Work.Step();

            var above = PlatformPaths.DirectoryAbove(at);

            if ((above is not null || walk.AtRoot) && walk.Marks(Files, at))
            {
                return at;
            }

            if (at.Length <= tree?.Length)
            {
                return null;
            }

            if (above is null)
            {
                return began;
            }

            at = above;
        }
    }
}

/// <summary>
/// What one reading of a command asks of the environments its commands start with (<see cref="CommandPlace.Asks"/>): the
/// variables it reads, each one thing asked - one its program reads in any letter case once for all its casings - and
/// whether it reads the home of the account they start as, by which it tells one environment from
/// another (<see cref="CommandPlace.Heard"/>), and whether its
/// words name one variable in two spellings on a system that takes them for one, where what a word changes is told by how
/// the environment it is run in spells it too, and no two are read as one. Each variable asked is one the table of programs
/// or a reader of a program's settings names, so they are a fixed count whatever a line writes.
/// </summary>
/// <param name="platform">The operating system the commands start on, as a configuration names it.</param>
internal sealed class EnvironmentAsks(string platform)
{
    private readonly HashSet<string> _named = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _spelt = new(StringComparer.FromComparison(EnvironmentVariables.NamesOnNamed(platform)));
    private readonly List<string> _names = [];
    private readonly HashSet<string> _folded = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _namesInAnyCase = [];
    private readonly TextNumbers _values = new();

    /// <summary>The variables asked by their names as they are spelt, each once, in the order they were first asked.</summary>
    public IReadOnlyList<string> Names => _names;

    /// <summary>The variables asked in any letter case (<see cref="InAnyCase"/>), each once for all its casings, in the order they were first asked.</summary>
    public IReadOnlyList<string> NamesInAnyCase => _namesInAnyCase;

    /// <summary>Whether the home of the account a command starts as was asked (<see cref="CommandPlace.AccountHome"/>).</summary>
    public bool HomeAsked { get; private set; }

    /// <summary>How many things were asked, each once: more where one is asked that was not before.</summary>
    public int Count => _names.Count + _namesInAnyCase.Count + (HomeAsked ? 1 : 0);

    /// <summary>Whether a word named a variable another word names in another letter case, on a system that takes the two for one.</summary>
    public bool Respelt { get; private set; }

    /// <summary>Keeps that <paramref name="name"/> was asked.</summary>
    /// <param name="name">The variable's name.</param>
    public void Named(string name)
    {
        if (_named.Add(name))
        {
            _names.Add(name);
        }
    }

    /// <summary>
    /// Keeps that <paramref name="name"/> was asked in any letter case, for a program that reads it so (npm's
    /// <c>npm_config_</c> variables): one thing asked, whatever casings of it the line's words write, for what they hold
    /// together is what its place keeps (<see cref="CommandPlace.Heard"/>).
    /// </summary>
    /// <param name="name">The variable's name, in any letter case.</param>
    public void InAnyCase(string name)
    {
        if (_folded.Add(name))
        {
            _namesInAnyCase.Add(name);
        }
    }

    /// <summary>Keeps that the home of the account a command starts as was asked (<see cref="HomeAsked"/>).</summary>
    public void Home() => HomeAsked = true;

    /// <summary>
    /// The number a value a word gives a variable is known by, the same for every one that reads the same
    /// (<see cref="TextNumbers"/>): its text gone through once for each word that writes it, however many commands are handed it.
    /// </summary>
    /// <param name="value">The value.</param>
    public int Known(string value) => _values.Of(value);

    /// <summary>Keeps how a word that changes <paramref name="name"/> spells it (<see cref="Respelt"/>).</summary>
    /// <param name="name">The variable's name.</param>
    public void Changed(string name) => Respelt |= !_spelt.TryAdd(name, name) && !string.Equals(_spelt[name], name, StringComparison.Ordinal);
}

/// <summary>
/// Texts by number, the same for every one that reads the same: each text gone through once for each word that writes it -
/// met again as the same string, it is found by that and never read again - however many things hold it. The one numbering
/// of a variable's values, what a reading asks of a place (<see cref="EnvironmentAsks.Known"/>) and the casings a line's
/// places hold alike.
/// </summary>
internal sealed class TextNumbers
{
    private readonly Dictionary<string, int> _written = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, int> _texts = new(StringComparer.Ordinal);

    /// <summary>The number <paramref name="text"/> is known by.</summary>
    /// <param name="text">The text.</param>
    public int Of(string text)
    {
        if (!_written.TryGetValue(text, out var number))
        {
            if (!_texts.TryGetValue(Work.Text(text), out number))
            {
                _texts[text] = number = _texts.Count;
            }

            _written[text] = number;
        }

        return number;
    }
}

/// <summary>What a command runs, as <see cref="HeavyCommands.Read"/> reads it.</summary>
/// <param name="Heavy">
/// The first heavy program it runs, as its unit is named (<see cref="HeavyCommands.Of"/>); <see langword="null"/> where it
/// runs none.
/// </param>
/// <param name="Tool">
/// This tool, as the command spells it, where it runs it - by its command or its package's name, run by a .NET tool
/// runner or not (<see cref="ToolRunners.NamesThisTool"/>); <see langword="null"/> where it does not.
/// </param>
/// <param name="Why">
/// Why <paramref name="Heavy"/> is heavy, a sentence of its own, where the command's own words do not show it: a package
/// manager heavy by its name for what its scripts' reading says of it (<see cref="PackageScripts.Why"/>: a project file
/// that does not read among it), for a script of its run again otherwise that runs another again so, for the packages of a
/// workspace it runs in or installs (<see cref="PackageScripts.Packages"/>) or for a
/// variable or a setting of its project's files that runs it elsewhere (<see cref="DirectoryMoved.BesideWords"/>); a
/// program - heavy by what it is or by its name - that runs in the install pnpm's check of the project's dependencies may
/// run first, read as installing for what cannot be told (<see cref="PackageScripts.FirstWhy"/>, whose causes
/// <see cref="PnpmCheck.Why"/> names); and a down command's program, for a place its reading could not see past
/// (<see cref="UnansweredSlots.FreeSlotOf"/>). Carried to the slot it holds (<see cref="Runs.UnitAdmission.Why"/>) and said
/// after each line that slot's admission says, and after its refusal. <see langword="null"/> where the command's words show
/// it, where what it runs does by a value told, and where it runs none.
/// </param>
public sealed record CommandsRun(string? Heavy, string? Tool, string? Why = null)
{
    /// <summary>
    /// The heavy program the command holds one of its machine's process slots for, for exactly its run: the first it runs,
    /// where it runs no command of this tool's own, which takes its own slots and is never run in one; else
    /// <see langword="null"/>.
    /// </summary>
    public string? Slotted => Tool is null ? Heavy : null;

    /// <summary>
    /// Why the command is refused, where it runs this tool beside a heavy program - the one never run in a slot, the other
    /// run only in one - for the start of a sentence that names what it is ("the command ...", "step 'x' ..."); null
    /// where it does not.
    /// </summary>
    public string? Mixed => Tool is { } tool && Heavy is { } heavy
        ? $"runs '{tool}', which takes its own slots and is never run in one, beside '{heavy}', which runs in one of this machine's process slots"
        : null;
}

/// <summary>
/// Which programs are heavy - each holds one of its machine's process slots for its run (<see cref="DispatchClassName.Process"/>)
/// where what starts it is told it rather than knowing it: a runner's step, a set-up's command; a leg's build phases and its
/// tests are heavy by what they are - told by the two recognitions there are, and by nothing else: a test runner one of the
/// shard strategies knows (<see cref="ITestShardStrategy.Matches"/>), its unit named by that runner, and else a build one of
/// the build adapters knows (<see cref="IBuildAdapter.Builds"/>), named by its adapter's type. The one owner of the question;
/// no list of programs is kept here. A run that only asks a program what it is runs nothing heavy, whichever program it is
/// (<see cref="OnlyAsks"/>); and where what a program is given cannot be told - a shell's, an interpreter's or another
/// program's that runs its words as code (<see cref="ProgramRole.InlineCode"/>), one's an option of which hands it code or a
/// command (<see cref="ProgramRole.OptionCode"/>, a wrapper's own), a wrapper whose own words its row does not read - the
/// program is heavy by its name: a wait at most, the safe side.
/// </summary>
public static class HeavyCommands
{
    /// <summary>How a program is asked its version or its help, by build tools and test runners alike.</summary>
    private static readonly HashSet<string> Questions = new(StringComparer.OrdinalIgnoreCase)
    {
        "--version", "-version", "/version", "-ver", "/ver", "--help", "-help", "/help", "-h", "/h", "-?", "/?",
    };

    /// <summary>
    /// What heavy program <paramref name="command"/> - a program and its arguments - is: none where it only asks the program
    /// what it is (<see cref="OnlyAsks"/>); else the runner of the first shard strategy that would split its tests, else the
    /// type of the build adapter whose build it is; <see langword="null"/> where it is neither. Where a strategy cannot read
    /// what tells how the program starts its runner - the <c>global.json</c> above it - the program is heavy by its own name:
    /// a wait at most, the safe side. A project's <c>package.json</c> that does not read names no script, as npm reads it;
    /// each project file is read once, however many strategies ask of it (<see cref="ProjectScripts"/>). A strategy tells
    /// whether it serves a command by its words alone, its runner's tree handed no variable, so what a wrapper hands the
    /// command (<see cref="CommandPlace.Past"/>) changes no recognition.
    /// </summary>
    /// <param name="command">The program, then its arguments.</param>
    /// <param name="place">Where it starts.</param>
    public static string? Of(IReadOnlyList<string> command, CommandPlace place) => Recognized(command, place, new ProjectScripts());

    /// <summary>What heavy program <paramref name="command"/> is, as <see cref="Of"/> says, its project files read once for the check <paramref name="scripts"/> keeps.</summary>
    /// <param name="command">The program, then its arguments.</param>
    /// <param name="place">Where it starts.</param>
    /// <param name="scripts">What the check has read of the project files.</param>
    private static string? Recognized(IReadOnlyList<string> command, CommandPlace place, ProjectScripts scripts)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(place);

        if (command.Count == 0 || string.IsNullOrWhiteSpace(command[0]))
        {
            return null;
        }

        var program = command[0];
        var name = ProgramTable.Name(program);
        var arguments = command.After(1);

        if (OnlyAsks(arguments, ProgramTable.RowOf(program)))
        {
            return null;
        }

        try
        {
            var tests = TestsOf(program, arguments, place, scripts);

            if (TestShardStrategies.All.FirstOrDefault(strategy => strategy.Matches(tests)) is { } strategy)
            {
                return strategy.Runner;
            }
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception) || KnownCauses.Answerable(exception) || exception is JsonException
            or NotSupportedException or InvalidDataException or ArgumentException)
        {
            return name;
        }

        return BuildAdapters.All.FirstOrDefault(adapter => adapter.Builds(name, arguments))?.Type;
    }

    /// <summary>
    /// Whether <paramref name="arguments"/> only ask a program what it is - its version or its help, CMake's <c>--help-*</c>
    /// among them - and so run nothing of it: at least one such question, and every option among them one, whatever words
    /// name what the program is asked of (<c>dotnet build --help</c>, <c>dart compile --help</c>,
    /// <c>cmake --help-command add_library</c>); or one of the program's own its row names (<see cref="ProgramRow.Questions"/>:
    /// <c>dotnet --info</c>, <c>dotnet --list-sdks</c>), which asks the program itself, so only where every word is a
    /// question - a word naming what it runs (<c>dotnet run --info</c>, <c>dotnet app.dll --info</c>) hands that the option.
    /// A question every program is asked by, a word no option is right after it, is none: that word is the value of an
    /// option of the program's own spelt alike (<c>cargo install --version 14.0.0 ripgrep</c>, <c>gem install x --version
    /// 1.2</c>, dvm's <c>exec --version 1.40.0</c>, the version of the deno it runs), so the run may do all it would - a help's
    /// topic (<c>cmake --help-command add_library</c>) is the question's own. Any other option - a setting, a <c>--</c> before the words a program it runs is given - and it may run all it would:
    /// none of them is read as one. Each question begins with a dash or a slash, as an option does, so the words that
    /// do are looked at in turn, each once, and the others passed over (<see cref="WordsAfter.Marked(IReadOnlyList{string}, int)"/>).
    /// </summary>
    /// <param name="arguments">The program's arguments.</param>
    /// <param name="row">The program's row in the table of programs; none where it has none.</param>
    internal static bool OnlyAsks(IReadOnlyList<string> arguments, ProgramRow? row)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var asked = false;
        var own = false;
        var questions = 0;

        for (var at = arguments.Marked(0); at < arguments.Count; at = arguments.Marked(at + 1))
        {
            Work.Step();

            var argument = arguments[at];

            if (row is not null && row.Questions.Contains(argument, StringComparer.Ordinal))
            {
                own = true;
            }
            else if (Questions.Contains(argument) ? at + 1 >= arguments.Count || arguments.Marked(at + 1) == at + 1 : argument.StartsWith("--help-", StringComparison.Ordinal))
            {
                asked = true;
            }
            else
            {
                return false;
            }

            questions++;
        }

        return own ? questions == arguments.Count : asked;
    }

    /// <summary>
    /// What <paramref name="argv"/> - a runner's step or a set-up's command, a program and its arguments, never a shell
    /// string - runs: its program read by the one table of the programs that run an argument as code or as a command
    /// (<see cref="ProgramTable"/>), never by a grammar, and the variables its own configuration assigns it by the one table
    /// of those that choose what runs (<see cref="ProgramVariables"/>, <see cref="CommandPlace.Assigned"/>). A wrapper whose row reads where its command begins
    /// (<see cref="ProgramTable.DirectoryOf"/>, its <c>begins</c>) - <c>env</c>, <c>nice -n10</c>, <c>timeout 60</c>, <c>xargs</c> - is read past
    /// to that command, and a .NET tool runner (<c>dotnet tool run</c>, <c>dotnet tool exec</c>, <c>dnx</c>, dotnet running a
    /// local tool) to the tool it runs (<see cref="ToolRunners.ToolAt"/>); a program named by a Windows short name is read as
    /// its long name where the command starts (<see cref="CommandPlace.LongName"/>). Each is read where its words move it
    /// (<see cref="ProgramTable.DirectoryOf"/>): a wrapper's command where it runs it (<c>env -C web</c>), a program's own
    /// run there too - its words but those that move it (<see cref="DirectoryMoved.There"/>: <c>npm --prefix web test</c> is
    /// <c>npm test</c> in web) - the heavier of that and where it starts; npm's run in the packages of its workspace its
    /// options choose (<c>npm -w web</c>, <c>npm_config_workspaces</c>, <c>workspaces=true</c> in its project's
    /// <c>.npmrc</c>) in each of them alone, and beside its project, where none does, in each npm reads its root's name of
    /// that project as too, where the tree tells them (<see cref="CommandPlace.Chosen"/>), heavy by its
    /// name, none of its scripts read, where it does not; one run where none of its words names, or in one a word names
    /// that its row does not read (<c>pkexec</c>), is heavy by the mover's name where it reads light, and so where a
    /// variable of its environment runs it elsewhere as an option of its would (<c>PNPM_CONFIG_DIR</c>,
    /// <see cref="CommandPlace.Placed"/>), or a settings file of its project does, or may
    /// (<c>global=true</c> in <c>.npmrc</c>, <c>--cwd</c> in <c>.yarnrc</c>, <c>global: true</c> in
    /// <c>pnpm-workspace.yaml</c>, <see cref="CommandPlace.Configured"/>), saying why; and one run in each package of a workspace it finds above where it reads its words (<c>pnpm install</c>,
    /// <see cref="CommandPlace.Sought"/>) is too, each package's scripts unread - read in the workspace's own directory as
    /// well where the tree tells it, the heavier answer. The program it runs in the end is heavy
    /// as the recognitions say (<see cref="Of"/>); but where it is a package manager running the scripts of the project's
    /// <c>package.json</c> (<see cref="RunnerStart.ScriptsRun"/>) - its lifecycle's among them - each script whose words are
    /// all plain (<see cref="PlainWords.Of"/>) is read as a command of its own is, a script another runs followed, each read
    /// once, and what the manager runs itself before them read first as that command is (pnpm's install before its run's
    /// script, <see cref="PackageScripts.First"/>) - the scripts that run each other walked over one list, never by a call
    /// inside another, each read again only where a run of it hands it other words, runs it as another account or in
    /// an environment that differs in a variable, where the reading asks it, or, on Windows, spells its directory otherwise; else it is light where the table holds no row of it, or a row of a program that runs code or a command only by
    /// its options none of whose words hands it one (<see cref="ProgramRole.OptionCode"/>: <c>git status</c>, <c>make</c>),
    /// and heavy by its name where it does: a shell, an interpreter or any program that runs its words as code, one whose
    /// options hand it code or a command (<c>git -c</c>, <c>tar --to-command</c>), a wrapper whose words its row does not
    /// read, whose command cannot be told or whose own option or variable hands it code or a command (<c>env -S</c>,
    /// <c>env GIT_SSH_COMMAND=...</c>), a package runner - and any program it runs in the end, where a variable its own
    /// configuration assigns it hands code (<c>GIT_SSH_COMMAND</c>, <c>NODE_OPTIONS=--import=data:...</c>).
    /// What is heavy only for a place or an environment nobody can tell - a project's files in a directory none of its words
    /// names, those a variable past sudo may name - is never read as a second command beside this tool, whose own words are
    /// told: <c>sudo npm run legs</c>, whose script runs this tool, runs this tool alone.
    /// Heavy by the manager's name too: a script whose words are not all plain, scripts
    /// that run each other round, whatever words each turn adds, one read again for any of these that runs another
    /// read already otherwise again, saying why, a manager given an option it may read as its own, naming another project, and one whose
    /// project's scripts cannot be told (<see cref="ProjectFile.Unread"/>), saying why (<see cref="CommandsRun.Why"/>). This tool
    /// (<see cref="ToolRunners.NamesThisTool"/>) - its command or its package's name, in any case, by any path, run by a .NET
    /// tool runner or not - is never heavy. Each word is looked at once, the words a script is handed shared with the command
    /// that hands them and never copied (<see cref="SharedWords"/>) - those of a program run in the end read once for each
    /// such run - each script read once, and once more for each run of it otherwise in any of these by one read the first
    /// time, and each project file once (<see cref="ProjectScripts"/>):
    /// linear in the words, the scripts, the runs of one another they name and the files read.
    /// </summary>
    /// <param name="argv">The command: a program and its arguments, never a shell string.</param>
    /// <param name="place">Where it starts.</param>
    /// <exception cref="UntoldPathException">
    /// Where a program named by a Windows short name leads cannot be told (<see cref="CommandPlace.LongName"/>), or the way
    /// to where a command seeks its workspace (<see cref="CommandPlace.Sought"/>).
    /// </exception>
    public static CommandsRun Read(IReadOnlyList<string> argv, CommandPlace place)
    {
        ArgumentNullException.ThrowIfNull(argv);
        ArgumentNullException.ThrowIfNull(place);

        return new Reading(place).Of(argv);
    }

    /// <summary>
    /// One reading of what a command runs (<see cref="Read"/>): its program, through the wrappers before it, and the scripts
    /// of the project's <c>package.json</c> it runs, and each script those run - each command read over one list of those
    /// begun (<see cref="Of"/>), never by a call inside another, so no line of scripts however long, and no settings file,
    /// ends the process on its stack; each script read once, and again only where it is run otherwise (<see cref="Met"/>) - and each project
    /// file once, for every strategy and every script alike (<see cref="ProjectScripts"/>).
    /// </summary>
    private sealed class Reading
    {
        /// <summary>Where the command starts, what this reading asks of its environment kept (<see cref="EnvironmentAsks"/>).</summary>
        private readonly CommandPlace _start;

        /// <summary>What this reading asked of the environments its commands start with.</summary>
        private readonly EnvironmentAsks _asks;

        private readonly ProjectScripts _files = new();

        /// <summary>What makes the words of each command of this reading: those a script is handed are the last of the command that runs it, themselves (<see cref="SharedWords"/>).</summary>
        private readonly SharedWords.Store _words = new();

        /// <summary>Whether a variable the command's own configuration assigns it hands code (<see cref="ProgramVariables.Handing"/>): every program it runs is given it.</summary>
        private readonly bool _handed;

        /// <summary>Each script met, by its project's directory and its name.</summary>
        private readonly HashSet<ScriptAt> _met = [];

        /// <summary>Each script whose command is being read: those begun and not ended.</summary>
        private readonly HashSet<ScriptAt> _reading = [];

        /// <summary>Each reading made of a script: the script, its project's directory as its manager gives it, the words it was handed, where it was run, and what is read of it.</summary>
        private readonly List<(ScriptAt Script, string Directory, SharedWords Handed, CommandPlace Here, CommandRead Read)> _made = [];

        /// <summary>
        /// The readings made (<see cref="_made"/>), the words each was handed known by their list, one for the same words
        /// (<see cref="SharedWords.Store"/>), each environment as what was asked so far tells it
        /// (<see cref="CommandPlace.Heard"/>), with what is read of it: what every run of it alike runs, whichever asks.
        /// </summary>
        private readonly Dictionary<(ScriptAt Script, string Directory, SharedWords Handed, string Heard), CommandRead> _known = [];

        /// <summary>How many things had been asked (<see cref="EnvironmentAsks.Count"/>) when <see cref="_known"/> was told by them.</summary>
        private int _told;

        /// <summary>The reading of a command started at <paramref name="place"/>.</summary>
        /// <param name="place">Where it starts.</param>
        public Reading(CommandPlace place)
        {
            _asks = new EnvironmentAsks(place.Platform);
            _start = place with { Asks = _asks, Scripts = _files };
            _handed = place.Assigned is { } assigned && ProgramVariables.Handing(assigned) is not null;
        }

        /// <summary>
        /// The heavy program <paramref name="command"/> runs, and this tool where it runs it: each program read in the
        /// directory the words before it move it to (<see cref="ProgramTable.DirectoryOf"/>:
        /// <c>env -C web npm test</c> runs web's scripts) - where its row does not read which of its words are its own, its
        /// words but those that move it (<see cref="DirectoryMoved.There"/>) read there and where it starts, as it would run
        /// in each, there alone where it moves itself there first (<see cref="Places"/>: pnpm's <c>--dir</c>, git's <c>-C</c>), and at the root of the workspace it runs its command in each package of where the tree tells it, the
        /// heavier answer (<see cref="Places"/>); where it runs its command in a directory none of its words names
        /// (pkexec's in its user's home, find's <c>-execdir</c>), what that command runs read on, and heavy by the name of the
        /// program that moved it where that reads light - a project's files there unread. Each command it runs is read by a
        /// reading of its own (<see cref="Unfolded"/>), the list of those begun held here: the last begun goes on until it
        /// asks another command read, or ends.
        /// </summary>
        /// <param name="command">The program, then its arguments.</param>
        public CommandsRun Of(IReadOnlyList<string> command)
        {
            var whole = new CommandRead(_words.Of(command), _start, again: false);
            var begun = new Stack<IEnumerator<CommandRead>>([Unfolded(whole).GetEnumerator()]);

            while (begun.TryPeek(out var last))
            {
                if (last.MoveNext())
                {
                    begun.Push(Unfolded(last.Current).GetEnumerator());
                }
                else
                {
                    begun.Pop().Dispose();
                }
            }

            return whole.Heaviest;
        }

        /// <summary>
        /// Reads what <paramref name="asked"/> runs, as <see cref="Of"/> says - a wrapper's command given the words its row
        /// gives it in the place of its own where it does (<see cref="CommandStart.Line"/>: corepack's use runs the manager's
        /// install) - and keeps it there (<see cref="CommandRead.Run"/>), with the name it is heavy by where it reads
        /// light apart: the program that moved it where none of its words names (<see cref="CommandRead.Untold"/>), or into
        /// each package of a workspace (<see cref="CommandRead.Others"/>). Answers each command its programs run in their
        /// turn, to be read before it goes on.
        /// </summary>
        /// <param name="asked">The command to read.</param>
        private IEnumerable<CommandRead> Unfolded(CommandRead asked)
        {
            var command = asked.Words;
            var here = asked.Here;
            var at = 0;

            while (at < command.Count && !string.IsNullOrWhiteSpace(command[at]))
            {
                Work.Step();

                var word = command[at];

                if (ToolRunners.NamesThisTool(word))
                {
                    asked.Run = new CommandsRun(null, word);
                    yield break;
                }

                // A short name whose long name is not found names a program nobody can tell: heavy by its name.
                if (here.LongName(word) is not { } program)
                {
                    asked.Run = new CommandsRun(ProgramTable.Name(word), null);
                    yield break;
                }

                var words = command.From(at, program);

                if (ToolRunners.ToolAt(words) is { } tool)
                {
                    at += tool;
                    continue;
                }

                var row = ProgramTable.RowOf(program);
                var start = CommandStart.Unread;
                var moved = row is null ? DirectoryMoved.None : ProgramTable.DirectoryOf(row, words, out start);

                // Where npm takes its root, by its words alone: one value, for each place this command is read in.
                var npm = here.NpmRooted(moved);

                // What its environment and its project's settings say of where it runs its command beside its words, where it
                // runs any.
                if (row?.Moves is { } beside && (beside.Variables.Count > 0 || beside.Settings is not null) && !OnlyAsks(words.After(1), row))
                {
                    moved = here.Configured(row, here.Placed(row, moved, unheardMoves: true), npm);
                }

                // The workspace it runs its command in each package of, where it seeks one: told by the tree it works in.
                moved = here.Sought(moved, here.Moved(moved).Start);

                var name = ProgramTable.Name(program);

                // The packages of its workspace its options choose (npm's -w, --workspaces), or npm reads its root's name of its
                // project as where none does, each run in where the tree tells them; which, where it does not, no reading of what it runs tells, so none is read: heavy by its name for
                // what nobody can tell, as a move untold is (CommandRead.Untold).
                if (row?.Moves?.Selecting is not null && (moved.Selected is not null || !OnlyAsks(words.After(1), row)))
                {
                    (moved, var unchosen) = here.Chosen(row, moved, npm);

                    if (unchosen is { } why)
                    {
                        asked.Untold ??= new CommandsRun(name, null, $"'{name}' is heavy by its name, for it runs its command {why}");
                        yield break;
                    }
                }

                // Its command run in a directory none of its words names may run what the files there say, and one run in each
                // package of a workspace the tree tells runs what each package's say, which no reading here reads: heavy by its
                // name where the command reads light.
                if (moved.Untold is { } where)
                {
                    asked.Untold ??= new CommandsRun(name, null, moved.BesideWords ? $"'{name}' is heavy by its name, for it runs its command {where}" : null);
                }
                else if (moved.Workspace is not null)
                {
                    asked.Others ??= new CommandsRun(name, null);
                }

                if (row is { Role: ProgramRole.Wrapper, Start: not null })
                {
                    if (start.Index is { } next)
                    {
                        // Its command given words in the place of those after its first (corepack's use: the manager's install).
                        command = _words.Of(start.Line(command, at));
                        at += next;
                        here = here.Moved(moved).Past(name, row, start);
                        continue;
                    }

                    // A wrapper that runs no command runs nothing heavy; one whose command cannot be told may run any.
                    asked.Run = new CommandsRun(start.Read ? null : name, null);
                    asked.Untold = asked.Others = null;
                    yield break;
                }

                // Its words but those its place was read from (DirectoryMoved.There, the one owner of what the move consumed),
                // read where it starts and in each place it runs them in besides: npm's --prefix web test is npm test, at the
                // start and in web - pnpm's -C web install, read in web alone, runs web's scripts and the workspace's root
                // project's, and its install --ignore-workspace is its install where it starts.
                var own = _words.Of(moved.There(words));
                CommandsRun? run = null;

                foreach (var there in Places(here, moved))
                {
                    var (ran, scripts) = Program(own, row, there, moved.Alone, npm);

                    if (scripts is not null)
                    {
                        var manager = new CommandRead(own, there, asked.Again);

                        foreach (var each in Scripts(manager, scripts))
                        {
                            yield return each;
                        }

                        // What a script of it is heavy by where it reads light before what this command is.
                        asked.Untold = manager.Untold ?? asked.Untold;
                        asked.Others = manager.Others ?? asked.Others;
                        ran = manager.Run;
                    }

                    // The heavier answer, with why where it says one: the heavy program's own.
                    run = run is null ? ran : (ran.Heavy is null ? run : ran) with { Tool = ran.Tool ?? run.Tool };
                }

                asked.Run = run ?? asked.Run;
                yield break;
            }

            asked.Untold = asked.Others = null;
        }

        /// <summary>
        /// What the program <paramref name="command"/> runs in the end runs: the scripts a package manager runs
        /// (<see cref="RunnerStart.ScriptsRun"/>), answered to be read (<see cref="Scripts"/>) - each with the words it is
        /// handed, so what they run tells what the command does, and no recognition is asked of the manager's own words but
        /// where which scripts it runs cannot be told; else heavy as the recognitions say
        /// (<see cref="HeavyCommands.Of"/>); else light where
        /// the table holds no row of it (<paramref name="row"/>), or one that runs code or a command only by its options
        /// (<see cref="ProgramRole.OptionCode"/>) where none of its words hands it one (<see cref="ProgramTable.HandsCode"/>),
        /// and no variable the command's own configuration assigns hands it code (<see cref="CommandPlace.Assigned"/>); and
        /// heavy by its name where one does - but where it only asks the program what it is.
        /// </summary>
        /// <param name="command">The program and its words, but those its place was read from.</param>
        /// <param name="row">Its row in the table of programs; none where it has none.</param>
        /// <param name="here">Where it reads them.</param>
        /// <param name="alone">Whether one of its words runs it outside any workspace (<see cref="DirectoryMoved.Alone"/>).</param>
        /// <param name="npm">Where npm takes its root for the command, wherever it is read (<see cref="CommandPlace.NpmRooted"/>).</param>
        private (CommandsRun Run, PackageScripts? Scripts) Program(SharedWords command, ProgramRow? row, CommandPlace here, bool alone, Lazy<NpmRoot> npm)
        {
            if (OnlyAsks(command.From(1), row))
            {
                return (new CommandsRun(null, null), null);
            }

            var scripts = RunnerStart.ScriptsRun(here.Runner(here.Start, alone, npm), command[0], command.From(1));

            if (scripts is not { Unread: false } && Recognized(command, here, _files) is { } heavy)
            {
                return (new CommandsRun(heavy, null), null);
            }

            if (scripts is not null)
            {
                return (new CommandsRun(null, null), scripts);
            }

            var plain = !_handed && (row is null || (row.Role == ProgramRole.OptionCode && ProgramTable.HandsCode(row, command) is null));

            return (new CommandsRun(plain ? null : ProgramTable.Name(command[0]), null), null);
        }

        /// <summary>
        /// The places a command runs its words in, each read as it would run there: <paramref name="here"/>, where it starts -
        /// but where its words move a program that moves itself there before it reads any other (<see cref="DirectoryMoved.Command"/>,
        /// <see cref="DirectoryMoves.Itself"/>: pnpm's <c>--dir</c>, git's <c>-C</c>), which reads none of them where it starts; and where its
        /// words move it, the directory its values name (<see cref="CommandPlace.Moved"/>), and the root of the workspace it
        /// runs its command in each package of, where the tree tells it (<see cref="WorkspaceSought.Found"/>) - both, for
        /// pnpm's <c>-C web install</c> runs web's scripts and the workspace root project's alike.
        /// </summary>
        private static IEnumerable<CommandPlace> Places(CommandPlace here, DirectoryMoved moved)
        {
            // Each package of its workspace its options choose, or, none doing so, its root's name of its project, alone
            // (DirectoryMoved.Chosen).
            if (moved.Chosen.Count > 0)
            {
                foreach (var package in moved.Chosen)
                {
                    yield return here with { Start = package };
                }

                yield break;
            }

            if (moved.Values.Count == 0 || moved.Command is null)
            {
                yield return here;
            }

            if (moved.Values.Count > 0)
            {
                yield return here.Moved(moved);
            }

            if (moved.Workspace?.Found is { } workspace)
            {
                yield return here with { Start = workspace };
            }
        }

        /// <summary>
        /// Reads what the project's scripts <paramref name="manager"/> - a program and its arguments - has its package manager
        /// run (<see cref="RunnerStart.ScriptsRun"/>) run: each read as a command of its own is, where its words are all plain
        /// (<see cref="PlainWords.Of"/>) - read so by every shell the manager may hand it to - its program the word after the
        /// assignments it begins with (<c>NODE_ENV=test jest</c>, <see cref="PlainWords.Assignments"/>), read in the
        /// environment they give it as env's are (<see cref="CommandPlace.Given"/>), a script it runs
        /// followed through the same reading, the words the command hands on read with the script's own; heavy by the
        /// manager's name where that cannot be told: a word of the command the manager may read as an option of its own, a
        /// project whose scripts cannot be told (<see cref="ProjectFile.Unread"/>) - saying why (<see cref="CommandsRun.Why"/>) - a script whose words
        /// are not all plain or a word handed on that is not, a script that gives its program a variable that chooses what
        /// runs and hands code, and one whose own run is met while it is read or may grow (<see cref="Met"/>). What the manager runs itself before them
        /// (<see cref="PackageScripts.First"/>: pnpm's install before its run's script) is read first as that command of its
        /// own is, where it runs it - heavy as it is, and heavy by the name that moves it only where it and the scripts all
        /// read light; and only so where it is read as running for what cannot be told (<see cref="PackageScripts.FirstWhy"/>),
        /// never a second command beside this tool (<see cref="CommandRead.Untold"/>). Each is read to the last, though one
        /// before it is heavy: this tool run by any of them is run beside that one. Keeps what they run in
        /// <paramref name="manager"/>; answers each command they run, to be read before it goes on.
        /// </summary>
        /// <param name="manager">The package manager's command.</param>
        /// <param name="scripts">The scripts it has the manager run.</param>
        private IEnumerable<CommandRead> Scripts(CommandRead manager, PackageScripts scripts)
        {
            var name = ProgramTable.Name(manager.Words[0]);

            if (scripts.Unread)
            {
                manager.Run = new CommandsRun(name, null, scripts.Why is { } unread ? $"'{name}' is heavy by its name, for {unread}" : null);
                yield break;
            }

            string? tool = null;
            CommandsRun? heavy = null;
            CommandRead? before = null;

            if (scripts.First is { } first)
            {
                before = new CommandRead(_words.Of([manager.Words[0], .. first]), manager.Here, manager.Again);

                yield return before;

                tool = before.Run.Tool;

                // One read as running for what cannot be told runs no program anyone can tell it runs.
                if (before.Run.Heavy is not null && scripts.FirstWhy is null)
                {
                    heavy = before.Run;
                }
                else if (before.Run.Heavy is not null)
                {
                    manager.Untold = First(before.Run);
                }
            }

            foreach (var script in scripts.Run)
            {
                Work.Step();

                // Its project's directory, where its manager starts it, wherever below it the manager was started; where the way
                // there cannot be read, said, the manager heavy by its name.
                var leads = manager.Here.ProjectLeads(script.Directory);

                if (leads.Path is not { } directory)
                {
                    heavy ??= new CommandsRun(name, null, $"'{name}' is heavy by its name, for {leads.Untold}");
                    continue;
                }

                var at = new ScriptAt(directory, script.Name);
                var there = manager.Here.Start == script.Directory ? manager.Here : manager.Here with { Start = script.Directory };
                var handed = _words.Of(script.Handed);
                var met = Met(manager, at, script.Directory, handed, out var known);

                if (known is not null)
                {
                    Runs(known);
                    continue;
                }

                // One run otherwise again by one run otherwise again: what that runs is not read, saying so.
                if (met == ScriptMet.Further)
                {
                    heavy ??= new CommandsRun(
                        name,
                        null,
                        $"'{name}' is heavy by its name, for the script '{script.Name}' of '{script.Directory}' is run again with other words, as another account, "
                            + "in another environment or by another spelling of its directory, by a script itself run again so");
                    continue;
                }

                // Its text's words, then those it is handed, which are plain (PackageScript.Handed).
                if (met == ScriptMet.Round || PlainWords.Parted(script.Text) is not { } own || _words.Of(own, handed) is not { Count: > 0 } words
                    || Assigned(words) is not { } assigned)
                {
                    // A script that runs itself, through others or not, runs on as no reading can tell; a script whose words
                    // a shell may read otherwise than they are written may run anything; and so may one that gives its
                    // program a variable that chooses what runs and hands code.
                    heavy ??= new CommandsRun(name, null);
                    continue;
                }


                // Its program stands after the assignments it begins with, which the shell gives it; one of assignments alone
                // runs nothing.
                var ran = new CommandRead(
                    words.From(assigned.Count),
                    assigned.Count == 0 ? there : there.Given(new HandedEnvironment(Cleared: false, Unset: [], assigned), name),
                    again: met == ScriptMet.Again);

                _made.Add((at, script.Directory, handed, manager.Here, ran));
                _known[(at, script.Directory, handed, manager.Here.Heard(_asks))] = ran;
                _reading.Add(at);

                if (assigned.Count < words.Count)
                {
                    yield return ran;
                }

                _reading.Remove(at);
                Runs(ran);
            }

            manager.Run = (heavy ?? manager.Run) with { Tool = tool };

            // An install that runs the scripts of a workspace's packages too, none of which is read here.
            if (scripts.Packages is { } packages)
            {
                manager.Others ??= new CommandsRun(name, null, $"'{name}' is heavy by its name, for {packages}");
            }

            // The install run first, where it reads light but for a place it runs in that is not read, or the packages of the
            // workspace it runs in.
            if (before is not null)
            {
                manager.Others ??= scripts.FirstWhy is null ? before.Others : null;
                manager.Untold ??= (before.Untold ?? before.Others) is { } untold ? First(untold) : null;
            }

            // What a script of it runs, the manager runs: heavy as the script's command is, why and all.
            void Runs(CommandRead script)
            {
                tool ??= script.Run.Tool;
                heavy ??= script.Run.Heavy is null ? null : script.Run;
                manager.Untold ??= script.Untold;
                manager.Others ??= script.Others;
            }

            // What the install its manager may run first is read to run, saying why it is read as one that runs, where what
            // sets its check could not be told - the one saying of it, whether a script of it is heavy or a place it runs in
            // is not read.
            CommandsRun First(CommandsRun run)
                => run is { Heavy: { } program, Why: null } && scripts.FirstWhy is { } why
                    ? run with { Why = $"'{program}' runs in the install that '{name}' may run first, its check of the project's dependencies read as installing for {why}" }
                    : run;
        }

        /// <summary>
        /// How <paramref name="manager"/>'s run of the script at <paramref name="at"/>, handing it <paramref name="handed"/>,
        /// stands to what is read already. A script is one by its project's directory and its name, for what it runs is told
        /// by its text there, the words it is handed, the environment it is run in, the account it is run as and how its
        /// manager spells that directory, from which its own commands look above it on Windows
        /// (<see cref="CommandPlace.StartedIn"/>): read anew where any of these differs - the environment and the account told by what this reading asked of them alone
        /// (<see cref="CommandPlace.Heard"/>), so a variable no reading asks (<c>NODE_ENV</c>) makes no other run of it - one
        /// read in any letter case told by the whole set of its casings, one number for the same set however its words made
        /// it - nor an account whose home none asks - and never again where none does
        /// (<see cref="ScriptMet.Read"/>). One met while it is read runs itself round, whatever it is handed, for its words may
        /// grow at each turn (<c>npm run test -- --ci</c> as the script <c>test</c>): no reading ends it
        /// (<see cref="ScriptMet.Round"/>); and one read already that is run otherwise in any of these by
        /// a script itself read again so is not read on either: what each turn adds would be read anew at every one
        /// (<see cref="ScriptMet.Further"/>). So a script is read once, and once more for each run of it by the scripts read the
        /// first time: the readings are linear in the scripts and the runs they name, however those fan out - the things
        /// asked a fixed count, so those readings are told again that many times at most (<see cref="EnvironmentAsks"/>).
        /// </summary>
        /// <param name="manager">The package manager's command that runs the script.</param>
        /// <param name="at">The script.</param>
        /// <param name="directory">Its project's directory, as its manager gives it.</param>
        /// <param name="handed">The words it is handed, each plain.</param>
        /// <param name="known">What is read of it, where it is read already (<see cref="ScriptMet.Read"/>); none where it is not.</param>
        private ScriptMet Met(CommandRead manager, ScriptAt at, string directory, SharedWords handed, out CommandRead? known)
        {
            known = null;

            if (_reading.Contains(at))
            {
                return ScriptMet.Round;
            }

            if (_met.Add(at))
            {
                return ScriptMet.First;
            }

            // The readings made are told apart by what was asked since too: each told again, once for each thing this
            // reading asks - the variables, whose names are the programs' own, each once whatever its casings, and the
            // account's home.
            if (_told != _asks.Count)
            {
                _told = _asks.Count;
                _known.Clear();

                foreach (var (script, spelt, words, here, read) in _made)
                {
                    Work.Step();
                    _known[(script, spelt, words, here.Heard(_asks))] = read;
                }
            }

            return !_asks.Respelt && _known.TryGetValue((at, directory, handed, manager.Here.Heard(_asks)), out known) ? ScriptMet.Read
                : manager.Again ? ScriptMet.Further
                : ScriptMet.Again;
        }

        /// <summary>
        /// The assignments a script's <paramref name="words"/> begin with, before its program
        /// (<see cref="PlainWords.Assignments"/>), each a variable the shell gives the program - null where one chooses what
        /// runs and hands code (<see cref="ProgramVariables.Assigned"/>), and what the program runs cannot be told.
        /// </summary>
        private static IReadOnlyList<KeyValuePair<string, string>>? Assigned(IReadOnlyList<string> words)
        {
            var assigned = PlainWords.Assignments(words);

            return assigned.Any(each => ProgramVariables.Assigned(each.Name, each.Value, byName: false))
                ? null
                : [.. assigned.Select(each => KeyValuePair.Create(each.Name, each.Value))];
        }

        /// <summary>A script of a project's <c>package.json</c>: the directory the project's file is in, every link on the way followed, and its name there.</summary>
        /// <param name="Directory">The project's directory.</param>
        /// <param name="Name">The script's name.</param>
        private readonly record struct ScriptAt(string Directory, string Name);

        /// <summary>How a run of a script stands to the readings made and those begun (<see cref="Met"/>).</summary>
        private enum ScriptMet
        {
            /// <summary>Not met before.</summary>
            First,

            /// <summary>Read before, handed other words, run in another environment or its directory spelt otherwise: read again.</summary>
            Again,

            /// <summary>The same, run by a script itself read again: not read, for each turn could run another so.</summary>
            Further,

            /// <summary>Read before, handed the same: what it runs is known, and nothing more is read.</summary>
            Read,

            /// <summary>Run by itself, through others or not: no reading ends it.</summary>
            Round,
        }

        /// <summary>
        /// One command of a reading: its words, where it starts and, once it is read (<see cref="Unfolded"/>), what it runs.
        /// </summary>
        /// <param name="words">The program, then its arguments.</param>
        /// <param name="here">Where it starts.</param>
        /// <param name="again">Whether a script read again, run otherwise, runs it (<see cref="ScriptMet.Again"/>).</param>
        private sealed class CommandRead(SharedWords words, CommandPlace here, bool again)
        {
            /// <summary>The program, then its arguments.</summary>
            public SharedWords Words => words;

            /// <summary>Where it starts.</summary>
            public CommandPlace Here => here;

            /// <summary>Whether a script read again, run otherwise, runs it.</summary>
            public bool Again => again;

            /// <summary>What it runs; nothing until it is read.</summary>
            public CommandsRun Run { get; set; } = new(null, null);

            /// <summary>
            /// What it is heavy by only for a place or an environment nobody can tell, where everything read of it reads
            /// light: the name of the program that moved it where none of its words names, with why where a variable of its
            /// environment (<see cref="CommandPlace.Placed"/>) or a settings file of its project (<see cref="CommandPlace.Configured"/>)
            /// did (<see cref="DirectoryMoved.BesideWords"/>), or what an install read as running for what cannot be told runs
            /// (<see cref="PackageScripts.FirstWhy"/>); none where nothing is. A wait at most: never a second command beside
            /// this tool (<see cref="Heaviest"/>).
            /// </summary>
            public CommandsRun? Untold { get; set; }

            /// <summary>
            /// What it is heavy by for the packages of a workspace the tree tells, each of whose scripts it runs and none of
            /// which is read: the name of the program that runs in each (<see cref="DirectoryMoved.Workspace"/>,
            /// <see cref="PackageScripts.Packages"/>); none where it runs in none.
            /// </summary>
            public CommandsRun? Others { get; set; }

            /// <summary>
            /// What it runs, in all: the heavy program it is told to run, else the one it is heavy by for the packages of a
            /// workspace (<see cref="Others"/>), else, where it runs no command of this tool's own, by what nobody can tell
            /// (<see cref="Untold"/>) - which is no command beside this tool, whoever names the two: the tool's words are
            /// read, and nothing else is told to run. The one rule of it.
            /// </summary>
            public CommandsRun Heaviest
                => Run.Heavy is null && (Others ?? (Run.Tool is null ? Untold : null)) is { } by ? Run with { Heavy = by.Heavy, Why = by.Why } : Run;
        }
    }

    /// <summary>
    /// What takes the process slot <paramref name="argv"/> holds for its run, as the phase runner asks for it
    /// (<see cref="PhaseRequest.ProcessSlot"/>): the unit <paramref name="unit"/> of the work that runs it, asked of
    /// <paramref name="admit"/> (<see cref="LegWork.AdmitUnit"/>), where its program is heavy and it runs no command of
    /// this tool's own (<see cref="CommandsRun.Slotted"/>), asked saying why it is heavy where the reading says
    /// (<see cref="CommandsRun.Why"/>); <see langword="null"/> where it holds none. A runner's step and a set-up's up command
    /// ask by this - a leg's through its one ask (<see cref="UnansweredSlots.AdmitAsync"/>), so a place its ask meets in the
    /// machine's slot records leaves no down command of that leg asking them again.
    /// </summary>
    /// <param name="argv">The program and its arguments, as it starts.</param>
    /// <param name="place">Where it starts.</param>
    /// <param name="unit">The unit it asks under: its phase, as the leg's records name it.</param>
    /// <param name="admit">Asks the work's machine to take a unit of the work.</param>
    public static Func<CancellationToken, Task<Admission?>>? SlotOf(
        IReadOnlyList<string> argv,
        CommandPlace place,
        string unit,
        Func<UnitAdmission, CancellationToken, Task<Admission?>> admit)
    {
        ArgumentNullException.ThrowIfNull(admit);

        return Read(argv, place) is { Slotted: not null } run
            ? token => admit(UnitAdmission.HeavyProgram(unit, why: run.Why), token)
            : null;
    }

    /// <summary>A program's words as a leg's tests would be: what each strategy is asked whether it serves, the project files read once for the check <paramref name="scripts"/> keeps.</summary>
    private static SplitTests TestsOf(string program, IReadOnlyList<string> arguments, CommandPlace place, ProjectScripts scripts)
    {
        var none = new EnvironmentVariables();

        return new SplitTests
        {
            Invocation = new ResolvedTestInvocation(program, arguments, null, null, null, null, null, [], [], none, string.Empty, null, place.Start),
            Command = new TestCommand(program, arguments, none, place.Start),
            Results = place.Start,
            Start = place.Start,
            ApplicationsStart = place.Start,
            Tree = place.Tree,
            Platform = place.Platform,
            Files = place.Files,
            ProjectScripts = scripts,
            Variable = place.Variable,
            Variables = place.Variables,
        };
    }
}

/// <summary>
/// One leg's slot asks - its work's own, each phase and step it runs (<see cref="LegWork.AdmitUnit"/>), and of a leg
/// another machine dispatched here, how many of its shards may run at once (<see cref="GrantShards"/>), and its set-ups'
/// commands', each up command's (<see cref="HeavyCommands.SlotOf"/>) and each down command's (<see cref="FreeSlotOf"/>) -
/// every one made through its one keeper (<see cref="KeptAsync"/>): a unit's and a set-up command's through
/// <see cref="AdmitAsync"/>, the shards' grant through <see cref="GrantShards"/>. The keeper keeps the place the walk could
/// not see past that the first of them to meet its machine's slot records past one met - as it asked, or as a slot it handed
/// out was given back (<see cref="Admission.Telling"/>): after it no down command of the leg asks -
/// each runs without a slot, told where the place is - for those records answer none of them, and a slot ask that cannot
/// be answered must leave no set-up up. A down command's ask is the keeper's own (<see cref="FreeSlotAsync"/>), so it is
/// never made apart from the place the keeper holds. A leg a WSL distribution runs asks the machine the distribution runs
/// on, which answers such a place as the place (<see cref="ShardsLet.Untold"/>), met here as its own ask would meet it. One
/// per leg, made where the leg's work is (<c>LegRunService</c>) and handed to its set-ups
/// (<see cref="SetUps.LegSetUps.AroundAsync"/>); and one per typed <c>up</c> or <c>down</c>, made by
/// <see cref="SetUps.SetUpService"/> for its commands.
/// </summary>
public sealed class UnansweredSlots
{
    /// <summary>Why a program whose run lowers its machine's load runs without a slot once its run is stopping (<see cref="FreeSlotAsync"/>).</summary>
    private const string Stopping = "its run is stopping, and nothing is asked once it is";

    /// <summary>Asks the leg's machine to take a unit of its work.</summary>
    private readonly Func<UnitAdmission, CancellationToken, Task<Admission?>> _admit;

    /// <summary>The place the first ask, or the first giving back of a slot one handed out, met; null until one met it.</summary>
    private UntoldPathException? _place;

    /// <summary>
    /// The leg's slot asks, each made by <paramref name="admit"/> - and its shards', where the machine that dispatched it
    /// here lets them run, by <paramref name="grant"/>.
    /// </summary>
    /// <param name="admit">Asks the leg's machine to take a unit of its work.</param>
    /// <param name="grant">
    /// Asks the machine that dispatched the leg here how many of its shards may run at once; <see langword="null"/> where it
    /// is not asked (<see cref="LegWork.GrantShards"/>).
    /// </param>
    public UnansweredSlots(Func<UnitAdmission, CancellationToken, Task<Admission?>> admit, Func<int, CancellationToken, Task<ShardGrant>>? grant = null)
    {
        ArgumentNullException.ThrowIfNull(admit);

        _admit = admit;
        GrantShards = grant is null ? null : (shards, token) => KeptAsync(() => grant(shards, token));
    }

    /// <summary>
    /// Asks the machine that dispatched the leg here how many of its shards may run at once, as every slot ask of the leg is
    /// asked: the place that machine met holding them - its slot records leading past one, which it answers as the place -
    /// kept, where none was met before, and raised as it came; <see langword="null"/> where it is not asked
    /// (<see cref="LegWork.GrantShards"/>).
    /// </summary>
    public Func<int, CancellationToken, Task<ShardGrant>>? GrantShards { get; }

    /// <summary>The place the first ask, or the first giving back of a slot one handed out, met; null until one met it.</summary>
    public UntoldPathException? Place => Volatile.Read(ref _place);

    /// <summary>Why a down command after the place was met runs without a slot: its machine's slot records lead past it.</summary>
    /// <param name="place">The place met.</param>
    public static string Said(UntoldPathException place)
    {
        ArgumentNullException.ThrowIfNull(place);

        return $"this machine's slot records lead past a place this tool cannot see past, so no slot is asked for it: where {place.Leads}";
    }

    /// <summary>
    /// Asks the leg's machine to take <paramref name="unit"/> of its work, as every slot ask of the leg is asked: the place
    /// it meets kept, where none was met before - the first kept where the leg's asks meet it at once - and raised as it came;
    /// and so is a place giving back the slot it answers meets, wherever that is given back (<see cref="Admission.Telling"/>),
    /// so no down command after it asks.
    /// </summary>
    /// <param name="unit">The unit asked.</param>
    /// <param name="cancellationToken">Stops the ask.</param>
    /// <exception cref="UntoldPathException">The ask met its machine's slot records past a place the walk could not see past.</exception>
    public async Task<Admission?> AdmitAsync(UnitAdmission unit, CancellationToken cancellationToken)
        => (await KeptAsync(() => _admit(unit, cancellationToken)).ConfigureAwait(false))?.Telling(Keep);

    /// <summary>
    /// What takes the process slot <paramref name="argv"/> holds for its run where that run lowers its machine's load - a
    /// set-up's down command, which ends what its up commands brought up: as <see cref="HeavyCommands.SlotOf"/> takes one
    /// where it is heavy, but asked as one of these asks never waited for (<see cref="FreeSlotAsync"/>), asked until
    /// <paramref name="asking"/> stops, and not asked at all once one of them met its machine's slot records past a place
    /// the walk could not see past. A reading that meets such a place never keeps it from running: it is heavy by its
    /// program's name, the cautious side, asked saying where that place is - never raised, which would leave up what it
    /// was to bring down.
    /// </summary>
    /// <param name="argv">The program and its arguments, as it starts.</param>
    /// <param name="place">Where it starts.</param>
    /// <param name="unit">The unit it asks under: its phase, as the leg's records name it.</param>
    /// <param name="without">Told why the program runs without a slot, where it does.</param>
    /// <param name="asking">The stop of the run the program is of: nothing is asked once it has come.</param>
    public Func<CancellationToken, Task<Admission?>>? FreeSlotOf(
        IReadOnlyList<string> argv,
        CommandPlace place,
        string unit,
        Action<string> without,
        CancellationToken asking)
    {
        ArgumentNullException.ThrowIfNull(argv);
        ArgumentNullException.ThrowIfNull(without);

        CommandsRun run;

        try
        {
            run = HeavyCommands.Read(argv, place);
        }
        catch (UntoldPathException ex)
        {
            var name = ProgramTable.Name(argv[0]);

            run = new CommandsRun(name, null, $"'{name}' is heavy by its name, for where {ex.Leads}");
        }

        return run is { Slotted: not null }
            ? _ => FreeSlotAsync(unit, run.Why, without, asking)
            : null;
    }

    /// <summary>
    /// Takes a process slot, as one of these asks (<see cref="AdmitAsync"/>), for a program whose run lowers its machine's
    /// load - a set-up's down command, which ends what its up commands brought up, past its run's point of no return - by
    /// the heavy program's unit <paramref name="unit"/>, asked without a wait: the slot where one is free at once, else
    /// none, the program run without one and <paramref name="without"/> told why. Never waited for, and never refused for
    /// want of a slot, for a record it could not read or for anything else the ask failed of - a line it could not tell -
    /// for nothing a slot holds back is worth what the program would leave running, but a defect of this tool's the ask met,
    /// alone or beside its run's stop, which is raised as it is (<see cref="KnownCauses.MeaningAmong"/>), for a defect is
    /// never hidden behind a program run; and nothing is asked once
    /// <paramref name="asking"/>, its run's own stop, has come, for what its slot would be asked of may have gone with it - a
    /// WSL leg's dispatcher - and answer nobody. An ask that meets its machine's slot records past a place the walk could not
    /// see past keeps it and raises it as it came - the program not run, for
    /// whoever runs it to say and raise; once any of these asks - this one, an up command's, or a leg's work's own - or the
    /// giving back of a slot one of them handed out, told to this keeper as it is given back (<see cref="Admission.Telling"/>),
    /// has met such a place, it is not made: the program runs without asking, told where the place is, so a slot ask that
    /// cannot be answered leaves no set-up up.
    /// </summary>
    /// <param name="unit">The unit it asks under: its phase, as the leg's records name it.</param>
    /// <param name="why">Why its program is heavy, where the reading says (<see cref="CommandsRun.Why"/>).</param>
    /// <param name="without">Told why the program runs without a slot, where it does.</param>
    /// <param name="asking">The stop of the run the program is of.</param>
    /// <exception cref="UntoldPathException">
    /// The ask met its machine's slot records past a place the walk could not see past - raised as it came, so beside a second
    /// place, a failure or a stop it is what the two were raised together as (<see cref="KnownCauses.PlaceAmong"/>).
    /// </exception>
    /// <exception cref="InvalidOperationException">The ask met a defect of this tool's, raised as it came.</exception>
    public async Task<Admission?> FreeSlotAsync(string unit, string? why, Action<string> without, CancellationToken asking)
    {
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(without);

        if (asking.IsCancellationRequested)
        {
            without(Stopping);
            return null;
        }

        if (Place is { } met)
        {
            without(Said(met));
            return null;
        }

        Admission? taken;

        try
        {
            taken = await AdmitAsync(UnitAdmission.HeavyProgram(unit, waits: false, why: why), asking).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.NothingToSay(ex) && (!KnownCauses.Stopped(ex) || asking.IsCancellationRequested))
        {
            // Whatever it is - its run's stop, a record it could not read, a line the ask could not tell, its place given back,
            // each beside another among them - the program runs: told why, never kept from bringing down what it is to. A
            // defect of this tool's is none of it - alone, or beside its run's stop - nor is a place, whatever it was met
            // beside, by the one rule of nothing to say (KnownCauses.NothingToSay, a stop's KnownCauses.StoppedWithNothingToSay):
            // the defect raised as it is, ending 70, the place passing to be kept for the leg; and a stop is this ask's only
            // where its own token asked it. Memory that ran out is said and gone past here though nothing else goes on after it
            // (KnownCauses.EndsTheWork): only a program that brings a set-up down asks so, and one kept from running leaves
            // what holds this machine's memory up.
            without(KnownCauses.EachSaid(ex, met => KnownCauses.Stop(met) && asking.IsCancellationRequested ? Stopping : KnownCauses.Words(met)).TrimEnd('.'));
            return null;
        }

        if (taken?.Refusal is { } refusal)
        {
            taken.Dispose();
            without(refusal.TrimEnd('.'));
            return null;
        }

        return taken;
    }

    /// <summary>
    /// What <paramref name="ask"/> comes to, as every ask of the leg's is made: the place it meets kept (<see cref="Keep"/>)
    /// and raised as it came.
    /// </summary>
    private async Task<T> KeptAsync<T>(Func<Task<T>> ask)
    {
        try
        {
            return await ask().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Keep(ex);
            throw;
        }
    }

    /// <summary>
    /// Keeps the place the walk could not see past among what an ask of the leg's, or giving back a slot one of them handed
    /// out, met, where none was met before - the first kept where they meet it at once: the first of them where it met more
    /// than one, and one met beside a stop or a failure, read by what it was raised together as
    /// (<see cref="KnownCauses.PlaceAmong"/>), never by its type.
    /// </summary>
    /// <param name="met">What the ask, or the giving back, raised.</param>
    private void Keep(Exception met)
    {
        if (KnownCauses.PlaceAmong(met) is { } place)
        {
            Interlocked.CompareExchange(ref _place, place, null);
        }
    }
}
