using System.Globalization;
using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>What the extract of a project file says of other files, each thing it says as one text, which a test holds whole.</summary>
internal static class ProjectExtracts
{
    /// <summary>
    /// Each of <paramref name="items"/>: its line and its files, then what it leaves out of them after <c>-</c>, where the
    /// project sees them after <c>-&gt;</c>, <c>copied</c> where it copies them there, the name it embeds them by after
    /// <c>=</c>, and <c>built</c> where the build makes something of them.
    /// </summary>
    public static string[] Items(IReadOnlyList<ExtractItem>? items)
        => [.. (items ?? []).Select(item => string.Create(
            CultureInfo.InvariantCulture,
            $"{item.Line}: {string.Join(", ", item.Files)}{(item.Except is { } except ? $" - {string.Join(", ", except)}" : "")}{(item.Seen is { } seen ? $" -> {seen}" : "")}{(item.Copies ? " copied" : "")}{(item.Embedded is { } embedded ? $" = {embedded}" : "")}{(item.Builds ? " built" : "")}"))];

    /// <summary>
    /// Each import of <paramref name="imports"/>, none of which makes a name visible: its line, its form where that is no
    /// path's, what it names (<see cref="Target"/>), after <c>from</c> the directory that is looked for in first and then in each above it,
    /// <c>at every level</c> where it is looked for there and in each directory above it, and after <c>|</c> each that
    /// stands in for it.
    /// </summary>
    public static string[] Imports(IEnumerable<ExtractImport> imports)
    {
        var runs = new List<string>();

        foreach (var import in imports)
        {
            Assert.NotNull(import.Show);
            Assert.Empty(import.Show);
            Assert.Equal(new ExtractImport(import.Form, import.Target, import.Line) { From = import.From, EveryLevel = import.EveryLevel, Show = import.Show, Fallback = import.Fallback, Through = import.Through }, import);

            var target = Target(import.Target, import.Through);

            if (import.Fallback)
            {
                runs[^1] += $" | {target}";
            }
            else
            {
                runs.Add(string.Create(CultureInfo.InvariantCulture, $"{import.Line}: {(import.Form == CodeImportForms.Relative ? "" : $"{import.Form} ")}{target}{(import.From is { } from ? $" from {from}" : "")}{(import.EveryLevel ? " at every level" : "")}"));
            }
        }

        return [.. runs];
    }

    /// <summary>
    /// What an import names, as a row writes it: <paramref name="named"/>, and after <c>by</c> the lookup where it is the file the
    /// manifest named says its directory is loaded as (<see cref="ExtractImport.Through"/>), not the one named.
    /// </summary>
    public static string Target(string named, string? through) => through is null ? named : $"{named} by {through}";

    /// <summary>
    /// The imports <paramref name="extractor"/> makes of what the file at <paramref name="path"/> itself writes
    /// (<see cref="Imports"/>): all but those of what its tools look for by names of their own, which are its last, and
    /// the only ones of a file that writes nothing - and but those it makes for the files of another language
    /// (<see cref="ExtractImport.Of"/>), which no file it names is.
    /// </summary>
    public static string[] Written(ICodeGraphExtractor extractor, string path, string text)
    {
        var found = extractor.Extract(new CodeFileInput(path, string.Empty)).Imports;
        var imports = extractor.Extract(new CodeFileInput(path, text)).Imports.Where(import => import.Of is null).ToList();

        Assert.Equal(Imports(found), Imports(imports.TakeLast(found.Count)));

        return Imports(imports.SkipLast(found.Count));
    }

    /// <summary>
    /// Holds that the file at <paramref name="path"/>, whose <paramref name="text"/> names no file of what its project is
    /// built or tested with, imports what the tools look for, in order and on its first line: each of
    /// <paramref name="beside"/> in its own directory, and then each of <paramref name="above"/> there and in each
    /// directory above it, one import of every level, however deep the file stands.
    /// </summary>
    public static void Found(ICodeGraphExtractor extractor, string path, string text, string[] beside, string[] above)
        => Assert.Equal(
            beside.Select(name => $"1: {name}").Concat(above.Select(name => $"1: {name} at every level")),
            Imports(extractor.Extract(new CodeFileInput(path, text)).Imports));
}
