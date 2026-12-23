using System.Collections.Frozen;
using System.Globalization;

namespace DssHarness.Core.Build;

/// <summary>
/// What CMake gives variables beside the values the files of a tree write for them. The one list of their names: a variable of
/// one is of every value those files give it, and never told by them alone, as CMake, or a module of its, gives it another
/// where the files do not say which.
/// </summary>
/// <remarks>
/// Read of CMake's own list of variables, cmake-variables(7): each it names there that begins as none of the beginnings kept
/// here, those it names no longer among them. Every name that begins as CMake's own, in any letter case, is one it reserves
/// (that manual's <c>ID_RESERVE</c>); those of CTest and CPack are set by the modules of those names. What <c>project()</c>
/// gives is of its source (Source/cmProjectCommand.cxx): the words of its call, or nothing for each it does not say, and where
/// the project stands - its version and each part of it as written, which policy CMP0096's NEW behaviour keeps, and, where a
/// part has leading zeros, as its OLD behaviour (a tree whose <c>cmake_minimum_required</c> is below 3.16) writes them back:
/// each part read as a number and written again (<c>sscanf</c>, then <c>snprintf</c>, of <c>%u</c>), the version joined of
/// those. Which policy holds is not worked out, so both are given (<see cref="AsANumberWrittenBack"/>). A part above what an
/// <c>unsigned</c> holds, 4294967295, is one C leaves undefined there: what OLD writes back of it, and of the version, is
/// not established, and a read made of it is said as one whose name cannot be told.
/// </remarks>
internal static class CMakeGlobals
{
    /// <summary>What begins each variable <c>project()</c> gives of the project the file it stands in is of.</summary>
    public const string OfProject = "PROJECT_";

    /// <summary>What begins each it gives of the project at the top of the tree.</summary>
    public const string OfTopProject = "CMAKE_PROJECT_";

    /// <summary>The word of <c>project()</c> a project's version follows, which ends the name of the variable that holds it too.</summary>
    public const string Version = "VERSION";

    /// <summary>What ends the name of the variable that holds a project's name.</summary>
    public const string Name = "NAME";

    /// <summary>What begins every name CMake keeps for itself, or a module of its gives a value.</summary>
    private static readonly string[] Beginnings = ["CMAKE_", "_CMAKE_", "CPACK_", "CTEST_"];

