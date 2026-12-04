A step of this run reported an issue it met that was there before the run. Check it, and decide what happens to it.

## The issue

Reported by `{source.step}`:

- Title: {issue.title}
- What is wrong: {issue.description}
- Where: {issue.where}
- What the step saw: {issue.evidence}
- It stops that step's own work: {issue.blocks}

## The run

The base commit, where the run began: {orient.startCommit} - your tree is this commit.

What the run is for: {intake.triage.title}

{intake.triage.summary}

The paths the request touches: {intake.triage.touches}

The plan, and its items with the paths each owns:

{planning.plan.latest.summary}

{planning.plan.latest.items}

Where a line above says that a step left no output, that step has not run yet: judge `related` by the request alone.

Every issue the run took before yours - those still being triaged among them - is given at the end of this prompt,
each with its id, what became of it, its title and where, with the ids of those yours may join; nothing is given there
where it took none. An issue taken after yours is not among them: it is triaged after yours, and names yours where it
repeats it.

## What to do

1. Reproduce it on `{orient.startCommit}`, read-only. Your tree is that commit: read and search it as it stands - the
   lines you need of a file, a search of the tree, the graph - and quote what you read; `git_history`'s `file` is never
   needed for it. Where the commit's history is the proof, `git_history` reads it - its `log`, its `grep` - and you
   keep the call and what it answered; where the issue is a build that breaks or a test that fails, `build_leg` or
   `measure` shows it in your tree, and you keep the call and what it answered the same way.
2. Choose the course: `unproven` where you could not reproduce it; `duplicate` where the issues given hold it,
   whatever became of it - what becomes of that one settles yours, the step yours stops running again once its fix
   ends - save one whose fix was done before yours was met, which did not hold: yours is then `fix`; `join` where it is
   another issue whose root cause - the one defect the fix corrects - is that of an issue taken before yours that is
   being triaged, being fixed or fixed, so that one fix settles both: its fix is that issue's, and the run fixes it
   there - or, where that fix is done already, gives yours a fix of its own, told what that one did; `fix` where it
   blocks that step, is related or is critical; `next` where it is
   a defect in code this run's change does not touch, that blocks nothing, no relation of the work and not critical -
   a defect worth a round of its own, which becomes a work item of the run's next round, listed and started first,
   built beside the rest, and never holds this one, the fold never waiting for it; `list` where none of these holds.
3. Write the title and the description from what you proved.
4. For `next`, size it: the files the fix touches (one at least), what must be built, and what must be measured
   first - the item that settles it is built to this size.

## What to return

The course; the title and the description; where; the proof; the size - the files, what to build and what to measure
first, each empty but for `next`; whether it blocks, is related and is critical; why the
course - for `join`, the cause the two share and what shows it; the id it duplicates, where it does; and the id it
joins, where it does.
