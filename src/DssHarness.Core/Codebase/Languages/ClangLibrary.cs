using System.Runtime.InteropServices;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// libclang's C interface, bound from the library of an installed clang (<see cref="TryLoad"/>): clang's own reading of a
/// file, asked in the process that loads it. Native code reading what an agent may have written, so it is loaded by the
/// child <see cref="ClangReadExec"/> is and by nothing else. The functions are those the interface has held since clang
/// <see cref="Oldest"/>, one that lacks the last of them being told so before any is asked for (<see cref="TooOld"/>), and the kinds are
/// its own numbers, which have not moved since.
/// </summary>
internal sealed class ClangLibrary
{
    /// <summary>The severity from which a diagnostic is an error: clang then read the file as something its author did not write.</summary>
    internal const int Error = 3;

    /// <summary>The option of a parse that keeps the macros: each defined, and each used with the one it is a use of.</summary>
    internal const uint DetailedPreprocessingRecord = 1;

    /// <summary>
    /// The oldest clang of LLVM's that has every function used here: <see cref="Members"/> came with it. Before it nothing of the interface says what the methods of an
    /// instance of a library's template are, so what a test runs through one had no link, in silence.
    /// </summary>
    internal const int Oldest = 21;

    /// <summary><see cref="Oldest"/> as the help says it.</summary>
    internal const string OldestText = "21 (Apple's own numbers are others)";

    /// <summary>The function a library is judged by, whatever number it says of itself, for Apple's are not LLVM's.</summary>
    internal const string Members = "clang_visitCXXMethods";

    /// <summary>The option of an index that goes into the instances of templates too.</summary>
    private const uint IndexInstances = 4;

