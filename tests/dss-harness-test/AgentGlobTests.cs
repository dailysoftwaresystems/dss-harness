using System.Diagnostics.CodeAnalysis;
using System.Text;
using DssHarness.Core;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// The globs an agent gives its tools (<see cref="AgentGlob"/>): <see cref="GlobPattern"/>'s grammar with choices and
/// classes, each a real name's own letters too, a broken one refused naming the form, a match's work linear.
/// </summary>
public sealed class AgentGlobTests
{
    /// <summary>A choice is any of its alternatives, nested too, each holding any of the grammar and read as a glob of its own.</summary>
    [Theory]
    [InlineData("*.{c,h}", "a.c|src/deep/a.h", "a.cs|a.|c")]
    [InlineData("{src,tests}/**/*.cs", "src/a.cs|tests/deep/er/a.cs", "a.cs|docs/a.cs|x/src/a.cs|src/a.c")]
    [InlineData("*.{ts{,x},js}", "a.ts|x/a.tsx|a.js", "a.jsx|a.t")]
    [InlineData("{,src/}**/*.cs", "a.cs|src/a.cs|x/y/a.cs", "a.c")]
    [InlineData("{src/a,b}.c", "src/a.c|b.c|x/b.c", "x/src/a.c|a.c")]
    [InlineData("{./src,/lib}/a.c", "src/a.c|lib/a.c", "x/src/a.c|x/lib/a.c")]
    [InlineData("{/a,b}", "a|a/x|b|x/b", "x/a")]
    [InlineData("./{a,b}", "a|b/x", "x/a")]
    [InlineData("/{a,b}", "a|b/x", "x/a")]
    [InlineData("src/{**,x}/a.c", "src/a.c|src/y/z/a.c|src/x/a.c", "a.c|src/a.h")]
    [InlineData("src/{a,b}/**", "src/a/x|src/b/x/y", "src/a|src/c/x")]
    [InlineData("{a,b}/", "a/x|z/b/x", "a|z/b")]
    [InlineData("{a/,c}", "a/x|c|z/c|z/a/x", "a")]
    [InlineData("{**/a,b}/c", "a/c|x/y/a/c|b/c", "x/b/c|c")]
    [InlineData("{src,lib}", "src|src/x|y/lib/x", "srcs|li")]
    [InlineData("{ab,a}{c,bc}d", "abcd|abbcd|acd", "abd|bcd")]
    [InlineData("{.,src}/a.c", "a.c|src/a.c|a.c/x", "x/a.c|x/src/a.c")]
    [InlineData("{,src}/*.c", "a.c|src/a.c", "x/a.c|x/src/a.c")]
    [InlineData("{./,x/}a", "a|x/a", "y/a|y/x/a")]
    [InlineData("{.,a}{b,}/c", "c|.b/c|ab/c|a/c", "x/c|b/c")]
    [InlineData("a/{,b}", "a/b|a/x", "a|b")]
    public void AChoice_IsAnyOfItsAlternatives(string glob, string matched, string unmatched) => AssertReads(glob, matched, unmatched);

    /// <summary>A class is one character of a name that it holds - a range's among them - or, begun with <c>!</c> or <c>^</c>, one it does not.</summary>
    [Theory]
    [InlineData("*.[ch]", "a.c|src/a.h", "a.cs|a.x|a.")]
    [InlineData("[a-cx]1", "a1|b1|c1|x1", "d1|-1|1")]
    [InlineData("[!a-c]1", "d1|!1", "a1|b1|1")]
    [InlineData("[^a]1", "b1", "a1")]
    [InlineData("a[!x]b", "ayb", "axb|a/b|ab")]
    [InlineData("[]a]1", "]1|a1", "b1")]
    [InlineData("[a-]1", "a1|-1", "b1")]
    [InlineData("{[ab],c}.x", "a.x|b.x|c.x", "d.x")]
    [InlineData("[a,b].x", "a.x|b.x|,.x", "c.x")]
    public void AClass_IsOneCharacterItHolds_OrDoesNot(string glob, string matched, string unmatched) => AssertReads(glob, matched, unmatched);

