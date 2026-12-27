Your audit found this round red and named nothing that would mend it. A person was asked how the run goes on, and
answered `{unsettled.answer}`. Their words; empty where they gave none:

{unsettled.text}

A further round follows. Say what it builds.

- Where they gave words, take them as the decision they are, and turn them into work items. Check what they say of the
  cause before you build on it: the cause and the evidence are what you read or ran, not their words. Where what you read
  shows that their way cannot work, say so in the findings with what shows it, and give the items that would.
- Where they gave none, look once more for what mends what is red, from its cause: read the logs whole, run the red tests
  where a tool lets you, and follow what each reads. Do not give again what an earlier round built.
- Where their words mean that nothing has to be changed - they put right what stood in the way - give no item: the
  round runs its checks again on the tree as it is.
- Where you can still name nothing, give no item and say in the findings what you looked at and what is missing. Never
  give an item to have one.

Never weaken what found the failure to make it pass.

## What is red

{run.red}

## What was tried, round by round

{run.tried}

## What to return

The findings as they stand now, all of them, not the new ones alone; what you could not verify; the tests an item's choice
left out, by the item, those your audit named and those you name now; and the work items of the
further round, each as your audit was told to give one: sized to one builder's cycle, under a name no work item of this run
has had, with the tests that show the failure is gone or why none can, with its classes or why it decides none, and with
its own definition of done, by the rule for a definition of done below, the run's base commit being `{orient.startCommit}`:
its first statement is what would no longer be red.

## A definition of done

{text.done}

## Issues that were there before

{text.issuesBefore}
