using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core;
using DssHarness.Core.Application;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>What an extract holds is looked over once for the bytes it is kept as, and each other bytes are looked over whole, whoever wrote them.</summary>
public sealed class CodebaseGraphExtractSoundTests
{
    private static readonly string Blob = new('a', 40);

    /// <summary>
    /// An extract read back by the process that wrote it is not looked over again: its read takes the steps a read by another process takes, less just those
    /// of the look at all it holds. One a process read and found sound is not looked over by its next read either. Red where a read looks an extract over each time.
    /// </summary>
    [Fact]
    public void AnExtract_IsLookedOverOnce_ByTheProcessThatWroteIt_AndByOneThatReadIt()
    {
        using var directory = new TempDirectory();
        var (writer, file) = Store(directory);
        var (another, _) = Store(directory);
        var extract = Extract();

        writer.WriteGraphExtract(file, Stored(extract));

        var look = Work.Counted(() => Assert.Null((extract with { }).Problem("toy", 40)));
        var own = Work.Counted(() => Sound(writer, file));
        var first = Work.Counted(() => Sound(another, file));
        var second = Work.Counted(() => Sound(another, file));

        Assert.True(look >= 40, $"a look at 40 nodes took {look} steps");
        Assert.Equal((first, own), (own + look, second));
    }

    /// <summary>
    /// One whose file another program wrote over, sound as JSON and unsound as an extract, does not read by the process that wrote the one before it,
    /// told why as any process tells it; and the first one's bytes, put back, read again. Red where a read trusts the place, or the file's name, for its bytes.
    /// </summary>
    [Fact]
    public void AnExtractWrittenOverFromOutside_IsLookedOverWhole_AndRefused()
    {
        using var directory = new TempDirectory();
        var (writer, file) = Store(directory);
        var (another, _) = Store(directory);

        writer.WriteGraphExtract(file, Stored(Extract()));
        Sound(writer, file);

        var written = File.ReadAllBytes(file);
        var record = JsonNode.Parse(CodebaseGraphTree.ExtractText(file))!;
        record["extract"]!["imports"]![0]!["line"] = 41;

        using (var over = new GZipStream(File.Create(file), CompressionMode.Compress))
        {
            over.Write(Encoding.UTF8.GetBytes(record.ToJsonString()));
        }

        for (var read = 0; read < 2; read++)
        {
            Assert.Null(writer.ReadGraphExtract(file, out var own, out _));
            Assert.Null(another.ReadGraphExtract(file, out var others, out _));
            Assert.StartsWith("an import of 'lib': ", own, StringComparison.Ordinal);
            Assert.Equal(others, own);
        }

        File.WriteAllBytes(file, written);
        Sound(writer, file);
    }

    /// <summary>
    /// What is known of an extract is known of that very one: a copy with something else in it is looked over, and so is the same one asked as another
    /// implementation's or as a shorter file's. Red where a copy takes what was found of the one it was made of.
    /// </summary>
    [Fact]
    public void AnExtractFoundSound_SaysNothingOfACopyOfIt_NorOfItselfAsAnothers()
    {
        var extract = Extract();

        Assert.Null(extract.Problem("toy", 40));
        Assert.Equal(0, Work.Counted(() => Assert.Null(extract.Problem("toy", 40))));
        Assert.StartsWith("an import of 'lib': ", (extract with { Imports = [new ExtractImport(CodeImportForms.Scope, "lib", 41)] }).Problem("toy", 40), StringComparison.Ordinal);
        Assert.NotNull(extract.Problem("toy", 39));
        Assert.NotNull(extract.Problem("other", 40));
        Assert.Null(extract.Problem("toy", 40));
    }

    private static FileExtract Extract()
        => new FileExtract([.. Enumerable.Range(0, 40).Select(at => new ExtractNode($"toy:N{at}", CodeNodeKinds.Type, $"N{at}", $"N{at}", at + 1, at + 1, $"class N{at}"))])
        {
            Imports = [new ExtractImport(CodeImportForms.Scope, "lib", 1)],
        }.WithDigests(string.Concat(Enumerable.Range(0, 40).Select(at => $"class N{at}\n")));

    private static CodeGraphStoredExtract Stored(FileExtract extract) => new(CodeGraphManifest.CurrentSchema, "toy", 1, Blob, "src/a.toy", 40, extract);

    private static void Sound(OrchestrationStore store, string file)
    {
        Assert.NotNull(store.ReadGraphExtract(file, out var unread, out _));
        Assert.Null(unread);
    }

    /// <summary>A store of its own over <paramref name="directory"/>, as another process has one, and where the extract is kept.</summary>
    private static (OrchestrationStore Store, string File) Store(TempDirectory directory)
    {
        var harness = new HarnessFactory();
        var layout = CodebaseGraphTree.RecordLess(new HarnessLayout(directory.Path, directory.Path), "run");
        return (new OrchestrationStore(harness.FileSystem, harness.Output), layout.GraphExtractFile(CodeGraphIds.ExtractName(Blob, "src/a.toy", "toy", 1)));
    }
}