    /// <summary>
    /// A real name that holds brackets or braces is matched by itself, whatever stands beside it in the glob: each class, and
    /// each choice in no other, is met by its own letters as well as read.
    /// </summary>
    [Theory]
    [InlineData("app/[id]/page.tsx", "app/[id]/page.tsx|app/i/page.tsx", "app/id/page.tsx|app/[i]/page.tsx")]
    [InlineData("app/[id]/**/*.{ts,tsx}", "app/[id]/x/page.tsx|app/[id]/a.ts", "app/[id]/x.js")]
    [InlineData("[...slug]", "x/[...slug]/page.tsx|s", "[slug]")]
    [InlineData("[[...slug]]/page.tsx", "[[...slug]]/page.tsx", "[...slug]/page.tsx")]
    [InlineData("[post-id]/a", "[post-id]/a|p/a", "post-id/a|r/a")]
    [InlineData("{{cookiecutter.slug}}/x.py", "{{cookiecutter.slug}}/x.py", "{cookiecutter.slug}/x.py")]
    [InlineData("{a,b}.c", "{a,b}.c|a.c", "{a.c|b}.c|a,b.c")]
    [InlineData("{a/b,c}/*.x", "{a/b,c}/1.x|a/b/1.x|c/1.x", "z/{a/b,c}/1.x|{a/1.x")]
    [InlineData("{*,b}x", "{*,b}x|ax", "{a,b}y")]
    [InlineData("templates/{}/x.cs", "templates/{}/x.cs", "templates/x.cs")]
    [InlineData("{}", "{}|a/{}/b", "a")]
    [InlineData("{}/x.cs", "{}/x.cs", "x.cs")]
    [InlineData("{{},a}/x.cs", "{}/x.cs|a/x.cs", "x.cs")]
    public void ARealNameHoldingBracketsOrBraces_MatchesItself(string glob, string matched, string unmatched) => AssertReads(glob, matched, unmatched);

    /// <summary>
    /// A <c>!</c> first is every path but those the rest matches, a directory's whole beneath among them; a path whose own name
    /// begins with one is taken, and a <c>!</c> anywhere else is a letter.
    /// </summary>
    [Theory]
    [InlineData("!.harness-config/**", "src/a.cs|a|x/.harness-config/a|.harness-config", ".harness-config/a|.harness-config/x/y")]
    [InlineData("!vendor", "src/a.cs|vendors", "vendor|vendor/a|x/vendor/a")]
    [InlineData("!*.{md,txt}", "a.cs|x/a.c", "a.md|x/a.txt")]
    [InlineData("!{bin,obj}/", "a.cs|bin", "bin/a|x/obj/a")]
    [InlineData("![ab].c", "c.c|a.h", "a.c|x/b.c")]
    [InlineData("!keep.md", "!keep.md|x/!keep.md|a", "keep.md|x/keep.md")]
    [InlineData("!!a", "a|b", "!a|x/!a")]
    [InlineData("x/!a", "x/!a", "x/a|x/b|y")]
    [InlineData("{!a,b}", "!a|b", "a|c")]
    public void AnExclamationMarkFirst_IsAllButWhatTheRestMatches(string glob, string matched, string unmatched) => AssertReads(glob, matched, unmatched);

    /// <summary>Case is told apart as the comparison tells it, a class's characters and ranges among them.</summary>
    [Fact]
    public void Case_IsComparedAsNamesAre()
    {
        var glob = Read("{Src,x}/[a-c]*.[H]");

        Assert.True(glob.Matches("src/Bee.h", StringComparison.OrdinalIgnoreCase));
        Assert.True(glob.Matches("Src/bee.H", StringComparison.Ordinal));
        Assert.False(glob.Matches("src/bee.H", StringComparison.Ordinal));
        Assert.False(glob.Matches("Src/Bee.H", StringComparison.Ordinal));
        Assert.False(glob.Matches("Src/bee.h", StringComparison.Ordinal));
    }

    /// <summary>What a glob is refused with where one of its alternatives leaves a name past the first empty or a <c>.</c>.</summary>
    private const string Left = "holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does, "
        + "as this one is with one of its alternatives written in its place";

