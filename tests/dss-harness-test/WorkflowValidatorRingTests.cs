using DssHarness.Core;
using DssHarness.Core.Orchestration.Flow;
using static DssHarness.Tests.WorkflowValidatorTests;

namespace DssHarness.Tests;

/// <summary>
/// Uses in a loop that are each given what another held the iteration before: what any of them takes from elsewhere reaches each
/// of them, whichever the check comes to first - for what a read yields, for whether it reads the record of affected tests, and for
/// where in a value the record's units sit (<see cref="DssHarness.Core.Walks.JoinedRing{TSelf, TAsked}"/>).
/// </summary>
public sealed class WorkflowValidatorRingTests
{
    /// <summary>A used workflow that declares what it is given.</summary>
    private const string Part = """
        name: part
        inputs:
          - name: given
            kind: value
        outputs:
          - name: told
            from: input.given
        steps:
          - name: chore
            type: orient
        """;

    /// <summary>What a refusal says after it names what a key that decides what runs reads of the record.</summary>
    private const string Unknown = ", which holds no leg an item ran whole and, while the run's record holds units a run a release from 0.6.21 to 0.7.2 began kept without saying who gave each, says which tests they select is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known";

    /// <summary>
    /// Two uses each given what the other held the iteration before, the one with a boolean beside and the other a text, hold
    /// either: a forEach over one is refused in the same words whether nothing read them before, or either was read first. Red where
    /// what is asked first is typed by what was known of the other then.
    /// </summary>
    /// <param name="early">The when of the step before them both.</param>
    [Theory]
    [InlineData("orient.hasLegs")]
    [InlineData("!empty(previous.first.told)")]
    [InlineData("!empty(previous.second.told)")]
    public void WhatTwoUsesOfALoopYield_IsWhatEitherTakesFromElsewhere_WhicheverIsReadFirst(string early)
        => Assert.Equal(
            ["'items.rounds.after.forEach' yields a text or a boolean, where a list is read: the group runs its steps once for each of its items"],
            Validated(Loop(early, ("first", "previous.second.told ?? empty(orient.dirtyPaths)"), ("second", "first.told ?? 'x'"))));

    /// <summary>
    /// What a use holds that is given its own output, or else something from elsewhere - a step's output, an input of the run, a
    /// text, the item of the group around it - is that something at every iteration: a list is run over, and anything else is refused
    /// by what it is. Red where what goes back round is typed as nothing known, and so may be a list.
    /// </summary>
    /// <param name="given">What it is given where the iteration before held nothing.</param>
    /// <param name="said">What a refusal says it is; none where it is a list.</param>
    [Theory]
    [InlineData("orient.dirtyPaths", null)]
    [InlineData("orient.hasLegs", "a boolean")]
    [InlineData("input.request", "a text")]
    [InlineData("item", "a text")]
    [InlineData("'x'", "a text")]
    public void WhatAUseOfALoopIsGivenBack_IsWhatItWasGivenFirst(string given, string? said)
        => Assert.Equal(
            said is null ? [] : [$"'items.rounds.after.forEach' yields {said}, where a list is read: the group runs its steps once for each of its items"],
            Validated(Loop("orient.hasLegs", ("part", $"previous.part.told ?? {given}"))));

    /// <summary>
    /// Uses that are given nothing but what one another held may hold anything: none of what reads them is refused for a kind
    /// nothing says. Red where what nothing is known of is typed as no kind at all.
    /// </summary>
    [Fact]
    public void UsesGivenNothingButOneAnothersOutput_MayHoldAnything()
        => Assert.Empty(Validated(Loop("!empty(previous.first.told.a.b)", ("first", "previous.second.told"), ("second", "first.told"))));

