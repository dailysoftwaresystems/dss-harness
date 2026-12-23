using DssHarness.Core.Projects;

namespace DssHarness.Tests;

/// <summary>Which files are solutions of .NET's, by their names.</summary>
public sealed class SolutionFileTests
{
    /// <summary>
    /// A solution of either format, and a filter of one, is told by what its name ends with, as MSBuild tells it: in capitals
    /// too where the system compares paths in any letter case, and as it is written on Linux.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="solution">Whether it is one, where its name is compared in any letter case.</param>
    /// <param name="filter">Whether it is a filter of one, likewise.</param>
    /// <param name="written">Whether its name is written in the case MSBuild compares it with.</param>
    [Theory]
    [InlineData("App.sln", true, false, true)]
    [InlineData("src/App.slnx", true, false, true)]
    [InlineData("App.slnf", true, true, true)]
    [InlineData("App.SLN", true, false, false)]
    [InlineData("App.Slnf", true, true, false)]
    [InlineData("App.csproj", false, false, true)]
    [InlineData("App.sln.props", false, false, true)]
    public void ASolution_IsToldByItsNameAsMSBuildTellsIt(string file, bool solution, bool filter, bool written)
    {
        var alike = written || !OperatingSystem.IsLinux();

        Assert.Equal(solution && alike, SolutionFile.IsSolution(file));
        Assert.Equal(filter && alike, SolutionFile.IsFilter(file));
    }
}
