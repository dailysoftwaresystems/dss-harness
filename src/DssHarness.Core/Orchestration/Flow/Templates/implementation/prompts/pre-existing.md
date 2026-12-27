A step of this run reported an issue it met that was there before the run. It is given last, under your own part.
Check it, and decide what happens to it.

## The run

The base commit, where the run began: {orient.startCommit} - your tree is this commit.

What the run is for: {intake.triage.title}

{intake.triage.summary}

The paths the request touches: {intake.triage.touches}

The plan, and its items with the paths each owns:

{planning.plan.latest.summary}

{planning.plan.latest.items}

Where a line above says that a step left no output, that step has not run yet: judge `related` by the request alone.

The issues the run took before yours - those still being triaged among them - you look up with `search_issues`, each
with its id, what became of it, its title and where, marked where yours may join it, and where its fix was done, or a
workaround of it built, before yours was met; it finds none where the run took none. An issue taken after yours is not among them: it is triaged
after yours, and names yours where it repeats it. After them it gives what earlier runs of this repository decided of the
issues they asked a person about, each with its id: ignored, planned, or built as a workaround, with what that left open.

## What to do

1. Reproduce it on `{orient.startCommit}`, read-only. Your tree is that commit: read and search it as it stands - the
   lines you need of a file, a search of the tree, the graph; `git_history`'s `file` is never needed for it. Where the
   commit's history is the proof, `git_history` reads it - its `log`, its `grep`; where the issue is a build that breaks
   or a test that fails, `build_leg` or `measure` shows it in your tree. The proof is that call's number and the words
   of its answer that show the issue.
2. Choose the course: `unproven` where you could not reproduce it; `duplicate` where the issues it finds hold it,
   whatever became of it - what becomes of that one settles yours, the step yours stops running again once its fix
   ends - save one whose fix was done before yours was met, which did not hold: yours is then `fix`; one a workaround was
   built of is no such fix: yours is `duplicate` of it, and where yours blocks or is critical its long-term solution is
   built after all; one only listed was asked of nobody: where yours is that one, and blocks, is critical or is worth asking a
   person about, it is `fix` or `ask`, with that one's id in `duplicates`; `join` where it is
   another issue whose root cause - the one defect the fix corrects - is that of an issue taken before yours that is
   being triaged, being fixed or fixed, so that one fix settles both: its fix is that issue's, and the run fixes it
   there - or, where that fix is done already, gives yours a fix of its own, told what that one did; `fix` where it
   blocks that step or is critical; `duplicate`, too, where a person ignored it in an earlier run and what it does has
   not grown worse since, by what that run's line says of it - never where it is planned there, or what a workaround left
   open, which is asked about again; `ask` where it does neither, whether or not it is related to the work: a person is
   asked, in the words you give, what becomes of it, and nothing of the run waits for the answer but its end; `list` where it is proven and too small to ask a person about - nothing reaches it today, or
   it is a matter of taste.
3. Write the title and the description from what you proved.
4. For `fix`, and wherever it blocks or is critical, give the best long-term solution at the issue's root, never a
   workaround, and what it costs a person, in working days: the run fixes it at once, the recovery starts from that
   solution, and the person is told it, with what it holds up.
5. For `ask`, give what the person decides by: the best long-term solution at the issue's root, never a workaround,
   as one work item could build it; what it costs a person who builds, tests and reviews it, in working days; its size -
   the files it touches (one at least), what must be built, and what must be measured first; and how much the issue
   matters, as its priority. Where there is a sensible quick win beside it, give that too, as what it is - a workaround:
   what it does, its working days, and what it leaves unsolved. Give none where none is sensible. The person may have the
   solution built, the workaround built, a plan of the fix made, or the issue ignored; the run's advisor recommends.

## What to return

The course; the title and the description; where; the proof; the solution, its days and its size, for `fix`, for `ask`
and wherever it blocks or is critical, and empty otherwise; the workaround and the priority, empty but for `ask`; whether it blocks, is related and is critical; why the
course - where it blocks, what it keeps the step from doing, which the person is shown; for `join`, the cause the two share and what shows it; the id it duplicates, where it does; and the id it
joins, where it does.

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
