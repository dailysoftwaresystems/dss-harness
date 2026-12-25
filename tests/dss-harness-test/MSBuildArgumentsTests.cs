using System.Net;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.MSBuild;

namespace DssHarness.Tests;

/// <summary>
/// An argument of a property function as MSBuild reads it - the one reading of which variable <c>GetEnvironmentVariable</c>
/// names, for what chooses a build and for what keys the codebase graph's listing of a project alike. Each method of
/// MSBuild's named here is dotnet/msbuild main's, of <c>src/Build/Evaluation/Expander.cs</c>.
/// </summary>
public sealed class MSBuildArgumentsTests
{
    private const string Call = "GetEnvironmentVariable";

    /// <summary>
    /// The name a call's first argument writes is read as MSBuild reads it, in the text its expander reads - a project's XML
    /// read: to the first comma or close outside its marks, the expander's three, each to the next of its kind - a mark of
    /// another kind in it text, an entity left in that text six characters of it, never a mark - then taken as the expander
    /// takes every argument: trimmed, for an unquoted argument is text too, and out of every mark of one kind at each end
    /// where one of that kind stands at each (<c>''FOO''</c> is <c>FOO</c>, <c>'a' 'b'</c> is <c>a' 'b</c>); each
    /// <c>%XX</c> the character it escapes; a parenthesis outside its marks counted, as the expander's own scan counts it
    /// (<c>(ProgramFiles(x86))</c> names <c>ProgramFiles(x86)</c>), a <c>&lt;</c> or a <c>&gt;</c> text. None where it is
    /// made of what is read, is empty, or is never closed - or the bare word <c>null</c> in any case, which the expander
    /// passes as no value; quoted, it is the text.
    /// </summary>
    [Theory]
    [InlineData("('X')", "X")]
    [InlineData("( Bare )", "Bare")]
    [InlineData("(\"A B\")", "A B")]
    [InlineData("( 'Q' )", "Q")]
    [InlineData("(&quot;Q&quot;)", "&quot;Q&quot;")]
    [InlineData("( &apos;Q )", "&apos;Q")]
    [InlineData("('Q&apos;)", null)]
    [InlineData("('ProgramFiles(x86)')", "ProgramFiles(x86)")]
    [InlineData("('A%3BB%zz')", "A;B%zz")]
    [InlineData(" (`F`, 'User')", "F")]
    [InlineData("('$(Made)')", null)]
    [InlineData("($(Made))", null)]
    [InlineData("('@(Items)')", null)]
    [InlineData("(\"%(Item.Name)\")", null)]
    [InlineData("(ProgramFiles(x86))", "ProgramFiles(x86)")]
    [InlineData("('A' + 'B')", "A' + 'B")]
    [InlineData("(''FOO'')", "FOO")]
    [InlineData("('a' 'b')", "a' 'b")]
    [InlineData("(\"a'b\")", "a'b")]
    [InlineData("(`a\"b`, 'User')", "a\"b")]
    [InlineData("(a<b)", "a<b")]
    [InlineData("('a<b' > c)", "'a<b' > c")]
    [InlineData("(ProgramFiles(x86), 'User') GetEnvironmentVariable(`Next`)", "ProgramFiles(x86)")]
    [InlineData("()", null)]
    [InlineData("('')", null)]
    [InlineData("('open", null)]
    [InlineData("s()", null)]
    [InlineData("(null)", null)]
    [InlineData("( NuLL , 'User')", null)]
    [InlineData("('null')", "null")]
    [InlineData("(n%75ll)", "null")]
    public void TheNameACallsArgumentWrites_IsReadAsTheBuildToolReadsIt(string after, string? named)
        => Assert.Equal(named, MSBuildArguments.Written(MSBuildArguments.Walks.Whole(Call + after), Call + after, Call.Length));

