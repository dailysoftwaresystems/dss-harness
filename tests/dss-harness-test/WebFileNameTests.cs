using DssHarness.Core.FileSystem;
using DssHarness.Core.Web;

namespace DssHarness.Tests;

/// <summary>The name a downloaded file is kept by, made of what a stranger called it.</summary>
public sealed class WebFileNameTests
{
    private static readonly string Hash = FileContentHash.OfText("what the file holds");

    /// <summary>
    /// A name is its last part alone, of which only letters, digits, dots, underscores and dashes are kept, each run of
    /// anything else one dash, with no dot or dash at either end; one nothing is left of is no name.
    /// </summary>
    [Theory]
    [InlineData("tool.zip", "tool.zip")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData(@"..\..\Windows\win.ini", "win.ini")]
    [InlineData(@"C:\a\b.txt", "b.txt")]
    [InlineData("a.txt:stream", "a.txt-stream")]
    [InlineData("name.txt. . ", "name.txt")]
    [InlineData("my report (1).pdf", "my-report-1-.pdf")]
    [InlineData("a\u0000\r\n\u001b[31mb.txt", "a-31mb.txt")]
    [InlineData("exe.\u202Etxt.cod", "exe.-txt.cod")]
    [InlineData("-rf", "rf")]
    [InlineData(".env", "env")]
    [InlineData("$(id)`x`;&|.sh", "id-x-.sh")]
    [InlineData("..", "")]
    [InlineData("\u202E", "")]
    [InlineData("a/", "")]
    public void AStrangersName_IsKeptOnlyInWhatEveryToolTakes(string given, string kept)
        => Assert.Equal(kept, WebFileName.Kept(given));

    /// <summary>Windows gives a device no file of a name the hash begins, whatever follows it.</summary>
    [Theory]
    [InlineData("CON")]
    [InlineData("nul.txt")]
    [InlineData("COM1")]
    public void ADevicesName_IsNoDevicesOnceKept(string given)
    {
        var name = Of("https://example.com/", $"attachment; filename=\"{given}\"");

        Assert.Equal($"{Hash[..32]}-{given}", name);
        Assert.Null(DssHarness.Core.Agents.Runtime.ConfinedPaths.DeviceStem(name));
    }

    /// <summary>The server's name stands before the address's, its encoded form before its plain one; one that does not read, or of which nothing is left, gives way.</summary>
    [Theory]
    [InlineData("https://example.com/v1/tool.tgz?x=/y.zip#z", null, "tool.tgz")]
    [InlineData("https://example.com/a%2F..%2Fb%20c.txt", null, "b-c.txt")]
    [InlineData("https://example.com/", null, "download")]
    [InlineData("https://example.com/get", "attachment; filename=\"a.zip\"", "a.zip")]
    [InlineData("https://example.com/get", "attachment; filename=\"a.zip\"; filename*=UTF-8''b%2Fc.zip", "c.zip")]
    [InlineData("https://example.com/get", "attachment", "get")]
    [InlineData("https://example.com/get", "attachment; filename=\"..\"", "get")]
    [InlineData("https://example.com/get", ";;;", "get")]
    public void TheName_IsTheServers_ElseTheAddresss_ElseDownload(string address, string? disposition, string kept)
        => Assert.Equal($"{Hash[..32]}-{kept}", Of(address, disposition));

    /// <summary>A name that holds a secret of the run's is not kept.</summary>
    [Fact]
    public void ANameHoldingASecret_IsNotKept()
        => Assert.Equal(
            $"{Hash[..32]}-get",
            WebFileName.Of(Hash, "https://example.com/get", Headers("attachment; filename=\"tok123.zip\""), text => text.Contains("tok123", StringComparison.Ordinal)));

    /// <summary>A name longer than a file system holds is cut to what it holds after the hash, its ending kept where it is one.</summary>
    [Fact]
    public void ANameTooLong_IsCutToWhatAFileSystemHolds_ItsEndingKept()
    {
        var ending = Of("https://example.com/" + new string('a', 400) + ".zip", null);
        var none = Of("https://example.com/a." + new string('b', 400), null);

        Assert.Equal($"{Hash[..32]}-{new string('a', 218)}.zip", ending);
        Assert.Equal($"{Hash[..32]}-a.{new string('b', 220)}", none);
        Assert.Equal((255, 255), (ending.Length, none.Length));
    }

    private static string Of(string address, string? disposition) => WebFileName.Of(Hash, address, Headers(disposition), _ => false);

    private static Dictionary<string, string> Headers(string? disposition)
        => disposition is null ? [] : new(StringComparer.OrdinalIgnoreCase) { ["Content-Disposition"] = disposition };
}
