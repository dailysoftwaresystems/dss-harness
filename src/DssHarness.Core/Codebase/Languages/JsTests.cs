namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The test frameworks of JavaScript and TypeScript in what they write alike: the calls that make a group and a test and
/// what may follow their names, the files their runners take, the modules they are imported from, and which of them a
/// test may be of where nothing imports one. What a file's code says by these, its reader works out
/// (<see cref="JsReading"/>).
/// </summary>
internal static class JsTests
{
    /// <summary>The calls that make a group of tests.</summary>
    private static readonly HashSet<string> Groups = new(StringComparer.Ordinal) { "describe", "context", "suite", "xdescribe", "fdescribe", "xcontext" };

    /// <summary>The calls that make a test, each with every framework that gives it to a file that imports none, in the order of <see cref="CodeTestFrameworks.All"/>.</summary>
    private static readonly Dictionary<string, IReadOnlyList<string>> Cases = new(StringComparer.Ordinal)
    {
        ["it"] = [CodeTestFrameworks.Jest, CodeTestFrameworks.Vitest, CodeTestFrameworks.Mocha, CodeTestFrameworks.Jasmine, CodeTestFrameworks.Cypress],
        ["test"] = [CodeTestFrameworks.Jest, CodeTestFrameworks.Vitest, CodeTestFrameworks.Mocha],
        ["specify"] = [CodeTestFrameworks.Mocha, CodeTestFrameworks.Cypress],
        ["fit"] = [CodeTestFrameworks.Jest, CodeTestFrameworks.Jasmine],
        ["xit"] = [CodeTestFrameworks.Jest, CodeTestFrameworks.Mocha, CodeTestFrameworks.Jasmine, CodeTestFrameworks.Cypress],
        ["xtest"] = [CodeTestFrameworks.Jest],
        ["xspecify"] = [CodeTestFrameworks.Mocha, CodeTestFrameworks.Cypress],
    };

    /// <summary>The names that are a framework's only where the file gives them to nothing else: a word other code uses too, as a model's <c>fit</c>.</summary>
    private static readonly HashSet<string> Marked = new(StringComparer.Ordinal) { "xdescribe", "fdescribe", "xcontext", "fit", "xit", "xtest", "xspecify" };

    /// <summary>The members of a test call that make one too: how it is run (<c>it.only</c>), what it is given first (<c>test.each</c>), or which it is (<c>test.describe</c>).</summary>
    private static readonly HashSet<string> Variants = new(StringComparer.Ordinal)
    {
        "only", "skip", "todo", "each", "for", "concurrent", "sequential", "shuffle", "failing", "fails", "fail", "fixme", "serial", "parallel", "skipIf", "runIf",
        "describe", "suite", "it", "test",
    };

    /// <summary>The names whose members a file reads by one framework alone, or two, with no import of it.</summary>
    private static readonly Dictionary<string, IReadOnlyList<string>> Named = new(StringComparer.Ordinal)
    {
        ["jest"] = [CodeTestFrameworks.Jest],
        ["vi"] = [CodeTestFrameworks.Vitest],
        ["vitest"] = [CodeTestFrameworks.Vitest],
        ["jasmine"] = [CodeTestFrameworks.Jest, CodeTestFrameworks.Jasmine],
        ["cy"] = [CodeTestFrameworks.Cypress],
        ["Cypress"] = [CodeTestFrameworks.Cypress],
    };

    /// <summary>The members only Playwright's <c>test</c> has, which one a file takes from its project's own fixtures keeps.</summary>
    private static readonly HashSet<string> PlaywrightMembers = new(StringComparer.Ordinal) { "use", "step", "info", "slow", "fixme" };

    /// <summary>The directories a runner takes every file of, by one framework's defaults or another's.</summary>
    private static readonly HashSet<string> Directories = new(StringComparer.Ordinal) { "test", "tests", "__tests__", "spec", "specs", "e2e", "cypress" };

    /// <summary>What the name of a file a runner takes holds.</summary>
    private static readonly string[] Parts = [".test.", ".spec.", ".cy."];

    /// <summary>What the name of a file a runner takes ends with, before its extension.</summary>
    private static readonly string[] Endings = ["spec", "-test", "_test"];

    /// <summary>The calls of a runner's mocks that name a module, whatever they are called on.</summary>
    private static readonly HashSet<string> Mocks = new(StringComparer.Ordinal)
    {
        "doMock", "unmock", "doUnmock", "dontMock", "deepUnmock", "requireActual", "requireMock", "importActual", "importMock",
        "createMockFromModule", "genMockFromModule", "unstable_mockModule", "unstable_unmockModule",
    };

    /// <summary>Whether a call of <paramref name="word"/> makes a test or a group.</summary>
    /// <param name="word">The name, as the framework gives it.</param>
    public static bool Makes(string word) => Groups.Contains(word) || Cases.ContainsKey(word);

    /// <summary>Whether a call of <paramref name="word"/> makes a group.</summary>
    /// <param name="word">The name, as the framework gives it.</param>
    public static bool IsGroup(string word) => Groups.Contains(word);

