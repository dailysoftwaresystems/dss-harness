using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Text;

namespace DssHarness.Core.Build;

/// <summary>
/// What else than a property can leave some of a leg's tests out, or have tests that failed pass, as <c>dotnet test</c>
/// runs them: a run settings file VSTest is given, the configuration file beside a test application of
/// Microsoft.Testing.Platform, and a variable such an application is started with. None of them is ever said in a message,
/// only which property or variable gives it, and the element that leaves tests out.
/// </summary>
/// <remarks>
/// <para>
/// VSTest is given the file <see cref="SettingsProperty"/> names, or else the one <see cref="SettingsFileProperty"/> names,
/// as it is written, and reads one whose name is not whole from the project's directory: the directory the .NET SDK
/// 10.0.115's MSBuild makes current before every task, and the one 11.0.100's gives each task as its own. It decodes the
/// file by its byte order mark, or else as UTF-8, before it reads it as XML with no DTD, and finds its filter at
/// <c>RunSettings/RunConfiguration/TestCaseFilter</c>, by that case alone; a filter its command line gives is added to that
/// one, and replaces nothing. A file of the old kinds (<see cref="LegacySettings"/>) it never reads, and gives MSTest with
/// <c>ForcedLegacyMode</c> on. The adapters read their own sections: xUnit's <c>Explicit</c>, as its own enumeration
/// parses it, in any case, so <c>2</c> and <c>off,only</c> are <c>only</c> too; NUnit's <c>Where</c>, a filter; and MSTest's
/// <c>ForcedLegacyMode</c>, and <c>EnableBaseClassTestMethodsFromOtherAssemblies</c> off, which finds no test a class of
/// another assembly holds. How NUnit and MSTest spell theirs, and what MSTest does in its legacy mode, is not installed here
/// to be read, so those are told in any case. Anything else of the file - coverage, parallelism, loggers, parameters -
/// leaves no test out. What VSTest is given on its command line (<see cref="CommandLineSettingsProperty"/>) is judged by
/// the same rules, each setting by the element it names below the root alone: its value is said only where a rule has forms
/// for it (<see cref="SettingThatChooses.Values"/>: <c>true</c> or <c>false</c>, or xUnit's names, a number or a list of
/// them) and otherwise as <c>_</c>, which counts wherever any text does and nowhere else; and the last value given for a
/// key is what VSTest holds, as it sets one node by its key.
/// </para>
/// <para>
/// A test application of Microsoft.Testing.Platform reads <c>&lt;its name&gt;.testconfig.json</c> beside it unless it is
/// given <see cref="TestingPlatformConfiguration.Option"/>, with comments and trailing commas, its names in any case: options its
/// <c>commandLineOptions</c> turn on, where the command line does not, each told but those that leave no test out
/// (<see cref="HarmlessOptions"/>), and the settings of its framework. Its variables are
/// read as its configuration too, each <c>__</c> as <c>:</c>, after the command line and before that file, so
/// <c>commandLineOptions__filter-uid</c> turns on that option, and <c>xUnit__explicit</c> runs explicit tests alone; and
/// <see cref="IgnoredExitCodes"/> has it, and SDK 11's <c>dotnet test</c> after it, pass over the exit codes it lists, as
/// <c>--ignore-exit-code</c> does - 2 is what tests that failed exit with, and 8 a run of none. A project gives its
/// application variables by the items <c>RuntimeEnvironmentVariable</c>, which SDK 11 reads back once
/// <c>ComputeRunArguments</c> has run, and <c>TestingPlatformEnvironmentVariable</c>, which the platform's own target hands
/// on; <c>dotnet test</c> sets and removes the one that turns on its affected tests itself, after those.
/// </para>
/// <para>
/// The arguments a project gives a test application - TestingPlatformCommandLineArguments, StartArguments and the rest of
/// RunArguments, and, where the platform's own task starts the application, each item of VSTestCLIRunSettings, which that
/// task gives it as an argument after TestingPlatformCommandLineArguments (read in its own source,
/// InvokeTestingPlatformTask.GenerateCommandLineCommands; where <c>dotnet test</c> starts the application itself it is given
/// none of those, and the property counts nowhere) - are read word by word, each word an option as the
/// platform reads one - one dash, or two, before any other
/// character, named up to the first <c>:</c> or <c>=</c>, never asking how many values it takes - or else a value of the
/// option before it, where each word is one argument however a command line, MSBuild or a response file reads it
/// (<see cref="PlainArguments"/>), and counted whole where not. The platform reads <c>--config-file</c> and
/// <c>--settings</c>, its run settings file for VSTest's adapters, and a word that starts with <c>@</c> as a response file,
/// by its lines: each trimmed, and one that is blank or starts with <c>#</c> skipped. Those files are read as the others
/// are, from where the application starts: where <c>dotnet test</c> starts it, RunWorkingDirectory, or where it was
/// started; where the platform's own task starts it, the project's directory, as MSBuild starts each task there, which is
/// read from MSBuild's source and not measured.
/// </para>
/// <para>
/// What a file held is hashed by MSBuild as the tests are about to run, and the file is read here after them only where it
/// holds that still, through no link: below the tree from the tree's root, anywhere else from its volume's. A change made
/// and undone between that hash and the moment the test tool reads the file is not seen.
/// </para>
/// </remarks>
internal sealed partial class MSBuildWitness
{
    /// <summary>The property that names the run settings file VSTest is given, which <c>dotnet test --settings</c> sets.</summary>
    private const string SettingsProperty = "VSTestSetting";

    /// <summary>The property that names it where <see cref="SettingsProperty"/> is empty, which a project sets.</summary>
    private const string SettingsFileProperty = "RunSettingsFilePath";

    private static readonly string[] SettingsProperties = [SettingsProperty, SettingsFileProperty];

    /// <summary>What the files of settings VSTest never reads as run settings end with, in any case.</summary>
    private static readonly string[] LegacySettings = [".testsettings", ".testrunconfig", ".vsmdi"];

    /// <summary>
    /// The root of a run settings file, which is counted wherever it is in the file: VSTest's console finds it by its path
    /// from any depth, and refuses the file unless it is the file's own root; what the platform's bridge reads of it is not
    /// installed here to be read.
    /// </summary>
    private const string RunSettingsElement = "RunSettings";

    /// <summary>The option of a test application of Microsoft.Testing.Platform that names its run settings file, without its dashes.</summary>
    private const string SettingsOptionName = "settings";

    /// <summary>The properties that give a test application its arguments, which are read option by option.</summary>
    private const string PlatformArgumentsProperty = "TestingPlatformCommandLineArguments";

    private const string StartArgumentsProperty = "StartArguments";

    private const string RunArgumentsProperty = "RunArguments";

    /// <summary>
    /// The properties that hand a test application <c>dotnet test</c> starts its arguments, which the arguments it is started
    /// with are made of: read option by option here, and of a command line that gives one before the run (<see cref="DotnetTest.Handed"/>).
    /// </summary>
    internal static readonly string[] ArgumentProperties = [PlatformArgumentsProperty, StartArgumentsProperty, RunArgumentsProperty];

