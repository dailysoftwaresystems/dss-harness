using System.Runtime.CompilerServices;
using DssHarness.Core.Build;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Codebase.MSBuild;

/// <summary>What a property function the evaluation calls reads beside its arguments (<see cref="CSharpFunctions"/>).</summary>
internal enum CSharpCall
{
    /// <summary>Nothing: its answer is made of its arguments alone - or of a folder the evaluation stands in, judged as a base (the graph's listing of a project's item types).</summary>
    Pure,

    /// <summary>The disk, or the registry: a probe (<see cref="CSharpProbes.Calls"/>), of the kind the table gives.</summary>
    Probe,

    /// <summary>
    /// One environment variable, by the name its argument writes (<see cref="MSBuildArguments.Written"/>) - or, of a function
    /// that reads its own whatever its arguments, each its row of the function table names.
    /// </summary>
    Variable,

    /// <summary>The whole environment.</summary>
    Environment,

    /// <summary>
    /// The environment variables its argument names, each between two <c>%</c> (<see cref="MSBuildResponseFiles.Named"/>);
    /// the whole environment where that argument is made of what is read.
    /// </summary>
    Expansion,

    /// <summary>
    /// What the machine and its installed tools answer - its platform, its processor, its culture, where an SDK is installed,
    /// the environment it keeps for a user or for itself - which no file the tool watches tells: found by what the build tool
    /// answers of the whole value it is called in (<see cref="CSharpFunctions.Machine"/>); and, of one that makes that answer
    /// of the environment too, each variable its row of the function table names.
    /// </summary>
    Machine,

    /// <summary>
    /// Its arguments and the culture the build tool runs in - a string's casing, its comparing or searching, a number's or
    /// a date's reading or writing, a match that may ignore case: the culture's name keys the listing, as the build tool
    /// answers it (<see cref="CSharpFunctions.Culture"/>), and each variable .NET makes that culture of is read.
    /// </summary>
    Culture,
}

/// <summary>What can move the answer of a call of the machine that is kept from one sync to the next (<see cref="CSharpFunctions.MovedBy"/>), beside the SDK that answers it and the environment it is asked in, which move each.</summary>
internal enum CSharpMovedBy
{
    /// <summary>Nothing more: the system this process runs on.</summary>
    Sdk,

    /// <summary>The culture the system keeps for the user.</summary>
    Culture,

    /// <summary>The platform SDKs installed, which their folders and the registry name.</summary>
    PlatformSdks,
}

/// <summary>
/// A function of a list's that looks at the disk, or a metadata of a time of an item's, as a text calls it
/// (<see cref="CSharpFunctions.Read"/>).
/// </summary>
/// <param name="List">The list's name, as written; of a metadata, the item type's name before it, or none.</param>
/// <param name="Written">What is called, as written: <c>-&gt;Exists()</c>, <c>%(ModifiedTime)</c>.</param>
/// <param name="Kind">How it looks: <see cref="CSharpProbeKind.Items"/> or <see cref="CSharpProbeKind.Unwatched"/>.</param>
/// <param name="Own">Whether it is called of the list's own items - no function or transform before it.</param>
internal readonly record struct CSharpListCall(string List, string Written, CSharpProbeKind Kind, bool Own);

/// <summary>
/// A read of the environment whose variable the text it stands in does not tell (<see cref="CSharpFunctions.Read"/>): where
/// it stands, and what the name it is given is made of - nothing of it copied, as such reads nest in each other.
/// </summary>
/// <param name="Text">The text it stands in.</param>
/// <param name="Start">Where the <c>$(</c> that makes it stands.</param>
/// <param name="End">Just past where that one closes.</param>
/// <param name="Every">Whether it reads every variable, whatever it is given.</param>
/// <param name="Argument">Where what it is given begins and ends, out of its marks; none where it reads every variable, and where it is given nothing.</param>
/// <param name="Expands">Whether it reads each variable named between two <c>%</c> of what it is given, not the one that is.</param>
internal readonly record struct CSharpMadeRead(string Text, int Start, int End, bool Every, (int Start, int End)? Argument, bool Expands)
{
    /// <summary>It, as written.</summary>
    public string Written => Text[Start..End];
}

/// <summary>
/// The one table of the property functions a project's evaluation may call, each with what it reads beside its arguments
/// (<see cref="CSharpCall"/>), and the reading of what a text - a condition, a property's value, an attribute, a tag - calls
/// by it (<see cref="Read"/>): a property it reads by <c>$(Name)</c>; an environment variable a function reads by a
/// written name, quoted or not (<see cref="Variable"/>, <see cref="MSBuildArguments.Written"/>), or the whole environment
/// where it reads one by a name made of properties or reads them all (<see cref="Whole"/>) - read where no file settles
/// them, so each keys the listing by its value
/// (what keys the graph's listing of a project's item types); a call of the machine - and a function that gets an environment variable given a
/// second argument, which reads what the machine keeps of the environment for a user or for itself - by the whole value it
/// is called in, which the build tool answers (<see cref="Machine"/>); a member whose answer is made of the culture the
/// build tool runs in - called of a type, of a value or of a list, or comparing by the current culture's rules - by the
/// culture's name, answered so (<see cref="Culture"/>); and a function the table does not hold - a time, a
/// random id, a process's - whose answer no state the tool keys tells, so the listing is never kept
/// (why the graph's listing of a project's item types is not kept). What looks at the disk or the registry is a probe, read beside (<see cref="Probes"/>).
/// Each method of MSBuild's named here is dotnet/msbuild main's: <c>TryGetPropertyInfo</c>, <c>ExpandPropertyValues</c>,
/// <c>ExpandProperty</c>, <c>ExpandPropertyBody</c>, <c>TryExpandRegistryValue</c> and <c>LookupProperty</c> of
/// <c>src/Build/Evaluation/Expander.PropertyExpander.cs</c>; <c>ExtractPropertyFunction</c> and <c>ConstructFunction</c> of
/// <c>Expander.Function.cs</c>.
/// </summary>
internal static class CSharpFunctions
{
    /// <summary>What a read of an environment variable by a function begins with, before its name: no file settles it.</summary>
    public const string Variable = "Environment:";

    /// <summary>The read of the whole environment: every variable the build tool starts with keys the listing.</summary>
    public const string Whole = Variable + "*";

    /// <summary>What a probe of the registry begins with among what a listing probed, before its views, its key and its value's name, joined as <see cref="CSharpProbes.Joined"/> joins them.</summary>
    public const string Registry = "Registry:";

    /// <summary>
    /// What a probe of the machine begins with among what a listing probed (<see cref="CSharpProbeKind.Machine"/>), before the
    /// whole value a call of the machine stands in and the value of each property it reads (<see cref="Inputs"/>), joined as
    /// <see cref="CSharpProbes.Joined"/> joins them: what the build tool answers of it keys the listing.
    /// </summary>
    public const string Machine = "Machine:";

    /// <summary>
    /// The whole value the culture the build tool runs in is asked by where a member whose answer is made of it is called
    /// (<see cref="CSharpCall.Culture"/>): a call of the machine (<see cref="Machine"/>), reading no property.
    /// </summary>
    public const string Culture = "$([System.Globalization.CultureInfo]::CurrentCulture.Name)";

    private const string Build = "MSBuild";

    /// <summary>MSBuild's search for the nearest file of a name above a folder, which its expander gives a folder of its own (<see cref="StaticCall.GivenItsFilesFolder"/>).</summary>
    internal const string FileAbove = "GetPathOfFileAbove";

    private const string Environment = "System.Environment";
    private const string File = "System.IO.File";
    private const string Directory = "System.IO.Directory";
    private const string Paths = "System.IO.Path";
    private const string Patterns = "System.Text.RegularExpressions.Regex";
    private const string Any = "*";

    /// <summary>What stands for the type of a list's own functions, called of its items past its arrow: <c>@(Name-&gt;Exists())</c>.</summary>
    private const string List = "@";

    /// <summary>The types of a number, which read and write it by the culture (<see cref="CSharpCall.Culture"/>).</summary>
    private static readonly string[] Numbers =
    [
        "System.Byte", "System.SByte", "System.Int16", "System.UInt16", "System.Int32", "System.UInt32", "System.Int64",
        "System.UInt64", "System.Single", "System.Double", "System.Decimal",
    ];

    /// <summary>
    /// The variables the folders .NET keeps for a user are made of where it is not Windows that keeps them: the user's home,
    /// and where each base directory of the XDG specification is, or the file that says so (dotnet/runtime main's
    /// <c>Environment.GetFolderPathCore.Unix.cs</c>), whichever folder is asked for.
    /// </summary>
    private static readonly string[] Folders = OperatingSystem.IsWindows()
        ? []
        :
        [
            "HOME", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_DESKTOP_DIR", "XDG_DOCUMENTS_DIR", "XDG_MUSIC_DIR", "XDG_PICTURES_DIR",
            "XDG_TEMPLATES_DIR", "XDG_VIDEOS_DIR",
        ];

