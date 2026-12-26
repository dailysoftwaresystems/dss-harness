using System.Globalization;
using System.Text.RegularExpressions;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What a project tells mypy that has no place in a run that is asked what each name is bound to: to say no error of a module or of a
/// file, by which mypy looks into none of its functions' bodies and says nothing of what they reach; and to write a report, a file of
/// tests' results or its cache beside the code, which the graph never has it do; to install the stubs it finds missing, by pip and from the network, into the project's own environment;
/// to start workers, whose files stand there while they run; and to stop for a person. Such a run's errors are shown to nobody, so the project's own checking loses nothing by it. mypy has no option that takes one back: a copy of the
/// configuration is handed it without them, and a copy of a file without the comment, its lines and its columns the same.
/// </summary>
internal static class MypySettings
{
    /// <summary>What a name of an option left out begins with, its number after it: a name mypy knows no option of, which it passes by.</summary>
    internal const string LeftOut = "dssharness_left_out_";

    /// <summary>A name of an option left out where one is set: at a line's beginning, in a table written in one line, or the last of names joined by dots.</summary>
    private static readonly Lazy<Regex> Option = new(() => LinearRegex.Compile(
        @"(?<before>^[ \t]*|[{,.][ \t]*)(?<quote>[""']?)(?<name>ignore_errors|install_types|non_interactive|num_workers|[a-z_]+_report|junit_xml|bazel|cache_map|pdb|raise_exceptions|timing_stats|line_checking_stats|dump_[a-z_]+)(?<after>[""']?[ \t]*[=:])", RegexOptions.Multiline));

    /// <summary>The folder of its configuration, as mypy has a configuration name it.</summary>
    private static readonly string[] Beside = ["${MYPY_CONFIG_FILE_DIR}", "$MYPY_CONFIG_FILE_DIR"];

    /// <summary>What a configuration sets of mypy's plugins: a list, a string, or a line with those after it that are set in.</summary>
    private static readonly Lazy<Regex> Plugins = new(() => LinearRegex.Compile(
        @"(?<before>(?:^[ \t]*|[{,.][ \t]*)[""']?plugins[""']?[ \t]*[=:][ \t]*)(?<value>\[[^\]]*\]|""[^""\n]*""|'[^'\n]*'|[^\n]*(?:\n[ \t]+[^\n]*)*)", RegexOptions.Multiline));

    /// <summary>One of them, as mypy takes them apart: at a comma or a line's end, a file's path or a module's name, and after a colon what in it makes the plugin. In a list each is quoted.</summary>
    private static readonly Lazy<Regex> Plugin = new(() => LinearRegex.Compile(@"(?<path>[^\s,\[\]""'](?:[^,\[\]""'\r\n]*[^\s,\[\]""'])?)"));

    /// <summary>
    /// The configuration <paramref name="text"/> without what is left out, for a copy that stands in another folder: what it names
    /// from its own folder - its plugins' files, and what mypy's name for that folder begins - named whole. Null where it sets nothing that is left out, and is handed as it is.
    /// </summary>
    /// <param name="text">What the configuration holds.</param>
    /// <param name="folder">The folder it stands in, full.</param>
    /// <param name="isFile">Whether a file is there, by its full path.</param>
    public static string? Without(string text, string folder, Func<string, bool> isFile)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(isFile);

        var left = 0;
        var without = Option.Value.Replace(text, set => $"{set.Groups["before"].Value}{set.Groups["quote"].Value}{LeftOut}{(++left).ToString(CultureInfo.InvariantCulture)}{set.Groups["after"].Value}");

        if (left == 0)
        {
            return null;
        }

        var whole = CodeGraphIds.Slashed(folder);
        without = Beside.Aggregate(without, (held, named) => held.Replace(named, whole, StringComparison.Ordinal));

        return Plugins.Value.Replace(without, set => set.Groups["before"].Value + Plugin.Value.Replace(set.Groups["value"].Value, named => Whole(named.Value)));

        // A plugin's file named whole, with what makes it after the last colon of its name: none of a drive's, which stands in the folders before that.
        string Whole(string plugin)
        {
            var colon = plugin.LastIndexOf(':') is var at && at > plugin.AsSpan().LastIndexOfAny('/', '\\') ? at : -1;
            var path = colon < 0 ? plugin : plugin[..colon];
            return path.EndsWith(".py", StringComparison.Ordinal) && !Path.IsPathRooted(path) && isFile(Path.GetFullPath(path, folder)) ? $"{whole}/{CodeGraphIds.Slashed(plugin)}" : plugin;
        }
    }

    /// <summary>A comment by which mypy takes a whole file for code that is never run, where it stands before the file's code.</summary>
    private static readonly Lazy<Regex> Ignored = new(() => LinearRegex.Compile(@"^[ \t\f]*#[ \t]*type:[ \t]*ignore[ \t]*(?:\[[^\]]*\][ \t]*)?(?:$|#)"));

    /// <summary>The beginning of a line that sets mypy's options for its file.</summary>
    private const string Inline = "# mypy: ";

    /// <summary>
    /// The Python file <paramref name="text"/>, without the comments by which mypy says nothing of what it reaches - <c># mypy: ignore-errors</c>,
    /// and a <c># type: ignore</c> before its code -, each character of it another's at the same place; null where it has none. A step a line.
    /// </summary>
    /// <param name="text">What the file holds.</param>
    public static byte[]? Without(ReadOnlySpan<byte> text)
    {
        byte[]? without = null;
        var before = true;

        for (var at = 0; at < text.Length;)
        {
            Work.Step();
            var end = text[at..].IndexOf((byte)'\n') is var stop and >= 0 ? at + stop : text.Length;
            var line = System.Text.Encoding.Latin1.GetString(text[at..end]).TrimEnd('\r');
            var mark = at == 0 && line.StartsWith("\u00ef\u00bb\u00bf", StringComparison.Ordinal) ? 3 : 0;
            line = line[mark..];

            if ((line.StartsWith(Inline, StringComparison.Ordinal) && line[Inline.Length..].Replace('_', '-').Contains("ignore-errors", StringComparison.Ordinal)) || (before && Ignored.Value.IsMatch(line)))
            {
                without ??= text.ToArray();
                without[at + mark + line.IndexOf(':', StringComparison.Ordinal)] = (byte)' ';
            }

            before &= line.AsSpan().Trim(" \t\f") is [] or ['#', ..];
            at = end + 1;
        }

        return without;
    }
}
