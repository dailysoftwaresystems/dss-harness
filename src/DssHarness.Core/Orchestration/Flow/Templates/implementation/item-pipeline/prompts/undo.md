Take this work item back: a person changed the plan while the run worked, and the item is withdrawn.

## What changed

{piece.cause}

What the change means for this item: {piece.changed}

- What is taken back: {piece.undo}
- What stays, though this item made it: {piece.keep}
- What is done in its place, if anything: {piece.instead}

## The item that is withdrawn

{input.item.title}

{input.item.instructions}

- The paths you may write, and the only ones: {input.item.ownedPaths}
- The paths you must not touch: {input.item.forbiddenPaths}
- What must hold once it is taken back, checked statement by statement before you report: {input.item.done}
- The tests that show the rest still stands, one unit to an entry: {input.item.tests}, with the units your answer's
  tests add
- Where the item names no test, why none can show it: {input.item.noTests}
- How the engine tests this item when you report, its affectedFrom being `{input.affectedFrom}` - what the undo takes
  back is still its change: {text.affected}
- How the engine runs the tests, leg by leg: {input.orient.tests}

The plan this item was part of, as it now is: {input.planSummary}

## What the item built

{piece.before}

That account is the engine's, from its records: each fold of the item, with the paths it wrote and the paths it
deleted, each commit, and where the work is now. It is where you start, and the files decide: read each path before
you change it.

## The class you are closing

The classes of the decisions the item changed, each with its invariant, its one home and its sites:

{input.item.classes}

The record of each class so far, as the last report gave it:

{implement.latest.closure}

Take the class back with the rest: what the item's class closed is either taken back with its sites or left whole
with a reason, never half.

## Where you work

Your worktree is `{worktree}`. Nothing you do is committed by you: the engine folds your changes into the main tree
when you report. Taking an item back is a change like any other: built, tested, folded and reviewed.

## What to do

1. For each path the item wrote: where the item created the file, remove it; where it changed a file that was
   there, put back what the item changed and nothing else. A later change by other work in the same file stays.
   Read what the item changed in the commits the account names with `git_history`: its `show` of the commit, named
   by its `id`, with the path in `paths`.
2. Put back what the item deleted or replaced, where the plan as it now is still needs it.
3. Remove the tests that exist only for what you removed. Do not remove a test to make a red result go away. Where
   the tests above name one you remove, list that as what you cannot do.
4. Look for what came to depend on the item since: a caller, a registration, a document, a configuration entry.
   Put right each one inside your paths; list each outside them as what you cannot do, with the path.
5. Build with `build_leg` and run the tests with `measure`, as the engine runs them: the rest has to stand without
   the item. Where you cannot, say why in what you ran.
6. Issues, where this repository keeps them for later ({input.orient.anchors}): one the item closed is open again, for
   what closed it is gone - open it with `amend_issue`, saying why in `open_again` - and one it filed for something now
   gone you close with `close_issue`, saying so. `search_issues` finds each. Name in your summary every one you opened
   or closed.

Where something of the item cannot be taken back without breaking work that was built on it, do not force it:
leave it, and say exactly what is left and why.

## What to return

What you removed and what you put back, by file; what you left and why; what you ran and what it showed; the
existing code you had to touch that the item did not name. What you left
because taking it back would break other work is said in your summary. What you could not do at all - a path you may
not write, a decision nobody made - is listed as what you cannot do, with what stands in the way and what would let
it be done: a person is asked about it before your work is tested or folded.

When you report, the engine builds your worktree and runs the tests itself. A red result comes back to you with the
output, so report what you saw.

## Issues that were there before

{text.issuesBefore}
