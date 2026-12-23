using DssHarness.Core;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>
/// What an action's input takes - its pattern held to the whole value, its items counted between separators - and the one
/// rule every input is given its value by and held to it, before a run's legs are placed and as each leg's runner starts.
/// </summary>
public sealed class ActionInputsTests
{
    /// <summary>
    /// An item is the text between separators with white space trimmed from either end, and one left empty is not counted:
    /// a run of spaces parts as one space does, a doubled, leading or trailing separator adds nothing, a tab parts nothing
    /// a space does not, a value with no separator is one item and an empty or blank one none.
    /// </summary>
    [Theory]
    [InlineData(" ", "a.c b.c c.c", 3)]
    [InlineData(" ", "a.c   b.c", 2)]
    [InlineData(" ", "  a.c b.c  ", 2)]
    [InlineData(" ", "a.c\tb.c", 1)]
    [InlineData(" ", "a.c", 1)]
    [InlineData(",", "a, b,, c,", 3)]
    [InlineData(",", "a b", 1)]
    [InlineData(",", "", 0)]
    [InlineData(",", " , ", 0)]
    [InlineData("\n", "a\nb\n\n", 2)]
    [InlineData(" | ", "a | b|c", 2)]
    public void AnInputsItems_AreTheTrimmedTextBetweenSeparators_EmptyOnesNotCounted(string separator, string value, int items)
        => Assert.Equal(items, new ActionInput("sources", null, false, null) { Separator = separator }.Items(value));

    /// <summary>
    /// A pattern is held to the whole value - a match inside it is no match - as one group, so an alternation is held whole
    /// too, and case and all; a value it takes is refused for nothing.
    /// </summary>
    [Theory]
    [InlineData("[0-9]+", "12", null)]
    [InlineData("[0-9]+", "12a", "is '12a', which its pattern '[0-9]+' does not match")]
    [InlineData("[0-9]+", "a12", "is 'a12', which its pattern '[0-9]+' does not match")]
    [InlineData("a|ab", "ab", null)]
    [InlineData("fast|full", "fastest", "is 'fastest', which its pattern 'fast|full' does not match")]
    [InlineData("[a-z]+", "ABC", "is 'ABC', which its pattern '[a-z]+' does not match")]
    [InlineData("(?i)[a-z]+", "ABC", null)]
    [InlineData("[a-z]*", "", null)]
    [InlineData("[a-z]+", "", "is '', which its pattern '[a-z]+' does not match")]
    public void AnInputsPattern_IsHeldToTheWholeValue(string pattern, string value, string? refusal)
        => Assert.Equal(refusal, new ActionInput("mode", null, false, null) { Pattern = pattern }.Refusal(value));

    /// <summary>
    /// A list's items are held to its bounds, the fewest and the most each alone or together, an empty value holding none;
    /// a count inside them is refused for nothing, and a refusal names the count, the separator and the bound.
    /// </summary>
    [Theory]
    [InlineData(null, 32, "a b c", null)]
    [InlineData(null, 2, "a b c", "holds 3 item(s) parted by ' ', and it takes at most 2")]
    [InlineData(2, null, "a", "holds 1 item(s) parted by ' ', and it takes at least 2")]
    [InlineData(1, null, "  ", "holds 0 item(s) parted by ' ', and it takes at least 1")]
    [InlineData(1, 3, "a  b c", null)]
    [InlineData(1, 3, "a b c d", "holds 4 item(s) parted by ' ', and it takes at most 3")]
    public void AListsItems_AreHeldToItsBounds(int? fewest, int? most, string value, string? refusal)
        => Assert.Equal(refusal, new ActionInput("sources", null, false, null) { Separator = " ", MinItems = fewest, MaxItems = most }.Refusal(value));

    /// <summary>A separator a message cannot show as itself - a line break, a tab - is quoted as its escape.</summary>
    [Fact]
    public void ASeparatorThatIsALineBreak_IsQuotedAsItsEscape()
        => Assert.Equal(
            "holds 3 item(s) parted by '\\r\\n', and it takes at most 2",
            new ActionInput("sources", null, false, null) { Separator = "\r\n", MaxItems = 2 }.Refusal("a\r\nb\r\nc"));

