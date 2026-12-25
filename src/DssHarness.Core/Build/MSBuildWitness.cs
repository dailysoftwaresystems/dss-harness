using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Text;

namespace DssHarness.Core.Build;

/// <summary>
/// What MSBuild itself says of the tests of one project or solution: which test projects its build made, and which ones
/// <c>dotnet test</c> ran. Its tests are held to its build by the two, never by what their args look like they do: an
/// option beside those that choose the build, a variable or a response file only one of them reads, and a project that
/// reads its place from either, each had <c>dotnet test</c> run what another build had left, or pass a test project over,
/// and pass.
/// </summary>
/// <remarks>
/// Said by a targets file each project imports after its own <c>Directory.Build.targets</c>, as it is built for a
/// framework, which the variable <see cref="Imports"/> names; a project of several is built for each, and says nothing of
/// itself. MSBuild reads the variable since 17.8, the first whose builds take an artifacts path, and a repository that sets
/// it for itself keeps its own, which is told from a build that says nothing. That file does nothing but where a property
/// of the command line asks it to: no build that a project or a test starts as a process of its own is given one, as it
/// would be a variable, and one that a project starts with the <c>MSBuild</c> task is. As the leg is built, it also has
/// each project compiled again where its list of the other files it is made of changed, wherever they are, as it is
/// for its list of sources, references and resources: its analyzers and what they read, its rule set, its icon and keys,
/// the <c>Directory.*</c> files it imports, the resources of each culture, and the template of its runtime's settings,
/// which are then written again too. Those are each input the SDK's own targets give the compile, the resources and the
/// settings beside the three lists they keep, and of those MSBuild compares only the times of the ones there are, so what
/// was made with one that is gone, or without one that came with an old time, would stand. The compiler reads two more,
/// whose times MSBuild is given: its response files, and the configuration it binds by. While <c>dotnet test</c> runs, it stops
/// whatever would compile or clean a project the leg's build made, before it does either; one that build did not make is
/// the tests' own. A project says what its tests run just before the SDK's test task starts them, or the platform's, in
/// the targets of the SDK and of Microsoft.Testing.Platform's package that start each - <c>ShowCallOfVSTestTaskWithParameter</c>
/// and <c>_TestRunStart</c> - and that it entered the target that runs them, <c>VSTest</c> or <c>InvokeTestingPlatform</c>:
/// one that entered it and said nothing ran a target of its own in their place. And each project says which of the
/// properties that can leave some of its tests out, or have tests that failed pass, do so as <c>dotnet test</c> is about to
/// run it, and never what one holds, which can be a secret: its filter, its run settings file, the program, the task and
/// the targets that run it on VSTest, or a listing of them in place of a run, the program the platform's task starts in
/// place of what was built, and any settings it is given on the command line, whatever they say. The arguments a test
/// application is started with it says option by option - an option there being, as the platform reads one, a word of one
/// dash or two before any other character - each other value as <c>_</c> and each file one names by its
/// path: what can be told so is read by the one rule of which options leave no test out (<see cref="OptionChooses"/>),
/// and what cannot is counted whole. What the command line gives alone keeps its value where it is cleared as the project
/// is read, which tells it from one that a project, a file it imports or a variable sets, and then each is put back. A run
/// settings file, on Microsoft.Testing.Platform the configuration file beside a test application, and each file the
/// arguments name, is said by its name and by a hash of what it held then, and read here only where it still holds that,
/// a file the arguments name from where the application starts: where <c>dotnet test</c> starts it, or the project's
/// directory where the platform's own task does; with it the names of the variables a project gives its test application,
/// which the variables <c>dotnet test</c> itself is started with join (<see cref="Choosing(IReadOnlyList{Said}, IReadOnlyList{string}, IDictionary{string, string?}, StringComparison)"/>). The response files MSBuild
/// reads - the nearest <c>Directory.Build.rsp</c> above the project, the <c>MSBuild.rsp</c> beside it, and each one the
/// args name, with the files those name - are read before the process starts (<see cref="Reading"/>) and judged after it
/// by what they name, never what they hold: a property one gives that can leave tests out, which the args typed do not
/// give, is named with its file; a variable one gives the application, and on the platform what stands after <c>--</c>,
/// which the targets never see, counts; and one no longer as it was when the process began proves nothing, naming the
/// file. Measured with the .NET SDKs 10.0.115 and 11.0.100, on VSTest and on
/// Microsoft.Testing.Platform; which properties reach the tests is read from those SDKs' own targets, and from those of
/// Microsoft.Testing.Platform 1.9.1 and 2.5.1. Which targets start the tests, which run settings file, console program and
/// task VSTest is given, and what a file, an argument or a variable can do, is read, not measured: from the targets and
/// code of those SDKs, of the platform 2.3.3 and 2.5.1 and of xUnit v3 3.2.2 and 4.0.2, and from the pages of the
/// frameworks that are not installed here.
/// </remarks>
internal sealed partial class MSBuildWitness
{
    /// <summary>The variable, read as the property, that names a file each project imports after its own.</summary>
    internal const string Imports = "CustomAfterDirectoryBuildTargets";

    /// <summary>The variable that names the file <see cref="Imports"/> named before, which is imported all the same.</summary>
    private const string ImportsToo = "DssHarnessImports";

    /// <summary>
    /// The variable, read as the property, that names a file each project imports just before the SDK imports its test
    /// targets: the last place a variable reaches before them.
    /// </summary>
    internal const string CommonImports = "CustomAfterMicrosoftCommonTargets";

    /// <summary>The variable that names the file <see cref="CommonImports"/> named before, which is imported all the same.</summary>
    private const string CommonImportsToo = "DssHarnessCommonImports";

    /// <summary>The variable that lists what every leg's build directory holds, for a project at the tree's root to leave out.</summary>
    private const string LegsBuilds = "DssHarnessLegsBuilds";

    /// <summary>The property that has a build say what it made, and where below <see cref="DirectoryName"/>.</summary>
    private const string MadeIn = "DssHarnessMade";

    /// <summary>The property that has <c>dotnet test</c> say what it runs, and where below <see cref="DirectoryName"/>.</summary>
    private const string TestedIn = "DssHarnessTested";

    /// <summary>
    /// The property, given as a variable, that tells the targets file to refuse a project whose test application MSBuild's
    /// final values ask for xUnit v3's own report as its tests are about to start: the verdict of the rule a run of side by
    /// side applications meets (<see cref="DotnetTest.ReportsAtOnceOf"/>), of the one process it is given to.
    /// </summary>
    internal const string RefusesReports = "DssHarnessRefusesXunitReports";

    /// <summary>
    /// The variable that gives the targets file the key it makes each digest of where a report is written with
    /// (<see cref="ReportDigest"/>): one of this witness's own, given to each process it is told of and held in no file, so a
    /// digest in a record says nothing of a value to anyone who has not the key.
    /// </summary>
    internal const string DigestKey = "DssHarnessDigestKey";

    /// <summary>
    /// The variable that gives the targets file the tree's root, whole. A value given at run time may hold a secret, and is
    /// said by a digest alone; the path of a file that is itself the repository's content, or a package's, is not one: a
    /// file a value names that is in the tree is said by its path from there, and one below the NuGet package root as it
    /// is, beside the digest the value is said by (<see cref="Said.Shown"/>), and read by it as the tests began.
    /// </summary>
    internal const string TreeRootIn = "DssHarnessTreeRoot";

    /// <summary>
    /// The oldest MSBuild whose <c>StableStringHash</c> takes the algorithm the digests are made by, as its documentation
    /// says: an older one is never asked to, as that would fail its build, and says such a value as <c>_</c>, as every
    /// other, which is then not known, and a leg that needs it proves nothing. What one as new or newer makes is never
    /// taken on its word: each record says its digest of the calibration text (<see cref="ReportDigest.Calibration"/>), and
    /// one whose digest is not the harness's own of it says no path by any of its digests (<see cref="Calibrated"/>).
    /// </summary>
    /// <remarks>
    /// Measured on 18.0.37 (the .NET SDK 10.0.115) and 18.12.2 (11.0.100), whose digests are the harness's; no MSBuild from
    /// 17.10 to 18.0 was on the machine the rule was made on, so what each of those makes is what its calibration says.
    /// </remarks>
    internal const string DigestsSince = "17.10";

    /// <summary>
    /// The calibration text (<see cref="ReportDigest.Calibration"/>) as the targets file spells it: each character beyond
    /// ASCII as an XML character reference, so MSBuild reads the text as it is whatever the file is taken to be written in.
    /// </summary>
    private static string CalibrationSpelt
        => string.Concat(ReportDigest.Calibration.EnumerateRunes().Select(rune => rune.IsAscii ? rune.ToString() : $"&#x{rune.Value:X};"));

    /// <summary>
    /// What the targets file matches in the value of each property that hands a test application its arguments, for an option
    /// of xUnit v3's own reports among them: one that starts the value, or follows white space or a quote, as each word of
    /// the command line the application is started with does - by one dash or two, never three, and in any case, as the
    /// platform reads an option (<see cref="DotnetTest.OptionBegins"/>). No character of <see cref="DotnetTest.XunitReportsName"/>
    /// is one a pattern reads as its own.
    /// </summary>
    internal const string XunitAsked = @"(?i)(?:^|[\s\x22])--?" + DotnetTest.XunitReportsName;

    /// <summary>
    /// The options of a test application whose values the targets file says as a digest of where they put a report
    /// (<see cref="ReportDigest"/>), never as they are and never as <c>_</c>, as a pattern of their names without their
    /// dashes: its results directory, and the one file each report that names one is written to, an option that begins
    /// <c>report-</c> and ends <c>-filename</c> as <see cref="DotnetTest.OneFileReports"/> reads one - which the harness
    /// alone judges, after the tests ran, by the files it knows (<see cref="ReportsHanded"/>). No character of the names it
    /// is made of is one a pattern reads as its own.
    /// </summary>
    internal const string KeptValues =
        Testing.Shards.DotnetOptions.ResultsDirectoryName + "|" + DotnetTest.ReportOptionsName + @"(?:[^\s=:]*-)?" + DotnetTest.ReportFileEnd;

    /// <summary>What a build directory calls the directory MSBuild says it in, which is no part of what a build leaves.</summary>
    internal const string DirectoryName = ".harness-witness";

    private const string TargetsName = "witness.targets";

    /// <summary>
    /// The project beside the targets file that says each word of what a test application is given and hashes each file a
    /// word names, and each response file one names in turn (<see cref="ResponsesText"/>).
    /// </summary>
    private const string ResponsesName = "witness.responses.proj";

    /// <summary>
    /// <see cref="LegacySettings"/> as the targets file matches a run settings file's path by them: in any case, at its end.
    /// No character of them is one a pattern reads as its own but the dot, which is escaped.
    /// </summary>
    private static string LegacySettingsPattern => $@"(?i)(?:{string.Join('|', LegacySettings.Select(extension => extension.Replace(".", @"\.", StringComparison.Ordinal)))})$";

    /// <summary>
    /// The project beside the targets file that says each word of what a test application is given and hashes each file a
    /// word names, for the targets file to say. Each word and each name is an item of its own, made as the project is read
    /// for the list it is given (<c>Words</c>, <c>Names</c>), and nothing is said of one by a batch: MSBuild batches items
    /// by the values they hold compared in any case, so two that differ only in case - two files on a file system that
    /// tells them apart - would be one, and one of them said as the other. <c>Words</c> says each word, first to last, as
    /// the record says it (<see cref="Read"/>): an option's file or report by a keyed digest of the path it names
    /// (<see cref="ReportDigest"/>), every other value as <c>_</c>. <c>Each</c> hashes each file a name names, read from
    /// where the application starts (<c>Base</c>), by <c>Held</c>, which writes a line of what the file held as the tests
    /// were about to start - its hash, with the file by its digest - and a line of where the record shows it - in the tree
    /// by its path from the tree's root (<c>Tree</c>), below the NuGet package root (<c>Packages</c>) as it is - in a file
    /// below <c>Marks</c> each (<see cref="ShownSteps"/>), and, where it is a response file (<c>Read</c>), hashes each one a
    /// word of it names in turn, a line that starts with a <c>#</c> skipped, as the platform reads one. Each response file
    /// read is marked by a directory below <c>Marks</c> named by its path's digest, made before what it names is looked at
    /// and kept until the targets file has read the lines: one a list names that is marked - read, or being read, so a
    /// cycle, which the platform refuses - is not read again, so each is read once however many name it and the project
    /// never calls itself as it runs; where the mark cannot be made, nothing the file names is read. A file's names are
    /// found in what it holds, read whole, by the one way the witness splits a text into items (<see cref="EachMatch"/>).
    /// What each file gives is written where it is read, never handed back through the files that name it, so the work is
    /// linear in the words, the files and the names of them.
    /// </summary>
    private static string ResponsesText => $"""
        <Project>

          <!--
            Written by dssharness. Beside the targets file, it says each word of what a test application is given, and
            hashes each file a word names and each response file one names in turn, each once, for the targets file to say.
            Each word and each file is an item of its own, never batched with another. It does nothing else.
          -->

          <PropertyGroup>
            <_DssHarnessKept>(?i)^(?:--?(?!-)(?:config-file|settings|{KeptValues})[=:]|@)</_DssHarnessKept>
            <_DssHarnessFileOption>(?i)^(?:--?(?:config-file|settings)[=:]|@)$</_DssHarnessFileOption>
            <_DssHarnessResultsOption>(?i)^--?{Testing.Shards.DotnetOptions.ResultsDirectoryName}[=:]$</_DssHarnessResultsOption>
          </PropertyGroup>

          <ItemGroup Condition="'$(Words)' != ''">
            <_DssHarnessWord Include="{EachMatch("$(Words)", AWord)}">
              <Option Condition="$([System.Text.RegularExpressions.Regex]::IsMatch('%(Identity)', '$(_DssHarnessKept)'))">$([System.Text.RegularExpressions.Regex]::Replace('%(Identity)', '^(@|[^=:]*[=:]).*$', '$1'))</Option>
              <Value Condition="'%(Option)' != ''">$([System.Text.RegularExpressions.Regex]::Replace('%(Identity)', '^(@|[^=:]*[=:])', ''))</Value>
              <Says>%(Identity)</Says>
              <Says Condition="'%(Option)' != ''">%(Option)_</Says>
              <Form Condition="'%(Value)' != '' and '$(Digests)' == 'true' and $([System.Text.RegularExpressions.Regex]::IsMatch('%(Option)', '$(_DssHarnessResultsOption)'))">$([MSBuild]::NormalizeDirectory('$(Base)', '%(Value)'))</Form>
              <Form Condition="'%(Value)' != '' and '$(Digests)' == 'true' and $([System.Text.RegularExpressions.Regex]::IsMatch('%(Option)', '$(_DssHarnessFileOption)'))">$([MSBuild]::NormalizePath('$(Base)', '%(Value)'))</Form>
              <Form Condition="'%(Value)' != '' and '$(Digests)' == 'true' and !$([System.Text.RegularExpressions.Regex]::IsMatch('%(Option)', '$(_DssHarnessResultsOption)')) and !$([System.Text.RegularExpressions.Regex]::IsMatch('%(Option)', '$(_DssHarnessFileOption)'))">$([MSBuild]::NormalizePath('$(MSBuildThisFileDirectory)', '%(Value)'))</Form>
              <Kind Condition="'%(Form)' != ''">{ReportDigest.PartKind}</Kind>
              <Kind Condition="'%(Form)' != '' and $([System.IO.Path]::IsPathFullyQualified('%(Value)'))">{ReportDigest.WholeKind}</Kind>
              <Says Condition="'%(Form)' != ''">%(Option){ReportDigest.Mark}%(Kind)$([MSBuild]::StableStringHash('$({DigestKey})%(Form)', 'Sha256')){ReportDigest.Apart}$([MSBuild]::StableStringHash('$({DigestKey})$([System.String]::Copy('%(Form)').ToUpperInvariant())', 'Sha256'))</Says>
            </_DssHarnessWord>
          </ItemGroup>

          <ItemGroup Condition="'$(Names)' != ''">
            <_DssHarnessName Include="{EachMatch("$(Names)", AWord)}">
              <File>$([MSBuild]::NormalizePath('$(Base)', '%(Identity)'))</File>
              <Key>$([MSBuild]::StableStringHash('$({DigestKey})%(File)', 'Sha256'))</Key>
              <AdditionalProperties Condition="$([System.IO.File]::Exists('%(File)')) and !Exists('$(Marks)%(Key)')">File=%(File);Key=%(Key)</AdditionalProperties>
            </_DssHarnessName>
          </ItemGroup>

          <Target Name="Words" Returns="@(_DssHarnessWord->'%(Says)')" KeepDuplicateOutputs="true" />

          <Target Name="Each">
            <ItemGroup>
              <_DssHarnessHolding Include="@(_DssHarnessName->HasMetadata('AdditionalProperties'))" />
            </ItemGroup>
            <MSBuild Projects="@(_DssHarnessHolding->'$(MSBuildThisFileFullPath)')" Targets="Held" Properties="{HeldProperties}" RemoveProperties="Names"
                     Condition="'@(_DssHarnessHolding)' != ''" ContinueOnError="true" />
          </Target>

          <Target Name="Held">
            <PropertyGroup>
              <_DssHarnessMark Condition="'$(Read)' == 'true'">$(Marks)$(Key)</_DssHarnessMark>
            </PropertyGroup>
            <MakeDir Directories="$(_DssHarnessMark)" Condition="'$(_DssHarnessMark)' != ''" ContinueOnError="true" />
            <GetFileHash Files="$([MSBuild]::Escape($(File)))" Condition="$([System.IO.File]::Exists('$(File)'))" ContinueOnError="true">
              <Output TaskParameter="Hash" PropertyName="_DssHarnessHash" />
            </GetFileHash>
            <PropertyGroup>
              <_DssHarnessSaid>{ReportDigest.Mark}{ReportDigest.WholeKind}$([MSBuild]::StableStringHash('$({DigestKey})$(File)', 'Sha256')){ReportDigest.Apart}$([MSBuild]::StableStringHash('$({DigestKey})$(File.ToUpperInvariant())', 'Sha256'))</_DssHarnessSaid>
        {ShownSteps("$(File)", "$(Tree)", "$(Packages)", "")}
            </PropertyGroup>
            <WriteLinesToFile File="$(Marks){HashedLines}" Lines="$(_DssHarnessHash)$(_DssHarnessSaid)" Condition="'$(_DssHarnessHash)' != ''" ContinueOnError="true" />
            <WriteLinesToFile File="$(Marks){ShownLines}" Lines="$(_DssHarnessSaid)=$(_DssHarnessShown)" Condition="'$(_DssHarnessHash)' != '' and '$(_DssHarnessShown)' != ''" ContinueOnError="true" />
            <PropertyGroup Condition="'$(_DssHarnessMark)' != '' and Exists('$(_DssHarnessMark)') and '$(_DssHarnessHash)' != ''">
              <_DssHarnessText>$([System.IO.File]::ReadAllText('$(File)'))</_DssHarnessText>
            </PropertyGroup>
            <ItemGroup Condition="'$(_DssHarnessText)' != ''">
              <_DssHarnessFound Include="{EachMatch("$(_DssHarnessText)", NamedInTurn)}" />
            </ItemGroup>
            <PropertyGroup>
              <_DssHarnessNames>@(_DssHarnessFound, ' ')</_DssHarnessNames>
            </PropertyGroup>
            <MSBuild Projects="$(MSBuildThisFileFullPath)" Targets="Each" Properties="Names=$([MSBuild]::Escape($(_DssHarnessNames)));{HeldProperties}"
                     Condition="'$(_DssHarnessNames)' != ''" ContinueOnError="true" />
          </Target>

        </Project>

        """;

