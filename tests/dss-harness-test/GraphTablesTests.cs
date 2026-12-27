using System.Text;
using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>A file of sorted tables read by place: what is written is found, a lookup reads its way alone, and a file that is not whole answers nothing.</summary>
public sealed class GraphTablesTests
{
    /// <summary>Every entry written is found by its key and met in order, one longer than a block and one of no bytes among them; a key not written is not found, before the first, between two and after the last.</summary>
    [Fact]
    public void WhatIsWritten_IsFound_AndMetInOrder()
    {
        using var kit = new Kit();
        var texts = Enumerable.Range(0, 20_000).Select(at => $"csharp:Demo.Type{at:D5}.Member").Append("z").Append(string.Empty)
            .ToDictionary(key => key, key => key == "z" ? new string('v', 100_000) : key.Length == 0 ? string.Empty : $"value of {key}", StringComparer.Ordinal);
        kit.Write(writer =>
        {
            writer.Table("texts", texts.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => Entry(GraphTablesForm.Key(entry.Key), entry.Value)));
            writer.Table("numbers", Enumerable.Range(0, 70_000).Select(at => Entry(GraphTablesForm.Key(at), $"{at}")));
            writer.Table("none", []);
        });

        var tables = kit.Open();

        Assert.Equal("made of this", tables.Head);
        Assert.Equal((texts.Count, 70_000, 0, 0), (tables.Count("texts"), tables.Count("numbers"), tables.Count("none"), tables.Count("unwritten")));
        Assert.All(texts, entry => Assert.Equal(entry.Value, Text(tables.Find("texts", GraphTablesForm.Key(entry.Key)))));
        Assert.Equal(texts.Keys.Order(StringComparer.Ordinal), tables.Each("texts").Select(entry => Encoding.UTF8.GetString(entry.Key)));
        Assert.Equal(Enumerable.Range(0, 70_000).Select(at => $"{at}"), tables.Each("numbers").Select(entry => Text(entry.Value)));
        Assert.All(["csharp:Demo.Type00000.Membe", "csharp:Demo.Type10000.Membes", "zz"], key => Assert.Null(tables.Find("texts", GraphTablesForm.Key(key))));
        Assert.Null(tables.Find("numbers", GraphTablesForm.Key(70_000)));
        Assert.Null(tables.Find("none", GraphTablesForm.Key(0)));
        Assert.Empty(tables.Each("none"));
    }

    /// <summary>A lookup reads the blocks on its way alone, a block a level: a table ten times as long costs it at most one level more, and the same lookup again reads nothing.</summary>
    [Fact]
    public void ALookup_ReadsItsWayAlone_HoweverLongTheTable()
    {
        long Cost(int entries)
        {
            using var kit = new Kit();
            kit.Write(writer => writer.Table("numbers", Enumerable.Range(0, entries).Select(at => Entry(GraphTablesForm.Key(at), $"value {at}"))));
            var tables = kit.Open();
            var before = tables.BytesRead;
            Assert.Equal($"value {entries / 3}", Text(tables.Find("numbers", GraphTablesForm.Key(entries / 3))));
            var cost = tables.BytesRead - before;
            _ = tables.Find("numbers", GraphTablesForm.Key(entries / 3));
            Assert.Equal(cost, tables.BytesRead - before);
            return cost;
        }

        var (small, large) = (Cost(20_000), Cost(200_000));

        Assert.InRange(large, 1, small + GraphTablesForm.BlockBytes + 1);
        Assert.InRange(large, 1, 4 * GraphTablesForm.BlockBytes);
    }

    /// <summary>
    /// A file cut short anywhere, or with any one byte changed, never answers otherwise than the whole one: it does not open, or
    /// the read that meets the block raises. Red where a block's digest, or the end's own, is not checked.
    /// </summary>
    [Fact]
    public void AFileThatIsNotWhole_IsNeverReadAsWhatItDoesNotSay()
    {
        using var kit = new Kit();
        kit.Write(writer => writer.Table("numbers", Enumerable.Range(0, 5_000).Select(at => Entry(GraphTablesForm.Key(at), $"value {at}"))));
        var whole = File.ReadAllBytes(kit.File);
        var step = Math.Max(1, whole.Length / 97);

        for (var at = 0; at < whole.Length; at += step)
        {
            File.WriteAllBytes(kit.File, whole[..at]);
            Assert.Throws<InvalidDataException>(Read);

            var changed = whole.ToArray();
            changed[at] ^= 0x20;
            File.WriteAllBytes(kit.File, changed);
            Assert.Throws<InvalidDataException>(Read);
        }

        File.WriteAllBytes(kit.File, [.. whole[..^12], .. BitConverter.GetBytes(GraphTablesForm.Revision + 1), .. whole[^8..]]);
        Assert.Contains($"its form is of revision {GraphTablesForm.Revision + 1}, and this build reads {GraphTablesForm.Revision}", Assert.Throws<InvalidDataException>(Read).Message, StringComparison.Ordinal);

        File.WriteAllBytes(kit.File, whole);
        Read();

        void Read()
        {
            var tables = kit.Open();
            Assert.Equal(5_000, tables.Each("numbers").Count());
        }
    }

    /// <summary>A table is written in the order of its keys, each once, and one time: what would not be found again is refused as it is written.</summary>
    [Fact]
    public void ATableOutOfOrder_IsRefused()
    {
        using var stream = new MemoryStream();
        var writer = new GraphTablesWriter(stream);
        writer.Table("a", [Entry(GraphTablesForm.Key(1), "x")]);

        Assert.Throws<ArgumentException>(() => writer.Table("a", []));
        Assert.Throws<ArgumentException>(() => writer.Table("b", [Entry(GraphTablesForm.Key(2), "x"), Entry(GraphTablesForm.Key(2), "y")]));
        Assert.Throws<ArgumentException>(() => writer.Table("c", [Entry(GraphTablesForm.Key(2), "x"), Entry(GraphTablesForm.Key(1), "y")]));
    }

    /// <summary>
    /// A table made before its place is known (<see cref="GraphTableMaker"/>) is, put in the file, the very bytes its entries given to the writer are: of none, of one block, of
    /// several levels, of entries longer than a block, after another table; and an entry out of order is refused, and a table's name taken once.
    /// </summary>
    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 10)]
    [InlineData(40, 10)]
    [InlineData(300, 40_000)]
    [InlineData(200_000, 60)]
    public void ATableMadeApart_IsTheVeryBytesOfOneWrittenAsItsEntriesCome(int entries, int bytes)
    {
        KeyValuePair<byte[], byte[]>[] all = [.. Enumerable.Range(0, entries).Select(at => Entry(GraphTablesForm.Key(at), $"{at} {new string((char)('a' + (at % 26)), at % 7 == 0 ? bytes : bytes / 2)}"))];

        Assert.Equal(Bytes(writer => writer.Table("table", all)), Bytes(writer => writer.Table("table", Made(all))));
        Assert.Throws<ArgumentException>(() => Bytes(writer => writer.Table("before", Made(all))));
        Assert.Throws<ArgumentException>(() => Made([Entry(GraphTablesForm.Key(1), "one"), Entry(GraphTablesForm.Key(1), "again")]));

        static GraphTableMade Made(IEnumerable<KeyValuePair<byte[], byte[]>> given)
        {
            var maker = new GraphTableMaker("table");

            foreach (var (key, value) in given)
            {
                maker.Put(key, value);
            }

            return maker.Made();
        }

        static byte[] Bytes(Action<GraphTablesWriter> table)
        {
            using var held = new MemoryStream();
            var writer = new GraphTablesWriter(held);
            writer.Table("before", [Entry(GraphTablesForm.Key(7), "seven")]);
            table(writer);
            writer.End("made of this");
            return held.ToArray();
        }
    }

    private static KeyValuePair<byte[], byte[]> Entry(byte[] key, string value) => new(key, Encoding.UTF8.GetBytes(value));

    private static string? Text(ReadOnlyMemory<byte>? value) => value is { } held ? Encoding.UTF8.GetString(held.Span) : null;

    private sealed class Kit : IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly HarnessFactory _harness = new();

        public string File => _temp.Combine("lookups.bin");

        public void Write(Action<GraphTablesWriter> tables)
        {
            using var stream = System.IO.File.Create(File);
            var writer = new GraphTablesWriter(stream);
            tables(writer);
            writer.End("made of this");
        }

        public GraphTables Open() => new(_harness.FileSystem, File);

        public void Dispose() => _temp.Dispose();
    }
}