    /// <summary>
    /// The name a call nested in another's arguments writes is its own first argument: a call no <c>$(</c> makes - a task's
    /// code - to the first comma at its own depth, never the enclosing call's arguments; a property function's call, a
    /// <c>$(</c> below it, read by the function table with each property the text reads, to the first comma that parts its
    /// arguments as the expander parts them, which counts no plain parenthesis (<c>Foo(a</c>).
    /// </summary>
    [Theory]
    [InlineData("File.WriteAllText(Path, Environment.GetEnvironmentVariable(\"STAMP\", EnvironmentVariableTarget.Process));", "STAMP")]
    [InlineData("Write((Environment.GetEnvironmentVariable(\"STAMP\", EnvironmentVariableTarget.Process)), x);", "STAMP")]
    [InlineData("$([System.IO.Path]::Combine($(A), $([System.Environment]::GetEnvironmentVariable('X', 'User'))))", "A|X")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable(Foo(a, b)))", "Foo(a")]
    public void TheNameACallNestedInAnothersArgumentsWrites_IsItsOwnFirstArgument(string text, string named)
        => Assert.Equal(named, string.Join('|', BuildAdapters.For("dotnet").VariablesNamedIn(text, new MadeVariables())));

    /// <summary>
    /// A property function's call names its first argument whole, as the expander hands it the text - to the first comma that
    /// parts its arguments as the expander parts them - and a call written in it is text of it, never a call the expander
    /// makes (its <c>ExtractFunctionArguments</c>): it names nothing. A call no <c>$(</c> makes - a task's code - whose
    /// argument is no string gets what the code makes of it, as it runs: it names nothing, and a call written in it names its
    /// own; so is one a <c>$(</c> never closed stands below, which the expander reads as text to its end. One a <c>$(</c> in
    /// an argument makes is a call of its own. Red where every call names its argument: the text MSBuild never calls, and a
    /// value's code.
    /// </summary>
    [Theory]
    [InlineData("$([System.Environment]::GetEnvironmentVariable(GetEnvironmentVariable('X')))", "GetEnvironmentVariable('X')")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable(GetEnvironmentVariable('X', 'User')))", "GetEnvironmentVariable('X'")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable($([System.Environment]::GetEnvironmentVariable('X'))))", "X")]
    [InlineData("Environment.GetEnvironmentVariable(Environment.GetEnvironmentVariable(\"X\") ?? \"Y\");", "X")]
    [InlineData("GetEnvironmentVariable(\"A\", GetEnvironmentVariable(\"B\"))", "A|B")]
    [InlineData("$(Foo Environment.GetEnvironmentVariable(Environment.GetEnvironmentVariable(\"X\") ?? \"Y\");", "X")]
    [InlineData("GetEnvironmentVariable(ProgramFiles(x86)) GetEnvironmentVariable('X')", "X")]
    public void ACallWrittenInAPropertyFunctionsArgument_OrOneMadeOfAnothersValue_NamesNothing(string text, string named)
        => Assert.Equal(named, string.Join('|', BuildAdapters.For("dotnet").VariablesNamedIn(text, new MadeVariables())));

    /// <summary>
    /// Each argument of a call is trimmed, then taken out of every mark of one kind at each end where one of that kind stands
    /// at each, as MSBuild's expander takes it (its <c>ExtractArgument</c>, a <c>Trim</c> of that mark): two apostrophes
    /// around a path are none, of each of the three marks; the blanks inside the marks stay; marks of two kinds at its ends
    /// are text. Red where one mark alone is taken off each end. A comma outside a mark parts them at any depth of a plain
    /// parenthesis, as the expander parts them (its <c>ExtractFunctionArguments</c>, which counts no parenthesis but a
    /// <c>$(</c>'s): never inside a <c>$(...)</c> they hold, nor inside a mark. The bare word <c>null</c>, in any case and
    /// unquoted, is no value at all (<c>&lt;null&gt;</c> here), as the expander passes it; quoted, or escaped, it is the text.
    /// </summary>
    [Theory]
    [InlineData("''a.props'')", "a.props")]
    [InlineData("\"\"b\"\" , ```c```)", "b|c")]
    [InlineData(" ' x ' )", " x ")]
    [InlineData("'a' + 'b')", "a' + 'b")]
    [InlineData("'a' + \"b\")", "'a' + \"b\"")]
    [InlineData("a(b, c))", "a(b|c)")]
    [InlineData("$(X.Y(a, b)), 'c,d', `e(,`)", "$(X.Y(a, b))|c,d|e(,")]
    [InlineData("null, NULL , 'null', n%75ll, nulls)", "<null>|<null>|null|n%75ll|nulls")]
    public void TheArgumentsOfACall_AreOutOfEveryMarkOfTheirKindAtEachEnd_AsMSBuildsExpanderTakesThem(string arguments, string taken)
    {
        var (each, end) = MSBuildArguments.Each(arguments, 0);

        Assert.Equal(taken, string.Join('|', each!.Select(argument => argument ?? "<null>")));
        Assert.Equal(arguments.Length, end);
    }

