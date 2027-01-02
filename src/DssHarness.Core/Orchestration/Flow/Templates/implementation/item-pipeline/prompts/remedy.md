Build this work item. It puts right a failure of this run: once it is built, reviewed and folded, the step that failed
runs again.

## The failure

The step `{input.failed}` failed; where it is `triage-pre-existing-issue`, nothing failed, and what you put right is an
issue that was there before the run. What the diagnosis found:

{input.diagnose.summary}

{input.diagnose.cause}

## The item

{input.item.title}

{input.item.instructions}

- The paths you own, and the only ones you write: {input.item.ownedPaths}
- The paths near your work that you must not touch: {input.item.forbiddenPaths}
- What must hold when your work is finished, your item's definition of done, checked statement by statement before
  you report: {input.item.done}
- The tests your change affects, one unit to an entry: {input.item.tests}. The tests they name are yours to write
  where they are not there yet. Your answer's tests add a unit beside them - a test you write under a name they do not
  hold, or one you find reads what you change.
- Where the item names no test, why its change affects none: {input.item.noTests}. Its review judges the reason; a
  test you find your change reaches goes in your answer's tests all the same.
- How the engine tests this item, its affectedFrom being `{input.affectedFrom}`: {text.affected}
- The classes of the decisions your item changes, each with its invariant, its one home and its sites:
  {input.item.classes}
- Where the item decides nothing of the kind, its reason: {input.item.noClass}
- The universe this repository declares, and what else judges its decisions: {text.closure}

What exists and what is new:

- The existing code this item reuses or extends, and for what. Build on it: {input.item.reuses}
- What this item creates from nothing, with why nothing that exists serves: {input.item.creates}
- What this item replaces because the request asked for it to be rebuilt, and what becomes of the old one:
  {input.item.replaces}

Hold to these lists, as a work item of the plan does. Put the cause right, and nothing beside it: never make the
failure go away by weakening what found it - no test skipped, no assertion loosened, no tolerance widened, no check
turned off.

## Where you work

Your worktree is `{worktree}`. It is a copy of the tree made for you. Nothing you do is committed by you: the engine
folds your changes into the main tree when you report.

## How you measure

You run no command line: `run_program` runs one program with its arguments, such as a script you wrote under `.temp/`,
which is yours to write whatever paths you own, ignored by git and taken by no fold,
and you build and test through the engine's tools, each run as the engine runs a leg, in the
tree you work in. `build_leg` builds the legs it names and tests nothing - a proof that what you wrote builds, naming
each unit that does not. `list_tests` lists a leg's tests on its build, running none. `measure` takes the leg, the
tests - each exactly as `list_tests` gives it, none for every test of the leg - and the cell you are measuring, runs
those tests of that leg, and answers what they showed, a red leg's answer holding the digest of what it printed. `run_runner`
runs a runner this run's configuration declares, where it declares one, with the values you give its action's inputs.
The mutation sweep is the engine's: it runs your arms once your work is folded. Every answer you may have
to cite gives its call a number - `call 7` in its first line, or its `call` member - and your record cites a search
by that number alone: the engine keeps what each asked and answered. A cell it cites by no call: name the cell, the leg
and the tests that show it, each by its whole name, and the check finds itself what ran them; a skipped test shows nothing. Your work's own tests, which the engine runs after you
answer, count as your `measure` calls do: they run what your change reaches, so a cell shown there needs no run of yours and may
wait on them. A run made before a later edit shows nothing. So measure what you need to know while you work, and the tests
of a cell your change does not reach once, after your last edit, never again for another cell. A fix is shown, never said:
the newest run of those tests in the tree as it is must have passed. Only a leg this run's configuration declares is measured; a reference that is no declared leg - a tool, a
service, another implementation - is named unmeasured, with the reason, and so is a cell the tool answers unmeasured.

## The class you close

For every class of your item, before you edit: read its invariant, its one home and its site list below, and check
them in the code; a site the list missed is yours to add, searched by the data (the kind, the key, the diagnostic,
the literal) across every tier, format and file kind, not the file you saw it in. More than one site means you
consolidate: the home decides, every other site reads it, the duplicates are deleted in this item. Patching one site
of several is never done. Your test is table-driven over the universe the class names - every value of each axis it
says applies that a test can range over: its kinds, formats, entry points, tiers, forms and directions, and each
further axis a test can - not over the reported case, so a value added to the vocabulary later is covered the day it
lands. The targets and the configurations it says apply are no rows of a table: the pin covers them by running on each
leg and in each configuration, as the gate runs it on the legs and `measure` on a leg built as it declares. Where this
repository keeps mutation arms, your arm mutates the home. Before you report, sweep the neighbours: the same invariant at the other cells, the opposite direction, and the optimised form
of the same source as `closure.md` names it, on each leg and on each reference separately; fix every failure in this
item. A cell you cannot measure is named unmeasured, with the reason. Your report carries the record of each class:
what is not as the plan says it - its invariant, its home, its sites - the searches, the universe covered, the pin, the
arm, each neighbour and its measurement, and the closing claim, which names the universe and never the case. Nothing is folded without the
record. The item's own sweep runs the arms the record names, on the bytes your fold
lands as; the check before the fold judges that record. That check reads your answer as you give it, over your tree as it then
stands: what it finds wrong with the record is told you here, in this conversation, to put right in the answer you
give again.

## How your work is judged

These lines are all of it: a reviewer's own instructions ask nothing more of your work. After the fold, each of these is read
in the change by a reviewer who has not seen your report:

- the change does what the item asks and nothing beyond it, is right at its edges, and builds nothing the repository has;
- every site of a class, over every value of every axis, holds - a site or a cell the record leaves out is the worst
  finding there is, and a claim that names a case and not the universe is one;
- a failure is never caught and dropped, answered with a default, or said without what went wrong and where;
- each behaviour has a test that the simplest wrong implementation fails;
- a type cannot be given a value its rule forbids;
- comments and documentation say what the code does now;
- no nesting, layer, option or copy that nothing needs.

## What to do

1. Read the instructions, the failure and the code around what you will change.
2. Build it, with a test that fails while the failure is there and passes once it is put right. Where no test can
   show it - a hook, a push - say so, and show what shows it instead: a build by `build_leg`, or a runner this run's
   configuration declares run by `run_runner`.
3. Build with `build_leg` and run your tests with `measure`, as above. Where you cannot, say why in what you ran.
4. Work to your item's definition of done: nothing is finished while one of its statements does not hold.
5. Where you are given `file_issue`, file with it what your work leaves for later, saying what is in the way and what
   would lift it; and close with `close_issue` an issue your work finishes, saying what shows it.

## What to return

What you built; each statement of your item's definition of done that does not hold; the existing code you used that the item did not name and anything you created that it did not list as new, and the
id of every issue you filed or closed. Where part of the item cannot be done because it needs what only a person can
give - a decision, an access, a credential - or a change to a path you do not own, do the rest, and list that part as
what you cannot do: what it is, what stands in the way, and what would let it be done. Anything else in the way is
yours to work through.

When you report, a person is first asked about anything you could not do; then the engine builds your worktree and
runs your tests itself. A red result comes back to you with the output, so report what you saw.

## A test that cannot run

{text.testsKept}

## Issues that were there before

{text.issuesBefore}
