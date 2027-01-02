The plan of this run has to be updated: a person changed something while the run was under way. Work out what the
change means, and return the whole plan again as it now has to be, in the same form, with what the change does to
the scope.

## What changed

{update.cause}

Where the lines above name a plan check and no change a person made, nobody changed the request: the items of a
round do not pass the check that opens it, and they are in the list of work below. Fix only what the check found.
Each fix is a piece: an item you change is `changed`, and joins `items` under the name it has; one you withdraw is
`removed`; to make two items one, change one and remove the other. Leave the rest of the plan word for word.
This is asked once for a round: where the items still do not pass, a person is asked whether they are built as they
are.

## Where the person disagrees with how one work item is done

Where the lines above say that the person disagrees with how a work item is being done, answer that first, under
`disagreement`, before you plan anything; everywhere else it is null. Read the code their way touches and what the
item's agent has done so far - its worktree, or the main tree where the item is folded - and hold their way against
what you find there, never against how it is worded or who gave it.

- `holds`: nothing you read contradicts it, and the item still does what it is for. Then plan it as any change: the
  item is a `changed` piece of `scope`, its instructions and its definition of done written for their way.
- `doesNotHold`: something in the code or in the run's records contradicts it. Say what in `why`, and name each place
  in `shown`, a file with its line. A way you would not have chosen, and that works, holds.
- `unclear`: you cannot tell what they mean, or whether it holds. Say in `why` what is missing.

For the last two return `items` and `scope` empty: the run keeps the plan as it is, the item goes on its present way,
and the person is asked, with your `why`, whether it stays so. Do not plan their way in part, and do not ask them
yourself. Where the lines above say they decided for their way already, it is `holds`: carry it out as they ask, and
say in `why`, and in the piece's `changed`, what speaks against it.

`keepDays` and `mineDays` say what each way takes from here, in a person's working days.

## The request as it now reads

{input.request}

## What has run since

{update.since}

## The work of this run, and what to call each piece by

{update.work}

An item that was folded says what it took, as the run measured it: the files and lines, the tests named, and how full its
agents' conversations were of what their model's context holds. Size what you add or change against those of its shape.

## What the recovery is fixing

Every issue that was there before the run that the run has taken is looked up with search_issues, each with its id,
what became of it, its title and where.

{text.fixes}

## What to do

1. First work out, in your notes, what is different: set what was there before beside what is there now, and name
   what the change adds, takes away and leaves as it was. Where an answer was changed, the first answer was acted on:
   read above what it set going, and count that as work that ran. A change of wording that changes nothing to build
   leaves the plan as it is and `scope` empty.
2. Read the code and the plan again where the change touches them. Whatever the change adds, search the repository
   for first, as for any plan, and keep each item's lists of what it reuses, creates and replaces true. Where the
   change asks for something that exists to be rebuilt, that rebuild is the work too: list it under the item's
   `replaces`, and quote in the summary the words that ask for it. Write each item's tests as for any plan, one unit
   to an entry, each a unit's or a test's name exactly as a leg's runner lists it - never a pattern, or say in noTests why its change affects
   none; the legs and their runners: {orient.tests}
   This run's affectedFrom is `{input.affectedFrom}`: {text.affected}
3. Change the plan where the change requires it, and nowhere else. What was approved and is not touched stays word
   for word, so that what passed still passes and whoever holds the old plan finds the new one familiar.
4. Say what the change does to the scope, under `scope`, one piece for each work item it touches. Nothing you write
   there is carried out by telling somebody: each piece becomes work of the run, done by a step of its own, and
   built, tested, folded and reviewed as any item is.
   - `added`: an item the plan did not have. `item` is the item, exactly as it stands in `items`: sized to one
     builder's cycle, never more and never a sliver of one, with its own definition of done, and named as no work item
     of this run has been - an item a round built is changed, never added again under its name. Where an item's step
     took more than one conversation and part of what is left of it stands apart - its own files, and nothing else of the
     item needs it - the part may be an `added` item of its own, and the item is `changed` to leave it out. Where what is
     left needs the rest, the item stays whole.
   - `changed`: an item the plan had, that is now to be done differently, whether it has not started, is being
     built, or is built and committed. `item` is the item as it now stands in `items`, under the name it had.
     Where it was built, a step does it again from what is there: say under `keep` what of the work stays, under
     `undo` what is taken back, and under `instead` what is done in its place. Its definition of done says what holds
     once it is done again.
   - `removed`: an item the plan had, that is withdrawn. It is no longer in `items`. `item` is the item under the
     name it had, written for the step that takes it back: its instructions say what to take back; its definition of
     done says what must hold afterwards; its owned paths are the paths that step may write; its tests name the
     tests that show the rest still stands, or its noTests says why none can - and it names no test the undo
     removes.

   Work that is done and that the change does not reach gets no piece. The field `changed` is never empty: it says
   what the change means for this piece, for whoever carries it out, who has none of this conversation. `for` is
   empty in these three kinds, and `keep`, `undo` and `instead` are empty for an `added` piece.
5. Say who has to know without any scope of their own changing, as pieces of the kind `told`: `for` is the id of
   work under way, exactly as the list above gives it, `item` is null, and `changed` says what they are to know. A
   work item that has a piece of another kind needs none: whoever is working on it is told that piece. Where nobody
   has to know, write none.
6. Where the change leaves something open that changes the plan, your run context says whether you may ask the
   person. Ask everything at once, each question with its choices and the one you recommend by the bar below; or
   decide, and record what you assumed.

## How recommendations are made in this repository

{recommendations}

## What to return

The whole plan, in the form of every plan of this run: its summary, which now also says in a sentence what the change
was and what it did to the plan; its definition of done, changed where the change reaches it; its source and its
departures as before; the items as they now are, each with its definition of done; `scope`; and `disagreement`. Every statement of a
definition of done you add or change - the plan's, an item's, a piece's - is written by the rule for a definition of
done below, the run's base commit being `{orient.startCommit}`.

The plan is checked, audited and put to approval again before anything of it is carried out or anyone is told.
Until then the work under way goes on with the plan as it was.

## A definition of done

{text.done}

## A test that cannot run

{text.testsKept}

## Issues that were there before

{text.issuesBefore}