    /// <summary>
    /// The variables .NET makes the culture it starts in of: the one that has it know no culture but the invariant one
    /// (dotnet/runtime main's <c>GlobalizationMode</c>), and, where it is not Windows that keeps the user's, those of the
    /// system's locale for messages, which ICU takes its own from (its <c>GlobalizationNative_GetDefaultLocaleName</c>, and
    /// unicode-org/icu main's <c>uprv_getPOSIXIDForCategory</c>).
    /// </summary>
    private static readonly string[] Cultures = OperatingSystem.IsWindows()
        ? ["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"]
        : ["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT", "LC_ALL", "LC_MESSAGES", "LANG"];

    /// <summary>
    /// Those the culture of what it says to a user is made of: the language <c>dotnet</c> and MSBuild are told to speak
    /// (dotnet/sdk main's <c>UILanguageOverride</c>, dotnet/msbuild main's <c>EncodingUtilities</c>), else the culture's.
    /// </summary>
    private static readonly string[] Languages = ["DOTNET_CLI_UI_LANGUAGE", "VSLANG", .. Cultures];

    /// <summary>
    /// Each function by its type (none for a condition's own) and its member (<see cref="Any"/> for every one), with what it
    /// reads and, of a probe alone, how it looks, of a function that reads variables of its own whatever its arguments alone,
    /// their names: none of any other, a row that says either where it may not refused as the table is read
    /// (<see cref="Probes"/>). The order decides nothing - a member's own row is read before its type's every one
    /// (<see cref="Called"/>), and two rows of one type and member are refused as the table is read
    /// (<see cref="MemberCalls"/>, <see cref="TypeCalls"/>, <see cref="Probes"/>).
    /// </summary>
    private static readonly Function[] Table =
    [
        new(Build, "GetDirectoryNameOfFileAbove", CSharpCall.Probe, CSharpProbeKind.Above),
        new(Build, FileAbove, CSharpCall.Probe, CSharpProbeKind.Above),
        new(string.Empty, "Exists", CSharpCall.Probe, CSharpProbeKind.Exists),
        new(File, "Exists", CSharpCall.Probe, CSharpProbeKind.Exists),
        new(Directory, "Exists", CSharpCall.Probe, CSharpProbeKind.Exists),
        new(File, "ReadAllText", CSharpCall.Probe, CSharpProbeKind.Read),
        new(Directory, "GetFiles", CSharpCall.Probe, CSharpProbeKind.Listing),
        new(Directory, "GetDirectories", CSharpCall.Probe, CSharpProbeKind.Listing),
        new(File, "GetCreationTime", CSharpCall.Probe, CSharpProbeKind.Unwatched),
        new(File, "GetLastAccessTime", CSharpCall.Probe, CSharpProbeKind.Unwatched),
        new(File, "GetLastWriteTime", CSharpCall.Probe, CSharpProbeKind.Unwatched),
        new(File, "GetAttributes", CSharpCall.Probe, CSharpProbeKind.Unwatched),
        new(Directory, "GetCreationTime", CSharpCall.Probe, CSharpProbeKind.Unwatched),
        new(Directory, "GetLastAccessTime", CSharpCall.Probe, CSharpProbeKind.Unwatched),
        new(Directory, "GetLastWriteTime", CSharpCall.Probe, CSharpProbeKind.Unwatched),
        // A list's own functions, as the build tool's item functions are (Expander.ItemExpander, TransformKind): Exists asks of
        // each item whether a file or a folder is at its path, from the project's folder - the paths the list holds, watched
        // (CSharpProbeKind.Items); a modifier of a time reads the time of what is at its path (ItemSpecModifiers), which no
        // state of a path the tool keeps tells; the rest - the other modifiers, Count, Combine, DirectoryName,
        // GetPathsOfAllDirectoriesAbove, the metadata's and the order's - make strings of the items alone. A quoted transform
        // reads the metadata it names (Read), and a string's member called of a list is a value's own (Members).
        new(List, "Exists", CSharpCall.Probe, CSharpProbeKind.Items),
        new(List, "ModifiedTime", CSharpCall.Probe, CSharpProbeKind.Unwatched),
        new(List, "CreatedTime", CSharpCall.Probe, CSharpProbeKind.Unwatched),
        new(List, "AccessedTime", CSharpCall.Probe, CSharpProbeKind.Unwatched),
        .. new[]
        {
            "Count", "Combine", "GetPathsOfAllDirectoriesAbove", "DirectoryName", "Metadata", "DistinctWithCase", "Distinct",
            "Reverse", "ClearMetadata", "HasMetadata", "WithMetadataValue", "WithoutMetadataValue", "AnyHaveMetadataValue",
            "FullPath", "RootDir", "Filename", "Extension", "RelativeDir", "Directory", "RecursiveDir", "Identity",
            "DefiningProjectFullPath", "DefiningProjectDirectory", "DefiningProjectName", "DefiningProjectExtension",
        }.Select(member => new Function(List, member, CSharpCall.Pure)),
        new(Build, "GetRegistryValue", CSharpCall.Probe, CSharpProbeKind.Registry),
        new(Build, "GetRegistryValueFromView", CSharpCall.Probe, CSharpProbeKind.Registry),
        new(Environment, "GetEnvironmentVariable", CSharpCall.Variable, null),
        new(Environment, "GetEnvironmentVariables", CSharpCall.Environment, null),
        new(Environment, "ExpandEnvironmentVariables", CSharpCall.Expansion, null),
        // MSBuild's change waves - whether the features of a wave are on - read MSBUILDDISABLEFEATURESFROMVERSION (its
        // ChangeWaves.ApplyChangeWave, which AreFeaturesEnabled asks).
        new(Build, "AreFeaturesEnabled", CSharpCall.Variable, Variables: ["MSBUILDDISABLEFEATURESFROMVERSION"]),
        new(Build, "GetToolsDirectory32", CSharpCall.Machine, null),
        new(Build, "GetToolsDirectory64", CSharpCall.Machine, null),
        new(Build, "GetCurrentToolsDirectory", CSharpCall.Machine, null),
        // Where MSBuild takes its SDKs from: the variable naming it, else a folder beside its own (its BuildEnvironmentHelper).
        new(Build, "GetMSBuildSDKsPath", CSharpCall.Machine, Variables: [CSharpSdkReads.SdksPath]),
        new(Build, "GetMSBuildExtensionsPath", CSharpCall.Machine, null),
        new(Build, "GetVsInstallRoot", CSharpCall.Machine, null),
        new(Build, "GetProgramFiles32", CSharpCall.Machine, null),
        new(Build, "IsRunningFromVisualStudio", CSharpCall.Machine, null),
        new(Build, "IsOSPlatform", CSharpCall.Machine, null),
        new(Build, "IsOSUnixLike", CSharpCall.Machine, null),
        new(Build, "DoesTaskHostExist", CSharpCall.Machine, null),
        new("Microsoft.Build.Utilities.ToolLocationHelper", Any, CSharpCall.Machine, Stands: true),
        new("System.Runtime.InteropServices.RuntimeInformation", Any, CSharpCall.Machine, null),
        new("System.OperatingSystem", Any, CSharpCall.Machine, null),
        new("System.Globalization.CultureInfo", "CurrentUICulture", CSharpCall.Machine, Variables: Languages),
        new("System.Globalization.CultureInfo", "CurrentCulture", CSharpCall.Machine, Variables: Cultures),
        new("System.Globalization.CultureInfo", "InvariantCulture", CSharpCall.Pure, null),
        new(Environment, "Is64BitOperatingSystem", CSharpCall.Machine, null),
        new(Environment, "Is64BitProcess", CSharpCall.Machine, null),
        new(Environment, "OSVersion", CSharpCall.Machine, null),
        new(Environment, "ProcessorCount", CSharpCall.Machine, null),
        new(Environment, "MachineName", CSharpCall.Machine, null),
        new(Environment, "UserName", CSharpCall.Machine, null),
        new(Environment, "UserDomainName", CSharpCall.Machine, null),
        new(Environment, "GetFolderPath", CSharpCall.Machine, Variables: Folders),
        new(Environment, "SystemDirectory", CSharpCall.Machine, null),
        new(Environment, "Version", CSharpCall.Machine, null),
        new(Environment, "NewLine", CSharpCall.Pure, null),
        new(Environment, "CurrentDirectory", CSharpCall.Pure, Stands: true),
        new(Directory, "GetCurrentDirectory", CSharpCall.Pure, Stands: true),
        new(Directory, "GetParent", CSharpCall.Pure, Stands: true),

        // What reads the culture: comparing two strings, a character's casing, a number's reading, a conversion that reads
        // or writes a number or a date, and a regular expression's matching, which may ignore case by the culture's rules -
        // but its escaping.
        new("System.String", "Compare", CSharpCall.Culture, null),
        new("System.Char", "ToLower", CSharpCall.Culture, null),
        new("System.Char", "ToUpper", CSharpCall.Culture, null),
        .. Numbers.SelectMany(type => new[] { "Parse", "TryParse" }.Select(member => new Function(type, member, CSharpCall.Culture))),
        .. new[]
        {
            "ToByte", "ToSByte", "ToInt16", "ToUInt16", "ToInt32", "ToUInt32", "ToInt64", "ToUInt64", "ToSingle", "ToDouble",
            "ToDecimal", "ToDateTime", "ToString",
        }.Select(member => new Function("System.Convert", member, CSharpCall.Culture)),
        new(Patterns, "Escape", CSharpCall.Pure, null),
        new(Patterns, "Unescape", CSharpCall.Pure, null),
        new(Patterns, Any, CSharpCall.Culture, null),
        .. new[]
        {
            "Add", "Subtract", "Multiply", "Divide", "Modulo", "BitwiseOr", "BitwiseAnd", "BitwiseXor", "BitwiseNot", "Escape",
            "Unescape", "EnsureTrailingSlash", "ValueOrDefault",
            "VersionEquals", "VersionNotEquals", "VersionGreaterThan", "VersionGreaterThanOrEquals", "VersionLessThan",
            "VersionLessThanOrEquals", "GetTargetFrameworkIdentifier", "GetTargetFrameworkVersion", "GetTargetPlatformIdentifier",
            "GetTargetPlatformVersion", "IsTargetFrameworkCompatible", "FilterTargetFrameworks", "StableStringHash",
            "SubstringByAsciiChars", "ConvertToBase64", "ConvertFromBase64", "CheckFeatureAvailability",
        }.Select(member => new Function(Build, member, CSharpCall.Pure)),
        .. new[] { "NormalizePath", "NormalizeDirectory", "MakeRelative" }.Select(member => new Function(Build, member, CSharpCall.Pure, Stands: true)),
        .. new[] { "GetFullPath", "GetRelativePath" }.Select(member => new Function(Paths, member, CSharpCall.Pure, Stands: true)),
        .. new[]
        {
            "Combine", "Join", "GetDirectoryName", "GetFileName", "GetFileNameWithoutExtension", "GetExtension", "ChangeExtension",
            "GetPathRoot", "HasExtension", "IsPathRooted", "IsPathFullyQualified",
            "TrimEndingDirectorySeparator", "EndsInDirectorySeparator", "DirectorySeparatorChar", "AltDirectorySeparatorChar",
            "PathSeparator", "VolumeSeparatorChar", "GetInvalidPathChars", "GetInvalidFileNameChars",
        }.Select(member => new Function(Paths, member, CSharpCall.Pure)),
        .. new[] { "System.String", "System.Math", "System.Version", "System.Convert", "System.Char", "System.Boolean" }.Concat(Numbers)
            .Select(type => new Function(type, Any, CSharpCall.Pure)),
    ];