    /// <summary>
    /// The properties that give a test application its arguments where the platform's own task starts it
    /// (<c>InvokeTestingPlatform</c>): the three above, and <see cref="CommandLineSettingsProperty"/>, whose every item that
    /// task gives the application as an argument, after TestingPlatformCommandLineArguments. Where <c>dotnet test</c> starts
    /// the application itself it is given none of the last, and that property counts nowhere.
    /// </summary>
    private static readonly string[] PlatformArgumentProperties = [.. ArgumentProperties, CommandLineSettingsProperty];

    /// <summary>The property that hands VSTest run settings on its command line, which are read setting by setting there.</summary>
    private const string CommandLineSettingsProperty = "VSTestCLIRunSettings";

    /// <summary>
    /// What arguments are to be, whole, to be told option by option: words of letters, digits and the marks of names,
    /// paths and options, between white space. No quote, nor anything else a command line, MSBuild or a response file reads
    /// as its own, so each word is one argument however it is read. MSBuild matches it in the targets file, and says
    /// <c>!</c>, which is none of it, of arguments that are not; it is matched here of what MSBuild says. A response file
    /// those name is read word by word as the application reads it (<see cref="TestingPlatformConfiguration.ResponseFileWords"/>).
    /// </summary>
    private const string PlainArguments = @"^[\sA-Za-z0-9_./\\:=+,@~-]*$";

    private static readonly Regex PlainText = LinearRegex.Compile(PlainArguments);

    /// <summary>
    /// A digest the targets file said in place of a path (<see cref="ReportDigest.Pattern"/>): what it says of words it found
    /// plain (<see cref="PlainArguments"/>), which are read as plain with it.
    /// </summary>
    private static readonly Regex SaidDigest = LinearRegex.Compile(ReportDigest.Pattern);

    /// <summary>The variable that lists the exit codes a test application, and SDK 11's <c>dotnet test</c>, pass over.</summary>
    private const string IgnoredExitCodes = "TESTINGPLATFORM_EXITCODE_IGNORE";

    /// <summary>
    /// The options of a test application of Microsoft.Testing.Platform, named without their dashes, that leave no test out
    /// and pass no test that failed: where its results go and how the console shows a run, by these names alone, and its
    /// reports, coverage, diagnostics and dumps, by these names and any that go on after them. Options are an open set,
    /// which each extension adds to, and any other can - a filter, explicit tests alone, a listing in place of a run, exit
    /// codes passed over, a response file or a settings file - so it is taken to.
    /// </summary>
    private static readonly string[] HarmlessOptions = [Testing.Shards.DotnetOptions.ResultsDirectoryName, "output", "no-progress", "no-ansi", "timeout"];

    /// <summary>What the names of the other options that leave no test out start with (<see cref="HarmlessOptions"/>).</summary>
    private static readonly string[] HarmlessOptionKinds = [DotnetTest.ReportOptionsName, "coverage", "diagnostic", "crashdump", "hangdump"];

    /// <summary>A form the value of a setting can be said in on VSTest's command line, as a regular expression, and what it is said as.</summary>
    private sealed record SettingValue(string Form, string Said);

    /// <summary>How a setting read as a boolean is said: <c>true</c> or <c>false</c>, in any case.</summary>
    private static readonly SettingValue[] BooleanValues = [new("(?i:true)", "true"), new("(?i:false)", "false")];

    /// <summary>
    /// How xUnit's explicit tests are said, as its own enumeration reads that: a name among Off, On and Only in any case, a
    /// number, or a list of them, said as it is written. A comma is written as its code, to keep it out of MSBuild's call.
    /// </summary>
    private static readonly SettingValue[] ExplicitValues =
        [new(
            $@"(?:[+-]?[0-9]+|(?i:{string.Join('|', Enum.GetNames<ExplicitTests>())}))(?:\s*\x2C\s*(?:[+-]?[0-9]+|(?i:{string.Join('|', Enum.GetNames<ExplicitTests>())})))*",
            "$3")];

    /// <summary>
    /// The elements of a run settings file that can leave tests out, each with what of its text does, and with the forms
    /// its value can be said in on VSTest's command line: none where any text leaves tests out, as that is never said there.
    /// </summary>
    private static readonly SettingThatChooses[] SettingsThatChoose =
    [
        new("RunConfiguration", "TestCaseFilter", Exact: true, [], _ => true),
        new("xUnit", "Explicit", Exact: true, ExplicitValues, ChoosesExplicitOnes),
        new("NUnit", "Where", Exact: false, [], _ => true),
        .. new[] { "MSTest", "MSTestV2" }.SelectMany(section => new SettingThatChooses[]
        {
            new(section, "ForcedLegacyMode", Exact: false, BooleanValues, IsTrue),
            new(section, "EnableBaseClassTestMethodsFromOtherAssemblies", Exact: false, BooleanValues, IsFalse),
        }),
    ];

    /// <summary>
    /// Each replacement MSBuild makes, one after another, of the run settings VSTest is given on its command line, for each
    /// to be said by what it names and never what it gives (the targets file holds them, <see cref="MSBuildWitness.Targets"/>):
    /// a setting whose rule has forms to say its value in (<see cref="SettingThatChooses.Values"/>) is said as that form
    /// where its value is one, and as <c>_</c> where it is none; every other setting's value as <c>_</c>; one that names
    /// nothing as <c>_</c>; and each run of white space as one space. A key is written in the case its rule reads it in,
    /// and no form is anything a filter or a path could be written in.
    /// </summary>
    internal static readonly (string Pattern, string Said)[] CommandLineSettingSteps = SettingSteps();

    /// <summary><see cref="CommandLineSettingSteps"/> as the targets file holds them: a property function an element, each of what the one before left.</summary>
    private static readonly string CommandLineSettingStepsText = string.Join(
        "\n",
        CommandLineSettingSteps.Select(step => $@"              <_DssHarnessCliSettings>$([System.Text.RegularExpressions.Regex]::Replace('$(_DssHarnessCliSettings)', '{step.Pattern}', '{step.Said}'))</_DssHarnessCliSettings>"));

    private static (string Pattern, string Said)[] SettingSteps()
    {
        var valued = SettingsThatChoose.Where(rule => rule.Values.Count > 0).ToList();
        var keys = string.Join("|", valued.Select(Keyed));

        return valued.GroupBy(rule => rule.Values)
            .SelectMany(group => group.Key
                .Select(value => (Pattern: $@"{Keys(group)}=\s*({value.Form})\s*(?=;|$)", Said: $"$1$2={value.Said}"))
                .Prepend((Pattern: $@"{Keys(group)}=(?!\s*(?:{string.Join('|', group.Key.Select(value => value.Form))})\s*(?:;|$))[^;]*", Said: "$1$2=_")))
            .Append(($@"(^|;)(?!\s*(?:{keys})\s*=)([^;=]*)=[^;]*", "$1$2=_"))
            .Append((@"(^|;)\s*[^;=\s][^;=]*(?=;|$)", "$1_"))
            .Append((@"\s+", " "))
            .ToArray();

        // A group's keys, each as VSTest's command line writes it, behind what parts two settings.
        static string Keys(IGrouping<IReadOnlyList<SettingValue>, SettingThatChooses> group)
            => $@"(^|;)(\s*(?:{string.Join('|', group.Select(Keyed))})\s*)";
    }

