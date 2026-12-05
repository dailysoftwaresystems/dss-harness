Build this work item.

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

Hold to these lists. Where you find existing code the plan missed that does what you were about to write, use it and
say so in your report. Create nothing the second list does not name without looking for it first, and leave nothing
you replace standing beside its replacement.

The plan this item is part of, for context: {input.planSummary}

## Where you work

Your worktree is `{worktree}`. It is a copy of the tree made for you; other items are being built in other copies at
the same time. Nothing you do is committed by you: the engine folds your changes into the main tree when you report.

## How the engine runs your tests

The legs it tests on, each with its test runner, the option your units are given through, and what the leg leaves
out:

{input.orient.tests}

## The class you close

For every class of your item, before you edit: read its invariant, its one home and its site list below, and check
them in the code; a site the list missed is yours to add, searched by the data (the kind, the key, the diagnostic,
the literal) across every tier, format and file kind, not the file you saw it in. More than one site means you
consolidate: the home decides, every other site reads it, the duplicates are deleted in this item. Patching one site
of several is never done. Your test is table-driven over the universe the class names - every value of each axis it
says applies that a test can range over: its kinds, formats, entry points, tiers, forms and directions, and each
further axis a test can - not over the reported case, so a value added to the vocabulary later is covered the day it
lands. The targets and the configurations it says apply are no rows of a table: the pin covers them by running on each
leg and in each configuration, as the gate runs it on the legs and `measure` on a leg in a variant. Where this
repository keeps mutation arms, your arm mutates the home. Before you report, sweep the neighbours: the same invariant at the other cells, the opposite direction, and the optimised form
of the same source as `closure.md` names it, on each leg and on each reference separately; fix every failure in this
item. A cell you cannot measure is named unmeasured, with the reason. Your report carries the record of each class:
invariant, home, sites before and after, the searches, the universe covered, the pin, the arm, each neighbour and
its measurement, and the closing claim, which names the universe and never the case. Nothing is folded without the
record. Beside the record, your answer's `arms` lists every arm the record names, and no other - the item's own
sweep runs those alone, on the bytes your fold lands as, and none where the list is empty; the check before the fold
refuses a list that is not the record's arms. That check reads your answer as you give it, over your tree as it then
stands: what it finds wrong with the record is told you here, in this conversation, to put right in the answer you
give again.

## How you measure

You run nothing of your own: you build and test through the engine's tools, each run as the engine runs a leg, in the
tree you work in. `build_leg` builds the legs it names and tests nothing - a proof that what you wrote builds, naming
each unit that does not. `measure` takes the leg, its variant, the filter and the cell you are measuring, runs those
tests of that leg, and answers what they showed, a red leg's answer holding the digest of what it printed. `run_runner`
runs a runner this run's configuration declares, where it declares one, with the values you give its action's inputs.
The mutation sweep is the engine's: it runs your arms once your work is folded. Your record's `measuredBy` cites the id
of the call that measured, and its `result` is what that call answered for that cell: `passed` where it passed,
`failed-fixed` where it failed and you fixed it in this item. A fix is shown, never said: after you fix a failed cell,
measure it again - the same leg, variant, filter and cell - and the check holds the cell to the newest call of that
measurement, which must answer passed, for `passed` and `failed-fixed` alike; your record may still cite the call that
failed. Only a leg this run's configuration declares is measured; a reference that is no declared leg - a tool, a
service, another implementation - is named unmeasured, with the reason, and so is a cell the tool answers unmeasured.

## What to do

1. Read the instructions and the code around what you will change.
2. Build it, with a test for each behaviour that fails when the behaviour is broken.
3. Build with `build_leg` and run your tests with `measure`, as above. Where you cannot, say why in what you ran.
4. Work to your item's definition of done: nothing is finished while one of its statements does not hold, and part
   of an item is never reported as the item.
5. This repository keeps an anchor registry of deferred work: {input.orient.anchors}. Where true and you leave something
   for later, file one row for it in the rows directory your run context names, and cite its id where the work
   belongs. Where false, file no row.

## What to return

Fill each member of the answer as its description says. Where part of the item cannot be done, do the rest and list
that part as what you cannot do.

When you report, a person is first asked about anything you could not do; then the engine builds your worktree and
runs your tests itself. A red result comes back to you with the output, so report what you saw.

## Issues that were there before

{text.issuesBefore}