    /// <summary>The members a value's own - a string's, a version's, a culture's, a folder's - that answer of it alone.</summary>
    private static readonly HashSet<string> Members = new(
        [
            "Contains", "EndsWith", "StartsWith", "Replace", "Split", "Substring", "IndexOf", "IndexOfAny", "LastIndexOf",
            "LastIndexOfAny", "Trim", "TrimStart", "TrimEnd", "ToLower", "ToUpper", "ToLowerInvariant", "ToUpperInvariant",
            "Length", "Chars", "get_Chars", "PadLeft", "PadRight", "Remove", "Insert", "Equals", "CompareTo", "ToString",
            "Normalize", "IsNormalized", "Major", "Minor", "Build", "Revision", "Name", "FullName",
        ],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Of a value's own members (<see cref="Members"/>), those whose answer is made of the culture the build tool runs in
    /// (<see cref="CSharpCall.Culture"/>): a string's casing, its comparing and its searching by a string, a number's
    /// writing - called of a value or as a list's function (<c>@(Name-&gt;ToLower())</c>).
    /// </summary>
    private static readonly HashSet<string> Cultural = new(
        ["ToLower", "ToUpper", "StartsWith", "EndsWith", "IndexOf", "LastIndexOf", "CompareTo", "ToString"],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>A comparison by the current culture's rules, as an argument names it - the value of an enumeration after its type's name and a dot: <c>StringComparison.CurrentCultureIgnoreCase</c>.</summary>
    private const string Comparing = ".CurrentCulture";

    /// <summary>
    /// The functions that look at the disk or the registry, each by its name and its opening parenthesis, with how it looks:
    /// the table's probes, a row a probe where it says how it looks and only then - one name of one kind of look whatever its
    /// type, refused as the table is read where two of its rows look apart.
    /// </summary>
    public static IReadOnlyList<(string Name, CSharpProbeKind Kind)> Probes { get; } =
        [.. Table.Select(function => (function.Call == CSharpCall.Probe) == function.Probe.HasValue ? function : throw new InvalidOperationException($"the function table's row of '{function.Member}' is a probe without how it looks, or looks and is none"))
            .Select(function => function.Variables is null || function.Call is CSharpCall.Variable or CSharpCall.Machine ? function : throw new InvalidOperationException($"the function table's row of '{function.Member}' names a variable and reads none"))
            .Where(function => function.Probe is not null && function.Type != List)
            .GroupBy(function => function.Member, StringComparer.Ordinal)
            .Select(named => (named.Key, named.Select(function => function.Probe!.Value).Distinct().Single()))];

    /// <summary>A list's own functions (<see cref="List"/>), by their names, their case ignored: what each reads, and of a probe alone, how it looks.</summary>
    private static readonly Dictionary<string, (CSharpCall Call, CSharpProbeKind? Probe)> ListFunctions =
        Table.Where(function => function.Type == List).ToDictionary(function => function.Member, function => (function.Call, function.Probe), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What a call of a type's member reads (<see cref="Called"/>), by <c>Type::Member</c>, their case ignored: each row of the
    /// table that names its member - two of one type and member refused as it is read.
    /// </summary>
    private static readonly Dictionary<string, Function> MemberCalls =
        Table.Where(function => function.Type.Length > 0 && function.Type != List && function.Member != Any).ToDictionary(function => $"{function.Type}::{function.Member}", StringComparer.OrdinalIgnoreCase);

    /// <summary>What a call of any member of a type reads where the table names not its member (<see cref="Called"/>), by the type, its case ignored.</summary>
    private static readonly Dictionary<string, Function> TypeCalls =
        Table.Where(function => function.Member == Any).ToDictionary(function => function.Type, StringComparer.OrdinalIgnoreCase);

    /// <summary>The functions a condition calls of its own (<see cref="OwnCalls(string)"/>): the table's rows of no type.</summary>
    private static readonly string[] Own = [.. Table.Where(function => function.Type.Length == 0).Select(function => function.Member)];

    /// <summary>
    /// What <paramref name="text"/> reads, as the build tool evaluates it: each property by its name (<see cref="PropertyName"/>)
    /// and each environment read by a function (<see cref="Variable"/>, <see cref="Whole"/>) to <paramref name="read"/>, in order;
    /// each call of a function the table does not hold - a type's member, or a value's - to <paramref name="unknown"/>, as
    /// written; and each whole value a call of the machine stands in (<see cref="CSharpCall.Machine"/>, and a function that
    /// gets an environment variable given a second argument) to <paramref name="machine"/>, as written - the outermost
    /// <c>$(...)</c> holding it, so a call made of another's answer, or whose answer another is made of, is read whole; the
    /// rest of the text where it is never closed - in order, each once. The name after each <c>$(</c> is read, but a call
    /// alone where MSBuild's property expander makes one: within a <c>$(</c> it reads as a property, where its own scan closes
    /// it (<see cref="MSBuildArguments.Properties"/>, which tells where each closes and what parts each call's arguments: the
    /// one reading of them) - a static call at its text's start alone (<see cref="PropertyCall"/>), and a member of the
    /// property's value or of what a call of its own text answers, in that text outside every argument list
    /// (<see cref="MSBuildArguments.Properties.Calling"/>), past the blanks after any value - a property's name, a static
    /// call's member, a member, a call's or an index's close (<c>$(A.Trim() .Frob())</c> calls <c>Frob</c>) - so neither an argument's text, an index's too, quoted or not, which the expander
    /// passes to its function as text and reads but the properties it holds, nor a registry's place calls anything; a probe
    /// is <see cref="CSharpProbes.Calls"/>'. And where a member whose answer is made of the culture is called
    /// (<see cref="CSharpCall.Culture"/>) - of a type, of a
    /// value, or as a list's function outside a quoted transform (<c>@(Name-&gt;ToLower())</c>) - or an argument compares by
    /// the current culture's rules (<c>StringComparison.CurrentCulture</c>), the value that asks the culture
    /// (<see cref="Culture"/>) to <paramref name="machine"/>, and each variable .NET makes it of to <paramref name="read"/>,
    /// once. And each function of a list's that looks at the disk
    /// (<see cref="List"/>) - called past its arrow outside every <c>$(...)</c>, with the list's name and whether it is called
    /// of the list's own items, no function or transform before it - and each metadata of a time of an item's
    /// (<c>%(ModifiedTime)</c>, <c>%(Compile.CreatedTime)</c>), wherever it stands, to <paramref name="listed"/>. A
    /// condition (<paramref name="condition"/>) is read as MSBuild's condition scanner cuts it, each text it hands the
    /// expander - a string's, a property, a metadata, an item list - read on its own as one text is
    /// (<see cref="MSBuildArguments.ConditionCut.Texts"/>), the culture asked once a condition: so a <c>$(</c> a string leaves
    /// never closed hides nothing the parts after it read or call. Read once, a step a character: linear in its text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="read">Where each read goes.</param>
    /// <param name="unknown">Where each call the table does not hold goes.</param>
    /// <param name="machine">Where each whole value a call of the machine stands in goes; none where it is not given.</param>
    /// <param name="listed">Where each function of a list's, and each metadata of a time, that looks at the disk goes; none where it is not given.</param>
    /// <param name="condition">Whether the text is a condition, cut as MSBuild's condition scanner cuts one.</param>
    /// <param name="made">Where each read given as the whole environment goes too, with what its variable's name is made of; none where it is not given.</param>
    public static void Read(string text, Action<string> read, Action<string> unknown, Action<string>? machine = null, Action<CSharpListCall>? listed = null, bool condition = false, Action<CSharpMadeRead>? made = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        var asked = new StrongBox<bool>();

        if (!condition)
        {
            ReadText(text, read, unknown, machine, listed, made, asked);
            return;
        }

        foreach (var (start, end) in new MSBuildArguments.ConditionCut(text).Texts)
        {
            ReadText(text[start..end], read, unknown, machine, listed, made, asked);
        }
    }

    /// <summary>What one text the expander reads reads and calls (<see cref="Read"/>); <paramref name="asked"/> whether the culture was asked already.</summary>
    private static void ReadText(string text, Action<string> read, Action<string> unknown, Action<string>? machine, Action<CSharpListCall>? listed, Action<CSharpMadeRead>? made, StrongBox<bool> asked)
    {
        // The properties the expander reads, the first never closed of the text's own read to its end; where a member of a
        // value may be called - past the blanks after any value: a property's name, a static call's member, a member, a
        // call's or an index's close; and where the outermost property began, and whether a call of the machine stands in it; the parentheses a list's @( stands in
        // outside every $(, and the quote of a transform it holds.
        var properties = new MSBuildArguments.Properties(text, toTheEnd: true);
        var value = -1;
        var outer = -1;
        var holding = false;
        var lists = 0;
        var transform = '\0';

        // The list the outermost @( names, and whether a function or a transform was called of it before.
        var list = string.Empty;
        var chained = false;

        for (var at = 0; at < text.Length; at++)
        {
            Work.Step();
            properties.To(at);
            Closed();

            // A metadata of an item's - in a transform, a condition, a value - that reads a time of what is at its path.
            if (listed is not null && text[at] == '%' && at + 1 < text.Length && text[at + 1] == '(')
            {
                Timed(at);
            }

            if (text[at] == '$' && at + 1 < text.Length && text[at + 1] == '(')
            {
                var outermost = properties.Depth == 0;

                properties.To(at + 2);

                var opened = properties.Top == at + 2;

                if (opened && outermost)
                {
                    (outer, holding) = (at, false);
                }

                // The static call a property the expander reads makes at its text's start, by the one reader of one.
                if (opened && PropertyCall(text, at) is { } of)
                {
                    var call = Called(of.Type, of.Member, properties, of.End, read, unknown, made is null ? null : (every, argument, expands) =>
                        made(new(text, at, properties.Close(at + 2) is >= 0 and var close ? close + 1 : text.Length, every, argument, expands)));

                    // A second argument of a function that gets an environment variable - User, Machine - has it read what
                    // the machine keeps of the environment, never the build tool's own: a call of the machine.
                    holding |= call == CSharpCall.Machine || (call == CSharpCall.Variable && of.Open >= 0 && properties.Parts(of.Open + 1).Count > 0);

                    if (call == CSharpCall.Culture)
                    {
                        Cultured();
                    }

                    at = of.End - 1;
                    value = Blank(text, of.End);
                    continue;
                }

                // The property it reads by name, as the expander reads its text.
                if (PropertyName(text, at) is { } name)
                {
                    read(text[name.Start..name.End]);
                    value = Blank(text, name.End);
                    at = name.End - 1;
                    continue;
                }

                at++;
                continue;
            }

            // Outside every $(: a list's parentheses and the quote of a transform it holds, and a function the list calls past
            // its arrow and blanks - a member whose answer is made of the culture asks it.
            if (properties.Depth == 0)
            {
                if (transform != '\0')
                {
                    transform = text[at] == transform ? '\0' : transform;
                }
                else if (text[at] == '@' && at + 1 < text.Length && text[at + 1] == '(')
                {
                    if (lists == 0)
                    {
                        var start = Blanks(at + 2);
                        list = text[start..Listed(start)];
                        chained = false;
                    }

                    lists++;
                    at++;
                }
                else if (lists > 0)
                {
                    switch (text[at])
                    {
                        case '(':
                            lists++;
                            break;

                        case ')':
                            lists--;
                            break;

                        case var mark when MSBuildArguments.IsMark(mark):
                            transform = mark;
                            break;

                        case '-' when at + 1 < text.Length && text[at + 1] == '>':
                            var function = at + 2;

                            while (function < text.Length && char.IsWhiteSpace(text[function]))
                            {
                                Work.Step();
                                function++;
                            }

                            var named = Name(text, function);
                            var member = text[function..named];

                            if (Cultural.Contains(member))
                            {
                                Cultured();
                            }

                            // A function of the list's that looks at the disk, of its own items or of what a function or a
                            // transform before it made of them; a transform, its quote next, makes new items too.
                            if (ListFunctions.TryGetValue(member, out var of) && of.Probe is { } looks)
                            {
                                listed?.Invoke(new(list, $"->{member}()", looks, !chained));
                            }

                            chained = true;
                            at = named - 1;
                            break;
                    }
                }

                continue;
            }

            // An argument that compares by the current culture's rules, quoted or not, as the build tool reads an
            // enumeration's value: StringComparison.CurrentCulture.
            if (text[at] == '.' && text.AsSpan(at).StartsWith(Comparing, StringComparison.Ordinal))
            {
                Cultured();
            }

            // A value ends at a call's or an index's close too: a member may be called past the blanks after it.
            if (text[at] is ')' or ']')
            {
                value = Blank(text, at + 1);
                continue;
            }

            // A member of a value the innermost property calls, past the blanks after the value - its name's, what a call
            // of its own text answers, a member's - as the expander reads what remains after a value; never in an
            // argument's text, an index's too, quoted or not, or a registry's place, which call nothing.
            if (properties.Calling && text[at] == '.' && at == value && at + 1 < text.Length && char.IsAsciiLetter(text[at + 1]))
            {
                var ends = Name(text, at + 1);

                if (!Members.Contains(text[(at + 1)..ends]))
                {
                    unknown(text[at..ends]);
                }
                else if (Cultural.Contains(text[(at + 1)..ends]))
                {
                    Cultured();
                }

                at = ends - 1;
                value = Blank(text, ends);
            }
        }

        properties.To(text.Length);
        Closed();

        if (outer >= 0 && holding)
        {
            machine?.Invoke(text[outer..]);
        }

        // The whole value of the outermost property, once it closed before the place stepped to, where a call of the machine
        // stands in it.
        void Closed()
        {
            if (outer >= 0 && properties.Depth == 0)
            {
                if (holding)
                {
                    machine?.Invoke(text[outer..(properties.Close(outer + 2) + 1)]);
                }

                (outer, holding) = (-1, false);
            }
        }

        // Past the blanks from at.
        int Blanks(int at)
        {
            while (at < text.Length && char.IsWhiteSpace(text[at]))
            {
                Work.Step();
                at++;
            }

            return at;
        }

        // Where a list's name that begins at start ends, before an arrow.
        int Listed(int start)
        {
            var end = Name(text, start);
            return end > start && text[end - 1] == '-' && end < text.Length && text[end] == '>' ? end - 1 : end;
        }

        // A metadata of a time opened at at - its item type's name and a dot before it, or not - to listed.
        void Timed(int at)
        {
            var start = Blanks(at + 2);
            var end = Name(text, start);
            var type = string.Empty;

            if (end < text.Length && text[end] == '.')
            {
                (type, start) = (text[start..end], end + 1);
                end = Name(text, start);
            }

            if (Blanks(end) is var closed && closed < text.Length && text[closed] == ')'
                && ListFunctions.TryGetValue(text[start..end], out var of) && of.Probe == CSharpProbeKind.Unwatched)
            {
                listed!(new(type, text[at..(closed + 1)], CSharpProbeKind.Unwatched, false));
            }
        }

        // The culture, asked once a text.
        void Cultured()
        {
            if (!asked.Value)
            {
                asked.Value = true;

                foreach (var variable in Cultures)
                {
                    read(Variable + variable);
                }

                machine?.Invoke(Culture);
            }
        }
    }

    /// <summary>
    /// Where each property <paramref name="text"/> reads by its name - the one reading of it (<see cref="PropertyName"/>), as
    /// <see cref="Read"/> reads one - begins and ends: its name, in order. Of a condition (<paramref name="condition"/>), in
    /// each text it hands the expander, as MSBuild's condition scanner cuts it (<see cref="MSBuildArguments.ConditionCut.Texts"/>),
    /// as <see cref="Read"/> reads one: so a <c>$(</c> a string leaves never closed is read to that string's end alone. A
    /// step a character of each name.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="condition">Whether the text is a condition, cut as MSBuild's condition scanner cuts one.</param>
    public static IReadOnlyList<(int Start, int End)> Named(string text, bool condition = false)
    {
        ArgumentNullException.ThrowIfNull(text);

        var named = new List<(int Start, int End)>();

        if (!condition)
        {
            NamedIn(text, 0);
            return named;
        }

        foreach (var (start, end) in new MSBuildArguments.ConditionCut(text).Texts)
        {
            NamedIn(text[start..end], start);
        }

        return named;

        // Each name a text read on its own reads, where it stands in the text: by its place there, from.
        void NamedIn(string part, int from)
        {
            for (var at = part.IndexOf("$(", StringComparison.Ordinal); at >= 0; at = part.IndexOf("$(", at + 2, StringComparison.Ordinal))
            {
                Work.Step();

                if (PropertyName(part, at) is { } name)
                {
                    named.Add((from + name.Start, from + name.End));
                }
            }
        }
    }

    /// <summary>
    /// The property the <c>$(</c> at <paramref name="at"/> of <paramref name="text"/> reads by its name - where that name
    /// begins and ends - as the one reading of a <c>$(</c>'s text reads it (<see cref="Leading"/>); none where it reads none
    /// by a name. Its close is never needed: a name holds no mark and no parenthesis, so where a <c>)</c> follows the name
    /// right after the <c>$(</c> MSBuild's scan ends the property there (its <c>TryGetPropertyInfo</c>); and a <c>$(</c>
    /// whose text runs to the end of <paramref name="text"/>, never closed - which the expander leaves as text with all after
    /// it (its <c>ExpandPropertyValues</c>, where <c>TryGetPropertyInfo</c> finds no close) - is read to that end, so what it may read is never read as less than it is:
    /// the one place of that rule. The one reading of the name a <c>$(</c> reads: <see cref="Read"/>, <see cref="Named"/>,
    /// the probes' bases (<see cref="CSharpProbes"/>), the variables a project's files name (<see cref="BuildAdapters"/>,
    /// through <see cref="Read"/>) and the uses of a project's properties the codebase graph reads
    /// (the codebase graph's reading of an MSBuild file, through <see cref="Named"/>) read it. A step a character of the name and the blanks around it.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="at">Where its <c>$(</c> stands.</param>
    internal static (int Start, int End)? PropertyName(string text, int at) => PropertyReadAt(text, at)?.Name;

    /// <summary>
    /// What the <c>$(</c> at <paramref name="at"/> of <paramref name="text"/> reads by what begins it, and the name it
    /// reads by where it reads one, as the one reading of a <c>$(</c>'s text reads it (<see cref="Leading"/>): a property's
    /// whole value, a function called of one or an index of it, or the registry; none where what begins it reads none. Read
    /// to the end of <paramref name="text"/>, as <see cref="PropertyName"/> reads it - its one view by name.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="at">Where its <c>$(</c> stands.</param>
    internal static (CSharpPropertyRead Kind, (int Start, int End)? Name)? PropertyReadAt(string text, int at)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Leading(text, at + 2, text.Length);
    }

    /// <summary>
    /// What the text of a <c>$(</c> - from <paramref name="start"/>, just past its <c>$(</c>, to <paramref name="end"/>, its
    /// <c>)</c>, or the text's end - reads by what begins it, as MSBuild's property expander reads a property's text (its
    /// <c>ExpandProperty</c> and <c>ExpandPropertyBody</c>, dotnet/msbuild main's Expander.PropertyExpander.cs;
    /// <c>Function.ExtractPropertyFunction</c>, its Expander.Function.cs): a registry's place (<see cref="IsPlace"/>) the registry's value, of no property's name (its
    /// <c>TryExpandRegistryValue</c>); a name - a letter or <c>_</c>, then letters, digits, <c>_</c> and <c>-</c>, as MSBuild
    /// names a property (<see cref="IsName"/>; <c>$(1st)</c> names none) - that is the whole text, no blank around it, that
    /// property's value: no character the expander's scan reads as a function's or the registry's stands in it, so it looks
    /// the text up as written (its <c>LookupProperty</c>); a name past the blanks at the text's start with a <c>.</c> past
    /// the blanks after it, a function called of that property's value (<c>ExtractPropertyFunction</c>'s receiver, the
    /// text before the first <c>.</c> trimmed: <c>$( Root .Trim())</c> reads <c>Root</c>); and one with a <c>[</c> right
    /// after it, an index of it (<c>ExpandPropertyBody</c>'s indexer, the text from the trimmed start to the <c>[</c>
    /// looked up: <c>$( Root[0])</c> reads <c>Root</c>, <c>$(Root [0])</c> a property named with its blank, none). Any
    /// other text reads no property by a name: a name blanks stand around (<c>$( Src )</c>) or with what is no name after it
    /// (<c>$(Foo:Bar)</c>, <c>$(Foo!)</c>, <c>$(Foo'x')</c>, <c>$(Foo+1)</c>), which the expander looks up as written and
    /// finds no property, and text no name begins - what the rest of it holds decides what it is (<see cref="PropertyRead"/>).
    /// The one reading of a <c>$(</c>'s text by what begins it, of three views: what it reads by kind and name where it
    /// stands (<see cref="PropertyReadAt"/>, which a probe's base reads), by name (<see cref="PropertyName"/>) and as a
    /// whole (<see cref="PropertyRead"/>). A step a character of what begins it.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="start">Just past its <c>$(</c>.</param>
    /// <param name="end">Its <c>)</c>, or the text's end.</param>
    private static (CSharpPropertyRead Kind, (int Start, int End)? Name)? Leading(string text, int start, int end)
    {
        if (IsPlace(text, start))
        {
            return (CSharpPropertyRead.Registry, null);
        }

        var from = Blank(text, start);
        var named = Name(text, from);

        if (named == from || !Begins(text[from]))
        {
            return null;
        }

        if (from == start && (named == end || (named < text.Length && text[named] == ')')))
        {
            return (CSharpPropertyRead.Value, (from, named));
        }

        var next = Blank(text, named);
        return (next < end && text[next] == '.') || (named < end && text[named] == '[') ? (CSharpPropertyRead.Function, (from, named)) : null;
    }

    /// <summary>
    /// Whether the text of a <c>$(</c> that begins at <paramref name="start"/> of <paramref name="text"/> - just past its
    /// <c>$(</c> - is a registry's place, as MSBuild's expander reads one before it asks for a function (its
    /// <c>TryExpandRegistryValue</c>): <see cref="Registry"/> at its start, its case ignored, no blank before it. The one
    /// reading of it: what a text reads and calls (<see cref="Read"/>, <see cref="PropertyName"/>), the properties it opens
    /// (<see cref="MSBuildArguments.Properties"/>) and its probes (<see cref="CSharpProbes.Calls"/>) read it.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="start">Where the <c>$(</c>'s text begins.</param>
    internal static bool IsPlace(string text, int start)
        => start <= text.Length && text.AsSpan(start).StartsWith(Registry, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What the text <paramref name="inner"/> of a <c>$(</c> - between it and the <c>)</c> that closes it - reads as a whole,
    /// as the one reading of a <c>$(</c>'s text reads what begins it (<see cref="Leading"/>: the registry, a property's
    /// whole value, a function called of one); else, as MSBuild's property expander reads the rest (its
    /// <c>TryGetPropertyInfo</c> and <c>ExpandProperty</c>), one that holds a <c>.</c>, a <c>[</c> or a <c>$</c> outside its
    /// marks - a character its scan tells a function by - what a property function makes (a static call); and anything
    /// else - a name blanks stand around (<c>$( Src )</c>), a name with what is no name after it (<c>$(Foo:Bar)</c>), text no
    /// name is (<c>$(Foo bar)</c>, <c>$(1st)</c>), none - no property at all, blank (its <c>LookupProperty</c> of the text as
    /// it stands finds none). What a path a probe looks at is made of (<see cref="CSharpProbes"/>), what names a task's
    /// output makes (the graph's reading of the build tool's items) and what the codebase graph's reading of an MSBuild file makes of a
    /// value (the graph's reading of an MSBuild file's items) read it. A step a character.
    /// </summary>
    /// <param name="inner">The text between the <c>$(</c> and its <c>)</c>.</param>
    internal static CSharpPropertyRead PropertyRead(string inner)
    {
        ArgumentNullException.ThrowIfNull(inner);

        if (Leading(inner, 0, inner.Length) is { } leading)
        {
            return leading.Kind;
        }

        var mark = '\0';

        foreach (var character in inner)
        {
            Work.Step();

            if (mark != '\0')
            {
                mark = character == mark ? '\0' : mark;
            }
            else if (MSBuildArguments.IsMark(character))
            {
                mark = character;
            }
            else if (character is '.' or '[' or '$')
            {
                return CSharpPropertyRead.Function;
            }
        }

        return CSharpPropertyRead.Blank;
    }

    /// <summary>
    /// The properties a whole value a call of the machine stands in reads (<see cref="Named"/>), each once, its case ignored,
    /// in order: what a probe of it is made of after the value itself (<see cref="Machine"/>), each as the project's answer
    /// gives it.
    /// </summary>
    /// <param name="expression">The whole value, as written.</param>
    public static IReadOnlyList<string> Inputs(string expression)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. Named(expression).Select(name => expression[name.Start..name.End]).Where(seen.Add)];
    }

    /// <summary>
    /// Where the arguments of a call of <paramref name="name"/> written at <paramref name="at"/> of <paramref name="text"/>
    /// open - its parenthesis, past blanks after the name, the name its case ignored and no part of a longer one before it -
    /// as MSBuild's expander finds a member's arguments; -1 where none is called there. The one finder of a call's
    /// parenthesis by its name: a static call's arguments (<see cref="Static"/>) read it, a condition's own calls by the cut
    /// of a condition (<see cref="OwnCalls(string)"/>). A step a character.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="at">Where the name would start.</param>
    /// <param name="name">The function's name.</param>
    public static int Opening(string text, int at, string name)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrEmpty(name);

        if (!text.AsSpan(at).StartsWith(name, StringComparison.OrdinalIgnoreCase) || (at > 0 && (char.IsAsciiLetterOrDigit(text[at - 1]) || text[at - 1] is '_' or '-' or '.')))
        {
            return -1;
        }

        var open = at + name.Length;

        while (open < text.Length && char.IsWhiteSpace(text[open]))
        {
            Work.Step();
            open++;
        }

        return open < text.Length && text[open] == '(' ? open : -1;
    }

