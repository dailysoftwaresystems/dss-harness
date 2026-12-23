using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// One test assembly, with what <c>dotnet test</c> has its project give VSTest beside it: what decides which tests VSTest
/// finds in it, so a listing given the same finds the same. The one owner of asking MSBuild for it.
/// </summary>
/// <remarks>
/// <c>dotnet test</c> runs VSTest once for each test project, from the target the SDK calls <c>VSTest</c>, with that
/// project's own settings, platform, adapters and filter - a <c>RunSettingsFilePath</c> among them - and says none of them,
/// which the targets of the .NET SDKs 10.0.115 and 11.0.100 show. So each project is asked for them as that target is
/// about to run, by a target of a file MSBuild reads after the SDK's: named in the environment, where a project's own
/// wins. Nothing of the project, its build or how it is tested changes.
/// </remarks>
/// <param name="File">The assembly, whole.</param>
/// <param name="Framework">The framework it is for, as VSTest is given it.</param>
internal sealed record VstestAssembly(string File, string Framework)
{
    /// <summary>The variable that names the file MSBuild reads after the SDK's targets, as its property is called.</summary>
    public const string Variable = "CustomAfterMicrosoftCommonTargets";

    /// <summary>
    /// The variable that names the file <see cref="Variable"/> named before, which is read too, as it is where the tests
    /// run. A property, as that one is: MSBuild reads it as it would have, whatever its path holds.
    /// </summary>
    public const string Before = "DssHarnessCustomAfterMicrosoftCommonTargets";

    private const string Extension = ".assembly";

    // Each as the SDK's target gives it to VSTest. Escaped, so one that holds a semicolon is still one line; and after its
    // name, so one that is empty is still a line.
    private const string Asked = $"""
        <Project>
          <Import Project="$({Before})" Condition="'$({Before})' != '' and Exists('$({Before})')" />
          <Target Name="SayWhatVSTestIsGiven" BeforeTargets="VSTest" Condition="'$(IsTestProject)' == 'true'">
            <WriteLinesToFile File="$(MSBuildThisFileDirectory)$([System.Guid]::NewGuid().ToString('N')).assembly" Overwrite="true" Lines="path=$([MSBuild]::Escape('$(TargetPath)'));framework=$([MSBuild]::Escape('$(TargetFrameworkMoniker)'));platform=$([MSBuild]::Escape('$(PlatformTarget)'));settings=$([MSBuild]::Escape($([MSBuild]::ValueOrDefault($(VSTestSetting), '$(RunSettingsFilePath)'))));adapters=$([MSBuild]::Escape('$(VSTestTestAdapterPath)'));filter=$([MSBuild]::Escape('$(VSTestTestCaseFilter)'));from=$([MSBuild]::Escape('$(MSBuildProjectDirectory)'))" />
          </Target>
        </Project>

        """;

    /// <summary>The platform it is tested on; <see langword="null"/> where VSTest takes the one the assembly is for.</summary>
    public string? Platform { get; init; }

    /// <summary>The settings file it is tested with, whole, where there is one.</summary>
    public string? Settings { get; init; }

    /// <summary>The directories its adapters are looked for in, each whole.</summary>
    public IReadOnlyList<string> Adapters { get; init; } = [];

    /// <summary>The filter its tests are chosen by, as VSTest reads it, where there is one: the command's, or where that gives none the project's own.</summary>
    public string? Filter { get; init; }

    /// <summary>The directory of what a listing writes to be read back, emptied as it starts (<see cref="Asking"/>).</summary>
    /// <param name="tests">The leg's tests.</param>
    public static string DirectoryOf(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return Path.Combine(tests.Results, "assemblies");
    }

    /// <summary>
    /// <paramref name="listing"/>, with which each project <c>dotnet test</c> runs says its assembly (<see cref="Said"/>).
    /// Nothing an earlier listing left is there to be read as this one's.
    /// </summary>
    /// <param name="tests">The leg's tests, whose listing's directory this is kept in.</param>
    /// <param name="listing">A <c>dotnet test</c> that lists them.</param>
    public static TestCommand Asking(SplitTests tests, TestCommand listing)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(listing);

        var directory = DirectoryOf(tests);
        var file = Path.Combine(directory, "asked.targets");
        var environment = new EnvironmentVariables(listing.Environment) { [Variable] = file };

        if (tests.Variable(Variable) is { Length: > 0 } before)
        {
            environment[Before] = before;
        }

        TestResults.MakeEmpty(tests.Files, directory);
        tests.Files.WriteAllTextAtomic(file, Asked, CancellationToken.None);

        return listing with { Environment = environment };
    }

    /// <summary>What each project said of its assembly, one an assembly and framework, in the order of their paths.</summary>
    /// <param name="tests">The leg's tests, whose listing (<see cref="Asking"/>) ended.</param>
    public static IReadOnlyList<VstestAssembly> Said(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return
        [
            .. tests.Files.EnumerateFiles(DirectoryOf(tests), recursive: false)
                .Where(file => file.EndsWith(Extension, StringComparison.Ordinal))
                .Select(file => Read(LineEnds.Lines(tests.Files.ReadAllText(file))))
                .OrderBy(assembly => assembly.File, StringComparer.Ordinal)
                .ThenBy(assembly => assembly.Framework, StringComparer.Ordinal)
                .DistinctBy(assembly => (assembly.File, assembly.Framework)),
        ];
    }

    /// <summary>
    /// What VSTest is given of it to list its tests, beside what the whole command gives: as the SDK gives it, but for the
    /// case of two options. <c>dotnet vstest</c> has a <c>--Framework</c> and a <c>--Platform</c> of its own, and hands
    /// either on in two arguments, where VSTest takes one; in any other case it hands them on as they are.
    /// </summary>
    public IReadOnlyList<string> Given() =>
    [
        File,
        $"--framework:{Framework}",
        .. Platform is null ? Array.Empty<string>() : [$"--platform:{Platform}"],
        .. Settings is null ? Array.Empty<string>() : [$"--Settings:{Settings}"],
        .. Adapters.Select(adapters => $"--TestAdapterPath:{adapters}"),
        .. Filter is null ? Array.Empty<string>() : [$"--TestCaseFilter:{Filter}"],
    ];

    private static VstestAssembly Read(IReadOnlyList<string> lines)
    {
        var said = lines
            .Select(line => line.Split('=', 2))
            .Where(line => line is [_, { Length: > 0 }])
            .ToDictionary(line => line[0], line => line[1], StringComparer.Ordinal);
        var from = said.GetValueOrDefault("from", string.Empty);

        return new VstestAssembly(said.GetValueOrDefault("path", string.Empty), said.GetValueOrDefault("framework", string.Empty))
        {
            // As the SDK's task reads it, which gives VSTest none for an assembly of any.
            Platform = said.GetValueOrDefault("platform") is { } platform && !platform.Contains("AnyCPU", StringComparison.Ordinal) ? platform : null,
            Settings = said.GetValueOrDefault("settings") is { } settings ? Whole(settings) : null,
            Adapters = [.. (said.GetValueOrDefault("adapters") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Whole)],
            Filter = said.GetValueOrDefault("filter"),
        };

        // A relative one is read against the project's directory, where MSBuild starts VSTest.
        string Whole(string path) => from.Length == 0 ? path : Path.GetFullPath(path, from);
    }
}
