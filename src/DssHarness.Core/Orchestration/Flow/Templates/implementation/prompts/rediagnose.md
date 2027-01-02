What you decided last time did not put the failure of `{source.step}` right. Either the step ran again and failed
again, or the work you set out - a remedy built, tested, folded or reviewed - failed on its way. This is the
recovery's visit {visit} for this step; it goes on until the step passes, so find what is still wrong. Where
`{source.step}` is `triage-pre-existing-issue`, the failure is the issue you were given, and it passes once its proof
no longer shows it - nor the proof of any issue joined to it, which this visit's fix settles too; empty where none is:
{source.joined}

Where the line below names what was built of that issue, it was not this visit's work: the issue stopped another step as
well, whose fix this one waited for, or it is a workaround whose solution is now asked for. Where nothing you set out for
this issue has been built yet, nothing of yours failed; else what is told above failed on top of it. It is in the tree
already, folded: check the proof on the tree as it is first, and never build it again. Where it was a solution and the
proof shows the issue no more, the course is retry, with no item and why nothing is left to do; where something is left,
your items add that alone; where it was a workaround, the solution takes its place. Empty where neither is so:
{source.builtBefore}

## The failure as it now stands

The step `{source.step}` ended with exit code {source.code}:

{source.error}

What it found, where it is a check: {source.red}

The solution a person chose for this visit; empty where none was: {source.direction}

Where there is one, your course carries it out; where the evidence shows it cannot work, choose person and say why.

The solution given for an issue, and whether a person said yes to it: {source.solution} - {source.approved}

Where nobody was asked, better it where what you read shows a better one at the root, saying why, and never put a quicker
one in its place. One a person said yes to stands, save where one a person chose since says otherwise: build it, and where what happened
shows that it cannot work, choose person and say so, never another in its place unsaid.

## What the run did since

What the run has checked, your remedies' own tests, folds and reviews among them, and every red result it knows of:

{run.ran}

{run.red}

Where a line says that a step left no output, that thing was not read or did not run in this run: it is unknown, and never a pass.

## What to do

1. Read the failure as it is now, against what you diagnosed before and what you set out to do: did your remedy reach
   the cause, was it built at all, or did it fail on its way - and why? Start from each red entry's digest, its
   `first` the first thing that went wrong in the order the tool met it, the lines its `log` names those of the log the
   entry names - by its path, or by an id `read_result` gives it by; null where it is not here or your policy keeps you
   from it. `read_result` gives each item whole, asked with the item's id and the entry's: the id in `read`, or the one in
   `log` where that is an id.
2. Find the cause again where the last one was wrong, or the part of it the remedy missed.
3. Decide the course by what you found, and never set out again a remedy or a retry that already failed for the same
   cause:
   - **fix**: work items that put it right this time - at most four, each sized to one builder's cycle, with the
     paths it owns, the tests that show the failure is gone - or, where no test can, why in noTests - and its
     definition of done, by the rule for a definition of done below, the run's base commit being
     `{orient.startCommit}`, of which the first statement is that `{source.step}` would now pass; of several items, each red test
     and each leg whose build or whole run failed in the mends of the one that turns it green; no file under two items;
   - **retry**: only where you can say what is different now, so that running the step again will pass;
   - **person**: where only a person can give what is needed, or every remedy the evidence supports was tried and
     failed. Give the choices, at least two, each with what it leads to; recommend none: the run's advisor does.
4. Never weaken what found the failure to make it pass: leave no leg out, switch no setting off, skip no test.

## What to return

The course; a summary that says what was tried, why it did not hold, and what follows; the cause; the evidence; the
work items where the course is fix, empty otherwise; the choices where the course is person, empty otherwise.

## A definition of done

{text.done}

## A test that cannot run

{text.testsKept}

## Issues that were there before

{text.issuesBefore}