    /// <summary>
    /// The steps that say what <c>_DssHarness</c><paramref name="of"/> gives a test application word by word, each of what the
    /// one before left: <c>!</c> where it cannot be told so (<see cref="PlainArguments"/>); else each run of white space one
    /// space, each option that names a file with its value kept, each other value <c>_</c>. The one form of each property a
    /// record says of the arguments it gives, at a build and as the tests start alike.
    /// </summary>
    /// <param name="of">The property the steps set, after <c>_DssHarness</c>.</param>
    private static string WordSteps(string of) => $"""
              <_DssHarness{of} Condition="!$([System.Text.RegularExpressions.Regex]::IsMatch('$(_DssHarness{of})', '$(_DssHarnessPlain)'))">!</_DssHarness{of}>
              <_DssHarness{of} Condition="'$(_DssHarness{of})' != '!'">$([System.Text.RegularExpressions.Regex]::Replace('$(_DssHarness{of})', '\s+', ' ').Trim())</_DssHarness{of}>
              <_DssHarness{of} Condition="'$(_DssHarness{of})' != '!'">$([System.Text.RegularExpressions.Regex]::Replace('$(_DssHarness{of})', '$(_DssHarnessFileValues)', '$1$2=$3'))</_DssHarness{of}>
              <_DssHarness{of} Condition="'$(_DssHarness{of})' != '!'">$([System.Text.RegularExpressions.Regex]::Replace('$(_DssHarness{of})', '$(_DssHarnessJoinedValues)', '$1$2=_'))</_DssHarness{of}>
              <_DssHarness{of} Condition="'$(_DssHarness{of})' != '!'">$([System.Text.RegularExpressions.Regex]::Replace('$(_DssHarness{of})', '$(_DssHarnessValues)', '$1_'))</_DssHarness{of}>
        """;

    /// <summary>
    /// The steps that say, where <c>_DssHarness</c><paramref name="on"/> is <c>true</c>, what the build registers with
    /// Microsoft.Testing.Platform - into <c>_DssHarness</c><paramref name="hooks"/> (<see cref="Said.Hooks"/>) - and the
    /// names of the variables its project gives the application - into <c>_DssHarness</c><paramref name="variables"/>: the
    /// one reading of both, as the build ends and as the tests start alike (<see cref="Applications"/>).
    /// </summary>
    /// <param name="on">The property that says the application is on the platform, after <c>_DssHarness</c>.</param>
    /// <param name="hooks">The property the hooks are said into, after <c>_DssHarness</c>.</param>
    /// <param name="variables">The property the variables are said into, after <c>_DssHarness</c>.</param>
    private static string ApplicationSteps(string on, string hooks, string variables) => $"""
              <_DssHarness{variables} Condition="'$(_DssHarness{on})' == 'true'">@(RuntimeEnvironmentVariable, ' ') @(TestingPlatformEnvironmentVariable, ' ')</_DssHarness{variables}>
              <_DssHarness{hooks} Condition="'$(_DssHarness{on})' == 'true'">{OwnEntryPoint}</_DssHarness{hooks}>
              <_DssHarness{hooks} Condition="'$(_DssHarness{on})' == 'true' and ('$(GenerateSelfRegisteredExtensions)' == 'true' or ('$(GenerateSelfRegisteredExtensions)' == '' and '$(IsTestingPlatformApplication)' == 'true')) and ('$(GenerateTestingPlatformEntryPoint)' == 'true' or ('$(GenerateTestingPlatformEntryPoint)' == '' and '$(IsTestingPlatformApplication)' == 'true') or ('$(XunitTestProject)' == 'true' and '$(XunitAutoGeneratedEntryPoint)' != 'false'))">{GeneratedEntryPoint} @(TestingPlatformBuilderHook->Metadata('TypeFullName'), ' ')</_DssHarness{hooks}>
        """;

    /// <summary>
    /// The steps that say where the record shows a file (<paramref name="file"/>): by its path from the tree's root
    /// (<paramref name="tree"/>) where it is in the tree, as it is where it is below the NuGet package root
    /// (<paramref name="packages"/>), and not at all elsewhere - into <c>_DssHarness</c><paramref name="of"/><c>Shown</c>.
    /// </summary>
    /// <param name="file">The file's whole path, as an MSBuild expression.</param>
    /// <param name="tree">The tree's root, as a directory, as an MSBuild expression.</param>
    /// <param name="packages">The NuGet package root, as a directory, as an MSBuild expression.</param>
    /// <param name="of">What the properties the steps set are named by, after <c>_DssHarness</c>.</param>
    private static string ShownSteps(string file, string tree, string packages, string of) => $"""
              <_DssHarness{of}InTree Condition="'{tree}' != ''">$([MSBuild]::MakeRelative('{tree}', '{file}'))</_DssHarness{of}InTree>
              <_DssHarness{of}InPackages Condition="'{packages}' != ''">$([MSBuild]::MakeRelative('{packages}', '{file}'))</_DssHarness{of}InPackages>
              <_DssHarness{of}Shown Condition="'$(_DssHarness{of}InPackages)' != '' and !$([System.IO.Path]::IsPathRooted('$(_DssHarness{of}InPackages)')) and !$(_DssHarness{of}InPackages.StartsWith('..'))">{file}</_DssHarness{of}Shown>
              <_DssHarness{of}Shown Condition="'$(_DssHarness{of}InTree)' != '' and !$([System.IO.Path]::IsPathRooted('$(_DssHarness{of}InTree)')) and !$(_DssHarness{of}InTree.StartsWith('..'))">$(_DssHarness{of}InTree)</_DssHarness{of}Shown>
        """;

    /// <summary>The file below the marks in which <c>Held</c> writes each file's hash with the file by its digest, a line each.</summary>
    internal const string HashedLines = "hashed";

    /// <summary>The file below the marks in which <c>Held</c> writes where the record shows each file, a line each.</summary>
    internal const string ShownLines = "shown";

    /// <summary>
    /// What the targets file gives <c>Each</c> of the project beside it: where the application starts, the directory the
    /// marks and the lines are written in, and the tree's root and the NuGet package root, whole.
    /// </summary>
    private const string EachGiven =
        "Base=$([MSBuild]::Escape($(_DssHarnessBase)));Marks=$([MSBuild]::Escape($(_DssHarnessMarks)));"
        + "Tree=$([MSBuild]::Escape($(_DssHarnessTree)));Packages=$([MSBuild]::Escape($(_DssHarnessPackages)))";

    /// <summary>What <c>Each</c> and <c>Held</c> give each other, as the targets file gives it them.</summary>
    private const string HeldProperties =
        "Read=$(Read);Base=$([MSBuild]::Escape($(Base)));Marks=$([MSBuild]::Escape($(Marks)));Tree=$([MSBuild]::Escape($(Tree)));Packages=$([MSBuild]::Escape($(Packages)))";

    /// <summary>A word of a list the project beside the targets file is given: what white space parts.</summary>
    private const string AWord = @"\S+";

    /// <summary>
    /// What a test application reads as a response file a word of a file's names in turn, in what it holds read whole:
    /// each word that starts with <c>@</c>, after it, on a line that does not start with <c>#</c> (2.5.1's
    /// <c>ResponseFileHelper</c>, read), escaped as the XML it stands in is.
    /// </summary>
    private const string NamedInTurn = @"(?m)(?&lt;!^\s*#[^\n]*)(?&lt;=(?:^|\s)@)\S+";

    /// <summary>
    /// What a response file a word of the arguments names is: each word that starts with <c>@</c>, after it, escaped as
    /// the XML it stands in is.
    /// </summary>
    private const string ResponseNames = @"(?&lt;=(?:^|\s)@)\S+";

    /// <summary>
    /// The one way the witness splits a text into items: each piece of <paramref name="text"/> that
    /// <paramref name="pattern"/> matches, an item each, kept as it is - every character, a <c>;</c>, a <c>%</c>, a
    /// <c>$(</c>, an <c>@(</c> or a quote among them. MSBuild escapes each element of a list a function returns, and keeps
    /// it so; a text it returns, unescaped to be split, it reads again as an item's include - an <c>@(</c> an item list
    /// (MSB4012), a <c>%XX</c> a character and a <c>;</c> two items (measured with MSBuild 18.0 and 18.12).
    /// </summary>
    /// <param name="text">The text, as an MSBuild expression.</param>
    /// <param name="pattern">The pattern, as an MSBuild expression.</param>
    internal static string EachMatch(string text, string pattern) => $"$([System.Text.RegularExpressions.Regex]::Matches('{text}', '{pattern}'))";

    private const string NoteName = "witness.common.targets";

    /// <summary>
    /// Each variable, read as the property, that names a file of this one's for each project to import, with the variable
    /// that names what it named before, the file's name and what it holds. A property, as <see cref="Targets"/> is: made
    /// the first time it is asked for, never while this class is still being set.
    /// </summary>
    private static (string Variable, string Before, string Name, string Text)[] Hooks =>
    [
        (Imports, ImportsToo, TargetsName, Targets),
        (CommonImports, CommonImportsToo, NoteName, TestTargetsNote),
    ];

    /// <summary>The kinds of project that import <see cref="Imports"/>' file wherever they are built, and so always say so.</summary>
    private static readonly string[] Heard = [".csproj", ".fsproj", ".vbproj"];

    /// <summary>
    /// The file each project imports just before the SDK imports its test targets, which <see cref="CommonImports"/> names:
    /// it notes what VSTestTargets holds then, which is what the SDK imports, as a value set later changes nothing. It
    /// imports what that variable named before, or else the file MSBuild itself has it name, where that is there. Its text
    /// is the same for every leg, and is written again only where it is not this, as the targets file is.
    /// </summary>
    internal const string TestTargetsNote = """
        <Project>

          <!--
            Written by dssharness. It notes which test targets the SDK imports next, for the targets file beside it to
            tell, and does nothing else.
          -->

          <PropertyGroup>
            <_DssHarnessCommonImports>$(DssHarnessCommonImports)</_DssHarnessCommonImports>
            <_DssHarnessCommonImports Condition="'$(_DssHarnessCommonImports)' == ''">$(MSBuildExtensionsPath)\v$(MSBuildToolsVersion)\Custom.After.Microsoft.Common.targets</_DssHarnessCommonImports>
          </PropertyGroup>

          <Import Project="$(_DssHarnessCommonImports)" Condition="Exists('$(_DssHarnessCommonImports)')" />

          <PropertyGroup>
            <_DssHarnessTestTargetsNoted>true</_DssHarnessTestTargetsNoted>
            <_DssHarnessTestTargetsImported>$(VSTestTargets)</_DssHarnessTestTargetsImported>
          </PropertyGroup>

        </Project>
        """;

