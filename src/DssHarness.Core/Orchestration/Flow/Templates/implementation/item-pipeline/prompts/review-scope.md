Say which aspects of a review this change has anything of.

## The change

The item: {input.item.title}

It is what this run changed under these paths since commit `{input.orient.startCommit}`: {input.item.ownedPaths}

Read it as your tree holds it, which stands at the commit this round reviews: `git_history` shows it, its `diff` from
the commit whose `id` is `{input.orient.startCommit}` to the `ref` `HEAD`, with the paths above in `paths`,
each as it stands there, a pattern as a pattern; one that takes no changed file is named at the answer's end.

Where the item names no test, the reason it gives, which the review of tests judges: {input.item.noTests}

What the engine chose of the item's tests, its affectedFrom being `{input.affectedFrom}` - what each leg chose, each
doubt, and each change read in full that reaches no test, with what it reached:

{run.itemAffected}

## What to return

For each of the five aspects - errors, tests, types, comments, simplicity - true or false. Where you are not sure,
true. Where a reason stands above for the item's naming no test, or the engine's choice above says a change reaches no
test, tests is true.

## Issues that were there before

{text.issuesBefore}
