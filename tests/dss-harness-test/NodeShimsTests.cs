using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>What a batch file a package manager wrote is read as: the script Node.js runs, from the exact forms npm's and pnpm's writers give, and nothing from any other.</summary>
public sealed class NodeShimsTests
{
    /// <summary>The file npm writes in <c>node_modules\.bin</c>, and beside <c>npm.cmd</c> for a package installed for the user.</summary>
    /// <param name="script">The script, from the file's directory.</param>
    internal static string ByNpm(string script)
        => "@ECHO off\r\nGOTO start\r\n:find_dp0\r\nSET dp0=%~dp0\r\nEXIT /b\r\n:start\r\nSETLOCAL\r\nCALL :find_dp0\r\n\r\nIF EXIST \"%dp0%\\node.exe\" (\r\n  SET \"_prog=%dp0%\\node.exe\"\r\n) ELSE (\r\n"
            + "  SET \"_prog=node\"\r\n  SET PATHEXT=%PATHEXT:;.JS;=;%\r\n)\r\n\r\nendLocal & goto #_undefined_# 2>NUL || title %COMSPEC% & \"%_prog%\"  \"%dp0%\\" + script + "\" %*\r\n";

    /// <summary>The file pnpm writes, and corepack's.</summary>
    /// <param name="script">The script, from the file's directory.</param>
    /// <param name="modules">What it puts before <c>NODE_PATH</c>; null for none.</param>
    internal static string ByPnpm(string script, string? modules = null)
        => "@SETLOCAL\r\n" + (modules is null ? string.Empty : $"@IF NOT DEFINED NODE_PATH (\r\n  @SET \"NODE_PATH={modules}\"\r\n) ELSE (\r\n  @SET \"NODE_PATH={modules};%NODE_PATH%\"\r\n)\r\n")
            + $"@IF EXIST \"%~dp0\\node.exe\" (\r\n  \"%~dp0\\node.exe\"  \"%~dp0\\{script}\" %*\r\n) ELSE (\r\n  @SET PATHEXT=%PATHEXT:;.JS;=;%\r\n  node  \"%~dp0\\{script}\" %*\r\n)\r\n";

    /// <summary>Each form names its script from the file's own directory, and pnpm's says what it puts before <c>NODE_PATH</c>.</summary>
    [Fact]
    public void AFileAPackageManagerWrote_NamesTheScriptNodeRuns()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows starts a batch file.");
        const string File = @"C:\p\node_modules\.bin\eslint.cmd";

        Assert.Equal(new NodeShim(@"C:\p\node_modules\eslint\bin\eslint.js", null), NodeShims.Read(File, ByNpm(@"..\eslint\bin\eslint.js")));
        Assert.Equal(new NodeShim(@"C:\p\node_modules\eslint\bin\eslint.js", null), NodeShims.Read(File, ByPnpm(@"..\eslint\bin\eslint.js")));
        Assert.Equal(new NodeShim(@"C:\p\node_modules\eslint\bin\eslint.js", @"C:\p\a;C:\p\b"), NodeShims.Read(File, ByPnpm(@"..\eslint\bin\eslint.js", @"C:\p\a;C:\p\b")));
        Assert.Equal(@"C:\p\node_modules\eslint\bin\eslint.js", NodeShims.Read(File, ByNpm(@"..\eslint\bin\eslint.js").Replace("\r\n", "\n", StringComparison.Ordinal))?.Script);
    }

    /// <summary>One letter otherwise and nothing is read of it: another program, a word of its own, a line more, a letter cmd reads, or a script from elsewhere.</summary>
    [Fact]
    public void AnyOtherBatchFile_SaysNothing()
    {
        const string File = @"C:\p\node_modules\.bin\eslint.cmd";
        var npm = ByNpm(@"..\e\e.js");
        var pnpm = ByPnpm(@"..\e\e.js", @"C:\a");

        Assert.All(
            [
                string.Empty, " %*", "\" %*\n", "\"\" %*\n", "@echo off\r\n", "@node \"%~dp0\\..\\e\\e.js\" %*\r\n",
                npm.Replace("_prog=node\"", "_prog=sh\"", StringComparison.Ordinal),
                npm.Replace("%_prog%\"  ", "%_prog%\" --inspect ", StringComparison.Ordinal),
                npm.Replace("SETLOCAL\r\n", "SETLOCAL\r\ncalc.exe\r\n", StringComparison.Ordinal),
                npm + "calc.exe\r\n",
                npm.Replace(" %*", " --fix %*", StringComparison.Ordinal),
                ByNpm(@"..\%X%\e.js"),
                ByNpm(@"C:\e.js"),
                npm.Replace("\"%dp0%\\..\\e\\e.js\"", "\"C:\\e.js\"", StringComparison.Ordinal),
                pnpm.Replace("  node  ", "  sh  ", StringComparison.Ordinal),
                pnpm.Replace("@SETLOCAL\r\n", "@SETLOCAL\r\n@SET \"PATH=C:\\x:%PATH%\"\r\n", StringComparison.Ordinal),
                pnpm.Replace("NODE_PATH=C:\\a\"", "NODE_PATH=C:\\b\"", StringComparison.Ordinal),
                ByPnpm(@"..\e\e.js", @"%X%"),
            ],
            text => Assert.Null(NodeShims.Read(File, text)));
    }

    /// <summary>The file npm writes for a package's program that no Node.js runs, as pnpm's own from 12 on.</summary>
    /// <param name="program">The program, from the file's directory.</param>
    internal static string ByNpmAlone(string program)
        => "@ECHO off\r\nGOTO start\r\n:find_dp0\r\nSET dp0=%~dp0\r\nEXIT /b\r\n:start\r\nSETLOCAL\r\nCALL :find_dp0\r\n\"%dp0%\\" + program + "\"   %*\r\n";

    /// <summary>That file names the program it starts by itself, with the end cmd finds it by; one letter otherwise, or a file that starts Node.js, and nothing is read of it.</summary>
    [Fact]
    public void AFileThatStartsAProgramItself_NamesIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows starts a batch file.");
        const string File = @"C:\p\npm\pnpm.cmd";
        var written = ByNpmAlone(@"node_modules\pnpm\pnpm");

        Assert.Equal(@"C:\p\npm\node_modules\pnpm\pnpm.exe", NodeShims.ReadProgram(File, written));
        Assert.Equal(@"C:\p\npm\node_modules\pnpm\pnpm.exe", NodeShims.ReadProgram(File, ByNpmAlone(@"node_modules\pnpm\pnpm.exe")));
        Assert.Null(NodeShims.Read(File, written));
        Assert.All(
            [
                string.Empty, ByNpm(@"..\e\e.js"), ByPnpm(@"..\e\e.js"), ByNpmAlone(@"C:\e"), ByNpmAlone(@"%X%\e"), ByNpmAlone("a\" \"b"), written + "calc.exe\r\n",
                written.Replace("   %*", " --fix %*", StringComparison.Ordinal), written.Replace("SETLOCAL\r\n", "SETLOCAL\r\ncalc.exe\r\n", StringComparison.Ordinal),
            ],
            text => Assert.Null(NodeShims.ReadProgram(File, text)));
    }
}