    /// <summary>
    /// Each call <paramref name="condition"/> makes of its own - a function of the table's no type names
    /// (<see cref="Own"/>: its <c>Exists</c>) - as MSBuild's condition scanner finds one, by the one cut of a condition
    /// (<see cref="MSBuildArguments.ConditionCut"/>): a function's name, its case ignored, before its opening parenthesis
    /// past blanks - never in a string, a property, an item's metadata or an item list, each a part of its own; with its
    /// name, where its name starts, its arguments as that scanner reads them (<see cref="MSBuildArguments.ConditionCut.Call"/>)
    /// - none where it is never closed, the last of them - and where it ends. The one reader of a condition's own calls: its
    /// probes (<see cref="CSharpProbes.Calls"/>) and the property pass's <c>Exists</c> (<see cref="CSharpPropertyPass.Called"/>)
    /// both read it; what a property's value holds is never one. In order, a step a part.
    /// </summary>
    /// <param name="condition">The condition.</param>
    internal static IReadOnlyList<OwnCall> OwnCalls(string condition) => OwnCalls(new MSBuildArguments.ConditionCut(condition));

    /// <summary>Each call the condition <paramref name="cut"/> is the cut of makes of its own (<see cref="OwnCalls(string)"/>).</summary>
    /// <param name="cut">The condition, as MSBuild's condition scanner cuts it.</param>
    internal static IReadOnlyList<OwnCall> OwnCalls(MSBuildArguments.ConditionCut cut)
    {
        ArgumentNullException.ThrowIfNull(cut);

        var calls = new List<OwnCall>();
        var parts = cut.Parts;

        for (var at = 0; at < parts.Count; at++)
        {
            Work.Step();

            if (parts[at] is not { Kind: ConditionPartKind.Function } part
                || Array.Find(Own, own => cut.Text.AsSpan(part.Start, part.End - part.Start).Equals(own, StringComparison.OrdinalIgnoreCase)) is not { } name)
            {
                continue;
            }

            var (arguments, end, next) = cut.Call(at);
            calls.Add(new OwnCall(name, part.Start, arguments, end));
            at = next - 1;
        }

        return calls;
    }