    /// <summary>Whether <paramref name="word"/> is a framework's only where the file gives it to nothing else.</summary>
    /// <param name="word">The name, as the framework gives it.</param>
    public static bool IsMarked(string word) => Marked.Contains(word);

    /// <summary>Whether <paramref name="member"/> may follow a test call's name.</summary>
    /// <param name="member">The member.</param>
    public static bool IsVariant(string member) => Variants.Contains(member);

    /// <summary>Whether a call of the module <paramref name="member"/> names, on <paramref name="receiver"/>, mocks one or takes one past its mock.</summary>
    /// <param name="receiver">The name it is called on; none where it is called on something else.</param>
    /// <param name="member">The member called.</param>
    public static bool NamesModule(string? receiver, string member)
        => Mocks.Contains(member)
            || (member is "mock" or "setMock" && receiver is "jest" or "vi" or "vitest")
            || (member == "module" && receiver == "mock");

    /// <summary>
    /// Whether <paramref name="path"/> is a test file's, as Jest, Vitest, Playwright, Mocha, Jasmine, Node and Cypress tell one
    /// where nothing tells them otherwise: under a directory of tests, or named as a test is.
    /// </summary>
    /// <param name="path">The file's path, relative to the tree's root with forward separators.</param>
    public static bool IsFile(string path)
    {
        var name = CodeGraphIds.FileName(path);
        var stem = name.LastIndexOf('.') is var dot and > 0 ? name[..dot] : name;

        return Parts.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase))
            || stem == "test" || stem.StartsWith("test-", StringComparison.Ordinal)
            || Endings.Any(ending => stem.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
            || path.Split('/')[..^1].Any(Directories.Contains);
    }

    /// <summary>The framework whose module <paramref name="module"/> is; <see langword="null"/> where it is none's.</summary>
    /// <param name="module">The module, as <see cref="JsBound.Module"/> names it.</param>
    public static string? Framework(string module) => module switch
    {
        "@jest/globals" or "jest" => CodeTestFrameworks.Jest,
        "vitest" => CodeTestFrameworks.Vitest,
        "@playwright/test" or "playwright/test" => CodeTestFrameworks.Playwright,
        "mocha" => CodeTestFrameworks.Mocha,
        "jasmine" or "jasmine-core" => CodeTestFrameworks.Jasmine,
        "test" => CodeTestFrameworks.Node,
        "cypress" => CodeTestFrameworks.Cypress,
        _ when module.StartsWith("vitest/", StringComparison.Ordinal) => CodeTestFrameworks.Vitest,
        _ when module.StartsWith("cypress/", StringComparison.Ordinal) => CodeTestFrameworks.Cypress,
        _ when module.StartsWith("@playwright/experimental-ct-", StringComparison.Ordinal) => CodeTestFrameworks.Playwright,
        _ => null,
    };

    /// <summary>The framework a package that depends on <paramref name="package"/> has its tests by; null where it is none's.</summary>
    /// <param name="package">A package's name, as a <c>package.json</c> writes it.</param>
    public static string? OfPackage(string package) => package == CodeTestFrameworks.Node || Framework(package) is not { } framework || framework == CodeTestFrameworks.Node ? null : framework;

    /// <summary>
    /// Whether a test or a group made by <paramref name="made"/>, the framework's own word, and written
    /// <paramref name="written"/> - the name it is called by, then each member after it - is marked to run alone:
    /// <c>it.only</c>, <c>describe.serial.only</c>, <c>fit</c>, <c>fdescribe</c>.
    /// </summary>
    /// <param name="made">The framework's word.</param>
    /// <param name="written">The call's name and members, a dot between each.</param>
    public static bool IsOnly(string made, string written) => made is "fit" or "fdescribe" || written.EndsWith(".only", StringComparison.Ordinal) || written.Contains(".only.", StringComparison.Ordinal);

    /// <summary>The framework whose package declares what stands in <paramref name="file"/>, a file of a <c>node_modules</c> with forward separators; null where it is none's.</summary>
    /// <param name="file">The file.</param>
    public static string? Declaring(string file)
    {
        const string Modules = "/node_modules/";

        if (file.LastIndexOf(Modules, StringComparison.Ordinal) is not (var at and >= 0))
        {
            return null;
        }

        var parts = file[(at + Modules.Length)..].Split('/');

        return (parts is [['@', ..] scope, var named, ..] ? $"{scope}/{named}" : parts[0]) switch
        {
            "@types/jest" or "@jest/globals" or "jest" => CodeTestFrameworks.Jest,
            "vitest" or "@vitest/runner" => CodeTestFrameworks.Vitest,
            "@playwright/test" or "playwright" => CodeTestFrameworks.Playwright,
            "@types/mocha" or "mocha" => CodeTestFrameworks.Mocha,
            "@types/jasmine" or "jasmine-core" => CodeTestFrameworks.Jasmine,
            "cypress" => CodeTestFrameworks.Cypress,
            "@types/node" when parts[^1] == "test.d.ts" => CodeTestFrameworks.Node,
            _ => null,
        };
    }

    /// <summary>The frameworks the path <paramref name="path"/> says its tests are of: Cypress's, by its own name or directory.</summary>
    /// <param name="path">The file's path.</param>
    public static IReadOnlyList<string> SignsOf(string path)
        => CodeGraphIds.FileName(path).Contains(".cy.", StringComparison.OrdinalIgnoreCase) || path.Split('/')[..^1].Contains("cypress", StringComparer.Ordinal)
            ? [CodeTestFrameworks.Cypress]
            : [];

    /// <summary>The frameworks that give the name <paramref name="name"/> to a file that imports none, to reach what they do by its members; none where none does.</summary>
    /// <param name="name">The name.</param>
    public static IReadOnlyList<string>? Giving(string name) => Named.GetValueOrDefault(name);

    /// <summary>Whether <paramref name="member"/> is one only Playwright's <c>test</c> has, and so has one built on it.</summary>
    /// <param name="member">A member of a <c>test</c>.</param>
    public static bool IsPlaywrights(string member) => PlaywrightMembers.Contains(member);

    /// <summary>
    /// The files beside the test file named <paramref name="file"/> that the assertion <paramref name="member"/> compares
    /// what it is given with, where each framework keeps them by default: the names each is found by, and what is read of
    /// one that is a directory. None for an assertion whose snapshot is written in the code, or named by it.
    /// </summary>
    /// <param name="member">The assertion's name.</param>
    /// <param name="file">The test file's name.</param>
    public static IReadOnlyList<(string Names, string? Within)> Snapshots(string member, string file)
    {
        bool Holds(string part) => member.Contains(part, StringComparison.Ordinal);

        if (member == "snapshot")
        {
            return [($"{file}.snapshot", null)];
        }

        if (Holds("Screenshot"))
        {
            return [($"{file}-snapshots", "**"), ($"__screenshots__/{file}", "**")];
        }

        if (!Holds("Snapshot") || Holds("Inline") || Holds("FileSnapshot"))
        {
            return [];
        }

        return Holds("ImageSnapshot") ? [("__image_snapshots__", "**")] : [($"__snapshots__/{file}.snap", null), ($"{file}-snapshots", "**")];
    }

    /// <summary>
    /// The frameworks a test or a group made by a call of <paramref name="word"/> may be of, where no import of a framework
    /// gives it. A name nothing gives is a global: of each framework that gives it, or those among them the file shows
    /// signs of - for a group, which no runner lists, none is told. One the file takes from its project's own code, as
    /// fixtures are written, is of each framework the file shows signs of; where it shows none, of those whose tests take
    /// their fixtures as an object's names, where its tests do; else of none that can be told.
    /// </summary>
    /// <param name="word">The name, as a framework gives it.</param>
    /// <param name="own">Whether the file binds or declares the name.</param>
    /// <param name="signs">The frameworks the file shows signs of.</param>
    /// <param name="fixtures">Whether a test of such a name takes its fixtures as an object's names.</param>
    public static IReadOnlyList<string> Frameworks(string word, bool own, IReadOnlySet<string> signs, bool fixtures)
    {
        if (!own)
        {
            var globals = Cases.GetValueOrDefault(word) ?? [];
            return globals.Any(signs.Contains) ? [.. globals.Where(signs.Contains)] : globals;
        }

        if (signs.Count > 0)
        {
            return [.. CodeTestFrameworks.All.Where(signs.Contains)];
        }

        return fixtures ? [CodeTestFrameworks.Vitest, CodeTestFrameworks.Playwright] : [];
    }

    /// <summary>The tags <paramref name="title"/> holds, as Playwright reads them: each <c>@</c> with the text after it, up to white space.</summary>
    /// <param name="title">A test's or a group's title.</param>
    public static IEnumerable<string> TagsIn(string title)
    {
        for (var at = title.IndexOf('@'); at >= 0;)
        {
            var end = at + 1;

            while (end < title.Length && !char.IsWhiteSpace(title[end]))
            {
                end++;
            }

            if (end > at + 1)
            {
                yield return title[at..end];
            }

            at = title.IndexOf('@', end);
        }
    }
}

/// <summary>
/// One test or group a file's code makes, as its call says it: which frameworks it may be of, and so what a runner lists
/// it by, is told once the whole file is read.
/// </summary>
/// <param name="Key">The key of its node.</param>
/// <param name="Around">The key of the node it is made in: a group's or a test's, or none that is listed.</param>
/// <param name="Made">What makes it, as a framework names it.</param>
/// <param name="Title">Its title; none where code makes it.</param>
internal sealed record JsTest(QualifiedName Key, QualifiedName? Around, string Made, string? Title)
{
    /// <summary>The framework an import gives it by; none where no import says one.</summary>
    public string? Framework { get; init; }

    /// <summary>Whether the file binds or declares the name it is made by.</summary>
    public bool Own { get; init; }

    /// <summary>Whether a runner makes several of it: it is given a table, or stands in a loop.</summary>
    public bool Cases { get; init; }

    /// <summary>The tags its options give it.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>Whether it is made in a function its caller calls, and so run in groups the caller's code makes (<see cref="TitledGroup.InCaller"/>).</summary>
    public bool InCaller { get; init; }
}