    /// <summary>
    /// The targets file. Its text is the same for every leg, and is written again only where it is not this: MSBuild takes
    /// each file a project imports for an input of what it compiles. Each project of a solution has the whole list of its
    /// projects, so it is written by those that find it not yet said, and no more: a file of its own each, as several can.
    /// A project is marked made by a directory, which several builds of it can make at once, named by its path in one case:
    /// where two come to one name, a build by the tests of one the leg's build did not make fails as the other's would.
    /// </summary>
    /// <remarks>
    /// Which test targets the SDK imported is told from what <see cref="TestTargetsNote"/> noted; where a project sets
    /// <see cref="CommonImports"/>' property itself, nothing is noted, and VSTestTargets is told by what it holds last.
    /// </remarks>
    private static string TargetsText() => $"""
        <Project>

          <!--
            Written by dssharness. By it MSBuild says which test projects a leg's build made, and which ones dotnet test runs,
            so that the leg's tests are held to its own build. It does nothing in any other build.
          -->

          <Import Project="$(DssHarnessImports)" Condition="'$(DssHarnessImports)' != ''" />

          <PropertyGroup Condition="'$(DssHarnessMade)' != '' and '$(DssHarnessLegsBuilds)' != ''">
            <DefaultItemExcludes>$(DefaultItemExcludes);$(DssHarnessLegsBuilds)</DefaultItemExcludes>
          </PropertyGroup>

          <Target Name="_DssHarnessMade" AfterTargets="Build" DependsOnTargets="_DssHarnessBuilt;_DssHarnessSay"
                  Condition="'$(DssHarnessMade)' != ''" />

          <Target Name="_DssHarnessEntersTests" BeforeTargets="VSTest;InvokeTestingPlatform"
                  Condition="'$(DssHarnessTested)' != '' and ('$(IsTestProject)' == 'true' or ('$(IsTestingPlatformApplication)' == 'true' and '$(TestingPlatformDotnetTestSupport)' == 'true'))">
            <WriteLinesToFile File="$(MSBuildThisFileDirectory)$(DssHarnessTested)/$([System.Guid]::NewGuid()).entered"
                              Lines="project $([MSBuild]::Escape($(MSBuildProjectFullPath)));framework $(TargetFramework)" />
          </Target>

          <Target Name="_DssHarnessTestedByVSTest" BeforeTargets="ShowCallOfVSTestTaskWithParameter;_TestRunStart" DependsOnTargets="_DssHarnessSay"
                  Condition="'$(DssHarnessTested)' != '' and ('$(IsTestProject)' == 'true' or ('$(IsTestingPlatformApplication)' == 'true' and '$(TestingPlatformDotnetTestSupport)' == 'true'))" />

          <Target Name="_DssHarnessTestedByTestingPlatform" AfterTargets="ComputeRunArguments" DependsOnTargets="_DssHarnessRuns;_DssHarnessSay"
                  Condition="'$(DssHarnessTested)' != ''" />

          <PropertyGroup>
            <_DssHarnessProject>$([MSBuild]::StableStringHash($(MSBuildProjectFullPath.ToUpperInvariant())))</_DssHarnessProject>
            <_DssHarnessMadeIn Condition="'$(DssHarnessTested)' != ''">$(MSBuildThisFileDirectory)$(DssHarnessTested.Split('/')[0])/made/</_DssHarnessMadeIn>
          </PropertyGroup>

          <PropertyGroup Condition="'$(DssHarnessTested)' != ''">
            <_DssHarnessHeld>$(StartArguments)</_DssHarnessHeld>
            <StartArguments />
            <_DssHarnessStartArgumentsGiven>$(StartArguments)</_DssHarnessStartArgumentsGiven>
            <StartArguments>$(_DssHarnessHeld)</StartArguments>
            <_DssHarnessHeld>$(RunArguments)</_DssHarnessHeld>
            <RunArguments />
            <_DssHarnessRunArgumentsGiven>$(RunArguments)</_DssHarnessRunArgumentsGiven>
            <RunArguments>$(_DssHarnessHeld)</RunArguments>
            <_DssHarnessHeld>$(TestingPlatformCommandLineArguments)</_DssHarnessHeld>
            <TestingPlatformCommandLineArguments />
            <_DssHarnessPlatformArgumentsGiven>$(TestingPlatformCommandLineArguments)</_DssHarnessPlatformArgumentsGiven>
            <TestingPlatformCommandLineArguments>$(_DssHarnessHeld)</TestingPlatformCommandLineArguments>
            <_DssHarnessHeld>$(VSTestTestCaseFilter)</_DssHarnessHeld>
            <VSTestTestCaseFilter />
            <_DssHarnessFilterGiven>$(VSTestTestCaseFilter)</_DssHarnessFilterGiven>
            <VSTestTestCaseFilter>$(_DssHarnessHeld)</VSTestTestCaseFilter>
            <_DssHarnessHeld>$(VSTestCLIRunSettings)</_DssHarnessHeld>
            <VSTestCLIRunSettings />
            <_DssHarnessSettingsGiven>$(VSTestCLIRunSettings)</_DssHarnessSettingsGiven>
            <VSTestCLIRunSettings>$(_DssHarnessHeld)</VSTestCLIRunSettings>
            <_DssHarnessHeld>$(VSTestSetting)</_DssHarnessHeld>
            <VSTestSetting />
            <_DssHarnessSettingFileGiven>$(VSTestSetting)</_DssHarnessSettingFileGiven>
            <VSTestSetting>$(_DssHarnessHeld)</VSTestSetting>
            <_DssHarnessHeld>$(RunSettingsFilePath)</_DssHarnessHeld>
            <RunSettingsFilePath />
            <_DssHarnessRunSettingsFileGiven>$(RunSettingsFilePath)</_DssHarnessRunSettingsFileGiven>
            <RunSettingsFilePath>$(_DssHarnessHeld)</RunSettingsFilePath>
            <_DssHarnessHeld>$(VSTestConsolePath)</_DssHarnessHeld>
            <VSTestConsolePath />
            <_DssHarnessConsoleGiven>$(VSTestConsolePath)</_DssHarnessConsoleGiven>
            <VSTestConsolePath>$(_DssHarnessHeld)</VSTestConsolePath>
            <_DssHarnessHeld>$(VSTestTaskAssemblyFile)</_DssHarnessHeld>
            <VSTestTaskAssemblyFile />
            <_DssHarnessTaskAssemblyGiven>$(VSTestTaskAssemblyFile)</_DssHarnessTaskAssemblyGiven>
            <VSTestTaskAssemblyFile>$(_DssHarnessHeld)</VSTestTaskAssemblyFile>
            <_DssHarnessHeld>$(VSTestTargets)</_DssHarnessHeld>
            <VSTestTargets />
            <_DssHarnessTestTargetsGiven>$(VSTestTargets)</_DssHarnessTestTargetsGiven>
            <VSTestTargets>$(_DssHarnessHeld)</VSTestTargets>
            <_DssHarnessHeld>$(VSTestListTests)</_DssHarnessHeld>
            <VSTestListTests />
            <_DssHarnessListGiven>$(VSTestListTests)</_DssHarnessListGiven>
            <VSTestListTests>$(_DssHarnessHeld)</VSTestListTests>
            <_DssHarnessHeld>$(TestingPlatformExecutablePath)</_DssHarnessHeld>
            <TestingPlatformExecutablePath />
            <_DssHarnessExecutableGiven>$(TestingPlatformExecutablePath)</_DssHarnessExecutableGiven>
            <TestingPlatformExecutablePath>$(_DssHarnessHeld)</TestingPlatformExecutablePath>
            <_DssHarnessHeld />
          </PropertyGroup>

          <Target Name="_DssHarnessBuildsNothing" BeforeTargets="BeforeBuild;CoreCompile;CoreClean"
                  Condition="'$(DssHarnessTested)' != '' and Exists('$(_DssHarnessMadeIn)$(_DssHarnessProject)')">
            <Error Text="dssharness: dotnet test would build or clean $(MSBuildProjectName) in its leg's own build, where no record knows of what it makes. Its args say so, a response file that MSBuild reads, or a target that runs with the tests, which the leg's build can run instead." />
          </Target>

          <Target Name="_DssHarnessInputs" BeforeTargets="CoreCompile" Condition="'$(DssHarnessMade)' != '' and '$(IntermediateOutputPath)' != ''">
            <PropertyGroup>
              <_DssHarnessInputsFile>$(IntermediateOutputPath)dssharness.inputs.cache</_DssHarnessInputsFile>
              <_DssHarnessAppConfig>$(AppConfigForCompiler)</_DssHarnessAppConfig>
              <_DssHarnessAppConfig Condition="'$(AppConfigForCompiler)' == '' and '$(UseAppConfigForCompiler)' == 'true'">$(AppConfig)</_DssHarnessAppConfig>
            </PropertyGroup>
            <ItemGroup>
              <_DssHarnessInput Include="@(Analyzer);@(AdditionalFiles);@(EditorConfigFiles);$(ResolvedCodeAnalysisRuleSet)" />
              <_DssHarnessInput Include="@(LinkResource);@(EmbeddedDocumentation);@(EmbeddedFiles);@(CompiledLicenseFile)" />
              <_DssHarnessInput Include="$(ApplicationIcon);$(Win32Resource);$(Win32Manifest);$(KeyOriginatorFile);$(SourceLink)" />
              <_DssHarnessInput Include="@(CompileBefore);@(CompileAfter);@(ManifestNonResxWithNoCultureOnDisk)" />
              <_DssHarnessInput Include="$(AssemblyOriginatorKeyFile);$(VersionFile);$(UseSource);$(LoadSource)" />
              <_DssHarnessInput Include="$(DirectoryBuildPropsPath);$(DirectoryBuildTargetsPath);$(DirectoryPackagesPropsPath)" />
              <_DssHarnessInput Include="@(EmbeddedResource)" Condition="'%(EmbeddedResource.WithCulture)' == 'true'" />
              <_DssHarnessInput Include="$(UserRuntimeConfig)" Condition="Exists('$(UserRuntimeConfig)')" />
              <_DssHarnessInput Include="$(CompilerResponseFile);$(_DssHarnessAppConfig)" />
              <CustomAdditionalCompileInputs Include="$(_DssHarnessInputsFile);$(CompilerResponseFile);$(_DssHarnessAppConfig)" />
              <GenerateRuntimeConfigurationFilesInputs Include="$(_DssHarnessInputsFile)" />
            </ItemGroup>
            <WriteLinesToFile File="$(_DssHarnessInputsFile)" Lines="@(_DssHarnessInput->'%(FullPath)')" Overwrite="true" WriteOnlyWhenDifferent="true" />
          </Target>

          <Target Name="_DssHarnessMakes" BeforeTargets="PrepareForBuild" Condition="'$(DssHarnessMade)' != ''">
            <PropertyGroup>
              <_DssHarnessMakesIn>$(MSBuildThisFileDirectory)$(DssHarnessMade)/$([System.Guid]::NewGuid())</_DssHarnessMakesIn>
            </PropertyGroup>
            <ItemGroup>
              <_DssHarnessMaking Include="project $([MSBuild]::Escape($(MSBuildProjectFullPath)))" />
              <_DssHarnessMaking Include="path $([MSBuild]::Escape($(TargetPath)))" />
              <_DssHarnessMaking Include="objects $([MSBuild]::Escape($(IntermediateOutputPath)))" />
            </ItemGroup>
            <WriteLinesToFile File="$(_DssHarnessMakesIn).makes" Lines="@(_DssHarnessMaking)" />
          </Target>

          <Target Name="_DssHarnessRuns">
            <PropertyGroup>
              <_DssHarnessCommand>$(RunCommand)</_DssHarnessCommand>
              <_DssHarnessNamesIt>$(RunArguments.Contains($(TargetPath)))</_DssHarnessNamesIt>
              <_DssHarnessArguments>$(RunArguments)</_DssHarnessArguments>
              <_DssHarnessArguments Condition="'$(TestingPlatformCommandLineArguments)' != ''">$(_DssHarnessArguments.Replace($(TestingPlatformCommandLineArguments), ''))</_DssHarnessArguments>
              <_DssHarnessArguments Condition="'$(StartArguments)' != ''">$(_DssHarnessArguments.Replace($(StartArguments), ''))</_DssHarnessArguments>
              <_DssHarnessArguments Condition="'$(_NetCoreRunArguments)' != ''">$(_DssHarnessArguments.Replace($(_NetCoreRunArguments), ''))</_DssHarnessArguments>
              <_DssHarnessArguments Condition="'$(TargetPath)' != ''">$(_DssHarnessArguments.Replace('&quot;$(TargetPath)&quot;', ''))</_DssHarnessArguments>
            </PropertyGroup>
          </Target>

          <Target Name="_DssHarnessWords">
            <PropertyGroup>
              <_DssHarnessPlain>{PlainArguments}</_DssHarnessPlain>
              <_DssHarnessFileValues>(?i)(^|\s)(--?(?!-)(?:config-file|settings|{KeptValues}))\s+((?!@|--?[^-\s])\S+)</_DssHarnessFileValues>
              <_DssHarnessJoinedValues>(?i)(^|\s)(--?(?!-)(?!(?:config-file|settings|{KeptValues})[=:])[^\s=:]*)[=:]\S*</_DssHarnessJoinedValues>
              <_DssHarnessValues>(^|\s)(?!@|--?[^-\s])\S+</_DssHarnessValues>
              <_DssHarnessFiles>(?i)(?&lt;=(?:^|\s)(?:--?(?!-)(?:config-file|settings)[=:]|@))\S+</_DssHarnessFiles>
            </PropertyGroup>
          </Target>

          <Target Name="_DssHarnessChooses" DependsOnTargets="_DssHarnessWords" Condition="'$(DssHarnessTested)' != ''">
            <ItemGroup>
              <_DssHarnessCliItem Include="$(VSTestCLIRunSettings)" Condition="'$(VSTestCLIRunSettings)' != ''" />
            </ItemGroup>
            <PropertyGroup>
              <_DssHarnessStarted Condition="'$(_DssHarnessCommand)' != ''">true</_DssHarnessStarted>
              <_DssHarnessOnPlatform>$(_DssHarnessStarted)</_DssHarnessOnPlatform>
              <_DssHarnessOnPlatform Condition="'$(IsTestingPlatformApplication)' == 'true' and '$(TestingPlatformDotnetTestSupport)' == 'true'">true</_DssHarnessOnPlatform>
              <_DssHarnessConsole Condition="'$(_DssHarnessOnPlatform)' != 'true' and '$(VSTestConsolePath)' != ''">$([MSBuild]::NormalizePath('$(VSTestConsolePath)'))</_DssHarnessConsole>
              <_DssHarnessOwnConsole>$([MSBuild]::NormalizePath('$(MSBuildExtensionsPath)', 'vstest.console.dll'))</_DssHarnessOwnConsole>
              <_DssHarnessSettingsFile Condition="'$(_DssHarnessOnPlatform)' != 'true'">$([MSBuild]::ValueOrDefault('$(VSTestSetting)', '$(RunSettingsFilePath)'))</_DssHarnessSettingsFile>
              <_DssHarnessSettingsPath Condition="'$(_DssHarnessSettingsFile)' != ''">$([MSBuild]::NormalizePath('$(MSBuildProjectDirectory)', '$(_DssHarnessSettingsFile)'))</_DssHarnessSettingsPath>
              <_DssHarnessConfig Condition="'$(_DssHarnessOnPlatform)' == 'true' and '$(TargetPath)' != ''">$([System.IO.Path]::ChangeExtension('$(TargetPath)', '.testconfig.json'))</_DssHarnessConfig>
        {ApplicationSteps("OnPlatform", "Hooks", "Variables")}
              <_DssHarnessTaskAssembly Condition="'$(_DssHarnessOnPlatform)' != 'true' and '$(VSTestTaskAssemblyFile)' != ''">$([MSBuild]::NormalizePath('$(MSBuildExtensionsPath)', '$(VSTestTaskAssemblyFile)'))</_DssHarnessTaskAssembly>
              <_DssHarnessOwnTaskAssembly>$([MSBuild]::NormalizePath('$(MSBuildExtensionsPath)', 'Microsoft.TestPlatform.Build.dll'))</_DssHarnessOwnTaskAssembly>
              <_DssHarnessTestTargets Condition="'$(_DssHarnessOnPlatform)' != 'true' and '$(_DssHarnessTestTargetsNoted)' == 'true' and '$(_DssHarnessTestTargetsImported)' != ''">$([MSBuild]::NormalizePath('$(_DssHarnessTestTargetsImported)'))</_DssHarnessTestTargets>
              <_DssHarnessTestTargets Condition="'$(_DssHarnessOnPlatform)' != 'true' and '$(_DssHarnessTestTargetsNoted)' != 'true' and '$(VSTestTargets)' != ''">$([MSBuild]::NormalizePath('$(VSTestTargets)'))</_DssHarnessTestTargets>
              <_DssHarnessListsTests Condition="'$(VSTestListTests.Trim())' == 'true' or '$(VSTestListTests.Trim())' == 'on' or '$(VSTestListTests.Trim())' == 'yes' or '$(VSTestListTests.Trim())' == '!false' or '$(VSTestListTests.Trim())' == '!off' or '$(VSTestListTests.Trim())' == '!no'">true</_DssHarnessListsTests>
              <_DssHarnessCliSettings Condition="'$(_DssHarnessOnPlatform)' != 'true'">$([System.Text.RegularExpressions.Regex]::Replace('$(VSTestCLIRunSettings)', '[\r\n]', ';'))</_DssHarnessCliSettings>
        {CommandLineSettingStepsText}
              <_DssHarnessOwnTestTargets>$([MSBuild]::NormalizePath('$(MSBuildExtensionsPath)', 'Microsoft.TestPlatform.targets'))</_DssHarnessOwnTestTargets>
              <_DssHarnessOptions Condition="'$(_DssHarnessOnPlatform)' == 'true'">$(TestingPlatformCommandLineArguments)</_DssHarnessOptions>
        {WordSteps("Options")}
              <_DssHarnessCliOptions Condition="'$(_DssHarnessOnPlatform)' == 'true' and '$(_DssHarnessStarted)' != 'true'">@(_DssHarnessCliItem, ' ')</_DssHarnessCliOptions>
        {WordSteps("CliOptions")}
              <_DssHarnessStarts Condition="'$(_DssHarnessStarted)' == 'true'">$(StartArguments)</_DssHarnessStarts>
        {WordSteps("Starts")}
              <_DssHarnessRunsWith Condition="'$(_DssHarnessStarted)' == 'true'">$(_DssHarnessArguments)</_DssHarnessRunsWith>
        {WordSteps("RunsWith")}
              <_DssHarnessNamedIn>$(_DssHarnessOptions) $(_DssHarnessStarts) $(_DssHarnessRunsWith) $(_DssHarnessCliOptions)</_DssHarnessNamedIn>
              <_DssHarnessBase Condition="'$(_DssHarnessStarted)' == 'true'">$([MSBuild]::NormalizePath('$(MSBuildStartupDirectory)', '$(RunWorkingDirectory)'))</_DssHarnessBase>
              <_DssHarnessBase Condition="'$(_DssHarnessStarted)' != 'true' and '$(_DssHarnessOnPlatform)' == 'true'">$(MSBuildProjectDirectory)</_DssHarnessBase>
              <_DssHarnessXunitAsked>{XunitAsked}</_DssHarnessXunitAsked>
              <_DssHarnessReports />
              <_DssHarnessReports Condition="'$(_DssHarnessStarted)' == 'true' and $([System.Text.RegularExpressions.Regex]::IsMatch('$(TestingPlatformCommandLineArguments)', '$(_DssHarnessXunitAsked)'))">TestingPlatformCommandLineArguments</_DssHarnessReports>
              <_DssHarnessReports Condition="'$(_DssHarnessStarted)' == 'true' and $([System.Text.RegularExpressions.Regex]::IsMatch('$(StartArguments)', '$(_DssHarnessXunitAsked)'))">$(_DssHarnessReports) StartArguments</_DssHarnessReports>
              <_DssHarnessReports Condition="'$(_DssHarnessStarted)' == 'true' and $([System.Text.RegularExpressions.Regex]::IsMatch('$(_DssHarnessArguments)', '$(_DssHarnessXunitAsked)'))">$(_DssHarnessReports) RunArguments</_DssHarnessReports>
              <_DssHarnessReports>$(_DssHarnessReports.Trim())</_DssHarnessReports>
              <_DssHarnessDigests>false</_DssHarnessDigests>
              <_DssHarnessDigests Condition="'$({DigestKey})' != '' and $([MSBuild]::VersionGreaterThanOrEquals('$(MSBuildVersion)', '{DigestsSince}'))">true</_DssHarnessDigests>
              <_DssHarnessCalibration Condition="'$(_DssHarnessDigests)' == 'true'">{ReportDigest.Mark}{ReportDigest.WholeKind}$([MSBuild]::StableStringHash('$({DigestKey}){CalibrationSpelt}', 'Sha256')){ReportDigest.Apart}$([MSBuild]::StableStringHash('$({DigestKey})$([System.String]::Copy('{CalibrationSpelt}').ToUpperInvariant())', 'Sha256'))</_DssHarnessCalibration>
            </PropertyGroup>
            <ItemGroup>
              <_DssHarnessOptionsSaid Remove="@(_DssHarnessOptionsSaid)" />
              <_DssHarnessStartsSaid Remove="@(_DssHarnessStartsSaid)" />
              <_DssHarnessRunsWithSaid Remove="@(_DssHarnessRunsWithSaid)" />
              <_DssHarnessCliOptionsSaid Remove="@(_DssHarnessCliOptionsSaid)" />
            </ItemGroup>
            <MSBuild Projects="$(MSBuildThisFileDirectory){ResponsesName}" Targets="Words" Properties="Words=$([MSBuild]::Escape($(_DssHarnessOptions)));Base=$([MSBuild]::Escape($(_DssHarnessBase)));Digests=$(_DssHarnessDigests)"
                     Condition="'$(_DssHarnessOptions)' != '!' and '$(_DssHarnessOptions)' != ''">
              <Output TaskParameter="TargetOutputs" ItemName="_DssHarnessOptionsSaid" />
            </MSBuild>
            <MSBuild Projects="$(MSBuildThisFileDirectory){ResponsesName}" Targets="Words" Properties="Words=$([MSBuild]::Escape($(_DssHarnessStarts)));Base=$([MSBuild]::Escape($(_DssHarnessBase)));Digests=$(_DssHarnessDigests)"
                     Condition="'$(_DssHarnessStarts)' != '!' and '$(_DssHarnessStarts)' != ''">
              <Output TaskParameter="TargetOutputs" ItemName="_DssHarnessStartsSaid" />
            </MSBuild>
            <MSBuild Projects="$(MSBuildThisFileDirectory){ResponsesName}" Targets="Words" Properties="Words=$([MSBuild]::Escape($(_DssHarnessRunsWith)));Base=$([MSBuild]::Escape($(_DssHarnessBase)));Digests=$(_DssHarnessDigests)"
                     Condition="'$(_DssHarnessRunsWith)' != '!' and '$(_DssHarnessRunsWith)' != ''">
              <Output TaskParameter="TargetOutputs" ItemName="_DssHarnessRunsWithSaid" />
            </MSBuild>
            <MSBuild Projects="$(MSBuildThisFileDirectory){ResponsesName}" Targets="Words" Properties="Words=$([MSBuild]::Escape($(_DssHarnessCliOptions)));Base=$([MSBuild]::Escape($(_DssHarnessBase)));Digests=$(_DssHarnessDigests)"
                     Condition="'$(_DssHarnessCliOptions)' != '!' and '$(_DssHarnessCliOptions)' != ''">
              <Output TaskParameter="TargetOutputs" ItemName="_DssHarnessCliOptionsSaid" />
            </MSBuild>
            <PropertyGroup>
              <_DssHarnessOptions Condition="'$(_DssHarnessOptions)' != '!'">@(_DssHarnessOptionsSaid, ' ')</_DssHarnessOptions>
              <_DssHarnessStarts Condition="'$(_DssHarnessStarts)' != '!'">@(_DssHarnessStartsSaid, ' ')</_DssHarnessStarts>
              <_DssHarnessRunsWith Condition="'$(_DssHarnessRunsWith)' != '!'">@(_DssHarnessRunsWithSaid, ' ')</_DssHarnessRunsWith>
              <_DssHarnessCliOptions Condition="'$(_DssHarnessCliOptions)' != '!'">@(_DssHarnessCliOptionsSaid, ' ')</_DssHarnessCliOptions>
              <_DssHarnessSettingsKind>{ReportDigest.WholeKind}</_DssHarnessSettingsKind>
              <_DssHarnessSettingsKind Condition="$([System.Text.RegularExpressions.Regex]::IsMatch('$(_DssHarnessSettingsPath)', '{LegacySettingsPattern}'))">{ReportDigest.LegacyKind}</_DssHarnessSettingsKind>
              <_DssHarnessSettingsSaid Condition="'$(_DssHarnessSettingsPath)' != ''">_</_DssHarnessSettingsSaid>
              <_DssHarnessSettingsSaid Condition="'$(_DssHarnessSettingsPath)' != '' and '$(_DssHarnessDigests)' == 'true'">{ReportDigest.Mark}$(_DssHarnessSettingsKind)$([MSBuild]::StableStringHash('$({DigestKey})$(_DssHarnessSettingsPath)', 'Sha256')){ReportDigest.Apart}$([MSBuild]::StableStringHash('$({DigestKey})$(_DssHarnessSettingsPath.ToUpperInvariant())', 'Sha256'))</_DssHarnessSettingsSaid>
            </PropertyGroup>
            <ItemGroup>
              <_DssHarnessNamedPart Remove="@(_DssHarnessNamedPart)" />
              <_DssHarnessNamedPart Include="{EachMatch("$(_DssHarnessNamedIn)", "$(_DssHarnessFiles)")}" />
              <_DssHarnessResponsePart Remove="@(_DssHarnessResponsePart)" />
              <_DssHarnessResponsePart Include="{EachMatch("$(_DssHarnessNamedIn)", ResponseNames)}" />
              <_DssHarnessHashedLine Remove="@(_DssHarnessHashedLine)" />
              <_DssHarnessShownLine Remove="@(_DssHarnessShownLine)" />
            </ItemGroup>
            <GetFileHash Files="$([MSBuild]::Escape($(_DssHarnessSettingsPath)))" Condition="'$(_DssHarnessSettingsPath)' != '' and $([System.IO.File]::Exists('$(_DssHarnessSettingsPath)'))" ContinueOnError="true">
              <Output TaskParameter="Hash" PropertyName="_DssHarnessSettingsHash" />
            </GetFileHash>
            <GetFileHash Files="$([MSBuild]::Escape($(_DssHarnessConfig)))" Condition="'$(_DssHarnessConfig)' != '' and $([System.IO.File]::Exists('$(_DssHarnessConfig)'))" ContinueOnError="true">
              <Output TaskParameter="Hash" PropertyName="_DssHarnessConfigHash" />
            </GetFileHash>
            <PropertyGroup>
              <_DssHarnessNamedNames>@(_DssHarnessNamedPart, ' ')</_DssHarnessNamedNames>
              <_DssHarnessResponseNames>@(_DssHarnessResponsePart, ' ')</_DssHarnessResponseNames>
              <_DssHarnessTree Condition="'$({TreeRootIn})' != ''">$([MSBuild]::NormalizeDirectory('$({TreeRootIn})'))</_DssHarnessTree>
              <_DssHarnessPackages Condition="'$(NuGetPackageRoot)' != ''">$([MSBuild]::NormalizeDirectory('$(NuGetPackageRoot)'))</_DssHarnessPackages>
              <_DssHarnessMarks>$(MSBuildThisFileDirectory)$(DssHarnessTested)/$(_DssHarnessProject)-$(TargetFramework).held/</_DssHarnessMarks>
            </PropertyGroup>
            <RemoveDir Directories="$(_DssHarnessMarks)" Condition="'$(_DssHarnessDigests)' == 'true'" ContinueOnError="true" />
            <MakeDir Directories="$(_DssHarnessMarks)" Condition="'$(_DssHarnessDigests)' == 'true'" ContinueOnError="true" />
            <MSBuild Projects="$(MSBuildThisFileDirectory){ResponsesName}" Targets="Each" Properties="Names=$([MSBuild]::Escape($(_DssHarnessResponseNames)));Read=true;{EachGiven}"
                     Condition="'$(_DssHarnessResponseNames)' != '' and '$(_DssHarnessDigests)' == 'true'" ContinueOnError="true" />
            <MSBuild Projects="$(MSBuildThisFileDirectory){ResponsesName}" Targets="Each" Properties="Names=$([MSBuild]::Escape($(_DssHarnessNamedNames)));Read=false;{EachGiven}"
                     Condition="'$(_DssHarnessNamedNames)' != '' and '$(_DssHarnessDigests)' == 'true'" ContinueOnError="true" />
            <ReadLinesFromFile File="$(_DssHarnessMarks){HashedLines}" Condition="'$(_DssHarnessDigests)' == 'true' and Exists('$(_DssHarnessMarks){HashedLines}')" ContinueOnError="true">
              <Output TaskParameter="Lines" ItemName="_DssHarnessHashedLine" />
            </ReadLinesFromFile>
            <ReadLinesFromFile File="$(_DssHarnessMarks){ShownLines}" Condition="'$(_DssHarnessDigests)' == 'true' and Exists('$(_DssHarnessMarks){ShownLines}')" ContinueOnError="true">
              <Output TaskParameter="Lines" ItemName="_DssHarnessShownLine" />
            </ReadLinesFromFile>
            <RemoveDir Directories="$(_DssHarnessMarks)" Condition="'$(_DssHarnessDigests)' == 'true'" ContinueOnError="true" />
            <PropertyGroup Condition="'$(_DssHarnessDigests)' == 'true' and '$(_DssHarnessSettingsHash)' != ''">
        {ShownSteps("$(_DssHarnessSettingsPath)", "$(_DssHarnessTree)", "$(_DssHarnessPackages)", "Settings")}
              <_DssHarnessSettingsLine Condition="'$(_DssHarnessSettingsShown)' != ''">$(_DssHarnessSettingsSaid)=$(_DssHarnessSettingsShown)</_DssHarnessSettingsLine>
            </PropertyGroup>
            <ItemGroup Condition="'$(_DssHarnessSettingsLine)' != ''">
              <_DssHarnessShownLine Include="$([MSBuild]::Escape($(_DssHarnessSettingsLine)))" />
            </ItemGroup>
            <PropertyGroup>
              <_DssHarnessNamedSaid Condition="'$(_DssHarnessDigests)' == 'true'">@(_DssHarnessHashedLine, '|')</_DssHarnessNamedSaid>
              <_DssHarnessShownSaid Condition="'$(_DssHarnessDigests)' == 'true'">@(_DssHarnessShownLine, '|')</_DssHarnessShownSaid>
            </PropertyGroup>
            <ItemGroup Condition="'$(_DssHarnessStarted)' == 'true'">
              <_DssHarnessSets Include="StartArguments"
                               Condition="'$(StartArguments)' != '' and '$(StartArguments)' != '$(_DssHarnessStartArgumentsGiven)' and $(RunArguments.Contains('$(StartArguments)'))" />
              <_DssHarnessSets Include="RunArguments"
                               Condition="'$(_DssHarnessArguments.Trim())' != '' and '$(_DssHarnessRunArgumentsGiven)' == ''" />
            </ItemGroup>
            <ItemGroup Condition="'$(_DssHarnessOnPlatform)' == 'true' and '$(TestingPlatformCommandLineArguments.Trim())' != ''">
              <_DssHarnessSets Include="TestingPlatformCommandLineArguments" Condition="'$(TestingPlatformCommandLineArguments)' != '$(_DssHarnessPlatformArgumentsGiven)'" />
              <_DssHarnessGives Include="TestingPlatformCommandLineArguments" Condition="'$(TestingPlatformCommandLineArguments)' == '$(_DssHarnessPlatformArgumentsGiven)'" />
            </ItemGroup>
            <ItemGroup Condition="'$(_DssHarnessOnPlatform)' != 'true' and '$(VSTestTestCaseFilter)' != ''">
              <_DssHarnessSets Include="VSTestTestCaseFilter" Condition="'$(VSTestTestCaseFilter)' != '$(_DssHarnessFilterGiven)'" />
              <_DssHarnessGives Include="VSTestTestCaseFilter" Condition="'$(VSTestTestCaseFilter)' == '$(_DssHarnessFilterGiven)'" />
            </ItemGroup>
            <ItemGroup Condition="'$(_DssHarnessStarted)' != 'true' and '$(VSTestCLIRunSettings.Trim())' != ''">
              <_DssHarnessSets Include="VSTestCLIRunSettings" Condition="'$(VSTestCLIRunSettings)' != '$(_DssHarnessSettingsGiven)'" />
              <_DssHarnessGives Include="VSTestCLIRunSettings" Condition="'$(VSTestCLIRunSettings)' == '$(_DssHarnessSettingsGiven)'" />
            </ItemGroup>
            <ItemGroup Condition="'$(_DssHarnessOnPlatform)' != 'true' and '$(VSTestSetting)' != ''">
              <_DssHarnessSets Include="VSTestSetting" Condition="'$(VSTestSetting)' != '$(_DssHarnessSettingFileGiven)'" />
              <_DssHarnessGives Include="VSTestSetting" Condition="'$(VSTestSetting)' == '$(_DssHarnessSettingFileGiven)'" />
            </ItemGroup>
            <ItemGroup Condition="'$(_DssHarnessOnPlatform)' != 'true' and '$(VSTestSetting)' == '' and '$(RunSettingsFilePath)' != ''">
              <_DssHarnessSets Include="RunSettingsFilePath" Condition="'$(RunSettingsFilePath)' != '$(_DssHarnessRunSettingsFileGiven)'" />
              <_DssHarnessGives Include="RunSettingsFilePath" Condition="'$(RunSettingsFilePath)' == '$(_DssHarnessRunSettingsFileGiven)'" />
            </ItemGroup>
            <ItemGroup Condition="'$(_DssHarnessConsole)' != '' and '$(_DssHarnessConsole)' != '$(_DssHarnessOwnConsole)'">
              <_DssHarnessSets Include="VSTestConsolePath" Condition="'$(VSTestConsolePath)' != '$(_DssHarnessConsoleGiven)'" />
              <_DssHarnessGives Include="VSTestConsolePath" Condition="'$(VSTestConsolePath)' == '$(_DssHarnessConsoleGiven)'" />
            </ItemGroup>
            <ItemGroup Condition="'$(_DssHarnessTaskAssembly)' != '' and '$(_DssHarnessTaskAssembly)' != '$(_DssHarnessOwnTaskAssembly)'">
              <_DssHarnessSets Include="VSTestTaskAssemblyFile" Condition="'$(VSTestTaskAssemblyFile)' != '$(_DssHarnessTaskAssemblyGiven)'" />
              <_DssHarnessGives Include="VSTestTaskAssemblyFile" Condition="'$(VSTestTaskAssemblyFile)' == '$(_DssHarnessTaskAssemblyGiven)'" />
            </ItemGroup>
            <ItemGroup Condition="'$(_DssHarnessTestTargets)' != '' and '$(_DssHarnessTestTargets)' != '$(_DssHarnessOwnTestTargets)'">
              <_DssHarnessSets Include="VSTestTargets" Condition="'$(VSTestTargets)' != '$(_DssHarnessTestTargetsGiven)'" />
              <_DssHarnessGives Include="VSTestTargets" Condition="'$(VSTestTargets)' == '$(_DssHarnessTestTargetsGiven)'" />
            </ItemGroup>
            <ItemGroup Condition="'$(_DssHarnessOnPlatform)' != 'true' and '$(_DssHarnessListsTests)' == 'true'">
              <_DssHarnessSets Include="VSTestListTests" Condition="'$(VSTestListTests)' != '$(_DssHarnessListGiven)'" />
              <_DssHarnessGives Include="VSTestListTests" Condition="'$(VSTestListTests)' == '$(_DssHarnessListGiven)'" />
            </ItemGroup>
            <ItemGroup Condition="'$(_DssHarnessOnPlatform)' == 'true' and '$(_DssHarnessStarted)' != 'true' and '$(TestingPlatformExecutablePath)' != ''">
              <_DssHarnessSets Include="TestingPlatformExecutablePath" Condition="'$(TestingPlatformExecutablePath)' != '$(_DssHarnessExecutableGiven)'" />
              <_DssHarnessGives Include="TestingPlatformExecutablePath" Condition="'$(TestingPlatformExecutablePath)' == '$(_DssHarnessExecutableGiven)'" />
            </ItemGroup>
          </Target>

          <Target Name="_DssHarnessBuilt" DependsOnTargets="_DssHarnessWords" Condition="'$(DssHarnessMade)' != ''">
            <PropertyGroup>
              <_DssHarnessBuiltOn Condition="'$(IsTestingPlatformApplication)' == 'true'">true</_DssHarnessBuiltOn>
        {ApplicationSteps("BuiltOn", "BuiltHooks", "BuiltVariables")}
              <_DssHarnessBuiltOptions Condition="'$(_DssHarnessBuiltOn)' == 'true'">$(TestingPlatformCommandLineArguments) $(StartArguments)</_DssHarnessBuiltOptions>
        {WordSteps("BuiltOptions")}
              <_DssHarnessBuiltMain>@(MainAssembly->'%(FullPath)')</_DssHarnessBuiltMain>
            </PropertyGroup>
          </Target>

          <Target Name="_DssHarnessSay" DependsOnTargets="_DssHarnessChooses">
            <PropertyGroup>
              <_DssHarnessSetting>@(_DssHarnessSets, ' ')</_DssHarnessSetting>
              <_DssHarnessGiving>@(_DssHarnessGives, ' ')</_DssHarnessGiving>
              <_DssHarnessIn>$(MSBuildThisFileDirectory)$(DssHarnessMade)$(DssHarnessTested)/</_DssHarnessIn>
              <_DssHarnessId>$([System.Guid]::NewGuid())</_DssHarnessId>
              <_DssHarnessTests>false</_DssHarnessTests>
              <_DssHarnessTests Condition="'$(IsTestProject)' == 'true' or '$(IsTestingPlatformApplication)' == 'true'">true</_DssHarnessTests>
              <_DssHarnessLists>false</_DssHarnessLists>
              <_DssHarnessLists Condition="'$(DssHarnessMade)' != '' and '$(CurrentSolutionConfigurationContents)' != '' and !Exists('$(_DssHarnessIn)listed')">true</_DssHarnessLists>
            </PropertyGroup>
            <ItemGroup>
              <_DssHarnessSaid Include="tests $(_DssHarnessTests)" />
              <_DssHarnessSaid Include="framework $(TargetFramework)" />
              <_DssHarnessSaid Include="project $([MSBuild]::Escape($(MSBuildProjectFullPath)))" />
              <_DssHarnessSaid Include="path $([MSBuild]::Escape($(TargetPath)))" />
              <_DssHarnessSaid Include="objects $([MSBuild]::Escape($(IntermediateOutputPath)))" />
              <_DssHarnessSaid Include="command $([MSBuild]::Escape($(_DssHarnessCommand)))" />
              <_DssHarnessSaid Include="names $(_DssHarnessNamesIt)" />
              <_DssHarnessSaid Include="designer $([MSBuild]::Escape($(AppDesignerFolder)))" />
              <_DssHarnessSaid Include="sets $(_DssHarnessSetting)" />
              <_DssHarnessSaid Include="gives $(_DssHarnessGiving)" />
              <_DssHarnessSaid Include="platform $(_DssHarnessOnPlatform)" />
              <_DssHarnessSaid Include="settings $(_DssHarnessSettingsSaid)" />
              <_DssHarnessSaid Include="hash $(_DssHarnessSettingsHash)" />
              <_DssHarnessSaid Include="config $(_DssHarnessConfigHash)" />
              <_DssHarnessSaid Include="variables $([MSBuild]::Escape($(_DssHarnessVariables)))" />
              <_DssHarnessSaid Include="options $([MSBuild]::Escape($(_DssHarnessOptions)))" />
              <_DssHarnessSaid Include="starts $([MSBuild]::Escape($(_DssHarnessStarts)))" />
              <_DssHarnessSaid Include="runs $([MSBuild]::Escape($(_DssHarnessRunsWith)))" />
              <_DssHarnessSaid Include="base $([MSBuild]::Escape($(_DssHarnessBase)))" />
              <_DssHarnessSaid Include="named $([MSBuild]::Escape($(_DssHarnessNamedSaid)))" />
              <_DssHarnessSaid Include="cli $([MSBuild]::Escape($(_DssHarnessCliSettings)$(_DssHarnessCliOptions)))" />
              <_DssHarnessSaid Include="reports $(_DssHarnessReports)" />
              <_DssHarnessSaid Include="start $([MSBuild]::Escape($(RunWorkingDirectory)))" />
              <_DssHarnessSaid Include="calibration $(MSBuildVersion) $(_DssHarnessCalibration)" />
              <_DssHarnessSaid Include="shown $([MSBuild]::Escape($(_DssHarnessShownSaid)))" />
              <_DssHarnessSaid Include="hooks $([MSBuild]::Escape($(_DssHarnessHooks)))" />
              <_DssHarnessSaid Include="{BuiltHooksLine} $([MSBuild]::Escape($(_DssHarnessBuiltHooks)))" />
              <_DssHarnessSaid Include="{BuiltVariablesLine} $([MSBuild]::Escape($(_DssHarnessBuiltVariables)))" />
              <_DssHarnessSaid Include="{BuiltOptionsLine} $([MSBuild]::Escape($(_DssHarnessBuiltOptions)))" />
              <_DssHarnessSaid Include="{BuiltMainLine} $([MSBuild]::Escape($(_DssHarnessBuiltMain)))" />
            </ItemGroup>
            <WriteLinesToFile File="$(_DssHarnessIn)$(_DssHarnessId).xml" Lines="$([MSBuild]::Escape($(CurrentSolutionConfigurationContents)))"
                              Condition="'$(_DssHarnessLists)' == 'true'" />
            <MakeDir Directories="$(_DssHarnessIn)listed" Condition="'$(_DssHarnessLists)' == 'true'" />
            <MakeDir Directories="$(_DssHarnessIn)$(_DssHarnessProject)" Condition="'$(DssHarnessMade)' != ''" />
            <WriteLinesToFile File="$(_DssHarnessIn)$(_DssHarnessId).txt" Lines="@(_DssHarnessSaid)" />
          </Target>

          <Target Name="_DssHarnessReportsAtOnce" AfterTargets="_DssHarnessSay"
                  Condition="'$(DssHarnessTested)' != '' and '$({RefusesReports})' == 'true' and '$(_DssHarnessReports)' != ''">
            <Error Text="dssharness: $(MSBuildProjectName) asks its test application for xUnit v3's own report in its $(_DssHarnessReports.Replace(' ', ' and ')), {DotnetTest.ReportsLost}; dotnet test runs the applications side by side, and the leg's results are read from there. No test was run: {DotnetTest.OneAtATime}." />
          </Target>

        </Project>

        """;