    /// <summary>A rule's key as a regular expression, as VSTest's command line writes it: its section, a dot and its element, in the case the rule reads them in.</summary>
    private static string Keyed(SettingThatChooses rule)
        => rule.Exact ? $@"{Regex.Escape(rule.Section)}\.{Regex.Escape(rule.Element)}" : $@"(?i:{Regex.Escape(rule.Section)}\.{Regex.Escape(rule.Element)})";

    /// <summary>
    /// What <paramref name="tested"/> are given that can leave tests out, or pass tests that failed, and that
    /// <paramref name="arguments"/> do not give - each property, element or variable as a message names it - and what of
    /// that could not be read as it was when they began, with why a file of it is not known where MSBuild said no digest of
    /// it that is believed (<see cref="Said.Undigested"/>): what <c>sets</c> and <c>gives</c> say, read through each file they
    /// name, and on Microsoft.Testing.Platform each application's configuration file, the variables a project gives it,
    /// which are never the args', and those of <paramref name="environment"/>. A property MSBuild's command line gave is
    /// named with the response file that gave it where one did (<see cref="Responses(IReadOnlyList{string}, IDictionary{string, string?})"/>), and what a response file gives the
    /// application that the targets never see counts: a variable, and on the platform what stands after <c>--</c>.
    /// </summary>
    /// <param name="tested">What each project said as <c>dotnet test</c> was about to run it.</param>
    /// <param name="arguments">What <c>dotnet test</c> was started with.</param>
    /// <param name="environment">The whole environment <c>dotnet test</c> was started with.</param>
    /// <param name="comparison">How paths compare where the build directory is.</param>
    private (IReadOnlyList<string> Leaving, IReadOnlyList<string> Unread, IReadOnlyList<string> Undigested) Choosing(
        IReadOnlyList<Said> tested,
        IReadOnlyList<string> arguments,
        IDictionary<string, string?> environment,
        StringComparison comparison)
        => Choosing(tested, arguments, _startedIn, _read, environment, comparison);

    /// <summary>
    /// <see cref="Choosing(IReadOnlyList{Said}, IReadOnlyList{string}, IDictionary{string, string?}, StringComparison)"/> of
    /// one process of the leg's tests, by what was read for it (<see cref="Reading"/>) and where it was started in: a leg
    /// whose tests run in more processes than one is judged by each of them, with its own.
    /// </summary>
    /// <param name="tested">What each project said as <c>dotnet test</c> was about to run it.</param>
    /// <param name="arguments">What the process was started with.</param>
    /// <param name="startedIn">Where it was started in, whole; <see langword="null"/> where it was not read for, and the project's directory is taken.</param>
    /// <param name="readings">Its response files as they were before it started; <see langword="null"/> where it was not read for, and none is judged.</param>
    /// <param name="environment">The whole environment the leg's tests are started with.</param>
    /// <param name="comparison">How paths compare where the build directory is.</param>
    private (IReadOnlyList<string> Leaving, IReadOnlyList<string> Unread, IReadOnlyList<string> Undigested) Choosing(
        IReadOnlyList<Said> tested,
        IReadOnlyList<string> arguments,
        string? startedIn,
        IReadOnlyList<MSBuildResponseFiles.Response>? readings,
        IDictionary<string, string?> environment,
        StringComparison comparison)
    {
        var leaving = new SortedSet<string>(StringComparer.Ordinal);
        var unread = new SortedSet<string>(StringComparer.Ordinal);
        var undigested = new SortedSet<string>(StringComparer.Ordinal);
        var start = startedIn ?? Path.GetDirectoryName(_project)!;
        var responses = Responses(arguments, startedIn, readings, environment);

        foreach (var said in tested)
        {
            var counted = said.Sets.Concat(said.Gives.Where(property => !CanGive(arguments, property))).ToHashSet(StringComparer.Ordinal);
            var named = false;

            // What a test application is started with is read whoever gives it, as a configuration file it names is read
            // in place of the one beside the application; it leaves tests out only where nothing that the args give is.
            foreach (var property in said.OnPlatform ? PlatformArgumentProperties : ArgumentProperties)
            {
                var (elements, read, configures, _, _, unshown) = ArgumentsLeavingOut(said, property, ArgumentsOf(said, property), comparison);

                named |= configures;

                if (counted.Remove(property))
                {
                    leaving.UnionWith(elements);

                    if (!read)
                    {
                        unread.Add(property);

                        // A file it names that MSBuild said no digest of that is believed, or one in neither the tree nor
                        // the package root, which is said by its digest alone: why it is not known.
                        if (said.Undigested is { } why && UnsaidFile.IsMatch(ArgumentsOf(said, property)))
                        {
                            undigested.Add(why);
                        }

                        if (unshown)
                        {
                            undigested.Add(Unshown);
                        }
                    }
                }
            }

            foreach (var property in counted)
            {
                // What MSBuild's command line gave, which the leg's args do not say, a response file MSBuild read gives: named with it.
                var from = said.Gives.Contains(property, StringComparer.Ordinal) ? Naming(responses.Read, property) : null;

                if (property == CommandLineSettingsProperty && !said.OnPlatform)
                {
                    leaving.UnionWith(CommandLineSettingsLeavingOut(said.CommandLineSettings).Select(element => In(element, from)));
                }
                else if (!SettingsProperties.Contains(property, StringComparer.Ordinal))
                {
                    leaving.Add(In(property, from));
                }
                else if (SettingsLeavingOut(said, property, comparison) is { } elements)
                {
                    leaving.UnionWith(elements.Select(element => In(element, from)));
                }
                else
                {
                    unread.Add(property);

                    if (said.Undigested is { } why && said.Settings == Unsaid)
                    {
                        undigested.Add(why);
                    }

                    if (IsUnshown(UnshownOf(said), said.Settings, null, comparison))
                    {
                        undigested.Add(Unshown);
                    }
                }
            }

            if (!said.OnPlatform)
            {
                continue;
            }

            // A file that --config-file names, in the args or in what the application is started with, is read in place of
            // the one beside it: the args' is their own, and one that it is started with is read above.
            if (!Configured(said) && !named && said.Path.Length > 0)
            {
                if (ConfigurationLeavingOut(said, comparison) is { } elements)
                {
                    leaving.UnionWith(elements);
                }
                else
                {
                    unread.Add($"'{TestingPlatformConfiguration.Beside(said.Path)}'");
                }
            }

            // Only their names are said, so each is taken to hold what leaves tests out; and one is a project's whatever the
            // args say, as nothing shows that what they give a variable outranks it.
            leaving.UnionWith(said.Variables.Where(name => VariableChooses(name, null)));
        }

        if (tested.Any(said => said.OnPlatform))
        {
            leaving.UnionWith(environment
                .Where(variable => VariableChooses(variable.Key, variable.Value) && !CanGive(arguments, variable.Key))
                .Select(variable => variable.Key));

            // What a response file gives the test application, which the targets never see: a variable, and on the platform
            // what stands after --, which dotnet test hands to the application as it is.
            leaving.UnionWith(responses.Read
                .SelectMany(VariablesOf)
                .Where(variable => VariableChooses(variable.Name, null))
                .Select(variable => $"{variable.Name} in '{variable.File}'"));
            leaving.UnionWith(responses.Read
                .Where(response => response.Lines!.Any(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains("--", StringComparer.Ordinal)))
                .Select(response => $"-- in '{response.File}'"));
        }

        unread.UnionWith(responses.Unread);

        return ([.. leaving], [.. unread], [.. undigested]);

        // Whether what dotnet test handed the record's application names a configuration file, as it reads it - in any
        // spelling, a response file from where it started (the record's own start: its RunWorkingDirectory).
        bool Configured(Said said)
            => DotnetTest.ApplicationsRead(arguments, _fileSystem, start, said.Base.Length > 0 ? said.Base : start)
                .Any(word => DotnetTest.IsOption(word, TestingPlatformConfiguration.Option.TrimStart('-')));
    }

