using System.Buffers.Binary;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

/// <summary>
/// The names an object file gives other objects and takes of them, read of its own table of symbols: ELF's, Mach-O's of one machine, and COFF's, large objects' too. One that
/// holds a compiler's own code in place of a machine's, to be made as it is linked, or of any other form, is not read.
/// </summary>
/// <param name="Defines">Each name it gives.</param>
/// <param name="Needs">Each it takes.</param>
/// <param name="Weak">Each of <paramref name="Needs"/> that COFF's stands in for weakly, by another of its own: a library's object is taken in for it, and one that gives it outright may be taken too.</param>
internal sealed record ObjectSymbols(IReadOnlySet<string> Defines, IReadOnlySet<string> Needs, IReadOnlySet<string> Weak)
{
    private static readonly Guid Large = new("D1BAA1C7-BAEE-4ba9-AF20-FAF66AA4DCB8");

    /// <summary>What the object at <paramref name="path"/> says; <see langword="null"/> where it cannot be read, or is of no form read here.</summary>
    internal static ObjectSymbols? Read(IFileSystem files, string path) => Read(files, path, static held => Of(held));

    /// <summary>What a library the build does not make takes of who links it, all its objects together; <see langword="null"/> where it cannot be read, or holds one that cannot.</summary>
    internal static IReadOnlySet<string>? NeedsOfLibrary(IFileSystem files, string path)
    {
        // GNU's linker takes a text in a library's place, which names the libraries it stands for.
        IReadOnlyList<string> stood = [];
        var needs = Read(files, path, held =>
        {
            stood = held.StartsWith("/* GNU ld script"u8) ? [.. Encoding.UTF8.GetString(held).Split([' ', '\n', '\t', '(', ')', ','], StringSplitOptions.RemoveEmptyEntries).Where(word => word[0] == '/' && word.Contains('.', StringComparison.Ordinal))] : [];
            return stood.Count > 0 ? new HashSet<string>() : NeedsOf(held);
        });

        foreach (var library in stood)
        {
            if (Read(files, library, static held => NeedsOf(held)) is not { } more)
            {
                return null;
            }

            needs = needs!.Union(Work.Each(more)).ToHashSet(StringComparer.Ordinal);
        }

        return needs;
    }

    private delegate T? Reader<T>(ReadOnlySpan<byte> held);

