A step of this run failed, and nothing in the flow took the failure. Find out why, and say what puts it right.

## What failed

The step `{source.step}` ended with exit code {source.code}:

{source.error}

What it found, where it is a check - each red leg, check or finding with what it printed, digested: the first error
whole, the next distinct to four, and where its whole output is:

{source.red}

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

Its course is fix, or person where the fix needs what only a person can give; never retry, since nothing failed, and
never report it in `preExisting` again. The
first statement of each item's definition of done is then that the proof no longer shows the issue - nor the proof of
any issue joined to it.

This is the recovery's first visit for this step. Should what you decide not put it right - the step fails again, or
the work you set out fails - you are asked again, with what happened, and you go on from here.

## The run

What it is for: {intake.triage.title}

{intake.triage.summary}

The plan it builds, where it has one yet: {planning.plan.latest.summary}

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
   are those of the entry's own `log` file, numbered as that file numbers them.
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
     remedy runs both.
     Each item that changes a decision gives its class - its invariant, its one home, its sites, its searches, its
     universe, which answers every axis with its values or why it does not apply - and one that decides none says why
     in noClass; a machine check refuses an item without either. Reuse what the repository has; change only what the
     cause needs. No file under two items; the code a fix corrects goes under reuses, and replaces stays empty.
   - **retry**: nothing to change, and why running the step again will pass where it did not.
   - **person**: what only a person can give, and the choices, at least two, each with what it leads to. Recommend
     none of them: the run's advisor does, by the repository's bar.
4. Never weaken what found the failure to make it pass.

## What to return

The course; a summary a person who was not there can follow; the cause; the evidence; the work items where the course
is fix, empty otherwise; the choices where the course is person, empty otherwise.

## A definition of done

{text.done}

## Issues that were there before

{text.issuesBefore}
