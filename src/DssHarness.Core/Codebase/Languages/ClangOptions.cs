using System.Collections.Frozen;
using System.Text.RegularExpressions;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The options of one compile clang is asked to read a file by (<see cref="Of"/>): what the build's own command says, each
/// option let through by name, for the command stands in a build directory an agent's work may have written, and clang has
/// options that load code into the process that reads (<c>-fplugin</c>, <c>-Xclang -load</c>), take options of a file, and
/// write files. So the list is of what is let through and never of what is refused: an option that says what the code
/// means is handed on (<see cref="Given"/>), one that says only what is made of it or how it is told is left out, and any
/// other leaves the file unread, named (<see cref="Refused"/>) - never dropped in silence, as what it changes of the code
/// is not known. What a sanitizer, a target or the making of the code is told is let through by its form
/// (<see cref="Formed"/>), so one of a newer compiler needs no name here; what of that names a file, a program or a plugin is not.
/// </summary>
internal sealed record ClangOptions
{
    /// <summary>The options that take their value as the next word, or joined, and say what the code means.</summary>
    private static readonly IReadOnlyList<string> Valued =
    [
        "-I", "-D", "-U", "-isystem", "-iquote", "-idirafter", "-include", "-isysroot", "--sysroot", "-F", "-iframework", "-x", "-arch", "-target",
    ];

    /// <summary>The options that say what the code means whole, by how they begin, with no value of their own word.</summary>
    private static readonly IReadOnlyList<string> Begun =
    [
        "-std=", "--std=", "--target=", "--sysroot=", "-stdlib=", "-march=", "-mcpu=", "-mtune=", "-mabi=", "-mfpu=", "-mfloat-abi=", "-msse", "-mssse", "-mavx",
        "-mfma", "-mbmi", "-mmacosx-version-min=", "-O", "-fconstexpr-", "-fbracket-depth=", "-ftemplate-depth=", "-fms-compatibility-version=",
    ];

