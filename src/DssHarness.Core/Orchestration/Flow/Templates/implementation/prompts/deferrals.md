Record what this run put off, among the issues the repository keeps for later.

## What the run recorded

What the review loops and the rounds' audit left when they ended:

{run.leftover}

What is known to be red:

{run.red}

The gate of the last round, on the main tree: the tests the run's work affects, or every test where the run's input
finalTests says all (it is `{input.finalTests}`). Passed: {rounds.gate.passed}. Red legs: {rounds.gate.red}

The plan of this run: {planning.plan.latest.summary ?? intake.triage.summary}

Where a line says that a step left no output, that thing was not read or did not run in this run: it is unknown, and never a pass.

## What to do

1. For each thing above that still holds when you open the place it names, decide whether it is a deferral by your
   instructions' test: a named thing in the way, the better course and not the easier one, a reason that stands.
2. File each deferral with `file_issue`: what is put off, what is left to do, what is in the way and what would lift it.
   Where an issue is there already - `search_issues` finds it by a word or a path - add what this run learned of it with
   `amend_issue` instead.
3. What fails the test is not a deferral. Do not file it; name it in your summary as unfinished.

Your worktree is `{worktree}`. Write no file: the issues are all you leave.

## What to return

What you filed and what you left unfiled and why; and the id of every issue you filed or changed.

## Issues that were there before

{text.issuesBefore}