    /// <summary>
    /// The targets file (<see cref="TargetsText"/>), made once, the first time it is asked for: it is made of the tables of
    /// what can leave tests out, which are this class's own, so it is not made while they are still being set.
    /// </summary>
    private static readonly Lazy<string> Written = new(TargetsText);

    /// <summary>The targets file, as <see cref="TargetsText"/> writes it.</summary>
    internal static string Targets => Written.Value;

    /// <summary>The project beside the targets file, as <see cref="ResponsesText"/> writes it.</summary>
    internal static string ResponsesProject => ResponsesText;

    private readonly IFileSystem _fileSystem;
    private readonly string _treeRoot;
    private readonly string _project;
    private readonly string _directory;
    private readonly string _buildDirectory;
    private string? _startedIn;
    private IReadOnlyList<MSBuildResponseFiles.Response>? _read;

    /// <summary>Whether this witness began a build of the project that has not ended yet (<see cref="BeginBuild"/>).</summary>
    private bool _building;

    /// <summary>
    /// What the last build of the project said of each test application it made, by its path, as the harness saved it as that
    /// build ended (<see cref="Saved"/>), read before the first process of the leg's tests started (<see cref="Snapshot"/>):
    /// what <see cref="Applications"/> holds each to, as the tests are the work's own code and can rewrite a record after it
    /// was written. <see langword="null"/> before then.
    /// </summary>
    private IReadOnlyDictionary<string, Said>? _built;

    /// <summary>Why what the build said could not be read before the tests started, where it could not; <see langword="null"/> where it was.</summary>
    private string? _builtUnread;

    /// <summary>The key of this witness's digests (<see cref="DigestKey"/>): random, and in no file.</summary>
    private readonly string _key = RandomNumberGenerator.GetHexString(64, lowercase: true);

    /// <summary>What MSBuild says of one project or solution built in one build directory.</summary>
    /// <param name="fileSystem">Holds what it says, never through a link: a leg's isolated work writes there too.</param>
    /// <param name="treeRoot">The tree the build directory is below, whose own state keeps what its builds said (<see cref="Saved"/>).</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="project">The file built, whole.</param>
    public MSBuildWitness(IFileSystem fileSystem, string treeRoot, string buildDirectory, string project)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(project);