    private ClangLibrary(IntPtr library)
    {
        T Bound<T>(string name)
            where T : Delegate
            => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));

        TextOf = Bound<StringFunction>("clang_getCString");
        Dispose = Bound<StringDisposal>("clang_disposeString");
        VersionOf = Bound<VersionFunction>("clang_getClangVersion");
        CreateIndex = Bound<IndexFunction>("clang_createIndex");
        ParseUnit = Bound<ParseFunction>("clang_parseTranslationUnit2FullArgv");
        DisposeUnit = Bound<UnitDisposal>("clang_disposeTranslationUnit");
        Diagnostics = Bound<CountFunction>("clang_getNumDiagnostics");
        Diagnostic = Bound<ItemFunction>("clang_getDiagnostic");
        DisposeDiagnostic = Bound<UnitDisposal>("clang_disposeDiagnostic");
        Severity = Bound<CountFunction>("clang_getDiagnosticSeverity");
        Format = Bound<FormatFunction>("clang_formatDiagnostic");
        UnitCursor = Bound<UnitCursorFunction>("clang_getTranslationUnitCursor");
        Visit = Bound<VisitFunction>("clang_visitChildren");
        VisitMethods = Bound<MemberFunction>(Members);
        VisitBases = Bound<MemberFunction>("clang_visitCXXBaseClasses");
        VisitFields = Bound<MemberFunction>("clang_Type_visitFields");
        Referenced = Bound<CursorFunction>("clang_getCursorReferenced");
        Template = Bound<CursorFunction>("clang_getSpecializedCursorTemplate");
        Canonical = Bound<CursorFunction>("clang_getCanonicalCursor");
        ParentOf = Bound<CursorFunction>("clang_getCursorSemanticParent");
        IsNull = Bound<CursorQuestion>("clang_Cursor_isNull");
        IsDefinition = Bound<CursorQuestion>("clang_isCursorDefinition");
        IsDispatched = Bound<CursorQuestion>("clang_Cursor_isDynamicCall");
        TemplatedKind = Bound<CursorQuestion>("clang_getTemplateCursorKind");
        Linkage = Bound<CursorQuestion>("clang_getCursorLinkage");
        Symbol = Bound<CursorText>("clang_getCursorUSR");
        Spelling = Bound<CursorText>("clang_getCursorSpelling");
        DisplayName = Bound<CursorText>("clang_getCursorDisplayName");
        Location = Bound<CursorLocation>("clang_getCursorLocation");
        Extent = Bound<CursorExtent>("clang_getCursorExtent");
        End = Bound<RangeEnd>("clang_getRangeEnd");
        Expansion = Bound<LocationFunction>("clang_getExpansionLocation");
        FileName = Bound<ItemText>("clang_getFileName");
        FileContents = Bound<ContentsFunction>("clang_getFileContents");
        Overridden = Bound<OverriddenFunction>("clang_getOverriddenCursors");
        DisposeOverridden = Bound<UnitDisposal>("clang_disposeOverriddenCursors");
        Inclusions = Bound<InclusionsFunction>("clang_getInclusions");
        Overloads = Bound<CursorQuestion>("clang_getNumOverloadedDecls");
        Overload = Bound<CursorItemFunction>("clang_getOverloadedDecl");
        Start = Bound<RangeEnd>("clang_getRangeStart");
        Argument = Bound<CursorItemFunction>("clang_Cursor_getArgument");
        PointeeType = Bound<TypeFunction>("clang_getPointeeType");
        AliasedType = Bound<CursorType>("clang_getTypedefDeclUnderlyingType");
        WrittenAt = Bound<LocationFunction>("clang_getSpellingLocation");
        CreateAction = Bound<ActionFunction>("clang_IndexAction_create");
        DisposeAction = Bound<UnitDisposal>("clang_IndexAction_dispose");
        IndexParsed = Bound<IndexUnitFunction>("clang_indexTranslationUnit");
        IndexedAt = Bound<IndexPlaceFunction>("clang_indexLoc_getFileLocation");
        Definition = Bound<CursorFunction>("clang_getCursorDefinition");
        IsInlined = Bound<CursorQuestion>("clang_Cursor_isFunctionInlined");
        IsDefaultConstructor = Bound<CursorQuestion>("clang_CXXConstructor_isDefaultConstructor");
        IsCopyConstructor = Bound<CursorQuestion>("clang_CXXConstructor_isCopyConstructor");
        IsMoveConstructor = Bound<CursorQuestion>("clang_CXXConstructor_isMoveConstructor");
        IsDefaulted = Bound<CursorQuestion>("clang_CXXMethod_isDefaulted");
        IsVirtual = Bound<CursorQuestion>("clang_CXXMethod_isVirtual");
        IsConstMethod = Bound<CursorQuestion>("clang_CXXMethod_isConst");
        IsBitField = Bound<CursorQuestion>("clang_Cursor_isBitField");
        Arguments = Bound<CursorQuestion>("clang_Cursor_getNumArguments");
        Type = Bound<CursorType>("clang_getCursorType");
        ResultType = Bound<CursorType>("clang_getCursorResultType");
        CanonicalType = Bound<TypeFunction>("clang_getCanonicalType");
        ElementType = Bound<TypeFunction>("clang_getArrayElementType");
        IsConstType = Bound<TypeQuestion>("clang_isConstQualifiedType");
        TypeDeclaration = Bound<TypeCursor>("clang_getTypeDeclaration");
        TypeArguments = Bound<TypeCount>("clang_Type_getNumTemplateArguments");
        TypeArgument = Bound<TypeItem>("clang_Type_getTemplateArgumentAsType");
        GivenArguments = Bound<CursorQuestion>("clang_Cursor_getNumTemplateArguments");
        GivenArgument = Bound<CursorTypeItem>("clang_Cursor_getTemplateArgumentType");
        IncludedFile = Bound<CursorItem>("clang_getIncludedFile");
        DiagnosticPlace = Bound<ItemLocation>("clang_getDiagnosticLocation");
        DiagnosticText = Bound<ItemText>("clang_getDiagnosticSpelling");
        Notes = Bound<ItemItem>("clang_getChildDiagnostics");
        NoteCount = Bound<CountFunction>("clang_getNumDiagnosticsInSet");
        Note = Bound<ItemFunction>("clang_getDiagnosticInSet");
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate IntPtr StringFunction(NativeText text);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void StringDisposal(NativeText text);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate NativeText VersionFunction();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate IntPtr IndexFunction(int excludeDeclarationsFromPch, int displayDiagnostics);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ParseFunction(
        IntPtr index,
        IntPtr file,
        IntPtr[] words,
        int count,
        Unsaved[] unsaved,
        uint unsavedCount,
        uint options,
        out IntPtr unit);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void UnitDisposal(IntPtr held);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate uint CountFunction(IntPtr of);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate IntPtr ItemFunction(IntPtr of, uint at);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate NativeText FormatFunction(IntPtr diagnostic, uint options);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate Cursor UnitCursorFunction(IntPtr unit);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int Visitor(Cursor cursor, Cursor parent, IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate uint VisitFunction(Cursor parent, Visitor visitor, IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int MemberVisitor(Cursor member, IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate uint MemberFunction(NativeType type, MemberVisitor visitor, IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate Cursor CursorFunction(Cursor cursor);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int CursorQuestion(Cursor cursor);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate NativeText CursorText(Cursor cursor);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate Place CursorLocation(Cursor cursor);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate PlaceRange CursorExtent(Cursor cursor);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate Place RangeEnd(PlaceRange range);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void LocationFunction(Place place, out IntPtr file, out uint line, out uint column, out uint offset);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate NativeText ItemText(IntPtr of);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate IntPtr ContentsFunction(IntPtr unit, IntPtr file, out nuint length);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void OverriddenFunction(Cursor cursor, out IntPtr overridden, out uint count);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void InclusionVisitor(IntPtr file, IntPtr stack, uint depth, IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void InclusionsFunction(IntPtr unit, InclusionVisitor visitor, IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate Cursor CursorItemFunction(Cursor cursor, uint at);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate NativeType CursorType(Cursor cursor);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate NativeType TypeFunction(NativeType type);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate uint TypeQuestion(NativeType type);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate Cursor TypeCursor(NativeType type);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int TypeCount(NativeType type);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate NativeType TypeItem(NativeType type, uint at);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate NativeType CursorTypeItem(Cursor cursor, uint at);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate IntPtr CursorItem(Cursor cursor);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate IntPtr ItemItem(IntPtr of);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate Place ItemLocation(IntPtr of);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate IntPtr ActionFunction(IntPtr index);

    /// <summary>Told of a reference: its data, and an <see cref="Indexed"/>.</summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void IndexReference(IntPtr data, IntPtr reference);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int IndexUnitFunction(IntPtr action, IntPtr data, IntPtr[] told, uint size, uint options, IntPtr unit);

    /// <summary>Asked only while the index is made, for the place is one of its own.</summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void IndexPlaceFunction(IndexPlace place, IntPtr none, out IntPtr file, out uint line, out uint column, out uint offset);

    /// <summary>The kinds of a cursor this tool reads, by libclang's own numbers.</summary>
    internal static class Kinds
    {
        internal const int Struct = 2, Union = 3, Class = 4, Enum = 5, Field = 6, EnumConstant = 7, Function = 8, Variable = 9, Parameter = 10, Typedef = 20, Method = 21,
            Namespace = 22, Constructor = 24, Destructor = 25, Conversion = 26, TypeParameter = 27, ValueParameter = 28, TemplateParameter = 29, FunctionTemplate = 30,
            ClassTemplate = 31, PartialSpecialization = 32, NamespaceAlias = 33, Using = 35, TypeAlias = 36, TypeRef = 43, Base = 44, TemplateRef = 45, NamespaceRef = 46, MemberRef = 47,
            LabelRef = 48, OverloadedRef = 49, VariableRef = 50, NameUse = 101, MemberUse = 102, Call = 103, IntegerLiteral = 106, Cast = 117, InitializerList = 119, StaticCast = 124, ReinterpretCast = 126, FunctionalCast = 128, Measure = 136, ParenthesesList = 155, BitCast = 280, Lambda = 144, FirstExpression = 100, LastExpression = 199,
            Label = 201, Compound = 202, FirstAttribute = 400, Alignment = 441, LastAttribute = 499, RangeFor = 225, MacroDefinition = 501, MacroUse = 502, Inclusion = 503, AliasTemplate = 601, Concept = 604;

        /// <summary>One libclang gives no kind of its own: the variable a template of one declares, and what a structured binding does.</summary>
        internal const int Unexposed = 1;

        /// <summary>An expression libclang gives no kind of its own.</summary>
        internal const int UnexposedExpression = 100;
    }

    /// <summary>The kinds of a type this tool tells apart, by libclang's own numbers.</summary>
    internal static class TypeKinds
    {
        internal const int Unexposed = 1, Void = 2, PlainChar = 4, UnsignedChar = 5, Char = 13, SignedChar = 14, Dependent = 26, Pointer = 101, Reference = 103, MovedReference = 104, ConstantArray = 112, IncompleteArray = 114;
    }

    internal StringFunction TextOf { get; }

    internal StringDisposal Dispose { get; }

    internal VersionFunction VersionOf { get; }

    internal IndexFunction CreateIndex { get; }

    internal ParseFunction ParseUnit { get; }

    internal UnitDisposal DisposeUnit { get; }

    internal CountFunction Diagnostics { get; }

    internal ItemFunction Diagnostic { get; }

    internal UnitDisposal DisposeDiagnostic { get; }

    internal CountFunction Severity { get; }

    internal FormatFunction Format { get; }

    internal UnitCursorFunction UnitCursor { get; }

    internal VisitFunction Visit { get; }

    /// <summary>The functions of a class, of an instance of a template too, which a walk says none of; null where clang is older.</summary>
    internal MemberFunction VisitMethods { get; }

    /// <summary>The bases of a class, as <see cref="VisitMethods"/>.</summary>
    internal MemberFunction VisitBases { get; }

    /// <summary>The fields of a class, of an instance of a template with their own initializers.</summary>
    internal MemberFunction VisitFields { get; }

    internal CursorFunction Referenced { get; }

    internal CursorFunction Template { get; }

    internal CursorFunction Canonical { get; }

    internal CursorFunction ParentOf { get; }

    internal CursorQuestion IsNull { get; }

    internal CursorQuestion IsDefinition { get; }

    internal CursorQuestion IsDispatched { get; }

    /// <summary>What a template's instances are (<see cref="Kinds"/>).</summary>
    internal CursorQuestion TemplatedKind { get; }

    internal CursorQuestion Linkage { get; }

    internal CursorText Symbol { get; }

    internal CursorText Spelling { get; }

    internal CursorText DisplayName { get; }

    internal CursorLocation Location { get; }

    internal CursorExtent Extent { get; }

    internal RangeEnd End { get; }

    internal LocationFunction Expansion { get; }

    internal ItemText FileName { get; }

    /// <summary>What a unit was read of in one of its files, as clang holds it.</summary>
    internal ContentsFunction FileContents { get; }

    internal OverriddenFunction Overridden { get; }

    internal UnitDisposal DisposeOverridden { get; }

    internal InclusionsFunction Inclusions { get; }

    /// <summary>How many declarations a name of several is of.</summary>
    internal CursorQuestion Overloads { get; }

    internal CursorItemFunction Overload { get; }

    internal ActionFunction CreateAction { get; }

    internal UnitDisposal DisposeAction { get; }

    internal IndexPlaceFunction IndexedAt { get; }

    private IndexUnitFunction IndexParsed { get; }

    internal RangeEnd Start { get; }

    /// <summary>A parameter of a function.</summary>
    internal CursorItemFunction Argument { get; }

    internal TypeFunction PointeeType { get; }

    /// <summary>The type a declaration gives another name.</summary>
    internal CursorType AliasedType { get; }

    /// <summary>Where the text a place is of is written: in the macro, where one writes it.</summary>
    internal LocationFunction WrittenAt { get; }

    internal CursorFunction Definition { get; }

    internal CursorQuestion IsInlined { get; }

    internal CursorQuestion IsDefaultConstructor { get; }

    internal CursorQuestion IsCopyConstructor { get; }

    internal CursorQuestion IsMoveConstructor { get; }

    internal CursorQuestion IsDefaulted { get; }

    internal CursorQuestion IsVirtual { get; }

    internal CursorQuestion IsConstMethod { get; }

    internal CursorQuestion IsBitField { get; }

    internal CursorQuestion Arguments { get; }

    internal CursorType Type { get; }

    internal CursorType ResultType { get; }

    internal TypeFunction CanonicalType { get; }

    internal TypeFunction ElementType { get; }

    internal TypeQuestion IsConstType { get; }

    internal TypeCursor TypeDeclaration { get; }

    /// <summary>How many arguments the template of a type is given; -1 of a type of none.</summary>
    internal TypeCount TypeArguments { get; }

    /// <summary>One of them, a type of no kind where it is none.</summary>
    internal TypeItem TypeArgument { get; }

    /// <summary>How many arguments the template of a function is given; -1 of a function of none.</summary>
    internal CursorQuestion GivenArguments { get; }

    /// <summary>One of them, as <see cref="TypeArgument"/>.</summary>
    internal CursorTypeItem GivenArgument { get; }

    /// <summary>The file an inclusion takes in; none where clang found none.</summary>
    internal CursorItem IncludedFile { get; }

    internal ItemLocation DiagnosticPlace { get; }

    internal ItemText DiagnosticText { get; }

    /// <summary>The notes under a diagnostic, and the lines that say what took its file in.</summary>
    internal ItemItem Notes { get; }

    internal CountFunction NoteCount { get; }

    internal ItemFunction Note { get; }

    /// <summary>The library at <paramref name="path"/>, bound; or null and why.</summary>
    /// <param name="path">The library's whole path.</param>
    /// <param name="why">Why it could not be: what the system said of it, or the function it lacks.</param>
    internal static ClangLibrary? TryLoad(string path, out string? why)
    {
        try
        {
            var library = NativeLibrary.Load(path);

            if (!NativeLibrary.TryGetExport(library, Members, out _))
            {
                why = TooOld(Told(library), new HostPlatform().Current);
                return null;
            }

            why = null;
            return new(library);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            why = ex.Message;
            return null;
        }
    }

    /// <summary>What is said of the clang that says <paramref name="version"/> of itself and lacks <see cref="Members"/>: that it is too old to be asked, and what installs one that is not.</summary>
    internal static string TooOld(string version, PlatformId system)
        => $"it is too old: it says it is '{version}', and does not tell what an instance of a template holds, without which a test would be missed in silence. {ClangInstalls.Needed(system)}";

    /// <summary>What the clang of <paramref name="library"/> says of itself, asked by the functions every libclang has.</summary>
    private static string Told(IntPtr library)
    {
        var text = Marshal.GetDelegateForFunctionPointer<VersionFunction>(NativeLibrary.GetExport(library, "clang_getClangVersion"))();
        var said = Marshal.PtrToStringUTF8(Marshal.GetDelegateForFunctionPointer<StringFunction>(NativeLibrary.GetExport(library, "clang_getCString"))(text)) ?? string.Empty;
        Marshal.GetDelegateForFunctionPointer<StringDisposal>(NativeLibrary.GetExport(library, "clang_disposeString"))(text);
        return said;
    }

    /// <summary>
    /// Parses the file <paramref name="words"/> compile, a program and its options, as clang's own driver takes them, each file of
    /// <paramref name="texts"/> read as the text given and not as it stands; its error, 0 for none.
    /// </summary>
    internal int Parse(IntPtr index, IReadOnlyList<string> words, uint options, IReadOnlyDictionary<string, string> texts, out IntPtr unit)
    {
        var given = words.Select(Marshal.StringToCoTaskMemUTF8).ToArray();
        var unsaved = texts.Select(text => new Unsaved(Marshal.StringToCoTaskMemUTF8(text.Key), Marshal.StringToCoTaskMemUTF8(text.Value), new CULong((uint)System.Text.Encoding.UTF8.GetByteCount(text.Value)))).ToArray();

        try
        {
            return ParseUnit(index, IntPtr.Zero, given, given.Length, unsaved, (uint)unsaved.Length, options, out unit);
        }
        finally
        {
            foreach (var held in given.Concat(unsaved.SelectMany(text => new[] { text.File, text.Text })))
            {
                Marshal.FreeCoTaskMem(held);
            }
        }
    }

    /// <summary>Tells <paramref name="told"/> each reference of the parsed <paramref name="unit"/> clang's index holds: what the code means, where the walk of its tree gives what it writes.</summary>
    /// <exception cref="InvalidOperationException">Clang could not make the index.</exception>
    internal void IndexUnit(IntPtr action, IntPtr unit, IndexReference told)
    {
        // IndexerCallbacks: eight functions, the last told of a reference.
        var calls = new IntPtr[8];
        calls[^1] = Marshal.GetFunctionPointerForDelegate(told);
        var ended = IndexParsed(action, IntPtr.Zero, calls, (uint)(calls.Length * IntPtr.Size), IndexInstances, unit);
        GC.KeepAlive(told);

        if (ended != 0)
        {
            throw new InvalidOperationException(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"clang could not index it (its error {ended})"));
        }
    }

    /// <summary>The text of <paramref name="text"/>, which is given back to the library.</summary>
    internal string Take(NativeText text)
    {
        var taken = Marshal.PtrToStringUTF8(TextOf(text)) ?? string.Empty;
        Dispose(text);
        return taken;
    }

    /// <summary>A file read as a text given: its path, the text and the text's length in bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Unsaved(IntPtr File, IntPtr Text, CULong Length);

    /// <summary>A text of the library's.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct NativeText
    {
        private readonly IntPtr _data;
        private readonly uint _flags;
    }

    /// <summary>A node of clang's own tree.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Cursor
    {
        /// <summary>What it is (<see cref="Kinds"/>).</summary>
        internal readonly int Kind;
        private readonly int _more;
        private readonly IntPtr _first;
        private readonly IntPtr _second;
        private readonly IntPtr _third;
    }

    /// <summary>A place in a file.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct Place
    {
        private readonly IntPtr _first;
        private readonly IntPtr _second;
        private readonly uint _at;
    }

    /// <summary>A type of clang's.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct NativeType
    {
        /// <summary>What it is (<see cref="TypeKinds"/>).</summary>
        internal readonly int Kind;
        private readonly IntPtr _first;
        private readonly IntPtr _second;
    }

    /// <summary>A place as clang's index says it (<c>CXIdxLoc</c>).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct IndexPlace
    {
        private readonly IntPtr _first;
        private readonly IntPtr _second;
        private readonly uint _at;
    }

    /// <summary>A reference clang's index says (<c>CXIdxEntityRefInfo</c>), but for its last part, which says how it is used.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct Indexed
    {
        private readonly int _kind;

        /// <summary>What refers.</summary>
        internal readonly Cursor Cursor;
        internal readonly IndexPlace Place;

        /// <summary>What it is to: an <see cref="IndexedEntity"/>.</summary>
        internal readonly IntPtr Entity;

        /// <summary>The declaration it stands in, one too; none outside any.</summary>
        internal readonly IntPtr Parent;
        private readonly IntPtr _container;
    }

    /// <summary>What a reference is to (<c>CXIdxEntityInfo</c>), but for its attributes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct IndexedEntity
    {
        private readonly int _kind;
        private readonly int _template;
        private readonly int _language;
        private readonly IntPtr _name;
        private readonly IntPtr _symbol;
        internal readonly Cursor Cursor;
    }

    /// <summary>A stretch of a file.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct PlaceRange
    {
        private readonly IntPtr _first;
        private readonly IntPtr _second;
        private readonly uint _begin;
        private readonly uint _end;
    }
}
