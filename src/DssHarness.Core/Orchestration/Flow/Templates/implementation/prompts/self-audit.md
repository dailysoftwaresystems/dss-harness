Audit this round of the run. It says it is finished.

## What was asked

{input.request}

Where nothing stands above this line, the run's prioritiser chose the work. Triage's summary of it:
{intake.triage.summary}

What the request itself asked to have refactored, rewritten or created again: {intake.triage.rebuilds}

Everything else was to be built on what the repository has: each item names what it reuses, what it creates and what
it replaces.

## What the run says it did

The plan: {planning.plan.latest.summary}

The plan's definition of done, which this round is held against statement by statement:

{planning.plan.latest.done}

Its items:

{planning.plan.latest.items}

This is round {iteration}. This round's work items, as its plan check passed them: the plan's in round 1, the last
audit's after that, with any a change of plan added:

{item-check.items}

Where this is past the first round, the item audit searched the data for what these items' classes decide, before they
were built. Its findings, with the sites it found that the items' site lists lacked and the cells of their universes
they left out:

{item-audit.latest.findings}

{item-audit.latest.closure}

Where a line says that the item audit left no output, it was skipped in the first round, whose items were the plan's
own and were audited with the plan; or it failed, or a person had it passed over, and what it would have found is
unknown - say so under unverified, never as a pass.

The work is in the main tree, committed, as your tree holds it - the main tree's `HEAD` as your step started;
`git_history` shows all of it, its `diff` from `{orient.startCommit}` to `HEAD`.

## What the engine recorded

- What was checked, and how each check ended:

{run.ran}

- What was not checked:

{run.notRun}

- What is known to be red - each red test a test step ran again after its leg, saying whose it was proved to be: at a
  work item's step, the item's own, red without the item's changes too (and, where one is proved, which other item broke
  it), a result that changes from run to run, or one that could not be told; at the gate, which work items selected it
  and how it came out in each one's own run, the one item whose changes alone broke it where one is proved, red only in
  the combined code where each item passed it alone, or selected by no item. One red without its item's changes too
  went to no item's repair, nor did any the gate found: they are yours to judge, and one that was there before the run
  goes to the triage:

{run.red}

- The gate on the main tree: the tests the run's work affects, or every test where the run's input finalTests says
  all (it is `{input.finalTests}`). Passed: {gate.passed}. Red legs:

{gate.red}

- The baseline: the tests the plan names that were there already, run before any item was built. Passed:
  {baseline.passed}. Red legs:

{baseline.red}

{text.baseline}

- The mutation sweep, which proves the tests can fail. Passed: {mutations.passed}. Arms that are not as they should be:

{mutations.red}

- The registry's checks on the round: {round-checks.findings}
- What the review loops left: {run.leftover}
- What was assumed without asking a person: {run.assumptions}
- Every class record the run's items closed, gathered - each item's, whole, as its newest closure check judged it:

{run.closure}

- The homes the run touched often enough to name, with how often:

{run.hotspots}

- The issues this run owes its next round, each with its id and its size - the files its fix touches, what must be
  built, and what must be measured first:

{run.nextRound}

- Every issue that was there before the run that the run has taken, each with its id, what became of it, its title
  and where; empty where none is:

{run.preExisting}

{text.fixes}

Where a line says that a step left no output, that thing was not read or did not run in this run: it is unknown, and never a pass.
Name it under unverified; it is a finding only where the line says the step failed, not where it was skipped - and
never of the baseline, whose failing to run is no part of what was asked: it is unverified alone.

## What to do

1. Hold the request, the plan's definition of done and each item of this round against the tree, statement by
   statement: is each part there, and is it what was asked? A statement that does not hold is a finding, even where the records name it as left, but for an item a person
   skipped.
2. Look for what was left out without being said. An item a person chose to skip shows above among what was not
   checked: it is not a finding and gets no work item.
3. A red gate, an arm of the sweep that is not as it should be and a finding of the registry's checks are findings,
   and so is each finding of the item audit above that the tree does not settle: a site it found that still decides on
   its own, a cell of the universe still left out. Give every finding a work item that repairs it, unless only a
   person can: say so in the finding, and give it no item. A red test of the gate is a finding even where the baseline
   shows the same failure: say so in the finding and in its item, whose builder then looks for a cause older than
   the items' work, and do not report it in `preExisting` too.
4. Read the class records above for a class left open: a diff that touches one site and whose closing names a case -
   one format, one target, one form - instead of a universe; the same theme in earlier commit subjects of the run
   (`git_history`'s `log` from `{orient.startCommit}` shows them); a path among the hotspots above; a pin that lists
   the reported case by hand. Disprove it where you can - search the data across every tier, format and file kind and
   compare what you find with the records, and measure two cells of the universe the pin does not name, plus the
   optimised form, with `measure` on each leg and reference it reaches - and where you cannot, a site still
   deciding the same thing, or a neighbour that fails, is a finding, green or not, and gets a work item.
5. Each issue the run owes its next round, listed above, becomes a work item of that round, listed and started first,
   built beside the rest - no other item may need its result. Make it one built to the issue's size - the files its
   fix touches among the paths it owns, what must be built and measured first in its instructions - with its class,
   for it is a defect too and the plan's rules of a class apply to it, or, where its fix decides nothing, why in
   noClass; and name the issue it settles in `settles`, by its id exactly. The round's check refuses a round whose
   items leave one unsettled, and the rounds do not end while one is.
6. Say unverified of what you could not verify.

## The tests a work item names

Each item names the tests its change affects in tests, one unit to an entry - the test classes that test what it
changes, the tests it writes among them - each written in what every leg's test runner takes after its filter option;
or, where its change affects no test, leaves tests empty and says why in noTests. The items you give are a later
round's: they run what their changes affect and the units they name, together. This run's affectedFrom, for the
plan's items, is `{input.affectedFrom}`:

{text.affected}

The legs this run tests on, each with its runner, the option a filter is given through, and what the leg leaves out:

{orient.tests}

What this run's record of affected tests kept, item by item - what each leg chose, each doubt, and each change the
read in full that reached no test, with what it reached:

{run.affected}

A unit may name only tests that are there or that the item writes, and none a leg leaves out. Judge each change that
reached no test, beside changes that reached one: where it reaches code a test reads, or adds a behaviour no test
pins, that is a finding, and the work item that repairs it names the tests. A noTests whose reason does not hold is a
finding too.

## What to return

Whether the round is clean, which is true exactly when you give no work item; the findings; what you could not
verify; and the work items of a further round, shaped as the plan's items are, as many as the findings need: each sized to one
builder's cycle, never more and never a sliver of one, each with its own definition of done - statements a check can
answer one by one, by the rule for a definition of done below, the run's base commit being `{orient.startCommit}`, the
first of them the finding it settles - and each that changes a decision with its classes - each
universe answering every axis with its values or why it does not apply - or saying why in noClass where it decides none. An item that settles an issue the run owes names it in `settles`. Each takes a name no work item of this run has had, in this round or an
earlier one: the run knows a work item by its name, and keeps its tests and its updates under it, so a further item
named as one already built would stand in that item's place - a follow-up to an item is a work item of its own, named
for what it settles. Where the item audit found a site an item's class lacked or a cell its
universe left out, the item that settles it carries the class whole: its site list extended by what the audit found.

## A definition of done

{text.done}

## Issues that were there before

{text.issuesBefore}