    /// <summary>The options that say what the code means, whole.</summary>
    private static readonly FrozenSet<string> Whole = new[]
    {
        "-ansi", "-m32", "-m64", "-pthread", "-undef", "-nostdinc", "-nostdinc++", "-ffreestanding", "-fhosted", "-fPIC", "-fpic", "-fPIE", "-fpie", "-fno-pic",
        "-fno-PIC", "-fno-pie", "-fno-PIE", "-fexceptions", "-fno-exceptions", "-fcxx-exceptions", "-fno-cxx-exceptions", "-frtti", "-fno-rtti", "-fchar8_t",
        "-fno-char8_t", "-fshort-enums", "-fno-short-enums", "-fshort-wchar", "-fsigned-char", "-fno-signed-char", "-funsigned-char", "-fno-unsigned-char",
        "-fms-extensions", "-fno-ms-extensions", "-fms-compatibility", "-fno-ms-compatibility", "-fgnu-keywords", "-fno-gnu-keywords", "-fpermissive",
        "-fcoroutines", "-fno-builtin", "-fbuiltin", "-fopenmp", "-fno-openmp", "-fblocks", "-fno-blocks", "-fsized-deallocation", "-fno-sized-deallocation",
        "-faligned-allocation", "-fno-aligned-allocation", "-foperator-names", "-fno-operator-names", "-fdeclspec", "-fno-declspec", "-ffast-math",
        "-fno-fast-math", "-fno-math-errno", "-fno-threadsafe-statics", "-fdelayed-template-parsing", "-fno-delayed-template-parsing",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// How an option that takes no path is written: a machine's (<c>-mno-red-zone</c>, <c>-mtune=native</c>), one that turns
    /// something off (<c>-fno-delete-null-pointer-checks</c>) or a sanitizer's (<c>-fsanitize=address</c>), whose value holds no separator.
    /// </summary>
    private static readonly Regex Formed = LinearRegex.Compile(@"^-(m[a-z0-9][A-Za-z0-9.+-]*(=[A-Za-z0-9._+,-]+)?|fno-[a-z0-9+-]+(=[A-Za-z0-9._+,-]+)?|fsanitize(-[a-z0-9-]+)?(=[A-Za-z0-9._+,:-]+)?)$");

    /// <summary>Those of that form that hand something on to another program, or name a file.</summary>
    private static readonly IReadOnlyList<string> Unformed = ["-mllvm", "-mlink", "-fsanitize-ignorelist", "-fsanitize-blacklist", "-fsanitize-system-ignorelist", "-fsanitize-coverage-allowlist", "-fsanitize-coverage-ignorelist"];

    /// <summary>What the program made of the code writes or reads as it runs, which says nothing of the code: a profile's options and a coverage's, their files among them.</summary>
    private static readonly IReadOnlyList<string> Profiled = ["-fprofile-", "-fno-profile-", "-fcoverage-", "-fno-coverage-", "-fsanitize-ignorelist=", "-fsanitize-blacklist=", "-fsanitize-coverage-allowlist=", "-fsanitize-coverage-ignorelist="];

    /// <summary>The options that say only what is written, and whose value is the next word, or joined.</summary>
    private static readonly IReadOnlyList<string> WritesValued = ["-MF", "-MT", "-MQ", "-o"];

    /// <summary>The options that say only what is made of the code or how the compile is told, by how they begin.</summary>
    private static readonly IReadOnlyList<string> MadeBegun =
    [
        "-W", "-g", "-fdiagnostics-", "-fvisibility", "-fstack-protector", "-flto", "-fmessage-length=", "-fdebug-prefix-map=", "-ffile-prefix-map=", "-fmacro-prefix-map=",
        "-fstack-clash-protection", "-fcf-protection", "-pedantic",
    ];

    /// <summary>What the options of <see cref="MadeBegun"/> hand on to another program than the compiler's own reading: none is left out unsaid.</summary>
    private static readonly IReadOnlyList<string> HandedOn = ["-Wp,", "-Wa,", "-Wl,"];

    /// <summary>The options that say only what is made of the code or how the compile is told, whole.</summary>
    private static readonly FrozenSet<string> Made = new[]
    {
        "-c", "-w", "-M", "-MM", "-MD", "-MMD", "-MP", "-MG", "-pipe", "-v", "-s", "-ffunction-sections", "-fno-function-sections", "-fdata-sections",
        "-fno-data-sections", "-fomit-frame-pointer", "-fno-omit-frame-pointer", "-fno-strict-aliasing", "-fstrict-aliasing", "-fcolor-diagnostics",
        "-fno-color-diagnostics", "-fansi-escape-codes", "-fno-lto", "-fno-plt", "-fno-semantic-interposition", "-fno-common", "-fcommon", "-fwrapv",
        "-fno-ident", "-funroll-loops", "-fno-keep-inline-dllexport", "-finline-functions", "-fno-inline", "--coverage", "-fprofile-arcs", "-ftest-coverage",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>cl's options that say what the code means and take a value, joined or as the next word.</summary>
    private static readonly IReadOnlyList<string> ClValued = ["external:I", "imsvc", "FI", "I", "D", "U"];

    /// <summary>cl's options that say what the code means, by how they begin.</summary>
    private static readonly IReadOnlyList<string> ClBegun = ["std:", "Zc:", "EH", "arch:", "openmp", "-target=", "fms-compatibility-version="];

    /// <summary>cl's options that say what the code means, whole.</summary>
    private static readonly FrozenSet<string> ClWhole = new[]
    {
        "GR", "GR-", "MD", "MDd", "MT", "MTd", "LD", "LDd", "J", "TP", "TC", "X", "u", "utf-8", "permissive-", "permissive", "Za", "Ze", "vmb", "vmg", "vmm", "vms", "vmv", "m32", "m64",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// cl's options that say only what is made of the code or how the compile is told, by how they begin. A precompiled
    /// header is among them (<c>/Yu</c>): the header it stands for is included by the command beside it, and read as text.
    /// </summary>
    private static readonly IReadOnlyList<string> ClMadeBegun =
    [
        "Fo", "Fd", "Fa", "FA", "Fp", "Fe", "Fm", "Fr", "FR", "Yu", "Yc", "Y-", "W", "wd", "we", "wo", "w1", "w2", "w3", "w4", "O", "RTC", "GS", "Gs", "Gy", "Gm", "Gw", "GL", "GF", "Gd", "Gr", "Gz", "Gv", "GT",
        "MP", "Zi", "ZI", "Z7", "Zf", "Zo", "Zp", "errorReport:", "diagnostics:", "fp:", "guard:", "external:W", "external:templates", "Qspectre", "Qpar", "favor:",
        "doc",
    ];

    /// <summary>cl's options that say only what is made of the code or how the compile is told, whole.</summary>
    private static readonly FrozenSet<string> ClMade = new[]
    {
        "nologo", "c", "w", "FS", "FC", "bigobj", "sdl", "sdl-", "JMC", "JMC-", "showIncludes", "Bt+", "source-charset:utf-8",
    }.ToFrozenSet(StringComparer.Ordinal);

    private ClangOptions(IReadOnlyList<string> given, string? refused) => (Given, Refused) = (given, refused);

    /// <summary>Each option let through, in the command's order, one word each; empty where the file is not read.</summary>
    public IReadOnlyList<string> Given { get; }

    /// <summary>The word that leaves the file unread, as the command writes it; null where every one is known.</summary>
    public string? Refused { get; }

    /// <summary>
    /// The options of <paramref name="command"/>, one compile as the build runs it.
    /// </summary>
    /// <param name="command">The command's words, its program the first.</param>
    /// <param name="cl">Whether it is written as cl takes its options, by <c>/</c> or <c>-</c>.</param>
    /// <param name="isFile">Whether a word names the file compiled.</param>
    public static ClangOptions Of(IReadOnlyList<string> command, bool cl, Func<string, bool> isFile)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(isFile);

        var given = new List<string>();

        for (var at = 1; at < command.Count; at++)
        {
            var word = command[at];
            var next = at + 1 < command.Count ? command[at + 1] : null;

            // The file may begin as cl's options do: a path from the root, on a system that writes one so.
            if (isFile(word))
            {
                continue;
            }

            if (word == "--" && next is not null && at + 2 == command.Count && isFile(next))
            {
                break;
            }

            var taken = Precompiled(command, at, given) is var words and > 0 ? words
                : cl ? OfCl(word, next, given)
                : OfGnu(word, next, given);

            if (taken == 0)
            {
                return new([], word);
            }

            at += taken - 1;
        }

        return new(given, null);
    }

    /// <summary>
    /// How many words from <paramref name="at"/> hand clang's own reading a precompiled header, as CMake writes them for a
    /// project clang builds, or a header to include first: the precompiled one is left out, being read as a program's own
    /// form, and the header is given. None of any other option handed so, which may load code.
    /// </summary>
    private static int Precompiled(IReadOnlyList<string> command, int at, List<string> given)
    {
        if (at + 3 >= command.Count || command[at] != "-Xclang" || command[at + 2] != "-Xclang")
        {
            return 0;
        }

        switch (command[at + 1])
        {
            case "-include-pch":
                return 4;

            case "-include":
                given.AddRange(["-Xclang", "-include", "-Xclang", command[at + 3]]);
                return 4;

            default:
                return 0;
        }
    }

    /// <summary>The directories <paramref name="given"/>, options let through, have clang look for headers in.</summary>
    internal static IEnumerable<string> IncludedBy(IReadOnlyList<string> given, bool cl)
    {
        IReadOnlyList<string> named = cl ? ["external:I", "imsvc", "I"] : ["isystem", "iquote", "idirafter", "I"];

        for (var at = 0; at < given.Count; at++)
        {
            if (given[at].Length > 1 && given[at][0] is '-' or '/' && named.FirstOrDefault(option => given[at].AsSpan(1).StartsWith(option, StringComparison.Ordinal)) is { } name)
            {
                if (given[at].Length > name.Length + 1)
                {
                    yield return given[at][(name.Length + 1)..];
                }
                else if (at + 1 < given.Count)
                {
                    yield return given[++at];
                }
            }
        }
    }

    /// <summary>Whether <paramref name="word"/>, as gcc and clang write it, is let through by its form, given where it says what the code means.</summary>
    private static bool ByForm(string word, List<string> given)
    {
        if (Begins(word, Profiled))
        {
            return true;
        }

        if (!Formed.IsMatch(word) || Begins(word, Unformed))
        {
            return false;
        }

        given.Add(word);
        return true;
    }

    /// <summary>How many words the option <paramref name="word"/> is, as gcc and clang take it, given where it is let through; none of one not known.</summary>
    private static int OfGnu(string word, string? next, List<string> given)
    {
        if (Valued.FirstOrDefault(option => word == option) is not null)
        {
            if (next is null)
            {
                return 0;
            }

            // Handed to clang's reading itself: its driver takes a precompiled form that stands beside the header in its place.
            given.AddRange(word == "-include" ? ["-Xclang", "-include", "-Xclang", next] : [word, next]);
            return 2;
        }

        if (WritesValued.Contains(word, StringComparer.Ordinal))
        {
            return next is null ? 0 : 2;
        }

        if (Made.Contains(word))
        {
            return 1;
        }

        if (Whole.Contains(word) || Begins(word, Begun) || (word.Length > 2 && word[..2] is "-I" or "-D" or "-U" or "-F") && !word.StartsWith("-Fo", StringComparison.Ordinal))
        {
            given.Add(word);
            return 1;
        }

        if (word.StartsWith("-isystem", StringComparison.Ordinal) || word.StartsWith("-iquote", StringComparison.Ordinal))
        {
            given.Add(word);
            return 1;
        }

        return (Begins(word, MadeBegun) && !Begins(word, HandedOn)) || Begins(word, WritesValued) || ByForm(word, given) ? 1 : 0;
    }

    /// <summary>How many words the option <paramref name="word"/> is, as cl takes it, given where it is let through; none of one not known.</summary>
    private static int OfCl(string word, string? next, List<string> given)
    {
        if (word.Length < 2 || word[0] is not ('/' or '-'))
        {
            return 0;
        }

        var option = word[1..];

        if (ClWhole.Contains(option))
        {
            given.Add(word);
            return 1;
        }

        if (ClMade.Contains(option))
        {
            return 1;
        }

        if (ClValued.FirstOrDefault(valued => option.StartsWith(valued, StringComparison.Ordinal)) is { } name)
        {
            if (option.Length > name.Length)
            {
                given.Add(word);
                return 1;
            }

            if (next is null)
            {
                return 0;
            }

            given.AddRange([word, next]);
            return 2;
        }

        if (Begins(option, ClBegun))
        {
            given.Add(word);
            return 1;
        }

        // clang-cl takes these of clang's own too; cl's own of a sanitizer is written alike.
        return Begins(option, ClMadeBegun) || ((word[0] == '-' || option.StartsWith("fsanitize", StringComparison.Ordinal)) && ByForm($"-{option}", given)) ? 1 : 0;
    }

    /// <summary>Whether <paramref name="word"/> begins as any of <paramref name="options"/> does.</summary>
    private static bool Begins(string word, IReadOnlyList<string> options) => options.Any(option => word.StartsWith(option, StringComparison.Ordinal));
}