    /// <summary>
    /// Each response file MSBuild read as <c>dotnet test</c> began (<see cref="Reading"/>), read again now that it has
    /// ended, and those that cannot be shown to be as they were then: one is judged by what it held then only where it
    /// holds that still, as the tests are the work's own code, and one that was not read before the start is none.
    /// </summary>
    /// <param name="arguments">What <c>dotnet test</c> was started with.</param>
    /// <param name="environment">The whole environment <c>dotnet test</c> was started with.</param>
    private (IReadOnlyList<MSBuildResponseFiles.Response> Read, IReadOnlyList<string> Unread) Responses(
        IReadOnlyList<string> arguments,
        IDictionary<string, string?> environment)
        => Responses(arguments, _startedIn, _read, environment);

    /// <summary>
    /// <see cref="Responses(IReadOnlyList{string}, IDictionary{string, string?})"/> by what was read for one process, started
    /// in <paramref name="startedIn"/>.
    /// </summary>
    /// <param name="arguments">What the process was started with.</param>
    /// <param name="startedIn">Where it was started in, whole; <see langword="null"/> where it was not read for, and the project's directory is taken.</param>
    /// <param name="readings">Its response files as they were before it started; <see langword="null"/> where it was not read for, and none is judged.</param>
    /// <param name="environment">The whole environment the leg's tests are started with.</param>
    private (IReadOnlyList<MSBuildResponseFiles.Response> Read, IReadOnlyList<string> Unread) Responses(
        IReadOnlyList<string> arguments,
        string? startedIn,
        IReadOnlyList<MSBuildResponseFiles.Response>? readings,
        IDictionary<string, string?> environment)
    {
        // The same question the reader asked of the same directory, so that both tell files apart by one rule.
        var now = Each(MSBuildResponseFiles.Files(
                _fileSystem,
                _project,
                startedIn ?? Path.GetDirectoryName(_project)!,
                arguments,
                MSBuildResponseFiles.Variable(environment.AsReadOnly())))
            .ToLookup(response => response.File, MSBuildResponseFiles.Names);
        var read = new List<MSBuildResponseFiles.Response>();
        var unread = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var response in Each(readings ?? []))
        {
            // As it was when dotnet test began: there still, and saying what it said then.
            if (response.Lines is null
                || !now[response.File].Any(again => again.Lines is not null && again.Lines.SequenceEqual(response.Lines, StringComparer.Ordinal)))
            {
                unread.Add($"'{response.File}'");
            }
            else
            {
                read.Add(response);
            }
        }

        return (read, [.. unread]);