        _fileSystem = fileSystem;
        _treeRoot = treeRoot;
        _buildDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(buildDirectory));
        _project = Path.GetFullPath(project);
        _directory = Path.Combine(buildDirectory, DirectoryName);
    }

    /// <summary>
    /// What the last build of the project says it made, as MSBuild writes it while it builds - what a build that finished
    /// said is read of the copy saved as it ended (<see cref="Saved"/>), never of this, once its tests may have run.
    /// </summary>
    private string Made => Path.Combine(_directory, MadeBelow(_project));

    /// <summary>
    /// The harness's own copy of what the last build of the project that finished here said - each record and list of
    /// <see cref="Made"/>, as it was as that build ended, before any test of it ran (<see cref="EndBuild"/>) - there only
    /// once a build finished, whole or not at all, and gone as the next one begins. Kept in the tree's own state, by the
    /// build directory and the project (<see cref="SavedOf(string, string, string)"/>), which the leg's isolated work cannot write - never in the
    /// build directory, which it can. What every reading of the build's words as its tests run reads, in a run that builds
    /// and in one that does not alike, and after its tests: never <see cref="Made"/>, nor anything else in the build
    /// directory, which the tests, the work's own code, can rewrite after it was written, as an earlier run's could.
    /// </summary>
    private string Saved => SavedOf(_treeRoot, _buildDirectory, _project);

    /// <summary>
    /// Where the harness keeps what the last build of <paramref name="project"/> that finished in
    /// <paramref name="buildDirectory"/> said (<see cref="Saved"/>): in the own state of <paramref name="treeRoot"/>, by the
    /// build directory and the project.
    /// </summary>
    /// <param name="treeRoot">The tree the build directory is below.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="project">The file built.</param>
    internal static string SavedOf(string treeRoot, string buildDirectory, string project)
        => Path.Combine(SavedOf(treeRoot, buildDirectory), Key(Path.GetFullPath(project)));

    /// <summary>
    /// Where the harness keeps what each build in <paramref name="buildDirectory"/> said as it ended, project by project: in
    /// the own state of <paramref name="treeRoot"/> (<see cref="HarnessLayout.BuildsSaidDirectoryRelative"/>), which the
    /// leg's isolated work cannot write, keyed by the build directory - so it goes as that directory is removed
    /// (<see cref="Forget"/>), and with the tree or copy it is in.
    /// </summary>
    /// <param name="treeRoot">The tree the build directory is below.</param>
    /// <param name="buildDirectory">The build directory.</param>
    internal static string SavedOf(string treeRoot, string buildDirectory)
        => Path.Combine(SavesOf(treeRoot), Key(Path.TrimEndingDirectorySeparator(Path.GetFullPath(buildDirectory))));

    /// <summary>The directory of the tree's own state every build directory's saved copies are kept in (<see cref="SavedOf(string, string)"/>).</summary>
    /// <param name="treeRoot">The tree.</param>
    private static string SavesOf(string treeRoot) => Path.Combine(treeRoot, HarnessLayout.BuildsSaidDirectoryRelative);

    /// <summary>
    /// The file that says which project each thing in the build directory was made of, by every build of a file there that
    /// ended since the directory was started - a line for what was made, and one for its project - or that what one made
    /// could not be told, and why (<see cref="MadeUntold"/>). Written by the harness alone, as each build begins and as it
    /// ends, in the tree's own state beside what each build said (<see cref="MakersOf"/>), which the leg's isolated work
    /// cannot write - never in the build directory, which the tests, the work's own code, can rewrite - and gone with it
    /// (<see cref="Forget"/>).
    /// </summary>
    private string Makers => MakersOf(_treeRoot, _buildDirectory);

    /// <summary>Where the harness keeps which project each thing in <paramref name="buildDirectory"/> was made of (<see cref="Makers"/>).</summary>
    /// <param name="treeRoot">The tree the build directory is below.</param>
    /// <param name="buildDirectory">The build directory.</param>
    internal static string MakersOf(string treeRoot, string buildDirectory) => Path.Combine(SavedOf(treeRoot, buildDirectory), MakersName);

    /// <summary>The name of <see cref="Makers"/>, and of what an earlier version of this tool kept in the build directory in its place.</summary>
    private const string MakersName = "makers";

    /// <summary>
    /// The file, beside what the project's builds said (<see cref="Saved"/>), that says a build of it began here and has not
    /// ended, naming it: there from as the build begins (<see cref="BeginBuild"/>) until it ends, whether it finished
    /// (<see cref="EndBuild"/>) or not (<see cref="Ended"/>). One that stays is of a build stopped before it ended - with the
    /// harness that ran it - or building still: what that build made cannot be told (<see cref="Makings"/>).
    /// </summary>
    private string Building => Saved + BuildingExtension;

    /// <summary>The extension of <see cref="Building"/>, after the key of its project.</summary>
    private const string BuildingExtension = ".building";

    /// <summary>The argument that has a build of the project say what it made.</summary>
    public string MadeArgument => $"-p:{MadeIn}={MadeBelow(_project)}";

    /// <summary>The argument that has <c>dotnet test</c> of <paramref name="project"/> say what it runs.</summary>
    /// <param name="project">The file tested, whole.</param>
    /// <param name="phase">The test phase, whose words are its own.</param>
    public static string TestedArgument(string project, string phase) => $"-p:{TestedIn}={TestedBelow(Path.GetFullPath(project), phase)}";

    /// <summary>
    /// Has nothing say what a build made in <paramref name="buildDirectory"/>, whichever project it was of - neither what
    /// MSBuild wrote there nor what the harness kept of it in the tree's own state (<see cref="SavedOf(string, string)"/>): what each build
    /// that finished said, which project each thing was made of (<see cref="MakersOf"/>), and which builds began and have
    /// not ended. The one owner of when they go: for a build that starts from clean, of which a removal that is stopped can
    /// leave only that, and for a directory removed (<see cref="Runs.BuildDirectoryRemoval"/>), whose saved copies would
    /// else outlive it.
    /// </summary>
    /// <param name="fileSystem">Removes it.</param>
    /// <param name="treeRoot">The tree the build directory is below.</param>
    /// <param name="buildDirectory">The build directory.</param>
    public static void Forget(IFileSystem fileSystem, string treeRoot, string buildDirectory)
    {
        UnfollowedFiles.DeleteDirectory(fileSystem, treeRoot, Path.Combine(buildDirectory, DirectoryName));
        UnfollowedFiles.DeleteDirectory(fileSystem, treeRoot, SavedOf(treeRoot, buildDirectory));
    }

    /// <summary>
    /// Readies a build of the project to say what it makes: whatever the build before it said is gone, so one that does not
    /// finish says nothing, and only which project each thing was made of is kept (<see cref="KeepMakers"/>); and the build
    /// is said to have begun (<see cref="Building"/>) until it ends.
    /// </summary>
    public void BeginBuild()
    {
        Ignored(_fileSystem, _treeRoot);
        KeepMakers();
        UnfollowedFiles.DeleteDirectory(_fileSystem, _treeRoot, Saved);
        UnfollowedFiles.Write(_fileSystem, _treeRoot, Building, stream => stream.Write(Encoding.UTF8.GetBytes(_project)));
        _building = true;
        Ready(Made);
    }

    /// <summary>Whether a project of the build that began has said what it makes, so MSBuild builds, whatever dotnet said.</summary>
    /// <exception cref="IOException">It could not be looked for.</exception>
    public bool Making() => FilesIn(Made, MakesExtension).Concat(FilesIn(Made, ".txt")).Any();

    /// <summary>
    /// Says that the build of the project ended without finishing. One that failed ended itself, so what it said is what it
    /// made up to then: which project each thing was made of, as it said it before any test ran, is kept with every earlier
    /// build's (<see cref="Makers"/>), and nothing else of it is saved. One that was cut can have left a file half written,
    /// newer than all it is made of, which MSBuild then takes as made: it stays one that began and did not end
    /// (<see cref="Building"/>), so the next build starts from clean (<see cref="WhyUntold"/>). So it is however early it was
    /// cut, once dotnet was started: a project's own target can write before any of the harness's runs, and one cut as it
    /// restored, which made nothing, cannot be told from that. Nothing where this witness began no build, or the one it
    /// began ended already (<see cref="EndBuild"/>).
    /// </summary>
    /// <param name="cut">Whether it, or a process that built a part of it, was stopped or killed, or ran out of room, rather than ended itself.</param>
    /// <exception cref="IOException">What it made could not be kept.</exception>
    public void Ended(bool cut = false)
    {
        if (!_building)
        {
            return;
        }

        if (cut)
        {
            _building = false;
            return;
        }

        Fold(Made, finished: false);
        UnfollowedFiles.Delete(_fileSystem, _treeRoot, Building);
        _building = false;
    }

    /// <summary>
    /// Says that the build of the project finished, so that what it said is all of what it made: saves each record and list
    /// it wrote, as they are now, before any test of it ran (<see cref="Saved"/>) - written beside it, then put in its place,
    /// so what is saved is all of it or nothing. What cannot be read of it is saved as why, which every reading of what it
    /// saved then says (<see cref="ReadSaved"/>).
    /// </summary>
    /// <exception cref="IOException">What is saved could not be written.</exception>
    public void EndBuild()
    {
        var saving = Saved + ".saving";
        IReadOnlyList<(string Name, byte[] Bytes)> said;
        string? unread = null;

        // The record being read, so that one that cannot be read is named.
        var record = Made;

        try
        {
            said = [.. FilesIn(Made, ".txt").Concat(FilesIn(Made, ".xml")).Concat(FilesIn(Made, MakesExtension)).Select(file => (Path.GetFileName(file), BytesOf(record = file)))];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            said = [];
            unread = ex.Message;
        }

        Ignored(_fileSystem, _treeRoot);
        UnfollowedFiles.DeleteDirectory(_fileSystem, _treeRoot, saving);
        UnfollowedFiles.CreateDirectory(_fileSystem, _treeRoot, saving);

        foreach (var (name, bytes) in unread is null ? said : [(UnreadName, Encoding.UTF8.GetBytes(unread))])
        {
            UnfollowedFiles.Write(_fileSystem, _treeRoot, Path.Combine(saving, name), stream => stream.Write(bytes));
        }

        UnfollowedFiles.DeleteDirectory(_fileSystem, _treeRoot, Saved);
        UnfollowedFiles.Move(_fileSystem, _treeRoot, saving, Saved, replace: false);

        // Which project each thing it made was made of, as what was saved says it, kept with every earlier build's; where what
        // it said could not be read, that it cannot be told, naming the record, and why.
        if (unread is null)
        {
            Fold(Saved, finished: true);
        }
        else
        {
            Keep(MadeUntold.Kept(MadeUntold.Unread(record, unread)));
        }

        UnfollowedFiles.Delete(_fileSystem, _treeRoot, Building);
        _building = false;
    }

    /// <summary>
    /// Has the tree's own state of what its builds said keep itself out of git, whatever the tree's .gitignore says, as the
    /// runs' records do.
    /// </summary>
    /// <param name="fileSystem">Writes it.</param>
    /// <param name="treeRoot">The tree.</param>
    internal static void Ignored(IFileSystem fileSystem, string treeRoot)
    {
        var ignore = Path.Combine(SavesOf(treeRoot), ".gitignore");

        if (!fileSystem.FileExists(ignore))
        {
            UnfollowedFiles.Write(fileSystem, treeRoot, ignore, stream => stream.Write(Encoding.UTF8.GetBytes(HarnessLayout.SelfIgnoreRule)));
        }
    }

    /// <summary>The extension of what a project says it makes as its build begins, before it makes anything.</summary>
    private const string MakesExtension = ".makes";

    /// <summary>What the build that finished said could not be read as it ended, in what is saved of it (<see cref="Saved"/>): why.</summary>
    private const string UnreadName = "unread";

    /// <summary>
    /// What the last build of the project that finished here said, as the harness saved it as that build ended
    /// (<see cref="Saved"/>): the one reading of it as its tests run.
    /// </summary>
    /// <exception cref="IOException">What it said could not be read as it ended, saying why; or what was saved cannot be read.</exception>
    private IReadOnlyList<Said> ReadSaved()
    {
        var unread = Path.Combine(Saved, UnreadName);

        return _fileSystem.IsFileOrUnlooked(unread) ? throw new IOException(TextOf(unread)) : Read(Saved);
    }

    /// <summary>Readies <c>dotnet test</c> of the project to say what it runs: whatever an earlier run of the phase said is gone.</summary>
    /// <param name="phase">The test phase.</param>
    public void BeginTests(string phase)
    {
        var record = TestedBelow(_project, phase);

        Ready(Path.Combine(_directory, record));

        lock (_gate)
        {
            Snapshot();
            _readied.Add(record);
        }
    }

    /// <summary>
    /// Reads what the last build of the project said of each test application it made - what it registers, the variables and
    /// the arguments its project gives it (<see cref="Said.Built"/>) - once, before the first process of the leg's tests starts,
    /// of the copy the harness saved as that build ended (<see cref="Saved"/>), never of what MSBuild wrote, which an earlier
    /// run's tests can have rewritten: where none was saved, as where no build finished or the one that did was an older
    /// harness's, or it cannot be read, nothing is held, and why. Under <see cref="_gate"/>.
    /// </summary>
    private void Snapshot()
    {
        if (_built is not null)
        {
            return;
        }

        var built = new Dictionary<string, Said>(PathCase.In(_fileSystem, _buildDirectory));

        try
        {
            if (_fileSystem.IsDirectoryOrUnlooked(Saved))
            {
                foreach (var said in ReadSaved().Where(said => said.Tests && said.Path.Length > 0))
                {
                    built.TryAdd(said.Path, said);
                }
            }
            else
            {
                _builtUnread = "no build of its project that finished here had what it said saved as it ended";
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            built.Clear();
            _builtUnread = $"what its build said could not be read: {ex.Message.TrimEnd('.')}";
        }

        _built = built;
    }

    /// <summary>
    /// Reads, before the process is started, every response file MSBuild will read for <paramref name="arguments"/> started in
    /// <paramref name="startedIn"/> (<see cref="MSBuildResponseFiles.Files"/>): what each held then is what <see cref="Unproved(string, IReadOnlyList{string}, IReadOnlyDictionary{string, string?})"/>
    /// judges, for the tests are the work's own code and can rewrite them. Once for each process of a leg, before it starts;
    /// where it was not, a response file that is there afterwards proves nothing.
    /// </summary>
    /// <param name="arguments">What the process is started with: an argument that starts with <c>@</c>, before any <c>--</c>, names a response file.</param>
    /// <param name="startedIn">The directory it is started in, whole: where each file a response file or the arguments name is looked for.</param>
    /// <param name="environment">The variables it is started with, over this process's own, for each <c>%NAME%</c> a response file says.</param>
    public void Reading(IReadOnlyList<string> arguments, string startedIn, IReadOnlyDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentException.ThrowIfNullOrWhiteSpace(startedIn);
        ArgumentNullException.ThrowIfNull(environment);

        var read = MSBuildResponseFiles.Files(_fileSystem, _project, startedIn, arguments, MSBuildResponseFiles.Variable(ProcessRunner.Sees(environment).AsReadOnly()));

        lock (_gate)
        {
            _startedIn = startedIn;
            _read = read;

            // And in the record its arguments were begun as (BeginTests), for the leg's processes each with a record of its own.
            Readied(arguments, startedIn, read);
        }
    }

    /// <summary>
    /// <paramref name="environment"/> with what has MSBuild import the targets file, and the note of the test targets the
    /// SDK imports (<see cref="TestTargetsNote"/>): each beside what the variable that names it named before, unless that
    /// was another leg's file of this one, whose words are none of this build's.
    /// </summary>
    /// <param name="environment">The environment a process starts with, over this one's own.</param>
    /// <param name="legsBuilds">Every directory a leg of the tree is built in, for a build to leave out; none for tests, which compile nothing.</param>
    /// <param name="atOnce">
    /// How a process of the leg's tests meets a project that asks for xUnit v3's own report where nothing read it before it
    /// started (<see cref="DotnetTest.ReportsAtOnceOf"/>): where it is refused, the targets file is told to refuse it
    /// (<see cref="RefusesReports"/>); otherwise it is told nothing, and a variable the process would see that tells it so is
    /// removed. None for a build.
    /// </param>
    /// <returns>
    /// The environment with each of these, the harness's own, set over it as its last layer (<see cref="PhaseEnvironment.WithOwn"/>):
    /// spelt as the targets file reads it, over one the environment holds in another case.
    /// </returns>
    public IReadOnlyDictionary<string, string?> Saying(IReadOnlyDictionary<string, string?> environment, IEnumerable<string> legsBuilds, ReportsAtOnce? atOnce = null)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(legsBuilds);

        var sees = ProcessRunner.Sees(environment);
        var own = new List<KeyValuePair<string, string?>>();

        foreach (var hook in Hooks)
        {
            // In any case, as MSBuild reads a variable as a property.
            var named = sees.FirstOrDefault(pair => EnvironmentVariables.ConfiguredNames.Equals(pair.Key, hook.Variable)).Value;

            if (named is { Length: > 0 } && !IsTargets(named, hook.Name))
            {
                own.Add(new(hook.Before, named));
            }

            own.Add(new(hook.Variable, Path.Combine(_directory, hook.Name)));
        }

        // Each directory whole, by its full path, as a leg's holds nothing of the repository's own. A path with a wildcard
        // within it leaves nothing out of what a project takes by itself.
        if (string.Join(';', legsBuilds.Select(directory => Path.Combine(directory, "**"))) is { Length: > 0 } builds)
        {
            own.Add(new(LegsBuilds, builds));
        }

        // The key the targets file makes its digests with: this witness's, over any a process would inherit; and the tree a
        // file it names is shown by its path in.
        own.Add(new(DigestKey, _key));
        own.Add(new(TreeRootIn, Path.GetFullPath(_treeRoot)));

        if (atOnce == ReportsAtOnce.Refused)
        {
            own.Add(new(RefusesReports, "true"));
        }
        else if (sees.Any(pair => EnvironmentVariables.ConfiguredNames.Equals(pair.Key, RefusesReports) && pair.Value is not null))
        {
            own.Add(new(RefusesReports, null));
        }

        return PhaseEnvironment.WithOwn(environment, [.. own]);
    }

    /// <summary>
    /// Why what the last build of the project made is not its leg's alone, as a sentence that follows another: some of it is
    /// outside the build directory; two of its projects make one thing, or an earlier build made one of it of another
    /// project; or that cannot be read. <see langword="null"/> where all of it is the leg's.
    /// </summary>
    public string? NotKept() => Why(NotKept);

    /// <summary>
    /// Why the next build there is to start from clean, whichever project it is of: one of the things the last build of this
    /// one made was made of another project too, by an earlier build or by one that only began in it; or that cannot be
    /// read. <see langword="null"/> where none was.
    /// </summary>
    public string? MadeOfAnother() => Why(Shared);

    /// <summary>
    /// The test applications the last build of the project made, whole, each once, in the order paths compare in, as MSBuild
    /// said each project's that holds tests as its build ended: what each of them reads beside it is read as its tests are
    /// started (<see cref="Testing.DotnetTest.Asked"/>). None where no build that finished here says what it made, or what
    /// it said cannot be read - which the tests' own judgement then says (<see cref="Unproved(string, IReadOnlyList{string}, IReadOnlyDictionary{string, string?})"/>).
    /// </summary>
    public IReadOnlyList<string> TestApplications()
    {
        var paths = PathCase.In(_fileSystem, _buildDirectory);

        try
        {
            return _fileSystem.IsDirectoryOrUnlooked(Saved) ? [.. PathsOf(ReadSaved().Where(said => said.Tests), paths).Order(paths)] : [];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return [];
        }
    }

    /// <summary>
    /// What the last build of the project that finished here made: the assembly each of its projects' builds put in place,
    /// for each framework, as the SDK said it (<see cref="Said.Main"/>) - read of what the build itself says as it runs, so no
    /// project is evaluated again for it. Not told where MSBuild said nothing, none of them made one, or it cannot be read.
    /// </summary>
    public BuildMakes Makes()
    {
        var paths = PathCase.In(_fileSystem, _buildDirectory);

        try
        {
            var said = _fileSystem.IsDirectoryOrUnlooked(Saved) ? ReadSaved() : [];
            List<string> files = [.. said.Select(one => one.Main).OfType<string>().Distinct(paths).Order(paths)];

            return files.Count > 0 ? new BuildMakes(files, null, "MSBuild")
                : BuildMakes.Untold(said.Count == 0 ? "MSBuild said nothing of what it makes" : "no project of it put an assembly in place, by what MSBuild says of each");
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return BuildMakes.Untold($"what MSBuild said of its build could not be read: {ex.Message.TrimEnd('.')}");
        }
    }

    private string? Why(Func<IReadOnlyList<Said>, IReadOnlyList<(string Place, string Project)>, StringComparer, string?> rule)
    {
        try
        {
            return rule(Read(Made), Makings(), PathCase.In(_fileSystem, _buildDirectory));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return Unread(ex);
        }
    }

    /// <summary>
    /// The directory every test application the last build of the project made starts in where <c>dotnet test</c> starts it
    /// from <paramref name="startedIn"/>, as MSBuild said each project's that holds tests as its build ended: its
    /// RunWorkingDirectory - which the SDK makes whole from the project's directory as it reads the project - or, where it
    /// names none, <paramref name="startedIn"/>. A response file an application is handed is read from there, as the
    /// application reads it. <see langword="null"/> where they start in more directories than one, a project's record does
    /// not say it - one an older harness wrote - or none can be read: what such a file holds is then not known.
    /// </summary>
    /// <param name="startedIn">Where <c>dotnet test</c> starts, whole.</param>
    public string? ApplicationsStart(string startedIn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startedIn);

        var paths = PathCase.In(_fileSystem, _buildDirectory);

        try
        {
            if (!_fileSystem.IsDirectoryOrUnlooked(Saved))
            {
                return null;
            }

            var starts = ReadSaved().Where(said => said.Tests).Select(said => StartOf(said, startedIn)).ToList();

            return starts.Count > 0 && starts.All(start => start is not null) && starts.Distinct(paths).Count() == 1 ? starts[0] : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Each test application the process of the leg's tests in <paramref name="phase"/> started, by its path, whole, with what
    /// MSBuild said of it that bears on how a session of it can end beside its tests: the record that process wrote, which
    /// only a process of the tests writes, names those it was about to start; what each registers and the variables its project
    /// gives it are what the last build of the project said, as it was read before the tests started (<see cref="Snapshot"/>) -
    /// the tests are the work's own code, and can rewrite a record after it was written - and that process's record must say
    /// the same of them (<see cref="Testing.Shards.BuiltApplication.Differs"/>): what its build registers with
    /// Microsoft.Testing.Platform - each <c>TestingPlatformBuilderHook</c> item's type, where the entry point the platform's
    /// MSBuild package generates registers them and nothing else, that package there as its own hook among them says it
    /// (<see cref="Testing.Shards.TestingPlatformShards.MSBuildHook"/>); none read where its project's own entry point
    /// registers what its code says, or the package is not there to generate one - the names of the variables its project
    /// gives it, and the options its project gives it on its command line, by their names: those its build said and those
    /// that process's record says alike, for <c>dotnet test</c>'s own command line may give more, and RunArguments is made
    /// only as the tests start; none read where they cannot be told option by option, or they name a file whose arguments or
    /// configuration it reads, which is not read here. <see langword="null"/> for one whose record does not say what it
    /// registers - one an older harness wrote, one not on the platform - and none at all where no process of the phase said
    /// anything, or what MSBuild said cannot be read.
    /// </summary>
    /// <param name="phase">The process's phase, as its record is named for it (<see cref="TestedArgument"/>).</param>
    public IReadOnlyDictionary<string, Testing.Shards.BuiltApplication?>? Applications(string phase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phase);

        var paths = PathCase.In(_fileSystem, _buildDirectory);
        var applications = new Dictionary<string, Testing.Shards.BuiltApplication?>(paths);
        IReadOnlyDictionary<string, Said>? snapshot;
        string? unread;

        lock (_gate)
        {
            (snapshot, unread) = (_built, _builtUnread);
        }

        try
        {
            var record = Path.Combine(_directory, TestedBelow(_project, phase));

            if (!_fileSystem.IsDirectoryOrUnlooked(record))
            {
                return null;
            }

            foreach (var said in Read(record).Where(said => said.Tests && said.Path.Length > 0))
            {
                if (said.Hooks?.Split(' ', StringSplitOptions.RemoveEmptyEntries) is not [var entry, .. var hooks])
                {
                    applications.TryAdd(said.Path, null);
                    continue;
                }

                // What its build said before the tests started, which its tests' record must say the same of.
                Said? built = null;
                var differs = snapshot is null ? "was not read of its build before its tests started"
                    : !snapshot.TryGetValue(said.Path, out built) ? $"cannot be held to what its build said, for {unread ?? "its build said nothing of it"}"
                    : built.Built is not { } before || before.Hooks != said.Hooks || !before.Variables.SequenceEqual(said.Variables, StringComparer.Ordinal)
                        ? "is not what its build said of it before its tests started, and its tests may have written it"
                    : null;

                if (differs is not null || built?.Built is not { } held)
                {
                    applications.TryAdd(said.Path, new Testing.Shards.BuiltApplication(null, [], null) { Differs = differs });
                    continue;
                }

                var given = new[] { held.Options, said.Options, said.Starting, said.Runs }.SelectMany(text => text.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
                IReadOnlyList<string>? options = given.Any(word => word == Untellable || word.StartsWith('@') || DotnetTest.IsOption(word, TestingPlatformConfiguration.Option.TrimStart('-')))
                    ? null
                    : [.. given.Where(word => DotnetTest.OptionName(word) is not null)];

                var generated = entry == GeneratedEntryPoint && hooks.Contains(Testing.Shards.TestingPlatformShards.MSBuildHook, StringComparer.Ordinal);

                applications.TryAdd(said.Path, new Testing.Shards.BuiltApplication(generated ? hooks : null, held.Variables, options));
            }

            return applications;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>The line a record says what its build registers with Microsoft.Testing.Platform on, as the build ends (<see cref="Said.Built"/>).</summary>
    private const string BuiltHooksLine = "built-hooks";

    /// <summary>The line a record says the names of the variables its project gives its test application on, as the build ends.</summary>
    private const string BuiltVariablesLine = "built-variables";

    /// <summary>The line a record says the arguments its project gives its test application on, as the build ends, as <see cref="WordSteps"/> says them.</summary>
    private const string BuiltOptionsLine = "built-options";

    /// <summary>The line a record says the assembly its build put in place on (<see cref="Said.Main"/>): its last, which an older harness's record lacks.</summary>
    private const string BuiltMainLine = "built-main";

    /// <summary>What a record says of the arguments a property gives a test application where they cannot be told option by option (<see cref="PlainArguments"/>).</summary>
    private const string Untellable = "!";

    /// <summary>What a record says of a test application whose project's own entry point registers what its code says with Microsoft.Testing.Platform.</summary>
    private const string OwnEntryPoint = "own";

    /// <summary>What a record says before the types its build registers with Microsoft.Testing.Platform, where the entry point its build generates registers them and nothing else.</summary>
    private const string GeneratedEntryPoint = "generated";

    /// <summary>
    /// Where each test application the last build of the project made starts where <c>dotnet test</c> starts it from
    /// <paramref name="startedIn"/>, by its path, whole - as <see cref="ApplicationsStart"/> reads each project's record -
    /// so one whose project names a directory of its own is started there wherever the others start. <see langword="null"/>
    /// where a project's record does not say it, or none can be read.
    /// </summary>
    /// <param name="startedIn">Where <c>dotnet test</c> starts, whole.</param>
    public IReadOnlyDictionary<string, string>? ApplicationStarts(string startedIn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startedIn);

        try
        {
            if (!_fileSystem.IsDirectoryOrUnlooked(Saved))
            {
                return null;
            }

            var starts = new Dictionary<string, string>(PathCase.In(_fileSystem, _buildDirectory));

            foreach (var said in ReadSaved().Where(said => said.Tests && said.Path.Length > 0))
            {
                if (StartOf(said, startedIn) is not { } start)
                {
                    return null;
                }

                starts.TryAdd(said.Path, start);
            }

            return starts;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Where <c>dotnet test</c> started from <paramref name="startedIn"/> starts the test application <paramref name="said"/>
    /// says: its RunWorkingDirectory, whole, or <paramref name="startedIn"/> where it names none; <see langword="null"/> where
    /// the record does not say, as one an older harness wrote does not.
    /// </summary>
    private static string? StartOf(Said said, string startedIn)
        => said.Start is { } start ? start.Length > 0 ? start : startedIn : null;

    /// <summary>
    /// Each test application the leg's tests started somewhere other than where the last build of the project said it
    /// starts - which is where what it is handed was read from before it started (<see cref="ApplicationsStart"/>,
    /// <see cref="ApplicationStarts"/>) - by its path, with where the run's own record says it started, by the one rule both
    /// are read by (<see cref="StartOf"/>), or <see langword="null"/> where that record does not say: a property only the
    /// tests are given, or a target as they start, can move it. Of each record of the leg's tests readied this run, and so
    /// never an earlier run's (<see cref="_readied"/>), as <c>dotnet test</c> started from <paramref name="startedIn"/>
    /// starts them. None where each started where the build said, where the build
    /// said nothing of it - which is read as where they start not being known (<see cref="DotnetTest.Unplaced"/>) - or where
    /// what MSBuild said cannot be read, which what the leg's tests are judged by says (<see cref="Unproved(string, IReadOnlyList{string}, IReadOnlyDictionary{string, string?}, IReadOnlyList{string}, bool)"/>).
    /// </summary>
    /// <param name="startedIn">Where <c>dotnet test</c> started, whole.</param>
    public IReadOnlyList<(string Application, string? Ran)> StartedElsewhere(string startedIn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startedIn);

        List<string> records;

        lock (_gate)
        {
            records = [.. _readied.Order(StringComparer.Ordinal)];
        }

        var paths = PathCase.In(_fileSystem, _buildDirectory);
        var elsewhere = new List<(string, string?)>();

        try
        {
            if (records.Count == 0 || !_fileSystem.IsDirectoryOrUnlooked(Saved))
            {
                return [];
            }

            // Where the build said each starts, which what it is handed was read from.
            var judged = new Dictionary<string, string>(paths);

            foreach (var said in ReadSaved().Where(said => said.Tests && said.Path.Length > 0))
            {
                if (StartOf(said, startedIn) is { } start)
                {
                    judged.TryAdd(said.Path, start);
                }
            }

            var told = new HashSet<string>(paths);

            foreach (var said in records.SelectMany(record => Read(Path.Combine(_directory, record))).Where(said => said.Tests && said.Path.Length > 0))
            {
                var ran = StartOf(said, startedIn);

                if (judged.TryGetValue(said.Path, out var start)
                    && (ran is null || !paths.Equals(Path.TrimEndingDirectorySeparator(ran), Path.TrimEndingDirectorySeparator(start)))
                    && told.Add(said.Path))
                {
                    elsewhere.Add((said.Path, ran));
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is XmlException)
        {
            return [];
        }

        return elsewhere;
    }

    /// <summary>
    /// Why what <c>dotnet test</c> ran in <paramref name="phase"/> proves nothing of what the last build of the project made
    /// - it ran something else, or not all of it, or nothing says either, or what that build made is not the leg's alone -
    /// as a sentence that follows another; or <see langword="null"/> where it ran every test project that build made and
    /// nothing else. One run of the leg's tests, judged by its record only where this run readied it
    /// (<see cref="BeginTests(string)"/>, or the first process that named it); where nothing did, the record is readied as it
    /// is read, so an earlier run's words are never taken for this one's. The leg's processes each with a record of its own
    /// are <see cref="Unproved(string, IReadOnlyList{string}, IReadOnlyDictionary{string, string?}, IReadOnlyList{string}, bool)"/>.
    /// </summary>
    /// <param name="phase">The test phase.</param>
    /// <param name="arguments">What <c>dotnet test</c> was started with, whose <c>--framework</c> leaves the rest out.</param>
    /// <param name="environment">
    /// The environment <c>dotnet test</c> was started with, over this process's own, before the variable that names the
    /// targets file joined it: a variable there can leave tests out too.
    /// </param>
    public string? Unproved(string phase, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phase);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(environment);

        var record = TestedBelow(_project, phase);

        // Where nothing readied the run's record - no process named a record of this project's, and BeginTests(string) was
        // not called - whatever an earlier run left in it is gone now, before it is read: this run is never judged on another's words.
        lock (_gate)
        {
            if (!_readied.Contains(record))
            {
                Ready(Path.Combine(_directory, record));
                _readied.Add(record);
            }
        }

        return Unproved([new Started(record, [new Begun(arguments, _startedIn, _read)])], arguments, environment, new HashSet<string>(StringComparer.Ordinal), everyShardRan: true);
    }

    private static string Unread(Exception why) => $"what MSBuild said of its build and its tests could not be read: {why.Message.TrimEnd('.')}";

    /// <summary>
    /// Why what <paramref name="made"/> says was made is not the leg's alone. What is outside its directory stays where a
    /// build starts from clean, and is what any leg's build last made; and of two projects, or two frameworks of one, that
    /// make one thing, the one built last is there for both. A project can be built for one framework more than once.
    /// </summary>
    private string? NotKept(IReadOnlyList<Said> made, IReadOnlyList<(string Place, string Project)> makings, StringComparer paths)
    {
        var places = Places(made).ToList();
        var outside = places.Select(one => one.Place)
            .Where(place => !SpeltPath.Holds(_buildDirectory, place, PathCase.ComparisonOf(paths)))
            .Distinct(paths)
            .Order(paths)
            .ToList();

        if (outside.Count > 0)
        {
            return $"its build makes {Names.All(outside)} outside the leg's build directory, where one from clean leaves what "
                + "it finds, and any other build can make it again: whatever sets OutputPath, BaseOutputPath, OutDir, "
                + "IntermediateOutputPath or BaseIntermediateOutputPath is to set it only where $(ArtifactsPath) is empty";
        }

        return places
            .GroupBy(one => one.Place, one => one.By.Maker, paths)
            .OrderBy(place => place.Key, paths)
            .Select(place => (Place: place.Key, Makers: place.Distinct(paths).Order(paths).ToList()))
            .Where(place => place.Makers.Count > 1)
            .Select(place => $"its build makes '{place.Place}' more than once, for {Names.All(place.Makers)}, so what is there "
                + "is whichever was built last: projects whose files have one name are to be renamed, or given an "
                + "ArtifactsProjectName each, and a path that leaves out the framework is to hold it")
            .FirstOrDefault()
            ?? (Shared(made, makings, paths) is { } another
                ? another + "; the next build starts from clean, and where more than one of them is still built, all but one "
                    + "are to be renamed, or given an ArtifactsProjectName each"
                : null);
    }

    /// <summary>
    /// Which thing that <paramref name="made"/> says was made <paramref name="makings"/> say was made of another project too,
    /// the first by name, as a sentence says it; <see langword="null"/> where none was. MSBuild asks of what a project makes
    /// only whether it is newer than what that is made from, and not which project's it is: of two whose files have one
    /// name, the second took what the first's resources and sources came to.
    /// </summary>
    private static string? Shared(
        IReadOnlyList<Said> made,
        IReadOnlyList<(string Place, string Project)> makings,
        StringComparer paths)
    {
        var own = Places(made).ToLookup(one => one.Place, one => one.By.Project, paths);
        var shared = makings
            .Where(one => own.Contains(one.Place) && !own[one.Place].Contains(one.Project, paths))
            .GroupBy(one => one.Place, one => one.Project, paths)
            .OrderBy(place => place.Key, paths)
            .FirstOrDefault();

        return shared is null
            ? null
            : $"one thing made of more than one project: '{shared.Key}' was made of "
                + $"{Names.All([.. own[shared.Key].Concat(shared).Distinct(paths).Order(paths)])} since this directory was last "
                + "started, and MSBuild can take what it made of one for another's";
    }

    /// <summary>Each thing that <paramref name="said"/> says is made, whole, and what says so: what a build comes to, and its compiler's own files.</summary>
    private static IEnumerable<(string Place, Said By)> Places(IEnumerable<Said> said)
        => said.SelectMany(one => one.Made.Select(place => (place, one)));

    /// <summary>
    /// Which project each thing in the build directory was made of: by every build of a file there that ended since the
    /// directory was started, whether it finished or not, with the projects that only began in it - as the harness kept it
    /// as each ended (<see cref="Makers"/>), never as the build directory holds it, which the tests, the work's own code,
    /// can rewrite. Where a build of another file there began and has not ended - stopped with the harness that ran it, or
    /// building still - what it made cannot be told, and that is said.
    /// </summary>
    /// <exception cref="IOException">What was made there cannot be told, saying why.</exception>
    private IReadOnlyList<(string Place, string Project)> Makings()
    {
        NoneBegan();
        return Earlier();
    }

    /// <summary>Raises that what was made in the build directory cannot be told where a build of another file there began and has not ended, naming it.</summary>
    /// <exception cref="IOException">One did.</exception>
    private void NoneBegan()
    {
        var saves = SavedOf(_treeRoot, _buildDirectory);
        var own = Path.GetFileName(Building);

        if (_fileSystem.IsDirectoryOrUnlooked(saves)
            && _fileSystem.EnumerateFiles(saves, recursive: false)
                .Where(file => Path.GetExtension(file) == BuildingExtension && !string.Equals(Path.GetFileName(file), own, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .FirstOrDefault() is { } building)
        {
            throw new IOException(MadeUntold.Begun(TextOf(building)));
        }
    }

    /// <summary>
    /// What stands where the last build in the build directory began from clean and its bound stopped it, until one starts
    /// from clean again: one after it that ends so too never ends, however often it is run.
    /// </summary>
    private string CleanStopped => Path.Combine(SavedOf(_treeRoot, _buildDirectory), "clean-stopped");

    /// <summary>Whether the last build here began from clean and its bound stopped it: asked before all of it is forgotten.</summary>
    public bool WasCleanStopped() => _fileSystem.IsFileOrUnlooked(CleanStopped);

    /// <summary>Says that this build, which began from clean, was stopped by its bound.</summary>
    /// <exception cref="IOException">It could not be written.</exception>
    public void SayCleanStopped() => UnfollowedFiles.Write(_fileSystem, _treeRoot, CleanStopped, _ => { });

    /// <summary>
    /// Why a build of the project that begins here now is to start from clean: which project each thing in the build directory
    /// was made of cannot be told, for a build there, of this project or another, never ended - it was killed, or the harness
    /// that ran it was - or was cut as it said what it made. Asked before the build begins, which would else make all it
    /// does and have its tests pass, and nothing of it be proved. <see langword="null"/> where it can be told.
    /// </summary>
    public string? WhyUntold()
    {
        try
        {
            NoneBegan();
            _ = Parsed(KeptOfBefore() ?? TextOf(Makers));
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ex.Message.TrimEnd('.');
        }
    }

    /// <summary>
    /// Which project each thing was made of, as what is in <paramref name="directory"/> says: each one as its build ended,
    /// and as it began, before it made anything, which is all that one that failed or was stopped says. What a build makes
    /// beside a project, for a step of its own, makes what it does as that project. A record of it that cannot be read is
    /// named, with why (<see cref="MadeUntold.Unread"/>) - but one a build that did not finish left not saying all of it, as
    /// one stopped as it said it leaves, is said to be that (<see cref="MadeUntold.Stopped"/>).
    /// </summary>
    /// <param name="directory">Where the records are.</param>
    /// <param name="finished">Whether the build they are of finished, so said all it is to.</param>
    /// <exception cref="IOException">A record of it cannot be read, saying why.</exception>
    private IEnumerable<(string Place, string Project)> MadersIn(string directory, bool finished)
    {
        return FilesIn(directory, ".txt").Select(file => Recorded(file, text => Calibrated(Said.Parse(text, _buildDirectory))))
            .Concat(FilesIn(directory, MakesExtension).Select(file => Recorded(file, text => Said.ParseMaking(text, _buildDirectory))))
            .Where(one => !Adapter.MakesWhileItBuilds(one.Project))
            .SelectMany(one => one.Made.Select(place => (place, one.Project)));

        Said Recorded(string file, Func<string, Said> parse)
        {
            string text;

            try
            {
                text = TextOf(file);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw new IOException(MadeUntold.Unread(file, ex.Message), ex);
            }

            try
            {
                return parse(text);
            }
            catch (IOException ex)
            {
                throw new IOException(finished ? MadeUntold.Unread(file, ex.Message) : MadeUntold.Stopped, ex);
            }
        }
    }

    private static readonly DotnetAdapter Adapter = new();

    /// <summary>What <see cref="Makers"/> holds.</summary>
    /// <exception cref="IOException">It says that some of it could not be told.</exception>
    private IReadOnlyList<(string Place, string Project)> Earlier() => MakersIn(Makers);

    /// <summary>What a file of which project each thing was made of holds, as <see cref="Makers"/> is written; nothing where it is not there.</summary>
    /// <param name="file">The file.</param>
    /// <exception cref="IOException">It says that some of it could not be told, and why (<see cref="MadeUntold"/>).</exception>
    private IReadOnlyList<(string Place, string Project)> MakersIn(string file)
    {
        return _fileSystem.IsFileOrUnlooked(file) ? Parsed(TextOf(file)) : [];
    }

    /// <summary>What <paramref name="makers"/>, as <see cref="Makers"/> is written, says.</summary>
    /// <param name="makers">The text.</param>
    /// <exception cref="IOException">It says that some of it could not be told, and why (<see cref="MadeUntold"/>).</exception>
    private static IReadOnlyList<(string Place, string Project)> Parsed(string makers)
    {
        var lines = makers.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        return lines switch
        {
            [Untold] => throw new IOException(MadeUntold.Stopped),
            [Untold, .. var why] => throw new IOException(string.Join('\n', why)),
            _ => [.. lines.Chunk(2).Select(pair => (pair[0], pair[1]))],
        };
    }

    /// <summary>
    /// What <see cref="Makers"/> holds first, on a line of its own, where what a build made could not be told, and then why
    /// (<see cref="MadeUntold.Kept"/>); alone, as an earlier version of this tool kept it, of a build that was stopped.
    /// </summary>
    private const string Untold = "untold";

    /// <summary>
    /// Why which project each thing in the build directory was made of cannot be told: the one owner of those texts, as
    /// <see cref="Makers"/> keeps one (<see cref="Kept"/>) and every reading of it says it (<see cref="MakersIn"/>,
    /// <see cref="Makings"/>).
    /// </summary>
    private static class MadeUntold
    {
        /// <summary>
        /// Of a build that began and never ended - stopped with the harness that ran it - or that ended unfinished, leaving a
        /// record that does not say all of it, as one stopped as it said it does; and of <see cref="Untold"/> alone.
        /// </summary>
        public const string Stopped = "a build that was stopped did not say all it made";

        /// <summary>
        /// Of a build whose record of what it made, <paramref name="record"/>, could not be read - named as the system spells
        /// it whole - and why, as <paramref name="why"/> says it.
        /// </summary>
        /// <param name="record">The record, whole.</param>
        /// <param name="why">Why it could not be read.</param>
        public static string Unread(string record, string why) => $"a build's record of what it made, '{Path.GetFullPath(record)}', could not be read: {why.TrimEnd('.')}";

        /// <summary>Of a build of <paramref name="project"/> there that began and has not ended: stopped with the harness that ran it, or building still.</summary>
        /// <param name="project">What it builds, as its mark says it.</param>
        public static string Begun(string project) => $"a build of '{project}' there began and has not ended, so what it made cannot be told";

        /// <summary>What <see cref="Makers"/> holds where what was made cannot be told for <paramref name="why"/>: <see cref="Untold"/>, then why.</summary>
        /// <param name="why">Why, as one of these texts says it.</param>
        public static string Kept(string why) => $"{Untold}\n{why}\n";
    }

    /// <summary>
    /// Has <see cref="Makers"/> say, as a build of the project begins, what every build before it made, each as it ended
    /// (<see cref="Fold"/>): where the last build of the project here began and never ended - stopped with the harness that
    /// ran it - that what it made cannot be told (<see cref="MadeUntold.Stopped"/>), until the directory starts from clean;
    /// and where nothing is kept yet, what an earlier version of this tool kept in the build directory in its place - its own
    /// file, and what each file's last build there said - read once, as the first build this version keeps it for begins, and
    /// nothing in a directory none of them built in.
    /// </summary>
    private void KeepMakers()
    {
        if (KeptOfBefore() is { } makers)
        {
            Keep(makers);
        }
    }

    /// <summary>What <see cref="KeepMakers"/> has <see cref="Makers"/> hold; <see langword="null"/> where what it holds stands.</summary>
    private string? KeptOfBefore()
        => !_fileSystem.IsFileOrUnlooked(Makers)
            ? Told(() =>
            [
                .. MakersIn(Path.Combine(_directory, MakersName)),
                .. (_fileSystem.IsDirectoryOrUnlooked(_directory) ? _fileSystem.EnumerateDirectories(_directory).SelectMany(project => MadersIn(Path.Combine(project, MadeName), finished: false)) : []),
            ])
            : _fileSystem.IsFileOrUnlooked(Building) ? MadeUntold.Kept(MadeUntold.Stopped)
            : null;

    /// <summary>
    /// Adds to <see cref="Makers"/> what the build that is ending made, as <paramref name="said"/> holds what it said; that what
    /// it made cannot be told where some of it cannot be read, and why (<see cref="MadersIn"/>).
    /// </summary>
    /// <param name="said">What it said, as MSBuild wrote it or as the harness saved it.</param>
    /// <param name="finished">Whether the build finished.</param>
    private void Fold(string said, bool finished) => Keep(Told(() => [.. Earlier(), .. MadersIn(said, finished)]));

    /// <summary>Has <see cref="Makers"/> hold <paramref name="makers"/>.</summary>
    /// <param name="makers">What it is to hold, as <see cref="Told"/> or <see cref="MadeUntold.Kept"/> says it.</param>
    private void Keep(string makers) => UnfollowedFiles.Write(_fileSystem, _treeRoot, Makers, stream => stream.Write(Encoding.UTF8.GetBytes(makers)));

    /// <summary>
    /// What <see cref="Makers"/> is to hold of <paramref name="makings"/>, each once; where they cannot be read, that they
    /// cannot be told, and why, as what could not be read says it (<see cref="MadeUntold.Kept"/>) - an earlier build's why
    /// kept as it was.
    /// </summary>
    /// <param name="makings">Which project each thing was made of, read as they are asked for.</param>
    private static string Told(Func<IReadOnlyList<(string Place, string Project)>> makings)
    {
        try
        {
            return string.Concat(makings().Distinct().Select(one => $"{one.Place}\n{one.Project}\n"));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return MadeUntold.Kept(ex.Message);
        }
    }

    /// <summary>
    /// Which of the projects that were built <c>dotnet test</c> is asked to test, and those of them whose build said
    /// nothing: what is built itself, where none of it did.
    /// A solution's are those it builds - as MSBuild lists them, held to the ones a solution filter names - and a project's
    /// is itself: another one it uses is built with it, and tested by neither. Where what is built is neither, as a file
    /// that only builds others, each one is.
    /// </summary>
    /// <exception cref="XmlException">What MSBuild listed is no list.</exception>
    private (Func<string, bool> Is, IReadOnlyList<string> Unheard) Asked(IReadOnlyList<Said> made, StringComparer paths)
    {
        var heard = made.Select(said => said.Project).ToHashSet(paths);
        var lists = FilesIn(Saved, ".xml");
        var built = Built();

        if (made.Count == 0)
        {
            return (_ => false, [built]);
        }

        if (lists.Count == 0)
        {
            return !IsHeard(built)
                ? (_ => true, [])
                : (project => paths.Equals(project, built), heard.Contains(built) ? [] : [built]);
        }

        var filter = Filter(built, paths);
        var listed = lists
            .SelectMany(list => XElement.Parse(TextOf(list)).Elements("ProjectConfiguration"))
            .Where(project => !string.Equals((string?)project.Attribute("BuildProjectInSolution"), "False", StringComparison.OrdinalIgnoreCase))
            .Select(project => (string?)project.Attribute("AbsolutePath"))
            .Where(path => path?.Length > 0)
            .Select(path => SpeltPath.WholeOrThrow(path, Path.GetDirectoryName(built)!))
            .Where(path => filter?.Contains(path) != false)
            .ToHashSet(paths);

        return (listed.Contains, [.. listed.Where(path => IsHeard(path) && !heard.Contains(path)).Order(paths)]);
    }

    /// <summary>
    /// What is built: of a directory, the one project or solution in it, as MSBuild builds that; and the directory itself
    /// where it holds another number of them, of which MSBuild says which it takes.
    /// </summary>
    private string Built()
        => _fileSystem.IsDirectoryOrUnlooked(_project)
            && _fileSystem.EnumerateFiles(_project, recursive: false)
                .Where(file => Path.GetExtension(file).EndsWith("proj", StringComparison.OrdinalIgnoreCase) || SolutionFile.IsSolution(file))
                .Take(2)
                .ToList() is [var only]
            ? SpeltPath.WholeOrThrow(only, _project)
            : _project;

    /// <summary>
    /// The projects the solution filter <paramref name="built"/> names, whole, which MSBuild's list of its solution's says
    /// nothing of; <see langword="null"/> where that is none, or does not say: every project listed is then asked for.
    /// </summary>
    private HashSet<string>? Filter(string built, StringComparer paths)
    {
        if (!SolutionFile.IsFilter(built))
        {
            return null;
        }

        try
        {
            using var stream = _fileSystem.OpenRead(built);
            using var document = JsonDepth.ParseDocument(stream, JsonDepth.Document with { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var solution = document.RootElement.GetProperty("solution");
            var directory = Path.GetDirectoryName(Named(solution.GetProperty("path"), Path.GetDirectoryName(built)!))!;

            return solution.GetProperty("projects").EnumerateArray().Select(project => Named(project, directory)).ToHashSet(paths);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }

        // Written as MSBuild writes a path, a backslash a separator on every system.
        static string Named(JsonElement path, string directory) => SpeltPath.WholeOrThrow(path.GetString() is { } said ? MSBuildPaths.Forward(said) : null, directory);
    }

    /// <summary>The one framework <paramref name="arguments"/> have <c>dotnet test</c> test, or <see langword="null"/> where they name none.</summary>
    private static string? FrameworkOf(IReadOnlyList<string> arguments)
    {
        var own = arguments.TakeWhile(argument => argument != "--").ToList();

        for (var index = own.Count - 1; index >= 0; index--)
        {
            foreach (var option in FrameworkOptions)
            {
                if (own[index] == option)
                {
                    return index + 1 < own.Count ? own[index + 1] : null;
                }

                if (HoldsValueOf(option, own[index]))
                {
                    return own[index][(option.Length + 1)..];
                }
            }
        }

        return null;
    }

    private static readonly string[] FrameworkOptions = ["--framework", "-f"];

    /// <summary>Whether <paramref name="argument"/> is <paramref name="option"/> of <c>dotnet test</c> with its value, which can be an argument of its own too.</summary>
    /// <param name="option">The option.</param>
    /// <param name="argument">The argument.</param>
    internal static bool HoldsValueOf(string option, string argument)
        => argument.Length > option.Length && argument.StartsWith(option, StringComparison.Ordinal) && argument[option.Length] is ':' or '=';

    /// <summary>
    /// The option that has <c>dotnet test</c>, on Microsoft.Testing.Platform, read no launch profile: it gives a project's
    /// first one's arguments and variables to its tests, and what is there to debug one test runs that one alone.
    /// </summary>
    internal const string NoLaunchProfile = "--no-launch-profile";

    /// <summary>The programs the SDK starts what was built with, where it is no program itself.</summary>
    private static readonly string[] Hosts = [DotnetAdapter.ProgramName, "mono"];

    /// <summary>The directories, below a project's own, that its launch profiles are in where it names none.</summary>
    private static readonly string[] Designers = ["Properties", "My Project"];

    /// <summary>
    /// The files that hold launch profiles of the projects <paramref name="tested"/> says were started, whole: in the
    /// directory <c>AppDesignerFolder</c> names, and beside the project by its name.
    /// </summary>
    /// <exception cref="IOException">That directory names nothing.</exception>
    private IEnumerable<string> LaunchFilesOf(IReadOnlyList<Said> tested)
        => tested
            .Where(said => said.Command.Length > 0)
            .SelectMany(said => (said.Designer.Length > 0 ? [said.Designer] : Designers)
                .Select(directory => Path.Combine(directory, "launchSettings.json"))
                .Append(Path.GetFileNameWithoutExtension(said.Project) + ".run.json")
                .Select(file => SpeltPath.WholeOrThrow(file, Path.GetDirectoryName(said.Project)!)))
            .Where(_fileSystem.IsFileOrUnlooked);

    /// <summary>
    /// Whether <paramref name="arguments"/> can be what gives MSBuild <paramref name="property"/> on its command line, or a
    /// test application the variable of that name: by its name, or by what <c>dotnet test</c> gives it as that property - its
    /// filter, its settings file, or what stands after <c>--</c>, where nothing else says one. A response file is no
    /// argument of itself: what one says is read as MSBuild reads it (<see cref="MSBuildResponseFiles.Files"/>), and a
    /// property one gives is the leg's only where the arguments typed give it too, which win over a response file's. Its name
    /// is found in any case, as the one rule of a configured environment's names says it, which MSBuild's properties and the
    /// variables it reads as them are of (<see cref="EnvironmentVariables.ConfiguredComparison"/>).
    /// </summary>
    private static bool CanGive(IReadOnlyList<string> arguments, string property)
    {
        var own = arguments.TakeWhile(argument => argument != "--").ToList();
        var typed = own.Where(argument => !argument.StartsWith('@')).ToList();

        return (property == CommandLineSettingsProperty && own.Count < arguments.Count)
            || typed.Any(argument => argument.Contains(property, EnvironmentVariables.ConfiguredComparison)
                || (property == "VSTestTestCaseFilter" && (argument == FilterOption || HoldsValueOf(FilterOption, argument)))
                || (property == SettingsProperty && SettingsOptions.Any(option => argument == option || HoldsValueOf(option, argument)))
                || (property == ListProperty && ListOptions.Contains(argument, StringComparer.Ordinal)));
    }

    /// <summary>The options of <c>dotnet test</c> that name the run settings file, which it gives VSTest as <see cref="SettingsProperty"/>.</summary>
    private static readonly string[] SettingsOptions = ["--settings", "-s"];

    /// <summary>The property that has VSTest list the tests in place of running them, which <see cref="ListOptions"/> set.</summary>
    private const string ListProperty = "VSTestListTests";

    /// <summary>The options of <c>dotnet test</c> that list the tests in place of running them, on VSTest.</summary>
    private static readonly string[] ListOptions = ["--list-tests", "-t"];

    /// <summary>The option of <c>dotnet test</c> that gives its tests a filter, on VSTest.</summary>
    private const string FilterOption = "--filter";

    private static bool IsHeard(string project) => Heard.Contains(Path.GetExtension(project), StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="path"/> is a file of this one's that is called <paramref name="name"/>, wherever it is.</summary>
    private static bool IsTargets(string path, string name)
        => Path.GetFileName(path) == name && Path.GetFileName(Path.GetDirectoryName(path)) == DirectoryName;

    /// <summary>
    /// Where a build of <paramref name="project"/> says what it made, below <see cref="DirectoryName"/>: each project's
    /// builds apart from every other's that share its build directory.
    /// </summary>
    private static string MadeBelow(string project) => $"{Key(project)}/{MadeName}";

    private const string MadeName = "made";

    private static string TestedBelow(string project, string phase) => $"{Key(project)}/tested/{PhaseLogs.NameFor(phase)}";

    private static string Key(string project) => FileContentHash.OfText(project)[..16];

    /// <summary>Has <paramref name="directory"/> there and empty, and each file of this one's beside it as it is now.</summary>
    private void Ready(string directory)
    {
        UnfollowedFiles.DeleteDirectory(_fileSystem, _treeRoot, directory);
        UnfollowedFiles.CreateDirectory(_fileSystem, _treeRoot, directory);

        foreach (var (name, text) in Hooks.Select(hook => (hook.Name, hook.Text)).Append((ResponsesName, ResponsesText)))
        {
            var file = Path.Combine(_directory, name);

            if (!Holds(file, text))
            {
                UnfollowedFiles.Write(_fileSystem, _treeRoot, file, stream => stream.Write(Encoding.UTF8.GetBytes(text)));
            }
        }

        bool Holds(string file, string text)
        {
            try
            {
                return TextOf(file) == text;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // None is there, or what is there is no file of this one's, such as a link: it is replaced.
                return false;
            }
        }
    }

    /// <summary>What <paramref name="file"/> holds, read through no link (<see cref="UnfollowedFiles.OpenRead"/>).</summary>
    private byte[] BytesOf(string file)
    {
        using var read = UnfollowedFiles.OpenRead(_fileSystem, _treeRoot, file);
        using var bytes = new MemoryStream();

        read.CopyTo(bytes);

        return bytes.ToArray();
    }

    private string TextOf(string file)
    {
        using var reader = new StreamReader(UnfollowedFiles.OpenRead(_fileSystem, _treeRoot, file));

        return reader.ReadToEnd();
    }

    /// <summary>What each record in <paramref name="directory"/> says, its digests as far as they are believed (<see cref="Calibrated"/>).</summary>
    private IReadOnlyList<Said> Read(string directory) => [.. FilesIn(directory, ".txt").Select(file => Calibrated(Said.Parse(TextOf(file), _buildDirectory)))];

    /// <summary>What the targets file says in place of a value it does not say (<see cref="KeptValues"/>, <see cref="Calibrated"/>).</summary>
    internal const string Unsaid = "_";

    /// <summary>
    /// A word of what a test application is started with that is a value of where a report goes, or of a file it reads, as
    /// the targets file says one it does not say (<see cref="KeptValues"/>): the option, and <see cref="Unsaid"/>.
    /// </summary>
    private static readonly Regex UnsaidValue = LinearRegex.Compile($@"(?i)(?:^|\s)(?:--?(?:config-file|settings|{KeptValues})[=:]|@){Unsaid}(?:\s|$)");

    /// <summary>Such a word of a file the application reads: one that names a configuration, run settings or response file.</summary>
    private static readonly Regex UnsaidFile = LinearRegex.Compile($@"(?i)(?:^|\s)(?:--?(?:config-file|settings)[=:]|@){Unsaid}(?:\s|$)");

    /// <summary>
    /// <paramref name="said"/>, its digests believed only where MSBuild makes them as the harness does: where its digest of
    /// the calibration text under this witness's key (<see cref="ReportDigest.Calibration"/>) is the harness's own of it, as
    /// it is and in upper case. Where it is another - made otherwise, under another key, or by an MSBuild that hashes the
    /// text and its upper case unlike .NET - or MSBuild made none, or the record says no calibration, each digest it holds
    /// is read as a value MSBuild did not say (<c>_</c>), as the targets file says one where MSBuild makes none, and a file it
    /// hashed under one as a file it did not hash: whatever needs one then takes the safe side, and the record says why
    /// wherever it holds such a value (<see cref="Said.Undigested"/>). The one owner of whether a record's digests are
    /// believed: every record is read through it.
    /// </summary>
    private Said Calibrated(Said said)
    {
        var words = (said.Calibration ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var made = words.Length > 1 ? ReportDigest.Of(words[1]) : null;

        if (made is not null && made.Names(_key, ReportDigest.Calibration, anyCase: false) && made.Names(_key, ReportDigest.Calibration, anyCase: true))
        {
            return said;
        }

        var unsaid = said with
        {
            Settings = ReportDigest.Of(said.Settings) is null ? said.Settings : Unsaid,
            Options = SaidDigest.Replace(said.Options, Unsaid),
            Starting = SaidDigest.Replace(said.Starting, Unsaid),
            Runs = SaidDigest.Replace(said.Runs, Unsaid),
            CommandLineSettings = SaidDigest.Replace(said.CommandLineSettings, Unsaid),
            Hashed = [.. said.Hashed.Where(one => ReportDigest.Of(one.File) is null)],
        };

        var holds = unsaid.Settings == Unsaid
            || new[] { unsaid.Options, unsaid.Starting, unsaid.Runs, unsaid.CommandLineSettings }.Any(text => UnsaidValue.IsMatch(text));

        return holds ? unsaid with { Undigested = Why() } : unsaid;

        string Why()
        {
            if (words.Length == 0)
            {
                return "the record says no digest of the harness's calibration text, as one an older harness wrote does not, and none of its digests is believed";
            }

            var version = words[0];

            return words.Length > 1
                ? $"MSBuild {version} made its digest of the harness's calibration text otherwise than the harness does, and none of its digests is believed"
                : Older(version)
                    ? $"MSBuild {version} is older than {DigestsSince}, whose StableStringHash is the first to take an algorithm, and made no digest"
                    : $"MSBuild {version} made no digest of the harness's calibration text, and none of its digests is believed";
        }
    }

    /// <summary>Whether <paramref name="version"/>, MSBuild's as it says it, is older than <see cref="DigestsSince"/>; not where it cannot be read.</summary>
    private static bool Older(string version)
    {
        var numbers = version[..version.TakeWhile(character => char.IsAsciiDigit(character) || character == '.').Count()].TrimEnd('.');

        return Version.TryParse(numbers, out var read) && read < Version.Parse(DigestsSince);
    }

    /// <summary>Each project and framework whose test target <c>dotnet test</c> entered, as <paramref name="directory"/> says.</summary>
    private IReadOnlyList<(string Project, string Framework)> Entered(string directory)
        => [.. FilesIn(directory, ".entered").Select(file => Said.ParseEntered(TextOf(file), _buildDirectory))];

    /// <summary>
    /// How many characters the SHA-256 hash MSBuild writes of a file is: its <c>GetFileHash</c> spells SHA-256 in
    /// hexadecimal, so as long as a digest's one owner spells one (<see cref="FileContentHash.Length"/>), its digits in
    /// upper case - compared with the harness's own ignoring case.
    /// </summary>
    private const int HashLength = FileContentHash.Length;

    private IReadOnlyList<string> FilesIn(string directory, string extension)
        => _fileSystem.IsDirectoryOrUnlooked(directory)
            ? [.. _fileSystem.EnumerateFiles(directory, recursive: false).Where(file => Path.GetExtension(file) == extension)]
            : [];

    /// <summary>What one project said as it was built, or as <c>dotnet test</c> was about to run it.</summary>
    /// <param name="Tests">Whether it is a test project.</param>
    /// <param name="Framework">The framework it was built for.</param>
    /// <param name="Project">Its file, whole.</param>
    /// <param name="Path">What a build of it makes, whole; empty where it makes nothing.</param>
    /// <param name="Objects">The directory its compiler's own files are in, whole; empty where it has none.</param>
    /// <param name="Command">
    /// What <c>dotnet test</c> starts to run it, whole, or a name alone; empty where it loads what was built, as VSTest does.
    /// </param>
    /// <param name="Named">Whether the arguments that is started with name <paramref name="Path"/>.</param>
    /// <param name="Designer">The directory it keeps its settings in, as its project says it; empty where it says none.</param>
    /// <param name="Sets">The properties that can leave some of its tests out, and that MSBuild's command line does not give.</param>
    /// <param name="Gives">The properties that can, and that it does.</param>
    /// <param name="OnPlatform">Whether its tests run on Microsoft.Testing.Platform, rather than on VSTest.</param>
    /// <param name="Settings">The run settings file VSTest is given, as it is given it; empty where it is given none.</param>
    /// <param name="SettingsHash">What that file held as <c>dotnet test</c> was about to run it, hashed; empty where it was not there.</param>
    /// <param name="ConfigurationHash">
    /// What its test application's configuration file held then, hashed; empty where it was not there, or the tests do not run
    /// on Microsoft.Testing.Platform.
    /// </param>
    /// <param name="Variables">The names of the variables a project gives its test application; never what one holds.</param>
    /// <param name="Options">
    /// What a project gives its test application of Microsoft.Testing.Platform in TestingPlatformCommandLineArguments: each
    /// option by its name, each file one names by its path, where its reports are written as a digest of the path, never as it
    /// is (<see cref="KeptValues"/>, <see cref="ReportDigest"/>), and each other value as <c>_</c>; <c>!</c> where it cannot be
    /// told so (<see cref="PlainArguments"/>).
    /// </param>
    /// <param name="Starting">What it gives it in StartArguments, so.</param>
    /// <param name="Runs">What else <c>dotnet test</c> starts it with, of RunArguments, so.</param>
    /// <param name="Base">The directory a file those name by a path that is not whole is read from; empty where that is not known.</param>
    /// <param name="Hashed">
    /// Each file those name that was there, and each response file one of them names in turn, by the digest of its path
    /// (<see cref="ReportDigest"/>), with what it held as the tests were about to run, hashed.
    /// </param>
    /// <param name="CommandLineSettings">
    /// What VSTest is given on its command line as run settings, each setting by what it names and its value as <c>_</c> or
    /// as the form of it that says whether it leaves tests out, a <c>;</c> between two, and one that names nothing as
    /// <c>_</c>; and, where the platform's own task starts the test application, what it gives it of the same property, said
    /// as the arguments a test application is started with are; <c>!</c> where they cannot be told apart.
    /// </param>
    /// <param name="Reports">
    /// Each property that hands the test application <c>dotnet test</c> starts its arguments - TestingPlatformCommandLineArguments,
    /// StartArguments, RunArguments - whose final value asks for xUnit v3's own report (<see cref="XunitAsked"/>), as the
    /// targets file read it as the tests were about to start: what nothing else can read before they start.
    /// </param>
    /// <param name="Start">
    /// Where <c>dotnet test</c> starts its test application: its RunWorkingDirectory, whole; empty where it names none, and
    /// the application starts where <c>dotnet test</c> does; <see langword="null"/> where the record does not say, as one an
    /// older harness wrote does not.
    /// </param>
    /// <param name="Calibration">
    /// MSBuild's version, and its digest of the calibration text under the witness's key where it made digests
    /// (<see cref="ReportDigest.Calibration"/>), a space between the two: what tells whether its digests are believed
    /// (<see cref="Calibrated"/>); <see langword="null"/> where the record does not say, as one an older harness wrote does not.
    /// </param>
    private sealed record Said(
        bool Tests,
        string Framework,
        string Project,
        string Path,
        string Objects,
        string Command,
        bool Named,
        string Designer,
        IReadOnlyList<string> Sets,
        IReadOnlyList<string> Gives,
        bool OnPlatform,
        string Settings,
        string SettingsHash,
        string ConfigurationHash,
        IReadOnlyList<string> Variables,
        string Options,
        string Starting,
        string Runs,
        string Base,
        IReadOnlyList<(string Hash, string File)> Hashed,
        string CommandLineSettings,
        IReadOnlyList<string> Reports,
        string? Start,
        string? Calibration)
    {
        /// <summary>
        /// Why a value of where a report goes or of a file the application reads, which it holds as <c>_</c>, is not known:
        /// MSBuild made no digest of it, or made its digests otherwise than the harness does (<see cref="Calibrated"/>);
        /// <see langword="null"/> where it holds none, or one MSBuild said so of a value it was given none of.
        /// </summary>
        public string? Undigested { get; init; }

        /// <summary>
        /// Each file a value names that the record shows by its path, by the exact half of the digest the value is said by
        /// (<see cref="ReportDigest.Exact"/>): one in the tree by its path from the tree's root, one below the NuGet package
        /// root as it is (<see cref="TreeRootIn"/>). None of a file in neither, which is said by its digest alone, nor of
        /// one an older harness's record names.
        /// </summary>
        public IReadOnlyDictionary<string, string> Shown { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// What its build registers with Microsoft.Testing.Platform: <see cref="GeneratedEntryPoint"/> and the type of each of
        /// its project's <c>TestingPlatformBuilderHook</c> items, as MSBuild holds each, a space between two, where its
        /// project's properties have its build generate an entry point that registers them and nothing else - one that is
        /// generated only where the platform's MSBuild package that generates it is there, its own hook among them;
        /// <see cref="OwnEntryPoint"/> where its project's own entry point registers what its code says; empty where its tests
        /// are not on the platform; <see langword="null"/> where the record does not say, as one an older harness wrote does
        /// not.
        /// </summary>
        public string? Hooks { get; init; }

        /// <summary>
        /// What its build said of it as it ended, where it is on Microsoft.Testing.Platform: what it registers, as
        /// <see cref="Hooks"/> says it; the names of the variables its project gives it; and the arguments its project gives
        /// it in TestingPlatformCommandLineArguments and StartArguments, as <see cref="Options"/> says them. <see langword="null"/>
        /// where it said none of them - a record of the tests', one not on the platform, one an older harness wrote.
        /// </summary>
        public (string Hooks, IReadOnlyList<string> Variables, string Options)? Built { get; init; }

        /// <summary>
        /// The assembly its build put in its output directory, whole, as the SDK's own target says it once it has
        /// (<c>MainAssembly</c>, of <c>CopyFilesToOutputDirectory</c>), copied then or there already; <see langword="null"/>
        /// where it put none, as a project that only runs targets does, whose <see cref="Path"/> names a file nothing makes.
        /// </summary>
        public string? Main { get; init; }

        /// <summary>What it makes, whole: what its build comes to, and its compiler's own files.</summary>
        public IEnumerable<string> Made => new[] { Path, Objects }.Where(place => place.Length > 0);

        /// <summary>The project, and the framework it is built for.</summary>
        public string Maker => Framework.Length > 0 ? $"{Project} ({Framework})" : Project;

        /// <summary>
        /// Whether what is started runs what was built: a program beside it, as the one a build makes for it is, or
        /// <c>dotnet</c> given it.
        /// </summary>
        /// <param name="paths">How paths compare where it is.</param>
        public bool Starts(StringComparer paths)
            => Command.Length == 0
                || paths.Equals(System.IO.Path.GetDirectoryName(Command), System.IO.Path.GetDirectoryName(Path))
                || (Named && Hosts.Contains(System.IO.Path.GetFileNameWithoutExtension(Command), StringComparer.OrdinalIgnoreCase));

        /// <summary>What <paramref name="text"/> says, as a project's build ended or as <c>dotnet test</c> was about to run it: a line for each.</summary>
        /// <param name="text">What it says, which a leg's isolated work can have written.</param>
        /// <param name="buildDirectory">The leg's build directory, whole.</param>
        /// <exception cref="IOException">
        /// It does not say all of it, as one whose writing was cut short does not, or says what names nothing.
        /// </exception>
        public static Said Parse(string text, string buildDirectory)
        {
            var (said, whole) = Lines(
                text,
                buildDirectory,
                [
                    "tests", "framework", "project", "path", "objects", "command", "names", "designer", "sets", "gives", "platform",
                    "settings", "hash", "config", "variables", "options", "starts", "runs", "base", "named", "cli", "reports",
                ],
                [StartLine, CalibrationLine, ShownLine, HooksLine, BuiltHooksLine, BuiltVariablesLine, BuiltOptionsLine, BuiltMainLine]);

            // Each a digest, then '=' and the path: one whose digest cannot be read shows nothing.
            var shown = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var entry in (said.TryGetValue(ShownLine, out var shows) ? shows : string.Empty).Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                if (entry.IndexOf('=', StringComparison.Ordinal) is var at and > 0
                    && ReportDigest.Of(entry[..at]) is { } digest
                    && entry[(at + 1)..] is { Length: > 0 } path)
                {
                    shown.TryAdd(digest.Exact, path);
                }
            }

            return new Said(
                said["tests"] == "true",
                said["framework"],
                whole("project"),
                whole("path"),
                whole("objects"),

                // A name alone is looked for on PATH.
                said["command"] is { Length: > 0 } command && System.IO.Path.GetFileName(command) == command ? command : whole("command"),
                string.Equals(said["names"], "true", StringComparison.OrdinalIgnoreCase),
                MSBuildPaths.Forward(said["designer"]),
                said["sets"].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                said["gives"].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                said["platform"] == "true",

                // As VSTest is given it, which reads a name that is not whole from the project's directory.
                said["settings"],
                said["hash"],
                said["config"],
                said["variables"].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                said["options"],
                said["starts"],
                said["runs"],
                said["base"],

                // A hash and then the digest of a path (ReportDigest), or a path a record of a test's own writes.
                [.. said["named"].Split('|', StringSplitOptions.RemoveEmptyEntries)
                    .Where(entry => entry.Length > HashLength)
                    .Select(entry => (entry[..HashLength], entry[HashLength..]))],
                said["cli"],
                said["reports"].Split(' ', StringSplitOptions.RemoveEmptyEntries),

                // Said whole by the SDK, or empty; not said by an older harness's targets file.
                said.TryGetValue(StartLine, out var start) ? start.Length > 0 ? whole(StartLine) : string.Empty : null,
                said.TryGetValue(CalibrationLine, out var calibration) ? calibration : null)
            {
                Shown = shown,
                Main = said.TryGetValue(BuiltMainLine, out var main) && main.Length > 0 ? whole(BuiltMainLine) : null,
                Hooks = said.TryGetValue(HooksLine, out var hooks) ? hooks : null,
                Built = said.TryGetValue(BuiltHooksLine, out var built) && built.Length > 0
                    ? (built, said.TryGetValue(BuiltVariablesLine, out var variables) ? variables.Split(' ', StringSplitOptions.RemoveEmptyEntries) : [], said.TryGetValue(BuiltOptionsLine, out var options) ? options : string.Empty)
                    : null,
            };
        }

        /// <summary>The line a record says where <c>dotnet test</c> starts the test application on (<see cref="Start"/>), which an older harness's record lacks.</summary>
        private const string StartLine = "start";

        /// <summary>The line a record says MSBuild's digest of the calibration text on (<see cref="Calibration"/>): its last, after <see cref="StartLine"/>, which an older harness's record lacks.</summary>
        private const string CalibrationLine = "calibration";

        /// <summary>The line a record shows the files its values name on (<see cref="Shown"/>), after <see cref="CalibrationLine"/>, which an older harness's record lacks.</summary>
        private const string ShownLine = "shown";

        /// <summary>The line a record says what its build registers with Microsoft.Testing.Platform on (<see cref="Hooks"/>): its last, after <see cref="ShownLine"/>, which an older harness's record lacks.</summary>
        private const string HooksLine = "hooks";

        /// <summary>
        /// The project and the framework <paramref name="text"/> says <c>dotnet test</c> entered the target of, which runs its
        /// tests by the SDK's test task, or by the platform's, where it is their own.
        /// </summary>
        /// <param name="text">What it says, which a leg's isolated work can have written.</param>
        /// <param name="buildDirectory">The leg's build directory, whole.</param>
        /// <exception cref="IOException">It does not say all of it, or says what names nothing.</exception>
        public static (string Project, string Framework) ParseEntered(string text, string buildDirectory)
        {
            var (said, whole) = Lines(text, buildDirectory, ["project", "framework"]);

            return (whole("project"), said["framework"]);
        }

        /// <summary>What <paramref name="text"/> says, as a project's build began: which project it is, and what it makes.</summary>
        /// <param name="text">What it says, which a leg's isolated work can have written.</param>
        /// <param name="buildDirectory">The leg's build directory, whole.</param>
        /// <exception cref="IOException">It does not say all of it, or says what names nothing.</exception>
        public static Said ParseMaking(string text, string buildDirectory)
        {
            var (_, whole) = Lines(text, buildDirectory, ["project", "path", "objects"]);

            return new Said(
                false, string.Empty, whole("project"), whole("path"), whole("objects"), string.Empty, false, string.Empty, [], [], false, string.Empty,
                string.Empty, string.Empty, [], string.Empty, string.Empty, string.Empty, string.Empty, [], string.Empty, [], null, null);
        }

        /// <summary>
        /// What <paramref name="text"/> says of each of <paramref name="names"/>, a line each and in order, as it stands, and
        /// of each of <paramref name="later"/> after them, in order, where it says it - each a line a newer targets file added;
        /// and as a whole path, from where its project is, which is on this machine or on the one
        /// <paramref name="buildDirectory"/> is on.
        /// </summary>
        private static (IReadOnlyDictionary<string, string> Said, Func<string, string> Whole) Lines(string text, string buildDirectory, string[] names, string[]? later = null)
        {
            var lines = text.ReplaceLineEndings("\n").Split('\n');

            if (lines.Length <= names.Length || names.Where((name, index) => !lines[index].StartsWith(name, StringComparison.Ordinal)).Any())
            {
                throw new IOException("a project did not say all it is to");
            }

            var said = names.Zip(lines).ToDictionary(line => line.First, line => line.Second[line.First.Length..].Trim(), StringComparer.Ordinal);

            // A later line by its name and a space, or its name alone where it says nothing: never one that only begins so.
            foreach (var (name, line) in (later ?? []).Zip(lines.Skip(names.Length)).TakeWhile(one => Names(one.Second, one.First)))
            {
                said[name] = line[name.Length..].Trim();
            }

            if (!System.IO.Path.IsPathFullyQualified(said["project"]) || text.Contains('\0', StringComparison.Ordinal))
            {
                throw new IOException("a project did not say which it is, or where what it makes is");
            }

            var directory = System.IO.Path.GetDirectoryName(SpeltPath.WholeOrThrow(said["project"], buildDirectory))!;

            return (
                said,
                name => said[name] is { Length: > 0 } path
                    ? SpeltPath.WholeOrThrow(path, System.IO.Path.IsPathFullyQualified(path) ? buildDirectory : directory)
                    : string.Empty);

            static bool Names(string line, string name)
                => line.StartsWith(name, StringComparison.Ordinal) && (line.Length == name.Length || char.IsWhiteSpace(line[name.Length]));
        }
    }
}
