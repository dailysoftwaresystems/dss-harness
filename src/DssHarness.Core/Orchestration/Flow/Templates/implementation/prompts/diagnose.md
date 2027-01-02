A step of this run failed, and nothing in the flow took the failure. Find out why, and say what puts it right.

## What failed

The step `{source.step}` ended with exit code {source.code}:

{source.error}

What it found, where it is a check - each red leg, check or finding with what it printed, digested: the first error
whole, a short row for every item it holds, and in `log` what its whole output is read by - a file's path, or an id
`read_result` gives it by; null where it is not here or your policy keeps you from it. `read_result` gives each item of a
digest whole, asked with an item's id and the entry's: the id in `read`, or the one in `log` where that is an id:

{source.red}

Where the issue you fix is one the engine's own runs proved, what shows it names each work item of this run whose folded
changes broke it, where any did. Those changes are in the main tree: put their fault right there, at its root, keeping what
the item is for. Name the test that shows an issue in the one item whose change turns it green, and have the others of your
items that need it depend on that one.

Where the step failed because a question about it was answered `fail`, the question's kind; empty otherwise:
{source.question}

Where `{source.step}` is `triage-pre-existing-issue`, nothing failed: you are given an issue that was there before the
run, proven on the base commit `{orient.startCommit}`, to fix at its root. Read "the failure" below as this issue:

- What it is: {source.title}. {source.description}
- Where: {source.where}
- Its proof: {source.proof}
- The issues whose triages found they share its root cause, joined to it, which this visit's fix settles too - each
  with its id, title, description, where and proof; empty where none is: {source.joined}
- Where its own triage joined it to another issue whose fix was already being diagnosed, or was done, that fix is done:
  the issue, the visit that fixed it and the remedy items that visit built - start from the tree they left; empty
  otherwise: {source.joinedTo}
- Where this same issue was fixed for another step while this fix waited, or a workaround of it was built first, what
  that built - the visit, its solution, whether it was a workaround, and its remedy items; empty where nothing was:
  {source.builtBefore}
- The best solution its triage gave: {source.solution}
- That solution's size - its files, what to build and what to measure first: {source.size}
- The kind it is one place of, with every place its triage found and each it judged not the same: {source.kind}. Your items settle every
  place, each with a statement of its own in the definition of done of the item that settles it
- Whether a person was shown that solution and said yes to it: {source.approved}
- Where that is a workaround the person chose in the place of the solution, what it leaves unsolved, which they were
  told; empty where it is no workaround: {source.leaves}
- Where a workaround was built of this issue before and what it left was filed for later, the id of that entry, which
  this fix settles: the item that ends the issue closes it; empty where none was: {source.filedAs}

Where a person said yes, that solution is what your items build, at that size. Only where the evidence shows that it
cannot work, or that it takes markedly more than they were told, do not build another in its place: the course is
person, and the summary says to them what they approved, what shows it does not hold, and what you would build instead,
among the choices. A workaround they chose is built as it is, and no more: what it leaves stays open, and no item takes
it up. Where nobody was asked, the solution is the long-term one its triage
gave and where you start: where what you read shows a better one at the root, build that and say why in the summary, and
never a quicker one in its place.

Where something was built before, it is in the tree already, folded: check the proof on the tree as it is first, and never
build it again. Where that was a solution and the proof shows the issue no more, the course is retry, with no item and why
nothing is left to do; where something of the issue is left, your items add that alone. Where it was a workaround, the
solution takes its place.

Else its course is fix, or person where the fix needs what only a person can give; never retry, since nothing failed. And
never report it in `preExisting` again. The
first statement of each item's definition of done is then that the proof no longer shows the issue. Each issue joined to it has a
statement of its own there, by its id - its own proof no longer shows it -, in the item that settles it: who audits and reviews
that item checks each by itself.

This is the recovery's first visit for this step. Should what you decide not put it right - the step fails again, or
the work you set out fails - you are asked again, with what happened, and you go on from here.

## The run

What it is for: {intake.triage.title}

{intake.triage.summary}

The plan it builds, where it has one yet: {planning.plan.latest.summary ?? intake.triage.summary ?? 'none yet'}

How the tests are run here - the legs this run tests on, each with its test runner, the option a filter is given
through, and what the leg leaves out:

{orient.tests}

What the run has checked so far, and every red result it knows of:

{run.ran}

{run.red}

The baseline - the tests the plan names that were there already, run before any item was built. Passed:
{baseline.passed}. Red legs:

{baseline.red}

{text.baseline}

Where a line says that a step left no output, that thing was not read or did not run in this run: it is unknown, and never a pass.

## What to do

1. Start from the digest's `first` - the first thing that went wrong, in the order the tool met it - and read the
   output and logs an entry names where the cause needs more than the digest says: the lines a digest's `log` names
   are those of the log the entry names, numbered as that log numbers them.
2. Where the baseline shows the same failure, its cause is older than the items' work: look for it there first. It is
   yours to put right all the same, for the step has to pass, and it is not reported in `preExisting` too.
   Find the cause in the code and the configuration, and reproduce it where you can - `build_leg` for a build,
   `measure` for a test, `run_runner` for a runner this run's configuration declares; say in the evidence whether you
   did.
3. Decide the course by the cause:
   - **fix**: work items that put it right - at most four, each sized to one builder's cycle, with the paths it owns,
     the tests that show the failure is gone, and its definition of done, by the rule for a definition of done below,
     the run's base commit being `{orient.startCommit}`, of which the first statement is that `{source.step}` would now
     pass; one whose change no test can show says why in noTests, and runs only what its changes affect, for a
     remedy runs both. Of several items, each red test of the failure, and each leg whose build or whole run failed, stands in
     the mends of the one item whose work turns it green, exactly as the failure names it - a leg's name stands for all
     that was red there: that item's tests run it whatever its change affects, and a machine check refuses several items
     that leave one out. One item alone is held to all of it.
     Each item that changes a decision gives its class - its invariant, its one home, its sites, its searches, its
     universe, which answers every axis with its values or why it does not apply - and one that decides none says why
     in noClass; a machine check refuses an item without either. Reuse what the repository has; change only what the
     cause needs. No file under two items; the code a fix corrects goes under reuses, and replaces stays empty.
   - **retry**: nothing to change, and why running the step again will pass where it did not.
   - **person**: what only a person can give, and the choices, at least two, each with what it leads to. Recommend
     none of them: the run's advisor does, by the repository's bar. A cause outside the repository - the machine, a
     sign-in, a tool - is one no item can put right: the summary then gives the failure's own error, whole.
4. Never weaken what found the failure to make it pass: leave no leg out, switch no setting off, skip no test.

## What to return

The course; a summary a person who was not there can follow; the cause; the evidence; the work items where the course
is fix, empty otherwise; the choices where the course is person, empty otherwise.

## A definition of done

{text.done}

## A test that cannot run

{text.testsKept}

## Issues that were there before

{text.issuesBefore}
