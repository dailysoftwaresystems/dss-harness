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
            Given(("typed", "given"), ("own", "mine")),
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
            Given(("typed", "one")),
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
            Given(("mode", "slow")),
            values: null);

        Assert.Equal(Given(("mode", "slow")), resolved.Action);
        Assert.Empty(resolved.Missing);
        Assert.Equal(["input 'mode', given with --input, is 'slow', which its pattern 'fast|full' does not match"], resolved.Refused);
    }

    /// <summary>
    /// What an agent's call gives is held to more than what a person gives, by the one rule: never a value over one the
    /// runner's .env supplies, nor one for an input named as one of its secrets - matched whatever the case - nor one that
    /// begins with '-', which its program would read as an option, unless the input's pattern takes it; each refused naming
    /// the input, its step and who gave it, the rest taken. The same values a person gives are each taken, as they always
    /// were; and for another machine's steps, whose values are its own, the '-' is held here all the same.
    /// </summary>
    [Fact]
    public void AnAgentsValues_NeverStandInForTheRunnersOwn_NorBeginWithADash_UnlessThePatternTakesIt()
    {
        var file = File(
            [
                new("endpoint", null, false, null),
                new("filter", null, false, null),
                new("flag", null, false, null) { Pattern = "-[a-z]+" },
                new("size", null, false, null),
            ],
            [new("api_token", null, false, null)]);
        var given = Given(("endpoint", "https://elsewhere"), ("filter", "--results-directory=/x"), ("flag", "-v"), ("size", "3"), ("api_token", "typed"));
        var values = Given(("endpoint", "https://here"));
        var dash = "which begins with '-', so its program would read it as an option: an agent's call gives none unless the input's pattern takes it";

        var agent = ActionInputs.Resolve(file, given, values, InputsGivenBy.Agent, ["API_TOKEN"]);

        Assert.Equal(
            [
                "input 'endpoint', given by an agent's call, is one the runner's .env supplies, which an agent's call never overrides: leave it out of the call",
                $"input 'filter', given by an agent's call, is '--results-directory=/x', {dash}",
                "input 'api_token' of step 'build', given by an agent's call, is named as one of the runner's secrets, which an agent's call never gives a value in place of: leave it out of the call",
            ],
            agent.Refused);
        Assert.Equal(Given(("flag", "-v"), ("size", "3")), agent.Action);

        var person = ActionInputs.Resolve(file, given, values, InputsGivenBy.Person, ["API_TOKEN"]);

        Assert.Empty(person.Refused);
        Assert.Equal(Given(("endpoint", "https://elsewhere"), ("filter", "--results-directory=/x"), ("flag", "-v"), ("size", "3")), person.Action);
        Assert.Equal(
            [$"input 'filter', given by an agent's call, is '-q', {dash}"],
            ActionInputs.Resolve(file, Given(("filter", "-q")), values: null, InputsGivenBy.Agent).Refused);
    }

    /// <summary>
    /// An agent's value never stands where a shell reads it as commands - in the script a step's line hands a shell: sh
    /// -c's and the words after it, which the script may run, pwsh -Command's, cmd /c's - nor anywhere in a line that
    /// reading cannot read whole, unless the input declares a pattern, the person's own word on what it may be, which the
    /// value is then held to; each refused naming the input, the step and its line, and for another machine's steps alike.
    /// A value a program is handed as its own argument is taken, and every value a person gives, as it always was.
    /// </summary>
    [Fact]
    public void AnAgentsValueAShellWouldReadAsCommands_IsRefusedNamingTheInputAndTheStep_UnlessTheInputDeclaresAPattern()
    {
        var file = ActionKit.Parse("probe.yml", """
            inputs:
              message:
                description: what to say
              label:
                pattern: '[a-z]+'
              target:
                description: what to name
              path:
                description: what to list
              tool:
                description: what to run
            steps:
              - name: greet
                run: |
                  sh -c "echo {message} {label}"
                  echo {target}
              - name: list
                inputs:
                  depth:
                    description: how deep
                run: |
                  pwsh -NoProfile -Command Get-ChildItem -Depth {depth}
                  sh -c "ls $1" sh {path}
              - name: dir
                inputs:
                  folder:
                    description: which folder
                run: |
                  cmd /d /c dir {folder}
                  sh -c "$RUNNER {tool}"
            """);
        var given = Given(("message", "hi"), ("label", "abc"), ("target", "a; reboot"), ("path", "docs"), ("tool", "make"), ("depth", "2"), ("folder", "src"));
        const string Read = "where it is read as commands, not as a value: an agent's call gives none there unless the input declares a pattern";

        var agent = ActionInputs.Resolve(file, given, Given(), InputsGivenBy.Agent);

        Assert.Equal(
            [
                $"input 'message', given by an agent's call, is spliced into the script step 'greet' hands a shell in 'sh -c \"echo {{message}} {{label}}\"', {Read}",
                $"input 'path', given by an agent's call, is spliced into the script step 'list' hands a shell in 'sh -c \"ls $1\" sh {{path}}', {Read}",
                "input 'tool', given by an agent's call, stands in 'sh -c \"$RUNNER {tool}\"' of step 'dir', which cannot be read whole - '$RUNNER' "
                    + "names the program it runs by a variable, which this does not read - so what the value would be read as cannot be told: an "
                    + "agent's call gives none there unless the input declares a pattern",
                $"input 'depth' of step 'list', given by an agent's call, is spliced into the script step 'list' hands a shell in 'pwsh -NoProfile -Command Get-ChildItem -Depth {{depth}}', {Read}",
                $"input 'folder' of step 'dir', given by an agent's call, is spliced into the script step 'dir' hands a shell in 'cmd /d /c dir {{folder}}', {Read}",
            ],
            agent.Refused);
        Assert.Equal(Given(("label", "abc"), ("target", "a; reboot")), agent.Action);
        Assert.Equal([agent.Refused[0]], ActionInputs.Resolve(file, Given(("message", "hi")), values: null, InputsGivenBy.Agent).Refused);
        Assert.Equal(
            ["input 'label', given by an agent's call, is 'abc; reboot', which its pattern '[a-z]+' does not match"],
            ActionInputs.Resolve(file, Given(("label", "abc; reboot")), Given(), InputsGivenBy.Agent).Refused);

        var person = ActionInputs.Resolve(file, given, Given(), InputsGivenBy.Person);

        Assert.Empty(person.Refused);
        Assert.Equal(Given(("message", "hi"), ("label", "abc"), ("target", "a; reboot"), ("path", "docs"), ("tool", "make")), person.Action);
    }

    /// <summary>
    /// An agent's value never stands in the code a step's line hands an interpreter on its command line, by the one table
    /// of them - Python's -c, in a cluster and with its version too, and the Windows launcher's past its own -3; Node's -e,
    /// --eval after an '=' and -pe; Perl's -e at the end of a cluster; Ruby's -e; PHP's -r; Rscript's -e; deno eval's code;
    /// Bun's --eval; and an interpreter a wrapper runs - unless the input declares a pattern; each refused naming the
    /// interpreter as the line names it, the step and the line. A value an interpreter is handed past its script or its
    /// module, or as one of its own options that holds no code, is taken; an option of an interpreter's own its grammar
    /// does not name leaves the line unread, its values refused as in any line that cannot be read whole. A person's
    /// --input is held to none of these.
    /// </summary>
    [Fact]
    public void AnAgentsValueAnInterpreterWouldRunAsCode_IsRefusedNamingTheInterpreter_UnlessTheInputDeclaresAPattern()
    {
        var file = ActionKit.Parse("probe.yml", """
            inputs:
              alpha:
                description: code
              bravo:
                description: code
              charlie:
                description: code
              delta:
                description: code
              echo:
                description: code
              foxtrot:
                description: code
              golf:
                description: code
              hotel:
                description: code
              india:
                description: code
              juliet:
                description: code
              kilo:
                description: code
              lima:
                description: code
              mike:
                description: code
              label:
                pattern: '[a-z]+'
              november:
                description: a value
              oscar:
                description: a value
              papa:
                description: a value
              quebec:
                description: a value
              romeo:
                description: a value
              sierra:
                description: a value
            steps:
              - name: code
                run: |
                  python3 -c "print('{alpha}')"
                  python3.12 -Bc "{bravo}"
                  py -3 -c "{charlie}"
                  node -e "{delta}"
                  node --eval={echo}
                  nodejs -pe "{foxtrot}"
                  perl -lne "{golf}"
                  ruby -W0 -e "{hotel}"
                  php8.4 -d display_errors=1 -r "{india}"
                  Rscript --vanilla -e "{juliet}"
                  deno eval "{kilo}"
                  bun --eval "{lima}"
                  env PYTHONDONTWRITEBYTECODE=1 timeout 60 python3 -c "{mike}"
                  python3 -c "print('{label}')"
              - name: values
                run: |
                  python3 tool.py -c {november}
                  node server.js -p {oscar}
                  node -r ./setup.js app.js {papa}
                  python3 -W ignore -m pytest -k {quebec}
                  perl -I lib -0777 script.pl {romeo}
              - name: unread
                run: |
                  node --harmony app.js {sierra}
            """);
        string[] code = ["alpha", "bravo", "charlie", "delta", "echo", "foxtrot", "golf", "hotel", "india", "juliet", "kilo", "lima", "mike"];
        string[] values = ["label", "november", "oscar", "papa", "quebec", "romeo"];
        var given = Given([.. code.Concat(values).Append("sierra").Select(name => (name, "x"))]);

        static string Code(string input, string interpreter, string line)
            => $"input '{input}', given by an agent's call, is spliced into the code step 'code' hands '{interpreter}' in '{line}', where it is run "
                + "as code, not read as a value: an agent's call gives none there unless the input declares a pattern";

        var agent = ActionInputs.Resolve(file, given, Given(), InputsGivenBy.Agent);

        Assert.Equal(
            [
                Code("alpha", "python3", "python3 -c \"print('{alpha}')\""),
                Code("bravo", "python3.12", "python3.12 -Bc \"{bravo}\""),
                Code("charlie", "py", "py -3 -c \"{charlie}\""),
                Code("delta", "node", "node -e \"{delta}\""),
                Code("echo", "node", "node --eval={echo}"),
                Code("foxtrot", "nodejs", "nodejs -pe \"{foxtrot}\""),
                Code("golf", "perl", "perl -lne \"{golf}\""),
                Code("hotel", "ruby", "ruby -W0 -e \"{hotel}\""),
                Code("india", "php8.4", "php8.4 -d display_errors=1 -r \"{india}\""),
                Code("juliet", "Rscript", "Rscript --vanilla -e \"{juliet}\""),
                Code("kilo", "deno", "deno eval \"{kilo}\""),
                Code("lima", "bun", "bun --eval \"{lima}\""),
                Code("mike", "python3", "env PYTHONDONTWRITEBYTECODE=1 timeout 60 python3 -c \"{mike}\""),
                "input 'sierra', given by an agent's call, stands in 'node --harmony app.js {sierra}' of step 'unread', which cannot be read whole - "
                    + "'--harmony' is no option node reads, which reads each of its own by its exact spelling, a whole word: node refuses it or runs "
                    + "it, or another of its name may take it as one of its own, which this does not read - so what the value would be read as cannot "
                    + "be told: an agent's call gives none there unless the input declares a pattern",
            ],
            agent.Refused);
        Assert.Equal(Given([.. values.Select(name => (name, "x"))]), agent.Action);

        var person = ActionInputs.Resolve(file, given, Given(), InputsGivenBy.Person);

        Assert.Empty(person.Refused);
        Assert.Equal(given, person.Action);
    }

    /// <summary>
    /// An agent's value never stands where a step's line names what runs, by the one reading of what a line hands on to run:
    /// the program a command runs, the script file it hands a shell - bash's, pwsh -File's - and each place the one table of
    /// interpreters and package runners names: node's script and what its -r and --import load, python's -m module, deno
    /// run's script, npx's package, npm run's script; nor after a program another input's value names - a pattern's among
    /// them - or a package one runs, which reads it by a grammar of its own, where a leg's own path ({buildDir}) is no
    /// input's value; nor in a line whose runner or package runner is
    /// given an option its grammar does not name, refused as not read. Each unless the input declares a pattern, the
    /// person's own word on what it may be. A value a program is handed as its own argument is taken, and every value a
    /// person gives.
    /// </summary>
    [Fact]
    public void AnAgentsValueWhereALineNamesWhatRuns_IsRefusedNamingThePlace_UnlessTheInputDeclaresAPattern()
    {
        var file = ActionKit.Parse("probe.yml", """
            inputs:
              tool:
                description: a program
              script:
                description: a script
              loaded:
                description: a module
              imported:
                description: a module
              module:
                description: a module
              url:
                description: a script
              pkg:
                description: a package
              pkgarg:
                description: a value
              npmscript:
                description: a script
              file:
                description: a script
              psfile:
                description: a script
              runner:
                pattern: '[a-z]+'
              argument:
                description: a value
              entered:
                description: a value
              frob:
                description: a value
              plain:
                description: a value
            steps:
              - name: pick
                run: |
                  {tool} -c "print(1)"
                  node {script}
                  node -r {loaded} app.js
                  node --import={imported} app.js
                  python3 -m {module}
                  deno run {url}
                  npx {pkg} {pkgarg}
                  npm run {npmscript}
                  bash {file}
                  pwsh -NoProfile -File {psfile}
                  {runner} run {argument}
                  {buildDir}/tool {plain}
              - name: unread
                run: |
                  nsenter -aW /w ls {entered}
                  npx --frob {frob}
            """);
        string[] inputs = ["tool", "script", "loaded", "imported", "module", "url", "pkg", "pkgarg", "npmscript", "file", "psfile", "runner", "argument", "entered", "frob", "plain"];
        var given = Given([.. inputs.Select(name => (name, "x"))]);
        const string Unless = "an agent's call gives none there unless the input declares a pattern";

        static string Names(string input, string named, string line)
            => $"input '{input}', given by an agent's call, stands where step 'pick' names {named} in '{line}', so the value would choose what runs: {Unless}";

        static string After(string input, string program, string line)
            => $"input '{input}', given by an agent's call, stands after '{program}' in '{line}' of step 'pick', where the program that value names reads it "
                + $"by a grammar of its own, which cannot be told: {Unless}";

        static string Unread(string input, string line, string why)
            => $"input '{input}', given by an agent's call, stands in '{line}' of step 'unread', which cannot be read whole - {why} - so what the value would "
                + $"be read as cannot be told: {Unless}";

        var agent = ActionInputs.Resolve(file, given, Given(), InputsGivenBy.Agent);

        Assert.Equal(
            [
                Names("tool", "the program the command runs", "{tool} -c \"print(1)\""),
                Names("script", "the script 'node' runs", "node {script}"),
                Names("loaded", "what 'node' loads by '-r'", "node -r {loaded} app.js"),
                Names("imported", "what 'node' loads by '--import'", "node --import={imported} app.js"),
                Names("module", "the module 'python3' runs by '-m'", "python3 -m {module}"),
                Names("url", "the script 'deno run' runs", "deno run {url}"),
                Names("pkg", "the package 'npx' runs", "npx {pkg} {pkgarg}"),
                After("pkgarg", "{pkg}", "npx {pkg} {pkgarg}"),
                Names("npmscript", "the script 'npm run' runs", "npm run {npmscript}"),
                Names("file", "the script 'bash' runs", "bash {file}"),
                Names("psfile", "the script 'pwsh' runs", "pwsh -NoProfile -File {psfile}"),
                After("argument", "{runner}", "{runner} run {argument}"),
                Unread(
                    "entered",
                    "nsenter -aW /w ls {entered}",
                    "'-aW' gives nsenter '-W' with no value in its own word, which one nsenter takes from the next word and another does not, which this "
                        + "does not read"),
                Unread(
                    "frob",
                    "npx --frob {frob}",
                    "'--frob' is no option npx reads, which reads each of its own by its exact spelling, a whole word: npx refuses it or runs it, or "
                        + "another of its name may take it as one of its own, which this does not read"),
            ],
            agent.Refused);
        Assert.Equal(Given(("runner", "x"), ("plain", "x")), agent.Action);

        var person = ActionInputs.Resolve(file, given, Given(), InputsGivenBy.Person);

        Assert.Empty(person.Refused);
        Assert.Equal(given, person.Action);
    }

    /// <summary>
    /// An agent's value never stands in a place that chooses what runs past the program and the script: (1) a variable's
    /// name, and the value of one the cited table of the variables that choose what runs names - one of a family a program
    /// reads as its own that the table does not name refused as unread, the table's own value of such a family and a
    /// variable of no family taken; (2) each package an install takes, npm's, pip's and Python's pip module's; (3) where an
    /// interpreter takes the code it runs from, php -c's and node --env-file's; (4) the categories python -W imports; (5)
    /// each file a test runner runs, deno test's after its first and each node --test runs; (6) what a program a package
    /// runner runs by its name runs in turn, npx env's program and the variables it gives it; (7) fish's script and script
    /// file, tcsh's script file, and a script file a runner's shell runs. Each unless the input declares a pattern; every
    /// value a person gives is taken.
    /// </summary>
    [Fact]
    public void AnAgentsValueInEachPlaceThatChoosesWhatRuns_IsRefusedNamingThePlace_UnlessTheInputDeclaresAPattern()
    {
        var file = ActionKit.Parse("probe.yml", """
            inputs:
              libs:
                description: a value
              nodefoo:
                description: a value
              varname:
                description: a value
              unbuffered:
                description: a value
              greeting:
                description: a value
              npmpkg:
                description: a package
              pippkg:
                description: a package
              pymodpkg:
                description: a package
              ini:
                description: a file
              envfile:
                description: a file
              warn:
                description: a category
              testfile:
                description: a file
              nodetest:
                description: a file
              wrapped:
                description: a program
              preload:
                description: a library
              fishcode:
                description: a script
              fishfile:
                description: a script
              cshfile:
                description: a script
              runfile:
                description: a script
              pinned:
                pattern: '[a-z]+'
            steps:
              - name: pick
                run: |
                  env LD_LIBRARY_PATH={libs} prog
                  env NODE_FOO={nodefoo} node app.js
                  env {varname}=1 prog
                  env PYTHONUNBUFFERED={unbuffered} GREETING={greeting} python3 app.py
                  npm install {npmpkg}
                  pip install -U {pippkg}
                  python3 -m pip install {pymodpkg}
                  php -c {ini} x.php
                  node --env-file={envfile} app.js
                  python3 -W {warn} x.py
                  deno test a.ts {testfile}
                  node --test a.test.js {nodetest}
                  npx env {wrapped}
                  npx env LD_PRELOAD={preload} x
                  fish -c {fishcode}
                  fish {fishfile}
                  tcsh {cshfile}
                  setsid bash {runfile}
                  npm install {pinned}
            """);
        string[] inputs = ["libs", "nodefoo", "varname", "unbuffered", "greeting", "npmpkg", "pippkg", "pymodpkg", "ini", "envfile", "warn", "testfile", "nodetest", "wrapped", "preload", "fishcode", "fishfile", "cshfile", "runfile", "pinned"];
        var given = Given([.. inputs.Select(name => (name, "x"))]);
        const string Unless = "an agent's call gives none there unless the input declares a pattern";

        static string Names(string input, string named, string line)
            => $"input '{input}', given by an agent's call, stands where step 'pick' names {named} in '{line}', so the value would choose what runs: {Unless}";

        static string Unread(string input, string named, string line, string why)
            => $"input '{input}', given by an agent's call, stands where step 'pick' names {named} in '{line}', which cannot be read - {why} - so what the "
                + $"value would be read as cannot be told: {Unless}";

        static string Script(string input, string line)
            => $"input '{input}', given by an agent's call, is spliced into the script step 'pick' hands a shell in '{line}', where it is read as commands, "
                + $"not as a value: {Unless}";

        var agent = ActionInputs.Resolve(file, given, Given(), InputsGivenBy.Agent);

        Assert.Equal(
            [
                Names("libs", "where every program the command starts loads its libraries from by the variable 'LD_LIBRARY_PATH'", "env LD_LIBRARY_PATH={libs} prog"),
                Unread(
                    "nodefoo",
                    "what the variable 'NODE_FOO' says to Node",
                    "env NODE_FOO={nodefoo} node app.js",
                    "'NODE_FOO' is one of the names Node reads as its own (NODE_*, Node 24, Command-line API, Environment variables), which the table of "
                        + "the variables that choose what runs does not name"),
                Names("varname", "which variable is set", "env {varname}=1 prog"),
                Names("npmpkg", "the package 'npm install' installs", "npm install {npmpkg}"),
                Names("pippkg", "the package 'pip install' installs", "pip install -U {pippkg}"),
                Names("pymodpkg", "the package 'pip install' installs", "python3 -m pip install {pymodpkg}"),
                Names("ini", "where 'php' takes the code it runs from by '-c'", "php -c {ini} x.php"),
                Names("envfile", "where 'node' takes the code it runs from by '--env-file'", "node --env-file={envfile} app.js"),
                Names("warn", "what 'python3' loads by '-W'", "python3 -W {warn} x.py"),
                Names("testfile", "the script 'deno test' runs", "deno test a.ts {testfile}"),
                Names("nodetest", "the script 'node' runs", "node --test a.test.js {nodetest}"),
                Names("wrapped", "the program the command runs", "npx env {wrapped}"),
                Names("preload", "a library every program the command starts loads by the variable 'LD_PRELOAD'", "npx env LD_PRELOAD={preload} x"),
                Script("fishcode", "fish -c {fishcode}"),
                Names("fishfile", "the script 'fish' runs", "fish {fishfile}"),
                Names("cshfile", "the script 'tcsh' runs", "tcsh {cshfile}"),
                Names("runfile", "the script 'bash' runs", "setsid bash {runfile}"),
            ],
            agent.Refused);
        Assert.Equal(Given(("unbuffered", "x"), ("greeting", "x"), ("pinned", "x")), agent.Action);

        var person = ActionInputs.Resolve(file, given, Given(), InputsGivenBy.Person);

        Assert.Empty(person.Refused);
        Assert.Equal(given, person.Action);
    }

    /// <summary>
    /// Every missing input and every refused value is refused in one usage error, the missing first, with where a value
    /// could have come from - as its giver gives one: a person with --input, an agent's call in its run_runner call's
    /// inputs - and a secret a quoted value holds masked; with none, nothing is refused.
    /// </summary>
    [Fact]
    public void MissingAndRefusedInputs_AreRefusedTogether_AsAUsageError()
    {
        ActionInputs.Require("compile.yml", "/repo/.harness-config/runner/.env", [], [], text => text, InputsGivenBy.Person);

        var refusal = Assert.Throws<HarnessException>(() => ActionInputs.Require(
            "compile.yml",
            "/repo/.harness-config/runner/.env",
            ["root", "size (step 'build')"],
            ["input 'token', given with --input, is 'hunter2', which its pattern '[0-9]+' does not match", "input 'sources', given with --input, holds 3 item(s) parted by ' ', and it takes at most 2"],
            text => text.Replace("hunter2", "***", StringComparison.Ordinal),
            InputsGivenBy.Person));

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
            InputsGivenBy.Agent));

        Assert.Equal(
            "'compile.yml' requires input(s) root, and none was given in the run_runner call's inputs, found in "
                + "/repo/.harness-config/runner/.env or declared as a default, so its steps would run with nothing where a value "
                + "belongs. Nothing was run.",
            agents.Message);
    }

    /// <summary>An action whose inputs are <paramref name="inputs"/>, with one step, 'build', declaring <paramref name="own"/>.</summary>
    private static ActionFile File(IReadOnlyList<ActionInput> inputs, IReadOnlyList<ActionInput> own)
    {
        var file = ActionKit.Parse("compile.yml", "steps:\n  - name: build\n    run: cmake --build build\n");

        return file with { Inputs = inputs, Steps = [file.Steps[0] with { Inputs = own }] };
    }

    private static Dictionary<string, string> Given(params (string Name, string Value)[] pairs)
        => pairs.ToDictionary(pair => pair.Name, pair => pair.Value, StringComparer.Ordinal);
}