    /// <summary>
    /// An input's value is what --input gave it, else what the runner's .env holds under its name, else its default -
    /// a step's own inputs by the same rule, kept by step - and an input with none of them has no value.
    /// </summary>
    [Fact]
    public void AnInputsValue_IsTheCommandLinesThenTheEnvsThenItsDefault()
    {
        var resolved = ActionInputs.Resolve(
            File(
                [new("typed", "default", false, null), new("read", "default", false, null), new("fallen", "default", false, null), new("none", null, false, null)],
                [new("own", null, false, null)]),
            InputsGiven.Person(Given(("typed", "given"), ("own", "mine"))),
            Given(("typed", "env"), ("read", "env")));

        Assert.Equal(Given(("typed", "given"), ("read", "env"), ("fallen", "default")), resolved.Action);
        Assert.Equal(Given(("own", "mine")), Assert.Single(resolved.Steps, step => step.Key == "build").Value);
        Assert.Empty(resolved.Missing);
        Assert.Empty(resolved.Refused);
    }

    /// <summary>
    /// A required input with no value is missing - named with its step where it is a step's own - and each value its input
    /// refuses is said with where it came from: the command line, the runner's .env or the default.
    /// </summary>
    [Fact]
    public void ARequiredInputWithNoValue_IsMissing_AndAValueItsInputRefuses_IsSaidWithWhereItCameFrom()
    {
        var digits = new ActionInput("typed", "1", false, null) { Pattern = "[0-9]+" };

        var resolved = ActionInputs.Resolve(
            File(
                [new("root", null, true, null), digits, digits with { Name = "read" }, digits with { Name = "fallen", Default = "x" }],
                [new("size", null, true, null)]),
            InputsGiven.Person(Given(("typed", "one"))),
            Given(("read", "two")));

        Assert.Equal(["root", "size (step 'build')"], resolved.Missing);
        Assert.Equal(
            [
                "input 'typed', given with --input, is 'one', which its pattern '[0-9]+' does not match",
                "input 'read', from the runner's .env, is 'two', which its pattern '[0-9]+' does not match",
                "input 'fallen', its default, is 'x', which its pattern '[0-9]+' does not match",
            ],
            resolved.Refused);
    }

    /// <summary>
    /// For steps another machine runs, whose .env is its own, only what --input gave is resolved and held to its input -
    /// it reaches every machine alike - and an input given nothing is that machine's to resolve: never missing here,
    /// never given this machine's value or its default.
    /// </summary>
    [Fact]
    public void ForAnotherMachine_OnlyWhatTheCommandLineGaveIsResolvedAndHeld()
    {
        var resolved = ActionInputs.Resolve(
            File([new("root", null, true, null), new("size", "big", false, null) { Pattern = "[0-9]+" }, new("mode", null, false, null) { Pattern = "fast|full" }], []),
            InputsGiven.Person(Given(("mode", "slow"))),
            values: null);

        Assert.Equal(Given(("mode", "slow")), resolved.Action);
        Assert.Empty(resolved.Missing);
        Assert.Equal(["input 'mode', given with --input, is 'slow', which its pattern 'fast|full' does not match"], resolved.Refused);
    }

