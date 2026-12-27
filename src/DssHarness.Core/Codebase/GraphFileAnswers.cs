namespace DssHarness.Core.Codebase;

/// <summary>
/// What a question asked of a whole tree looks for in a file's extract, and that file holds: the graph's lookups keep it of each
/// file, so such a question reads the extracts of the files that can answer it and of no other.
/// </summary>
[Flags]
internal enum GraphFileAnswers
{
    /// <summary>None of it: no such question is answered by the file.</summary>
    None = 0,

    /// <summary>What a project's own code reaches and declares (<see cref="FileExtract.Built"/>).</summary>
    OwnCode = 1,

    /// <summary>A declaration a runner may list, or a test that is run with what holds it (<see cref="ExtractNode.Listed"/>, <see cref="ExtractNode.WithHolder"/>).</summary>
    Tests = 2,

    /// <summary>A mark that its resolver bound it to nothing (<see cref="CodeGraphResolverMarks.Unbound"/>), or a name written in it (<see cref="ExtractDynamic.Unbound"/>).</summary>
    Unbound = 4,

    /// <summary>What may say which of the code below a project is its own (<see cref="FileExtract.SaysOfCode"/>).</summary>
    SaysOfCode = 8,

    /// <summary>What a telling of the generators of the tree's projects reads (<see cref="ICodeGraphResolver.TellsOfGenerators"/>).</summary>
    Generators = 16,

    /// <summary>A declaration a program begins at (<see cref="ExtractNode.Entry"/>).</summary>
    Entries = 32,

    /// <summary>What its resolver lacked to bind its project (<see cref="FileExtract.Lack"/>), or the project it declares (<see cref="ExtractBuilt.Lack"/>).</summary>
    Lacking = 64,

    /// <summary>That what a project is built on may be more than its files tell (<see cref="FileExtract.ProjectsUnseen"/>).</summary>
    ProjectsUnseen = 128,

    /// <summary>A mark that some build of its project does not bind it whole (<see cref="CodeGraphResolverMarks.PartlyBound"/>).</summary>
    PartlyBound = 256,
}

/// <summary>The one reading of what an extract answers (<see cref="GraphFileAnswers"/>).</summary>
internal static class GraphFileAnswersOf
{
    /// <summary>
    /// What <paramref name="extract"/> holds of it but <see cref="GraphFileAnswers.Generators"/>, which its resolver alone tells. A
    /// use of a macro counts as a test it may be: the link says whether it is one.
    /// </summary>
    /// <param name="extract">A file's extract; null where the graph holds none.</param>
    public static GraphFileAnswers Extract(FileExtract? extract)
        => extract is null ? GraphFileAnswers.None
            : (extract.Built is null ? GraphFileAnswers.None : GraphFileAnswers.OwnCode)
                | (Work.Each(extract.Nodes).Any(node => node.Listed is not null || (node.WithHolder && (node.Test || node.TestByMacro))) ? GraphFileAnswers.Tests : GraphFileAnswers.None)
                | (extract.Dynamic.Any(mark => mark.Kind == CodeGraphResolverMarks.Unbound || mark.Unbound is not null) ? GraphFileAnswers.Unbound : GraphFileAnswers.None)
                | (extract.Dynamic.Any(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound) ? GraphFileAnswers.PartlyBound : GraphFileAnswers.None)
                | (extract.Nodes.Any(node => node.Entry) ? GraphFileAnswers.Entries : GraphFileAnswers.None)
                | (extract.Lack is null && extract.Built?.Lack is null ? GraphFileAnswers.None : GraphFileAnswers.Lacking)
                | (extract.ProjectsUnseen ? GraphFileAnswers.ProjectsUnseen : GraphFileAnswers.None)
                | (extract.SaysOfCode ? GraphFileAnswers.SaysOfCode : GraphFileAnswers.None);
}
