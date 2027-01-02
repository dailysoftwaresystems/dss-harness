using System.Xml;

namespace DssHarness.Core.Build;

/// <summary>
/// How MSBuild reads a file of a project as XML (dotnet/msbuild main's src/Build/Xml/XmlReaderExtension.cs: an
/// <c>XmlTextReader</c> whose document type is ignored): a document type is read past, so a file that declares one is a
/// project as any other, and an entity it declares is none, at which MSBuild loads no more of the file; a character written
/// by its number is taken whatever it is; and nothing the file names is fetched. Comments and processing instructions hand
/// an evaluation nothing, so a reader of a project's file is never given them. The one place it is said, for every reader
/// of such a file: what chooses a build (<see cref="MadeVariables"/>, <see cref="UpwardLookups"/>), what a project's build
/// leaves where (<see cref="Projects.DotnetBuildOutputs"/>) and the codebase graph's, of a project, a solution and a
/// <c>.props</c> or <c>.targets</c> one imports.
/// </summary>
internal static class MSBuildXml
{
    /// <summary>The settings of every reader of a project's file.</summary>
    private static readonly XmlReaderSettings Settings = new()
    {
        DtdProcessing = DtdProcessing.Ignore,
        XmlResolver = null,
        CheckCharacters = false,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
    };

    /// <summary>A reader of <paramref name="text"/>, a project's file, that throws <see cref="XmlException"/> where MSBuild would load no such file.</summary>
    /// <param name="text">The file's text.</param>
    public static XmlReader Reader(TextReader text) => XmlReader.Create(text, Settings);

    /// <summary>
    /// What <paramref name="text"/>, a project's file, writes out: each property by its name with its text, and each item by its name with what it includes, where neither names another property or
    /// item, whatever condition stands on it. None of a file that is no project's, or was not read: it is asked what a build may come to, never what it is.
    /// </summary>
    /// <param name="text">The file's text; null where it was not read.</param>
    public static IReadOnlyList<(string Name, string Value)> Values(string? text)
    {
        var values = new List<(string Name, string Value)>();

        if (text is null)
        {
            return values;
        }

        try
        {
            using var reader = Reader(new StringReader(text));
            var name = string.Empty;

            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    name = reader.LocalName;
                    Add(name, reader.GetAttribute("Include") ?? reader.GetAttribute("Update"));
                }
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
                {
                    Add(name, reader.Value);
                }
            }
        }
        catch (XmlException unread)
        {
            // What was read before it stands: the build says what is wrong with the file.
            _ = unread;
        }

        return values;

        void Add(string name, string? value)
        {
            if (value?.Trim() is { Length: > 0 } written && !written.Contains("$(", StringComparison.Ordinal) && !written.Contains("@(", StringComparison.Ordinal))
            {
                values.Add((name, written));
            }
        }
    }
}