    /// <summary>A call a condition makes of its own, as <see cref="OwnCalls(string)"/> reads it.</summary>
    /// <param name="Name">Its function's name, as the table holds it.</param>
    /// <param name="Start">Where its name starts.</param>
    /// <param name="Arguments">Its arguments, at least one; none where it is never closed.</param>
    /// <param name="End">Just past its closing parenthesis; the text's end where it is never closed.</param>
    internal readonly record struct OwnCall(string Name, int Start, IReadOnlyList<string>? Arguments, int End);

    /// <summary>
    /// Each part of <paramref name="value"/> as the build tool reads a value's parts: each run of written text, by no mark, and
    /// each <c>$(</c> to where the expander closes it (<see cref="MSBuildArguments.Walks"/>, the one walk of the value), each
    /// <c>@(</c> or <c>%(</c> to the first <c>)</c> after it, by its mark and what it holds - none held where it is never
    /// closed, the last part. The one scan of a value's parts, which a name a task's output makes
    /// (the graph's reading of the build tool's items), a value a probe reads (<see cref="CSharpProbes"/>) and the name of a file imported
    /// (<see cref="MadeImports"/>) read, each keeping what it keeps. In order, as it is read, a step a character.
    /// </summary>
    /// <param name="value">The value, as written.</param>
    internal static IEnumerable<(char Mark, string? Text)> ValueParts(string value)
    {
        MSBuildArguments.Walks? whole = null;

        for (var at = 0; at < value.Length;)
        {
            var written = at;

            while (at < value.Length && !(value[at] is '$' or '@' or '%' && at + 1 < value.Length && value[at + 1] == '('))
            {
                Work.Step();
                at++;
            }

            if (at > written)
            {
                yield return ('\0', value[written..at]);
            }

            if (at == value.Length)
            {
                yield break;
            }

            Work.Step();

            var close = value[at] == '$' ? (whole ??= MSBuildArguments.Walks.Whole(value)).Close(at + 2) : value.IndexOf(')', at + 2);

            if (close < 0)
            {
                yield return (value[at], null);
                yield break;
            }

            yield return (value[at], value[(at + 2)..close]);
            at = close + 1;
        }
    }

