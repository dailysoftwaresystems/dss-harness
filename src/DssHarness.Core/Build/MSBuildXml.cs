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
}