    /// <summary>
    /// A use given a member of what the other holds, the other given back what the first held the iteration before or an object
    /// whose member is a text, holds a text alone: a forEach over it is refused for that, whether nothing read them before or either
    /// was read first. Red where the member is walked from a use still open as from one of no kind, so the walk stops and may be
    /// anything.
    /// </summary>
    /// <param name="early">The when of the step before them both.</param>
    [Theory]
    [InlineData("orient.hasLegs")]
    [InlineData("!empty(previous.first.told)")]
    [InlineData("!empty(previous.second.told)")]
    public void AMemberReadInALoopsRing_IsWhatTheRingHoldsThere_WhicheverIsReadFirst(string early)
        => Assert.Equal(
            ["'items.rounds.after.forEach' yields a text, where a list is read: the group runs its steps once for each of its items"],
            Validated(Loop(early, ("first", "previous.second.told ?? orient.tests[0]"), ("second", "first.told.name"))));

    /// <summary>
    /// Two uses each given the union of what the other holds with a list of their own - texts for the one, objects for the other -
    /// hold lists of either: an item of either is an object or a text, whichever of them was read first. Red where a union drops a
    /// use still open as a list of nothing, so each holds its own items alone.
    /// </summary>
    /// <param name="early">The when of the step before them both, which reads an item of one.</param>
    [Theory]
    [InlineData("previous.first.told[0]")]
    [InlineData("previous.second.told[0]")]
    public void AUnionInALoopsRing_HoldsWhatEitherTakesFromElsewhere_WhicheverIsReadFirst(string early)
        => Assert.Equal(
            ["'items.rounds.early.when' yields an object or a text, where a boolean is read: nothing is read as true or as false but true and false"],
            Validated(Loop(early, ("first", "union(previous.second.told, orient.dirtyPaths)"), ("second", "union(first.told, orient.tests)"))));

    /// <summary>
    /// A forEach over a use given the union of what another holds, which is given back the first's with the tests' objects, runs over
    /// those objects among its texts: a member of its item that the objects hold is read, whether nothing read the uses before or
    /// either was read first. Red where a union drops a use still open, so the item is a text alone and its member refused.
    /// </summary>
    /// <param name="early">The when of the step before them both.</param>
    [Theory]
    [InlineData("orient.hasLegs")]
    [InlineData("!empty(previous.first.told)")]
    [InlineData("!empty(previous.second.told)")]
    public void AMemberOfAnItemAUnionInALoopsRingHolds_IsRead_WhicheverIsReadFirst(string early)
        => Assert.Empty(Validated(Loop(early, "item.name == 'x'", [("first", "union(previous.second.told, orient.tests)"), ("second", "union(first.told, orient.dirtyPaths)")])));

    /// <summary>
    /// Where two uses of a loop hold the record as a whole and as one unit of it, each holds both, and an expression that decides what
    /// runs and reads either is refused in the same words, whichever was read first and whichever is written first. Red where the one
    /// asked first is found to hold its own alone.
    /// </summary>
    /// <param name="early">The when of the step before them both.</param>
    /// <param name="swapped">Whether the use given the record's one unit, rather than the one given it whole, runs and is written first, so the check asks it first.</param>
    [Theory]
    [InlineData("orient.hasLegs", false)]
    [InlineData("empty(previous.first.told)", false)]
    [InlineData("empty(previous.second.told)", false)]
    [InlineData("orient.hasLegs", true)]
    [InlineData("empty(previous.first.told)", true)]
    [InlineData("empty(previous.second.told)", true)]
    public void WhatTwoUsesOfALoopHoldOfTheAffectedTests_IsWhatEitherDoes_WhicheverIsReadFirst(string early, bool swapped)
    {
        var definition = swapped
            ? Loop(early, ("second", "previous.first.told ?? run.affectedTests[0]"), ("first", "second.told ?? run.affectedTests"))
            : Loop(early, ("first", "previous.second.told ?? run.affectedTests"), ("second", "first.told ?? run.affectedTests[0]"));
        var read = early.Contains("previous", StringComparison.Ordinal)
            ? new[] { $"'items.rounds.early.when' reads run.affectedTests through the output 'told' the use 'items.rounds.{(early.Contains("first", StringComparison.Ordinal) ? "first" : "second")}' declares from it{Unknown}" }
            : [];

        Assert.Equal([.. read, $"'items.rounds.after.forEach' reads run.affectedTests through the output 'told' the use 'items.rounds.{(swapped ? "first" : "second")}' declares from it{Unknown}"], Validated(definition));

        foreach (var use in new[] { "first", "second" })
        {
            var kept = WorkflowValidator.AffectedKept(definition, definition.PlaceOf($"items.rounds.{use}"));

            Assert.True(kept.Inputs!.Member("given")!.Unit);
            Assert.True(kept.Inputs!.Member("given")!.Items!.Unit);
            Assert.True(kept.Outputs!.Member("told")!.Unit);
            Assert.True(kept.Outputs!.Member("told")!.Items!.Unit);
        }
    }