    /// <summary>
    /// What an agent's call gives is held to more than what a person gives, by the one rule: never a value over one the
    /// runner's .env supplies, nor one for an input named as one of its secrets - matched whatever the case - nor one for an
    /// input that declares no kind, whatever pattern it declares (a pattern of '.+' let any value through once); each refused
    /// naming the input, its step and who gave it, and a value of its input's kind taken. The same values a person gives
    /// are each taken, as they always were.
    /// </summary>
    [Fact]
    public void AnAgentsValues_NeverStandInForTheRunnersOwn_NorGoToAnInputOfNoKind()
    {
        var file = File(
            [
                new("endpoint", null, false, null) { Kind = InputKind.Name },
                new("target", null, false, null) { Pattern = ".+" },
                new("size", null, false, null) { Kind = InputKind.Integer },
            ],
            [new("api_token", null, false, null) { Kind = InputKind.Name }]);
        var given = Given(("endpoint", "elsewhere"), ("target", "all;id"), ("size", "3"), ("api_token", "typed"));
        var values = Given(("endpoint", "here"));

        var agent = ActionInputs.Resolve(file, ActionKit.ByAnAgent(given), values, ["API_TOKEN"]);

        Assert.Equal(
            [
                "input 'endpoint', given by an agent's call, is one the runner's .env supplies, which an agent's call never overrides: leave it out of the call",
                "input 'target', given by an agent's call, declares no kind, and an agent's call gives a value only to an input that declares one: leave it out of the call",
                "input 'api_token' of step 'build', given by an agent's call, is named as one of the runner's secrets, which an agent's call never gives a value in place of: leave it out of the call",
            ],
            agent.Refused);
        Assert.Equal(Given(("size", "3")), agent.Action);

        var person = ActionInputs.Resolve(file, InputsGiven.Person(given), values, ["API_TOKEN"]);

        Assert.Empty(person.Refused);
        Assert.Equal(Given(("endpoint", "elsewhere"), ("target", "all;id"), ("size", "3")), person.Action);
    }

    /// <summary>
    /// A list's value is written of items each one word - its items joined by one space, which are parted back as they were
    /// - and of no other: an item empty, or holding white space, is answered as the first that is not one word, and no value
    /// is written. Red where the writing leaves its item rule to its callers (ActionInput.ListValue).
    /// </summary>
    [Fact]
    public void AListsValue_IsWrittenOnlyOfItemsEachOneWord_AndPartedBackAsTheyWere()
    {
        string? notOneWord;

        Assert.Equal(("a b", (string?)null), (ActionInput.ListValue(["a", "b"], out notOneWord), notOneWord));
        Assert.Equal(["a", "b"], ActionInput.ListItems(ActionInput.ListValue(["a", "b"], out _)!));
        Assert.Equal((string.Empty, (string?)null), (ActionInput.ListValue([], out notOneWord), notOneWord));
        Assert.Equal(((string?)null, "a b"), (ActionInput.ListValue(["x", "a b", "c d"], out notOneWord), notOneWord));
        Assert.Equal(((string?)null, string.Empty), (ActionInput.ListValue([string.Empty, "x"], out notOneWord), notOneWord));
        Assert.Equal(((string?)null, "x\ty"), (ActionInput.ListValue(["x\ty"], out notOneWord), notOneWord));
    }

    /// <summary>
    /// Which of a run step's values an agent produced is read once as the step's values are made, and which inputs the
    /// runner's secrets name once per resolving, whatever the number of inputs: the work grows as the step's inputs do,
    /// every one of them agent-made and each named a secret's. Red where each input asks the lists again (InputsGiven's set,
    /// ActionInputs.Resolve's).
    /// </summary>
    [Fact]
    public void WhoGaveEachOfARunStepsValues_IsReadInWorkLinearInItsInputs()
    {
        LinearWork.Holds(
            size =>
            {
                var names = Enumerable.Range(0, size).Select(index => $"in{index:D5}").ToList();
                var file = File([.. names.Select(name => new ActionInput(name, null, false, null) { Kind = InputKind.Integer })], []);
                var given = names.ToDictionary(name => name, _ => "3", StringComparer.Ordinal);
                IReadOnlyList<string> made = Work.Looked(names);
                IReadOnlyList<string> secrets = Work.Looked(names.Select(name => name.ToUpperInvariant()).ToList());

                return () => Assert.Equal(size, ActionInputs.Resolve(file, InputsGiven.Step(given, made, ActionKit.Anywhere), Given(), secrets).Refused.Count);
            },
            200);
    }

