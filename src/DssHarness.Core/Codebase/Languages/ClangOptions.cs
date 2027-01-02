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

    /// <summary>
    /// Whether clang's own program would put the words of a file in place of <paramref name="word"/>, an option let through or the value of one, or of the value in it, which it may hand its inner step as a word of its own: one that begins with <c>@</c>, right behind an option or
    /// behind its <c>=</c>. An option is taken as far as its name can go, for a longer one may begin as one let through does, as <c>-isystem-after</c>; only of those no longer one begins with is the value known to begin right behind them. A macro's value, after its name, stays with that.
    /// </summary>
    internal static bool IsOfAFile(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        return OfOneLetter.Any(option => word.StartsWith(option, StringComparison.Ordinal)) ? word.AsSpan(2).StartsWith("@") : BeginsWithAFile.IsMatch(word);
    }

    private static readonly string[] OfOneLetter = ["-I", "-F", "-D", "-U"];

    private static readonly Regex BeginsWithAFile = LinearRegex.Compile("^(?:-[-+0-9A-Za-z_]*=?)?@");

    /// <summary>The options that say what the code means whole, by how they begin, with no value of their own word.</summary>
    private static readonly IReadOnlyList<string> Begun =
    [
        "-std=", "--std=", "--target=", "--sysroot=", "-stdlib=", "-march=", "-mcpu=", "-mtune=", "-mabi=", "-mfpu=", "-mfloat-abi=", "-msse", "-mssse", "-mavx",
        "-mfma", "-mbmi", "-mmacosx-version-min=", "-O", "-fconstexpr-", "-fbracket-depth=", "-ftemplate-depth=", "-fopenmp=", "-fpack-struct=", "-fms-compatibility-version=",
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
        "-fno-fast-math", "-ffinite-math-only", "-fno-math-errno", "-fopenmp-simd", "-fpack-struct", "-fgnu89-inline", "-fasm", "-ftrigraphs", "-trigraphs", "-fdollars-in-identifiers", "-flax-vector-conversions", "-fexperimental-library", "-fno-threadsafe-statics", "-fdelayed-template-parsing", "-fno-delayed-template-parsing",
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

    /// <summary>
    /// The options that say only what is made of the code or how the compile is told, by how they begin; one that turns such a thing off (<c>-fno-ipa-sra</c>) is told by the same. Those of gcc
    /// that clang does not know are among them, for clang would refuse the whole compile for one.
    /// </summary>
    private static readonly IReadOnlyList<string> MadeBegun =
    [
        "-fmax-errors=", "-ferror-limit=", "-ftemplate-backtrace-limit=", "-fconcepts-diagnostics-depth=", "-fconstexpr-loop-limit=", "-fconstexpr-ops-limit=", "-fconstexpr-cache-depth=",
        "-frecord-gcc-switches", "-falign-functions", "-falign-loops", "-falign-jumps", "-falign-labels", "-fstack-", "-fipa-", "-ftree-", "-fgcse", "-floop-", "-fsched", "-fira-", "-frename-registers", "-fprefetch-loop-arrays",
        "-fpeel-loops", "-fsplit-", "-fvectorize", "-fslp-vectorize", "-fmerge-", "-fkeep-", "-finline-limit=", "-finline-small-functions", "-fvar-tracking", "-ftrivial-auto-var-init=", "-fzero-call-used-regs=",
        "-fexcess-precision=", "-ffp-", "-ftime-", "-fuse-ld=", "-ftls-model=", "-fvtable-verify=", "-ftrack-macro-expansion=", "-fdeps-", "-fmodule-mapper=", "-fmodule-file=", "-fmodule-output", "-fprebuilt-module-path=", "-fpch-", "-fabi-version=", "-fabi-compat-version=",
        "-fnew-abi-version=", "-fclang-abi-compat=", "-freorder-", "-fcx-", "-fshow-", "-fwhole-program", "-fdebug-", "-feliminate-", "-save-temps", "-mpreferred-stack-boundary=", "-mincoming-stack-boundary=",
        "-Wa,", "-Wl,", "-fexec-charset=", "-fwide-exec-charset=",
        "-W", "-g", "-fdiagnostics-", "-fvisibility", "-fstack-protector", "-flto", "-fmessage-length=", "-fdebug-prefix-map=", "-ffile-prefix-map=", "-fmacro-prefix-map=",
        "-fstack-clash-protection", "-fcf-protection", "-pedantic",
    ];

    /// <summary>How an option names a file of gcc's own that says how its programs are called: only by a name of an embedded gcc's own is it let through, for a file of the project's may load code.</summary>
    private static readonly IReadOnlyList<string> Specs = ["--specs=", "-specs="];

    /// <summary>Those that say only what the program is linked of: no calls of a system, or a debugger's.</summary>
    private static readonly FrozenSet<string> Linked = new[] { "nosys.specs", "rdimon.specs" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The one that says a folder of headers besides, of the C library's small build (<see cref="Small"/>).</summary>
    private const string Smalls = "nano.specs";

    /// <summary>
    /// What gcc's <c>-fhardened</c> stands for of what the code means, which clang does not take: the checks of its library, those of the C library's calls where it optimizes, and code that may be
    /// loaded anywhere. Given before all the command says, whose own word on any of them stands.
    /// </summary>
    private const string Hardened = "-fhardened";

    /// <summary>How gcc and how cl is told the character set of the sources (<see cref="Charset"/>).</summary>
    private const string InputCharset = "-finput-charset=";

    private const string SourceCharset = "source-charset:";

    /// <summary>What begins as a warning does and hands on options that say what the code means, each let through by itself (<see cref="OfPreprocessor"/>).</summary>
    private const string HandedOn = "-Wp,";

    /// <summary>The options that say only what is made of the code or how the compile is told, whole.</summary>
    private static readonly FrozenSet<string> Made = new[]
    {
        "-c", "-w", "-M", "-MM", "-MD", "-MMD", "-MP", "-MG", "-pipe", "-v", "-s", "-ffunction-sections", "-fno-function-sections", "-fdata-sections",
        "-fno-data-sections", "-fomit-frame-pointer", "-fno-omit-frame-pointer", "-fno-strict-aliasing", "-fstrict-aliasing", "-fcolor-diagnostics",
        "-fno-color-diagnostics", "-fansi-escape-codes", "-fno-lto", "-fno-plt", "-fno-semantic-interposition", "-fno-common", "-fcommon", "-fwrapv",
        "-fident", "-fno-ident", "-funroll-loops", "-fno-keep-inline-dllexport", "-finline-functions", "-fno-inline", "--coverage", "-fprofile-arcs", "-ftest-coverage",
        "-ftrapv", "-fuse-cxa-atexit", "-fuse-init-array", "-ffat-lto-objects", "-fno-fat-lto-objects", "-fuse-linker-plugin", "-femulated-tls", "-foptimize-sibling-calls", "-fasynchronous-unwind-tables", "-funwind-tables",
        "-fnon-call-exceptions", "-fstandalone-debug", "-fverbose-asm", "-finstrument-functions", "-fcaret-diagnostics", "-fspell-checking", "-fzero-initialized-in-bss", "-fforce-emit-vtables", "-fstrict-enums",
        "-fstrict-vtable-pointers", "-fcheck-new", "-frounding-math", "-fsignaling-nans", "-ftrapping-math", "-funsafe-math-optimizations", "-fassociative-math", "-freciprocal-math", "-fsigned-zeros", "-fextended-identifiers", "-fconcepts", "-fmodules-ts",
        "-fworking-directory", "-fexperimental-new-pass-manager", "-fembed-bitcode", "-fseh-exceptions", "-fapplication-extension", "-fgnu-unique", "-fcanonical-system-headers", "-ftoplevel-reorder", "-faggressive-loop-optimizations",
        "-fenforce-eh-specs", "-fweak", "-fpretty-templates", "-fimplicit-templates", "-fimplicit-inline-templates", "-fimplement-inlines", "-fnonansi-builtins", "-maccumulate-outgoing-args",
        "-nostdlib", "-nostdlib++", "-nodefaultlibs", "-nostartfiles", "-static", "-static-libgcc", "-static-libstdc++", "-static-libasan", "-static-pie", "-shared", "-rdynamic", "-pie", "-no-pie", "-pg", "-p", "-time", "-H", "-Q",
        "-integrated-as", Hardened, "-no-canonical-prefixes", "-Qunused-arguments",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// What <c>-Xclang</c> hands clang's own reading that says only what is made of the code, whole: how its debug data is written, and what of a library a link may see. CMake writes them for every
    /// compile clang makes on Windows.
    /// </summary>
    private static readonly FrozenSet<string> HandedMade = new[] { "-gcodeview", "-flto-visibility-public-std" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>How the library the program made is to be linked with is handed so, with its name joined: what it writes is a word for the linker.</summary>
    private const string DependentLibrary = "--dependent-lib=";

    /// <summary>cl's options that say what the code means and take a value, joined or as the next word.</summary>
    private static readonly IReadOnlyList<string> ClValued = ["external:I", "imsvc", "FI", "I", "D", "U"];

    /// <summary>cl's options that say what the code means, by how they begin.</summary>
    private static readonly IReadOnlyList<string> ClBegun = ["std:", "Zc:", "EH", "arch:", "openmp", "constexpr:", "-target=", "fms-compatibility-version="];

    /// <summary>cl's options that say what the code means, whole.</summary>
    private static readonly FrozenSet<string> ClWhole = new[]
    {
        "GR", "GR-", "MD", "MDd", "MT", "MTd", "LD", "LDd", "J", "TP", "TC", "X", "u", "utf-8", "permissive-", "permissive", "Za", "Ze", "vmb", "vmg", "vmm", "vms", "vmv", "m32", "m64", "kernel",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// cl's options that say only what is made of the code or how the compile is told, by how they begin. A precompiled
    /// header is among them (<c>/Yu</c>): the header it stands for is included by the command beside it, and read as text.
    /// </summary>
    private static readonly IReadOnlyList<string> ClMadeBegun =
    [
        "Fo", "Fd", "Fa", "FA", "Fp", "Fe", "Fm", "Fr", "FR", "Yu", "Yc", "Y-", "W", "wd", "we", "wo", "w1", "w2", "w3", "w4", "O", "RTC", "GS", "Gs", "Gy", "Gm", "Gw", "GL", "GF", "Gd", "Gr", "Gz", "Gv", "GT",
        "MP", "Zi", "ZI", "Z7", "Zf", "Zo", "Zp", "Zm", "ZH:", "errorReport:", "diagnostics:", "fp:", "guard:", "external:W", "external:templates", "external:anglebrackets", "Q", "favor:",
        "doc", "analyze", "validate-charset", "execution-charset:", "d1", "d2", "vd", "experimental:", "options:strict", "volatile:", "cgthreads",
    ];

    /// <summary>cl's options that say only what is made of the code or how the compile is told, whole.</summary>
    private static readonly FrozenSet<string> ClMade = new[]
    {
        "nologo", "c", "w", "FS", "FC", "bigobj", "sdl", "sdl-", "JMC", "JMC-", "showIncludes", "Bt+", "Brepro", "Zl", "homeparams", "presetPadding", "GA", "Gh", "GH", "hotpatch", "kernel-", "await", "await:strict",
        "showFilenames",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>How clang-cl is told an option as clang itself writes it.</summary>
    private const string Clangs = "clang:";

    private ClangOptions(IReadOnlyList<string> given, string? refused) => (Given, Refused) = (given, refused);

    /// <summary>Each option let through, in the command's order, one word each; empty where the file is not read.</summary>
    public IReadOnlyList<string> Given { get; }

    /// <summary>The word that leaves the file unread, as the command writes it; null where every one is known.</summary>
    public string? Refused { get; }

    /// <summary>The word that asks for the small build of an embedded gcc's C library, whose headers stand in a folder of their own beside that gcc (<see cref="ClangCompile.SmallHeaders"/>); null where none does.</summary>
    public string? Small { get; private init; }

    /// <summary>The character set the files are written in, by a name .NET has of it, where the command says one that is not UTF-8 (<see cref="ClangCharsets"/>); null where it says none.</summary>
    public string? Charset { get; private init; }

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

        // No program can be given a null character, and no path holds one.
        if (command.Skip(1).FirstOrDefault(word => word.Contains('\0')) is { } broken)
        {
            return new([], broken);
        }

        var given = new List<string>();
        string? small = null;
        string? charset = null;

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

            if (!cl && Specs.FirstOrDefault(option => word.StartsWith(option, StringComparison.Ordinal)) is { } specs && (Linked.Contains(word[specs.Length..]) || word[specs.Length..] == Smalls))
            {
                small = word[specs.Length..] == Smalls ? word : small;
                continue;
            }

            if (SetIn(word, cl) is { } name && ClangCharsets.Of(name) is { } known)
            {
                charset = known.CodePage == System.Text.Encoding.UTF8.CodePage ? null : known.WebName;
                continue;
            }

            if (word == Handed && next is not null && (HandedMade.Contains(next) || next.StartsWith(DependentLibrary, StringComparison.Ordinal)))
            {
                at++;
                continue;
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

        if (!cl && command.Contains(Hardened, StringComparer.Ordinal))
        {
            given.InsertRange(0, given.LastOrDefault(word => word.StartsWith("-O", StringComparison.Ordinal)) is null or "-O0" ? ["-fPIE", "-D_GLIBCXX_ASSERTIONS"] : ["-fPIE", "-D_GLIBCXX_ASSERTIONS", "-D_FORTIFY_SOURCE=3"]);
        }

        return new(given, null) { Small = small, Charset = charset };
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

    /// <summary>What <paramref name="word"/> names the character set of the sources by, as cl or as gcc is told it; null of any other word.</summary>
    private static string? SetIn(string word, bool cl)
        => cl ? word.Length > 1 && word[0] is '/' or '-' && word.AsSpan(1).StartsWith(SourceCharset, StringComparison.Ordinal) ? word[(SourceCharset.Length + 1)..] : null
            : word.StartsWith(InputCharset, StringComparison.Ordinal) ? word[InputCharset.Length..] : null;

    /// <summary>The character set <paramref name="command"/> says the sources are in, whatever else it holds, by a name .NET has of it, or the word that names one this tool does not know; neither where it says none, or UTF-8.</summary>
    internal static (string? Charset, string? Unknown) CharsetOf(IReadOnlyList<string> command, bool cl)
        => command.LastOrDefault(word => SetIn(word, cl) is not null) is not { } word ? (null, null)
            : ClangCharsets.Of(SetIn(word, cl)!) is not { } known ? (null, word)
            : (known.CodePage == System.Text.Encoding.UTF8.CodePage ? null : known.WebName, null);

    /// <summary>The directories <paramref name="given"/>, options let through, have clang look for headers in.</summary>
    internal static IEnumerable<string> IncludedBy(IReadOnlyList<string> given, bool cl)
        => PathsIn(given, cl, ["external:I", "imsvc", "I"], ["isystem", "iquote", "idirafter", "I"]).Select(path => given[path.At][path.From..]);

    /// <summary>
    /// <paramref name="given"/>, options let through, each path one of them takes put where <paramref name="at"/> says: by which option it is of alone, so what only looks like a path - a define's
    /// value - stays as it is written.
    /// </summary>
    internal static IReadOnlyList<string> Placed(IReadOnlyList<string> given, bool cl, Func<string, string> at)
    {
        ArgumentNullException.ThrowIfNull(given);
        ArgumentNullException.ThrowIfNull(at);

        List<string> placed = [.. given];

        foreach (var (word, from) in PathsIn(given, cl, ["external:I", "imsvc", "FI", "I"], ["isystem", "isysroot", "iquote", "idirafter", "iframework", "-sysroot=", "-sysroot", "I", "F"]))
        {
            placed[word] = given[word][..from] + at(given[word][from..]);
        }

        // A header to include first, as it is handed to clang's own reading.
        for (var word = 1; word + 2 < given.Count; word++)
        {
            if (given[word] == "-include" && given[word - 1] == Handed && given[word + 1] == Handed)
            {
                placed[word + 2] = at(given[word + 2]);
            }
        }

        return placed;
    }

    private const string Handed = "-Xclang";

    /// <summary>Where the value of each option of <paramref name="given"/> that begins as one of <paramref name="ofCl"/>, or of <paramref name="ofClang"/>, does stands: its word, and where in that it begins.</summary>
    private static IEnumerable<(int At, int From)> PathsIn(IReadOnlyList<string> given, bool cl, IReadOnlyList<string> ofCl, IReadOnlyList<string> ofClang)
    {
        for (var at = 0; at < given.Count; at++)
        {
            // What clang-cl is told as clang itself writes it is read as clang's.
            var isClangs = cl && given[at].Length > 1 && given[at].AsSpan(1).StartsWith(Clangs, StringComparison.Ordinal);
            var word = isClangs ? given[at][(Clangs.Length + 1)..] : given[at];

            // A name to define, and a word handed on, begin no path.
            if (word is "-D" or "-U" or Handed || (cl && word is ("/D" or "/U")))
            {
                at++;
                continue;
            }

            if (word.Length > 1 && word[0] is '-' or '/' && (cl && !isClangs ? ofCl : ofClang).FirstOrDefault(option => word.AsSpan(1).StartsWith(option, StringComparison.Ordinal)) is { } name)
            {
                if (word.Length > name.Length + 1)
                {
                    yield return (at, given[at].Length - word.Length + name.Length + 1);
                }
                else if (at + 1 < given.Count)
                {
                    yield return (++at, 0);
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

        if (IsMade(word))
        {
            return 1;
        }

        if (word.StartsWith(HandedOn, StringComparison.Ordinal))
        {
            return OfPreprocessor(word[HandedOn.Length..].Split(','), given) ? 1 : 0;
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

        return Begins(word, WritesValued) || ByForm(word, given) ? 1 : 0;
    }

    /// <summary>Whether <paramref name="word"/>, as gcc and clang write it, says only what is made of the code or how the compile is told, whether it asks for it or against it.</summary>
    private static bool IsMade(string word)
    {
        var asked = word.StartsWith("-fno-", StringComparison.Ordinal) ? $"-f{word[5..]}" : word;

        return Made.Contains(word) || (!Whole.Contains(word) && Made.Contains(asked)) || (Begins(asked, MadeBegun) && !word.StartsWith(HandedOn, StringComparison.Ordinal));
    }

    /// <summary>
    /// Whether each of <paramref name="words"/>, which a compile hands its preprocessor (<c>-Wp,-D_FORTIFY_SOURCE=2</c>), is let through as a word of the command is, each given in its place: a list of
    /// the headers read, and the file it is written to, say nothing of the code.
    /// </summary>
    private static bool OfPreprocessor(IReadOnlyList<string> words, List<string> given)
    {
        for (var at = 0; at < words.Count; at++)
        {
            var next = at + 1 < words.Count ? words[at + 1] : null;
            var taken = words[at] is "-MD" or "-MMD" && next is { Length: > 0 } file && file[0] != '-' ? 2 : OfGnu(words[at], next, given);

            if (taken == 0)
            {
                return false;
            }

            at += taken - 1;
        }

        return true;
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

        // What clang-cl is told as clang itself writes it, handed on so where it is let through.
        if (option.StartsWith(Clangs, StringComparison.Ordinal))
        {
            var own = new List<string>();
            var isLet = option[Clangs.Length..] is var inner && OfGnu(inner, null, own) == 1;
            given.AddRange(own.Select(one => $"/{Clangs}{one}"));
            return isLet ? 1 : 0;
        }

        // clang-cl takes these of clang's own too; cl's own of a sanitizer is written alike.
        return Begins(option, ClMadeBegun) || (word[0] == '-' && IsMade(word)) || ((word[0] == '-' || option.StartsWith("fsanitize", StringComparison.Ordinal)) && ByForm($"-{option}", given)) ? 1 : 0;
    }

    /// <summary>Whether <paramref name="word"/> begins as any of <paramref name="options"/> does.</summary>
    private static bool Begins(string word, IReadOnlyList<string> options) => options.Any(option => word.StartsWith(option, StringComparison.Ordinal));
}