    /// <summary>
    /// A use given its whole output of the iteration before holds the record under its own output, and under that one's, at any step
    /// down; one given a member of what it held so finds it there. Red where what holds itself is taken to hold the record once.
    /// </summary>
    [Fact]
    public void AUseGivenItsWholeOutputBack_HoldsTheAffectedTestsAtEveryStepDown()
    {
        var definition = Loop("orient.hasLegs", ("part", "previous.part ?? run.affectedTests"), ("deep", "previous.part.told.told.told"));
        var down = WorkflowValidator.AffectedKept(definition, definition.PlaceOf("items.rounds.part")).Outputs!;

        for (var step = 0; step < 100; step++)
        {
            Assert.False(down.Unit);
            Assert.Null(down.Member("outcome"));
            down = down.Member("told")!;
            Assert.True(down.Items!.Unit);
        }

        Assert.True(WorkflowValidator.AffectedKept(definition, definition.PlaceOf("items.rounds.deep")).Outputs!.Member("told")!.Items!.Unit);
    }

    /// <summary>
    /// Three outputs of one use, each given back of the next, with what another use declares beside the one, the record beside the
    /// second, and a third use's output beside the last, hold what all three do, whichever of its inputs and outputs the used
    /// workflow declares first. Red where a key read before the one that turned is not told all it came to.
    /// </summary>
    /// <param name="turn">How many places the used workflow's inputs and outputs are turned round from a, b, c.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ThreeOutputsOfAUseGivenBackRound_EachHoldWhatAllDo(int turn)
    {
        string[] names = [.. new[] { "a", "b", "c" }.Skip(turn), .. new[] { "a", "b", "c" }.Take(turn)];
        var definition = Resolved(
            """
            name: default
            steps:
              - name: sub
                use: ./sub/sub.yml
              - name: other
                use: ./other/other.yml
              - name: rounds
                repeat:
                  until: "part.outcome == 'done'"
                  maxIterations: 2
                steps:
                  - name: part
                    use: ./three/three.yml
                    with:
                      a: 'previous.part.b ?? sub'
                      b: 'previous.part.c ?? run.affectedTests'
                      c: 'previous.part.a ?? other'
            """,
            ("flow/sub/sub.yml", "name: sub\noutputs:\n  - name: told\n    from: run.affectedTests\nsteps:\n  - name: chore\n    type: orient\n"),
            ("flow/other/other.yml", "name: other\noutputs:\n  - name: kept\n    from: run.affectedTests\nsteps:\n  - name: chore\n    type: orient\n"),
            ("flow/three/three.yml", $"""
                name: three
                inputs:
                {string.Join('\n', names.Select(name => $"  - name: {name}\n    kind: value"))}
                outputs:
                {string.Join('\n', names.Select(name => $"  - name: {name}\n    from: input.{name}"))}
                steps:
                  - name: chore
                    type: orient
                """));
        var kept = WorkflowValidator.AffectedKept(definition, definition.PlaceOf("rounds.part"));

        foreach (var name in new[] { "a", "b", "c" })
        {
            foreach (var held in new[] { kept.Inputs!.Member(name)!, kept.Outputs!.Member(name)! })
            {
                Assert.True(held.Items!.Unit);
                Assert.True(held.Member("told")!.Items!.Unit);
                Assert.True(held.Member("kept")!.Items!.Unit);
            }
        }
    }