    /// <summary>
    /// A workflow's run step gives its inputs as its templates read them: each value read from what an agent produced is
    /// held as an agent's call's is - never over the runner's .env, never for an input named as one of its secrets, only to
    /// an input that declares a kind - each refusal naming the step's way and what to change there; a value the step read
    /// from the person's own configuration alone is taken as a person's, an input of no kind and one over the .env alike.
    /// </summary>
    [Fact]
    public void ARunStepsValues_AreHeldAsAnAgentsWhereAnAgentProducedThem_AndAsAPersonsElsewhere()
    {
        var file = File(
            [
                new("endpoint", null, false, null) { Kind = InputKind.Name },
                new("target", null, false, null) { Pattern = ".+" },
                new("size", null, false, null) { Kind = InputKind.Integer },
            ],
            [new("api_token", null, false, null) { Kind = InputKind.Name }]);
        var given = Given(("endpoint", "elsewhere"), ("target", "all;id"), ("size", "3"), ("api_token", "typed"));
        var values = Given(("endpoint", "here"));

        var made = ActionInputs.Resolve(file, InputsGiven.Step(given, ["endpoint", "target", "size", "api_token"], ActionKit.Anywhere), values, ["API_TOKEN"]);

        Assert.Equal(
            [
                "input 'endpoint', read by the run step's inputs from what an agent produced, is one the runner's .env supplies, which a value an agent produced never overrides: give it none in the step's inputs",
                "input 'target', read by the run step's inputs from what an agent produced, declares no kind, and a value an agent produced reaches only an input that declares one: declare its kind, or give it none in the step's inputs",
                "input 'api_token' of step 'build', read by the run step's inputs from what an agent produced, is named as one of the runner's secrets, which a value an agent produced never gives a value in place of: give it none in the step's inputs",
            ],
            made.Refused);
        Assert.Equal(Given(("size", "3")), made.Action);

        var configured = ActionInputs.Resolve(file, InputsGiven.Step(given, [], ActionKit.Anywhere), values, ["API_TOKEN"]);

        Assert.Empty(configured.Refused);
        Assert.Equal(Given(("endpoint", "elsewhere"), ("target", "all;id"), ("size", "3")), configured.Action);

        // A value the step read from its configuration is said as the step's: where its kind refuses it, that is its way.
        Assert.Equal(
            ["input 'size', given by the run step's inputs, is '3x', which is no whole number written in decimal digits alone, with no sign"],
            ActionInputs.Resolve(file, InputsGiven.Step(Given(("size", "3x")), [], ActionKit.Anywhere), values).Refused);
    }

    /// <summary>
    /// Who gave a run's values says which of them an agent produced, made only by its factories: none of a person's, every
    /// one of an agent's call's, and of a run step's those it read from what an agent produced that it gave a value - a name
    /// given none is no agent's value, so none is held for it. The same giver gives values in place of its own as it gave
    /// them, and a runner a run check starts nothing at all; each value is said as its giver gave it. Red where a run step's
    /// names are kept outside what it gave (InputsGiven's constructor).
    /// </summary>
    [Fact]
    public void WhoGaveARunsValues_SaysWhichAnAgentProduced_OnlyOfWhatItGave()
    {
        var values = Given(("size", "3"), ("root", "src"));
        var step = InputsGiven.Step(values, ["depth", "size"], ActionKit.Anywhere);

        Assert.Equal(
            ["Person: 2 given, none an agent's", "Agent: 2 given, size, root an agent's", "Step: 2 given, size an agent's"],
            new[] { InputsGiven.Person(values), ActionKit.ByAnAgent(values), step }.Select(Said));
        Assert.Equal(
            ("read by the run step's inputs from what an agent produced", "given by the run step's inputs"),
            (step.Said("size"), step.Said("root")));
        Assert.Equal(
            ["Step: 2 given, size an agent's", "Step: 0 given, none an agent's", "Person: 0 given, none an agent's"],
            new[] { step.With(Given(("size", "4"), ("root", "src"))), step.GivingNothing(), InputsGiven.None }.Select(Said));
        Assert.Equal("4", step.With(Given(("size", "4"), ("root", "src"))).Values["size"]);

        static string Said(InputsGiven given)
            => $"{given.By}: {given.Values.Count} given, {(given.AgentMade.Count == 0 ? "none" : string.Join(", ", given.AgentMade))} an agent's";
    }

