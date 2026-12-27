using DssHarness.Core.Codebase.MSBuild;

namespace DssHarness.Tests;

/// <summary>
/// Which functions an MSBuild file calls that may read by the folder MSBuild stands in (<see cref="CSharpFunctions.ReadsByFolder"/>). One taken for none that may has a project asked of the program answered by another folder's file; one taken for one that may has every
/// project referred to evaluated anew for each that refers to it.
/// </summary>
public sealed class CSharpFunctionsFolderTests
{
    /// <summary>What only computes reads by no folder: what the SDK's workload manifests call, a text's and a version's, a path's text, and a search upward from the file's own folder, in the spellings its documentation gives.</summary>
    [Theory]
    [InlineData("<Project><PropertyGroup><A>$(B.Trim())</A></PropertyGroup></Project>")]
    [InlineData("<ImportGroup Condition=\"'$(TargetPlatformIdentifier)' == 'ios' and $([MSBuild]::VersionGreaterThanOrEquals($(TargetFrameworkVersion), '11.0')) and !$([MSBuild]::IsOSPlatform('linux'))\" />")]
    [InlineData("$([MSBuild]::IsOsPlatform(`Windows`)) $([msbuild]::versionequals('$(TargetFrameworkVersion)', '10.0'))")]
    [InlineData("$([MSBuild]::GetTargetFrameworkIdentifier('$(TargetFramework)')) $([MSBuild]::Add($(A), 1)) $([MSBuild]::ValueOrDefault('$(A)', 'b'))")]
    [InlineData("$([System.String]::IsNullOrEmpty('$(A)')) $([System.Version]::Parse('$(A)').Major) $([System.OperatingSystem]::IsWindows())")]
    [InlineData("$([System.IO.Path]::Combine('$(MSBuildThisFileDirectory)', 'a')) $([System.IO.Path]::GetFileName('$(A)'))")]
    [InlineData("<Import Project=\"$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))\" />")]
    [InlineData("<Import Project=\"$([MSBuild]::GetPathOfFileAbove(Directory.Build.props, $(MSBuildThisFileDirectory)..))\" />")]
    [InlineData("$([MSBuild]::GetPathOfFileAbove('Directory.Build.props')) $([MSBuild]::GetDirectoryNameOfFileAbove('$(MSBuildThisFileDirectory)', 'a.txt'))")]
    [InlineData("$([MSBuild]::EnsureTrailingSlash('$(A)')) $([System.Environment]::GetFolderPath(SpecialFolder.UserProfile)) $([MSBuild]::GetRegistryValue('HKEY_CURRENT_USER\\\\A', 'B'))")]
    [InlineData("$([MSBuild]::GetPathOfFileAbove('$(Name)'))")]
    public void AFunctionThatOnlyComputes_ReadsByNoFolder(string text) => Assert.False(CSharpFunctions.ReadsByFolder(text));

    /// <summary>Every other may: one that is given a path, one that looks upward from a folder a value names, one in the words of one that only computes, one it does not know, and a call it cannot read.</summary>
    [Theory]
    [InlineData("$([System.IO.File]::Exists('near.txt'))")]
    [InlineData("$([System.IO.Path]::GetFullPath('.'))")]
    [InlineData("$([System.IO.Directory]::GetFiles('.'))")]
    [InlineData("$([MSBuild]::NormalizePath('a', 'b'))")]
    [InlineData("$([MSBuild]::NormalizeDirectory('a'))")]
    [InlineData("$([MSBuild]::MakeRelative('a', 'b'))")]
    [InlineData("$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '..'))")]
    [InlineData("$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(Root)$(MSBuildThisFileDirectory)'))")]
    [InlineData("$([MSBuild]::getpathoffileabove('Directory.Build.props'))")]
    [InlineData("$([MSBuild]::GetPathOfFileAbove('Directory.Build.props'")]
    [InlineData("$([MSBuild]::GetDirectoryNameOfFileAbove('.', 'a.txt'))")]
    [InlineData("$([MSBuild]::VersionEquals($([System.IO.File]::ReadAllText('version.txt')), '1.0'))")]
    [InlineData("$([MSBuild]::VersionEquals('1.0', '1.0')) $([System.IO.File]::AppendAllText('a', 'b'))")]
    [InlineData("$([System.Environment]::CurrentDirectory)")]
    [InlineData("$([System.IO.Path]::GetRelativePath('a', 'b'))")]
    [InlineData("$([System.IO.Directory]::GetParent('a'))")]
    [InlineData("$([System.Guid]::NewGuid())")]
    [InlineData("$([MSBuild]::NotYetMade('a'))")]
    [InlineData("$([Contoso.Tasks]::VersionEquals('1.0', '1.0'))")]
    [InlineData("$([System.String, mscorlib]::Copy('a'))")]
    [InlineData("]::")]
    public void AnyOtherFunction_MayReadByTheFolder(string text) => Assert.True(CSharpFunctions.ReadsByFolder(text));
}
