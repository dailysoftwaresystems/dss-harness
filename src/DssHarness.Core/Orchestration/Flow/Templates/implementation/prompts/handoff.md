Write the handoff of this run: the document the next run, and the people who follow the work, read first.

## Where it goes

`{input.handoff}`, in your worktree `{worktree}`. Read what the file holds, then replace it: it is the state of the
work now, not a log.

## What the run recorded

- The work: {intake.triage.title}
- What it was: {intake.triage.summary}
- The plan: {planning.plan.latest.summary ?? intake.triage.summary}
- What was checked, and how each check ended:

{run.ran}

- Where the commits stand: {run.commits}
- What was not checked:

{run.notRun}

- What is known to be red:

{run.red}

  An id there that `read_result` reads by is for your own reading, in this step alone: write none of them down.

- What the review loops and the rounds' audit left:

{run.leftover}

- What the last round's audit found, which no later step settled: {rounds.self-audit.latest.findings}

- What was assumed without asking a person:

{run.assumptions}

- The gate of the last round. Passed: {rounds.gate.passed}
- The mutation sweep of the last round. Passed: {rounds.mutations.passed}
- What was put off, where the repository keeps a registry: {deferrals.summary}
- The issues found that were there before the run, each with its id, what became of it, its title and where: {run.preExisting}

  Those ids are this run's alone, and another run gives them to other issues: write each issue by its title and where it is.

  One said to be fixed, and closed when its fix's last steps end, is fixed: say so, by its commit. The run closes it
  itself, so it is never left to do, and settling what became of it is no next step.

The run commits this handoff after this step, and then pushes, where the repository has a remote (it has one:
{orient.hasRemote}). So write of the push as it stood when you wrote.

Where a line says that a step left no output, that thing was not read or did not run in this run: it is unknown, and never a pass.

## What to write

1. Where the work stands: what this run built, on which branch, and what state the tree is in. Of branches, commits
   and what was pushed, write only what the line above on the commits says. Your own worktree is on no branch, by
   design, and does not show the main checkout's: that no branch is named there says nothing of the work, and no
   branch has to be made for it.
2. Where it has to get: what the request asked that is not there yet, including any work item a person chose to skip;
   and each issue listed above as found before the run and left.
3. What comes next, in order, with the reason for the order.
4. What else is under way: only what the old handoff, the backlog or the tree shows still stands; none, where nothing
   does.
5. What was assumed, for a person to confirm or correct.

Say of each claim what it rests on - a result this run recorded, a file you read, or your own conclusion - and name
what was not run.

Where the run named a backlog (`{input.backlog}`; an empty name means none), add what the review loops and the audit
left to that file, in the form its entries take, leaving out what was filed as an issue. Where it named none, put it in
the handoff.

## What to return

What you wrote and where. You file no issues in this step.

## Issues that were there before

{text.issuesBefore}