    /// <summary>
    /// Whether <paramref name="name"/> is, whole, a name MSBuild gives a property, an item type or a metadata: a letter or
    /// <c>_</c>, then letters, digits, <c>_</c> and <c>-</c> - so a <c>$(</c> whose text up to its <c>)</c> is one reads a
    /// property and calls nothing.
    /// </summary>
    /// <param name="name">The text.</param>
    public static bool IsName(string name)
        => name.Length > 0 && Begins(name[0]) && Name(name, 0) == name.Length;

    /// <summary>Whether <paramref name="character"/> may begin a name MSBuild gives a property, an item type or a metadata: a letter or <c>_</c> (<see cref="IsName"/>).</summary>
    /// <param name="character">The character.</param>
    private static bool Begins(char character) => char.IsAsciiLetter(character) || character == '_';

    /// <summary>
    /// What a call of <paramref name="type"/>'s <paramref name="member"/>, its arguments from <paramref name="after"/> on, reads,
    /// by the table - the member's own row, else its type's every one; how the table holds it, none where it does not. Each
    /// variable that row names is read whatever the arguments; the name an argument writes is read of the text's one walk
    /// (<see cref="MSBuildArguments.Properties.Written"/>).
    /// </summary>
    private static CSharpCall? Called(string type, string member, MSBuildArguments.Properties properties, int after, Action<string> read, Action<string> unknown, Action<bool, (int Start, int End)?, bool>? made)
    {
        Function? function = MemberCalls.TryGetValue($"{type}::{member}", out var own) ? own : TypeCalls.TryGetValue(type, out var every) ? every : null;
        var call = function?.Call;

        foreach (var variable in function?.Variables ?? [])
        {
            read(Variable + variable);
        }

        switch (call)
        {
            case null:
                unknown($"[{type}]::{member}");
                break;

            // The name its argument writes, quoted or not, as the build tool reads it - the one reading, which what chooses a
            // build reads by too; the whole environment where the name is made of what is read. A function that reads its own
            // whatever its arguments reads none by them.
            case CSharpCall.Variable when function!.Value.Variables is not null:
                break;

            case CSharpCall.Variable when properties.Written(after) is { } name:
                read(Variable + name);
                break;

            // Each variable the text it expands names; the whole environment where that text is made of what is read.
            case CSharpCall.Expansion when properties.Written(after) is { } expanded:
                foreach (var name in MSBuildResponseFiles.Named(expanded))
                {
                    read(Variable + name);
                }

                break;

            case CSharpCall.Variable or CSharpCall.Expansion or CSharpCall.Environment:
                read(Whole);
                made?.Invoke(call == CSharpCall.Environment, call == CSharpCall.Environment ? null : properties.First(after), call == CSharpCall.Expansion);
                break;
        }

        return call;
    }