    /// <summary>
    /// Where each parenthesis of a text closes is found for every one at once, in one walk of the text, where MSBuild's
    /// expander finds it for each apart (its <c>ScanForClosingParenthesis</c>, held here as written: a mark runs to the next
    /// of its kind, none closing it leaving the parenthesis open, and outside a mark each parenthesis counted) - however its
    /// marks nest inside each other and swap: a call quoted in a quoted argument, a parenthesis in a mark, one never closed.
    /// </summary>
    [Theory]
    [InlineData("$([System.String]::Concat('$(X.Replace(')', '')'))")]
    [InlineData("$(A.M('$(B.N(\"$(C.O(`)`, ')'))\"))'))")]
    [InlineData("a(b'c(d)'e\"f(\")g)h(i`j)")]
    [InlineData("(('x)'(\"y)\")`z(`)))")]
    [InlineData("$(X.Y('a'))('b)c')\"(\"((")]
    [InlineData("(`(\"`)\"(')'))")]
    public void WhereEachParenthesisCloses_IsFoundForEveryOneInOneWalk_AsMSBuildsExpanderFindsEach(string text)
    {
        var walks = MSBuildArguments.Walks.Whole(text);
        var opens = Enumerable.Range(0, text.Length).Where(at => text[at] == '(').ToList();

        Assert.Equal(opens.Select(at => Scanned(text, at + 1)), opens.Select(at => walks.Close(at + 1)));
    }

    /// <summary>
    /// The arguments of a call quoted inside another's quoted argument are parted as the expander parts them, a comma in a
    /// mark of either never, and a call whose quoted argument runs over another's close ends where the expander's scan ends
    /// it: <c>Concat('$(X.Replace(')', '')')</c>'s call closes at the first <c>)</c> past the quote, as every reader reads it.
    /// </summary>
    [Fact]
    public void ACallQuotedInAQuotedArgument_IsReadAsTheExpanderReadsIt()
    {
        const string Text = "$([System.String]::Concat('$(X.Replace(\"a,b\", `c`))', 'd'))";
        var replace = Text.IndexOf("Replace(", StringComparison.Ordinal) + "Replace(".Length;
        var concat = Text.IndexOf("Concat(", StringComparison.Ordinal) + "Concat(".Length;

        Assert.Equal(["a,b", "c"], MSBuildArguments.Each(Text, replace).Arguments);
        Assert.Equal(["$(X.Replace(\"a,b\", `c`))", "d"], MSBuildArguments.Each(Text, concat).Arguments);
        Assert.Equal([Text.IndexOf(", 'd'", StringComparison.Ordinal)], MSBuildArguments.Walks.Whole(Text).Parts(concat));
        Assert.Equal([Text.IndexOf(", `c`", StringComparison.Ordinal)], MSBuildArguments.Walks.Whole(Text).Parts(replace));

        const string Over = "$([System.String]::Concat('$(X.Replace(')', '')'))";
        var (over, end) = MSBuildArguments.Each(Over, Over.IndexOf("Concat(", StringComparison.Ordinal) + "Concat(".Length);

        Assert.Equal(["$(X.Replace("], over);
        Assert.Equal(Over.IndexOf("')", StringComparison.Ordinal) + 2, end);
    }