    /// <summary>
    /// A hub given what each of many uses of a loop held the iteration before, the first of them given the hub's back or the record, each
    /// other the one before it, is checked in work linear in the uses, and refused in the same words in whichever order the hub
    /// names them. Red where a use is read again for each of the others, each way through the hub is gone, or what is not null is asked
    /// that again through every use before it.
    /// </summary>
    /// <param name="backwards">Whether the hub names the last first.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHubGivenBackOfManyUses_IsChecked_InWorkLinearInThem(bool backwards)
        => LinearWork.Holds(
            size =>
            {
                // Names of one width, so their order by path is their order at every size.
                var terms = Enumerable.Range(1, size).Select(at => $"previous.p{(backwards ? size + 1 - at : at):D4}.told");
                var definition = Loop(
                    "orient.hasLegs",
                    [
                        ("hub", string.Join(" ?? ", terms)),
                        ("p0001", "hub.told ?? run.affectedTests"),
                        .. Enumerable.Range(2, size - 1).Select(at => ($"p{at:D4}", $"p{at - 1:D4}.told")),
                    ]);

                return () =>
                {
                    Assert.Equal(
                        [$"'items.rounds.after.forEach' reads run.affectedTests through the output 'told' the use 'items.rounds.p{size:D4}' declares from it{Unknown}"],
                        Validated(definition));
                    Assert.Same(WorkflowValidator.AffectedPlace.AffectedTests, WorkflowValidator.AffectedKept(definition, definition.PlaceOf("items.rounds.hub")).Outputs!.Member("told"));
                };
            },
            50,
            $"a hub given back of many uses{(backwards ? ", the last named first" : "")}");

    /// <summary>
    /// A hub given a member or an item of what each of many uses of a loop held the iteration before - each use what the one before it
    /// is, that or a default of its own, a member of the hub or a default, or a member of the last of as many others - is checked in work
    /// linear in the uses. Red where a member of each is asked for through every use before it, or a member of the hub through every use
    /// for each that asks it.
    /// </summary>
    /// <param name="given">What the uses are given.</param>
    [Theory]
    [InlineData("the one before")]
    [InlineData("the one before, items")]
    [InlineData("the one before or a default")]
    [InlineData("a member of the hub")]
    [InlineData("a member of the last of others")]
    public void AHubGivenAMemberOfManyUses_IsChecked_InWorkLinearInThem(string given)
        => LinearWork.Holds(
            size =>
            {
                var items = given is "the one before, items";
                var others = given is "a member of the last of others";
                var other = items ? "orient.dirtyPaths" : "orient.tests[0]";
                var numbers = Enumerable.Range(1, size).ToList();
                var definition = Loop(
                    "orient.hasLegs",
                    [
                        ("hub", string.Join(" ?? ", numbers.Select(at => $"previous.{(others ? "q" : "p")}{at:D4}.told{(items ? "[0]" : ".name")}"))),
                        .. numbers.Select(at => ($"p{at:D4}", given is "a member of the hub" ? $"hub.told.name ?? {other}"
                            : at == 1 ? $"hub.told ?? {other}"
                            : $"p{at - 1:D4}.told{(given is "the one before or a default" ? $" ?? {other}" : string.Empty)}")),
                        .. numbers.Where(_ => others).Select(at => ($"q{at:D4}", $"p{size:D4}.told.name ?? {other}")),
                    ]);

                // A member of a text is nothing, so what a use takes of the hub may be anything.
                return () => Assert.Equal(
                    items || given is "a member of the hub" ? [] : ["'items.rounds.after.forEach' yields an object or a text, where a list is read: the group runs its steps once for each of its items"],
                    Validated(definition));
            },
            50,
            $"a hub given a member of many uses, each given {given}");