    /// <summary>
    /// Where an agent's value stands is the action file's to say, as it is read, and what it is its kind's: an agent's
    /// choice - one of the values the file declares, its author's own words - is taken wherever the file places it, a line
    /// handing it to a shell among those places, one of the values beginning with '-' among them. Resolving reads no line
    /// again for an agent's value.
    /// </summary>
    [Fact]
    public void AnAgentsChoice_IsTakenWhereverTheFilePlacesIt_NoLineReadAgainForIt()
    {
        var file = ActionKit.Parse(
            "compile.yml",
            "inputs:\n  mode:\n    kind: choice\n    values: ['--fast', full]\nsteps:\n  - name: build\n    run: [[sh, -c, 'make {mode}']]\n");

        var agent = ActionInputs.Resolve(file, ActionKit.ByAnAgent(Given(("mode", "--fast"))), Given());

        Assert.Empty(agent.Refused);
        Assert.Equal(Given(("mode", "--fast")), agent.Action);
    }

    /// <summary>
    /// Each kind holds every giver's value to its form, by its one owner (ActionInput.Refusal): a choice to its values,
    /// exactly; an integer to digits alone, with no sign and no leading zero; a boolean to true or false; a name to ASCII
    /// letters, digits, '.', '_' and '-', begun by a letter, a digit or '_', with no '..', no trailing '.' and no Windows
    /// device's name; a path to names parted by one '/' each, relative; a commit to its id or its start, 4 to 64 lowercase
    /// hex digits. No
    /// kind but a choice takes a character a shell or a program reads specially, white space, or a leading '-'.
    /// </summary>
    [Theory]
    [InlineData(InputKind.Choice, "full", null)]
    [InlineData(InputKind.Choice, "Full", "is 'Full', which is none of its values: 'fast', 'full'")]
    [InlineData(InputKind.Integer, "0", null)]
    [InlineData(InputKind.Integer, "120", null)]
    [InlineData(InputKind.Integer, "-1", "is '-1', which is no whole number written in decimal digits alone, with no sign")]
    [InlineData(InputKind.Integer, "+1", "is '+1', which is no whole number written in decimal digits alone, with no sign")]
    [InlineData(InputKind.Integer, "012", "is '012', which begins with 0, which a whole number is written without")]
    [InlineData(InputKind.Integer, "", "is '', which is no whole number written in decimal digits alone, with no sign")]
    [InlineData(InputKind.Boolean, "true", null)]
    [InlineData(InputKind.Boolean, "True", "is 'True', which is neither true nor false")]
    [InlineData(InputKind.Name, "net8.0-x_64", null)]
    [InlineData(InputKind.Name, "_cache", null)]
    [InlineData(InputKind.Name, "-rf", "is '-rf', which begins with '-', which its program would read as an option")]
    [InlineData(InputKind.Name, ".git", "is '.git', which begins with '.': a name begins with a letter, a digit or '_'")]
    [InlineData(InputKind.Name, "a..b", "is 'a..b', which holds '..'")]
    [InlineData(InputKind.Name, "build.", "is 'build.', which ends with '.', which Windows drops from a name")]
    [InlineData(InputKind.Name, "con.txt", "is 'con.txt', which is named 'con', which Windows reaches as its device of that name in every directory")]
    [InlineData(InputKind.Name, "all;id", "is 'all;id', which holds ';': a name holds only ASCII letters, digits, '.', '_' and '-'")]
    [InlineData(InputKind.Name, "a b", "is 'a b', which holds the character U+0020: a name holds only ASCII letters, digits, '.', '_' and '-'")]
    [InlineData(InputKind.Name, "@opts", "is '@opts', which holds '@': a name holds only ASCII letters, digits, '.', '_' and '-'")]
    [InlineData(InputKind.Name, "café", "is 'café', which holds 'é': a name holds only ASCII letters, digits, '.', '_' and '-'")]
    [InlineData(InputKind.Name, "", "is '', which is empty")]
    [InlineData(InputKind.Path, "corpus/small/a.json", null)]
    [InlineData(InputKind.Path, "/etc/passwd", "is '/etc/passwd', which begins with '/': a path is relative to the root of the tree its step runs in")]
    [InlineData(InputKind.Path, "corpus/../../x", "is 'corpus/../../x', which holds the segment '..', which begins with '.': a name begins with a letter, a digit or '_'")]
    [InlineData(InputKind.Path, "corpus//a", "is 'corpus//a', which holds an empty segment: its names are parted by one '/' each, with none at its end")]
    [InlineData(InputKind.Path, "corpus/", "is 'corpus/', which holds an empty segment: its names are parted by one '/' each, with none at its end")]
    [InlineData(InputKind.Path, "corpus\\a", "is 'corpus\\a', which holds the segment 'corpus\\a', which holds '\\': a name holds only ASCII letters, digits, '.', '_' and '-'")]
    [InlineData(InputKind.Path, "c:/x", "is 'c:/x', which holds the segment 'c:', which holds ':': a name holds only ASCII letters, digits, '.', '_' and '-'")]
    [InlineData(InputKind.Commit, "0123456789abcdef0123456789abcdef01234567", null)]
    [InlineData(InputKind.Commit, "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", null)]
    [InlineData(InputKind.Commit, "0123", null)]
    [InlineData(InputKind.Commit, "0123456", null)]
    [InlineData(InputKind.Commit, "0123456789ABCDEF0123456789abcdef01234567", "is '0123456789ABCDEF0123456789abcdef01234567', which is no commit's id or the start of one: it holds 'A', which is no hex digit 0-9 or a-f")]
    [InlineData(InputKind.Commit, "012", "is '012', which is no commit's id or the start of one: it is 3 digit(s) long, where an id or its start is 4 to 64")]
    [InlineData(InputKind.Commit, "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0", "is '0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0', which is no commit's id or the start of one: it is 65 digit(s) long, where an id or its start is 4 to 64")]
    [InlineData(InputKind.Commit, "HEAD~1", "is 'HEAD~1', which is no commit's id or the start of one: it holds 'H', which is no hex digit 0-9 or a-f")]
    public void EachKind_HoldsAValueToItsForm(InputKind kind, string value, string? refusal)
        => Assert.Equal(refusal, new ActionInput("x", null, false, null) { Kind = kind, Values = ["fast", "full"] }.Refusal(value));

