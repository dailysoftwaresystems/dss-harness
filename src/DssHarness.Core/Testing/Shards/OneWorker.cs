using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Whether a command tells its runner to run its files one at a time, which its author says of tests that never run beside
/// one another: a leg's shards then run so too (<see cref="TestListing.OneAtATime"/>). The one owner of how that is said. A
/// runner that runs one at a time with nothing told so says nothing.
/// </summary>
internal static class OneWorker
{
    /// <summary>Why no two shards of the command run at once, to follow that they run one at a time; <see langword="null"/> where it does not say so.</summary>
    /// <param name="words">The command's own words.</param>
    /// <param name="counts">Its options that say how many run at once: one that says 1.</param>
    /// <param name="flags">Its options that say one at a time by themselves.</param>
    /// <param name="denied">Its options that say so where they are given <c>false</c>.</param>
    public static string? Of(RunnerWords words, IReadOnlyList<string> counts, IReadOnlyList<string>? flags = null, IReadOnlyList<string>? denied = null)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(counts);

        return Said(
            words.Options.FirstOrDefault(option
                => (counts.Contains(option.Name, StringComparer.Ordinal) && option.Values is [.., "1"])
                || (flags?.Contains(option.Name, StringComparer.Ordinal) == true && option.Values is not [.., "false"])
                || (denied?.Contains(option.Name, StringComparer.Ordinal) == true && option.Values is [.., "false"])) is { } found
                ? string.Join(' ', found.Arguments)
                : null);
    }

    /// <summary>
    /// The settings of a .NET test run that have its tests run one at a time, each as a run settings file nests it with
    /// what of its value says so: NUnit's threads, MSTest's workers, xUnit's collections and threads, and VSTest's own word
    /// for every framework. On a command line each is its names with dots between (<c>NUnit.NumberOfTestWorkers=0</c>).
    /// </summary>
    private static readonly (string Name, Func<string, bool> Says)[] Settings =
    [
        ("RunConfiguration.DisableParallelization", IsTrue),
        ("NUnit.NumberOfTestWorkers", value => value is "0" or "1"),
        ("MSTest.Parallelize.Workers", value => value is "1"),
        ("xUnit.ParallelizeTestCollections", value => value.Equals("false", StringComparison.OrdinalIgnoreCase)),
        ("xUnit.ParallelMode", value => value.Equals("none", StringComparison.OrdinalIgnoreCase)),
        ("xUnit.MaxParallelThreads", value => value is "1"),
    ];

    /// <summary>Why no two shards of a <c>dotnet test</c> run at once where the settings it is given on its command line, after its <c>--</c>, say so; <see langword="null"/> where they do not.</summary>
    /// <param name="given">What it is given there, each a name and a value.</param>
    public static string? Setting(IReadOnlyList<string> given)
    {
        ArgumentNullException.ThrowIfNull(given);

        return Said(given.FirstOrDefault(word => word.Split('=', 2) is [var name, var value] && Settings.Any(setting => setting.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase) && setting.Says(value.Trim()))));
    }

    /// <summary>
    /// Why no two shards run at once where the run settings file <paramref name="file"/> says so, or cannot be read;
    /// <see langword="null"/> where it does not say so.
    /// </summary>
    /// <param name="tests">The leg's tests, whose files it is read from.</param>
    /// <param name="file">The file, whole.</param>
    public static string? SettingsFile(SplitTests tests, string file)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(file);

        try
        {
            using var text = tests.Files.OpenRead(file);
            using var reader = XmlReader.Create(text, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });

            var root = XDocument.Load(reader).Root;

            foreach (var (name, says) in Settings)
            {
                var at = name.Split('.').Aggregate(root, (held, part) => held?.Elements().FirstOrDefault(element => element.Name.LocalName.Equals(part, StringComparison.OrdinalIgnoreCase)));

                if (at is not null && says(at.Value.Trim()))
                {
                    return $"'{file}' gives {name} '{at.Value.Trim()}', which has its tests run one at a time";
                }
            }

            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is XmlException)
        {
            return $"whether '{file}' has its tests run one at a time could not be read: {ex.Message.TrimEnd('.')}";
        }
    }

    /// <summary>
    /// Why no two shards run at once where a test application's options say so - xUnit's on the testing platform or of its
    /// own runner, TUnit's - or the run settings file they name does; <see langword="null"/> where neither does.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="handed">What the application reads, each word as it reads it.</param>
    /// <param name="start">Where a file it is handed is read from; <see langword="null"/> where that is not known.</param>
    public static string? OfApplication(SplitTests tests, IReadOnlyList<string> handed, string? start)
    {
        ArgumentNullException.ThrowIfNull(handed);

        foreach (var (option, says) in ApplicationOptions)
        {
            if (DotnetTest.OptionValues(handed, option) is [.., var value] && value.Equals(says, StringComparison.OrdinalIgnoreCase))
            {
                return Said(handed.Last(word => DotnetTest.IsOption(word, option)) is var word && word.IndexOfAny([':', '=']) >= 0 ? word : $"{word} {value}");
            }
        }

        // The platform reads a variable as its configuration too, each __ of its name a : of the setting's.
        if (Configurations.FirstOrDefault(setting => Given(setting.Name.Replace(":", "__", StringComparison.Ordinal))?.Equals(setting.Says, StringComparison.OrdinalIgnoreCase) == true) is { Name: { } variable } setting)
        {
            return $"its environment gives {variable} '{setting.Says}', which has its tests run one at a time";
        }

        if (DotnetTest.OptionValues(handed, DotnetOptions.ConfigFileName) is [.., var named] && (start is not null || Path.IsPathFullyQualified(named)))
        {
            var whole = Path.GetFullPath(named, start ?? Path.GetDirectoryName(named)!);

            try
            {
                if (Configured(TestingPlatformConfiguration.Read(tests.Files, tests.Tree, whole, PathCase.ComparisonOf(PathCase.In(tests.Files, tests.Tree))), string.Empty) is { } said)
                {
                    return $"'{whole}' gives {said}, which has its tests run one at a time";
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return $"whether '{whole}' has its tests run one at a time could not be read: {ex.Message.TrimEnd('.')}";
            }
        }

        return DotnetTest.OptionValues(handed, DotnetOptions.SettingsName) is [.., var file] && file.EndsWith(".runsettings", StringComparison.OrdinalIgnoreCase) && (start is not null || Path.IsPathFullyQualified(file))
            ? SettingsFile(tests, Path.GetFullPath(file, start ?? Path.GetDirectoryName(file)!))
            : null;

        string? Given(string name) => tests.Command.Environment?.TryGetValue(name, out var given) == true ? given : tests.Variable(name);
    }

    /// <summary>
    /// Whether a configuration beside the test assembly <paramref name="assembly"/> has its tests run one at a time: xUnit's
    /// <c>xunit.runner.json</c>, the one of its own name else the one of any, or the testing platform's
    /// <c>testconfig.json</c> of its name, by which xUnit, MSTest and any application's options are told. One that is no JSON
    /// says nothing: xUnit passes over its own, and no application starts with the platform's.
    /// </summary>
    /// <param name="tests">The leg's tests, whose files they are read from.</param>
    /// <param name="assembly">The assembly's file, whole.</param>
    public static bool Beside(SplitTests tests, string assembly)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(assembly);

        const string Any = "xunit.runner.json";

        var beside = Path.GetDirectoryName(assembly)!;

        return Says([Path.Combine(beside, $"{Path.GetFileNameWithoutExtension(assembly)}.{Any}"), Path.Combine(beside, Any)], "xUnit:")
            || Says([TestingPlatformConfiguration.Beside(assembly)], string.Empty);

        bool Says(IReadOnlyList<string> files, string within)
            => files.FirstOrDefault(tests.Files.IsFileOrUnlooked) is { } file
                && Configured(TestingPlatformConfiguration.Read(tests.Files, tests.Tree, file, PathCase.ComparisonOf(PathCase.In(tests.Files, tests.Tree))), within) is not null;
    }

    /// <summary>What of a JSON configuration has the tests run one at a time, by its name (<see cref="TestingPlatformConfiguration.Scalars"/>) and its value; <see langword="null"/> where nothing does, or it is no JSON.</summary>
    /// <param name="held">What the configuration holds.</param>
    /// <param name="within">What <c>testconfig.json</c> has before each of its names; empty where it is that file.</param>
    private static string? Configured(byte[] held, string within)
    {
        try
        {
            return TestingPlatformConfiguration.Scalars(held)
                .Where(scalar => Configurations.Any(said => said.Name.Equals(within + scalar.Name, StringComparison.OrdinalIgnoreCase) && said.Says.Equals(scalar.Value, StringComparison.OrdinalIgnoreCase)))
                .Select(scalar => $"{scalar.Name} '{scalar.Value}'")
                .FirstOrDefault();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A test application's options that say so, each by the value that does: xUnit's on the testing platform, of its own runner, and TUnit's.</summary>
    private static readonly (string Name, string Says)[] ApplicationOptions = [("parallel", "none"), ("max-threads", "1"), ("maxthreads", "1"), ("maximum-parallel-tests", "1")];

    /// <summary>What of a <c>testconfig.json</c> says so: xUnit's and MSTest's own names, and each option of an application's (<see cref="TestingPlatformConfiguration.OptionsSection"/>).</summary>
    private static readonly (string Name, string Says)[] Configurations =
    [
        ("xUnit:parallelMode", "none"),
        ("xUnit:parallelizeTestCollections", "false"),
        ("xUnit:maxParallelThreads", "1"),
        ("mstest:parallelism:enabled", "false"),
        ("mstest:parallelism:workers", "1"),
        .. ApplicationOptions.Select(option => ($"{TestingPlatformConfiguration.OptionsSection}:{option.Name}", option.Says)),
    ];

    private static bool IsTrue(string value) => value.Equals("true", StringComparison.OrdinalIgnoreCase);

    /// <summary>The same, where what says so is known: <paramref name="told"/>, as the command writes it.</summary>
    /// <param name="told">What says so; <see langword="null"/> where nothing does.</param>
    public static string? Said(string? told) => told is null ? null : $"its command gives '{told}', which has its tests run one at a time";
}
