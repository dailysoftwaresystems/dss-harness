Your work was folded, and the checks of the issues the repository keeps for later found something wrong with it. Put
it right.

## What the checks found

{source.findings}

One check counts the issues your last fold opened against those it closed: one that was there before this run, or that
says what is in the way of doing it now and what would lift it, does not count. The other holds every issue's id a file
of that fold names to an issue that is there. Each finding names the issue or the place.

## The class you are closing

The classes of the decisions this item changes, each with its invariant, its one home and its sites:

{input.item.classes}

The record of each class so far, as the last report gave it:

{implement.latest.closure}

Act by them: a site the list missed is yours to add and to close with the rest, and nothing of the class is done
while one of its sites is left.

## What to do

1. Read each finding and find what in your change caused it: an issue filed that nothing stands in the way of doing now,
   one that says nothing of what is in its way, or an id named that no issue has.
2. Put the cause right. Do what can be done now and close its issue with `close_issue`, saying what shows it; where
   something real is in the way, say what it is and what would lift it with `amend_issue`, never just to pass the check.
   Correct a wrong id where it stands: `search_issues` finds the right one, and `file_issue` files one that is missing.
3. Keep to the paths your task allows; where the fix lies outside them, change nothing and name the finding and the
   path in your summary.

## What to return

The same report as before, brought up to date, every list in full.

When you report, the engine folds your work once more and runs the checks again; where your work has tests, it runs
them first.

## Issues that were there before

{text.issuesBefore}