    /// <summary>A glob whose brace or bracket nothing closes, or that closes a choice none opened, is refused naming the form; every other cause is <see cref="GlobPattern"/>'s own.</summary>
    [Theory]
    [InlineData("*.{c,h", "holds a '{' no '}' closes: write a choice '{a,b}', or '?' where the character is part of a name")]
    [InlineData("{a,{b,c}", "holds a '{' no '}' closes: write a choice '{a,b}', or '?' where the character is part of a name")]
    [InlineData("*.c,h}", "holds a '}' that closes no '{': write a choice '{a,b}', or '?' where the character is part of a name")]
    [InlineData("{a,b}}", "holds a '}' that closes no '{': write a choice '{a,b}', or '?' where the character is part of a name")]
    [InlineData("*.[ch", "holds a '[' no ']' of the same name closes: write one of several characters '[ch]', or '?' where the character is part of a name")]
    [InlineData("[a/b]", "holds a '[' no ']' of the same name closes: write one of several characters '[ch]', or '?' where the character is part of a name")]
    [InlineData("[/]", "holds a '[' no ']' of the same name closes: write one of several characters '[ch]', or '?' where the character is part of a name")]
    [InlineData("a[", "holds a '[' no ']' of the same name closes: write one of several characters '[ch]', or '?' where the character is part of a name")]
    [InlineData("[!]", "holds a '[' no ']' of the same name closes: write one of several characters '[ch]', or '?' where the character is part of a name")]
    [InlineData("**.{c,h}", "holds '**' inside a segment; '**' is a segment of its own, standing for any number of segments")]
    [InlineData("{a,b/}**/c", "holds '**' inside a segment; '**' is a segment of its own, standing for any number of segments")]
    [InlineData("a**b", "holds '**' inside a segment; '**' is a segment of its own, standing for any number of segments")]
    [InlineData("../{a,b}", "holds a '..' segment, which no path inside the tree holds, so it would name nothing; name the path from the tree's root")]
    [InlineData("{a,b}//c", "holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does; write '{a,b}/c'")]
    [InlineData("config/{,prod}/key.json", Left)]
    [InlineData("a/{.,b}/c", Left)]
    [InlineData("a/{.,b}", Left)]
    [InlineData("{src/,lib/}/x.c", Left)]
    [InlineData("a/{.{.,x},b}", "holds a '..' segment, which no path inside the tree holds, so it would name nothing; name the path from the tree's root")]
    [InlineData("{..,a}/b", "holds a '..' segment, which no path inside the tree holds, so it would name nothing; name the path from the tree's root")]
    [InlineData("{a,}", "holds nothing with one of its alternatives written in its place")]
    [InlineData("{.,a}", "is '.', the root itself, with one of its alternatives written in its place")]
    [InlineData("", "is empty")]
    [InlineData("!", "is empty")]
    [InlineData("!*.{c,h", "holds a '{' no '}' closes: write a choice '{a,b}', or '?' where the character is part of a name")]
    [InlineData("!../a", "holds a '..' segment, which no path inside the tree holds, so it would name nothing; name the path from the tree's root")]
    [InlineData("!a//b", "holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does; write '!a/b'")]
    public void AGlobThatCannotBeRead_IsRefused_NamingTheForm(string text, string why)
    {
        Assert.False(AgentGlob.Read(text, out var glob, out var problem));
        Assert.Null(glob);
        Assert.Equal(why, problem);
    }