    /// <summary>
    /// An integer's bounds hold it exactly however many digits it has - by the one order of two numbers - and a list
    /// holds each of its items to its item kind and counts them parted by white space, its first item out of its kind named.
    /// </summary>
    [Theory]
    [InlineData("10", null)]
    [InlineData("9", "is '9', which is below its minimum, 10")]
    [InlineData("99999999999999999999999999999999999999", null)]
    [InlineData("100000000000000000000000000000000000000", "is '100000000000000000000000000000000000000', which is above its maximum, 99999999999999999999999999999999999999")]
    public void AnIntegersBounds_HoldItExactly_HoweverLong(string value, string? refusal)
        => Assert.Equal(refusal, new ActionInput("x", null, false, null) { Kind = InputKind.Integer, Minimum = "10", Maximum = "99999999999999999999999999999999999999" }.Refusal(value));

    /// <summary>
    /// An integer's value is held to its bounds by the one order of two numbers a tool's schema holds an agent's call by
    /// (JsonSchemaSubset.CompareNumbers), never by an order of its own: exact at any size, in work linear in the digits, a
    /// step each counted. Red where the input orders two numbers by a comparison of its own, which counts no step.
    /// </summary>
    [Fact]
    public void AnIntegersBounds_AreHeldByTheOneOrderOfTwoNumbers_InWorkLinearInItsDigits()
        => LinearWork.Holds(
            size =>
            {
                var most = "1" + new string('0', size);
                var past = "1" + new string('0', size - 1) + "1";
                var input = new ActionInput("x", null, false, null) { Kind = InputKind.Integer, Minimum = "1", Maximum = most };

                return () => Assert.Equal($"is '{past}', which is above its maximum, {most}", input.Refusal(past));
            },
            1000,
            "an integer of a size held to its bounds");

    /// <summary>A list's items are each held to its item kind and counted parted by any white space.</summary>
    [Theory]
    [InlineData("a.c  b.c\tc.c", null)]
    [InlineData("a.c ../x c.c", "holds the item '../x', which holds the segment '..', which begins with '.': a name begins with a letter, a digit or '_'")]
    [InlineData("a.c", "holds 1 item(s) parted by white space, and it takes at least 2")]
    [InlineData("a b c d", "holds 4 item(s) parted by white space, and it takes at most 3")]
    public void AListsItems_AreEachOfItsItemKind_AndCountedPartedByWhiteSpace(string value, string? refusal)
        => Assert.Equal(refusal, new ActionInput("sources", null, false, null) { Kind = InputKind.List, ItemKind = InputKind.Path, MinItems = 2, MaxItems = 3 }.Refusal(value));

