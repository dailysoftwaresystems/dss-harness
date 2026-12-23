using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using DssHarness.Core;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// The source generators a C# project's build runs that no table names: .NET's own by the one table of what each writes, every
/// other read from the metadata of the assemblies the project takes in, and what cannot be read said - each assembly and
/// restore as it stands now, whatever its size and write time, and each package's folder as it stands at each pass.
/// </summary>
public sealed class CodeGeneratorsTests
{
    /// <summary>A generator's type no table names, and one nested in a type, which an assembly of the tests declares.</summary>
    private static readonly string[] Unknown = ["Acme.Gen.Outer+Inner", "Acme.Gen.Writer"];

    /// <summary>
    /// The one table names each of .NET's own generators by the full name of its type, with what it writes, the attributes it
    /// keys on - each an attribute's class, by its full metadata name, as the generator finds it - and the page of Microsoft's
    /// documentation that says so; the marks of them all are those attributes, each once, by that name and by the name each
    /// is written by last.
    /// </summary>
    [Fact]
    public void TheTable_NamesEachOfDotNetsOwnGenerators_WithWhatItWritesAndWhereThatIsSaid()
    {
        Assert.Equal(
            [
                "Microsoft.AspNetCore.Http.RequestDelegateGenerator.RequestDelegateGenerator",
                "Microsoft.AspNetCore.SourceGenerators.PublicProgramSourceGenerator",
                "Microsoft.Extensions.Configuration.Binder.SourceGeneration.ConfigurationBindingGenerator",
                "Microsoft.Extensions.Logging.Generators.LoggerMessageGenerator",
                "Microsoft.Extensions.Options.Generators.OptionsValidatorGenerator",
                "Microsoft.Extensions.Validation.ValidationsGenerator",
                "Microsoft.Interop.ComClassGenerator",
                "Microsoft.Interop.ComInterfaceGenerator",
                "Microsoft.Interop.JavaScript.JSExportGenerator",
                "Microsoft.Interop.JavaScript.JSImportGenerator",
                "Microsoft.Interop.LibraryImportGenerator",
                "Microsoft.Interop.VtableIndexStubGenerator",
                "System.Text.Json.SourceGeneration.JsonSourceGenerator",
                "System.Text.RegularExpressions.Generator.RegexGenerator",
                "System.Windows.Forms.CSharp.Generators.ApplicationConfiguration.ApplicationConfigurationGenerator",
                "System.Windows.Forms.Generators.ApplicationConfigurationGenerator",
            ],
            CSharpGenerators.Known.Keys.Order(StringComparer.Ordinal));
        Assert.All(CSharpGenerators.Known, entry =>
        {
            Assert.Equal(entry.Key, entry.Value.Name);
            Assert.NotEqual(string.Empty, entry.Value.Writes);
            Assert.StartsWith("https://learn.microsoft.com/", entry.Value.Documentation, StringComparison.Ordinal);
            Assert.All(entry.Value.Marks, mark => Assert.Matches("^([A-Za-z]+[.])+[A-Za-z]+Attribute$", mark));
        });
        Assert.Equal(
            [
                "GeneratedComClassAttribute",
                "GeneratedComInterfaceAttribute",
                "GeneratedRegexAttribute",
                "JSExportAttribute",
                "JSImportAttribute",
                "JsonSerializableAttribute",
                "LibraryImportAttribute",
                "LoggerMessageAttribute",
                "OptionsValidatorAttribute",
                "VirtualMethodIndexAttribute",
            ],
            CSharpGenerators.Marks.Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                "Microsoft.Extensions.Logging.LoggerMessageAttribute",
                "Microsoft.Extensions.Options.OptionsValidatorAttribute",
                "System.Runtime.InteropServices.JavaScript.JSExportAttribute",
                "System.Runtime.InteropServices.JavaScript.JSImportAttribute",
                "System.Runtime.InteropServices.LibraryImportAttribute",
                "System.Runtime.InteropServices.Marshalling.GeneratedComClassAttribute",
                "System.Runtime.InteropServices.Marshalling.GeneratedComInterfaceAttribute",
                "System.Runtime.InteropServices.Marshalling.VirtualMethodIndexAttribute",
                "System.Text.Json.Serialization.JsonSerializableAttribute",
                "System.Text.RegularExpressions.GeneratedRegexAttribute",
            ],
            CSharpGenerators.MarkNames.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What an assembly declares is each type marked as a generator, by its full name - one nested by those of the types it is
    /// in - whether the mark is the compiler's attribute it references or one of its own by that name; never a type marked by
    /// another attribute. Bytes that are no assembly declare nothing that can be told.
    /// </summary>
    [Fact]
    public void WhatAnAssemblyDeclares_IsEachTypeMarkedAGenerator_ReadFromItsMetadata()
    {
        Assert.Equal([.. Unknown, "System.Text.Json.SourceGeneration.JsonSourceGenerator"], CSharpGenerators.Declared(Generators(ownMark: false)));
        Assert.Equal(["Acme.Gen.Writer"], CSharpGenerators.Declared(Generators(ownMark: true)));
        Assert.Null(CSharpGenerators.Declared("not an assembly"u8.ToArray()));
    }

    /// <summary>
    /// What an analyzer's assembly declares is read once by the reader of a sync, and the call that asks it first takes the steps every later
    /// one does: what a project is counted to take is the same whichever of a sync's projects met the targeting packs first. Red
    /// where the reading of its metadata is counted in the call that made it.
    /// </summary>
    [Fact]
    public void WhatAnAnalyzerDeclares_ReadOnceASync_IsNoStepOfTheCallThatAsksItFirst()
    {
        using var temp = new TempDirectory();
        var writer = $"Acme.Gen.Writer{Guid.NewGuid():N}";
        var image = Generators(ownMark: true, writer);
        Leave(temp, "gens/Gens.dll", image);
        var generators = new CSharpGenerators(CSharpTrees.Files);
        var asked = new List<(IReadOnlyList<string>? Declared, string? Unread)>();
        long Ask() => Work.Counted(() => asked.Add(generators.DeclaredAt(temp.Combine("gens", "Gens.dll"))));

        // The premise: the reading itself is counted work, so the first call would show it.
        Assert.True(Work.Counted(() => _ = CSharpGenerators.Declared(image)) > 0);

        var first = Ask();

        Assert.Equal(Ask(), first);
        Assert.All(asked, one => Assert.Equal([writer], one.Declared));
    }

    /// <summary>
    /// Each project is given the generators its build runs that no table names, each said, and every other file none: those an
    /// Analyzer's assembly declares, beside the file that names it; each of .NET's own of the targeting packs of the installation
    /// it is built with, where it takes in an SDK of .NET's own, the table's left out - of each framework its restore says it
    /// references, for the version of .NET it targets, and of every pack where its restore is not found; those of each package its restore holds,
    /// what it names that the restore does not hold, and a package whose analyzers are not where the restore puts them - its
    /// restore's in its folder's obj, or in obj/its name of a folder at or above it, an artifacts layout's, never another
    /// project's restore; the repository's own, of a project built as an analyzer whose code is built on a generator's base.
    /// What cannot be read is said as one: an SDK of no one's but .NET's, packages whose restore is not found, an Analyzer named
    /// by what is not seen, one that is no file, and one that is no assembly.
    /// </summary>
    [Fact]
    public void EachProject_IsGivenTheGeneratorsItsBuildRunsThatNoTableNames_AndWhatCannotBeReadIsSaid()
    {
        using var temp = new TempDirectory();
        var assembly = Generators(ownMark: false);
        Leave(temp, "gens/Gens.dll", assembly);
        Leave(temp, "gens/Text.dll", "no assembly"u8.ToArray());
        Leave(temp, "dotnet/packs/Microsoft.NETCore.App.Ref/10.0.0/analyzers/dotnet/cs/Gens.dll", assembly);
        Leave(temp, "dotnet/packs/Microsoft.NETCore.App.Ref/10.0.0/analyzers/dotnet/vb/Other.dll", "no assembly"u8.ToArray());
        Leave(temp, "dotnet/packs/Microsoft.NETCore.App.Ref/9.0.0/analyzers/dotnet/cs/Old.dll", Generators(ownMark: true, "Old.Gen.Writer"));
        Leave(temp, "packages/acme/1.0.0/analyzers/dotnet/cs/Gens.dll", assembly);
        Leave(temp, "packages/acme/1.0.0/analyzers/dotnet/vb/Gens.dll", "no assembly"u8.ToArray());
        temp.WriteFile("restored/obj/project.assets.json", JsonSerializer.Serialize(new
        {
            project = new { restore = new { projectPath = temp.Combine("restored", "Restored.csproj"), packagesPath = temp.Combine("packages") } },
            packageFolders = new Dictionary<string, object> { [temp.Combine("packages")] = new { } },
            libraries = new Dictionary<string, object>
            {
                ["Acme/1.0.0"] = new { type = "package", path = "acme/1.0.0", files = new[] { "analyzers/dotnet/cs/Gens.dll", "analyzers/dotnet/vb/Gens.dll", "lib/net10.0/Acme.dll" } },
                ["Gone/2.0.0"] = new { type = "package", path = "gone/2.0.0", files = new[] { "analyzers/dotnet/cs/Gone.dll" } },
                ["Plain/1.0.0"] = new { type = "package", path = "plain/1.0.0", files = new[] { "lib/net10.0/Plain.dll" } },
            },
        }));
        temp.WriteFile("art/build/obj/Art/project.assets.json", Restore(temp, temp.Combine("art", "src", "Art", "Art.csproj")));
        temp.WriteFile("moved/obj/project.assets.json", Restore(temp, temp.Combine("old", "Moved.csproj")));
        temp.WriteFile("targeted/obj/project.assets.json", JsonSerializer.Serialize(new
        {
            project = new
            {
                restore = new { projectPath = temp.Combine("targeted", "Targeted.csproj") },
                frameworks = new Dictionary<string, object> { ["net10.0"] = new { frameworkReferences = new Dictionary<string, object> { ["Microsoft.NETCore.App"] = new { } } } },
            },
            libraries = new Dictionary<string, object>(),
        }));

        var given = Given(
            temp,
            ("art/src/Art/Art.csproj", "<Project><ItemGroup><PackageReference Include=\"Acme\" Version=\"1.0.0\" /></ItemGroup></Project>\n"),
            ("moved/Moved.csproj", "<Project><ItemGroup><PackageReference Include=\"Acme\" Version=\"1.0.0\" /></ItemGroup></Project>\n"),
            ("analyzer/Analyzer.csproj", "<Project><ItemGroup><Analyzer Include=\"../gens/Gens.dll\" /><Analyzer Include=\"$(Gens)/More.dll\" /><Analyzer Include=\"../gens/None.dll\" /><Analyzer Include=\"../gens/Text.dll\" /></ItemGroup></Project>\n"),
            ("other-sdk/Other.csproj", "<Project Sdk=\"Acme.Sdk\" />\n"),
            ("own-sdk/Own.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Acme\" Version=\"1.0.0\" /></ItemGroup></Project>\n"),
            ("restored/Restored.csproj", "<Project><ItemGroup><PackageReference Include=\"Acme\" Version=\"1.0.0\" /><PackageReference Include=\"Missing\" Version=\"1.0.0\" /></ItemGroup></Project>\n"),
            ("built/Built.csproj", "<Project><ItemGroup><ProjectReference Include=\"../gen/Gen.csproj\" OutputItemType=\"Analyzer\" ReferenceOutputAssembly=\"false\" /></ItemGroup></Project>\n"),
            ("gen/Gen.csproj", "<Project />\n"),
            ("gen/Writer.cs", "namespace Acme;\n\npublic sealed class Writer : IIncrementalGenerator { }\n\npublic sealed class Helper { }\n"),
            ("plain/Plain.csproj", "<Project />\n"),
            ("targeted/Targeted.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n"));

        Assert.Equal(
            [
                "analyzer/Analyzer.csproj: 'Acme.Gen.Outer+Inner' of the Analyzer '../gens/Gens.dll' | 'Acme.Gen.Writer' of the Analyzer '../gens/Gens.dll' | the Analyzer '$(Gens)/More.dll', whose assembly is named by what is not seen | the Analyzer '../gens/None.dll', which is no file | the Analyzer '../gens/Text.dll', which is no assembly",
                "art/src/Art/Art.csproj: 'Acme.Gen.Outer+Inner' of the package 'Acme/1.0.0' | 'Acme.Gen.Writer' of the package 'Acme/1.0.0'",
                "built/Built.csproj: 'Acme.Writer' of the analyzer project '../gen/Gen.csproj'",
                "gen/Gen.csproj: none",
                "gen/Writer.cs: none",
                "moved/Moved.csproj: the packages it takes in, whose restore is not found, so the generators they run are not read",
                "other-sdk/Other.csproj: the SDK 'Acme.Sdk', whose generators are not read",
                "own-sdk/Own.csproj: 'Acme.Gen.Outer+Inner', a generator of .NET's own no table names | 'Acme.Gen.Writer', a generator of .NET's own no table names | 'Old.Gen.Writer', a generator of .NET's own no table names | the packages it takes in, whose restore is not found, so the generators they run are not read",
                "plain/Plain.csproj: none",
                "restored/Restored.csproj: 'Acme.Gen.Outer+Inner' of the package 'Acme/1.0.0' | 'Acme.Gen.Writer' of the package 'Acme/1.0.0' | the package 'Gone/2.0.0', whose analyzers are not where its restore puts them | the package 'Missing', which its restore does not hold",
                "targeted/Targeted.csproj: 'Acme.Gen.Outer+Inner', a generator of .NET's own no table names | 'Acme.Gen.Writer', a generator of .NET's own no table names",
            ],
            given);
    }

    /// <summary>
    /// A set of generators that cannot be read is said, never taken for none - so its project runs a generator no table names,
    /// and a name one may give is in doubt where it is written (<see cref="CodeGraphLimit.Generator"/>), never taken for a name
    /// of no generator: a targeting pack its restore names that no installation and no download holds; where its restore names
    /// none, no pack found at all; a folder of packs, of a pack's analyzers or one below it they are found in, and one a package
    /// may stand in, that cannot be listed, with why; and an analyzer of a pack that cannot be read, read again at the next
    /// pass, what a pack declares kept only once each of its analyzers read.
    /// </summary>
    [Fact]
    public void AGeneratorSetThatCannotBeRead_IsSaid_NeverTakenForNone()
    {
        using var temp = new TempDirectory();
        Leave(temp, "dotnet/packs/Microsoft.NETCore.App.Ref/10.0.0/analyzers/dotnet/cs/Gens.dll", Generators(ownMark: false));
        Leave(temp, "packages/acme/1.0.0/analyzers/dotnet/cs/Gens.dll", Generators(ownMark: false));
        Directory.CreateDirectory(temp.Combine("held", "packs"));
        temp.WriteFile("targeted/obj/project.assets.json", JsonSerializer.Serialize(new
        {
            project = new
            {
                restore = new { projectPath = temp.Combine("targeted", "Targeted.csproj") },
                frameworks = new Dictionary<string, object> { ["net10.0"] = new { frameworkReferences = new Dictionary<string, object> { ["Microsoft.NETCore.App"] = new { }, ["Microsoft.AspNetCore.App"] = new { } } } },
            },
            libraries = new Dictionary<string, object>(),
        }));
        temp.WriteFile("restored/obj/project.assets.json", Restore(temp, temp.Combine("restored", "Restored.csproj")));
        var files = Files(
            ("own/Own.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n"),
            ("restored/Restored.csproj", "<Project><ItemGroup><PackageReference Include=\"Acme\" Version=\"1.0.0\" /></ItemGroup></Project>\n"),
            ("targeted/Targeted.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n"));
        var listing = new Unlisting(new PhysicalFileSystem(FilePermissionsFactory.Create()))
        {
            Unlistable = { temp.Combine("dotnet", "packs", "Microsoft.NETCore.App.Ref", "10.0.0", "analyzers"), temp.Combine("packages", "acme", "1.0.0"), temp.Combine("held", "packs") },
        };

        Assert.Equal(
            [
                "own/Own.csproj: the targeting pack 'Microsoft.NETCore.App.Ref/10.0.0', whose analyzers could not be listed: it cannot be listed",
                "restored/Restored.csproj: the package 'Acme/1.0.0', whose folder could not be listed: it cannot be listed",
                "targeted/Targeted.csproj: the targeting pack 'Microsoft.AspNetCore.App.Ref' of .NET 10.0, which is not found, so the generators of .NET's own it runs are not read | the targeting pack 'Microsoft.NETCore.App.Ref/10.0.0', whose analyzers could not be listed: it cannot be listed",
            ],
            Of("dotnet"));
        Assert.Equal(
            "own/Own.csproj: the targeting packs of .NET it is built with, which are not found, so the generators of .NET's own they run are not read",
            Of("bare")[0]);
        Assert.Equal(
            "own/Own.csproj: the targeting packs of .NET it is built with, which are not found, so the generators of .NET's own they run are not read | the targeting packs of a .NET installation it is built with, a folder of which could not be listed: it cannot be listed",
            Of("held")[0]);

        listing.Unlistable.Remove(temp.Combine("dotnet", "packs", "Microsoft.NETCore.App.Ref", "10.0.0", "analyzers"));
        listing.Unlistable.Add(temp.Combine("dotnet", "packs", "Microsoft.NETCore.App.Ref", "10.0.0", "analyzers", "dotnet", "cs"));

        // A folder below the analyzers' that cannot be listed - where a real pack keeps them - is said alike, never taken for
        // a pack of no analyzers.
        Assert.Equal(
            "own/Own.csproj: the targeting pack 'Microsoft.NETCore.App.Ref/10.0.0', whose analyzers could not be listed: it cannot be listed",
            Of("dotnet")[0]);

        listing.Unlistable.Remove(temp.Combine("dotnet", "packs", "Microsoft.NETCore.App.Ref", "10.0.0", "analyzers", "dotnet", "cs"));
        listing.Unreadable.Add(temp.Combine("dotnet", "packs", "Microsoft.NETCore.App.Ref", "10.0.0", "analyzers", "dotnet", "cs", "Gens.dll"));

        Assert.Equal(
            "own/Own.csproj: the analyzer 'Gens.dll' of the targeting pack 'Microsoft.NETCore.App.Ref/10.0.0', which could not be read: it is held by another process",
            Of("dotnet")[0]);

        listing.Unreadable.Clear();

        Assert.Equal(
            "own/Own.csproj: 'Acme.Gen.Outer+Inner', a generator of .NET's own no table names | 'Acme.Gen.Writer', a generator of .NET's own no table names",
            Of("dotnet")[0]);

        // The files told by the generators of the installation at installation under the row's folder, said by path in order.
        IReadOnlyList<string> Of(string installation) => Said(Told(new CSharpGenerators(listing, temp.Combine(installation)), temp.Path, files));
    }

    /// <summary>
    /// What a file projects import takes in that may run a generator is taken for every project's, as any may import it - an
    /// Analyzer named beside that file - but a package it names, which is each project's whose restore holds it, never said
    /// missing from the restore of a project that may not import it. A file whose generators are as they were given is the very
    /// file it was.
    /// </summary>
    [Fact]
    public void WhatAFileProjectsImportTakesIn_IsEveryProjects_AndAFileAsItWasIsTheVeryFile()
    {
        using var temp = new TempDirectory();
        Leave(temp, "gens/Gens.dll", Generators(ownMark: true));

        temp.WriteFile("one/obj/project.assets.json", JsonSerializer.Serialize(new { project = new { restore = new { projectPath = temp.Combine("one", "One.csproj") } } }));

        var files = Files(
            ("Directory.Build.props", "<Project><ItemGroup><Analyzer Include=\"gens/Gens.dll\" /><PackageReference Include=\"Central\" Version=\"1.0.0\" /></ItemGroup></Project>\n"),
            ("one/One.csproj", "<Project />\n"),
            ("two/Two.csproj", "<Project />\n"));
        var generators = Generators(temp);
        var given = Told(generators, temp.Path, files);

        Assert.Equal(
            [
                "Directory.Build.props: none",
                "one/One.csproj: 'Acme.Gen.Writer' of the Analyzer 'gens/Gens.dll'",
                "two/Two.csproj: 'Acme.Gen.Writer' of the Analyzer 'gens/Gens.dll' | the packages it takes in, whose restore is not found, so the generators they run are not read",
            ],
            Said(given));
        Assert.Empty(generators.Of(temp.Path, null, given.ToDictionary(file => file.Path, StringComparer.Ordinal), [], null).Given);
    }

    /// <summary>
    /// An Analyzer's assembly and a restore's assets rewritten in place - each keeping its size and its write time - are read
    /// as they stand now, never as they were read before: the generator the assembly declares since, told by its module version
    /// id, and the package the restore holds since, told by its content.
    /// </summary>
    [Fact]
    public void AnAssemblyAndARestoreRewrittenInPlace_AreReadAsTheyStandNow_WhateverTheirSizeAndWriteTime()
    {
        using var temp = new TempDirectory();
        var writer = Generators(ownMark: true, "Acme.Gen.Writer");
        var wrider = Generators(ownMark: true, "Acme.Gen.Wrider");
        var size = Math.Max(writer.Length, wrider.Length);
        Leave(temp, "gens/Gens.dll", Padded(writer, size));
        Leave(temp, "packages/acme/1.0.0/analyzers/dotnet/cs/Gens.dll", Generators(ownMark: false));
        var gens = temp.Combine("gens", "Gens.dll");
        var assets = temp.WriteFile("restored/obj/project.assets.json", Restore(temp, temp.Combine("restored", "Restored.csproj"), "1.0.0"));
        (string Path, string Text)[] projects =
        [
            ("analyzer/Analyzer.csproj", "<Project><ItemGroup><Analyzer Include=\"../gens/Gens.dll\" /></ItemGroup></Project>\n"),
            ("restored/Restored.csproj", "<Project><ItemGroup><PackageReference Include=\"Acme\" Version=\"1.0.0\" /></ItemGroup></Project>\n"),
        ];

        Assert.Equal(
            [
                "analyzer/Analyzer.csproj: 'Acme.Gen.Writer' of the Analyzer '../gens/Gens.dll'",
                "restored/Restored.csproj: 'Acme.Gen.Outer+Inner' of the package 'Acme/1.0.0' | 'Acme.Gen.Writer' of the package 'Acme/1.0.0'",
            ],
            Given(temp, projects));

        var stood = (Gens: (new FileInfo(gens).Length, File.GetLastWriteTimeUtc(gens)), Assets: (new FileInfo(assets).Length, File.GetLastWriteTimeUtc(assets)));
        File.WriteAllBytes(gens, Padded(wrider, size));
        File.SetLastWriteTimeUtc(gens, stood.Gens.Item2);
        File.WriteAllText(assets, Restore(temp, temp.Combine("restored", "Restored.csproj"), "1.0.1"));
        File.SetLastWriteTimeUtc(assets, stood.Assets.Item2);

        // Only the assembly's id and the assets' content tell them moved: their sizes and write times are what they were.
        Assert.Equal(stood, (Gens: (new FileInfo(gens).Length, File.GetLastWriteTimeUtc(gens)), Assets: (new FileInfo(assets).Length, File.GetLastWriteTimeUtc(assets))));
        Assert.Equal(
            [
                "analyzer/Analyzer.csproj: 'Acme.Gen.Wrider' of the Analyzer '../gens/Gens.dll'",
                "restored/Restored.csproj: the package 'Acme/1.0.1', whose analyzers are not where its restore puts them",
            ],
            Given(temp, projects));
    }

    /// <summary>
    /// Whether a package's folder is there is a fact of now, read at each pass and never kept with what its restore's assets
    /// say: the folder removed, the assets as they were, the next pass says the package is not where its restore puts it; put
    /// back, the pass after reads its generators again.
    /// </summary>
    [Fact]
    public void APackageFolderRemovedWithItsRestoreAsItWas_IsSeenAtTheNextPass()
    {
        using var temp = new TempDirectory();
        Leave(temp, "packages/acme/1.0.0/analyzers/dotnet/cs/Gens.dll", Generators(ownMark: false));
        temp.WriteFile("restored/obj/project.assets.json", Restore(temp, temp.Combine("restored", "Restored.csproj")));
        (string Path, string Text)[] project = [("restored/Restored.csproj", "<Project><ItemGroup><PackageReference Include=\"Acme\" Version=\"1.0.0\" /></ItemGroup></Project>\n")];
        string[] read = ["restored/Restored.csproj: 'Acme.Gen.Outer+Inner' of the package 'Acme/1.0.0' | 'Acme.Gen.Writer' of the package 'Acme/1.0.0'"];

        Assert.Equal(read, Given(temp, project));

        Directory.Delete(temp.Combine("packages", "acme", "1.0.0"), recursive: true);

        Assert.Equal(["restored/Restored.csproj: the package 'Acme/1.0.0', whose analyzers are not where its restore puts them"], Given(temp, project));

        Leave(temp, "packages/acme/1.0.0/analyzers/dotnet/cs/Gens.dll", Generators(ownMark: false));

        Assert.Equal(read, Given(temp, project));
    }

    /// <summary>
    /// The generators are told per change: one C# file changed, and one project changed, in trees of growing size, take the
    /// same work - each changed path a step, each project told a step - never a look at every file.
    /// </summary>
    [Fact]
    public void ATellingPerChange_TakesTheSameWork_WhateverTheTreesSize()
    {
        using var temp = new TempDirectory();
        var generators = Generators(temp);
        var measured = new Dictionary<int, (long File, long Project)>();

        foreach (var size in new[] { 100, 200, 400 })
        {
            var files = Files([("app/App.csproj", "<Project />\n"), .. Enumerable.Range(0, size).Select(at => ($"app/Code{at}.cs", $"namespace App;\n\npublic sealed class Code{at} {{ }}\n"))])
                .ToDictionary(file => file.Path, StringComparer.Ordinal);
            var told = generators.Of(temp.Path, null, files, [], null);
            files["app/Code0.cs"] = Files(("app/Code0.cs", "namespace App;\n\npublic sealed class Code0 { public void Go() { } }\n"))[0];
            var file = DssHarness.Core.Work.Counted(() => told = generators.Of(temp.Path, told, files, ["app/Code0.cs"], []));
            files["app/App.csproj"] = Files(("app/App.csproj", "<Project>\n</Project>\n"))[0];
            var project = DssHarness.Core.Work.Counted(() => generators.Of(temp.Path, told, files, ["app/App.csproj"], []));
            measured[size] = (file, project);
        }

        Assert.Equal(measured[100], measured[200]);
        Assert.Equal(measured[100], measured[400]);
    }

    /// <summary>
    /// What a project's build reads outside the tree is told again only where its record moved since the telling (moved,
    /// <see cref="CSharpGeneratorsTold.MovedSince"/>): its restore's assets rewritten with nothing of the tree changed, a
    /// telling of no change keeps what it told, and one told the project moved reads the assets as they stand - a project it
    /// does not name kept as it was told.
    /// </summary>
    [Fact]
    public void AProjectWhoseRecordMoved_IsToldAgain_AndOneNotMovedKeepsWhatItWasTold()
    {
        using var temp = new TempDirectory();
        Leave(temp, "packages/acme/1.0.0/analyzers/dotnet/cs/Gens.dll", Generators(ownMark: false));
        var assets = temp.WriteFile("restored/obj/project.assets.json", Restore(temp, temp.Combine("restored", "Restored.csproj")));
        temp.WriteFile("other/obj/project.assets.json", Restore(temp, temp.Combine("other", "Other.csproj")));
        var generators = Generators(temp);
        var files = Files(
            ("restored/Restored.csproj", "<Project><ItemGroup><PackageReference Include=\"Acme\" Version=\"1.0.0\" /></ItemGroup></Project>\n"),
            ("other/Other.csproj", "<Project><ItemGroup><PackageReference Include=\"Acme\" Version=\"1.0.0\" /></ItemGroup></Project>\n")).ToDictionary(file => file.Path, StringComparer.Ordinal);
        var told = generators.Of(temp.Path, null, files, [], null);
        Put(files, told);

        File.WriteAllText(assets, Restore(temp, temp.Combine("restored", "Restored.csproj"), "1.0.1"));

        Assert.Empty(generators.Of(temp.Path, told, files, [], []).Given);

        var moved = generators.Of(temp.Path, told, files, [], ["restored/Restored.csproj"]);

        Assert.Equal(["restored/Restored.csproj: the package 'Acme/1.0.1', whose analyzers are not where its restore puts them"], Said(moved.Given.Values));
    }

    /// <summary>
    /// A telling keeps what it was made from (<see cref="CSharpGeneratorsTold.MovedSince"/>): the position of the records it was
    /// made at, and of each project whose telling reads outside the tree the record it was told by - so of the projects seen to
    /// move since, those whose record is now another are told again, never one whose record is the one it was told by, nor one
    /// whose telling reads nothing outside the tree - and each told with no record is told again at every telling, while it is
    /// a project.
    /// </summary>
    [Fact]
    public void ATelling_KeepsTheRecordEachProjectWasToldBy_SoOnlyOneWhoseRecordMovedSinceIsToldAgain()
    {
        using var temp = new TempDirectory();
        const string Packaged = "<Project><ItemGroup><PackageReference Include=\"Acme\" Version=\"1.0.0\" /></ItemGroup></Project>\n";
        var files = Files(("kept/Kept.csproj", Packaged), ("moved/Moved.csproj", Packaged), ("unkept/Unkept.csproj", Packaged), ("plain/Plain.csproj", "<Project />\n"))
            .ToDictionary(file => file.Path, StringComparer.Ordinal);
        var records = new Dictionary<string, string>(StringComparer.Ordinal) { ["kept/Kept.csproj"] = "kept", ["moved/Moved.csproj"] = "moved", ["plain/Plain.csproj"] = "plain" };
        Func<string, (bool, string?, string?)> restores = project => records.TryGetValue(project, out var record) ? (true, null, record) : (false, null, null);
        var told = Generators(temp).Of(temp.Path, null, files, [], null, restores, 3);

        Assert.Equal(3, told.At);

        records["moved/Moved.csproj"] = "moved again";
        records["plain/Plain.csproj"] = "plain again";

        Assert.Equal(["moved/Moved.csproj", "unkept/Unkept.csproj"], told.MovedSince(["kept/Kept.csproj", "moved/Moved.csproj", "plain/Plain.csproj"], project => records.GetValueOrDefault(project)));
        Assert.Equal(["unkept/Unkept.csproj"], told.MovedSince([], project => records.GetValueOrDefault(project)));

        files.Remove("unkept/Unkept.csproj");

        Assert.Empty(Generators(temp).Of(temp.Path, told, files, ["unkept/Unkept.csproj"], [], restores, 4).MovedSince([], project => records.GetValueOrDefault(project)));
    }

    /// <summary>
    /// A C# file below the folder of an analyzer project - in a folder below it, each folder above the file looked up - whose
    /// types built on a generator's base moved tells each project naming that analyzer project again, and no other; one whose
    /// types on such a base stand as they were tells none.
    /// </summary>
    [Fact]
    public void ACSharpFileBelowAnAnalyzerProject_TellsTheProjectsNamingItAgain()
    {
        using var temp = new TempDirectory();
        var generators = Generators(temp);
        var files = Files(
            ("built/Built.csproj", "<Project><ItemGroup><ProjectReference Include=\"../gen/Gen.csproj\" OutputItemType=\"Analyzer\" ReferenceOutputAssembly=\"false\" /></ItemGroup></Project>\n"),
            ("plain/Plain.csproj", "<Project />\n"),
            ("gen/Gen.csproj", "<Project />\n"),
            ("gen/Writer.cs", "namespace Acme;\n\npublic sealed class Writer : IIncrementalGenerator { }\n")).ToDictionary(file => file.Path, StringComparer.Ordinal);
        var told = generators.Of(temp.Path, null, files, [], null);
        Put(files, told);

        files["gen/Writer.cs"] = Files(("gen/Writer.cs", "namespace Acme;\n\npublic sealed class Writer : IIncrementalGenerator { public void Go() { } }\n"))[0];

        Assert.Empty(generators.Of(temp.Path, told, files, ["gen/Writer.cs"], []).Given);

        files["gen/Parts/More.cs"] = Files(("gen/Parts/More.cs", "namespace Acme;\n\npublic sealed class More : ISourceGenerator { }\n"))[0];
        var more = generators.Of(temp.Path, told, files, ["gen/Parts/More.cs"], []);

        Assert.Equal(["built/Built.csproj: 'Acme.More' of the analyzer project '../gen/Gen.csproj' | 'Acme.Writer' of the analyzer project '../gen/Gen.csproj'"], Said(more.Given.Values));
    }

    /// <summary>
    /// A file projects import that changed what it takes in that may run a generator tells every project again - as any may
    /// import it - and one that changed nothing of it tells none.
    /// </summary>
    [Fact]
    public void AFileProjectsImportThatChangedWhatItTakesIn_TellsEveryProjectAgain()
    {
        using var temp = new TempDirectory();
        Leave(temp, "gens/Gens.dll", Generators(ownMark: true));
        var generators = Generators(temp);
        var files = Files(
            ("Directory.Build.props", "<Project />\n"),
            ("one/One.csproj", "<Project />\n"),
            ("two/Two.csproj", "<Project />\n")).ToDictionary(file => file.Path, StringComparer.Ordinal);
        var told = generators.Of(temp.Path, null, files, [], null);
        Put(files, told);

        files["Directory.Build.props"] = Files(("Directory.Build.props", "<Project>\n</Project>\n"))[0];

        Assert.Empty(generators.Of(temp.Path, told, files, ["Directory.Build.props"], []).Given);

        files["Directory.Build.props"] = Files(("Directory.Build.props", "<Project><ItemGroup><Analyzer Include=\"gens/Gens.dll\" /></ItemGroup></Project>\n"))[0];

        Assert.Equal(
            [
                "one/One.csproj: 'Acme.Gen.Writer' of the Analyzer 'gens/Gens.dll'",
                "two/Two.csproj: 'Acme.Gen.Writer' of the Analyzer 'gens/Gens.dll'",
            ],
            Said(generators.Of(temp.Path, told, files, ["Directory.Build.props"], []).Given.Values));
    }

    /// <summary>
    /// A project's restore is the one its build names where its resolver tells it: those assets are read, never others looked
    /// for beside the project - and where its build names none, none is read.
    /// </summary>
    [Fact]
    public void TheRestoreAProjectsBuildNames_IsTheOneRead_NeverOneLookedForBesideIt()
    {
        using var temp = new TempDirectory();
        Leave(temp, "packages/acme/1.0.0/analyzers/dotnet/cs/Gens.dll", Generators(ownMark: false));
        temp.WriteFile("restored/obj/project.assets.json", Restore(temp, temp.Combine("restored", "Restored.csproj"), "1.0.1"));
        var named = temp.WriteFile("artifacts/obj/Restored/project.assets.json", Restore(temp, temp.Combine("restored", "Restored.csproj")));
        var files = Files(("restored/Restored.csproj", "<Project><ItemGroup><PackageReference Include=\"Acme\" Version=\"1.0.0\" /></ItemGroup></Project>\n")).ToDictionary(file => file.Path, StringComparer.Ordinal);

        Assert.Equal(
            ["restored/Restored.csproj: 'Acme.Gen.Outer+Inner' of the package 'Acme/1.0.0' | 'Acme.Gen.Writer' of the package 'Acme/1.0.0'"],
            Said(Generators(temp).Of(temp.Path, null, files, [], null, _ => (true, named, "made")).Given.Values));
        Assert.Equal(
            ["restored/Restored.csproj: the packages it takes in, whose restore is not found, so the generators they run are not read"],
            Said(Generators(temp).Of(temp.Path, null, files, [], null, _ => (true, null, "made")).Given.Values));
    }

    /// <summary>
    /// What telling a project's generators reads outside the tree beside its restore's assets is what its key holds
    /// (<see cref="CSharpGenerators.Key"/>), so the judgement - the one owner of whether it moved - reads it again as each moves,
    /// and as nothing else does: where its restore is not found, every targeting pack and version of the .NET this process runs
    /// on (the one given here); where it is found, the targeting packs it downloaded and each folder a package with analyzers
    /// may stand in - and each analyzer there by its id.
    /// </summary>
    [Fact]
    public void AProjectsKey_MovesWithEachReadOfItsTellingOutsideTheTree_AndWithNothingElse()
    {
        using var temp = new TempDirectory();
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var generators = Generators(temp);
        Leave(temp, "dotnet/packs/Microsoft.NETCore.App.Ref/10.0.0/analyzers/dotnet/cs/Gens.dll", Generators(ownMark: false));

        var none = Key(null);
        Leave(temp, "dotnet/packs/Microsoft.NETCore.App.Ref/10.0.1/analyzers/dotnet/cs/Gens.dll", Generators(ownMark: false));
        var version = Key(null);
        Leave(temp, "dotnet/packs/Microsoft.AspNetCore.App.Ref/10.0.0/analyzers/dotnet/cs/Gens.dll", Generators(ownMark: false));
        var pack = Key(null);
        Directory.CreateDirectory(temp.Combine("dotnet", "sdk", "10.0.100"));

        Assert.NotEqual(none, version);
        Assert.NotEqual(version, pack);
        Assert.Equal(pack, Key(null));

        var assets = temp.WriteFile("app/obj/project.assets.json", JsonSerializer.Serialize(new
        {
            project = new
            {
                restore = new { projectPath = temp.Combine("app", "App.csproj"), packagesPath = temp.Combine("packages") },
                frameworks = new Dictionary<string, object> { ["net10.0"] = new { downloadDependencies = new[] { new { name = "Microsoft.NETCore.App.Ref", version = "[10.0.0]" } } } },
            },
            packageFolders = new Dictionary<string, object> { [temp.Combine("packages")] = new { } },
            libraries = new Dictionary<string, object> { ["Acme/1.0.0"] = new { type = "package", path = "acme/1.0.0", files = new[] { "analyzers/dotnet/cs/Gens.dll" } } },
        }));
        var restored = Key(assets);
        Directory.CreateDirectory(temp.Combine("packages", "microsoft.netcore.app.ref", "10.0.0"));
        var downloaded = Key(assets);
        Leave(temp, "packages/acme/1.0.0/analyzers/dotnet/cs/Gens.dll", Generators(ownMark: false));
        var package = Key(assets);
        Leave(temp, "packages/acme/1.0.0/analyzers/dotnet/cs/Gens.dll", Generators(ownMark: true));
        var analyzer = Key(assets);
        Directory.CreateDirectory(temp.Combine("packages", "unrelated", "1.0.0"));

        Assert.NotEqual(restored, downloaded);
        Assert.NotEqual(downloaded, package);
        Assert.NotEqual(package, analyzer);
        Assert.Equal(analyzer, Key(assets));

        string Key(string? at)
        {
            var key = new System.Text.StringBuilder();
            generators.Key(key, at, at is null ? null : CSharpAssemblyIds.ContentOf(files, at), path => CSharpProbes.State(files, path), path => (CSharpAssemblyIds.Of(files, path), null));
            return key.ToString();
        }
    }

    /// <summary>
    /// What the generators of a tree's projects are read of is held by the reader made for that sync alone: an analyzer's assembly, a
    /// restore's assets and a targeting pack no other test holds, each told and keyed, leave every static collection of the
    /// C# part as it was, and another reader reads each again. Red where any of the three is kept for the process, which
    /// would grow with every restore and every build of an analyzer, however many trees a server binds.
    /// </summary>
    [Fact]
    public void WhatOneSyncReadsOfGenerators_IsHeldByNoOther()
    {
        using var temp = new TempDirectory();
        var physical = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var pack = $"Acme.Gen.Pack{Guid.NewGuid():N}";
        var package = $"Acme.Gen.Package{Guid.NewGuid():N}";
        Leave(temp, "dotnet/packs/Microsoft.NETCore.App.Ref/10.0.0/analyzers/dotnet/cs/Pack.dll", Generators(ownMark: true, pack));
        Leave(temp, "packages/acme/1.0.0/analyzers/dotnet/cs/Gens.dll", Generators(ownMark: true, package));
        var assets = temp.WriteFile("app/obj/project.assets.json", Restore(temp, temp.Combine("app", "App.csproj")));
        var files = Files(("app/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Acme\" Version=\"1.0.0\" /></ItemGroup></Project>\n"));

        var statics = CSharpPartStatics.Fields();
        var before = CSharpPartStatics.Held(statics);
        var first = Read();

        Assert.NotEmpty(before);
        Assert.Equal(before, CSharpPartStatics.Held(statics));
        Assert.Contains(pack, first.Said, StringComparison.Ordinal);
        Assert.Contains(package, first.Said, StringComparison.Ordinal);

        // The second reads the assets and each assembly as often as the first did: nothing of it was held.
        Assert.Contains(first.Opened, path => path == assets);
        Assert.Equal(first, Read(), (one, other) => one.Said == other.Said && one.Opened.SequenceEqual(other.Opened));

        (string Said, IReadOnlyList<string> Opened) Read()
        {
            var opened = new Opened(physical);
            var generators = new CSharpGenerators(opened, temp.Combine("dotnet"));
            generators.Key(new System.Text.StringBuilder(), assets, CSharpAssemblyIds.ContentOf(physical, assets), path => CSharpProbes.State(physical, path), path => (CSharpAssemblyIds.Of(physical, path), null));
            return (Said(Told(generators, temp.Path, files))[0], opened.Paths);
        }
    }

    /// <summary>The file system, keeping the path of each file opened to be read, in order.</summary>
    private sealed class Opened(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public List<string> Paths { get; } = [];

        public override Stream OpenRead(string path)
        {
            Paths.Add(path);
            return base.OpenRead(path);
        }
    }

    /// <summary><paramref name="image"/> with zeros after its end to <paramref name="length"/> bytes: an image of that size that reads as it does.</summary>
    private static byte[] Padded(byte[] image, int length) => [.. image, .. new byte[length - image.Length]];

    /// <summary>The file system, refusing to list each folder it is told cannot be listed, and to open each file it is told cannot be read.</summary>
    private sealed class Unlisting(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Each folder, by its full path, that is there and cannot be listed.</summary>
        public HashSet<string> Unlistable { get; } = new(StringComparer.Ordinal);

        /// <summary>Each file, by its full path, that is there and cannot be read: held by another process.</summary>
        public HashSet<string> Unreadable { get; } = new(StringComparer.Ordinal);

        public override Stream OpenRead(string path)
            => Unreadable.Contains(path) ? throw new IOException("it is held by another process.") : base.OpenRead(path);

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
            => Unlistable.Contains(path) ? throw new IOException("it cannot be listed.") : base.EnumerateFiles(path, recursive);

        public override IEnumerable<string> EnumerateDirectories(string path)
            => Unlistable.Contains(path) ? throw new IOException("it cannot be listed.") : base.EnumerateDirectories(path);
    }

    /// <summary>The generators of an installation of .NET of its own under <paramref name="temp"/>: one whose packs hold what the test leaves there.</summary>
    private static CSharpGenerators Generators(TempDirectory temp) => new(new PhysicalFileSystem(FilePermissionsFactory.Create()), temp.Combine("dotnet"));

    /// <summary>Each of <paramref name="files"/> read by the implementation that claims it, given its generators under <paramref name="temp"/>, said by path in order.</summary>
    private static IReadOnlyList<string> Given(TempDirectory temp, params (string Path, string Text)[] files)
    {
        foreach (var (path, text) in files)
        {
            temp.WriteFile(path, text);
        }

        return Said(Told(Generators(temp), temp.Path, Files(files)));
    }

    /// <summary><paramref name="files"/> told whole by <paramref name="generators"/> under <paramref name="root"/>, each file it gives otherwise in its place, in order.</summary>
    private static IReadOnlyList<CodeGraphFile> Told(CSharpGenerators generators, string root, IReadOnlyList<CodeGraphFile> files)
    {
        var map = files.ToDictionary(file => file.Path, StringComparer.Ordinal);
        Put(map, generators.Of(root, null, map, [], null));
        return [.. files.Select(file => map[file.Path])];
    }

    /// <summary>Each file <paramref name="told"/> gave otherwise put in <paramref name="files"/>.</summary>
    private static void Put(Dictionary<string, CodeGraphFile> files, CodeGraphGenerated told)
    {
        foreach (var (path, file) in told.Given)
        {
            files[path] = file;
        }
    }

    /// <summary>Each file by its path, in order, with its generators.</summary>
    private static IReadOnlyList<string> Said(IEnumerable<CodeGraphFile> files)
        => [.. files.Select(file => $"{file.Path}: {(file.Generators is { } generators ? string.Join(" | ", generators) : "none")}").Order(StringComparer.Ordinal)];

    /// <summary>Each of <paramref name="files"/> read by the implementation that claims it.</summary>
    private static IReadOnlyList<CodeGraphFile> Files(params (string Path, string Text)[] files)
        => [.. files.Select(file => CodeGraphExtractors.OfThisBuild.ClaimantsOf(file.Path)[0].Extractor is var reader
            ? new CodeGraphFile(file.Path, reader.Language, reader.Extract(new CodeFileInput(file.Path, file.Text)))
            : throw new InvalidOperationException(file.Path))];

    /// <summary>The assets of a restore of the project at <paramref name="project"/> that holds the package Acme of <paramref name="version"/>, whose analyzers declare generators, under <paramref name="temp"/>.</summary>
    private static string Restore(TempDirectory temp, string project, string version = "1.0.0") => JsonSerializer.Serialize(new
    {
        project = new { restore = new { projectPath = project, packagesPath = temp.Combine("packages") } },
        libraries = new Dictionary<string, object>
        {
            [$"Acme/{version}"] = new { type = "package", path = $"acme/{version}", files = new[] { "analyzers/dotnet/cs/Gens.dll" } },
        },
    });

    /// <summary>Writes <paramref name="content"/> at <paramref name="path"/> under <paramref name="temp"/>.</summary>
    private static void Leave(TempDirectory temp, string path, byte[] content)
    {
        var full = temp.Combine(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, content);
    }

    /// <summary>
    /// An assembly made here: <see cref="Unknown"/>'s generators and one the table names, each marked by the compiler's
    /// attribute, and a type marked by another; or, with <paramref name="ownMark"/>, one generator - <paramref name="writer"/> -
    /// marked by an attribute of its own of that name.
    /// </summary>
    private static byte[] Generators(bool ownMark, string writer = "Acme.Gen.Writer")
    {
        var builder = new PersistedAssemblyBuilder(new AssemblyName("Gens"), typeof(object).Assembly);
        var module = builder.DefineDynamicModule("Gens");

        if (ownMark)
        {
            var attribute = module.DefineType("Microsoft.CodeAnalysis.GeneratorAttribute", TypeAttributes.Public | TypeAttributes.Sealed, typeof(Attribute));
            var constructor = attribute.DefineDefaultConstructor(MethodAttributes.Public);
            attribute.CreateType();

            var marked = module.DefineType(writer, TypeAttributes.Public);
            marked.SetCustomAttribute(new CustomAttributeBuilder(constructor, []));
            marked.CreateType();
        }
        else
        {
            var marked = new CustomAttributeBuilder(typeof(Microsoft.CodeAnalysis.GeneratorAttribute).GetConstructor(Type.EmptyTypes)!, []);

            foreach (var name in new[] { "Acme.Gen.Writer", "System.Text.Json.SourceGeneration.JsonSourceGenerator" })
            {
                var type = module.DefineType(name, TypeAttributes.Public);
                type.SetCustomAttribute(marked);
                type.CreateType();
            }

            var outer = module.DefineType("Acme.Gen.Outer", TypeAttributes.Public);
            var inner = outer.DefineNestedType("Inner", TypeAttributes.NestedPublic);
            inner.SetCustomAttribute(marked);
            outer.CreateType();
            inner.CreateType();
            var plain = module.DefineType("Acme.Gen.Plain", TypeAttributes.Public);
            plain.SetCustomAttribute(new CustomAttributeBuilder(typeof(ObsoleteAttribute).GetConstructor(Type.EmptyTypes)!, []));
            plain.CreateType();
        }

        using var stream = new MemoryStream();
        builder.Save(stream);
        return stream.ToArray();
    }
}