    private static T? Read<T>(IFileSystem files, string path, Reader<T> reader)
        where T : class
    {
        try
        {
            using var stream = files.OpenRead(path);
            using var held = new MemoryStream();
            stream.CopyTo(held);
            return reader(held.GetBuffer().AsSpan(0, (int)held.Length));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>What <paramref name="held"/>, an object's bytes, says.</summary>
    /// <param name="held">Its bytes.</param>
    /// <param name="needsAlone">
    /// Whether only what it needs is asked, as of an object in a library the build does not make: one of ARM64EC or ARM64X is read so alone. It gives <c>foo</c> as a weak name for <c>#foo</c>, which
    /// reads as a need, so of the project's own what it gives would not be known, and it says nothing.
    /// </param>
    internal static ObjectSymbols? Of(ReadOnlySpan<byte> held, bool needsAlone = false)
    {
        try
        {
            return held.StartsWith("\u007fELF"u8) ? OfElf(held)
                : held.Length > 32 && BinaryPrimitives.ReadUInt32LittleEndian(held) == 0xfeedfacf ? OfMachO(held)
                : OfCoff(held, needsAlone);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            // A table that leads past the file's end.
            return null;
        }
    }

    /// <summary>What <paramref name="held"/>, a library's bytes, takes: a shared one of ELF's by the names it leaves to who loads it, and an archive by each of its objects.</summary>
    internal static IReadOnlySet<string>? NeedsOf(ReadOnlySpan<byte> held)
    {
        if (!held.StartsWith("!<arch>\n"u8))
        {
            return Of(held)?.Needs;
        }

        var needs = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            for (var left = held[8..]; left.Length > 60;)
            {
                Work.Step();
                var name = Encoding.Latin1.GetString(left[..16]).TrimEnd();
                var size = int.Parse(Encoding.Latin1.GetString(left.Slice(48, 10)), System.Globalization.NumberStyles.AllowTrailingWhite, System.Globalization.CultureInfo.InvariantCulture);
                var member = left.Slice(60, size);
                left = left[Math.Min(left.Length, 60 + size + (size & 1))..];

                // A long name of BSD's stands before what it names.
                if (name.StartsWith("#1/", StringComparison.Ordinal))
                {
                    var length = int.Parse(name.AsSpan(3), System.Globalization.CultureInfo.InvariantCulture);
                    name = Encoding.Latin1.GetString(member[..length]);
                    member = member[length..];
                }

                // The archive's own tables, and what stands for one name of a DLL's.
                if (name is "/" or "//" or "/SYM64/" or "/<ECSYMBOLS>/" || name.StartsWith("__.SYMDEF", StringComparison.Ordinal) || member.StartsWith((ReadOnlySpan<byte>)[0, 0, 0xff, 0xff, 0, 0]))
                {
                    continue;
                }

                if (Of(member, needsAlone: true) is not { } symbols)
                {
                    return null;
                }

                needs.UnionWith(Work.Each(symbols.Needs));
            }
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or FormatException or OverflowException)
        {
            return null;
        }

        return needs;
    }

    private static ObjectSymbols? OfElf(ReadOnlySpan<byte> held)
    {
        // 64 bits, the low byte first.
        if (held[4] != 2 || held[5] != 1)
        {
            return null;
        }

        var found = new Found();
        var sections = (int)BinaryPrimitives.ReadUInt64LittleEndian(held[0x28..]);
        var size = BinaryPrimitives.ReadUInt16LittleEndian(held[0x3a..]);
        var count = (int)BinaryPrimitives.ReadUInt16LittleEndian(held[0x3c..]);

        // More than the field holds are counted in the first section's own size.
        count = count == 0 && sections > 0 ? (int)BinaryPrimitives.ReadUInt64LittleEndian(held[(sections + 0x20)..]) : count;

        for (var at = 0; at < count; at++)
        {
            Work.Step();
            var section = held.Slice(sections + (at * size), size);

            // SHT_SYMTAB, and SHT_DYNSYM of a shared library.
            if (BinaryPrimitives.ReadUInt32LittleEndian(section[4..]) is not (2 or 11))
            {
                continue;
            }

            var symbols = held.Slice((int)BinaryPrimitives.ReadUInt64LittleEndian(section[0x18..]), (int)BinaryPrimitives.ReadUInt64LittleEndian(section[0x20..]));
            var names = held[(int)BinaryPrimitives.ReadUInt64LittleEndian(held[(sections + ((int)BinaryPrimitives.ReadUInt32LittleEndian(section[0x28..]) * size) + 0x18)..])..];

            for (; symbols.Length >= 24; symbols = symbols[24..])
            {
                Work.Step();

                // Any but one of the object's own (STB_LOCAL).
                if (symbols[4] >> 4 != 0)
                {
                    found.Add(NameAt(names, BinaryPrimitives.ReadUInt32LittleEndian(symbols)), isDefined: BinaryPrimitives.ReadUInt16LittleEndian(symbols[6..]) != 0);
                }
            }
        }

        return found.Made();
    }

    private static ObjectSymbols? OfMachO(ReadOnlySpan<byte> held)
    {
        var found = new Found();
        var commands = held[32..];

        for (var left = BinaryPrimitives.ReadUInt32LittleEndian(held[16..]); left > 0; left--)
        {
            Work.Step();

            // LC_SYMTAB.
            if (BinaryPrimitives.ReadUInt32LittleEndian(commands) == 2)
            {
                var symbols = held[(int)BinaryPrimitives.ReadUInt32LittleEndian(commands[8..])..];
                var names = held[(int)BinaryPrimitives.ReadUInt32LittleEndian(commands[16..])..];

                for (var symbol = BinaryPrimitives.ReadUInt32LittleEndian(commands[12..]); symbol > 0; symbol--, symbols = symbols[16..])
                {
                    Work.Step();
                    var type = symbols[4];

                    // One others see (N_EXT), and none a debugger reads (N_STAB); of none defined (N_UNDF), one with a size is.
                    if ((type & 0xe0) == 0 && (type & 1) != 0)
                    {
                        found.Add(NameAt(names, BinaryPrimitives.ReadUInt32LittleEndian(symbols)), isDefined: (type & 0x0e) != 0 || BinaryPrimitives.ReadUInt64LittleEndian(symbols[8..]) != 0);
                    }
                }
            }

            commands = commands[(int)BinaryPrimitives.ReadUInt32LittleEndian(commands[4..])..];
        }

        return found.Made();
    }

    private static ObjectSymbols? OfCoff(ReadOnlySpan<byte> held, bool needsAlone)
    {
        var isLarge = held.Length > 56 && BinaryPrimitives.ReadUInt32LittleEndian(held) == 0xffff0000 && new Guid(held.Slice(12, 16)) == Large;

        // x64, x86, ARM64 and ARM, as a header begins with, a large object's after its form; and ARM64EC and ARM64X, whose objects stand beside ARM64's in the libraries of Windows' own SDK.
        var machine = BinaryPrimitives.ReadUInt16LittleEndian(held[(isLarge ? 6 : 0)..]);

        if (machine is not (0x8664 or 0x14c or 0xaa64 or 0x1c4) && !(needsAlone && machine is (0xa641 or 0xa64e)))
        {
            return null;
        }

        var found = new Found();
        var (table, count) = isLarge ? (48, 52) : (8, 12);
        var symbols = held[(int)BinaryPrimitives.ReadUInt32LittleEndian(held[table..])..];
        var left = (int)BinaryPrimitives.ReadUInt32LittleEndian(held[count..]);
        var size = isLarge ? 20 : 18;
        var names = symbols[(left * size)..];

        while (left > 0)
        {
            Work.Step();
            var storage = symbols[size - 2];
            var section = isLarge ? BinaryPrimitives.ReadInt32LittleEndian(symbols[12..]) : BinaryPrimitives.ReadInt16LittleEndian(symbols[12..]);

            // IMAGE_SYM_CLASS_EXTERNAL, and a weak one, which another object may give; of no section, one with a size is defined.
            if (storage is 2 or 105)
            {
                var name = BinaryPrimitives.ReadUInt32LittleEndian(symbols) == 0 ? NameAt(names, BinaryPrimitives.ReadUInt32LittleEndian(symbols[4..])) : NameAt(symbols[..8], 0);
                found.Add(name, isDefined: section != 0 || (storage == 2 && BinaryPrimitives.ReadUInt32LittleEndian(symbols[8..]) != 0));

                if (storage == 105 && section == 0)
                {
                    _ = found.Weak.Add(name);
                }
            }

            var past = 1 + symbols[size - 1];
            symbols = symbols[(past * size)..];
            left -= past;
        }

        // What the object itself tells the linker to take in: /INCLUDE:name.
        var sections = isLarge ? 56 : 20 + BinaryPrimitives.ReadUInt16LittleEndian(held[16..]);

        for (var at = isLarge ? BinaryPrimitives.ReadInt32LittleEndian(held[44..]) : BinaryPrimitives.ReadUInt16LittleEndian(held[2..]); at > 0; at--, sections += 40)
        {
            Work.Step();

            if (held.Slice(sections, 8).SequenceEqual(".drectve"u8))
            {
                var words = Encoding.UTF8.GetString(held.Slice((int)BinaryPrimitives.ReadUInt32LittleEndian(held[(sections + 20)..]), (int)BinaryPrimitives.ReadUInt32LittleEndian(held[(sections + 16)..])));

                foreach (var word in words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => word.Length > 9 && word.AsSpan(1).StartsWith("include:", StringComparison.OrdinalIgnoreCase)))
                {
                    found.Add(word[9..].Trim('"'), isDefined: false);
                }
            }
        }

        return found.Made();
    }

    private static string NameAt(ReadOnlySpan<byte> names, uint at)
    {
        var name = names[(int)at..];
        return Encoding.UTF8.GetString(name.IndexOf((byte)0) is var ends and >= 0 ? name[..ends] : name);
    }

    private sealed class Found
    {
        internal HashSet<string> Defines { get; } = new(StringComparer.Ordinal);

        internal HashSet<string> Weak { get; } = new(StringComparer.Ordinal);

        private readonly HashSet<string> _needs = new(StringComparer.Ordinal);

        internal void Add(string name, bool isDefined) => _ = (isDefined ? Defines : _needs).Add(name);

        /// <summary>What was found; null where the object holds what gcc writes of one that is compiled as it is linked, which says nothing of what it gives.</summary>
        internal ObjectSymbols? Made() => Defines.Contains("__gnu_lto_slim") || Defines.Contains("___gnu_lto_slim") ? null : new(Defines, _needs, Weak);
    }
}