    /// <summary>
    /// A run line's word that names a kinded input alone is filled with the words its kind gives the value: a boolean's
    /// word for true or for false, none where that word is empty; a path's whole absolute path in the tree; a list's items
    /// each a word of its own, a path's absolute; and every other kind - and an input of none - its text.
    /// </summary>
    [Fact]
    public void AKindedValue_FillsTheWordsItsKindGivesIt()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "tree"));
        var flag = new ActionInput("verbose", null, false, null) { Kind = InputKind.Boolean, WhenTrue = "--verbose", WhenFalse = string.Empty };

        Assert.Equal(["--verbose"], flag.Words("true", root));
        Assert.Empty(flag.Words("false", root)!);
        Assert.Equal(["false"], new ActionInput("on", null, false, null) { Kind = InputKind.Boolean }.Words("false", root));
        Assert.Equal([Path.Combine(root, "corpus", "a.json")], new ActionInput("p", null, false, null) { Kind = InputKind.Path }.Words("corpus/a.json", root));
        Assert.Equal(
            [Path.Combine(root, "a.c"), Path.Combine(root, "src", "b.c")],
            new ActionInput("sources", null, false, null) { Kind = InputKind.List, ItemKind = InputKind.Path }.Words("a.c  src/b.c", root));
        Assert.Equal(["fast", "full"], new ActionInput("modes", null, false, null) { Kind = InputKind.List, ItemKind = InputKind.Name }.Words("fast full", root));
        Assert.Null(new ActionInput("n", null, false, null) { Kind = InputKind.Name }.Words("x", root));
        Assert.Null(new ActionInput("t", null, false, null).Words("x", root));
    }

    /// <summary>
    /// A path an agent's call gives is asked of the agent's own policy as its input declares it - read, or written - each
    /// item of a list of paths alike, the first the policy refuses named with why; a path its kind refuses is never asked,
    /// a person's value never, and with nothing to ask nothing is refused. A run step's value an agent produced is asked as
    /// a call's is, refused in the step's words, and the step's own value beside it never asked.
    /// </summary>
    [Fact]
    public void AnAgentsPath_IsAskedOfItsPolicy_AsItsInputDeclaresIt()
    {
        var file = File(
            [
                new("report", null, false, null) { Kind = InputKind.Path, Access = PathAccess.Write },
                new("sources", null, false, null) { Kind = InputKind.List, ItemKind = InputKind.Path },
            ],
            []);
        var asked = new List<(string, PathAccess)>();

        string? Places(string path, PathAccess access)
        {
            asked.Add((path, access));
            return path.StartsWith("keep/", StringComparison.Ordinal) || (path == "src/a.c" && access == PathAccess.Write) ? "the policy keeps it" : null;
        }

        var given = Given(("report", "out/report.json"), ("sources", "src/a.c keep/x.yml"));
        var agent = ActionInputs.Resolve(file, InputsGiven.Agent(given, Places), Given());

        Assert.Equal(["input 'sources', given by an agent's call, names 'keep/x.yml', which the agent may not read: the policy keeps it"], agent.Refused);
        Assert.Equal([("out/report.json", PathAccess.Write), ("src/a.c", PathAccess.Read), ("keep/x.yml", PathAccess.Read)], asked);

        asked.Clear();

        Assert.Equal(
            ["input 'report', given by an agent's call, is '../x', which holds the segment '..', which begins with '.': a name begins with a letter, a digit or '_'"],
            ActionInputs.Resolve(file, InputsGiven.Agent(Given(("report", "../x")), Places), Given()).Refused);
        Assert.Empty(ActionInputs.Resolve(file, InputsGiven.Person(given), Given()).Refused);
        Assert.Empty(asked);

        var step = ActionInputs.Resolve(file, InputsGiven.Step(given, ["sources"], Places), Given());

        Assert.Equal(
            ["input 'sources', read by the run step's inputs from what an agent produced, names 'keep/x.yml', which the agent may not read: the policy keeps it"],
            step.Refused);
        Assert.Equal([("src/a.c", PathAccess.Read), ("keep/x.yml", PathAccess.Read)], asked);
    }

    /// <summary>
    /// What an agent's call gave is judged and carried as it was given, whatever the giver's dictionary holds after: the
    /// values are copied as the giver is made, each an agent's by who gave it. Red where the values kept are the caller's
    /// own dictionary (InputsGiven's copy).
    /// </summary>
    [Fact]
    public void AnAgentsValues_AreJudgedAsGiven_WhateverItsDictionaryHoldsAfter()
    {
        var file = File([new("report", null, false, null) { Kind = InputKind.Path, Access = PathAccess.Write }], []);
        var source = Given(("report", "out/report.json"));
        var agent = InputsGiven.Agent(source, (path, _) => path.StartsWith("keep/", StringComparison.Ordinal) ? "the policy keeps it" : null);

        source["report"] = "keep/report.json";
        source["late"] = "keep/late.json";

        Assert.Equal([("report", "out/report.json")], agent.Values.Select(pair => (pair.Key, pair.Value)));
        Assert.Equal(["report"], agent.AgentMade);
        Assert.Empty(ActionInputs.Resolve(file, agent, Given()).Refused);
    }

    /// <summary>
    /// Every missing input and every refused value is refused in one usage error, the missing first, with where a value
    /// could have come from - as its giver gives one: a person with --input, an agent's call in its run_runner call's
    /// inputs - and a secret a quoted value holds masked; with none, nothing is refused.
    /// </summary>
    [Fact]
    public void MissingAndRefusedInputs_AreRefusedTogether_AsAUsageError()
    {
        ActionInputs.Require("compile.yml", "/repo/.harness-config/runner/.env", [], [], text => text, InputsGiven.None);

        var refusal = Assert.Throws<HarnessException>(() => ActionInputs.Require(
            "compile.yml",
            "/repo/.harness-config/runner/.env",
            ["root", "size (step 'build')"],
            ["input 'token', given with --input, is 'hunter2', which its pattern '[0-9]+' does not match", "input 'sources', given with --input, holds 3 item(s) parted by ' ', and it takes at most 2"],
            text => text.Replace("hunter2", "***", StringComparison.Ordinal),
            InputsGiven.None));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Equal(
            "'compile.yml' requires input(s) root, size (step 'build'), and none was given with --input, found in "
                + "/repo/.harness-config/runner/.env or declared as a default, so its steps would run with nothing where a value "
                + "belongs. 'compile.yml' declares what its inputs take, and this run's are not that: input 'token', given with "
                + "--input, is '***', which its pattern '[0-9]+' does not match; input 'sources', given with --input, holds 3 "
                + "item(s) parted by ' ', and it takes at most 2. Nothing was run.",
            refusal.Message);

        // An agent's call never types --input: it is told how it gives one.
        var agents = Assert.Throws<HarnessException>(() => ActionInputs.Require(
            "compile.yml",
            "/repo/.harness-config/runner/.env",
            ["root"],
            [],
            text => text,
            ActionKit.ByAnAgent(Given())));

        Assert.Equal(
            "'compile.yml' requires input(s) root, and none was given in the run_runner call's inputs, found in "
                + "/repo/.harness-config/runner/.env or declared as a default, so its steps would run with nothing where a value "
                + "belongs. Nothing was run.",
            agents.Message);
    }

    /// <summary>An action whose inputs are <paramref name="inputs"/>, with one step, 'build', declaring <paramref name="own"/>.</summary>
    private static ActionFile File(IReadOnlyList<ActionInput> inputs, IReadOnlyList<ActionInput> own)
    {
        var file = ActionKit.Parse("compile.yml", "steps:\n  - name: build\n    run: [[cmake, --build, build]]\n");

        return file with { Inputs = inputs, Steps = [file.Steps[0] with { Inputs = own }] };
    }

    private static Dictionary<string, string> Given(params (string Name, string Value)[] pairs)
        => pairs.ToDictionary(pair => pair.Name, pair => pair.Value, StringComparer.Ordinal);
}
