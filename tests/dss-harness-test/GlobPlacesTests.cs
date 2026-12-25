using System.Diagnostics.CodeAnalysis;
using System.Text;
using DssHarness.Core;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A pattern that holds a choice or a class (<see cref="GlobPlaces"/>), in every question <see cref="GlobPattern"/> answers of
/// one - matched, refused by, read a name at a time, met by another - each answer what the pattern's ways written out give,
/// the grammar <see cref="GlobPatternTests"/> pins. What each form means is pinned by <see cref="AgentGlobTests"/>.
/// </summary>
public sealed class GlobPlacesTests
{
    /// <summary>
    /// Every question asked of a pattern with choices is answered as the same question of each way of it written out: whether
    /// it matches a path, whether it refuses one, both again with the path read a name at a time, from the root and at any
    /// depth, and whether it meets another pattern, with choices or none.
    /// </summary>
    [Fact]
    [SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "Repeatable pieces for a comparison, no secret.")]
    public void EveryQuestion_IsAnsweredAsOfItsWaysWrittenOut()
    {
        string[] parts = ["a", "b", "ab", "ba"];
        var random = new Random(20261223);
        var (matched, met, compared, rooted) = (0, 0, 0, 0);

        for (var round = 0; round < 6000; round++)
        {
            if (Choice(random, 2) is not { } one || one.Glob.IndexOf('{') < 0 || Choice(random, 1) is not { } other)
            {
                continue;
            }

            foreach (var fromRoot in new[] { false, true })
            {
                GlobPattern Pattern(string text) => fromRoot ? GlobPattern.FromRoot(text, _ => true) : GlobPattern.Parse(text);

                var read = Pattern(one.Glob);
                var ways = one.Written.Select(Pattern).ToList();
                var path = string.Join('/', Enumerable.Range(0, random.Next(1, 5)).Select(_ => parts[random.Next(parts.Length)]));
                var expected = ways.Exists(way => way.Matches(path));
                var said = $"'{one.Glob}' of '{path}' ({(fromRoot ? "from the root" : "any depth")})";

                // A refusal's '?' takes whatever one character may key to, so a way refuses what it does not match.
                var refused = ways.Exists(way => way.Refuses(path));

                Assert.True(expected == read.Matches(path), said);
                Assert.True(refused == read.Refuses(path), $"refused: {said}");
                Assert.True(expected == Stepped(path, read.Begin(), (stands, name) => read.Next(stands, name, StringComparison.Ordinal), read), $"a name at a time: {said}");
                Assert.True(refused == Stepped(path, read.Begin(), read.NextRefused, read), $"refused a name at a time: {said}");

                var against = Pattern(other.Glob);
                var meets = ways.Exists(way => other.Written.Exists(theirs => way.Overlaps(Pattern(theirs))));

                Assert.True(meets == read.Overlaps(against), $"'{one.Glob}' with '{other.Glob}': {meets} written out");
                Assert.True(meets == against.Overlaps(read), $"'{other.Glob}' with '{one.Glob}': {meets} written out");

                compared++;
                rooted += one.Written.Exists(way => way.StartsWith('/') || way.StartsWith("./", StringComparison.Ordinal)) ? 1 : 0;
                matched += expected ? 1 : 0;
                met += meets ? 1 : 0;
            }
        }

        Assert.True(compared > 1000 && rooted > 100, $"{compared} compared, {rooted} of them with a way that begins at the root by a name left empty or a '.'");
        Assert.InRange(matched, compared / 20, compared * 19 / 20);
        Assert.InRange(met, compared / 20, compared * 19 / 20);

        static bool Stepped(string path, GlobPattern.Progress stands, Func<GlobPattern.Progress, string, GlobPattern.Progress> next, GlobPattern read)
        {
            foreach (var name in path.Split('/'))
            {
                stands = next(stands, name);
            }

            return read.Ends(stands);
        }
    }

    /// <summary>
    /// A refusal never refuses less than the same text did while a brace and a bracket were characters of a name: what its
    /// letters match is refused beside what its choices and classes stand for, wildcards inside them included, whole and a name
    /// at a time.
    /// </summary>
    [Theory]
    [InlineData("app/[id]/**", "app/[id]/page.tsx|app/[ID]/x|app/i/page.tsx|app/D/x", "app/id/x|app/[id]")]
    [InlineData("{*.env,x}/**", "{prod.env,x}/a|a.env/k|x/k", "a.env")]
    [InlineData("secrets[0-9]/", "secrets[0-9]/a|secrets7/a", "secrets7|secrets/a")]
    [InlineData("keys/*.{pem,key}", "keys/a.PEM|keys/a.key|keys/a.{pem,key}|keys/a.key/x", "keys/a.pub|a.key")]
    [InlineData("{stra\u00DFe,x}", "strasse|STRASSE/a|b/x", "strase")]
    [InlineData("[\u00DF]", "ss|\u1E9E|a/ss/b", "s|sss")]
    [InlineData("caf{\u00E9,e}", "cafe\u0301|CAF\u00C9|cafe", "caf")]
    [InlineData("a?{b,c}", "axb|a\u00DFc|ab", "axd|b")]
    [InlineData("{.,config}/secrets.json", "secrets.json|SECRETS.json/a|config/secrets.json|{.,config}/secrets.json", "x/secrets.json|config/a")]
    [InlineData("{.\u200B,config}/secrets.json", ".\u200B/secrets.json|config/secrets.json", "secrets.json|x/secrets.json")]
    [InlineData(".\u200B/{a,b}.json", ".\u200B/a.json", "a.json")]
    [InlineData("{.,x}?/a", ".b/a|xb/a|x/a", "a|b/a")]
    [InlineData("{,config}/secrets/**", "secrets/a|config/secrets/a/b", "x/secrets/a|secrets")]
    [InlineData("{\u2024,config}/a", "config/a|\u2024/a", "a")]
    public void ARefusal_HoldsItsLettersBesideItsChoices_InEverySpelling(string pattern, string refused, string open)
    {
        Assert.Null(GlobPattern.Problem(pattern));
        Assert.Null(GlobPattern.RefusingProblem(pattern));

        var read = GlobPattern.Parse(pattern);

        Assert.All(refused.Split('|'), path => Assert.True(read.Refuses(path) && Stepped(path), $"'{pattern}' refuses '{path}'"));
        Assert.All(open.Split('|'), path => Assert.False(read.Refuses(path) || Stepped(path), $"'{pattern}' leaves '{path}'"));

        bool Stepped(string path) => read.Ends(path.Split('/').Aggregate(read.Begin(), read.NextRefused));
    }

    /// <summary>
    /// Text the key may join to what stands beside it is refused in a rule only where what stands there may join it: a
    /// wildcard, or a class or an alternative that begins so too - never beside plain text or a name's end.
    /// </summary>
    [Fact]
    public void ARefusalTheKeyCannotHoldSoundly_IsSaid()
    {
        Assert.Null(GlobPattern.RefusingProblem("{caf\u00E9,x}/**"));
        Assert.Null(GlobPattern.RefusingProblem("{caf\u00E9,x}-a"));
        Assert.StartsWith("holds 'caf\u00E9' right before a wildcard, ending with a mark", GlobPattern.RefusingProblem("{caf\u00E9,x}*"), StringComparison.Ordinal);
        Assert.StartsWith("holds '\u0301x' right after a wildcard, beginning with a mark", GlobPattern.RefusingProblem("{*,b}{\u0301x,c}"), StringComparison.Ordinal);
        Assert.StartsWith("holds '[\u00E9]' right before a wildcard, ending with a mark", GlobPattern.RefusingProblem("[\u00E9]*"), StringComparison.Ordinal);
        Assert.StartsWith("holds '[!a]', every character but those", GlobPattern.RefusingProblem("[!a]/x"), StringComparison.Ordinal);
    }

    /// <summary>
    /// Two patterns meet by a character both their classes hold, but where each stands in a name with no wildcard and no
    /// choice: two routes named by brackets are two names, whatever letters they share.
    /// </summary>
    [Theory]
    [InlineData("app/[id]/page.tsx", "app/[userId]/page.tsx", false)]
    [InlineData("pages/[id].tsx", "pages/[idea].tsx", false)]
    [InlineData("app/[id]/page.tsx", "app/[id]/page.tsx", true)]
    [InlineData("app/[id]/**", "app/[userId]/page.tsx", false)]
    [InlineData("app/[id]/**", "app/i/page.tsx", true)]
    [InlineData("app/[id]*/x", "app/[userId]/x", true)]
    [InlineData("src/a.[ch]", "src/a.h", true)]
    [InlineData("src/a.[ch]", "src/a.x", false)]
    [InlineData("src/*.[ch]", "src/*.[hx]", true)]
    [InlineData("src/*.[ch]", "src/*.[!ch]", false)]
    [InlineData("src/{a,b}", "src/b/x.c", true)]
    [InlineData("src/{a,b}", "src/c", false)]
    [InlineData("src/new", "src/new/{a,b}.c", true)]
    [InlineData("src/new", "src/{new,old}/a.c", true)]
    [InlineData("src/new", "{src/new/a,src/new/b}.cs", true)]
    [InlineData("src/new", "src/new{/a,/b}.cs", true)]
    [InlineData("src/new", "src/{new/a,b}/*.cs", true)]
    [InlineData("src/new", "src/{old/a,b}/*.cs", false)]
    [InlineData("src/new", "{src,lib}/*/a.cs", false)]
    [InlineData("src/{new,b}", "src/new/a.cs", true)]
    [InlineData("{.,src}/a.c", "a.c", true)]
    [InlineData("{,src}/a.c", "a.c", true)]
    [InlineData("{.,src}/a.c", "{,lib}/a.c", true)]
    [InlineData("{.,src}/a.c", "lib/a.c", false)]
    [InlineData("{.,src}/a.c", "?/a.c", false)]
    [InlineData("{.*,src}/a.c", ".b/a.c", true)]
    [InlineData("{a,b}.c", "x/a.c", false)]
    [InlineData("{b/ab/ab,a/a,{*,aba*}/{?,b}/?}?/**", "{??}/ab/**", true)] // In a directory named '{b', by the first's own letters.
    [InlineData("{b/ab/ab,a/a,{*,aba*}/{?,b}/?}?/**", "a{??}/ab/**", false)]
    public void TwoPatterns_MeetWhereAPathIsMatchedByBoth(string one, string other, bool meet)
    {
        var (first, second) = (GlobPattern.FromRoot(one, _ => false), GlobPattern.FromRoot(other, _ => false));

        Assert.Equal((meet, meet), (first.Overlaps(second), second.Overlaps(first)));
        Assert.Equal((meet, meet), (first.Overlaps(second, StringComparison.OrdinalIgnoreCase), second.Overlaps(first, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>What lies beneath a directory a run found is met by its own name, each character of it a letter: a <c>**</c> in it is no broken pattern, and a <c>*</c> meets no other name.</summary>
    [Theory]
    [InlineData("a**b", "{a,x}*/c", true)]
    [InlineData("out/a*b", "out/{a,x}*/**/*.log", true)]
    [InlineData("a*b", "a*b/c", true)]
    [InlineData("a*b", "axb/c", false)]
    [InlineData("a*b", "{axb,z}/c", false)]
    [InlineData("a", "{a,b}", true)]
    [InlineData("a", "a/b/c", true)]
    [InlineData("a", "*.log", true)]
    [InlineData("a", "b/*.log", false)]
    [InlineData("a/[b", "a/{x,y}", false)]
    public void WhatADirectoryHolds_IsMetByItsOwnName(string directory, string pattern, bool meet)
    {
        var (below, read) = (GlobPattern.Below(directory), GlobPattern.Parse(pattern));

        Assert.Equal((meet, meet), (read.Overlaps(below), below.Overlaps(read)));
    }

    /// <summary>
    /// What reads gitignore's grammar alone is given a pattern that takes no less: a choice and a class the wildcard that takes
    /// whatever they do, the names a choice of whole names stands in any number of names.
    /// </summary>
    [Theory]
    [InlineData("src/*.{c,h}", "src/*.*")]
    [InlineData("app/[id]/**", "app/*/**")]
    [InlineData("a{b,c}{d,e}*[f]x", "a*x")]
    [InlineData("x/{a/b,c}y/z", "x/**/z")]
    [InlineData("{,src/}**/*.cs", "**/*.cs")]
    [InlineData("/{a,b}/", "/*/")]
    [InlineData("/{.,a}/b", "**/b")]
    [InlineData("{a,{b,[}]}}/x", "*/x")]
    [InlineData("src/*.c", "src/*.c")]
    [InlineData("{**,x}/secrets/**", "**/secrets/**")]
    [InlineData("a/{x,**}/b", "a/**/b")]
    [InlineData("{.,config}/secrets.json", "**/secrets.json")]
    [InlineData("{,config}/secrets.json", "**/secrets.json")]
    [InlineData("{a,b}/{c,d}", "*/*")]
    [InlineData("{,}/{,b}/secrets.json", "**/secrets.json")]
    [InlineData("{,}/{,b}/{c,d}/e", "**/*/e")]
    public void ABroaderPattern_HoldsNeitherAChoiceNorAClass(string pattern, string broader)
        => Assert.Equal(broader, GlobPattern.Parse(pattern).Broader().ToString());

    /// <summary>
    /// A list's pattern that begins with <c>!</c> is refused, where another tool's keeps its meaning, and one that cannot be
    /// read stops with 12; the spelling a pattern gives of itself reads back as it.
    /// </summary>
    [Fact]
    public void AListsPattern_IsHeldToTheGrammar()
    {
        Assert.StartsWith("begins with '!', which would take everything but what follows it", GlobPattern.Problem("!src/**"), StringComparison.Ordinal);
        Assert.Null(GlobPattern.ProblemOfFiles("!src/{a"));

        var refused = Assert.Throws<HarnessException>(() => GlobPattern.FromRoot("src/{a", _ => true));
        Assert.Equal(
            (HarnessExit.ConfigInvalid, "the pattern 'src/{a' holds a '{' no '}' closes: write a choice '{a,b}', or '?' where the character is part of a name"),
            (refused.ExitCode, refused.Message));

        Assert.Equal(["src/{a,b}", "/{a,b}", "{a,b}/"], new[] { "src/{a,b}", "/{a,b}", "{a,b}/" }.Select(text => GlobPattern.Parse(text).ToString()));
        Assert.Equal("/{a,b}.c", GlobPattern.FromRoot("{a,b}.c", _ => true).ToString());
        Assert.Equal(["src"], GlobPattern.Parse("src/x{a,b}/c").Literal);
        Assert.False(GlobPattern.Parse("src/[a]/c").NamesAPath);
        Assert.Equal(
            "'*.{c,h}' names the root's own: '**/*.{c,h}' names any depth",
            GlobPattern.FromRoot("*.{c,h}", _ => true).WrittenFor("*.{c,h}", "src/a.c"));

        // A path a run tells of is that path: its brackets are its own, and no pattern refuses to read them.
        Assert.False(GlobPattern.PathFromRoot("app/[id]/x.c", _ => false).Matches("app/i/x.c"));
        Assert.True(GlobPattern.PathFromRoot("app/[id/x.c", _ => false).Matches("app/[id/x.c"));
    }

    /// <summary>Whether two patterns meet is decided in work that grows as each one's length, however many ways their choices combine; and a class's range is keyed once a character, however often it is held.</summary>
    [Fact]
    public void MeetingsAndKeys_AreLinear()
    {
        static string Choices(int count) => "/x" + string.Concat(Enumerable.Repeat("{a,aa}", count));
        static long Meeting(int one, int other)
            => Work.Counted(() => Assert.False(GlobPattern.Parse(Choices(one) + "b").Overlaps(GlobPattern.Parse(Choices(other) + "c"))));

        Assert.InRange(Meeting(40, 20), Meeting(20, 20) + 1, Meeting(20, 20) * 5 / 2);
        Assert.InRange(Meeting(20, 40), Meeting(20, 20) + 1, Meeting(20, 20) * 5 / 2);

        static long Refusing(int count) => Work.Counted(() => Assert.False(GlobPattern.Parse(string.Concat(Enumerable.Repeat("[a-z]", count)) + "/x").Refuses(new string('a', count) + "/y")));

        Assert.InRange(Refusing(40), Refusing(20) + 1, Refusing(20) * 5 / 2);
    }

    /// <summary>A pattern of a few pieces, some of them choices, and every way it is written out; null where one of those is no pattern.</summary>
    [SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "Repeatable pieces for a comparison, no secret.")]
    private static (string Glob, List<string> Written)? Choice(Random random, int depth)
    {
        // A '**' is written '§' until the ways are, so two '*' that meet only written out are told from it, and compared by none.
        var (glob, written) = Made(depth);

        if (written.Exists(way => way.Contains("**", StringComparison.Ordinal)))
        {
            return null;
        }

        glob = glob.Replace("§", "**", StringComparison.Ordinal);
        written = [.. written.Select(way => way.Replace("§", "**", StringComparison.Ordinal))];

        // A glob one of whose ways is no pattern is none either, never one that leaves what that way was written for unsaid.
        var unread = written.FindAll(way => GlobPattern.Problem(way) is not null);

        if (unread.Find(way => !way.Contains('\u27E6', StringComparison.Ordinal)) is { } refused)
        {
            Assert.True(GlobPattern.Problem(glob) is not null, $"'{glob}' is refused, as '{refused}' is");
        }

        // A choice's own letters beside a '**' refuse no glob, and are no pattern to compare it with.
        return unread.Count == 0 && GlobPattern.Problem(glob) is null ? (glob, written) : null;

        (string Glob, List<string> Written) Made(int deep)
        {
            string[] names = ["a", "b", "ab", "*", "?", "a*", "§"];
            var text = new StringBuilder();
            List<string> all = [string.Empty];

            for (var piece = random.Next(1, 4); piece > 0; piece--)
            {
                List<string> ways;

                if (deep > 0 && random.Next(2) == 0)
                {
                    var alternatives = Enumerable.Range(0, random.Next(1, 4)).Select(_ => random.Next(6) switch
                    {
                        0 => (string.Empty, [string.Empty]),
                        1 => (".", ["."]),
                        _ => Made(deep - 1),
                    }).ToList();
                    text.Append('{').AppendJoin(',', alternatives.Select(each => each.Item1)).Append('}');

                    // Braces that hold nothing are the two characters of a name.
                    var empty = alternatives is [{ Item1: "" }];
                    ways = empty ? ["\u27E6\u27E7"] : [.. alternatives.SelectMany(each => each.Item2)];

                    if (deep == depth && !empty)
                    {
                        // Its own letters too, which two patterns may meet by: each written as one no wildcard is, alike in both.
                        ways.Add($"{{{string.Join(',', alternatives.Select(each => each.Item1))}}}"
                            .Replace("§", "**", StringComparison.Ordinal).Replace('{', '\u27E6').Replace('}', '\u27E7').Replace('*', '\u2217').Replace('?', '\u00BF'));
                    }
                }
                else
                {
                    var name = names[random.Next(names.Length)];
                    text.Append(name);
                    ways = [name];
                }

                if (piece > 1 && random.Next(3) > 0)
                {
                    text.Append('/');
                    ways = [.. ways.Select(way => way + "/")];
                }

                all = [.. all.SelectMany(_ => ways, (before, way) => before + way)];
            }

            return (text.ToString(), all);
        }
    }
}