    /// <summary>
    /// A hub given a member of what each of many uses of a loop held the iteration before, which came to it one read after another,
    /// each in a use of its own - the tests of what the use before the hub's chain holds, an item of those, its name - is checked in work linear in the uses,
    /// whether each of the chain is what the one before it is alone or a default of its own too. Red where what is asked of a link
    /// made as the ring closes goes through every use below for each that asks it.
    /// </summary>
    /// <param name="defaults">Whether each use of the chain has a default.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHubGivenWhatManyUsesReadOneAfterAnother_IsChecked_InWorkLinearInThem(bool defaults)
        => LinearWork.Holds(
            size =>
            {
                var numbers = Enumerable.Range(1, size).ToList();
                var definition = Loop(
                    "orient.hasLegs",
                    [
                        ("hub", string.Join(" ?? ", numbers.Select(at => $"previous.m{at:D4}.told.name"))),
                        .. numbers.Select(at => ($"p{at:D4}", at == 1 ? "hub.told ?? orient" : $"p{at - 1:D4}.told{(defaults ? " ?? orient" : string.Empty)}")),
                        .. numbers.Select(at => ($"k{at:D4}", $"p{at:D4}.told.tests")),
                        .. numbers.Select(at => ($"m{at:D4}", $"k{at:D4}.told[0]")),
                    ]);

                return () => Assert.Equal(
                    ["'items.rounds.after.forEach' yields an object, where a list is read: the group runs its steps once for each of its items"],
                    Validated(definition));
            },
            50,
            $"a hub given what many uses read one after another{(defaults ? ", each with a default" : "")}");

    /// <summary>
    /// Which use a refusal says a list a block gathers, and a block read whole, reads the record through is the first the definition
    /// holds that does, whichever of them was read before. Red where it is the one a reading came to first.
    /// </summary>
    /// <param name="early">What the step before reads.</param>
    /// <param name="first">The use whose output that reads, where it reads one.</param>
    [Theory]
    [InlineData("orient.hasLegs", null)]
    [InlineData("!empty(block.two.told)", "block.two")]
    [InlineData("!empty(block.inner.three.told)", "block.inner.three")]
    public void TheUseARefusalNames_IsTheFirstTheBlockHolds_WhicheverWasReadBefore(string early, string? first)
    {
        var definition = Resolved(
            $$"""
            name: default
            steps:
              - name: orient
                type: orient
              - name: block
                gather: [told]
                steps:
                  - name: none
                    use: ./part/part.yml
                    with:
                      given: orient.dirtyPaths
                  - name: inner
                    gather: [told]
                    steps:
                      - name: three
                        use: ./part/part.yml
                        with:
                          given: run.affectedTests
                  - name: two
                    use: ./part/part.yml
                    with:
                      given: run.affectedTests
              - name: early
                type: orient
                dependsOn: [block]
                when: '{{early}}'
              - name: gathered
                type: orient
                dependsOn: [early]
                when: '!empty(block.told)'
              - name: whole
                type: orient
                dependsOn: [early]
                when: '!empty(block)'
            """,
            ("flow/part/part.yml", Part));

        Assert.Equal(
            [
                .. first is null ? [] : new[] { Refused("early", first) },
                Refused("gathered", "block.inner.three"),
                Refused("whole", "block.inner.three"),
            ],
            Validated(definition));

        static string Refused(string step, string use) => $"'{step}.when' reads run.affectedTests through the output 'told' the use '{use}' declares from it{Unknown}";
    }