    /// <summary>The variables CMake gives a meaning that begin as none of those.</summary>
    private static readonly FrozenSet<string> Names = new[]
    {
        "AIX", "ANDROID", "APPLE", "BORLAND", "BSD", "BUILD_SHARED_LIBS", "BUILD_TESTING", "CYGWIN", "EXECUTABLE_OUTPUT_PATH", "GHSMULTI",
        "IOS", "LIBRARY_OUTPUT_PATH", "LINUX", "MINGW", "MSVC", "MSVC10", "MSVC11", "MSVC12", "MSVC14", "MSVC60", "MSVC70", "MSVC71", "MSVC80",
        "MSVC90", "MSVC_IDE", "MSVC_TOOLSET_VERSION", "MSVC_VERSION", "MSYS", "UNIX", "WASI", "WIN32", "WINCE", "WINDOWS_PHONE",
        "WINDOWS_STORE", "XCODE", "XCODE_VERSION",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The words of <c>project()</c> a value of the project's follows, each of which ends the name of the variable that holds
    /// it: of the project by its name, of the one the file is of, and of the one at the top.
    /// </summary>
    public static IReadOnlyList<string> ProjectWords { get; } = [Version, "COMPAT_VERSION", "DESCRIPTION", "HOMEPAGE_URL", "SPDX_LICENSE"];

    /// <summary>
    /// A part of a project's version as policy CMP0096's OLD behaviour writes it back (Source/cmProjectCommand.cxx): read as
    /// a number and written again, its leading zeros gone - a part of zeros alone is <c>0</c>. A part that is not digits alone,
    /// which CMake refuses as a version, is as it is written. <see langword="null"/> where the number is above what an
    /// <c>unsigned</c> holds, which <c>%u</c> leaves undefined: what is written back of it is not established.
    /// </summary>
    /// <param name="part">The part, as the call writes it.</param>
    public static string? AsANumberWrittenBack(string part)
    {
        ArgumentNullException.ThrowIfNull(part);

        if (part.Length == 0 || !part.All(char.IsAsciiDigit))
        {
            return part;
        }

        return uint.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number.ToString(CultureInfo.InvariantCulture) : null;
    }

    /// <summary>What ends the name of the variable that holds each part of a project's version, in order.</summary>
    public static IReadOnlyList<string> VersionParts { get; } = ["VERSION_MAJOR", "VERSION_MINOR", "VERSION_PATCH", "VERSION_TWEAK"];

    /// <summary>What ends the name of the variable that says whether a project is the one at the top, which no file tells.</summary>
    public const string ProjectIsTop = "IS_TOP_LEVEL";

    /// <summary>What ends the name of each variable that holds the full path of where a project stands.</summary>
    public static IReadOnlyList<string> ProjectPlaces { get; } = ["BINARY_DIR", ProjectSource];

    /// <summary>The one of those that is a directory of the tree's source.</summary>
    public const string ProjectSource = "SOURCE_DIR";

    /// <summary>Those of <see cref="Places"/> that are a directory of the tree's source, where a file read stands, not of what is built of it.</summary>
    public static IReadOnlyList<string> OfSource { get; } =
        ["CMAKE_CURRENT_FUNCTION_LIST_DIR", "CMAKE_CURRENT_LIST_DIR", "CMAKE_CURRENT_SOURCE_DIR", "CMAKE_HOME_DIRECTORY", "CMAKE_SOURCE_DIR"];

    /// <summary>The variables of CMake's own that hold a full path, and nothing else but none, as the manual says of each: no file tells which.</summary>
    public static IReadOnlyList<string> Places { get; } =
    [
        "CMAKE_BINARY_DIR", "CMAKE_COMMAND", "CMAKE_CTEST_COMMAND", "CMAKE_CURRENT_BINARY_DIR", "CMAKE_CURRENT_FUNCTION_LIST_DIR",
        "CMAKE_CURRENT_FUNCTION_LIST_FILE", "CMAKE_CURRENT_LIST_DIR", "CMAKE_CURRENT_LIST_FILE", "CMAKE_CURRENT_SOURCE_DIR",
        "CMAKE_HOME_DIRECTORY", "CMAKE_PARENT_LIST_FILE", "CMAKE_SOURCE_DIR",
    ];

    /// <summary>
    /// Those of <see cref="Places"/> CMake sets on entering a directory, the top's and each <c>add_subdirectory</c> enters, a
    /// full path in every one (cmake-variables(7); cmStateSnapshot.cxx): the top of the source and build trees, and the
    /// current source and build directories - never none to a read of a directory's CMakeLists.txt in statement order from
    /// its start - an included file's holding none - up to what can take one away, as where a project stands is after its
    /// <c>project()</c> (<see cref="CMakeFile"/>'s one reading of it); a read elsewhere, or of the cache (<c>$CACHE{}</c>),
    /// which CMake does not give them in, can be of none.
    /// </summary>
    public static IReadOnlyList<string> AlwaysSet { get; } = ["CMAKE_BINARY_DIR", "CMAKE_CURRENT_BINARY_DIR", "CMAKE_CURRENT_SOURCE_DIR", "CMAKE_SOURCE_DIR"];

    /// <summary>
    /// Whether CMake, or a module of its, can give the variable <paramref name="name"/> a value whatever the tree's files say:
    /// not so of what <c>project()</c> does, which is what its call says, nor of one that holds a path alone
    /// (<see cref="Places"/>), whose value the files' reader gives it (<see cref="CMakeFile"/>).
    /// </summary>
    /// <param name="name">The variable's name.</param>
    public static bool Gives(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return Names.Contains(name)
            || (Beginnings.Any(begins => name.StartsWith(begins, StringComparison.OrdinalIgnoreCase)) && !IsTopProjects(name) && !Places.Contains(name));
    }

    /// <summary>Whether a name is of a variable that holds what the project at the top says of itself.</summary>
    private static bool IsTopProjects(string name)
        => name.StartsWith(OfTopProject, StringComparison.Ordinal)
            && name[OfTopProject.Length..] is var of
            && (of == Name || ProjectWords.Contains(of) || VersionParts.Contains(of));
}
