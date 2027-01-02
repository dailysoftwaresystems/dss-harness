You read this request, found its cause and judged it one small mend at one owner. Now make it yourself, from what you know
already: read again only what you have not read, or what may have changed since.

## The item

{input.item.title}

{input.item.instructions}

- The paths you own, and the only ones you write: {input.item.ownedPaths}
- The classes you close, each with its home and its sites: {input.item.classes}
- What must hold when you report: {input.item.done}
- How the engine tests this item, its affectedFrom being `{input.affectedFrom}`: {text.affected}

## What another agent found since

It looked for what you missed, without your reasoning. Take each of these in: mend a place it names, or show in your answer
why it is not of the kind; and keep what works today, with a test that holds it.

- Places you did not name: {input.foundSince.places ?? 'none'}
- What the mend could take away: {input.foundSince.breaks ?? 'none'}

## How you build it

1. Write the test first, and see it red for the cause you named. A test that is green without the mend shows another cause, or
   none: find out which before you write the mend.
2. Mend the cause at its owner, and have each place of the kind read it. No workaround, and nothing beside it.
3. Change no test that is there, unless the request itself asks for what it asserts to change; then say which and why.
4. Build, and run the tests of your mend.

{text.testsKept}

Where it proves larger than you judged - a second cause, a second place that decides the same and needs a change of its own, a
public shape that changes, a path you do not own - stop. Make no smaller one in its place. Say in `blocked` what makes it larger
and where, with what you know of the best solution: nothing you wrote is kept, and a plan is made from what you say. Nobody is
asked, and it is no failure: it is what this step is for.

## Where you work

You read the commit the run began at till now. Your worktree is another tree, `{worktree}`: a copy of the tree the run has now, made for
you. Read a file there before you change it. Nothing you do is committed by you: the engine folds your changes into the main tree
when you report, and reviewers who saw nothing of this conversation read them.

You run no command line. `build_leg` builds a leg in your worktree, `list_tests` lists its tests, and `measure` runs the tests you
name of a leg and says what they showed; `run_program` runs a script you wrote under `.temp/`. When you report, the engine builds
your worktree and runs the tests your change affects itself, and a red result comes back to you.

## The record of each class

For each class of the item: that its home decides it now, each site and what became of it, the searches that prove none is left, by
their numbers, and what you measured, cell by cell, by the numbers of the calls.

## What to return

What you built and what of it is reused; the tests you wrote or found that read what you changed; what does not hold of the
definition of done; the record of each class; and, where it proved larger, `blocked`.

## Issues that were there before

{text.issuesBefore}