    /// <summary>
    /// Blocks one inside another, each gathering the list the one in it gathers from one use at the bottom, with a step beside each that
    /// reads it, are each refused by that use in work linear in them, past the making of the two paths each refusal names, each made
    /// by a walk of the blocks around its place, as long as it is deep. Red where what each refusal names is looked for again all the way down.
    /// </summary>
    [Fact]
    public void TheUseEachOfManyRefusalsNames_IsFound_InWorkLinearInTheBlocksDepth()
        => LinearWork.Grows(
            size =>
            {
                var text = new System.Text.StringBuilder("name: default\nsteps:\n");

                for (var at = 0; at < size; at++)
                {
                    var pad = new string(' ', 4 * at);
                    _ = text.Append(pad).Append("  - name: b").Append(at).Append('\n').Append(pad).Append("    gather: [told]\n").Append(pad).Append("    steps:\n");
                }

                var within = new string(' ', 4 * size);
                _ = text.Append(within).Append("  - name: part\n").Append(within).Append("    use: ./part/part.yml\n")
                    .Append(within).Append("    with:\n").Append(within).Append("      given: run.affectedTests\n");

                for (var at = size - 1; at >= 0; at--)
                {
                    var pad = new string(' ', 4 * at);
                    _ = text.Append(pad).Append("  - name: r").Append(at).Append('\n').Append(pad).Append("    type: orient\n")
                        .Append(pad).Append("    dependsOn: [b").Append(at).Append("]\n").Append(pad).Append("    when: '!empty(b").Append(at).Append(".told)'\n");
                }

                var definition = Resolved(text.ToString(), ("flow/part/part.yml", Part));
                var use = string.Concat(Enumerable.Range(0, size).Select(at => $"b{at}.")) + "part";

                IReadOnlyList<string> said = [];
                var steps = Work.Counted(() => said = Validated(definition));
                var readers = Enumerable.Range(0, size).Select(at => string.Concat(Enumerable.Range(0, at).Select(around => $"b{around}.")) + $"r{at}").ToList();

                Assert.Equal(
                    readers.Select(reader => $"'{reader}.when' reads run.affectedTests through the output 'told' the use '{use}' declares from it{Unknown}").Order(StringComparer.Ordinal),
                    said.Order(StringComparer.Ordinal));

                // What making each path the refusals name takes, counted of the place it is made of.
                long Making(string path)
                {
                    var place = definition.PlaceOf(path);
                    return Work.Counted(() => Assert.Equal(path, place.Path));
                }

                return steps - readers.Sum(Making) - (size * Making(use));
            },
            50,
            "blocks one inside another, each read beside");

    /// <summary>What the check refuses of <paramref name="definition"/>.</summary>
    private static IReadOnlyList<string> Validated(WorkflowDefinition definition)
        => [.. WorkflowValidator.Validate(definition, hasCommitTemplate: false)];

    /// <summary>
    /// A loop, run for each of a list of texts, of a step whose when is <paramref name="early"/>, then <paramref name="uses"/> of
    /// <see cref="Part"/>, each with what it is given, then a group run for each item of what the last of them declares.
    /// </summary>
    private static WorkflowDefinition Loop(string early, params (string Name, string Given)[] uses) => Loop(early, eachWhen: null, uses);

    /// <summary>The loop of <paramref name="early"/> and <paramref name="uses"/>, whose last group runs its step for an item only where <paramref name="eachWhen"/> holds, where one is given.</summary>
    private static WorkflowDefinition Loop(string early, string? eachWhen, IReadOnlyList<(string Name, string Given)> uses)
        => Resolved(
            $$"""
            name: default
            inputs:
              - name: request
            steps:
              - name: orient
                type: orient
              - name: check
                type: validate-plan
                items: 'orient.dirtyPaths'
              - name: items
                forEach: 'check.items'
                steps:
                  - name: rounds
                    repeat:
                      until: "early.outcome == 'done'"
                      maxIterations: 2
                    steps:
                      - name: early
                        type: orient
                        when: "{{early}}"
            {{string.Join('\n', uses.Select((use, at) => $"""
                      - name: {use.Name}
                        use: ./part/part.yml
                        dependsOn: [{(at == 0 ? "early" : uses[at - 1].Name)}]
                        with:
                          given: "{use.Given}"
            """))}}
                      - name: after
                        dependsOn: [{{uses[^1].Name}}]
                        forEach: '{{uses[^1].Name}}.told'
                        steps:
                          - name: each
                            type: orient{{(eachWhen is null ? "" : $"\n                when: \"{eachWhen}\"")}}
            """,
            ("flow/part/part.yml", Part));
}
