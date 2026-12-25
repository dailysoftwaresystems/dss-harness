Find how the tests of the leg `{input.leg}` can be run in {input.shards} shards.

## What is asked

These tests are to run as {input.shards} processes at once, each running a part of them, and all of them between them.
The harness splits the tests of the runners it knows, and cannot tell that this leg's is one of those. You find how
it is done here, once: what you answer is kept in the repository, and every later run uses it.

It is kept for every leg that would use it, and has to hold on each: the leg above, each other one this run splits the
same way, and each that takes the same test settings, with the same runner, arguments and working directory, on a
system one of those is on. Read in `.harness-config/config.json` which they are, and what differs between their
systems.

How the tests are run here - the legs this run tests on, each with its test runner, the option a filter is given
through, and what the leg leaves out:

{input.orient.tests}

## How it is run

What you find is a form: arguments and variables in the runner's own terms. The leg is built once, as ever. Then:

1. Its whole command, with every filter, exclusion and label it has, is run once with your form's `list` after it. It
   prints each test that command chooses, runs none of them, and ends with 0.
2. The tests are dealt, unit by unit, between the shards. Each shard is the whole command, then your form's `report`,
   then its `run`, with each variable of its `env` set.
3. Each shard's report is read. A shard is red where a test it was given is missing there, and where one it was not
   given is there.
4. Once every shard has passed, the whole command is run too, with `report` after it, and each variable of `env` set
   that does not name `{{units}}`. The form is kept only where the shards ran the same tests as it did, each as often
   and none skipped that it ran, on every leg above; and where the tests made as many shards as were asked for, unless
   there are fewer tests than that.

## The form

- `list`, always given: nothing is filled in here. Each line the runner prints is one test, by the name its report
  gives it; or the name of the unit it is in, a tab, and the test's name. A unit is the smallest thing the runner can
  be given: a test, or several that only run together. Nothing else may be printed there, on any system. A test is in
  one unit, and no two tests have one name. Where the runner can say it, have each line of a unit end with a tab and
  the file the test is in, by its path from where the tests start: that is what tells which unit holds a test a change
  reaches, and a list that names no file has every change run the leg's tests whole.
- `run`: `{{units}}` is the whole path of a file that holds the names of the shard's units, one on each line.
  `{{shard}}` is which shard it is, from 1, and `{{shards}}` is how many there are. A shard runs what that file names
  and nothing else: one that chose its tests by its number would not run what it was given.
- `env`: variables to set, each with its value, which may hold what `run` may, and `{{resultsDir}}` as well. Either
  `run` or a value here names `{{units}}`.
- `report`: what has the runner write its report under `{{resultsDir}}`, a directory of each process's own; empty
  where the leg's own arguments or a variable have it written there already. The report is a TRX, a JUnit XML report,
  the XML of Catch2, doctest or Boost.Test, the JSON of jest, vitest, Playwright or mocha, or the JSON lines of Dart. It names every test, skipped ones
  too, and no other file may be written there. A test's name is its class, a dot and its own name where the report
  gives it a class other than that name, and its own name alone where it does not.

A brace that stands for itself is written twice. Give no `run`, `env` or `report` that is not needed: an empty list
says there is none.

## What to do

1. Find what the runner already has for each of these: read its help, its documentation and its source - the tree's
   files with the file tools, a page of the web with `web_fetch` where you are given the web. You run no form of your
   own: the engine runs yours once your items are built, and what it showed comes back to you where it does not hold.
2. Where it has them all, the form is all that is needed, and nothing is built for it. Where one is missing, give an
   item that adds the smallest thing that serves to what starts the tests: an argument, or a variable it reads, that
   has it print its tests, or run only those a file names. It asks the runner, or the code that registers the tests,
   each time it is asked: it never reads a list somebody keeps. The item's own tests show that it lists every test,
   runs what it is given and nothing else, and refuses a name it does not know.
3. Find what tests share that only one process may use - a port, a file, a database, a directory they write - and what
   has to run after something else. Make what has to run together one unit; or, where the tests can simply be given
   their own, give an item that does that.
4. Find the CI job that runs these tests. Give an item that makes it a matrix of {input.shards} jobs, numbered from 1,
   that each run their own part: where the job runs this tool, with `--shards {input.shards} --shard <its number>`
   after the command that runs the tests; where it does not, by what your form gives the runner, each job taking its
   part of the same list by one rule they all follow. Each job keeps every other step the job has, none is ended
   because another failed, and no test is left out of them all. Where other jobs wait for that job, or a check is
   known by its name, a job of that name stays: it waits for every job of the matrix, runs whatever they came to, and
   passes only where each of them passed. Where CI does not run these tests, give no such item, and say so in the
   summary.
5. Give as few items as the work needs, each sized to one builder's cycle, with its instructions, the paths it owns,
   what it reuses, creates and replaces, its tests or why its change affects none, and its definition of done, by the
   rule for a definition of done below, the run's base commit being `{input.orient.startCommit}`. Each item that
   changes a decision gives its class - its invariant, its one home, its sites, its searches, its universe, which
   answers every axis with its values or why it does not apply - and one that decides none says why in noClass. Reuse
   what the repository has. No item may need another's result, no file is under two items, and none owns
   `.harness-config/config.json`, which no agent writes. The form is written once every item is built, so no item's
   definition of done may ask for a run of the shards.

Where no way is safe, answer no form and no items, and say why: a person is asked then. Do that at once where
`{input.leg}` is no leg `.harness-config/config.json` declares, or is one that runs no tests, and where
`{input.shards}` is no whole number from 2 to 64.

## What to return

A summary a person who was not there can follow: how the tests are split, and what you read that shows it;
what has to be built, and what CI will do; or why there is no way, and what would give one. The form, or null. The
items, empty where nothing has to be built.

A machine checks the form and the items as you give your answer: what it finds wrong with either is told you here, in
this conversation, to put right in the answer you give again.

## A definition of done

{text.done}

## Issues that were there before

{text.issuesBefore}
