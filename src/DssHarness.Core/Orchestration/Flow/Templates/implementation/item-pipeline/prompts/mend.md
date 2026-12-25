The engine built your work and ran its tests, and the result is red. Repair it.

## The red result

{source.red}

This is visit {visit} of this repair.

Each entry names a leg, the phase that did not pass - the build, or the tests - and what that phase printed,
digested: in `digest`, the first error whole - its stack rendered to the frames inside the tree, its `log` naming the
lines it was read from, as the log the entry names numbers them, `item` its id, its `message` - and in `items` one short row for
every other error, warning, test failure and line no parser held, none left out: its `id`, its `kind`, what it `said`
in one line and the `log` lines it came from, a count of none and an empty list left out. Each line reaches you once: where the digest
holds an error or a failure and the entry names its `log`, which opens and reads, `items` holds a row for every line no
parser held and the `tail` is empty; otherwise - or where the log it names does not open or read - the `tail` holds the
phase's last lines and `items` rows for those lines no parser held that the `tail` does not; and where the whole log says all the digest does and costs less, the `tail` holds the whole log
and there is no `digest`. The entry's `log` names the log that phase wrote, on this machine - a leg another machine ran has
its log brought back here: its path, where you can open it; else an id, which `read_result` gives the log by, a page at a
time; and null where it could not be brought back, or your policy keeps you from it, the `tail` holding the phase's last
lines beside the `digest` then, as it does where the log it names does not open or read. `read_result` gives each item
of a `digest` too, by the id in `read` - or by the one in `log` where that is an id, the entry holding no `read` then:
asked with it and an item's id - the first's `item`, or a row's `id` - it answers the item whole, every frame and every
level of its error, then the lines of the log it was read from, where the log is yours to read.

Before you were asked, the engine ran each red test again, with no model: once more in your tree, then twice in a copy
of it with your item's own changes taken out. Each entry's `tests` says, test by test - or the leg itself, where its run
named no test - its `verdict` and `why`:
- `own`: it passed without your changes, twice. Your changes broke it: repair it.
- `changing`: its result changed from run to run, in your tree or without your changes. Make it stable.
- `untold`: it could not be told, and `why` says what stopped it. Look at it as yours; it is never "not mine".
- `before`: it was red without your changes too, twice. It is not yours to repair, and it is listed only so you know it
  is there: the round's gate runs it again on everyone's code together.

An entry's `beyond`, where it is not null, says why its leg's run may have failed beyond the tests it names: its runner
does not say that failure is theirs alone. That leg is yours to look at even where each of its tests is `before`, for
what else failed it may be your changes'.

How the engine runs the tests, leg by leg: {input.orient.tests}

Every red result the run knows of, those from before its changes among them:

{run.red}

The baseline - the tests the plan names that were there already, run before any item was built. Passed:
{input.baselinePassed}. Red legs:

{input.baselineRed}

{text.baseline}

## The class you are closing

The classes of the decisions this item changes, each with its invariant, its one home and its sites:

{input.item.classes}

The record of each class so far, as the last report gave it:

{implement.latest.closure}

Act by them: a site the list missed is yours to add and to close with the rest, and nothing of the class is done
while one of its sites is left.

## What to do

1. Start from the digest's `first`: it is the first thing that went wrong, in the order the tool met it. The lines
   its `log` names are one read away where the cause needs more than the digest says: in the file the entry's `log` names,
   or with the item, by the entry's id.
2. Find the cause in your change. Put the cause right; do not make the test pass by weakening it.
3. Where a leg says it found no test to run, a unit your task gave or your answer added names tests that are not
   there: where your work was to write them, write them; a unit your answer added that names none, leave out of your
   answer's tests.
4. Build with `build_leg` and run the tests again with `measure`, as the engine runs them. Where you cannot, say why
   in what you ran.

Keep to the paths your task allows. Where your change is not the cause of a red result, and you take it to have been
there before this run - a test red before its changes, a missing tool - report it in `preExisting`, quoting the line
that has you say so, with `blocks` true where it stops your work, unless your item was set to fix it. That is a claim,
and the triage proves it on the run's base commit: a red baseline is a reason to make it, and never the proof. With
nothing to quote the red result is yours. So is one marked `unproven` among the issues `search_issues`
finds: do not report that one again, even where it stops your work.

## What to return

The same report as before, brought up to date, every list in full: what you changed and why, and what you ran and what
it showed.

When you report, the engine runs the tests again.

## Issues that were there before

{text.issuesBefore}
