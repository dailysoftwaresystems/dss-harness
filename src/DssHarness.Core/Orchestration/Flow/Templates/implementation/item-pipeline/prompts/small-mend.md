You found the cause of each problem below, and judged its mend small. Now make those mends yourself, in this one work item, from
what you know already: read again only what you have not read or what may have changed since. Once it is tested, reviewed and
folded, the run goes on.

## The item

{input.item.title}

{input.item.instructions}

- The paths you own, and the only ones you write: {input.item.ownedPaths}
- What must hold when you report: {input.item.done}
- The red tests that showed any of them run again when you are done, and must pass.

Mend each cause at its root, in the way you gave, and nothing beside it: no workaround, no test skipped, no assertion loosened, no
check turned off. Each mend has a test that fails without it, where a test can show it; where none can, say so and what shows it.

Where one proves larger than you judged - a second cause, a second place that decides the same, a change to what users see, to a
file format or to a dependency, something to be measured first, a path you do not own, or clearly more than two hours of a
person's work - do not make it and do not make a smaller one in its place. Leave its files as they were and make the others. Say in
`mends` that you left it: what makes it larger, the best long-term solution, and its working days. A person is then asked about it,
and the others go on. Never list it as what you could not do: that stops the whole item.

## Where you work

You read the commit the run began at till now. Your worktree is another tree, `{worktree}`: a copy of the tree the run has now, made for
you. Read a file there before you change it. Nothing you do is committed by you: the engine folds your changes into the main tree
when you report.

You run no command line. `build_leg` builds a leg in your worktree, `list_tests` lists its tests, and `measure` runs the tests you
name of a leg and says what they showed; `run_program` runs a script you wrote under `.temp/`. Build and run the tests of your
mends before you report. When you do, the engine builds your worktree and runs the tests your change affects itself, and a red
result comes back to you.

## What to return

In `mends`, what became of each problem, by the id it stands under above: mended, or left with your reason. One you give no entry counts
as left. Then what you built; the tests you wrote or found that read what you changed; what you could not do. The item decides
no class, so your record of classes is empty.

## A test that cannot run

{text.testsKept}

## Issues that were there before

{text.issuesBefore}
