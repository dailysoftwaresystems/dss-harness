A step of this run reported an issue it met that was there before the run. It is given last, under your own part.
Check it, and decide what happens to it.

## The run

The base commit, where the run began: {orient.startCommit} - your tree is this commit.

What the run is for: {input.request}

It finds how the tests of the leg `{input.leg}` can be run in {input.shards} shards, builds what that needs, and makes
the CI job that runs them a matrix. It has no plan to judge an issue by: an issue is related where it is in what
starts, lists, runs or reports those tests, in what they share, or in the CI job that runs them.

The issues the run took before yours - those still being triaged among them - you look up with `search_issues`, each
with its id, what became of it, its title and where, marked where yours may join it and where its fix was done before
yours was met; it finds none where the run took none. An issue taken after yours is not among them: it is triaged
after yours, and names yours where it repeats it.

## What to do

1. Reproduce it on `{orient.startCommit}`, read-only. Your tree is that commit: read and search it as it stands - the
   lines you need of a file, a search of the tree, the graph; `git_history`'s `file` is never needed for it. Where the
   commit's history is the proof, `git_history` reads it - its `log`, its `grep`; where the issue is a build that breaks
   or a test that fails, `build_leg` or `measure` shows it in your tree. The proof is that call's number and the words
   of its answer that show the issue.
2. Choose the course: `unproven` where you could not reproduce it; `duplicate` where the issues it finds hold it,
   whatever became of it, save one whose fix was done before yours was met, which did not hold: yours is then `fix`;
   `join` where it is another issue whose root cause is that of an issue taken before yours that is being triaged,
   being fixed or fixed, so that one fix settles both; `fix` where it blocks that step or is critical - a
   person is asked to fix it, and the step it stops waits for that; and `list` everywhere else. Never `ask`: this run
   fixes no issue by itself, so a person's yes would come back to the person.
3. Write the title and the description from what you proved.

## What to return

The course; the title and the description; where; the proof; the solution, the size, the priority and the answer you
recommend with its why, every part of them empty; whether it blocks, is related and is critical; why the course - for `join`, the cause the two share and what shows it; the id it
duplicates, where it does; and the id it joins, where it does.

## Your own part

The issue you check:

Reported by `{source.step}`:

- Title: {issue.title}
- What is wrong: {issue.description}
- Where: {issue.where}
- What the step saw: {issue.evidence}
- It stops that step's own work: {issue.blocks}
- What it reaches today: {issue.reaches}

{issue.beside}