    /// <summary>
    /// The variables the function <paramref name="member"/> of .NET's environment reads whatever its arguments, as its row of
    /// the table names them: what a task's code that calls it reads too (<see cref="MadeVariables.Coded"/>); none where its
    /// row says its arguments tell, or the table holds it not.
    /// </summary>
    /// <param name="member">The function's name, its case ignored.</param>
    internal static IReadOnlyList<string>? Whatever(string member) => MemberCalls.TryGetValue($"{Environment}::{member}", out var function) ? function.Variables : null;

    /// <summary>
    /// The calls of the machine whose answer is kept from one sync to the next, by what moves it. Any other is asked at each sync: what
    /// moves it is not known here, and an answer kept past its time would bind code as no build compiles it.
    /// </summary>
    private static readonly Dictionary<string, CSharpMovedBy> Kept = new(StringComparer.OrdinalIgnoreCase)
    {
        [$"{Build}::GetToolsDirectory32"] = CSharpMovedBy.Sdk,
        [$"{Build}::GetToolsDirectory64"] = CSharpMovedBy.Sdk,
        [$"{Build}::GetCurrentToolsDirectory"] = CSharpMovedBy.Sdk,
        [$"{Build}::GetMSBuildSDKsPath"] = CSharpMovedBy.Sdk,
        [$"{Build}::GetMSBuildExtensionsPath"] = CSharpMovedBy.Sdk,
        [$"{Build}::IsRunningFromVisualStudio"] = CSharpMovedBy.Sdk,
        [$"{Build}::IsOSPlatform"] = CSharpMovedBy.Sdk,
        [$"{Build}::IsOSUnixLike"] = CSharpMovedBy.Sdk,
        [$"System.Runtime.InteropServices.RuntimeInformation::{Any}"] = CSharpMovedBy.Sdk,
        [$"System.OperatingSystem::{Any}"] = CSharpMovedBy.Sdk,
        [$"{Environment}::Is64BitOperatingSystem"] = CSharpMovedBy.Sdk,
        [$"{Environment}::Is64BitProcess"] = CSharpMovedBy.Sdk,
        [$"{Environment}::OSVersion"] = CSharpMovedBy.Sdk,
        [$"{Environment}::Version"] = CSharpMovedBy.Sdk,
        ["System.Globalization.CultureInfo::CurrentCulture"] = CSharpMovedBy.Culture,
        ["System.Globalization.CultureInfo::CurrentUICulture"] = CSharpMovedBy.Culture,
        ["Microsoft.Build.Utilities.ToolLocationHelper::GetPlatformSDKLocation"] = CSharpMovedBy.PlatformSdks,
        ["Microsoft.Build.Utilities.ToolLocationHelper::GetPlatformSDKDisplayName"] = CSharpMovedBy.PlatformSdks,
    };

    /// <summary>
    /// What moves the answer of <paramref name="value"/>, a whole value a call of the machine stands in as a listing keeps it, beside its
    /// SDK and its environment; <see langword="null"/> where that is not known, and it is asked each time: a value that is more than one call of the
    /// table's kept ones, given properties and texts, and at most a name read of its answer.
    /// </summary>
    /// <param name="value">The value, as written.</param>
    public static CSharpMovedBy? MovedBy(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        const string Calls = "]::";

        if (!value.StartsWith("$(", StringComparison.Ordinal) || PropertyCall(value, 0) is not { } of
            || value.IndexOf(Calls, StringComparison.Ordinal) != value.LastIndexOf(Calls, StringComparison.Ordinal)
            || value.Contains(Comparing, StringComparison.OrdinalIgnoreCase) || value.Contains("@(", StringComparison.Ordinal) || value.Contains("%(", StringComparison.Ordinal)
            || !(Kept.TryGetValue($"{of.Type}::{of.Member}", out var moves) || Kept.TryGetValue($"{of.Type}::{Any}", out moves)))
        {
            return null;
        }

        var closes = of.Open < 0 ? of.End - 1 : MSBuildArguments.Walks.Whole(value).Close(of.Open + 1);

        return closes >= 0 && value[(closes + 1)..] is ")" or ".Name)" ? moves : null;
    }

    /// <summary>A row of the function table (<see cref="Table"/>).</summary>
    /// <param name="Type">The type, by its full name; none for a condition's own, <see cref="List"/> for a list's.</param>
    /// <param name="Member">The member; <see cref="Any"/> for every one of the type.</param>
    /// <param name="Call">What it reads.</param>
    /// <param name="Probe">How it looks, of a probe alone.</param>
    /// <param name="Variables">The environment variables it reads whatever its arguments, of such a function alone.</param>
    /// <param name="Stands">Whether it answers the folder the evaluation stands in, or may make a path it is given whole from there, and is no probe (<see cref="ReadsByFolder"/>).</param>
    private readonly record struct Function(string Type, string Member, CSharpCall Call, CSharpProbeKind? Probe = null, IReadOnlyList<string>? Variables = null, bool Stands = false);

