A step of this run reported an issue it met that was there before the run. It is given last, under your own part.
Check it, and decide what happens to it.

## The run

The base commit, where the run began: {orient.startCommit} - your tree is this commit.

What the run is for: {intake.triage.title}

{intake.triage.summary}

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
   of its answer that show the issue. Where what the step saw says that the engine's own runs proved it, the issue is
   there, whatever your tree shows, and its course is never `unproven`: where your tree does not show it, the changes the
   engine names broke it since, and its root is in them; or, where it names none, its cause may lie outside the
   repository - the machine, a sign-in, a tool -, which you then say, with the failure's own error whole. The proof is
   then the call that shows your tree without it.
   Red tests of one cause it proved need no second proof: look for the cause they share, and cite what shows it.
2. Where the issue is proven and is none the run holds already, work through "The search for the kind" below before you look for a
   solution: this issue is one place of a kind, and its other places are part of it. Give in `kind` what you found: each place
   of it, the numbers of the searches that found them, and each place you judged not the same, with why. One mend settles them all, a
   person is asked once, and no later step reports one of them as an issue of its own.
   Then find the best long-term solution at the issue's root, never a workaround - no leg left out, no setting switched off, no test
   skipped -, and what it costs a person who builds, tests and reviews it, in working days. Judge how large the mend is, and say
   why: `small`, where it is minutes to two hours of work (0.25 days at the most), one cause in one place, changes nothing users see, no file
   format and no dependency, and needs nothing measured first; `medium`, where any of that does not hold, and wherever you are
   not sure; `big`, where it is a piece of work of its own, of days. Name each file the solution touches, its tests among them.
3. Choose the course: `unproven` where you could not reproduce it and the engine did not prove it, or it is a matter of taste and
   no defect. `duplicate` where the issues `search_issues` finds hold it, whatever became of it - being triaged, being fixed, or
   fixed already: what becomes of that one settles yours, and the step yours stops runs again once its fix is done, at once where
   it is done already. Only where its line says `[fixed before yours was met]` did that fix not hold: yours is then mended or
   asked about by its size, with that one's id in `duplicates`, so that the run counts how often it was fixed. One its line says a workaround
   was built of is no such fix: yours is `duplicate` of it, and where yours blocks or is critical its long-term solution is
   built after all. `join` where it is another issue whose root cause - the one defect the fix corrects - is that of an issue
   taken before yours that is being triaged, being fixed or fixed, so that one fix settles both: its fix is that issue's, and the
   run fixes it there - or, where that fix is done already, gives yours a fix of its own, told what that one did. `duplicate`, too, where
   yours does not block, a person ignored it in an earlier run and what it does has not grown worse since, by what that run's
   line says of it - never where it is planned there, or what a workaround left open, which is asked about again. Else `fix`
   where the mend is small: the run mends it at its root and asks nobody, and you make that mend next. Else `ask`: a person is asked, in the words you give - what becomes of it, or, where it blocks, how it is mended.
4. Write the title and the description from what you proved.
5. For `ask`, give what the person decides by: the solution, its days, and what makes it larger than small; another long-term
   solution where there is a sensible one, with its days; what must be built and what must be measured first; and how much the
   issue matters, as its priority. Where it does not block and there is a sensible quick win beside it, give that too, as what
   it is - a workaround: what it does, its working days, and what it leaves unsolved. Give none where none is sensible.
   For `join` and for a `duplicate` of an issue of this run give no solution: the run goes by that of the issue yours names.

## What to return

The course; the title and the description; where; the proof; the kind, with its places, for `fix` and for `ask`, and empty otherwise; the solution, its days and its size with why it is that, for `fix`, for
`ask` and for `duplicate` of an issue ignored in an earlier run where it is critical, and empty otherwise, its size then `medium`; another
solution, the workaround and the priority, empty but for `ask`; whether it blocks and is critical; why the
course - where it blocks, what it keeps the step from doing, which the person is shown; for `join`, the cause the two share and
what shows it; the id it duplicates, where it does; and the id it joins, where it does.

## The search for the kind

{text.kind}

## A test that cannot run

{text.testsKept}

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

{issue.partOf}