    /// <summary>
    /// Where every parenthesis of a text closes, and what parts each call's arguments, is found in work linear in it however
    /// deep its calls nest each inside another's quoted argument, the marks of each kind swapping in turn: a step a character,
    /// each close where the expander's own scan finds it.
    /// </summary>
    [Fact]
    public void WhereEveryParenthesisCloses_IsFoundInWorkLinearInTheText_HoweverDeepItsCallsAndMarksNest()
    {
        var closed = 0;
        var expected = 0;

        LinearWork.Holds(
            size =>
            {
                var text = string.Concat(Enumerable.Repeat("$(A.M('$(B.N(\"", size)) + "x" + string.Concat(Enumerable.Repeat("\", 1))'), 2))", size));
                var opens = Enumerable.Range(0, text.Length).Where(at => text[at] == '(').ToList();
                var scanned = opens.Count(at => Scanned(text, at + 1) >= 0);
                return () =>
                {
                    var walks = MSBuildArguments.Walks.Whole(text);
                    closed = opens.Count(at => walks.Close(at + 1) >= 0);
                    expected = scanned;
                };
            },
            10,
            "walking a text's parentheses");

        Assert.Equal(expected, closed);
    }

    /// <summary>
    /// What a variable a function gets by name is, is read once for both who read it: the variables a project's files name,
    /// which choose its build, and those its evaluation reads, which key its listing - quoted or not, in parentheses, escaped,
    /// between a project's entities, blanks around the member a type's <c>::</c> calls. Each reads the text MSBuild's expander
    /// reads: what chooses a build the file's own, each entity the character it stands for; the graph what the project's XML
    /// reader gives it.
    /// </summary>
    [Theory]
    [InlineData("$([System.Environment]::GetEnvironmentVariable(Bare))")]
    [InlineData("$([System.Environment]::  GetEnvironmentVariable ('Spaced'))")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable('ProgramFiles(x86)'))")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable(ProgramFiles(x86)))$([System.Environment]::GetEnvironmentVariable(a&lt;b))")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable(&quot;A%3BB&quot;))")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable(`F`, 'User'))")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable('$(Made)'))")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable( Null ))$([System.Environment]::GetEnvironmentVariable('null'))")]
    public void WhatAFunctionGetsByName_IsTheVariableABuildAndTheGraphEachRead(string text)
    {
        var read = new List<string>();

        CSharpFunctions.Read(WebUtility.HtmlDecode(text), read.Add, _ => { });

        Assert.NotEmpty(read);
        Assert.Equal(
            read.Where(name => name != CSharpFunctions.Whole).Select(name => name.StartsWith(CSharpFunctions.Variable, StringComparison.Ordinal) ? name[CSharpFunctions.Variable.Length..] : name),
            BuildAdapters.For("dotnet").VariablesNamedIn(text, new MadeVariables()));
    }

    /// <summary>
    /// The variables a file names by the function are read in work linear in it, however many calls it holds and however
    /// many never close - each before every one that does: a step a character each reads, each character read by a call of
    /// each mark at most.
    /// </summary>
    [Fact]
    public void TheNamesCallsWrite_AreReadInWorkLinearInTheText()
    {
        IReadOnlyList<string> named = [];
        var expected = 0;

        LinearWork.Holds(
            size =>
            {
                var text = string.Concat(Enumerable.Repeat("GetEnvironmentVariable(U GetEnvironmentVariable(&quot; GetEnvironmentVariable(\"W\" + x ", size))
                    + string.Concat(Enumerable.Repeat("GetEnvironmentVariable('V') ", size));
                return () =>
                {
                    named = [.. BuildAdapters.For("dotnet").VariablesNamedIn(text, new MadeVariables())];
                    expected = size;
                };
            },
            10,
            "reading the names calls write");

        Assert.Equal(Enumerable.Repeat("V", expected), named);
    }

    /// <summary>
    /// The names calls nested in each other's arguments write are read in work linear in the text, however deep they nest:
    /// an argument made of what is read is told by where the next property begins, never copied - a step a character of
    /// the text and of each argument kept.
    /// </summary>
    [Fact]
    public void TheNamesCallsNestedInEachOtherWrite_AreReadInWorkLinearInTheText_HoweverDeepTheyNest()
    {
        IReadOnlyList<string> named = [];

        LinearWork.Holds(
            size =>
            {
                var text = string.Concat(Enumerable.Repeat("$([System.Environment]::GetEnvironmentVariable(", size)) + "'X'" + string.Concat(Enumerable.Repeat("))", size));
                return () => named = [.. BuildAdapters.For("dotnet").VariablesNamedIn(text, new MadeVariables())];
            },
            10,
            "reading the names nested calls write");

        Assert.Equal(["X"], named);
    }

    /// <summary>
    /// The names calls nested in each other's first argument with no <c>$(</c> between them write are read in work linear in
    /// the text, however deep they nest: in a property function's arguments, every call but the outermost is text, never made,
    /// and the outermost names that text whole; in a task's code, every call but the innermost is given another's value, and
    /// the innermost names its own - no argument copied but the one kept. Red where every call keeps its argument, each the
    /// whole of those nested in it.
    /// </summary>
    [Fact]
    public void TheNamesCallsNestedInEachOthersFirstArgumentWrite_AreReadInWorkLinearInTheText_HoweverDeepTheyNest()
    {
        IReadOnlyList<string> named = [];
        IReadOnlyList<string> coded = [];
        var expected = string.Empty;

        LinearWork.Holds(
            size =>
            {
                var nested = string.Concat(Enumerable.Repeat("GetEnvironmentVariable(", size)) + "'X'" + new string(')', size);
                var property = "$([System.Environment]::GetEnvironmentVariable(" + nested + "))";
                var code = "Environment.GetEnvironmentVariable(" + nested.Replace("'X'", "\"X\"", StringComparison.Ordinal) + ");";
                return () =>
                {
                    named = [.. BuildAdapters.For("dotnet").VariablesNamedIn(property, new MadeVariables())];
                    coded = [.. BuildAdapters.For("dotnet").VariablesNamedIn(code, new MadeVariables())];
                    expected = nested;
                };
            },
            10,
            "reading the names calls nested in each other's first argument write");

        Assert.Equal([expected], named);
        Assert.Equal(["X"], coded);
    }

    /// <summary>
    /// A call's arguments are taken as each is read: of calls nested in each other's last argument, the first of each is
    /// read in work linear in the text, however deep they nest - an argument no one reads is never copied.
    /// </summary>
    [Fact]
    public void TheArgumentsOfCallsNestedInEachOther_AreTakenAsEachIsRead_InWorkLinearInTheText()
    {
        IReadOnlyList<string?> firsts = [];
        var expected = 0;

        LinearWork.Holds(
            size =>
            {
                var text = string.Concat(Enumerable.Repeat("$([System.IO.Path]::Combine('a', ", size)) + "'b'" + string.Concat(Enumerable.Repeat("))", size));
                var starts = Enumerable.Range(0, text.Length).Where(at => text.AsSpan(at).StartsWith("Combine(", StringComparison.Ordinal)).Select(at => at + "Combine(".Length).ToList();
                return () =>
                {
                    var properties = new MSBuildArguments.Properties(text, toTheEnd: true);
                    firsts = [.. starts.Select(start => properties.Arguments(start).Arguments![0])];
                    expected = size;
                };
            },
            10,
            "taking the arguments of nested calls");

        Assert.Equal(Enumerable.Repeat<string?>("a", expected), firsts);
    }

    /// <summary>
    /// Where MSBuild's expander finds the parenthesis that closes one opened before <paramref name="from"/> (its
    /// <c>ScanForClosingParenthesis</c>), held here as written, apart from the one walk the readers read: -1 where none does.
    /// </summary>
    private static int Scanned(string text, int from)
    {
        var nest = 1;

        for (var at = from; at < text.Length; at++)
        {
            if (MSBuildArguments.IsMark(text[at]))
            {
                at = text.IndexOf(text[at], at + 1);

                if (at < 0)
                {
                    return -1;
                }
            }
            else if (text[at] == '(')
            {
                nest++;
            }
            else if (text[at] == ')' && --nest == 0)
            {
                return at;
            }
        }

        return -1;
    }
}