    /// <summary>
    /// Whether <paramref name="text"/>, an MSBuild file's, calls a function of a type's that may read by the folder the evaluation stands in: one that looks at the disk or makes a path whole from there, by the table, and
    /// any the table does not hold; not the registry's, and not a search upward that begins at the calling file's own folder, which is always whole - given as <c>$(MSBuildThisFileDirectory)</c>, or by MSBuild
    /// where it is given none (<see cref="StaticCall.GivenItsFilesFolder"/>). A file with none leaves one evaluation in whichever folder. Linear in the text: a call whose arguments are not closed ends it.
    /// </summary>
    /// <param name="text">The file's text.</param>
    internal static bool ReadsByFolder(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        const string OfAType = "]::";

        for (int at = text.IndexOf(OfAType, StringComparison.Ordinal), past = 0; at >= 0; at = text.IndexOf(OfAType, past, StringComparison.Ordinal))
        {
            Work.Step();

            // The type's bracket is looked for no further back than the call before.
            var opens = text.LastIndexOf('[', at, at - past + 1);
            past = at + OfAType.Length;

            if (opens < 0 || Static(text, opens) is not { } call || opens + 1 + call.Type.Length != at || ByFolder(text, call))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ByFolder(string text, StaticCall call)
    {
        if (!MemberCalls.TryGetValue($"{call.Type}::{call.Member}", out var function) && !TypeCalls.TryGetValue(call.Type, out function))
        {
            return true;
        }

        if (function.Probe is CSharpProbeKind.Above && call.Open >= 0 && MSBuildArguments.Each(text, call.Open + 1).Arguments is { Count: 1 or 2 } arguments)
        {
            var starts = CSharpProbes.StartOf(function.Member, CSharpProbeKind.Above);

            return arguments.Count == 1 ? !call.GivenItsFilesFolder : arguments[starts]?.StartsWith("$(MSBuildThisFileDirectory)", StringComparison.OrdinalIgnoreCase) != true;
        }

        return function.Stands || function.Probe is not (null or CSharpProbeKind.Registry);
    }

    /// <summary>
    /// Of a <c>[Type]::Member</c> whose <c>[</c> stands at <paramref name="at"/> of <paramref name="text"/>, its type, its
    /// member, where the member ends and where its arguments open, as MSBuild's expander reads a static call (its
    /// <c>Function</c>'s <c>ExtractPropertyFunction</c> and <c>ConstructFunction</c>): the type to its <c>]</c>, the
    /// <c>::</c> right after it; the member past the blanks after the <c>::</c> and before its parenthesis, which the expander
    /// trims off the name it calls (its <c>ConstructFunction</c>); its arguments' parenthesis past those blanks, found as every call's
    /// is (<see cref="Opening"/>), none where it takes none - a property or a field it reads. The member as written: the
    /// expander binds a member by its name, its letter case ignored (<c>BindingFlags.IgnoreCase</c>, and its well-known
    /// functions alike), as the function table reads it and the probes' bases do (as the graph's listing of a project's item types judges a probe's base), but gives
    /// <c>GetPathOfFileAbove</c> its element's folder by that name as written alone (its <c>Execute</c>;
    /// <see cref="StaticCall.GivenItsFilesFolder"/>). The one reader of a static call: none where none begins there. A
    /// step a character of it.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="at">Where its <c>[</c> would stand.</param>
    internal static StaticCall? Static(string text, int at)
    {
        ArgumentNullException.ThrowIfNull(text);

        var close = at + 1;

        while (close < text.Length && (char.IsAsciiLetterOrDigit(text[close]) || text[close] is '.' or '_'))
        {
            Work.Step();
            close++;
        }

        if (at < 0 || text[at] != '[' || close == at + 1 || close + 2 >= text.Length || text[close] != ']' || text[close + 1] != ':' || text[close + 2] != ':' || !char.IsAsciiLetter(text[at + 1]))
        {
            return null;
        }

        var named = Blank(text, close + 3);
        var end = Name(text, named);
        return end > named ? new StaticCall(text[(at + 1)..close], text[named..end], end, Opening(text, named, text[named..end])) : null;
    }

    /// <summary>
    /// The static call the <c>$(</c> at <paramref name="at"/> of <paramref name="text"/> makes, as MSBuild's expander finds
    /// one: at its text's start past blanks - the expander trims a property's text (its <c>ExpandPropertyBody</c>'s
    /// <c>TrimBounds</c>) and reads a static call only where that text begins with its <c>[</c> - read by the one reader of
    /// one (<see cref="Static"/>); none where none begins there. The one reading of where a static call stands: what a text
    /// reads and calls (<see cref="Read"/>), its probes and their bases (<see cref="CSharpProbes"/>) and the property pass's
    /// copy (<see cref="CSharpPropertyPass"/>) read it. A step a character of it.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="at">Where its <c>$(</c> stands.</param>
    internal static StaticCall? PropertyCall(string text, int at)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Blank(text, at + 2) is var start && start < text.Length ? Static(text, start) : null;
    }

    /// <summary>What the path each function that answers one ends in (<see cref="StaticCall.Ends"/>), by its type and its member.</summary>
    private static readonly Dictionary<string, CSharpPathEnd> PathEnds = new(StringComparer.OrdinalIgnoreCase)
    {
        [$"{Build}::{FileAbove}"] = CSharpPathEnd.First,
        [$"{Build}::MakeRelative"] = CSharpPathEnd.Last,
        [$"{Build}::NormalizePath"] = CSharpPathEnd.Last,
        [$"{Build}::EnsureTrailingSlash"] = CSharpPathEnd.Folder,
        [$"{Build}::GetDirectoryNameOfFileAbove"] = CSharpPathEnd.Folder,
        [$"{Build}::NormalizeDirectory"] = CSharpPathEnd.Folder,
        [$"{Paths}::Combine"] = CSharpPathEnd.Last,
        [$"{Paths}::GetDirectoryName"] = CSharpPathEnd.Folder,
        [$"{Paths}::GetFullPath"] = CSharpPathEnd.First,
        [$"{Paths}::GetRelativePath"] = CSharpPathEnd.Last,
        [$"{Paths}::Join"] = CSharpPathEnd.Last,
    };

    /// <summary>A static call MSBuild's expander reads, as <see cref="Static"/> reads it.</summary>
    /// <param name="Type">The type, as written between its brackets.</param>
    /// <param name="Member">The member, as written, past the blanks after the <c>::</c>.</param>
    /// <param name="End">Where the member ends.</param>
    /// <param name="Open">Where its arguments' parenthesis stands, past blanks; -1 where it takes none.</param>
    internal readonly record struct StaticCall(string Type, string Member, int End, int Open)
    {
        /// <summary>
        /// Whether it is MSBuild's search for the nearest file of a name above a folder (<c>[MSBuild]::GetPathOfFileAbove</c>),
        /// its type and its member in any case, as the expander binds them.
        /// </summary>
        public bool IsFileAbove => Type.Equals(Build, StringComparison.OrdinalIgnoreCase) && Member.Equals(FileAbove, StringComparison.OrdinalIgnoreCase);

        /// <summary>What the path it answers ends in, its type and its member in any case, as the expander binds them; none where it answers no path, or nothing here tells which.</summary>
        public CSharpPathEnd? Ends => PathEnds.TryGetValue($"{Type}::{Member}", out var end) ? end : null;

        /// <summary>
        /// Whether MSBuild gives it, called with one argument, the folder of its element's file as its second: the search
        /// for the nearest file above (<see cref="IsFileAbove"/>) by its member's name as written alone - the expander's
        /// <c>Function</c>'s <c>Execute</c> asks by that name in that case, the type's in any. The one rule of it: the items'
        /// import of the nearest file (the graph's reading of an MSBuild file's items) and the property pass's copy (<see cref="CSharpPropertyPass"/>)
        /// ask it, each counting the call's arguments as it reads them.
        /// </summary>
        public bool GivenItsFilesFolder => IsFileAbove && Member.Equals(FileAbove, StringComparison.Ordinal);
    }

    /// <summary>Where the blanks that begin at <paramref name="at"/> of <paramref name="text"/> end. A step a blank.</summary>
    private static int Blank(string text, int at)
    {
        while (at < text.Length && char.IsWhiteSpace(text[at]))
        {
            Work.Step();
            at++;
        }

        return at;
    }

    /// <summary>Where a name - letters, digits, <c>_</c> and <c>-</c> - that begins at <paramref name="at"/> ends.</summary>
    private static int Name(string text, int at)
    {
        while (at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || text[at] is '_' or '-'))
        {
            Work.Step();
            at++;
        }

        return at;
    }

    /// <summary>
    /// The value a read keys a listing by (what keys the graph's listing of a project's item types), of the build tool's environment as it would
    /// be started now (<paramref name="variables"/>, each name's line): of the whole, every line by its name's order; of an
    /// environment variable or a property no file settles, its line, or none.
    /// </summary>
    /// <param name="name">The read.</param>
    /// <param name="variables">Each variable the build tool starts with, by its name in any case, with its line.</param>
    public static string ValueOf(string name, IReadOnlyDictionary<string, string> variables)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(variables);

        if (name == Whole)
        {
            return string.Join('\n', variables.OrderBy(variable => variable.Key, EnvironmentVariables.ConfiguredNames).Select(variable =>
            {
                Work.Step();
                return variable.Value;
            }));
        }

        return variables.GetValueOrDefault(name.StartsWith(Variable, StringComparison.Ordinal) ? name[Variable.Length..] : name, string.Empty);
    }
}

/// <summary>What the path a property function answers ends in (<see cref="CSharpFunctions.StaticCall.Ends"/>).</summary>
internal enum CSharpPathEnd
{
    /// <summary>What its first argument ends in.</summary>
    First,

    /// <summary>What its last argument ends in.</summary>
    Last,

    /// <summary>A folder: no file.</summary>
    Folder,
}

/// <summary>What the text of a <c>$(</c> reads as a whole (<see cref="CSharpFunctions.PropertyRead"/>).</summary>
internal enum CSharpPropertyRead
{
    /// <summary>A property's whole value: the text is its name alone.</summary>
    Value,

    /// <summary>No property at all: blank.</summary>
    Blank,

    /// <summary>A value of the registry.</summary>
    Registry,

    /// <summary>What a property function makes.</summary>
    Function,
}