    /// <summary>
    /// A glob means what it means with each choice written out - the union of <see cref="GlobPattern"/>'s own readings of
    /// every way - on every glob and path made of a few pieces, choices in choices among them.
    /// </summary>
    [Fact]
    [SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "Repeatable pieces for a comparison, no secret.")]
    public void AGlob_MeansItsChoicesWrittenOut()
    {
        // A '**' the glob holds is written '§' until its ways are, so two '*' that only meet written out - which the glob
        // reads as two runs of one name - are no way compared.
        string[] names = ["a", "b", "ab", "*", "?", "a*", "§"];
        string[] parts = ["a", "b", "ab", "ba"];
        var random = new Random(20261222);
        var compared = 0;
        var matched = 0;

        for (var round = 0; round < 4000; round++)
        {
            var (glob, written) = Choice(random, names, depth: 2);

            if (written.Exists(way => way.Contains("**", StringComparison.Ordinal)))
            {
                continue;
            }

            glob = glob.Replace("§", "**", StringComparison.Ordinal);
            written = [.. written.Select(way => way.Replace("§", "**", StringComparison.Ordinal))];

            if (glob.IndexOf('{') < 0 || !AgentGlob.Read(glob, out var read, out _))
            {
                continue;
            }

            // One it reads has no way that is no pattern: such a way would find nothing, unsaid.
            Assert.All(written, way => Assert.True(GlobPattern.Problem(way) is null, $"'{glob}' is refused, as '{way}' is"));

            var ways = written.Select(GlobPattern.Parse).ToList();

            for (var each = 0; each < 6; each++)
            {
                var path = string.Join('/', Enumerable.Range(0, random.Next(1, 5)).Select(_ => parts[random.Next(parts.Length)]));
                var expected = ways.Exists(way => way.Matches(path, StringComparison.Ordinal));

                Assert.True(expected == read.Matches(path, StringComparison.Ordinal), $"'{glob}' of '{path}': {expected} written out");
                compared++;
                matched += expected ? 1 : 0;
            }
        }

        Assert.InRange(matched, compared / 10, compared * 9 / 10);
        Assert.True(compared > 1000, $"{compared} compared");
    }

    /// <summary>
    /// A match's work grows as the glob's length and as the path's, however many ways the glob's choices combine: twice the
    /// choices, or twice the path, is about twice the steps - and so is a choice nested twice as deep, read and matched.
    /// </summary>
    [Fact]
    public void AMatchesWork_IsLinear_InTheGlobAndInThePath()
    {
        static string Choices(int count) => string.Concat(Enumerable.Repeat("{a,aa}", count)) + "c";
        static string Nested(int depth) => string.Concat(Enumerable.Repeat("{a,", depth)) + "b" + new string('}', depth);
        static long Steps(string glob, string path) => Work.Counted(() => Assert.False(Read(glob).Matches(path, StringComparison.Ordinal)));

        var path = new string('a', 300) + "b";

        AssertTwice(Steps(Choices(200), path), Steps(Choices(400), path));
        AssertTwice(Steps("*" + Choices(50), new string('a', 2000) + "b"), Steps("*" + Choices(50), new string('a', 4000) + "b"));
        AssertTwice(Steps(Nested(1000), "c/c/c/c"), Steps(Nested(2000), "c/c/c/c"));
        AssertTwice(Steps("{**,x}/{*a*a*,y}/z", Directories(500)), Steps("{**,x}/{*a*a*,y}/z", Directories(1000)));

        static string Directories(int count) => string.Join('/', Enumerable.Repeat("aba", count));

        static void AssertTwice(long once, long twice)
            => Assert.True(twice > once && twice <= once * 2.2, $"{once} then {twice} steps for twice as much");
    }

    private static AgentGlob Read(string text)
    {
        Assert.True(AgentGlob.Read(text, out var glob, out var problem), problem);
        Assert.Equal(text, glob.ToString());
        return glob;
    }

    private static void AssertReads(string glob, string matched, string unmatched)
    {
        var read = Read(glob);

        Assert.All(matched.Split('|'), path => Assert.True(read.Matches(path, StringComparison.Ordinal), $"'{glob}' takes '{path}'"));
        Assert.All(unmatched.Split('|'), path => Assert.False(read.Matches(path, StringComparison.Ordinal), $"'{glob}' leaves '{path}'"));
    }

    /// <summary>A glob of a few pieces, some of them choices, and every way it is written out.</summary>
    private static (string Glob, List<string> Written) Choice(Random random, string[] names, int depth)
    {
        var glob = new StringBuilder();
        List<string> written = [string.Empty];

        for (var piece = random.Next(1, 4); piece > 0; piece--)
        {
            List<string> ways;

            if (depth > 0 && random.Next(2) == 0)
            {
                var alternatives = Enumerable.Range(0, random.Next(1, 4)).Select(_ => random.Next(6) switch
                {
                    0 => (string.Empty, [string.Empty]),
                    1 => (".", ["."]),
                    _ => Choice(random, names, depth - 1),
                }).ToList();
                glob.Append('{').AppendJoin(',', alternatives.Select(each => each.Item1)).Append('}');

                // Braces that hold nothing are the two characters of a name.
                ways = alternatives is [{ Item1: "" }] ? ["{}"] : [.. alternatives.SelectMany(each => each.Item2)];
            }
            else
            {
                var name = names[random.Next(names.Length)];
                glob.Append(name);
                ways = [name];
            }

            if (piece > 1 && random.Next(3) > 0)
            {
                glob.Append('/');
                ways = [.. ways.Select(way => way + "/")];
            }

            written = [.. written.SelectMany(_ => ways, (before, way) => before + way)];
        }

        return (glob.ToString(), written);
    }
}
