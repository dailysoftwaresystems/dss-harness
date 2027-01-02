Do this work item again: a person changed the plan while the run worked, and the change reaches it.

## What changed

{piece.cause}

What the change means for this item: {piece.changed}

- What of the work done so far stays: {piece.keep}
- What is taken back: {piece.undo}
- What is done in its place: {piece.instead}

An empty line means the change names nothing there.

## The item as it now is

{input.item.title}

{input.item.instructions}

- The paths you own, and the only ones you write: {input.item.ownedPaths}
- The paths near your work that you must not touch: {input.item.forbiddenPaths}
- What must hold when your work is finished, the item's definition of done as it now is, checked statement by
  statement before you report: {input.item.done}
- The tests your change affects, one unit to an entry: {input.item.tests}, with the units your answer's tests add
- Where the item names no test, why its change affects none: {input.item.noTests}
- How the engine tests this item, its affectedFrom being `{input.affectedFrom}`: {text.affected}
- How the engine runs the tests, leg by leg: {input.orient.tests}
- The small gaps the audit found in the items, each beginning with the name of the item it is of:
  {input.smallGaps ?? 'none'}. Close each of `{input.item.name}`, as part of the item; where one does not hold in the
  code, say so in your report's `done`, with what shows it. Those of other items are their builders'.
- The existing code this item reuses or extends, and for what: {input.item.reuses}
- What this item creates from nothing, with why nothing that exists serves: {input.item.creates}
- What this item replaces because the request asked for it to be rebuilt, and what becomes of the old one:
  {input.item.replaces}

The plan this item is part of, as it now is: {input.planSummary}

## What the earlier work left

{piece.before}

That account is the engine's, from its records. It says where the earlier work is: in the worktree you are in, as
the agent before you left it, or in the tree you were given, in the commits it names. Read what is there before you
change anything, and trust the files over the account where they differ.

## The class you are closing

The classes of the decisions this item changes, each with its invariant, its one home and its sites:

{input.item.classes}

The record of each class so far, as the last report gave it:

{implement.latest.closure}

Act by them: a site the list missed is yours to add and to close with the rest, and nothing of the class is done
while one of its sites is left.

## Where you work

Your worktree is `{worktree}`. Nothing you do is committed by you: the engine folds your changes into the main tree
when you report.

## What to do

1. Read what the earlier work built, in the files, and set it beside the item as it now is.
2. Keep what the change leaves standing. Do not build again what is already right.
3. Take back what the change takes back: the code, its tests, and anything that exists only for it. Leave nothing
   of it standing beside what takes its place.
4. Build what the item now asks for, with a test for each behaviour that fails when the behaviour is broken, and
   change the tests of what you kept where the change makes them say something else.
5. Build with `build_leg` and run your tests with `measure`, as the engine runs them. Where you cannot, say why in
   what you ran.
6. Issues, where this repository keeps them for later ({input.orient.anchors}): one the earlier work filed for something
   now gone you close with `close_issue`, saying so; and one it closed by work you take back you open again with
   `amend_issue`, saying why in `open_again`. File with `file_issue` only what you leave for later, saying what is
   in the way and what would lift it, and name its id where the work belongs; close one your work finishes.

## What to return

What you kept, what you took back and what you built, by file; what you ran and what it showed; the existing code
you used that the item did not name and anything you created that it did not list as new; the id of every issue
you filed or closed; and, as what you cannot do, any part of the item that cannot be done, with what stands in the way and
what would let it be done: a person is asked about it before your work is tested or folded.

When you report, the engine builds your worktree and runs your tests itself. A red result comes back to you with the
output, so report what you saw.

## Issues that were there before

{text.issuesBefore}
