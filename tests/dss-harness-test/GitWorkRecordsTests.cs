using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;

namespace DssHarness.Tests;

/// <summary>How long the record of what a process's launches write stands in the account's file, and who reads it (<see cref="GitWorkRecords"/>).</summary>
public sealed class GitWorkRecordsTests
{
    /// <summary>
    /// A process that ends takes its own record out, and the one a killed process left, and no other's; one that wrote none leaves the
    /// file as it is, and one that cannot be read stays byte for byte. Red where the record of a run that was stopped stays.
    /// </summary>
    [Fact]
    public void AProcessThatEnds_TakesItsRecordOut_AndTheDeadOnes()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var running = new HashSet<int> { 11, 12, 13 };
        var file = temp.Combine("account", GitWorkRecords.FileName);

        GitWorkRecords Of(int id) => new(harness.FileSystem, new GitMirrorTests.Launching(id, running), file);

        GitWorkRecords[] each = [Of(11), Of(12), Of(13)];
        Assert.All(each, records => records.Record([], [temp.Combine("written")]));
        _ = running.Remove(12);

        each[0].Leave();
        Assert.Equal([13], JsonNode.Parse(File.ReadAllText(file))!["records"]!.AsArray().Select(record => record!["processId"]!.GetValue<int>()));

        var stands = File.ReadAllBytes(file);
        Of(14).Leave();
        Assert.Equal(stands, File.ReadAllBytes(file));

        // A place on the way that cannot be told as the file is written keeps it there, and never takes the place of the command's own end.
        var untold = new GitWorkRecords(new UntoldAsItWrites(harness.FileSystem), new GitMirrorTests.Launching(13, running), file);
        Assert.IsType<UntoldPathException>(untold.Leave());
        Assert.Equal(stands, File.ReadAllBytes(file));

        const string Newer = """{"records":[{"ofANewerBuild":true}]}""";
        File.WriteAllText(file, Newer);
        each[2].Leave();
        Assert.Equal(Newer, File.ReadAllText(file));
    }

    /// <summary>A file system that cannot tell where a file leads as it writes one.</summary>
    private sealed class UntoldAsItWrites(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken) => throw new UntoldPathException(path, path, UntoldPast.Why);
    }
}