        // Each file of a tree of them, the root first and what its lines name after, in the order MSBuild reads them: each
        // named once among the root's arguments (MSBuildResponseFiles.Response.Arguments), however many lead on to another.
        static IEnumerable<MSBuildResponseFiles.Response> Each(IEnumerable<MSBuildResponseFiles.Response> roots)
        {
            foreach (var root in roots)
            {
                yield return root;

                foreach (var argument in root.Arguments)
                {
                    if (argument.Names is { } named)
                    {
                        yield return named;
                    }
                }
            }
        }
    }

    /// <summary>
    /// The first response file whose lines give MSBuild <paramref name="property"/> (<see cref="CanGive"/>), for a message
    /// to name; <see langword="null"/> where none does.
    /// </summary>
    private static string? Naming(IReadOnlyList<MSBuildResponseFiles.Response> read, string property)
        => read.FirstOrDefault(response => response.Lines!.Any(line => CanGive(line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), property)))?.File;

    /// <summary>
    /// Each variable a response file gives the test application, as <c>dotnet test</c>'s <c>-e</c> or <c>--environment</c>
    /// names one - <c>-e NAME=VALUE</c> or <c>-e:NAME=VALUE</c> - with the file that does: what the targets never see.
    /// </summary>
    private static IEnumerable<(string Name, string File)> VariablesOf(MSBuildResponseFiles.Response response)
    {
        var words = response.Lines!.SelectMany(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToList();

        for (var at = 0; at < words.Count; at++)
        {
            foreach (var option in EnvironmentOptions)
            {
                if (HoldsValueOf(option, words[at]))
                {
                    yield return (Named(words[at][(option.Length + 1)..]), response.File);
                }
                else if (string.Equals(words[at], option, StringComparison.OrdinalIgnoreCase) && at + 1 < words.Count)
                {
                    yield return (Named(words[at + 1]), response.File);
                }
            }
        }

        static string Named(string given) => given.Split('=')[0];
    }

    /// <summary>The options of <c>dotnet test</c> that give its test application a variable.</summary>
    private static readonly string[] EnvironmentOptions = ["-e", "--environment"];

    /// <summary>What a message names, with the response file that gave it where one did.</summary>
    private static string In(string named, string? file) => file is null ? named : $"{named} in '{file}'";

    /// <summary>What <paramref name="said"/> says <paramref name="property"/>, of <see cref="ArgumentProperties"/> or <see cref="PlatformArgumentProperties"/>, gives a test application, option by option.</summary>
    private static string ArgumentsOf(Said said, string property) => property switch
    {
        PlatformArgumentsProperty => said.Options,
        StartArgumentsProperty => said.Starting,
        RunArgumentsProperty => said.Runs,
        CommandLineSettingsProperty => said.CommandLineSettings,
        _ => throw new ArgumentOutOfRangeException(nameof(property), property, "It gives a test application no arguments."),
    };

    /// <summary>
    /// What in the run settings VSTest is given on its command line, as <paramref name="words"/> say them, leaves tests out:
    /// each element of a section of <see cref="SettingsThatChoose"/> that one of them names below the root alone
    /// (<see cref="RuleAt"/>), by the one rule a file's element is (<see cref="SettingThatChooses.LeavesOut"/>): whatever it
    /// gives it where its value is never said, and by the form that is said where one is (<see cref="SettingThatChooses.Values"/>);
    /// and all of them, where one names nothing or they cannot be told apart. VSTest splits them at each line's end and each
    /// <c>;</c> and takes what comes before the first <c>=</c> of each for what it names, each part of it below the one
    /// before; one named deeper than that makes a node below the root, which nothing reads back. It sets one node by its
    /// key, so the last value given for one is what it holds.
    /// </summary>
    /// <param name="words">What MSBuild said of them: each setting by what it names, and its value as <c>_</c> or as its form (<see cref="CommandLineSettingSteps"/>).</param>
    private static IEnumerable<string> CommandLineSettingsLeavingOut(string words)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var setting in words.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = setting.IndexOf('=', StringComparison.Ordinal);

            if (at < 0)
            {
                yield return CommandLineSettingsProperty;
            }
            else
            {
                values[setting[..at].Trim()] = setting[(at + 1)..];
            }
        }

        foreach (var (key, value) in values)
        {
            if (key.Split('.') is [var section, var element] && RuleAt([RunSettingsElement, section, element]) is { } rule && rule.LeavesOut(value))
            {
                yield return $"{CommandLineSettingsProperty} ({rule.Section}/{rule.Element})";
            }
        }
    }

    /// <summary>
    /// What in the arguments <paramref name="words"/> say <paramref name="property"/> gives the test application leaves tests
    /// out, each as a message names it, and whether every file they name was read as it was when the tests began. Each word
    /// is one argument: an option, as the platform reads one (<see cref="IsOption"/>), by its name, counted but where it
    /// leaves no test out (<see cref="OptionChooses"/>), and what follows it its values; a value no option is given, which
    /// is counted, as are words that cannot be told so; a run settings file or a configuration file an option names, read
    /// for what it holds; and a response file, read by its lines (<see cref="TestingPlatformConfiguration.ResponseFileLines"/>) for the arguments it
    /// holds, of which a file is read only where MSBuild hashed it as well - a response file one names in turn too, from
    /// where the application starts, and one being read already, a cycle, not again; each file once, however many name
    /// it, what it gives standing where it is named last (<see cref="ResponseFileWalk{TKey, T}"/>), and each asked of what
    /// MSBuild hashed by one lookup of an index of the record's files made once. And whether any of
    /// them names a configuration file, which the application then reads in place of the one beside it. And each option of
    /// xUnit v3's own reports such a file asks for - a response file's, or one a configuration file turns on - as a message
    /// names it: what the targets file does not read (<see cref="ReportsAsked"/>). And each argument they give the
    /// application, with the file it is in - a response file's, and each option a configuration file one names turns on
    /// (<see cref="DotnetTest.Configured"/>) - as the application reads it: what names where its reports are written
    /// (<see cref="ReportsHanded"/>). And whether a file they name that is not read, at any depth, is one the record does
    /// not show (<see cref="UnshownOf"/>): in neither the tree nor the NuGet package root.
    /// </summary>
    /// <param name="said">What the project said as the tests were about to run.</param>
    /// <param name="property">The property, as a message names it.</param>
    /// <param name="words">What MSBuild said of it: each option and file as it is, each other value as <c>_</c>.</param>
    /// <param name="comparison">How paths compare where the build directory is.</param>
    private (IReadOnlyList<string> Leaving, bool Read, bool Configures, IReadOnlyList<string> Reports, IReadOnlyList<AskedArgument> Asked, bool Unshown) ArgumentsLeavingOut(
        Said said,
        string property,
        string words,
        StringComparison comparison)
    {
        var leaving = new SortedSet<string>(StringComparer.Ordinal);
        var reports = new List<string>();
        var asked = new List<AskedArgument>();
        var read = true;
        var configures = false;

        // The files MSBuild hashed that the record does not show, and whether one asked of was one.
        var unshownFiles = UnshownOf(said);
        var unshown = false;

        // Each file MSBuild hashed, by the name the record says it by and by the path that is, whole, as paths compare there:
        // the first of each, so a file asked is one lookup of each, whatever the record holds. Each entry looked at a step.
        var hashed = Work.Looked(said.Hashed);
        var bySaid = new Dictionary<string, int>(StringComparer.Ordinal);
        var byPath = new Dictionary<string, int>(StringComparer.FromComparison(comparison));

        for (var at = 0; at < hashed.Count; at++)
        {
            var named = hashed[at].File;

            bySaid.TryAdd(named, at);

            if ((ReportDigest.Of(named) is not null ? ShownOf(said, named, comparison) : named) is { } path)
            {
                byPath.TryAdd(path, at);
            }
        }

        // Each response file read once by its path, whole, what it gives standing where it is named last: the options it gives
        // the application, and each of xUnit v3's own reports, in order.
        var walk = new ResponseFileWalk<string, (AskedArgument? Asked, string? Report)>(StringComparer.FromComparison(comparison));

        foreach (var (given, _, _) in walk.Ordered(Told(words, heldIn: null)).Items)
        {
            if (given.Asked is { } argument)
            {
                asked.Add(argument);
            }

            if (given.Report is { } report)
            {
                reports.Add(report);
            }
        }

        return ([.. leaving], read, configures, reports, asked, unshown);

        // A file a word names that is not read, as it was there as the tests began: why, where the record does not show it.
        void Unreadable(string spelt)
        {
            read = false;
            unshown |= IsUnshown(unshownFiles, spelt, Whole(spelt), comparison);
        }

        // What the words themselves give, or the response file heldIn names, whole: what is said of it is said here once, and
        // what it gives the application in order, with each file it names in turn where it names it.
        List<ResponseFileWalk<string, (AskedArgument? Asked, string? Report)>.Item> Told(string text, string? heldIn)
        {
            var gives = new List<ResponseFileWalk<string, (AskedArgument? Asked, string? Report)>.Item>();
            IReadOnlyList<string> arguments;

            if (heldIn is not null)
            {
                // The application reads a response file by the words of its lines, as it reads any.
                try
                {
                    arguments = TestingPlatformConfiguration.ResponseFileWords(text);
                }
                catch (FormatException)
                {
                    read = false;
                    return gives;
                }
            }
            else if (!PlainText.IsMatch(SaidDigest.Replace(text, string.Empty)))
            {
                leaving.Add(property);
                return gives;
            }
            else
            {
                arguments = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            }

            var arguing = false;

            for (var index = 0; index < arguments.Count; index++)
            {
                var argument = arguments[index];

                if (argument.StartsWith('@'))
                {
                    arguing = false;

                    // Read in its place, as the application reads one, a file it names in turn too - from where it starts -
                    // only where MSBuild hashed it as the tests began, and once however many name it; one being read
                    // already is a cycle, which it refuses.
                    var spelt = argument[1..];

                    if (Whole(spelt) is { } inner
                        && walk.Read(inner, () => Held(spelt) is { } held ? Told(Decoded(held), inner) : null) == ResponseFileWalk<string, (AskedArgument? Asked, string? Report)>.Outcome.Read)
                    {
                        gives.Add(ResponseFileWalk<string, (AskedArgument? Asked, string? Report)>.Item.Named(inner, spelt));
                    }
                    else
                    {
                        Unreadable(spelt);
                    }

                    continue;
                }

                // Each argument as the application reads it, with the file it is in.
                gives.Add(ResponseFileWalk<string, (AskedArgument? Asked, string? Report)>.Item.Of((new AskedArgument(argument, heldIn, Own: false), null)));

                // The option's name as the platform reads one: the one reader of it.
                if (DotnetTest.OptionName(argument) is not { } name)
                {
                    // What the application makes of a value no option is given is not known.
                    if (!arguing)
                    {
                        leaving.Add(property);
                    }

                    continue;
                }

                var named = argument.TrimStart('-');
                var at = name.Length < named.Length ? name.Length : -1;

                if (Named(name, TestingPlatformConfiguration.Option.TrimStart('-')) || Named(name, SettingsOptionName))
                {
                    arguing = false;
                    configures |= Named(name, TestingPlatformConfiguration.Option.TrimStart('-'));

                    var file = at >= 0
                        ? named[(at + 1)..]
                        : index + 1 < arguments.Count && !IsOption(arguments[index + 1]) && !arguments[index + 1].StartsWith('@')
                            ? arguments[++index]
                            : null;

                    if (file is null)
                    {
                        read = false;
                    }
                    else if (Whole(file) is not { } whole || Held(file) is not { } held || FileLeavingOut(held, name, whole) is not { } elements)
                    {
                        Unreadable(file);
                    }
                    else
                    {
                        leaving.UnionWith(elements);

                        if (Named(name, TestingPlatformConfiguration.Option.TrimStart('-')))
                        {
                            gives.AddRange(ConfigurationReports(held, whole).Select(report => ResponseFileWalk<string, (AskedArgument? Asked, string? Report)>.Item.Of((null, report))));
                            gives.AddRange(TestingPlatformConfiguration.Entries(held)
                                .Where(entry => entry.On && Named(entry.Section, TestingPlatformConfiguration.OptionsSection))
                                .SelectMany(entry => DotnetTest.Configured(entry, whole))
                                .Select(configured => ResponseFileWalk<string, (AskedArgument? Asked, string? Report)>.Item.Of((configured, null))));
                        }
                    }

                    continue;
                }

                // What follows an option, until the next, is its values.
                arguing = true;

                // An option of xUnit v3's own reports that a response file holds, which nothing read before the tests started.
                if (heldIn is not null && DotnetTest.OptionBegins(argument, DotnetTest.XunitReportsName))
                {
                    gives.Add(ResponseFileWalk<string, (AskedArgument? Asked, string? Report)>.Item.Of((null, $"'{argument[..(argument.Length - named.Length + name.Length)]}' in '{heldIn}'")));
                }

                if (OptionChooses(name))
                {
                    leaving.Add($"{property} ({argument[..(argument.Length - named.Length + name.Length)]})");
                }
            }

            return gives;
        }

        // From where the application starts, as the targets file says it wherever it runs on Microsoft.Testing.Platform: a
        // digest the targets file said in place of a path, the file the record shows by it (ShownOf).
        string? Whole(string spelt)
            => ReportDigest.Of(spelt) is not null ? ShownOf(said, spelt, comparison)
                : Path.IsPathFullyQualified(spelt) || said.Base.Length > 0 ? SpeltPath.Whole(spelt, said.Base.Length > 0 ? said.Base : Path.GetDirectoryName(said.Project))
                : null;

        // What the file held as the tests began, where MSBuild hashed it: by the digest it said of its path, the same digest
        // the targets file said of a word, or of a path a file names, whole - each digest by the file the record shows by it;
        // the first the record says of either, each by one lookup.
        byte[]? Held(string spelt)
            => Whole(spelt) is { } whole && First(bySaid.GetValueOrDefault(spelt, -1), byPath.GetValueOrDefault(whole, -1)) is >= 0 and var at
                && hashed[at] is { Hash.Length: > 0 } one
                    ? AsItWas(whole, one.Hash, comparison)
                    : null;

        static int First(int one, int other) => one < 0 ? other : other < 0 ? one : Math.Min(one, other);

        IReadOnlyList<string>? FileLeavingOut(byte[] held, string option, string whole)
        {
            try
            {
                return Named(option, SettingsOptionName)
                    ? [.. RunSettingsLeavingOut(held).Select(element => $"{property} ({element})")]
                    : [.. ConfigurationFileLeavingOut(held).Select(element => $"{element} in '{whole}'")];
            }
            catch (Exception ex) when (ex is XmlException or JsonException)
            {
                return null;
            }
        }

        static string Decoded(byte[] held)
        {
            using var text = new StreamReader(new MemoryStream(held), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

            return text.ReadToEnd();
        }
    }

    /// <summary>
    /// What in <paramref name="said"/> asks its test application for xUnit v3's own report, each as a message names it, and
    /// whether the targets file read it - and so refused it, where it was told to: each of <see cref="ArgumentProperties"/>
    /// whose final value asks for it, as the targets file read it as the project's tests started (<see cref="Said.Reports"/>);
    /// and what it does not read: an option a response file one of them names holds, or that a configuration file one names
    /// turns on, read as <see cref="ArgumentsLeavingOut"/> reads them, of what they held then; and a variable the project
    /// gives the application that turns one on, by the one reader of what a variable gives it
    /// (<see cref="TestingPlatformConfiguration.OptionOf"/>), whose value is never said and so is taken to.
    /// </summary>
    /// <param name="said">What the project said as the tests were about to run.</param>
    /// <param name="comparison">How paths compare where the build directory is.</param>
    private IEnumerable<(string Asked, bool TargetsRead)> ReportsAsked(Said said, StringComparison comparison)
    {
        foreach (var property in said.Reports)
        {
            yield return ($"the {property} of '{said.Project}'", true);
        }

        foreach (var property in ArgumentProperties)
        {
            foreach (var asked in ArgumentsLeavingOut(said, property, ArgumentsOf(said, property), comparison).Reports)
            {
                yield return ($"{asked}, which the {property} of '{said.Project}' names", false);
            }
        }

        foreach (var name in said.Variables)
        {
            if (TestingPlatformConfiguration.OptionOf(name, null) is { On: true } option && option.Name.StartsWith(DotnetTest.XunitReportsName, StringComparison.OrdinalIgnoreCase))
            {
                yield return ($"the variable {name} that '{said.Project}' gives it", false);
            }
        }
    }

    /// <summary>
    /// Each option of xUnit v3's own reports the configuration file <paramref name="held"/>, named <paramref name="whole"/>,
    /// turns on, as a message names it: by the one reader of that file (<see cref="TestingPlatformConfiguration.Entries"/>).
    /// </summary>
    private static IEnumerable<string> ConfigurationReports(byte[] held, string whole)
        => TestingPlatformConfiguration.Entries(held)
            .Where(entry => entry.On
                && Named(entry.Section, TestingPlatformConfiguration.OptionsSection)
                && entry.Name.StartsWith(DotnetTest.XunitReportsName, StringComparison.OrdinalIgnoreCase))
            .Select(entry => $"{entry.Section}/{entry.Name} in '{whole}'");

    /// <summary>
    /// Whether <paramref name="word"/> is an option as a test application of Microsoft.Testing.Platform reads one
    /// (<see cref="DotnetTest.OptionName"/>): one dash alone, two, or three before a name are what the option before them is
    /// given, or a value no option is given; so is any word that starts with no dash.
    /// </summary>
    private static bool IsOption(string word) => DotnetTest.OptionName(word) is not null;

    /// <summary>
    /// What in the run settings file that <paramref name="property"/> of <paramref name="said"/> names leaves tests out, each
    /// as a message names it; <see langword="null"/> where the file cannot be shown to hold what VSTest read.
    /// </summary>
    private IReadOnlyList<string>? SettingsLeavingOut(Said said, string property, StringComparison comparison)
    {
        // Said by a digest of its path, and whether it is of the old kinds, which VSTest never reads as run settings; a path
        // as it is spelt, by its extension, from the project's directory. Nothing else is said: not known.
        var digest = ReportDigest.Of(said.Settings);

        if (said.Settings.Length == 0 || said.Settings == Unsaid)
        {
            return null;
        }

        if (digest?.Legacy ?? LegacySettings.Contains(Path.GetExtension(said.Settings), StringComparer.OrdinalIgnoreCase))
        {
            return [$"{property} (MSTest/ForcedLegacyMode)"];
        }

        var file = digest is null ? SpeltPath.Whole(said.Settings, Path.GetDirectoryName(said.Project)) : ShownOf(said, said.Settings, comparison);

        if (file is null || AsItWas(file, said.SettingsHash, comparison) is not { } held)
        {
            return null;
        }

        try
        {
            return [.. RunSettingsLeavingOut(held).Select(element => $"{property} ({element})")];
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>
    /// What in the configuration file beside the test application <paramref name="said"/> names leaves tests out, each as a
    /// message names it; <see langword="null"/> where it cannot be shown to hold what the application read: it was there and
    /// is not now, or holds something else, or was not there and is now.
    /// </summary>
    private IReadOnlyList<string>? ConfigurationLeavingOut(Said said, StringComparison comparison)
    {
        var file = TestingPlatformConfiguration.Beside(said.Path);

        if (said.ConfigurationHash.Length == 0)
        {
            return _fileSystem.IsFileOrUnlooked(file) ? null : [];
        }

        if (AsItWas(file, said.ConfigurationHash, comparison) is not { } held)
        {
            return null;
        }

        try
        {
            return [.. ConfigurationFileLeavingOut(held).Select(element => $"{element} in '{file}'")];
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The file the digest <paramref name="digest"/> a value of <paramref name="said"/> is said by names, as the record shows
    /// it (<see cref="Said.Shown"/>): one in the tree by its path from the tree's root, whole, and never one that path leads
    /// out of; one below the NuGet package root as it is. One lookup, whatever the tree holds. <see langword="null"/> where
    /// the record shows none: a file in neither place, which the targets file says by its digest alone, as every value given
    /// at run time - what it held is then not known (<see cref="Unshown"/>).
    /// </summary>
    /// <param name="said">What the project said as the tests were about to run.</param>
    /// <param name="digest">A digest, as the record says it.</param>
    /// <param name="comparison">How paths compare where the build directory is.</param>
    private string? ShownOf(Said said, string digest, StringComparison comparison)
    {
        // Each lookup a step: what reading a record's files costs is made of them (Work).
        Work.Step();

        if (ReportDigest.Of(digest) is not { } named || !said.Shown.TryGetValue(named.Exact, out var shown))
        {
            return null;
        }

        if (Path.IsPathFullyQualified(shown))
        {
            return Path.GetFullPath(shown);
        }

        var tree = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_treeRoot));

        return SpeltPath.Whole(shown, tree) is { } whole && SpeltPath.Holds(tree, whole, comparison) ? whole : null;
    }

    /// <summary>
    /// Why a file a value names is not read where the record says it by its digest alone, as it was there as the tests began:
    /// it is in neither the tree nor the NuGet package root (<see cref="ShownOf"/>).
    /// </summary>
    internal const string Unshown =
        "a file it names is in neither the tree nor the NuGet package root, and the targets file says such a file by a digest "
        + "of its path alone, as every value given at run time";

    /// <summary>
    /// The files <paramref name="said"/> says MSBuild hashed as the tests began that it does not show (<see cref="ShownOf"/>):
    /// each file a value names, at any depth, and the run settings file VSTest is given, that is in neither the tree nor
    /// the NuGet package root, and so is said by a digest alone - by each half of the digest, so whether a file asked is
    /// one is one lookup (<see cref="IsUnshown"/>). The one owner of which files are not read for that.
    /// </summary>
    private static (IReadOnlySet<string> Exact, IReadOnlySet<string> Upper) UnshownOf(Said said)
    {
        var exact = new HashSet<string>(StringComparer.Ordinal);
        var upper = new HashSet<string>(StringComparer.Ordinal);
        var settings = said.SettingsHash.Length > 0 ? ReportDigest.Of(said.Settings) : null;

        foreach (var digest in said.Hashed.Select(one => ReportDigest.Of(one.File)).Append(settings).OfType<ReportDigest>())
        {
            if (!said.Shown.ContainsKey(digest.Exact))
            {
                exact.Add(digest.Exact);
                upper.Add(digest.Upper);
            }
        }

        return (exact, upper);
    }

    /// <summary>
    /// Whether the file <paramref name="spelt"/> names is one of <paramref name="unshown"/> (<see cref="UnshownOf"/>): by the
    /// digest it is, or - a name a response file holds - by this witness's digest of <paramref name="whole"/>, the path it
    /// names, as the targets file made one of it: in upper case where paths compare in any case.
    /// </summary>
    /// <param name="unshown">The files hashed and not shown.</param>
    /// <param name="spelt">A digest, or a name as a file holds it.</param>
    /// <param name="whole">The path a name names, whole; <see langword="null"/> where that is not known.</param>
    /// <param name="comparison">How paths compare where the build directory is.</param>
    private bool IsUnshown((IReadOnlySet<string> Exact, IReadOnlySet<string> Upper) unshown, string spelt, string? whole, StringComparison comparison)
        => ReportDigest.Of(spelt) is { } digest
            ? unshown.Exact.Contains(digest.Exact)
            : whole is not null && (comparison == StringComparison.OrdinalIgnoreCase
                ? unshown.Upper.Contains(ReportDigest.Hash(_key, whole.ToUpperInvariant()))
                : unshown.Exact.Contains(ReportDigest.Hash(_key, whole)));

    /// <summary>
    /// What <paramref name="file"/> holds, where that is what MSBuild hashed to <paramref name="hash"/>; <see langword="null"/>
    /// where it hashed nothing, the file holds something else now, or it cannot be read through no link. One in a place
    /// that isolated work is kept from is none, as it is to that work, though a directory held open shows it: what of it a
    /// message names would tell that work what it holds.
    /// </summary>
    private byte[]? AsItWas(string file, string hash, StringComparison comparison)
    {
        // Each file read a step (Work).
        Work.Step();

        if (hash.Length == 0 || !_fileSystem.FileExists(file))
        {
            return null;
        }

        var tree = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_treeRoot));

        try
        {
            using var stream = UnfollowedFiles.OpenReadFrom(_fileSystem, tree, file, comparison);
            using var copy = new MemoryStream();

            stream.CopyTo(copy);

            var held = copy.ToArray();

            // MSBuild writes its hash in either case.
            return string.Equals(FileContentHash.Of(held), hash, StringComparison.OrdinalIgnoreCase) ? held : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The elements of the run settings file <paramref name="held"/> that leave tests out, each below its section, in one
    /// pass of it.
    /// </summary>
    /// <exception cref="XmlException">It is no XML, holds a DTD, or an element read for its text holds others.</exception>
    private static IReadOnlyList<string> RunSettingsLeavingOut(byte[] held)
    {
        var leaving = new SortedSet<string>(StringComparer.Ordinal);
        var path = new List<string>();
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
        };

        // Decoded as VSTest decodes it, before any of it is read as XML: by its byte order mark, else as UTF-8, whatever
        // encoding it says it has.
        using var text = new StreamReader(new MemoryStream(held), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        using var reader = XmlReader.Create(text, settings);

        while (!reader.EOF)
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                reader.Read();
                continue;
            }

            path.RemoveRange(reader.Depth, path.Count - reader.Depth);
            path.Add(reader.Name);

            if (RuleAt(path) is { } rule)
            {
                // Read to its end, which the next element follows.
                if (rule.LeavesOut(reader.ReadElementContentAsString()))
                {
                    leaving.Add($"{rule.Section}/{rule.Element}");
                }
            }
            else
            {
                reader.Read();
            }
        }

        return [.. leaving];
    }

    /// <summary>The rule of the element <paramref name="path"/> ends at, below its section below the root; <see langword="null"/> where none is.</summary>
    private static SettingThatChooses? RuleAt(List<string> path)
    {
        if (path.Count < 3)
        {
            return null;
        }

        foreach (var rule in SettingsThatChoose)
        {
            var comparison = rule.Exact ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

            if (string.Equals(path[^3], RunSettingsElement, comparison)
                && string.Equals(path[^2], rule.Section, comparison)
                && string.Equals(path[^1], rule.Element, comparison))
            {
                return rule;
            }
        }

        return null;
    }

    /// <summary>
    /// What in the configuration file <paramref name="held"/> leaves tests out, or passes tests that failed, each below its
    /// section: an option its <c>commandLineOptions</c> turn on, but one that leaves no test out
    /// (<see cref="HarmlessOptions"/>); xUnit's <c>explicit</c> where it runs explicit tests alone; MSTest's
    /// <c>enableBaseClassTestMethodsFromOtherAssemblies</c> off; and a variable its <c>environmentVariables</c> set that
    /// would where the application is started with it. The file is read by the one reader (<see cref="TestingPlatformConfiguration.Entries"/>).
    /// </summary>
    /// <exception cref="JsonException">It is no JSON object.</exception>
    private static IReadOnlyList<string> ConfigurationFileLeavingOut(byte[] held)
    {
        var leaving = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var entry in TestingPlatformConfiguration.Entries(held))
        {
            if (Named(entry.Section, TestingPlatformConfiguration.OptionsSection) ? entry.On && OptionChooses(entry.Name)
                : Named(entry.Section, "xUnit") ? Named(entry.Name, "explicit") && entry.Scalar is { } explicitTests && ChoosesExplicitOnes(explicitTests)
                : Named(entry.Section, "mstest") ? Named(entry.Name, "enableBaseClassTestMethodsFromOtherAssemblies") && entry.Scalar is { } baseClasses && IsFalse(baseClasses)
                : Named(entry.Section, TestingPlatformConfiguration.VariablesSection) && VariableChooses(entry.Name, entry.Scalar ?? string.Empty))
            {
                leaving.Add($"{entry.Section}/{entry.Name}");
            }
        }

        return [.. leaving];
    }

    /// <summary>
    /// Whether the variable <paramref name="name"/>, holding <paramref name="value"/>, can leave tests out, or pass tests that
    /// failed, where a test application of Microsoft.Testing.Platform is started with it; a value that is not known is taken
    /// to be one that does.
    /// </summary>
    /// <param name="name">The variable's name, in any case.</param>
    /// <param name="value">What it holds; <see langword="null"/> where that is not known, as of a project's, which is never said.</param>
    private static bool VariableChooses(string name, string? value)
    {
        // The variable's name by the rule a configured one's is read by, as the platform reads it in any case.
        if (EnvironmentVariables.ConfiguredNames.Equals(name, IgnoredExitCodes))
        {
            return value is not { Length: 0 };
        }

        var key = name.Replace("__", ":", StringComparison.Ordinal);

        if (string.Equals(key, "xUnit:explicit", EnvironmentVariables.ConfiguredComparison))
        {
            return value is null || ChoosesExplicitOnes(value);
        }

        if (string.Equals(key, "mstest:enableBaseClassTestMethodsFromOtherAssemblies", EnvironmentVariables.ConfiguredComparison))
        {
            return value is null || IsFalse(value);
        }

        // An option's arguments are each one of its own, which an index after it names; false turns it off: read by the one
        // reader of what a variable gives an application, which the rule that runs them one at a time reads too.
        return TestingPlatformConfiguration.OptionOf(name, value) is { On: true } option && OptionChooses(option.Name);
    }

    /// <summary>Whether the option <paramref name="option"/>, named without its dashes and turned on, can leave tests out.</summary>
    private static bool OptionChooses(string option)
        => !HarmlessOptions.Contains(option, StringComparer.OrdinalIgnoreCase)
            && !HarmlessOptionKinds.Any(kind => option.StartsWith(kind, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether xUnit, given <paramref name="value"/> for how it runs explicit tests, runs them alone: as its own enumeration
    /// parses it, in any case, a list or a number among them, or as a value it has no name for.
    /// </summary>
    private static bool ChoosesExplicitOnes(string value)
        => Enum.TryParse<ExplicitTests>(value, ignoreCase: true, out var option) && (option == ExplicitTests.Only || !Enum.IsDefined(option));

    private static bool IsTrue(string value) => bool.TryParse(value, out var on) && on;

    private static bool IsFalse(string value) => bool.TryParse(value, out var on) && !on;

    private static bool Named(string name, string expected) => string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);

    /// <summary>How xUnit runs explicit tests, each as the number its own enumeration gives it.</summary>
    private enum ExplicitTests
    {
        /// <summary>The others alone.</summary>
        Off,

        /// <summary>Them and the others.</summary>
        On,

        /// <summary>Them alone.</summary>
        Only,
    }

    /// <summary>An element of a run settings file that can leave tests out.</summary>
    /// <param name="Section">The section it is in, below the root.</param>
    /// <param name="Element">Its name.</param>
    /// <param name="Exact">Whether the names are read in their case alone, as is read of VSTest's and xUnit's.</param>
    /// <param name="Values">
    /// The forms its value can be said in on VSTest's command line; empty where its text is never said there, as any text
    /// of it can leave tests out.
    /// </param>
    /// <param name="LeavesOut">Whether its text leaves tests out.</param>
    private sealed record SettingThatChooses(string Section, string Element, bool Exact, IReadOnlyList<SettingValue> Values, Func<string, bool> LeavesOut);
}
