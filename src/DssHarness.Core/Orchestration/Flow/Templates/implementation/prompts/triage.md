Triage the request this run was started with.

## The request

{input.request}

Where a request stands above this line, the prioritiser did not run: skip the list below. Where nothing stands
above it, no request was typed, and the prioritiser chose the work:

- Title: {priority.title}
- The work: {priority.request}
- Why: {priority.rationale}
- Blockers it named: {priority.blockers}
- Stops it named: {priority.stops}

Where the prioritiser chose no work and asks a person instead, do not guess the work: title it `Work to be chosen`,
give the kind `other`, say in the summary that the work waits for the person's answer, and leave every list empty.

A plan given to the run as a file: `{input.plan}`. An empty name means none was given.

## What this run already knows

- CI. Passed: {ci.passed}. The matrix ran: {ci.matrixRan}; where it did not, CI verified nothing. Red legs: {ci.red}

Where a line says that a step left no output, that thing was not read or did not run in this run: it is unknown, and never a pass.

## What to do

1. Say what kind of work this is, and name it in one line: that line becomes the title of the pull request.
2. Say what the work will touch, from reading the code, and under `reading` each place you read that matters to it, with
   its lines and what stands there.
3. Say whether the request brings an implementation plan, and where it is: in the request's own text, in a file the
   request names, or in the plan file given to the run.
4. Say whether the request itself asks for something that exists to be refactored, rewritten or created again, and
   list each such thing with where it lives. List only what the request asks for; where it asks for none, the list is
   empty, and the run then builds on what the repository has.
5. Say whether the request, in the text under "The request" above, approves its plan beforehand, and copy the
   sentence that says so word for word. Only an unmistakable statement counts. Where no request was typed, none was
   given.
6. Find what is ambiguous. Your run context says whether you may ask the person. Where you may, ask now, everything at
   once, each question with its choices and the one you recommend; where you may not, decide and record each
   assumption.
7. Name the blockers and the stops you find, as your instructions say; report any other red leg of CI in
   `preExisting`. What the prioritiser named reaches the planner beside yours, so do not repeat it. Write each stop
   as a question to the person who has to lift it, with its choices, the one you recommend and its days, and a quick win
   beside them only where a sensible one exists.

## How large the work is

Once you know what is wrong, work through "The search for the kind" below, before you judge the size: its places are part of
your answer, and nobody searches them again before the work is built or planned.

In `size` you then judge the work. It is `small` only where all of this holds, and you can show each:

- it has one cause, which you name with the line that shows it, or a red test;
- one owner decides it, and every place of the kind is mended by the owner or by reading it - a place past the owner that
  needs a change of its own makes the work larger, and so does a request that names several things to do;
- nothing is left open: no question, no assumption that decides what is built, no blocker and no stop;
- no public shape changes: no command, no key, no file format, no dependency, no words a person or an agent acts on, beyond what
  the request itself asks for word for word.

Everything else is `planned`, and so is work you are not sure of. That costs nothing you found: the planner begins with it.
Say in `why` what makes it that, in a sentence a person reads in the run's report, and in `hours` about how many of a
person's hours it takes, which decides nothing.

Where it is small, you make it: you go on with this conversation, with a worktree to write in, once another agent has looked
for places you missed. Give in `items` the one work item you will build, as a planner would give it: its class with its home, its
sites, its searches by their numbers and `others`, the places you judged not the same; its universe; the files it owns, its
tests among them; its tests, the one that is red without the mend among `newTests` where it is not there yet; its definition
of done, by the rule for a definition of done below, the run's base commit being `{orient.startCommit}`. A machine checks it as it checks a plan's, and tells you here what it finds. Where the work is planned, or no code is to be
written, `items` is empty.

## The search for the kind

{text.kind}

## The universe this repository declares

{text.closure}

## A definition of done

{text.done}

## How the tests are run

{text.affected}

## How recommendations are made in this repository

{recommendations}

## What to return

The title, the kind, your summary of the request, what it touches, what you read, the plan it brings, what it asks to have rebuilt,
whether it approves its plan beforehand and in which words, what is still ambiguous after your questions and
assumptions, the blockers and the stops. The planner is given each of these with your assumptions, so say a thing once,
where it belongs.

The size, with the places of the kind; and the item, where the work is small.

Done is when a planner, or you as the builder, could begin from your answer and the request without asking what was meant.

## A test that cannot run

{text.testsKept}

## Issues that were there before

{text.issuesBefore}
