using DssHarness.Core;
using DssHarness.Core.Codebase.Languages;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Tests;

/// <summary>
/// What of a source the metadata of its build holds (<see cref="CSharpMetadataText"/>), held to what the compiler emits: two
/// texts told alike give the same bytes, so metadata kept by it is what the compiler would emit now.
/// </summary>
public sealed class CSharpMetadataTextTests
{
    /// <summary>
    /// A change of a body or a comment leaves what is told, and the metadata the compiler emits, as they were; one of anything
    /// else moves both - a structure's fields its bodies make among it - and a change no metadata shows that stands outside a
    /// body, or is in a body of a structure that may name a parameter of its own, moves what is told alone.
    /// </summary>
    /// <param name="before">The source.</param>
    /// <param name="after">The source changed.</param>
    /// <param name="told">Whether what is told moves.</param>
    /// <param name="emitted">Whether the metadata does.</param>
    [Theory]
    [InlineData("public class A { public int Go() { return 1; } }", "public class A { public int Go() { var two = 2; return two; } }", false, false)]
    [InlineData("public class A { public int Go() => 1; }", "public class A { /* said */ public int Go() => 2; }", false, false)]
    [InlineData("public class A { public int Go => 1; public int this[int at] => at; }", "public class A { public int Go => 2; public int this[int at] => -at; }", false, false)]
    [InlineData("public class A { public int Go { get { return 1; } set { } } }", "public class A { public int Go { get { return 2; } set { System.Console.WriteLine(value); } } }", false, false)]
    [InlineData("public class A { public A() { } ~A() { } public static A operator +(A one, A two) => one; }", "public class A { public A() { Go(); } ~A() { Go(); } public static A operator +(A one, A two) => two; static void Go() { } }", true, false)]
    [InlineData("public class A { public System.Collections.Generic.IEnumerable<int> Go() { yield return 1; } }", "public class A { public System.Collections.Generic.IEnumerable<int> Go() { return [1]; } }", false, false)]
    [InlineData("public class A { public async System.Threading.Tasks.Task Go() { await System.Threading.Tasks.Task.Yield(); } }", "public class A { public async System.Threading.Tasks.Task Go() { System.Func<int, int> one = two => two; await System.Threading.Tasks.Task.Delay(one(1)); } }", false, false)]
    [InlineData("public class A(int size) { public int Go() => 1; }", "public class A(int size) { public int Go() => size; }", false, false)]
    [InlineData("public struct A(int size) { public int Go() => 1; }", "public struct A(int size) { public int Go() => size; }", true, true)]
    [InlineData("public struct A(int size) { public int Go() => 1; }", "public struct A(int size) { public int Go() => 2; }", false, false)]
    [InlineData("public partial struct A(int size); public partial struct A { public int Go() => 1; }", "public partial struct A(int size); public partial struct A { public int Go() => size; }", true, true)]
    [InlineData("public partial struct A { public int Go() => 1; }", "public partial struct A { public int Go() => 2; }", true, false)]
    [InlineData("public struct A { public int Go { get => 1; set { } } }", "public struct A { public int Go { get => field; set { } } }", true, true)]
    [InlineData("public class A { public const int Size = 1; }", "public class A { public const int Size = 2; }", true, true)]
    [InlineData("public class A { public void Go(int one = 1) { } }", "public class A { public void Go(int one = 2) { } }", true, true)]
    [InlineData("public class A { [System.Obsolete(\"one\")] public void Go() { } }", "public class A { [System.Obsolete(\"two\")] public void Go() { } }", true, true)]
    [InlineData("public class A { public int Size = 1; }", "public class A { public int Size = 2; }", true, false)]
    [InlineData("#nullable enable\npublic class A { public void Go() {\n#nullable enable\n} public string One() => \"\"; }", "#nullable enable\npublic class A { public void Go() {\n#nullable disable\n} public string One() => \"\"; }", true, true)]
    [InlineData("public class A {\npublic string One() => \"\";\n#nullable enable\npublic string Two() => \"\";\n}", "public class A {\n#nullable enable\npublic string One() => \"\";\npublic string Two() => \"\";\n}", true, true)]
    [InlineData("public class B { public string size = \"\"; }\npublic struct A(string size) { public int Go(B other) => other.size.Length; }", "public class B { public string size = \"\"; }\npublic struct A(string size) { public int Go(B other) => size.Length; }", true, true)]
    [InlineData("public struct A(int size) { public int Go() { var size = 1; return size; } }", "public struct A(int size) { public int Go() { var one = 1; return size; } }", true, true)]
    public void WhatIsTold_IsTheSameOnlyWhereTheMetadataIs(string before, string after, bool told, bool emitted)
    {
        Assert.Equal(told, CSharpMetadataText.Of(Parsed(before))! != CSharpMetadataText.Of(Parsed(after))!);
        Assert.Equal(emitted, !Emitted(before).AsSpan().SequenceEqual(Emitted(after)));

        static byte[] Emitted(string text)
        {
            using var image = new MemoryStream();
            var made = CSharpCompilation.Create("One", [Parsed(text)], CSharpTrees.Framework.Select(path => MetadataReference.CreateFromFile(path)), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true))
                .Emit(image, options: CSharpCompiling.MetadataOnly, cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(made.Success, string.Join('\n', made.Diagnostics));
            return image.ToArray();
        }
    }

    /// <summary>Nothing is told of a source its parser finds wrong, in a body too: no metadata is emitted of its build.</summary>
    [Fact]
    public void NothingIsToldOfASourceThatDoesNotParse()
    {
        Assert.NotNull(CSharpMetadataText.Of(Parsed("public class A { public int Go() { return 1; } }")));
        Assert.Null(CSharpMetadataText.Of(Parsed("public class A { public int Go() { return 1 } }")));
    }

    /// <summary>What is told of a source is read in work linear in it: each class more costs the same.</summary>
    [Fact]
    public void WhatIsTold_IsReadInStepsOfTheSource()
    {
        var steps = new[] { 10, 20, 30 }.Select(size =>
        {
            var tree = Parsed(CSharpTrees.Each(size, at => $"public struct A{at}(int one) {{ public int Go {{ get => field + one; set {{ }} }} public int Two() {{ return one; }} }}\n"));
            return Work.Counted(() => CSharpMetadataText.Of(tree));
        }).ToList();

        Assert.True(steps[1] > steps[0]);
        Assert.Equal(steps[1] - steps[0], steps[2] - steps[1]);
    }

    private static SyntaxTree Parsed(string text) => CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview), cancellationToken: TestContext.Current.CancellationToken);
}
