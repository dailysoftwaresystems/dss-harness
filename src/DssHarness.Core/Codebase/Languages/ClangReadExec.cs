using System.Text;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The child that reads C and C++ through libclang: the hidden <c>graph-read cpp</c> (<see cref="CodeGraphReadingChildren"/>), which <see cref="ClangReaders"/> starts.
/// It says the clang it loaded, is told which files the graph links, then answers each line of its input - a file and how the build compiles it - with a line of
/// its own, in order, until its input ends - or until libclang crashed on a file and caught it, since what the library holds
/// is then no longer to be trusted: it says so with that file's answer, and ends. Native code reads there what an agent may have written, so a crash of it
/// ends this child and one file's reading, and never the tool.
/// </summary>
internal sealed class ClangReadExec : ICodeGraphReadingChild
{
    /// <summary>The language's name (<see cref="Language"/>).</summary>
    internal const string Named = "cpp";

    /// <summary>What it exits with where libclang could not be loaded: said on its error stream, no file read.</summary>
    public const int NotLoaded = 3;

    /// <summary>The words that start the child: the library it loads, the folder of clang's own headers and the root of the tree whose files are answered for.</summary>
    internal static IReadOnlyList<string> Words(ClangInstall clang, string root) => CodeGraphReadingChildren.Words(Named, clang.Library, clang.Resources, root);

    /// <inheritdoc/>
    public string Language => Named;

    /// <inheritdoc/>
    public int Run(IReadOnlyList<string> arguments, TextReader input, Stream output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments is [var library, var resources, var root])
        {
            return Run(library, resources, root, input, output, error);
        }

        error.WriteLine("it takes the library to load, the folder of clang's own headers and the root of the tree");
        return (int)HarnessExit.UsageError;
    }

    /// <summary>Reads each file <paramref name="input"/> asks for and answers on <paramref name="output"/>; what the process exits with.</summary>
    /// <param name="path">The library's path.</param>
    /// <param name="resources">The folder of clang's own headers.</param>
    /// <param name="root">The tree's root.</param>
    /// <param name="input">The graph's files, then the questions, a line each (<see cref="ClangQuestion"/>).</param>
    /// <param name="output">Where the answers go, a line each.</param>
    /// <param name="error">Where it says why it read nothing.</param>
    private static int Run(string path, string resources, string root, TextReader input, Stream output, TextWriter error)
    {
        if (ClangLibrary.TryLoad(path, out var why) is not { } library)
        {
            error.WriteLine(why);
            return NotLoaded;
        }

        Answer(output, writer => writer.WriteString("clang", library.Take(library.VersionOf())));

        if (input.ReadLine() is not { } listed)
        {
            return 0;
        }

        var reader = new ClangReader(library, resources, Path.GetDirectoryName(Path.GetFullPath(path))!, new(new PhysicalFileSystem(FilePermissionsFactory.Create()), root, ClangQuestion.FilesOf(listed)));

        while (input.ReadLine() is { } line)
        {
            var answer = reader.Read(ClangQuestion.Of(line), out var crashed);
            Answer(
                output,
                writer =>
                {
                    if (answer.Unit is { } unit)
                    {
                        unit.Write(writer);
                    }
                    else
                    {
                        writer.WriteString("problem", answer.Problem);
                        writer.WriteNumber("failure", (int)answer.Failure);

                        // Said with the answer, so no file is handed to a child that is ending.
                        writer.WriteBoolean("ends", crashed);
                        ClangUnit.WriteTexts(writer, "files", answer.Read);
                        ClangUnit.WriteTexts(writer, "trees", answer.Trees);
                        ClangUnit.WriteTexts(writer, "contents", answer.Held);
                        ClangUnit.WriteTexts(writer, "missing", answer.Missing);
                    }

                    ClangUnit.WriteTexts(writer, "asked", answer.Asked);
                    ClangUnit.WriteTexts(writer, "askedOutside", answer.AskedOutside);
                    ClangUnit.WriteTexts(writer, "sought", answer.Sought.Keys);
                    ClangUnit.WriteTexts(writer, "soughtOf", answer.Sought.Values);
                    ClangUnit.WriteTexts(writer, "through", answer.Links.Keys);
                    ClangUnit.WriteTexts(writer, "throughOf", answer.Links.Values);
                });

            if (crashed)
            {
                return 0;
            }
        }

        return 0;
    }

    private static void Answer(Stream output, Action<Utf8JsonWriter> write)
    {
        using (var writer = new Utf8JsonWriter(output, JsonDepth.Writer))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        output.Write(Encoding.UTF8.GetBytes("\n"));
        output.Flush();
    }
}
